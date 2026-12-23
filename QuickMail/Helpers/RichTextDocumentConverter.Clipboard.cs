using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Documents;

namespace QuickMail.Helpers;

/// <summary>
/// HTML from the clipboard, for the compose editors (#1458).
///
/// A browser, and QuickMail's own message page, puts two copies on the clipboard: HTML, and a
/// plain text the browser works out. WPF's rich editor can't read the HTML, so it pasted the
/// text, which had two faults. The formatting was gone, and an empty line written as
/// <c>&lt;p&gt;&lt;br&gt;&lt;/p&gt;</c>, as QuickMail, Thunderbird and others send it, came out as
/// three: Chromium counts the paragraph's own line break and the breaks around the paragraph.
/// The HTML has the lines right, so it is read here by the loader replies and drafts use.
/// </summary>
public static partial class RichTextDocumentConverter
{
    // Past this the ordinary paste is used. A message this long is a page or a data dump, and the
    // whole load runs on the UI thread.
    private const int MaxClipboardHtmlChars = 2_000_000;

    private static readonly TimeSpan ClipboardRegexTimeout = TimeSpan.FromSeconds(1);

    [GeneratedRegex(@"white-space(-collapse)?\s*:\s*(pre|break-spaces|preserve)", RegexOptions.IgnoreCase, 1000)]
    private static partial Regex KeepsWhitespace();

    /// <summary>
    /// The clipboard's HTML as editor blocks, not yet in any document, or null when the ordinary
    /// paste should be used: there is no text in it, it is too long, its spaces and line breaks
    /// count (code from an editor, a plain-text message), or it has tables inside tables, which
    /// this loader would write twice.
    /// </summary>
    public static List<Block>? BlocksFromClipboardHtml(string? clipboardHtml)
    {
        var root = ParseClipboardHtml(clipboardHtml);
        if (root is null) return null;
        if (SpacesByMargin(clipboardHtml!, root)) AddMarginGaps(root.Children);
        var blocks = BuildBlocks(root.Children).ToList();
        return blocks.Any(b => !IsEmptyLine(b)) ? blocks : null;
    }

    /// <summary>
    /// The clipboard's HTML as text for the Plain Text and Markdown editors, one line per line, or
    /// null when the clipboard's own text is right. It is wrong only where the HTML has an empty
    /// <c>&lt;p&gt;</c>, so nothing else is touched.
    /// </summary>
    public static string? TextFromClipboardHtml(string? clipboardHtml)
    {
        var root = ParseClipboardHtml(clipboardHtml);
        if (root is null || !root.Descendants("p").Any(IsEmptyLineNode)) return null;
        var lines = ClipboardLines(BuildBlocks(root.Children)).ToList();
        return lines.Any(l => l.Length > 0) ? string.Join(Environment.NewLine, lines) : null;
    }

    private static HtmlNode? ParseClipboardHtml(string? clipboardHtml)
    {
        if (string.IsNullOrEmpty(clipboardHtml) || clipboardHtml.Length > MaxClipboardHtmlChars) return null;
        var root = HtmlNode.Parse(ClipboardFragment(clipboardHtml));
        if (NeedsPlainPaste(root.Children)) return null;
        RemovePictures(root);
        return root;
    }

    /// <summary>
    /// The copied part of the clipboard's "HTML Format" text. The offsets in its header count
    /// UTF-8 bytes, so the comments every browser writes around the fragment are used instead.
    /// </summary>
    internal static string ClipboardFragment(string clipboardHtml)
    {
        const string startMark = "<!--StartFragment-->", endMark = "<!--EndFragment-->";
        int start = clipboardHtml.IndexOf(startMark, StringComparison.OrdinalIgnoreCase);
        if (start >= 0)
        {
            start += startMark.Length;
            int end = clipboardHtml.LastIndexOf(endMark, StringComparison.OrdinalIgnoreCase);
            return end >= start ? clipboardHtml[start..end] : clipboardHtml[start..];
        }
        // No comments: leave out the header ("Version:0.9 StartHTML:…"), which has no tags.
        int firstTag = clipboardHtml.IndexOf('<', StringComparison.Ordinal);
        return firstTag < 0 ? string.Empty : clipboardHtml[firstTag..];
    }

    private static bool NeedsPlainPaste(List<HtmlNode> nodes)
    {
        foreach (var node in nodes)
        {
            if (node.Name == "pre") continue; // the loader keeps a code block's lines and spaces
            if (node.Style is { } style && KeepsWhitespace().IsMatch(style)) return true;
            if (node.Name == "table" && node.Descendants("table").Any()) return true;
            if (NeedsPlainPaste(node.Children)) return true;
        }
        return false;
    }

    /// <summary>
    /// A picture's address is one only the page it came from can use, and a picture on the web
    /// would be loaded by everyone who opens the message. The ordinary paste leaves them out too.
    /// </summary>
    private static void RemovePictures(HtmlNode parent)
    {
        for (int i = parent.Children.Count - 1; i >= 0; i--)
        {
            var child = parent.Children[i];
            if (child.Name == "img") { parent.Children.RemoveAt(i); continue; }
            bool hadPicture = child.Descendants("img").Any();
            RemovePictures(child);
            // A paragraph that held only a picture would be left as an empty line.
            if (hadPicture && child.Name is ("p" or "div") && child.Children.Count == 0)
                parent.Children.RemoveAt(i);
        }
    }

    /// <summary>
    /// Whether space between this page's paragraphs can be read from their margins. Not where the
    /// writer puts in empty lines, which are then the only gaps meant. And not in a message copied
    /// from QuickMail's own page (about:blank), which drops the sender's styles: every paragraph
    /// there looks spaced, even lines written one under another. Reply reads the same message
    /// without gaps, so a paste does too.
    /// </summary>
    private static bool SpacesByMargin(string clipboardHtml, HtmlNode root)
    {
        int header = clipboardHtml.IndexOf('<', StringComparison.Ordinal);
        return !clipboardHtml.AsSpan(0, Math.Max(header, 0)).Contains("SourceURL:about:blank", StringComparison.OrdinalIgnoreCase)
            && !root.Descendants("p").Concat(root.Descendants("div")).Any(IsEmptyLineNode);
    }

    /// <summary>
    /// Paragraphs and lists that a page sets apart with a margin get an empty line between them.
    /// The editor's paragraphs have no margin (#1130), so the space would otherwise be lost and
    /// the paragraphs of an ordinary web page would run together. Where the page already has an
    /// empty line, and above a heading, which brings its own space, nothing is added.
    /// </summary>
    private static void AddMarginGaps(List<HtmlNode> siblings)
    {
        for (int i = 0; i < siblings.Count; i++)
        {
            var node = siblings[i];
            if (node.Name is "div" or "blockquote" or "html" or "body" or "section" or "article")
                AddMarginGaps(node.Children);
            if (node.Name is not ("p" or "ul" or "ol") || !HasBottomMargin(node.Style) || IsEmptyLineNode(node))
                continue;

            var next = siblings.Skip(i + 1).FirstOrDefault(n => n.Name.Length > 0 || !string.IsNullOrWhiteSpace(n.Text));
            if (next is null || next.Name == "br" || next.Name is ['h', >= '1' and <= '6'] || IsEmptyLineNode(next))
                continue;
            siblings.Insert(++i, new HtmlNode { Name = "p", Children = { new HtmlNode { Name = "br" } } });
        }
    }

    /// <summary>False only when the style says the space below is zero: a browser's default is not.</summary>
    private static bool HasBottomMargin(string? style)
    {
        string? bottom = null;
        foreach (var declaration in (style ?? string.Empty).Split(';'))
        {
            int colon = declaration.IndexOf(':', StringComparison.Ordinal);
            if (colon < 0) continue;
            var value = declaration[(colon + 1)..].Trim();
            switch (declaration[..colon].Trim().ToLowerInvariant())
            {
                case "margin":
                    var sides = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (sides.Length > 0) bottom = sides.Length >= 3 ? sides[2] : sides[0];
                    break;
                case "margin-bottom" or "margin-block-end":
                    bottom = value;
                    break;
            }
        }
        if (bottom is null) return true;
        var number = new string(bottom.TakeWhile(c => char.IsAsciiDigit(c) || c is '.' or '-').ToArray());
        return !double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) || n > 0;
    }

    /// <summary>A paragraph or div holding nothing but white space and line breaks.</summary>
    private static bool IsEmptyLineNode(HtmlNode node)
    {
        if (node.Name is not ("p" or "div")) return false;
        return OnlyBreaks(node.Children);

        static bool OnlyBreaks(List<HtmlNode> nodes) => nodes.All(n =>
            n.Name == "br"
            || (n.Name.Length == 0 && string.IsNullOrWhiteSpace(System.Net.WebUtility.HtmlDecode(n.Text)))
            || (n.Name is "span" or "b" or "strong" or "i" or "em" or "u" or "font" && OnlyBreaks(n.Children)));
    }

    /// <summary>
    /// The lines as a browser's own text copy has them, without the extra empty ones: no "&gt; "
    /// for quotes, no bullets, a tab between table cells. <see cref="ToPlainText"/> adds link
    /// addresses, which someone pasting text has not asked for.
    /// </summary>
    private static IEnumerable<string> ClipboardLines(IEnumerable<Block> blocks)
    {
        foreach (var block in blocks)
        {
            switch (block)
            {
                case Paragraph p:
                    foreach (var line in InlinesPlainText(p.Inlines).ReplaceLineEndings("\n").Split('\n'))
                        yield return line;
                    break;
                case Section section:
                    foreach (var line in ClipboardLines(section.Blocks)) yield return line;
                    break;
                case List list:
                    foreach (var line in list.ListItems.SelectMany(item => ClipboardLines(item.Blocks))) yield return line;
                    break;
                case Table table:
                    foreach (var row in table.RowGroups.SelectMany(g => g.Rows))
                        yield return string.Join('\t', row.Cells.Select(c => string.Join(' ', ClipboardLines(c.Blocks))));
                    break;
            }
        }
    }
}

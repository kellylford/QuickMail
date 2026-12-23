using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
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
///
/// That loader was built for mail, and the clipboard can hold any page. So the HTML is first put
/// into shapes the loader knows, and then the result is checked: every word must have come
/// through, in order and still apart from its neighbors. If not, the ordinary paste runs, because
/// a paste with too many empty lines is better than one with words missing.
/// </summary>
public static partial class RichTextDocumentConverter
{
    // The load runs on the UI thread and the tree is walked recursively, so past any of these the
    // ordinary paste is used. Browsers' own copies nest far less than this.
    private const int MaxClipboardHtmlChars = 2_000_000;
    private const int MaxClipboardDepth = 200;
    private const int MaxClipboardBlocks = 4_000;

    [GeneratedRegex(@"white-space(-collapse)?\s*:\s*(pre|break-spaces|preserve)", RegexOptions.IgnoreCase, 1000)]
    private static partial Regex KeepsWhitespace();

    // Spacing HTML would lose: tabs, and runs or indents of three spaces and more.
    [GeneratedRegex(@"\t|[ \u00A0]{3}", RegexOptions.None, 1000)]
    private static partial Regex LaidOutWithSpaces();

    /// <summary>
    /// The clipboard's HTML as editor blocks, not yet in any document, or null when the ordinary
    /// paste should be used. With <paramref name="paragraphsOnly"/>, headings, lists and the rest
    /// come as plain lines, for a place that can't hold them.
    /// </summary>
    public static List<Block>? BlocksFromClipboardHtml(string? clipboardHtml, bool paragraphsOnly = false)
    {
        var root = ParseClipboardHtml(clipboardHtml);
        if (root is null) return null;
        var blocks = LoadChecked(root);
        if (blocks is null) return null;

        if (paragraphsOnly && !blocks.All(b => b is Paragraph { Tag: null }))
            return ClipboardLines(blocks).Select(line => (Block)new Paragraph(new Run(line))).ToList();

        // Words copied from within a line keep the spaces around them; the loader drops them, as
        // is right for a whole paragraph.
        if (blocks is [Paragraph { Tag: null } only] && !root.Children.Any(HasBlock))
        {
            var text = ExpectedText(root);
            if (char.IsWhiteSpace(text[0])) only.Inlines.InsertBefore(only.Inlines.FirstInline, new Run(" "));
            if (char.IsWhiteSpace(text[^1])) only.Inlines.Add(new Run(" "));
        }
        return blocks;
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
        return LoadChecked(root) is { } blocks ? string.Join(Environment.NewLine, ClipboardLines(blocks)) : null;
    }

    private static HtmlNode? ParseClipboardHtml(string? clipboardHtml)
    {
        if (string.IsNullOrEmpty(clipboardHtml) || clipboardHtml.Length > MaxClipboardHtmlChars) return null;
        var root = HtmlNode.Parse(ClipboardFragment(clipboardHtml));
        if (!IsShallow(root)) return null;
        RemovePictures(root);
        return Normalize(root) ? root : null;
    }

    private static List<Block>? LoadChecked(HtmlNode root)
    {
        var expected = Words(ExpectedText(root));
        if (expected.Length == 0) return null;
        AddMarginGaps(root.Children);
        var blocks = BuildBlocks(root.Children).ToList();
        return RichTextBlockEditing.EnumerateBlocks(blocks).Take(MaxClipboardBlocks + 1).Count() <= MaxClipboardBlocks
               && expected.SequenceEqual(Words(string.Join('\n', ClipboardLines(blocks))))
            ? blocks
            : null;
    }

    private static string[] Words(string text) =>
        text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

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

    private static bool IsShallow(HtmlNode root)
    {
        var level = new List<HtmlNode> { root };
        for (int depth = 0; level.Count > 0; depth++)
        {
            if (depth > MaxClipboardDepth) return false;
            level = level.SelectMany(n => n.Children).ToList();
        }
        return true;
    }

    // ── Shapes the loader knows ──────────────────────────────────────────────

    private static readonly HashSet<string> LineElements =
    [
        "p", "div", "h1", "h2", "h3", "h4", "h5", "h6", "ul", "ol", "li", "blockquote", "pre", "hr", "table",
        "tr", "caption", "dl", "dt", "dd", "section", "article", "main", "header", "footer", "aside", "nav",
        "center", "address", "figure", "figcaption", "form", "fieldset", "legend", "details", "summary",
    ];

    private static bool HasBlock(HtmlNode node) => LineElements.Contains(node.Name) || node.Children.Any(HasBlock);

    /// <summary>
    /// Rewrites the tree so nothing in it is a shape the loader would misread. False when it can't
    /// be: tables inside tables, or text laid out with spaces, such as code from an editor.
    /// </summary>
    private static bool Normalize(HtmlNode parent, bool keepsLines = false)
    {
        for (int i = 0; i < parent.Children.Count; i++)
        {
            var node = parent.Children[i];
            if (node.Name.Length == 0)
            {
                if (!keepsLines || string.IsNullOrWhiteSpace(node.Text)) continue;
                var text = WebUtility.HtmlDecode(node.Text).ReplaceLineEndings("\n");
                if (LaidOutWithSpaces().IsMatch(text)) return false;
                var lines = text.Split('\n');
                parent.Children.RemoveAt(i);
                for (int n = 0; n < lines.Length; n++)
                {
                    if (n > 0) parent.Children.Insert(i++, new HtmlNode { Name = "br" });
                    parent.Children.Insert(i++, new HtmlNode { Text = WebUtility.HtmlEncode(lines[n]) });
                }
                i--;
                continue;
            }
            if (node.Name == "pre") continue; // the loader keeps a code block's lines and spaces
            if (node.Name == "table" && node.Descendants("table").Any()) return false;

            bool keeps = node.Style is { } style && style.Contains("white-space", StringComparison.OrdinalIgnoreCase)
                ? KeepsWhitespace().IsMatch(style)
                : keepsLines;
            if (!Normalize(node, keeps)) return false;

            switch (node.Name)
            {
                case "ul" or "ol":
                    NormalizeList(node);
                    break;
                case "td" or "th" or "caption" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                    FlattenToLines(node);
                    break;
                case "table" or "thead" or "tbody" or "tfoot" or "tr" or "blockquote" or "html" or "body"
                    or "script" or "style" or "head" or "div" or "hr":
                    break;
                case "li" when parent.Name is "ul" or "ol":
                    break;
                // Everything else that holds, or is, a block: a section, a definition list, the <b>
                // Google Docs puts around a whole document, an element of a site's own.
                case "p" when !node.Children.Any(HasBlock):
                    break;
                default:
                    if (HasBlock(node)) node.Name = "div";
                    break;
            }
        }
        return true;
    }

    /// <summary>A list directly inside a list, as Google Docs and Outlook write one, joins the item above it.</summary>
    private static void NormalizeList(HtmlNode list)
    {
        var items = new List<HtmlNode>();
        foreach (var child in list.Children)
        {
            if (child.Name == "li") items.Add(child);
            else if (child.Name.Length == 0 && string.IsNullOrWhiteSpace(child.Text)) continue;
            else if (child.Name is "ul" or "ol" && items.Count > 0) items[^1].Children.Add(child);
            else items.Add(new HtmlNode { Name = "li", Children = { child } });
        }
        list.Children = items;
    }

    /// <summary>Blocks inside a table cell or heading, which hold only text here, become lines.</summary>
    private static void FlattenToLines(HtmlNode node)
    {
        if (!node.Children.Any(HasBlock)) return;
        var flat = new List<HtmlNode>();
        Flatten(node.Children);
        while (flat.Count > 0 && flat[^1].Name == "br") flat.RemoveAt(flat.Count - 1);
        node.Children = flat;

        void Flatten(List<HtmlNode> children)
        {
            foreach (var child in children)
            {
                if (!HasBlock(child)) { flat.Add(child); continue; }
                NewLine();
                if (IsEmptyLineNode(child)) flat.Add(new HtmlNode { Name = "br" });
                else Flatten(child.Children);
                NewLine();
            }
        }

        void NewLine()
        {
            while (flat.Count > 0 && flat[^1].Name.Length == 0 && string.IsNullOrWhiteSpace(flat[^1].Text))
                flat.RemoveAt(flat.Count - 1);
            if (flat.Count > 0 && flat[^1].Name != "br") flat.Add(new HtmlNode { Name = "br" });
        }
    }

    /// <summary>
    /// A picture's address is one only the page it came from can use, and a picture on the web
    /// would be loaded by everyone who opens the message. The ordinary paste leaves them out too.
    /// What held only a picture goes with it: a paragraph would be left as an empty line, and a
    /// link as its bare address.
    /// </summary>
    private static bool RemovePictures(HtmlNode parent)
    {
        bool removed = false;
        for (int i = parent.Children.Count - 1; i >= 0; i--)
        {
            var child = parent.Children[i];
            bool gone = child.Name == "img"
                || (RemovePictures(child) && child.Name is not ("td" or "th" or "tr" or "table")
                    && string.IsNullOrWhiteSpace(ExpectedText(child)));
            if (gone) parent.Children.RemoveAt(i);
            removed |= gone;
        }
        return removed;
    }

    // ── Space between paragraphs ─────────────────────────────────────────────

    /// <summary>
    /// Paragraphs and lists that a page sets apart with a margin get an empty line between them.
    /// The editor's paragraphs have no margin (#1130), so the space would otherwise be lost and
    /// the paragraphs of an ordinary web page would run together. Where the page already has an
    /// empty line, and above a heading, which brings its own space, nothing is added. QuickMail's
    /// message page says when a message's lines had no margin
    /// (<see cref="MessageBodyHtmlBuilder.TightLinesCss"/>).
    /// </summary>
    private static void AddMarginGaps(List<HtmlNode> siblings)
    {
        var result = new List<HtmlNode>(siblings.Count);
        HtmlNode? spaced = null; // the last block, while its space below is still owed
        foreach (var node in siblings)
        {
            if (node.Name.Length == 0 && string.IsNullOrWhiteSpace(node.Text)) { result.Add(node); continue; }
            if (node.Name is "div" or "blockquote" or "html" or "body") AddMarginGaps(node.Children);

            bool empty = IsEmptyLineNode(node);
            if (spaced != null && !empty && node.Name != "br" && node.Name is not ['h', >= '1' and <= '6'])
                result.Add(new HtmlNode { Name = "p", Children = { new HtmlNode { Name = "br" } } });
            result.Add(node);
            spaced = node.Name is "p" or "ul" or "ol" && !empty && HasBottomMargin(node.Style) ? node : null;
        }
        siblings.Clear();
        siblings.AddRange(result);
    }

    /// <summary>False only when the style says the space below is zero: a browser's default is not.</summary>
    private static bool HasBottomMargin(string? style)
    {
        string? bottom = null;
        foreach (var declaration in (style ?? string.Empty).Split(';'))
        {
            int colon = declaration.IndexOf(':', StringComparison.Ordinal);
            if (colon < 0) continue;
            var sides = declaration[(colon + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (sides.Length == 0) continue;
            bottom = declaration[..colon].Trim().ToLowerInvariant() switch
            {
                "margin" => sides.Length >= 3 ? sides[2] : sides[0],
                "margin-bottom" or "margin-block-end" => sides[0],
                "margin-block" => sides[^1],
                _ => bottom,
            };
        }
        if (bottom is null) return true;
        var number = new string(bottom.TakeWhile(c => char.IsAsciiDigit(c) || c is '.' or '-').ToArray());
        return !double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) || n > 0;
    }

    /// <summary>A paragraph or div holding nothing but white space and line breaks.</summary>
    private static bool IsEmptyLineNode(HtmlNode node)
    {
        return node.Name is "p" or "div" && OnlyBreaks(node.Children);

        static bool OnlyBreaks(List<HtmlNode> nodes) => nodes.All(n =>
            n.Name == "br"
            || (n.Name.Length == 0 && string.IsNullOrWhiteSpace(WebUtility.HtmlDecode(n.Text)))
            || (n.Name is "span" or "b" or "strong" or "i" or "em" or "u" or "font" && OnlyBreaks(n.Children)));
    }

    // ── The text, for checking and for the text editors ──────────────────────

    /// <summary>What the HTML says, with a break wherever a page would show one.</summary>
    private static string ExpectedText(HtmlNode node)
    {
        var sb = new StringBuilder();
        Append(node);
        return sb.ToString();

        void Append(HtmlNode n)
        {
            if (n.Name is "script" or "style" or "head") return;
            if (n.Name.Length == 0) { sb.Append(WebUtility.HtmlDecode(n.Text)); return; }
            if (n.Name == "br") { sb.Append('\n'); return; }
            bool apart = LineElements.Contains(n.Name) || n.Name is "td" or "th";
            if (apart) sb.Append('\n');
            foreach (var child in n.Children) Append(child);
            if (apart) sb.Append('\n');
        }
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
                case Paragraph { Tag: TagHr }:
                    yield return string.Empty;
                    break;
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

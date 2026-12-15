using System.Net;
using System.Text;

using static TheIdeaPlace.Editor.EditorDocument;

namespace TheIdeaPlace.Editor;

/// <summary>
/// Plain text from the editor's paragraphs: the text/plain part of a message written with
/// formatting. One line is one line: each paragraph is a line of its own, an empty paragraph
/// one empty line, each list item and table row a line, so a body of text keeps its line count
/// on the way to plain text. The exceptions are a paragraph holding nothing but pictures with
/// no description, which gives no line, and a table row whose cells are all empty, which gives
/// none either. A quote gets "&gt; " in front of each line, the way plain-text mail has always marked
/// quoted text.
/// </summary>
internal static class EditorPlainText
{
    public static string Write(IReadOnlyList<RichParagraph> paragraphs)
    {
        var lines = new List<string>();
        AddLines(lines, Build(paragraphs, marksEveryLine: true), quoteDepth: 0);
        return string.Join("\n", lines);
    }

    /// <summary>
    /// The text with every line ended by a line feed alone: a carriage return and line feed
    /// together, or a carriage return on its own, becomes one line feed. The Windows edit
    /// control hands its text back with both; everything the editor gives an app has one.
    /// </summary>
    public static string WithLineFeeds(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        return text.Contains('\r', StringComparison.Ordinal)
            ? text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n')
            : text;
    }

    // ───────────────────────────── plain text → HTML ───────────────────────────

    /// <summary>
    /// Plain text as HTML: a paragraph for each line, the text escaped, each paragraph on a line
    /// of its own, and an empty line written as <c>&lt;p&gt;&lt;br /&gt;&lt;/p&gt;</c>. No text at
    /// all gives no HTML at all.
    ///
    /// <para>With <paramref name="quoteMarks"/>, lines that begin with "&gt;", the way plain-text
    /// mail marks quoted text, become a real blockquote, one inside another for each mark, and
    /// the marks (with one space after them) are taken off the text. Without it every line is
    /// plain text, marks and all.</para>
    ///
    /// <para>This is the one reader of a plain body going to HTML: the app's message window
    /// calls it too, and a test pins what it gives. In it, a line of only spaces is a paragraph
    /// of spaces, not an empty line; a carriage return on its own is not a line end, and stays
    /// in the line; and the result ends with a line end.</para>
    /// </summary>
    public static string ToHtml(string? text, bool quoteMarks)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;

        var unified = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (!quoteMarks) return ParagraphsHtml(unified);

        var parsed = unified.Split('\n').Select(line =>
        {
            var prefix = MarkdownEditing.QuotePrefixLength(line, out int depth);
            return (Depth: depth, Text: line[prefix..]);
        }).ToList();
        if (parsed.All(l => l.Depth == 0)) return ParagraphsHtml(unified);

        var sb = new StringBuilder(text.Length + 64);
        int open = 0;
        int i = 0;
        while (i < parsed.Count)
        {
            // A run of lines at one quote depth is written as paragraphs at that depth.
            int depth = parsed[i].Depth;
            var run = new List<string>();
            while (i < parsed.Count && parsed[i].Depth == depth)
                run.Add(parsed[i++].Text);

            for (; open < depth; open++) sb.Append("<blockquote>\n");
            for (; open > depth; open--) sb.Append("</blockquote>\n");
            sb.Append(ParagraphsHtml(string.Join("\n", run)));
        }
        for (; open > 0; open--) sb.Append("</blockquote>\n");
        return sb.ToString();
    }

    private static string ParagraphsHtml(string text)
    {
        var sb = new StringBuilder(text.Length + 32);
        foreach (var line in text.Split('\n'))
        {
            if (line.Length == 0) { sb.Append(EditorHtml.EmptyParagraphHtml).Append('\n'); continue; }
            sb.Append("<p>").Append(WebUtility.HtmlEncode(line)).Append("</p>\n");
        }
        return sb.ToString();
    }

    /// <param name="quoteDepth">
    /// How many quotes the blocks are inside. Each line gets all its quote marks at once, where
    /// it is made: marking every line again at each level out made a deeply nested quote take
    /// time that grew with its depth times its length.
    /// </param>
    private static void AddLines(List<string> lines, IEnumerable<Block> blocks, int quoteDepth)
    {
        string? marks = null;
        foreach (var block in blocks)
        {
            EditorWork.Add(1);
            if (block is Quote quote)
            {
                AddLines(lines, quote.Blocks, quoteDepth + 1);
                continue;
            }
            int first = lines.Count;
            if (IsEmptyLine(block))
            {
                lines.AddRange(Enumerable.Repeat(string.Empty, EmptyLineCount((Para)block)));
            }
            else if (block is Para para && para.Tag is not TagHr && !IsPreTag(para.Tag))
            {
                // Line by line at its line breaks, so two in a row keep their empty line:
                // the text from HTML below merges runs of blank lines.
                lines.AddRange(ParagraphLines(para));
            }
            else if (block is Para pre && IsPreTag(pre.Tag))
            {
                lines.AddRange(InlinesPlainText(pre.Inlines).Split('\n'));
            }
            else
            {
                var html = new StringBuilder();
                EditorHtml.EmitBlock(html, block);
                var text = HtmlToText(html.ToString());
                // A list item or table row is a line; blank lines here are only spacing.
                lines.AddRange(text.Split('\n').Where(l => l.Length > 0));
            }
            if (quoteDepth == 0) continue;
            // An empty line in a quote is a bare mark, with no space after it.
            marks ??= string.Concat(Enumerable.Repeat("> ", quoteDepth));
            for (int n = first; n < lines.Count; n++)
                lines[n] = lines[n].Length == 0 ? marks[..^1] : marks + lines[n];
            EditorWork.Add((long)(lines.Count - first) * (1 + marks.Length)); // each line, and the marks put in front of it
        }
    }

    /// <summary>
    /// A paragraph's lines: the text between its line breaks, each with its link addresses and
    /// picture descriptions. A paragraph whose only content is a picture with no description
    /// gives no line, as the picture is gone.
    /// </summary>
    private static List<string> ParagraphLines(Para p)
    {
        var segments = new List<List<Inline>> { new() };
        foreach (var inline in p.Inlines)
        {
            if (inline is Break) segments.Add([]);
            else segments[^1].Add(inline);
        }
        var lines = new List<string>();
        foreach (var segment in segments)
        {
            EditorWork.Add(1);
            var html = new StringBuilder();
            EditorHtml.EmitInlines(html, segment, p.Bold);
            var text = HtmlToText(html.ToString());
            lines.AddRange(text.Length == 0 ? [string.Empty] : text.Split('\n'));
        }
        if (lines.All(l => l.Length == 0) && p.Inlines.Any(ContainsPicture)) return [];
        return lines;
    }

    // ───────────────────────────── HTML → text ─────────────────────────────────

    /// <summary>
    /// Readable text from the HTML <see cref="EditorHtml"/> writes, in one forward scan: a link
    /// whose text differs from its address reads "text (address)", a described picture
    /// "[Image: description]", a list item starts with its bullet or number, and table cells are
    /// separated by tabs.
    /// </summary>
    private static string HtmlToText(string html)
    {
        EditorWork.Add(html.Length);
        if (html.Length == 0) return string.Empty;

        var sb = new StringBuilder(html.Length);
        // Stack of list contexts: counter < 0 means unordered, >= 0 is the next ordinal.
        var listStack = new Stack<int>();
        int linkTextStart = -1;
        string? linkHref = null;
        int preDepth = 0;
        // True when the last thing written was a line break written by a tag (<br />, </p>).
        bool tagBreakLast = false;
        int i = 0;

        while (i < html.Length)
        {
            var c = html[i];
            if (c != '<')
            {
                // The one source line break straight after a tag's break (<br />\n, </p>\n) is
                // markup layout, not content. Line breaks in the text itself still pass through.
                if (tagBreakLast && preDepth == 0 && c is '\n' or '\r')
                {
                    i += c == '\r' && i + 1 < html.Length && html[i + 1] == '\n' ? 2 : 1;
                    tagBreakLast = false;
                    continue;
                }
                tagBreakLast = false;
                sb.Append(c);
                i++;
                continue;
            }

            int end = html.IndexOf('>', i + 1);
            if (end < 0) { sb.Append(html, i, html.Length - i); break; }

            var tag = html.Substring(i + 1, end - i - 1);
            i = end + 1;
            int lengthBeforeTag = sb.Length;

            var isClosing = tag.StartsWith('/');
            var name = TagName(tag);

            switch (name)
            {
                case "script" or "style" or "head" when !isClosing:
                    // Skip the element's entire content.
                    var close = html.IndexOf("</" + name, i, StringComparison.OrdinalIgnoreCase);
                    if (close < 0) { i = html.Length; break; }
                    var closeEnd = html.IndexOf('>', close);
                    i = closeEnd < 0 ? html.Length : closeEnd + 1;
                    break;

                case "br":
                    sb.Append('\n');
                    break;

                case "hr":
                    AppendBlockBreak(sb);
                    sb.Append("----------\n");
                    break;

                case "p" or "div" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6"
                     or "table" or "blockquote" or "pre":
                    AppendBlockBreak(sb);
                    if (name == "pre") preDepth = isClosing ? Math.Max(0, preDepth - 1) : preDepth + 1;
                    break;

                case "tr":
                    if (isClosing) sb.Append('\n');
                    break;

                case "td" or "th":
                    if (isClosing) sb.Append('\t');
                    break;

                case "ul":
                    if (isClosing) { if (listStack.Count > 0) listStack.Pop(); AppendBlockBreak(sb); }
                    else listStack.Push(-1);
                    break;

                case "ol":
                    if (isClosing) { if (listStack.Count > 0) listStack.Pop(); AppendBlockBreak(sb); }
                    else listStack.Push(1);
                    break;

                case "li":
                    if (isClosing) break;
                    if (sb.Length > 0 && sb[^1] != '\n') sb.Append('\n');
                    if (listStack.Count > 0 && listStack.Peek() >= 0)
                    {
                        var n = listStack.Pop();
                        listStack.Push(n + 1);
                        sb.Append(n).Append(". ");
                    }
                    else
                    {
                        sb.Append("• ");
                    }
                    break;

                case "a":
                    if (!isClosing)
                    {
                        linkHref = ExtractAttribute(tag, "href");
                        linkTextStart = sb.Length;
                    }
                    else if (linkHref != null && linkTextStart >= 0)
                    {
                        var text = sb.ToString(linkTextStart, sb.Length - linkTextStart).Trim();
                        var decodedHref = WebUtility.HtmlDecode(linkHref);
                        // No check of the scheme here: the only links in this HTML are ones the
                        // writer made from addresses EditorAddress.Safe allowed (see Build).
                        if (decodedHref.Length > 0
                            && !string.Equals(text, decodedHref, StringComparison.OrdinalIgnoreCase)
                            && !string.Equals("mailto:" + text, decodedHref, StringComparison.OrdinalIgnoreCase))
                        {
                            sb.Append(" (").Append(decodedHref).Append(')');
                        }
                        linkHref = null;
                        linkTextStart = -1;
                    }
                    break;

                case "img":
                    var alt = ExtractAttribute(tag, "alt");
                    if (!string.IsNullOrWhiteSpace(alt))
                        sb.Append("[Image: ").Append(WebUtility.HtmlDecode(alt)).Append(']');
                    break;
            }

            // A tag that writes nothing (</a>) leaves the flag as it was.
            if (sb.Length != lengthBeforeTag)
                tagBreakLast = sb[^1] == '\n';
        }

        var decoded = WebUtility.HtmlDecode(sb.ToString());
        return CollapseWhitespace(decoded);
    }

    private static string TagName(string tag)
    {
        int start = tag.StartsWith('/') ? 1 : 0;
        int end = start;
        while (end < tag.Length && char.IsLetterOrDigit(tag[end])) end++;
        // Lower case because the names are compared with lower-case literals.
#pragma warning disable CA1308
        return tag[start..end].ToLowerInvariant();
#pragma warning restore CA1308
    }

    private static string? ExtractAttribute(string tag, string attribute)
    {
        var idx = tag.IndexOf(attribute + "=", StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return null;
        // Word-boundary check so data-href= doesn't match href=.
        if (idx > 0 && (char.IsLetterOrDigit(tag[idx - 1]) || tag[idx - 1] == '-')) return null;
        int v = idx + attribute.Length + 1;
        if (v >= tag.Length) return null;
        char quote = tag[v];
        if (quote is '"' or '\'')
        {
            int endQuote = tag.IndexOf(quote, v + 1);
            return endQuote < 0 ? tag[(v + 1)..] : tag[(v + 1)..endQuote];
        }
        int endSpace = tag.IndexOf(' ', v);
        return endSpace < 0 ? tag[v..] : tag[v..endSpace];
    }

    private static void AppendBlockBreak(StringBuilder sb)
    {
        if (sb.Length == 0) return;
        if (sb[^1] != '\n') { sb.Append("\n\n"); return; }
        if (sb.Length == 1 || sb[^2] != '\n') sb.Append('\n');
    }

    /// <summary>Trims each line's trailing whitespace and collapses three or more newlines in a row to two.</summary>
    private static string CollapseWhitespace(string text)
    {
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var sb = new StringBuilder(text.Length);
        int blankRun = 0;
        foreach (var raw in lines)
        {
            var line = raw.TrimEnd();
            if (line.Length == 0)
            {
                blankRun++;
                if (blankRun > 1) continue;
            }
            else
            {
                blankRun = 0;
            }
            sb.Append(line).Append('\n');
        }
        return sb.ToString().Trim('\n');
    }
}

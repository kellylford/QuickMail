using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace QuickMail.Services;

/// <summary>
/// The few things the HTML editor can hold that standard Markdown has no form for, read back from
/// the forms <see cref="Helpers.RichTextDocumentConverter.ToMarkdown"/> writes (#1360), so a switch
/// from HTML to Markdown and back keeps the message as it was. Each form is ordinary Markdown text
/// that another Markdown program shows sensibly, and each only ever produces elements the compose
/// pipeline already produces (<c>&lt;p&gt;</c>, <c>&lt;br /&gt;</c>, <c>&lt;img&gt;</c> with a
/// numeric width and height); nothing here lets Markdown text choose an attribute, an element or a
/// URL, so the strict-CSP rendering and the sanitizer see nothing new.
/// <list type="bullet">
/// <item><b>Empty lines.</b> One blank line separates two blocks, as in all Markdown; each blank
/// line beyond that is one empty line (an empty paragraph, as Enter makes in the HTML editor). Blank
/// lines at the start and end, and inside a quote (written "&gt;"), are empty lines too.</item>
/// <item><b>A line break at the end of a paragraph or heading</b> (Shift+Enter with nothing after
/// it) is a space and a backslash at the end of its last line, the CommonMark hard-break mark. A line holding
/// only a backslash at the start of a paragraph is a line break there.</item>
/// <item><b>A line break inside a heading</b>: ATX headings are one line, so each line of the
/// heading is written as its own heading line ending in a space and a backslash, and lines of one level that
/// follow each other with no blank line between are joined back into one heading.</item>
/// <item><b>A line break inside a table cell</b> is <c>&lt;br&gt;</c>, as GitHub writes it. With
/// HTML disabled that is otherwise literal text; here it becomes a line break, only in a cell.</item>
/// <item><b>A table with no header row</b> is written with an empty one, which is dropped.</item>
/// <item><b>A picture's size</b> is the last part of the picture's title, "120x80" (or
/// "no description, 120x80"; no other title): it becomes <c>width</c> and <c>height</c>, and leaves the title.</item>
/// </list>
/// Underline is Markdig's own emphasis extra, <c>++text++</c>, which renders as <c>&lt;ins&gt;</c>.
/// </summary>
internal static partial class ComposeMarkdownExtension
{
    /// <summary>Applies the rules above to a document parsed from <paramref name="source"/>.</summary>
    public static void Process(MarkdownDocument document, string source)
    {
        var lines = new LineIndex(source);
        AddEmptyLines(document, lines, isDocument: true);
        FixLineBreaks(document, source, lines);
        foreach (var table in document.Descendants<Table>())
            FixTable(table);
        foreach (var image in document.Descendants<LinkInline>().Where(l => l.IsImage).ToList())
            ApplyPictureSize(image);
    }

    /// <summary>Registers the renderer for <see cref="EmptyLineBlock"/>.</summary>
    public static void SetupRenderer(HtmlRenderer renderer)
    {
        if (!renderer.ObjectRenderers.Contains<EmptyLineRenderer>())
            renderer.ObjectRenderers.Insert(0, new EmptyLineRenderer());
    }

    // ── Empty lines ─────────────────────────────────────────────────────────

    /// <summary>An empty line: written as the HTML editor writes one.</summary>
    internal sealed class EmptyLineBlock() : LeafBlock(null);

    private sealed class EmptyLineRenderer : HtmlObjectRenderer<EmptyLineBlock>
    {
        protected override void Write(HtmlRenderer renderer, EmptyLineBlock obj) =>
            renderer.EnsureLine().WriteLine(Helpers.RichTextDocumentConverter.EmptyParagraphHtml);
    }

    private static void AddEmptyLines(ContainerBlock container, LineIndex lines, bool isDocument)
    {
        // Containers first, while the children are still only what the parser made.
        foreach (var child in container.ToList())
        {
            switch (child)
            {
                case QuoteBlock quote: AddEmptyLines(quote, lines, isDocument: false); break;
                case ListBlock list:
                    foreach (var item in list.OfType<ListItemBlock>()) AddEmptyLines(item, lines, isDocument: false);
                    break;
            }
        }

        var children = container.ToList();
        bool edges = container is MarkdownDocument or QuoteBlock;
        if (children.Count == 0)
        {
            if (!edges) return;
            // Nothing but empty lines: the document's every line, or the quote's every ">" line.
            int count = isDocument
                ? lines.Count
                : lines.LineOf(LastNonSpace(lines.Source, container.Span)) - container.Line + 1;
            // An empty document is one empty line in the editor already; the HTML stays empty.
            if (isDocument && lines.Source.Trim().Length == 0 && count <= 1) return;
            for (int i = 0; i < count; i++) container.Add(new EmptyLineBlock());
            return;
        }

        int Insert(int index, int count)
        {
            for (int i = 0; i < count; i++) container.Insert(index, new EmptyLineBlock());
            return Math.Max(count, 0);
        }

        // Between two blocks: one blank line separates them; each one more is an empty line.
        for (int i = children.Count - 1; i > 0; i--)
        {
            int gap = StartLine(children[i], lines) - EndLine(children[i - 1], lines) - 1;
            if (gap > 1) Insert(container.IndexOf(children[i]), gap - 1);
        }

        if (!edges) return;
        int start = isDocument ? 0 : container.Line;
        Insert(0, StartLine(children[0], lines) - start);
        int end = isDocument ? lines.Count - 1 : lines.LineOf(LastNonSpace(lines.Source, container.Span));
        int trailing = end - EndLine(children[^1], lines);
        for (int i = 0; i < trailing; i++) container.Add(new EmptyLineBlock());
    }

    /// <summary>The block's first line (a setext heading's <see cref="Block.Line"/> is its underline).</summary>
    private static int StartLine(Block block, LineIndex lines) =>
        block.Span.Start >= 0 && block.Span.Start < lines.Source.Length ? lines.LineOf(block.Span.Start) : block.Line;

    /// <summary>The last line with any of the block's text on it (blank lines a list item takes in don't count).</summary>
    private static int EndLine(Block block, LineIndex lines)
    {
        if (block.Span.IsEmpty || block.Span.End < block.Span.Start) return block.Line;
        return lines.LineOf(LastNonSpace(lines.Source, block.Span));
    }

    private static int LastNonSpace(string source, SourceSpan span)
    {
        int end = Math.Min(span.End, source.Length - 1);
        for (int i = end; i >= span.Start && i >= 0; i--)
            if (!char.IsWhiteSpace(source[i])) return i;
        return Math.Max(span.Start, 0);
    }

    private sealed class LineIndex
    {
        private readonly List<int> _starts = [0];

        public LineIndex(string source)
        {
            Source = source;
            for (int i = 0; i < source.Length; i++)
                if (source[i] == '\n') _starts.Add(i + 1);
        }

        public string Source { get; }

        public int Count => _starts.Count;

        public int LineOf(int offset)
        {
            int index = _starts.BinarySearch(offset);
            return index >= 0 ? index : ~index - 1;
        }

        public string Line(int line)
        {
            int start = _starts[line];
            int end = line + 1 < _starts.Count ? _starts[line + 1] - 1 : Source.Length;
            return Source[start..end].TrimEnd('\r');
        }
    }

    // ── Line breaks ─────────────────────────────────────────────────────────

    private static void FixLineBreaks(ContainerBlock container, string source, LineIndex lines)
    {
        for (int i = 0; i < container.Count; i++)
        {
            switch (container[i])
            {
                case HeadingBlock heading when !heading.IsSetext:
                    // "### a\" then "### b" on the very next line: one heading of two lines.
                    while (i + 1 < container.Count
                           && container[i + 1] is HeadingBlock next && !next.IsSetext
                           && next.Level == heading.Level
                           && next.Line == heading.Line + LinesIn(heading, lines)
                           && EndsWithBreakMark(lines.Line(next.Line - 1))
                           && TrimBreakMark(heading.Inline))
                    {
                        heading.Inline!.AppendChild(new LineBreakInline { IsHard = true });
                        MoveInlines(next, heading);
                        container.RemoveAt(i + 1);
                        heading.SetData(JoinedLinesKey, LinesIn(heading, lines) + 1);
                    }
                    FinishBlockBreaks(heading, lines.Line(heading.Line + LinesIn(heading, lines) - 1));
                    break;

                case ParagraphBlock paragraph:
                    // A first line that is only a backslash: the paragraph starts with a line break.
                    // (From the paragraph's start, so a list marker or "> " before it doesn't count.)
                    if (FirstLineFrom(source, paragraph.Span.Start) == "\\"
                        && paragraph.Inline?.FirstChild is LiteralInline lead
                        && !lead.IsFirstCharacterEscaped && lead.Content.ToString() == "\\")
                        lead.Remove();
                    FinishBlockBreaks(paragraph, lines.Line(EndLine(paragraph, lines)));
                    break;

                case Table:
                    break; // a cell's line breaks are <br> (FixTable)

                case ContainerBlock inner:
                    FixLineBreaks(inner, source, lines);
                    break;
            }
        }
    }

    private static string FirstLineFrom(string source, int start)
    {
        if (start < 0 || start >= source.Length) return string.Empty;
        int end = source.IndexOf('\n', start);
        return (end < 0 ? source[start..] : source[start..end]).Trim();
    }

    private const string JoinedLinesKey = "QuickMail.HeadingLines";

    private static int LinesIn(HeadingBlock heading, LineIndex lines) =>
        heading.GetData(JoinedLinesKey) is int n ? n : 1;

    /// <summary>
    /// A backslash ending the block's last line is a line break there. The editor draws a line for
    /// a block's last line break, a browser doesn't, so one more is written for it, as
    /// <see cref="Helpers.RichTextDocumentConverter.ToHtml"/> does.
    /// </summary>
    private static void FinishBlockBreaks(LeafBlock block, string lastLine)
    {
        if (block.Inline is null) return;
        if (EndsWithBreakMark(lastLine) && TrimBreakMark(block.Inline))
            block.Inline.AppendChild(new LineBreakInline { IsHard = true });
        if (block.Inline.LastChild is LineBreakInline)
        {
            block.Inline.AppendChild(new LineBreakInline { IsHard = true });
            // Markdig writes no <br> for a break that is last in its block.
            block.Inline.AppendChild(new LiteralInline(string.Empty));
        }
    }

    /// <summary>
    /// True when the line ends in a backslash that escapes nothing (an odd number of them) with a
    /// space before it, or the backslash is all the line holds. The space keeps "C:\Temp\" typed in
    /// Markdown as text.
    /// </summary>
    private static bool EndsWithBreakMark(string line)
    {
        var trimmed = line.TrimEnd();
        int i = trimmed.Length - 1;
        while (i >= 0 && trimmed[i] == '\\') i--;
        int n = trimmed.Length - 1 - i;
        return n % 2 == 1 && (i < 0 || char.IsWhiteSpace(trimmed[i]));
    }

    /// <summary>Takes the break mark off the end of the inline text; false when it isn't there.</summary>
    private static bool TrimBreakMark(ContainerInline? inline)
    {
        if (inline?.LastChild is not LiteralInline literal) return false;
        var text = literal.Content.ToString();
        if (!text.EndsWith('\\') || (text.Length == 1 && literal.IsFirstCharacterEscaped)) return false;
        var rest = text[..^1].TrimEnd();
        if (rest.Length == 0) literal.Remove();
        else literal.Content = new Markdig.Helpers.StringSlice(rest);
        return true;
    }

    private static void MoveInlines(LeafBlock from, LeafBlock to)
    {
        if (from.Inline is null || to.Inline is null) return;
        while (from.Inline.FirstChild is { } child)
        {
            child.Remove();
            to.Inline.AppendChild(child);
        }
    }

    // ── Tables ──────────────────────────────────────────────────────────────

    private static void FixTable(Table table)
    {
        // A table with no header row is written with an empty one (pipe tables require it).
        if (table.Count > 0 && table[0] is TableRow { IsHeader: true } header
            && header.OfType<TableCell>().All(c => c.Descendants<ParagraphBlock>().All(p => p.Inline?.FirstChild is null)))
            table.RemoveAt(0);

        foreach (var cell in table.Descendants<TableCell>())
        {
            foreach (var literal in cell.Descendants<LiteralInline>().ToList())
                SplitCellBreaks(literal);
            // A cell keeps a break at its end (the editor draws it, and a cell's HTML says so),
            // but Markdig writes no <br> for a break last in its block.
            foreach (var paragraph in cell.Descendants<ParagraphBlock>())
                if (paragraph.Inline?.LastChild is LineBreakInline)
                    paragraph.Inline.AppendChild(new LiteralInline(string.Empty));
        }
    }

    [GeneratedRegex(@"<br\s*/?>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CellBreak();

    private static void SplitCellBreaks(LiteralInline literal)
    {
        var text = literal.Content.ToString();
        // An escaped "\<br>" is the words, not a break: an escape is only ever the first character.
        int from = literal.IsFirstCharacterEscaped ? 1 : 0;
        var matches = CellBreak().Matches(text).Where(m => m.Index >= from).ToList();
        if (matches.Count == 0) return;
        int at = 0;
        foreach (var m in matches)
        {
            if (m.Index > at) literal.InsertBefore(new LiteralInline(text[at..m.Index]));
            literal.InsertBefore(new LineBreakInline { IsHard = true });
            at = m.Index + m.Length;
        }
        if (at < text.Length) literal.InsertBefore(new LiteralInline(text[at..]));
        literal.Remove();
    }

    // ── Picture size ────────────────────────────────────────────────────────

    // Only the two titles the editor's Markdown writes: a size, or "no description" and a size. A
    // title someone writes themselves, such as "Screenshot, 1920x1080", stays a title.
    [GeneratedRegex(@"^(?:(?<rest>no description),\s*)?(?<w>[1-9][0-9]{0,4})x(?<h>[1-9][0-9]{0,4})$", RegexOptions.CultureInvariant)]
    private static partial Regex SizeTitle();

    /// <summary>The title a picture is written with: its other title, then its size.</summary>
    public static string? PictureTitle(string? title, int? width, int? height)
    {
        if (width is not > 0 || height is not > 0) return title;
        var size = string.Create(CultureInfo.InvariantCulture, $"{width}x{height}");
        return string.IsNullOrEmpty(title) ? size : $"{title}, {size}";
    }

    private static void ApplyPictureSize(LinkInline image)
    {
        if (image.Title is not { Length: > 0 } title) return;
        var m = SizeTitle().Match(title);
        if (!m.Success) return;
        var attributes = image.GetAttributes();
        attributes.AddProperty("width", m.Groups["w"].Value);
        attributes.AddProperty("height", m.Groups["h"].Value);
        attributes.AddProperty("style", "max-width: 100%; height: auto;");
        image.Title = m.Groups["rest"].Success && m.Groups["rest"].Value.Length > 0 ? m.Groups["rest"].Value : null;
    }
}

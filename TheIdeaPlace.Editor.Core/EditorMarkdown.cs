using System.Text;

using static TheIdeaPlace.Editor.EditorDocument;

namespace TheIdeaPlace.Editor;

/// <summary>
/// Markdown from the editor's paragraphs: what a message written with formatting becomes when
/// the user switches to writing it as Markdown.
/// </summary>
internal static class EditorMarkdown
{
    public static string Write(IReadOnlyList<RichParagraph> paragraphs)
    {
        var sb = new StringBuilder();
        var blocks = Build(paragraphs, marksEveryLine: true);
        long padding = MaxTablePaddingWritten;
        LimitTablePadding(blocks, ref padding);
        EmitBlocks(sb, blocks);
        return sb.ToString().Trim('\n');
    }

    /// <summary>
    /// Marks the tables whose short rows there is no allowance left to fill out
    /// (<see cref="EditorDocument.MaxTablePaddingWritten"/>), in the order they are written. A table whose
    /// rows are all one width needs nothing, and is never marked.
    /// </summary>
    private static void LimitTablePadding(List<Block> blocks, ref long left)
    {
        foreach (var block in blocks)
        {
            EditorWork.Add(1);
            switch (block)
            {
                case Quote quote:
                    LimitTablePadding(quote.Blocks, ref left);
                    break;

                case ListBlock list:
                    foreach (var item in list.Items) LimitTablePadding(item, ref left);
                    break;

                case TableBlock table:
                    int columns = 0;
                    foreach (var row in table.Rows) columns = Math.Max(columns, row.Count);
                    // The first row is written at full width whatever happens: it is the header.
                    long empty = 0;
                    for (int r = 1; r < table.Rows.Count; r++) empty += columns - table.Rows[r].Count;
                    EditorWork.Add(2L * table.Rows.Count);
                    if (empty <= left) left -= empty;
                    else table.PadsShortRows = false;
                    break;
            }
        }
    }

    private static void EmitBlocks(StringBuilder sb, IEnumerable<Block> blocks)
    {
        foreach (var block in blocks)
        {
            EditorWork.Add(1);
            EmitBlock(sb, block);
        }
    }

    /// <summary>
    /// A quote is its content's Markdown with "&gt; " in front of every line.
    /// Blank lines become a bare "&gt;" so a quote of several paragraphs reads back as
    /// one quote; a list or a nested quote inside it just gains the marker.
    /// </summary>
    private static void EmitQuote(StringBuilder sb, Quote quote)
    {
        foreach (var line in QuoteLines(quote))
        {
            EditorWork.Add(1 + line.Marks); // a line, and each mark written in front of it
            for (int n = 0; n < line.Marks; n++) sb.Append("> ");
            sb.Append(line.Text).Append('\n');
        }
        sb.Append('\n');
    }

    /// <summary>One line of a quote: <see cref="Text"/> with "&gt; " in front of it <see cref="Marks"/> times.</summary>
    private readonly record struct QuoteLine(int Marks, string Text);

    /// <summary>
    /// The quote's lines, each still apart from its marks. A quote inside a quote hands its
    /// lines up and each gains a mark, so the text of a line is written once however deep it
    /// is: writing every line again at each level out made a deeply nested quote take time
    /// that grew with its depth times its length.
    /// </summary>
    private static List<QuoteLine> QuoteLines(Quote quote)
    {
        // The content's lines: its own (no marks yet) and those of quotes inside it.
        var inner = new List<(bool Nested, QuoteLine Line)>();
        var part = new StringBuilder();
        foreach (var block in quote.Blocks)
        {
            if (block is Quote nested)
            {
                foreach (var line in QuoteLines(nested))
                {
                    EditorWork.Add(1); // a line handed up one level
                    inner.Add((true, line));
                }
                inner.Add((false, new QuoteLine(0, string.Empty))); // the blank line after a quote
                continue;
            }
            part.Clear();
            EmitBlock(part, block);
            if (part.Length == 0) continue;
            // Every block's Markdown ends at a line end, so its lines are those before the last one.
            foreach (var text in part.ToString(0, part.Length - 1).Split('\n'))
                inner.Add((false, new QuoteLine(0, text)));
        }

        // Blank lines at the start and end are not part of the quote.
        int start = 0;
        int end = inner.Count;
        while (start < end && IsBlank(inner[start])) start++;
        while (end > start && IsBlank(inner[end - 1])) end--;

        var lines = new List<QuoteLine>(Math.Max(1, end - start));
        if (start == end) lines.Add(new QuoteLine(0, ">"));
        for (int i = start; i < end; i++)
        {
            var (isNested, line) = inner[i];
            lines.Add(isNested ? line with { Marks = line.Marks + 1 }
                : line.Text.Length == 0 ? new QuoteLine(0, ">")
                : new QuoteLine(1, line.Text));
        }
        return lines;

        static bool IsBlank((bool Nested, QuoteLine Line) entry) => !entry.Nested && entry.Line.Text.Length == 0;
    }

    private static void EmitBlock(StringBuilder sb, Block block)
    {
        switch (block)
        {
            case Para p:
                var tag = p.Tag;
                if (tag == TagHr) { sb.Append("---\n\n"); return; }
                if (IsPreTag(tag))
                {
                    sb.Append("```").Append(FenceLanguage(PreLanguageOf(tag))).Append('\n')
                      .Append(InlinesPlainText(p.Inlines)).Append("\n```\n\n");
                    return;
                }
                var prefix = tag switch
                {
                    "H1" => "# ",
                    "H2" => "## ",
                    "H3" => "### ",
                    "H4" => "#### ",
                    "H5" => "##### ",
                    "H6" => "###### ",
                    _ => string.Empty,
                };
                sb.Append(prefix);
                EmitInlines(sb, p.Inlines, p.Bold, string.Empty);
                sb.Append("\n\n");
                break;

            case ListBlock list:
                EmitList(sb, list, string.Empty);
                break;

            case TableBlock table:
                EmitTable(sb, table);
                break;

            case Quote quote:
                EmitQuote(sb, quote);
                break;
        }
    }

    /// <summary>
    /// A list's Markdown: each item's marker and content and a line end, then a line end.
    ///
    /// <para>Lines after an item's first are indented to its marker's width ("1. " needs three
    /// spaces) for nested content to read back, and a list inside an item is indented by every
    /// item it is inside. Each line gets all of that when it is written, here, with
    /// <paramref name="outer"/> the indent of the items this list is inside. Each item used to
    /// indent the finished text of the lists inside it, so the text of an item in a list
    /// sixty-four deep was copied several times at every one of the levels around it.</para>
    /// </summary>
    private static void EmitList(StringBuilder sb, ListBlock list, string outer)
    {
        int n = 1;
        foreach (var item in list.Items)
        {
            EditorWork.Add(1 + outer.Length); // an item, and the indent written after its line end
            var marker = list.Numbered ? $"{n}. " : "- ";
            n++;
            sb.Append(marker);
            var own = new string(' ', marker.Length);
            if (item.Count != 1 || item[0] is not Para only)
            {
                EmitListItem(sb, item, outer + own);
            }
            else if (outer.Length == 0)
            {
                EmitInlines(sb, only.Inlines, only.Bold, own);
            }
            else
            {
                var line = new StringBuilder();
                EmitInlines(line, only.Inlines, only.Bold, own);
                AppendIndented(sb, line.ToString(), outer);
            }
            sb.Append('\n').Append(outer);
        }
        sb.Append('\n').Append(outer);
    }

    /// <summary>
    /// A list item of several blocks, every line after its first indented by
    /// <paramref name="indent"/>. A nested list directly after a paragraph joins with a single
    /// line end (a blank line would make the list loose); other neighbors keep the blank line
    /// between them. Each block's Markdown is taken without the line ends before and after it.
    /// </summary>
    private static void EmitListItem(StringBuilder sb, List<Block> item, string indent)
    {
        var part = new StringBuilder();
        for (int i = 0; i < item.Count; i++)
        {
            bool isList = item[i] is ListBlock;
            if (i > 0)
            {
                sb.Append('\n').Append(indent);
                if (!isList || item[i - 1] is ListBlock) sb.Append('\n').Append(indent);
            }
            if (item[i] is ListBlock nested)
            {
                int start = sb.Length;
                EmitList(sb, nested, indent);
                // The line ends that end the list are not part of the item. Every line end in
                // the list was written with this indent after it, so the list ends with a line
                // end and exactly this indent only where a line end is the last thing in it. (A
                // deeper indent is this one and more spaces: the character before is a space.)
                while (sb.Length - start > indent.Length && EndsWithLineEndAnd(sb, indent))
                    sb.Length -= indent.Length + 1;
            }
            else
            {
                part.Clear();
                EmitBlock(part, item[i]);
                AppendIndented(sb, part.ToString().Trim('\n'), indent);
            }
        }
    }

    /// <summary>Appends the text with the indent after each of its line ends.</summary>
    private static void AppendIndented(StringBuilder sb, string text, string indent)
    {
        EditorWork.Add(text.Length); // the characters copied
        int from = 0;
        while (true)
        {
            int lineEnd = text.IndexOf('\n', from);
            if (lineEnd < 0) break;
            sb.Append(text, from, lineEnd + 1 - from).Append(indent);
            EditorWork.Add(indent.Length);
            from = lineEnd + 1;
        }
        sb.Append(text, from, text.Length - from);
    }

    private static bool EndsWithLineEndAnd(StringBuilder sb, string indent)
    {
        int at = sb.Length - indent.Length;
        if (at < 1 || sb[at - 1] != '\n') return false;
        for (int i = 0; i < indent.Length; i++)
        {
            if (sb[at + i] != indent[i]) return false;
        }
        return true;
    }

    private static void EmitTable(StringBuilder sb, TableBlock table)
    {
        var rows = table.Rows;
        if (rows.Count == 0) return;

        var cellTexts = rows
            .Select(r => r.Select(CellMarkdown).ToList())
            .ToList();
        int columns = cellTexts.Max(r => r.Count);
        if (columns == 0) return;

        // A row at this width: its cells, then empty ones for those it does not have.
        void AppendRow(List<string> cells, int width)
        {
            EditorWork.Add(1 + width); // a row, and each cell written
            sb.Append("| ");
            for (int i = 0; i < width; i++)
            {
                if (i > 0) sb.Append(" | ");
                if (i < cells.Count) sb.Append(cells[i]);
            }
            sb.Append(" |\n");
        }

        // The first row is the header (pipe tables require one); its alignment
        // drives the delimiter row. Both are as wide as the widest row.
        AppendRow(cellTexts[0], columns);
        var delimiters = Enumerable.Range(0, columns).Select(i =>
        {
            var cell = i < rows[0].Count ? rows[0][i] : null;
            return CellInfo(cell).Align switch
            {
                "center" => ":---:",
                "right" => "---:",
                "left" => ":---",
                _ => "---",
            };
        });
        sb.Append("| ").AppendJoin(" | ", delimiters).Append(" |\n");
        // Every other row is as wide too, unless the body has no allowance left for the
        // empty cells that takes (MaxTablePaddingWritten): then a row has the cells it has.
        for (int r = 1; r < cellTexts.Count; r++)
            AppendRow(cellTexts[r], table.PadsShortRows ? columns : Math.Max(1, cellTexts[r].Count));
        sb.Append('\n');
    }

    private static string CellMarkdown(Cell cell)
    {
        var sb = new StringBuilder();
        EmitInlines(sb, cell.Paragraph.Inlines, cell.Paragraph.Bold, string.Empty);
        return sb.ToString().Replace('\n', ' ').Replace("|", "\\|", StringComparison.Ordinal).Trim();
    }

    /// <summary>
    /// The Markdown for one picture, as <see cref="Write"/> writes it inside a document: the
    /// description in the brackets, the address after it, and a title of "no description" for a
    /// picture that has none (an empty pair of brackets is a decorative picture).
    /// </summary>
    public static string Picture(EditorImage image)
    {
        // Through the document writer itself, not a copy of its rule: the address goes through
        // the same allow list, and a picture whose address is refused is written as the
        // writer writes it.
        var paragraph = new RichParagraph();
        paragraph.Runs.Add(new RichRun(RichBody.ObjectChar, Image: image));
        return Write(new[] { paragraph }).TrimEnd('\n', '\r');
    }

    private static void AppendPicture(StringBuilder sb, EditorImage image)
    {
        EditorWork.Add(image.Src.Length + (image.Alt?.Length ?? 0)); // the characters written
        sb.Append("![").Append((image.Alt ?? string.Empty).Replace("]", @"\]", StringComparison.Ordinal)).Append("](")
          .Append(Destination(image.Src));
        if (image.Alt is null)
            sb.Append(" \"").Append(NoDescriptionTitle).Append('"');
        sb.Append(')');
    }

    private static void EmitInlines(StringBuilder sb, List<Inline> inlines, bool baselineBold, string continuationPrefix)
    {
        foreach (var inline in inlines)
        {
            EditorWork.Add(inline is TextRun counted ? 1 + counted.Text.Length : 1);
            switch (inline)
            {
                case Break:
                    sb.Append('\n').Append(continuationPrefix);
                    break;

                case Picture { Image: var image }:
                    AppendPicture(sb, image);
                    break;

                case TextRun run:
                    bool bold = run.Bold && !baselineBold;
                    string marker = run.Code ? "`"
                        : (bold, run.Italic) switch
                        {
                            (true, true) => "***",
                            (true, false) => "**",
                            (false, true) => "*",
                            _ => string.Empty,
                        };
                    var strike = run.Strike ? "~~" : string.Empty;
                    // Underline has no Markdown form: the text passes through unstyled.
                    // Words that look like a Markdown image stay words: "![x](cid:y)" typed in a
                    // message must not become a picture after a switch to Markdown.
                    var text = run.Text.Replace("![", @"!\[", StringComparison.Ordinal);
                    if (marker.Length > 0 || strike.Length > 0)
                    {
                        // Emphasis markers don't survive leading or trailing spaces.
                        var trimmed = text.Trim();
                        if (trimmed.Length == 0) { sb.Append(text); break; }
                        var leading = text[..(text.Length - text.TrimStart().Length)];
                        var trailing = text[(leading.Length + trimmed.Length)..];
                        sb.Append(leading).Append(strike).Append(marker)
                          .Append(trimmed)
                          .Append(marker).Append(strike).Append(trailing);
                    }
                    else
                    {
                        sb.Append(text);
                    }
                    break;

                case Link link:
                    var inner = new StringBuilder();
                    EmitInlines(inner, link.Inlines, baselineBold, continuationPrefix);
                    var url = link.Href ?? string.Empty;
                    EditorWork.Add(inner.Length + url.Length); // the link's text copied in, and its address, written each time
                    if (url.Length == 0)
                        sb.Append(inner);
                    else if (string.Equals(inner.ToString(), url, StringComparison.Ordinal))
                        sb.Append(url); // a bare address stays bare
                    else
                        sb.Append('[').Append(inner).Append("](").Append(Destination(url)).Append(')');
                    break;
            }
        }
    }

    /// <summary>
    /// A link's or picture's address as the destination between the parentheses. An address
    /// holding a space, a parenthesis, an angle bracket, a backslash or a control character is
    /// written in the angle-bracket form, with the characters that would end that form early
    /// (angle brackets, a backslash, line ends) percent-encoded, so no address can close the
    /// destination before its end or start another construct after it.
    ///
    /// <para>A departure from the converter this one is otherwise held equal to, which writes a
    /// link's address with only ")" percent-encoded and a picture's exactly as it is.</para>
    /// </summary>
    private static string Destination(string address)
    {
        bool plain = true;
        foreach (char c in address)
        {
            if (c is ' ' or '(' or ')' or '<' or '>' or '\\' || char.IsControl(c)) { plain = false; break; }
        }
        if (plain) return address;

        var sb = new StringBuilder(address.Length + 8).Append('<');
        foreach (char c in address)
        {
            sb.Append(c switch
            {
                '<' => "%3C",
                '>' => "%3E",
                '\\' => "%5C",
                '\r' => "%0D",
                '\n' => "%0A",
                _ => c.ToString(),
            });
        }
        return sb.Append('>').ToString();
    }

    /// <summary>
    /// The language to write after a code fence's opening marks: none when it holds white space
    /// or a backtick, which would end the fence line's language early or stop the line from
    /// opening a fence at all. (A departure: the converter this one is otherwise held equal to
    /// writes whatever the language is.)
    /// </summary>
    private static string FenceLanguage(string? language) =>
        language is null || language.Any(c => c == '`' || char.IsWhiteSpace(c)) ? string.Empty : language;
}

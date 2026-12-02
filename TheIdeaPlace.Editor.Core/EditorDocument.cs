using System.Text;

namespace TheIdeaPlace.Editor;

/// <summary>
/// A message body as nested blocks, the shape HTML and Markdown have: a quote holds blocks, a
/// list holds items that hold blocks, a table holds rows of cells. The editor's own document is
/// flat (<see cref="RichParagraph"/>), so the converters (<see cref="EditorHtml"/>,
/// <see cref="EditorMarkdown"/>, <see cref="EditorPlainText"/>) read HTML into this tree and
/// flatten it, and build this tree from the flat list before writing.
///
/// <para>Every rule here was ported from the app's first converter, which went through a WPF
/// document, and is held to it by tests that compare the two on a corpus of bodies. Where a rule
/// looks odd, it is the rule a message written or read before this converter existed already
/// follows; change one only together with the corpus. The few places these converters depart
/// from that one on purpose (hostile mail it is not safe on) each say so where they do, and
/// have tests of their own.</para>
/// </summary>
internal static class EditorDocument
{
    public const string TagPre = "PRE";
    public const string TagHr = "HR";

    /// <summary>
    /// Markdown has no way to write a picture without alt text (<c>![](…)</c> is the decorative
    /// one), so a picture nobody has described is written with this title and read back as
    /// undescribed.
    /// </summary>
    public const string NoDescriptionTitle = "no description";

    internal abstract class Block;

    /// <summary>
    /// A paragraph. <see cref="Tag"/> says what kind when it is more than text: "H1" to "H6",
    /// "PRE" or "PRE:language", "HR".
    /// </summary>
    internal sealed class Para : Block
    {
        public string? Tag { get; set; }

        /// <summary>
        /// True when the paragraph is bold as a whole (a heading, a header cell), so its runs do
        /// not say so again.
        /// </summary>
        public bool Bold { get; set; }

        public List<Inline> Inlines { get; } = [];
    }

    internal sealed class ListBlock : Block
    {
        public bool Numbered { get; set; }

        /// <summary>Each item is the blocks it holds.</summary>
        public List<List<Block>> Items { get; } = [];
    }

    internal sealed class Quote : Block
    {
        public List<Block> Blocks { get; } = [];
    }

    internal sealed class TableBlock : Block
    {
        public List<List<Cell>> Rows { get; } = [];

        /// <summary>
        /// True when Markdown writes a row shorter than the widest with empty cells up to its
        /// width, as it always has. False for a table there is no allowance left to do that
        /// for (<see cref="MaxTablePaddingWritten"/>): its rows after the first are then
        /// written with the cells they have.
        /// </summary>
        public bool PadsShortRows { get; set; } = true;
    }

    /// <summary>A table cell. <see cref="Tag"/> is "TH" or "TD", then ":L", ":C" or ":R" when it has an alignment.</summary>
    internal sealed class Cell(string tag, Para paragraph)
    {
        public string Tag { get; } = tag;
        public Para Paragraph { get; } = paragraph;
    }

    internal abstract class Inline
    {
        /// <summary>
        /// What a piece counts as at the least. Many thousand tiny pieces cost far more to hold
        /// and write than their length says.
        /// </summary>
        protected const int LeastLength = 16;

        /// <summary>
        /// The most characters any of the three writers writes for this piece: its own text and
        /// addresses at their length, and the markup the longest form puts around them. It is
        /// what the reader charges the piece as (see <c>ReadBudget</c> in
        /// <see cref="EditorHtml"/>), so a new kind of piece has to say what it is written as
        /// before it can be read at all. Characters a form has to escape are counted as the
        /// several they are written as (<see cref="EscapedLength"/>). A link's address is written again
        /// after every line break inside the link, which the reader charges where it adds the
        /// line break.
        /// </summary>
        public abstract long WrittenLength { get; }
    }

    internal sealed class TextRun(string text) : Inline
    {
        public string Text { get; set; } = text;
        public bool Bold { get; set; }
        public bool Italic { get; set; }
        public bool Underline { get; set; }
        public bool Strike { get; set; }
        public bool Code { get; set; }

        /// <summary>
        /// The text and the elements HTML writes around it, the longest form: strong, em, u,
        /// del and code, each with its closing tag. Markdown's marks come to ten at most.
        /// </summary>
        public override long WrittenLength =>
            EscapedLength(Text) + Math.Max(LeastLength,
                (Bold ? "<strong></strong>".Length : 0) + (Italic ? "<em></em>".Length : 0) + (Underline ? "<u></u>".Length : 0)
                + (Strike ? "<del></del>".Length : 0) + (Code ? "<code></code>".Length : 0));
    }

    internal sealed class Break : Inline
    {
        /// <summary>HTML writes the longest form, "&lt;br /&gt;" and a line end.</summary>
        public override long WrittenLength => LeastLength + 1;
    }

    internal sealed class Picture(EditorImage image) : Inline
    {
        public EditorImage Image { get; } = image;

        /// <summary>The longer of the HTML element and the Markdown picture.</summary>
        public override long WrittenLength
        {
            get
            {
                long html = "<img src=\"\" />".Length + EscapedLength(Image.Src);
                if (Image.Alt is not null) html += " alt=\"\"".Length + EscapedLength(Image.Alt);
                if (Image.Width is > 0 && Image.Height is > 0)
                    html += " width=\"\" height=\"\" style=\"max-width: 100%; height: auto;\"".Length
                        + Digits(Image.Width.Value) + Digits(Image.Height.Value);
                // The address may be put in angle brackets; a picture with no description gets a title saying so.
                long markdown = "![](<>)".Length + EscapedLength(Image.Src)
                    + (Image.Alt is { } alt ? EscapedLength(alt) : " \"\"".Length + NoDescriptionTitle.Length);
                return Math.Max(html, markdown);
            }
        }

        private static int Digits(int positive)
        {
            int digits = 1;
            while (positive >= 10) { positive /= 10; digits++; }
            return digits;
        }
    }

    /// <summary>A link. <see cref="Href"/> is null when the address was missing or not one to keep.</summary>
    internal sealed class Link : Inline
    {
        public string? Href { get; set; }
        public List<Inline> Inlines { get; } = [];

        /// <summary>
        /// The address and the anchor HTML writes around the link's content, the longest form
        /// (Markdown's brackets come to six at most). What the link holds is counted piece by
        /// piece. A link with no address is written as its content alone.
        /// </summary>
        public override long WrittenLength =>
            Href is { Length: > 0 } ? Math.Max(LeastLength, "<a href=\"\"></a>".Length) + EscapedLength(Href) : 0;
    }

    /// <summary>
    /// The most characters any writer writes for this text or address: its length, and more for
    /// each character a writer writes as several. HTML writes an ampersand as five, an angle
    /// bracket as four, a quotation mark as six, an apostrophe as five, a character from 160 to
    /// 255 as six, and a character outside the basic plane (two units here) as up to nine.
    /// Markdown writes a backslash in an address as three and puts a backslash before a bar or
    /// a square bracket. Counting these is what makes the read's allowance a limit on what is
    /// written, and not only on what is held: an address made of ampersands is charged as the
    /// five characters each is written as.
    /// </summary>
    internal static long EscapedLength(string text)
    {
        long extra = 0;
        foreach (char c in text)
        {
            extra += c switch
            {
                '&' => 4,
                '<' or '>' => 3,
                '"' => 5,
                '\'' => 4,
                '\\' => 2,
                '|' or '[' or ']' => 1,
                >= (char)160 and <= (char)255 => 5,
                _ => char.IsSurrogate(c) ? 4 : 0,
            };
        }
        return text.Length + extra;
    }

    /// <summary>True when the tag marks a code block ("PRE" or "PRE:language").</summary>
    public static bool IsPreTag(string? tag) =>
        tag is not null && (tag == TagPre || tag.StartsWith(TagPre + ":", StringComparison.Ordinal));

    /// <summary>The fence language of a "PRE:language" tag, or null for a plain "PRE".</summary>
    public static string? PreLanguageOf(string? tag) =>
        tag is not null && tag.StartsWith(TagPre + ":", StringComparison.Ordinal)
            ? tag[(TagPre.Length + 1)..]
            : null;

    /// <summary>The text of the inlines with a line feed for each line break; pictures give nothing.</summary>
    public static string InlinesPlainText(IEnumerable<Inline> inlines)
    {
        var sb = new StringBuilder();
        foreach (var inline in inlines)
        {
            EditorWork.Add(1);
            switch (inline)
            {
                case Break: sb.Append('\n'); break;
                case TextRun run: sb.Append(run.Text); break;
                case Link link: sb.Append(InlinesPlainText(link.Inlines)); break;
            }
        }
        return sb.ToString();
    }

    public static bool ContainsPicture(Inline inline) => inline switch
    {
        Picture => true,
        Link link => link.Inlines.Any(ContainsPicture),
        _ => false,
    };

    /// <summary>
    /// A paragraph with nothing in it but white space or a line break: an empty line. Not a rule,
    /// heading or code block, which are content however short, and not a paragraph holding a picture.
    /// </summary>
    public static bool IsEmptyLine(Block block) =>
        block is Para p
        && p.Tag is not { Length: > 0 }
        && !p.Inlines.Any(ContainsPicture)
        && string.IsNullOrWhiteSpace(InlinesPlainText(p.Inlines));

    /// <summary>
    /// How many empty lines an empty paragraph is, as the editor draws it: one, and one more for
    /// each line break in it.
    /// </summary>
    public static int EmptyLineCount(Para p) => 1 + CountLineBreaks(p.Inlines);

    private static int CountLineBreaks(IEnumerable<Inline> inlines) => inlines.Sum(i => i switch
    {
        Break => 1,
        Link link => CountLineBreaks(link.Inlines),
        _ => 0,
    });

    /// <summary>
    /// The paragraph's last inline if it is a line break, looking past empty or blank text after
    /// it. A line break inside a link does not count: only the paragraph's own inlines are looked at.
    /// </summary>
    public static Break? LastLineBreak(List<Inline> inlines)
    {
        for (int i = inlines.Count - 1; i >= 0; i--)
        {
            EditorWork.Add(1);
            if (inlines[i] is Break lineBreak) return lineBreak;
            if (inlines[i] is not TextRun run || !string.IsNullOrWhiteSpace(run.Text)) return null;
        }
        return null;
    }

    /// <summary>A cell's tag as (header cell, CSS alignment or null).</summary>
    public static (bool IsHeader, string? Align) CellInfo(Cell? cell)
    {
        if (cell is null) return (false, null);
        var parts = cell.Tag.Split(':');
        bool header = parts[0] == "TH";
        string? align = parts.Length > 1 ? parts[1] switch
        {
            "L" => "left",
            "C" => "center",
            "R" => "right",
            _ => null,
        } : null;
        return (header, align);
    }

    // ─────────────────────────── blocks → paragraphs ─────────────────────────

    public static List<RichParagraph> Flatten(IEnumerable<Block> blocks)
    {
        var output = new List<RichParagraph>();
        int tables = 0;
        FlattenBlocks(blocks, quote: 0, RichListKind.None, listLevel: -1, output, ref tables);
        return output;
    }

    private static void FlattenBlocks(IEnumerable<Block> blocks, int quote, RichListKind list, int listLevel,
        List<RichParagraph> output, ref int tables)
    {
        foreach (var block in blocks)
        {
            EditorWork.Add(1);
            switch (block)
            {
                case Para p:
                    var paragraph = FromPara(p);
                    paragraph.QuoteDepth = quote;
                    if (listLevel >= 0)
                    {
                        paragraph.List = list;
                        paragraph.ListLevel = Math.Min(listLevel, MaxListLevel);
                    }
                    output.Add(paragraph);
                    break;

                case ListBlock l:
                    var kind = l.Numbered ? RichListKind.Numbered : RichListKind.Bullet;
                    foreach (var item in l.Items)
                        FlattenBlocks(item, quote, kind, listLevel + 1, output, ref tables);
                    break;

                case Quote q:
                    // A quote starts its own structure: the editor has no list item that holds a quote.
                    FlattenBlocks(q.Blocks, Math.Min(quote + 1, MaxQuoteDepth), RichListKind.None, -1, output, ref tables);
                    break;

                case TableBlock table:
                    int id = tables++;
                    int rowIndex = 0;
                    foreach (var row in table.Rows)
                    {
                        // A row with no cells leaves nothing in the editor; counting it would give
                        // the rows either side of it the same mark, and they would come back as one.
                        if (row.Count == 0) continue;
                        foreach (var cell in row)
                        {
                            var cellParagraph = new RichParagraph { Table = id, Row = rowIndex, QuoteDepth = quote };
                            var tag = cell.Tag.Split(':');
                            cellParagraph.HeaderCell = tag[0] == "TH";
                            cellParagraph.CellAlign = tag.Length > 1 && tag[1] is "L" or "C" or "R" ? tag[1] : null;
                            AddRuns(cellParagraph.Runs, cell.Paragraph.Inlines, cell.Paragraph.Bold, link: null);
                            output.Add(cellParagraph);
                        }
                        rowIndex++;
                    }
                    break;
            }
        }
    }

    private static RichParagraph FromPara(Para p)
    {
        var result = new RichParagraph();
        var tag = p.Tag;
        if (tag == TagHr)
        {
            result.Rule = true;
            result.Runs.Add(new RichRun(RichBody.RuleText));
            return result;
        }
        if (IsPreTag(tag))
        {
            result.Pre = true;
            result.PreLanguage = PreLanguageOf(tag);
            var text = PreText(p.Inlines);
            if (text.Length > 0) result.Runs.Add(new RichRun(text, Code: true));
            return result;
        }
        if (tag is { Length: 2 } && tag[0] == 'H' && tag[1] is >= '1' and <= '6')
            result.Heading = tag[1] - '0';
        AddRuns(result.Runs, p.Inlines, p.Bold, link: null);
        return result;
    }

    private static void AddRuns(List<RichRun> target, List<Inline> inlines, bool baselineBold, string? link)
    {
        var joiner = new RunJoiner(target);
        AddRuns(joiner, inlines, baselineBold, link);
        joiner.Finish();
    }

    private static void AddRuns(RunJoiner target, List<Inline> inlines, bool baselineBold, string? link)
    {
        foreach (var inline in inlines)
        {
            EditorWork.Add(inline is TextRun counted ? 1 + counted.Text.Length : 1);
            switch (inline)
            {
                case Break:
                    target.Add(new RichRun(RichBody.LineBreak));
                    break;

                case Picture picture:
                    target.Add(new RichRun(RichBody.ObjectChar, Link: link, Image: picture.Image));
                    break;

                case TextRun run when run.Text.Length > 0:
                    target.AddText(new RichRun(
                        RichBody.Clean(run.Text),
                        Bold: run.Bold && !baselineBold,
                        Italic: run.Italic,
                        Underline: run.Underline,
                        Strike: run.Strike,
                        Code: run.Code,
                        Link: link));
                    break;

                case Link hyperlink:
                    AddRuns(target, hyperlink.Inlines, baselineBold, string.IsNullOrEmpty(hyperlink.Href) ? link : hyperlink.Href);
                    break;
            }
        }
    }

    /// <summary>
    /// Adds runs to a paragraph, joining a text run to the one before when nothing but the text
    /// differs. The joined text is gathered and made into a string once, when the next run that
    /// does not join arrives: joining string to string each time made a paragraph of many
    /// thousand same-format pieces (as hostile HTML can be) take time that grew with the square
    /// of their number.
    /// </summary>
    private sealed class RunJoiner(List<RichRun> target)
    {
        private RichRun? _open;
        private StringBuilder? _more;

        public void AddText(RichRun run)
        {
            if (_open is not null && _open.SameFormatAs(run))
            {
                (_more ??= new StringBuilder(_open.Text)).Append(run.Text);
                EditorWork.Add(run.Text.Length); // the characters joined on
                return;
            }
            Finish();
            _open = run;
        }

        /// <summary>A line break or a picture, which nothing joins to.</summary>
        public void Add(RichRun run)
        {
            Finish();
            target.Add(run);
        }

        public void Finish()
        {
            if (_open is null) return;
            target.Add(_more is null ? _open : _open with { Text = _more.ToString() });
            _open = null;
            _more = null;
        }
    }

    /// <summary>A code block's text as the editor holds it: its line breaks as the editor's own.</summary>
    private static string PreText(List<Inline> inlines)
    {
        var sb = new StringBuilder();
        foreach (var inline in inlines)
        {
            EditorWork.Add(1);
            switch (inline)
            {
                case Break: sb.Append('\v'); break;
                case TextRun run: sb.Append(RichBody.Clean(run.Text)); break;
                case Link link: sb.Append(PreText(link.Inlines)); break;
            }
        }
        return sb.ToString();
    }

    // ─────────────────────────── paragraphs → blocks ─────────────────────────

    /// <summary>
    /// How deep HTML elements may nest. Deeper than this is flattened to this depth: every walk
    /// over a document calls itself once per level, so a body nested many thousand deep (which
    /// only hostile mail is) would otherwise end the process.
    /// </summary>
    public const int MaxDepth = 256;

    /// <summary>
    /// How deep a quote may nest; deeper paragraphs are kept, at this depth. Markdown and plain
    /// text write a mark for every level in front of every line of a quote, so the depth is
    /// also how many times over a quote of short lines can grow when it is written. The
    /// converter these are otherwise held equal to has no limit, and writes a line a thousand
    /// quotes deep with a thousand marks.
    /// </summary>
    public const int MaxQuoteDepth = 64;

    /// <summary>How deep a list may nest; deeper items are kept, at this level.</summary>
    public const int MaxListLevel = 64;

    /// <summary>
    /// How many levels of nesting one body may have written in front of its lines, all told:
    /// each line counts once for every quote it is in and every list level it is at. Markdown
    /// and plain text write two characters or more per level per line, so without a limit a
    /// megabyte of one-character lines sixty-four quotes deep is written as a hundred and
    /// thirty megabytes. Half a million is far past any real message (a thousand lines ten
    /// quotes deep is ten thousand); once a body has used it up, the paragraphs after are
    /// written with no nesting. It applies to Markdown and plain text only: HTML writes an
    /// element where a quote or a list starts and ends, not a mark on every line, and keeps all
    /// its structure. The converter these are otherwise held equal to has no limit.
    /// </summary>
    public const int MaxNestingWritten = 500_000;

    /// <summary>
    /// How many empty cells one body may have written to bring short table rows up to the
    /// width of the widest row, all told. Markdown writes every row of a table at that width,
    /// three characters for each cell a row does not have, so without a limit one row of
    /// fifty thousand cells above twenty-five thousand rows of one cell (under a megabyte of
    /// HTML) is written as nearly four thousand megabytes. A hundred thousand is far past any
    /// real table (a thousand rows that are each twenty cells short is twenty thousand). A
    /// table whose short rows need more than a body has left is written with the first row and
    /// the row of dashes under it at full width, as a table must have, and each row after
    /// with the cells it has, which a reader of such tables fills out with empty cells. It
    /// applies to Markdown only: the other forms write only the cells a row has. The converter
    /// these are otherwise held equal to has no limit.
    /// </summary>
    public const int MaxTablePaddingWritten = 100_000;

    /// <summary>
    /// The quote depth and list level each paragraph is built at: its own, held within the
    /// limits above. A depth or level below zero is read as zero. (The converter these are
    /// otherwise held equal to drops everything from a paragraph with a negative quote depth
    /// on, and never returns from a list item with a negative level.)
    /// </summary>
    private sealed class Nesting
    {
        public int[] Quote { get; }
        public int[] Level { get; }

        /// <param name="marksEveryLine">True for a form that writes each level in front of each line, which <see cref="MaxNestingWritten"/> limits.</param>
        public Nesting(IReadOnlyList<RichParagraph> paragraphs, bool marksEveryLine)
        {
            Quote = new int[paragraphs.Count];
            Level = new int[paragraphs.Count];
            long left = marksEveryLine ? MaxNestingWritten : long.MaxValue;
            for (int i = 0; i < paragraphs.Count; i++)
            {
                EditorWork.Add(1);
                var p = paragraphs[i];
                int quote = Math.Clamp(p.QuoteDepth, 0, MaxQuoteDepth);
                int level = p.List == RichListKind.None ? 0 : Math.Clamp(p.ListLevel, 0, MaxListLevel);
                if (marksEveryLine && quote + level > 0)
                {
                    long lines = LinesOf(p);
                    if ((quote + level) * lines > left)
                    {
                        // As deep as what is left allows for every line of this paragraph.
                        int allowed = (int)(left / lines);
                        quote = Math.Min(quote, allowed);
                        level = Math.Min(level, allowed - quote);
                    }
                    left -= (quote + level) * lines;
                }
                Quote[i] = quote;
                Level[i] = level;
            }
        }

        private static long LinesOf(RichParagraph p)
        {
            long lines = 1;
            foreach (var run in p.Runs)
            {
                EditorWork.Add(run.Text.Length);
                foreach (char c in run.Text)
                    if (c is '\v' or '\n') lines++;
            }
            return lines;
        }
    }

    /// <summary>
    /// The nested blocks the flat paragraphs stand for; never empty. Link and picture addresses
    /// go through <see cref="EditorAddress.Safe"/> here, so no writer writes a link target or a
    /// picture source it refuses. Text is not an address and is not checked: see
    /// <see cref="EditorAddress"/>.
    /// </summary>
    /// <param name="marksEveryLine">
    /// True when the blocks are for Markdown or plain text, which write every level of nesting
    /// in front of every line and are held to <see cref="MaxNestingWritten"/>; false for HTML.
    /// </param>
    public static List<Block> Build(IReadOnlyList<RichParagraph> paragraphs, bool marksEveryLine)
    {
        var blocks = new List<Block>();
        int index = 0;
        Build(paragraphs, new Nesting(paragraphs, marksEveryLine), ref index, depth: 0, blocks);
        if (blocks.Count == 0) blocks.Add(new Para());
        return blocks;
    }

    private static void Build(IReadOnlyList<RichParagraph> ps, Nesting at, ref int i, int depth, List<Block> target)
    {
        while (i < ps.Count)
        {
            EditorWork.Add(1);
            var p = ps[i];
            if (at.Quote[i] < depth) return;
            if (at.Quote[i] > depth)
            {
                var quote = new Quote();
                Build(ps, at, ref i, depth + 1, quote.Blocks);
                if (quote.Blocks.Count > 0) target.Add(quote);
                continue;
            }
            if (p.IsCell) target.Add(BuildTable(ps, at, ref i, depth));
            else if (p.List != RichListKind.None) target.Add(BuildList(ps, at, ref i, depth, level: 0));
            else
            {
                target.Add(BuildPara(p, inHeaderCell: false));
                i++;
            }
        }
    }

    private static ListBlock BuildList(IReadOnlyList<RichParagraph> ps, Nesting at, ref int i, int depth, int level)
    {
        var kind = ps[i].List;
        var list = new ListBlock { Numbered = kind == RichListKind.Numbered };
        while (i < ps.Count)
        {
            EditorWork.Add(1);
            var p = ps[i];
            if (at.Quote[i] != depth || p.IsCell || p.List == RichListKind.None || at.Level[i] < level) break;
            if (at.Level[i] > level)
            {
                // A deeper item belongs inside the item before it.
                var nested = BuildList(ps, at, ref i, depth, level + 1);
                if (list.Items.Count == 0) list.Items.Add([new Para()]);
                list.Items[^1].Add(nested);
                continue;
            }
            if (p.List != kind) break; // a bulleted list straight after a numbered one is its own list
            list.Items.Add([BuildPara(p, inHeaderCell: false)]);
            i++;
        }
        return list;
    }

    private static TableBlock BuildTable(IReadOnlyList<RichParagraph> ps, Nesting at, ref int i, int depth)
    {
        int id = ps[i].Table;
        var table = new TableBlock();
        while (i < ps.Count && ps[i].Table == id && at.Quote[i] == depth)
        {
            EditorWork.Add(1);
            int rowIndex = ps[i].Row;
            var row = new List<Cell>();
            while (i < ps.Count && ps[i].Table == id && ps[i].Row == rowIndex && at.Quote[i] == depth)
            {
                var p = ps[i];
                row.Add(new Cell(
                    (p.HeaderCell ? "TH" : "TD") + (p.CellAlign is null ? string.Empty : ":" + p.CellAlign),
                    BuildPara(p, p.HeaderCell)));
                i++;
            }
            table.Rows.Add(row);
        }
        return table;
    }

    private static Para BuildPara(RichParagraph p, bool inHeaderCell)
    {
        EditorWork.Add(1 + p.Runs.Count);
        if (p.Rule)
        {
            var rule = new Para { Tag = TagHr, Bold = inHeaderCell };
            rule.Inlines.Add(new TextRun(RichBody.RuleText));
            return rule;
        }

        var paragraph = new Para { Bold = inHeaderCell };
        if (p.Pre)
        {
            paragraph.Tag = string.IsNullOrEmpty(p.PreLanguage) ? TagPre : TagPre + ":" + p.PreLanguage;
            var lines = p.Text.Split('\v');
            for (int n = 0; n < lines.Length; n++)
            {
                if (n > 0) paragraph.Inlines.Add(new Break());
                paragraph.Inlines.Add(new TextRun(lines[n]));
            }
            return paragraph;
        }

        if (p.Heading is >= 1 and <= 6)
        {
            paragraph.Tag = "H" + p.Heading;
            paragraph.Bold = true;
        }

        int at = 0;
        while (at < p.Runs.Count)
        {
            var run = p.Runs[at];
            if (run.Link is null)
            {
                AddInline(paragraph.Inlines, run, p);
                at++;
                continue;
            }
            // Everything in a row with the same address is one link. An address that may not be
            // kept leaves the link with none, and its text is then written as text.
            var hyperlink = new Link { Href = EditorAddress.Safe(run.Link, AddressUse.Link) };
            while (at < p.Runs.Count && string.Equals(p.Runs[at].Link, run.Link, StringComparison.Ordinal))
                AddInline(hyperlink.Inlines, p.Runs[at++], p);
            paragraph.Inlines.Add(hyperlink);
        }
        return paragraph;
    }

    private static void AddInline(List<Inline> target, RichRun run, RichParagraph owner)
    {
        if (run.Image is { } image)
        {
            // A picture whose source may not be kept is written as the reader leaves one it
            // refuses: its description in brackets, or nothing when it has none.
            if (EditorAddress.Safe(image.Src, AddressUse.Picture) is { } source)
                target.Add(new Picture(source == image.Src ? image : image with { Src = source }));
            else if (!string.IsNullOrEmpty(image.Alt))
                target.Add(new TextRun($"[{image.Alt}]"));
            return;
        }
        // A run may hold line breaks (text typed with Shift+Enter comes back that way).
        var parts = run.Text.Split('\v');
        for (int n = 0; n < parts.Length; n++)
        {
            if (n > 0) target.Add(new Break());
            if (parts[n].Length == 0) continue;
            target.Add(new TextRun(parts[n])
            {
                // A heading is bold as a whole; its runs do not say so again.
                Bold = run.Bold && owner.Heading == 0 && !owner.HeaderCell,
                Italic = run.Italic,
                Underline = run.Underline,
                Strike = run.Strike,
                Code = run.Code,
            });
        }
    }
}

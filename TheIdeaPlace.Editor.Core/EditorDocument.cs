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
/// follows; change one only together with the corpus.</para>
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
    }

    /// <summary>A table cell. <see cref="Tag"/> is "TH" or "TD", then ":L", ":C" or ":R" when it has an alignment.</summary>
    internal sealed class Cell(string tag, Para paragraph)
    {
        public string Tag { get; } = tag;
        public Para Paragraph { get; } = paragraph;
    }

    internal abstract class Inline;

    internal sealed class TextRun(string text) : Inline
    {
        public string Text { get; set; } = text;
        public bool Bold { get; set; }
        public bool Italic { get; set; }
        public bool Underline { get; set; }
        public bool Strike { get; set; }
        public bool Code { get; set; }
    }

    internal sealed class Break : Inline;

    internal sealed class Picture(EditorImage image) : Inline
    {
        public EditorImage Image { get; } = image;
    }

    /// <summary>A link. <see cref="Href"/> is null when the address was missing or not one to keep.</summary>
    internal sealed class Link : Inline
    {
        public string? Href { get; set; }
        public List<Inline> Inlines { get; } = [];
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
            switch (block)
            {
                case Para p:
                    var paragraph = FromPara(p);
                    paragraph.QuoteDepth = quote;
                    if (listLevel >= 0)
                    {
                        paragraph.List = list;
                        paragraph.ListLevel = listLevel;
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
                    FlattenBlocks(q.Blocks, quote + 1, RichListKind.None, -1, output, ref tables);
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
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case Break:
                    target.Add(new RichRun(RichBody.LineBreak));
                    break;

                case Picture picture:
                    target.Add(new RichRun(RichBody.ObjectChar, Link: link, Image: picture.Image));
                    break;

                case TextRun run when run.Text.Length > 0:
                    Append(target, new RichRun(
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

    /// <summary>Adds a run, joining it to the one before when nothing but the text differs.</summary>
    private static void Append(List<RichRun> target, RichRun run)
    {
        if (target.Count > 0 && target[^1] is { Image: null, IsLineBreak: false } last && last.SameFormatAs(run))
            target[^1] = last with { Text = last.Text + run.Text };
        else
            target.Add(run);
    }

    /// <summary>A code block's text as the editor holds it: its line breaks as the editor's own.</summary>
    private static string PreText(List<Inline> inlines)
    {
        var sb = new StringBuilder();
        foreach (var inline in inlines)
        {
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

    /// <summary>The nested blocks the flat paragraphs stand for; never empty.</summary>
    public static List<Block> Build(IReadOnlyList<RichParagraph> paragraphs)
    {
        var blocks = new List<Block>();
        int index = 0;
        Build(paragraphs, ref index, depth: 0, blocks);
        if (blocks.Count == 0) blocks.Add(new Para());
        return blocks;
    }

    private static void Build(IReadOnlyList<RichParagraph> ps, ref int i, int depth, List<Block> target)
    {
        while (i < ps.Count)
        {
            var p = ps[i];
            if (p.QuoteDepth < depth) return;
            if (p.QuoteDepth > depth)
            {
                var quote = new Quote();
                Build(ps, ref i, depth + 1, quote.Blocks);
                if (quote.Blocks.Count > 0) target.Add(quote);
                continue;
            }
            if (p.IsCell) target.Add(BuildTable(ps, ref i, depth));
            else if (p.List != RichListKind.None) target.Add(BuildList(ps, ref i, depth, level: 0));
            else
            {
                target.Add(BuildPara(p, inHeaderCell: false));
                i++;
            }
        }
    }

    private static ListBlock BuildList(IReadOnlyList<RichParagraph> ps, ref int i, int depth, int level)
    {
        var kind = ps[i].List;
        var list = new ListBlock { Numbered = kind == RichListKind.Numbered };
        while (i < ps.Count)
        {
            var p = ps[i];
            if (p.QuoteDepth != depth || p.IsCell || p.List == RichListKind.None || p.ListLevel < level) break;
            if (p.ListLevel > level)
            {
                // A deeper item belongs inside the item before it.
                var nested = BuildList(ps, ref i, depth, level + 1);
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

    private static TableBlock BuildTable(IReadOnlyList<RichParagraph> ps, ref int i, int depth)
    {
        int id = ps[i].Table;
        var table = new TableBlock();
        while (i < ps.Count && ps[i].Table == id && ps[i].QuoteDepth == depth)
        {
            int rowIndex = ps[i].Row;
            var row = new List<Cell>();
            while (i < ps.Count && ps[i].Table == id && ps[i].Row == rowIndex && ps[i].QuoteDepth == depth)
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
            // Everything in a row with the same address is one link.
            var hyperlink = new Link { Href = run.Link };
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
            target.Add(new Picture(image));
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

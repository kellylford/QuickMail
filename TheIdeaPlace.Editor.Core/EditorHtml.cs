using System.Globalization;
using System.Net;
using System.Text;

using static TheIdeaPlace.Editor.EditorDocument;

namespace TheIdeaPlace.Editor;

/// <summary>
/// The editor's paragraphs from HTML, and HTML from them. The HTML understood is the bounded
/// subset a message body is written in: p, div, h1 to h6, ul/ol/li, blockquote, pre/code, hr,
/// table/tr/th/td, strong/em/u/del/code, a, img, br. Most other elements give the text inside
/// them; a few shapes lose content (a list directly inside a list, a table with no row, the
/// text of a link whose unquoted address ends in "/"), as they always have.
///
/// <para>Scripts, styles and comments are dropped while reading, and a link or picture keeps
/// its address only when <see cref="EditorAddress.Safe"/> allows it, so what is read can be
/// written straight back into a message. Reading never throws, whatever the HTML.</para>
///
/// <para>The rules are those of the converter the app had first, proven equal on a corpus of
/// bodies, except where a comment here says this one departs from it: a link inside a link,
/// which addresses are kept, and how deep elements may nest.</para>
/// </summary>
internal static class EditorHtml
{
    // ───────────────────────────── HTML → paragraphs ───────────────────────────

    /// <summary>
    /// The paragraphs the HTML stands for. HTML with no content at all gives one empty
    /// paragraph; a table whose rows have no cells gives none.
    /// </summary>
    public static List<RichParagraph> Read(string? html)
    {
        var root = HtmlNode.Parse(html ?? string.Empty);
        var blocks = BuildBlocks(root.Children, new CellCopyBudget(html)).ToList();
        if (blocks.Count == 0) blocks.Add(new Para());
        return Flatten(blocks);
    }

    private static IEnumerable<Block> BuildBlocks(List<HtmlNode> nodes, CellCopyBudget cells)
    {
        // Bare inline content between block elements is gathered into a paragraph.
        var pendingInlines = new List<Inline>();

        IEnumerable<Block> FlushPending()
        {
            // Stray whitespace between block elements is layout noise, not content.
            while (pendingInlines.Count > 0
                   && pendingInlines[^1] is TextRun r
                   && string.IsNullOrWhiteSpace(r.Text))
                pendingInlines.RemoveAt(pendingInlines.Count - 1);
            if (pendingInlines.Count == 0) yield break;
            // The <br> that ends a block adds no line in a browser. A bare <br> between blocks
            // (<div>a</div><br><div>b</div>, as older HTML writes a blank line) is therefore one
            // empty paragraph.
            if (pendingInlines[^1] is Break)
            {
                pendingInlines.RemoveAt(pendingInlines.Count - 1);
                if (pendingInlines.Count == 0)
                {
                    yield return new Para();
                    yield break;
                }
            }
            // Trailing whitespace at the end of a block does not render in HTML
            // (the newline before a nested list inside an <li>, say).
            if (pendingInlines[^1] is TextRun lastRun)
                lastRun.Text = lastRun.Text.TrimEnd();
            var p = new Para();
            p.Inlines.AddRange(pendingInlines);
            pendingInlines.Clear();
            yield return p;
        }

        foreach (var node in nodes)
        {
            // A div is looked through for a block among its children.
            EditorWork.Add(node.Name == "div" ? 1 + node.Children.Count : 1);
            switch (node.Name)
            {
                // Much HTML mail wraps everything in divs. A div holding blocks is a
                // container, so the headings, lists and quotes inside it stay blocks
                // instead of running together as one paragraph of text.
                case "div" when node.Children.Any(c => BlockElements.Contains(c.Name)):
                    foreach (var b in FlushPending()) yield return b;
                    foreach (var inner in BuildBlocks(node.Children, cells))
                        yield return inner;
                    break;

                case "p" or "div":
                    foreach (var b in FlushPending()) yield return b;
                    var para = new Para();
                    AddInlines(para.Inlines, node.Children);
                    DropBlockEndBreak(para.Inlines);
                    yield return para;
                    break;

                case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                    foreach (var b in FlushPending()) yield return b;
                    var heading = new Para { Tag = "H" + (node.Name[1] - '0'), Bold = true };
                    AddInlines(heading.Inlines, node.Children);
                    DropBlockEndBreak(heading.Inlines);
                    yield return heading;
                    break;

                case "ul" or "ol":
                    foreach (var b in FlushPending()) yield return b;
                    var list = new ListBlock { Numbered = node.Name == "ol" };
                    foreach (var li in node.Children.Where(c => c.Name == "li"))
                    {
                        var item = BuildBlocks(li.Children, cells).ToList();
                        if (item.Count == 0) item.Add(new Para());
                        list.Items.Add(item);
                    }
                    if (list.Items.Count > 0)
                        yield return list;
                    break;

                case "blockquote":
                    foreach (var b in FlushPending()) yield return b;
                    // A container, not a flag on each paragraph: nested quotes, and
                    // headings or lists inside a quote, all keep their structure.
                    var quote = new Quote();
                    quote.Blocks.AddRange(BuildBlocks(node.Children, cells));
                    if (quote.Blocks.Count > 0)
                        yield return quote;
                    break;

                case "pre":
                    foreach (var b in FlushPending()) yield return b;
                    var fenceLang = FenceLanguageOf(node);
                    var pre = new Para { Tag = string.IsNullOrEmpty(fenceLang) ? TagPre : TagPre + ":" + fenceLang };
                    // <pre> content is whitespace-significant; lines become line breaks.
                    var lines = node.InnerText().TrimEnd('\n').Split('\n');
                    for (int i = 0; i < lines.Length; i++)
                    {
                        if (i > 0) pre.Inlines.Add(new Break());
                        pre.Inlines.Add(new TextRun(lines[i]));
                    }
                    yield return pre;
                    break;

                case "hr":
                    foreach (var b in FlushPending()) yield return b;
                    var rule = new Para { Tag = TagHr };
                    rule.Inlines.Add(new TextRun(RichBody.RuleText));
                    yield return rule;
                    break;

                case "table":
                    foreach (var b in FlushPending()) yield return b;
                    var table = BuildTable(node, cells);
                    if (table != null) yield return table;
                    break;

                case "html" or "body":
                    foreach (var b in FlushPending()) yield return b;
                    foreach (var inner in BuildBlocks(node.Children, cells))
                        yield return inner;
                    break;

                case "script" or "style" or "head":
                    break; // never shown

                default:
                    // Text or inline element at block level: gather it.
                    AddInlines(pendingInlines, [node]);
                    break;
            }
        }

        foreach (var b in FlushPending()) yield return b;
    }

    private static readonly HashSet<string> BlockElements =
        ["p", "div", "h1", "h2", "h3", "h4", "h5", "h6", "ul", "ol", "blockquote", "pre", "hr", "table"];

    /// <summary>
    /// A &lt;br&gt; that ends a block adds no line of its own in a browser: "a&lt;br&gt;" in a
    /// &lt;div&gt; or a &lt;p&gt; is one line, and &lt;p&gt;&lt;br&gt;&lt;/p&gt; one empty line. In
    /// the editor every line break is drawn as a line, so the block's last one is dropped when it
    /// is read. <see cref="Write"/> does the reverse.
    /// </summary>
    private static void DropBlockEndBreak(List<Inline> inlines)
    {
        if (LastLineBreak(inlines) is not { } last) return;
        EditorWork.Add(inlines.Count); // the list is searched for it
        inlines.Remove(last);
    }

    private static string? FenceLanguageOf(HtmlNode preNode)
    {
        var cls = preNode.Children.FirstOrDefault(c => c.Name == "code")?.Class;
        var token = cls?.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(t => t.StartsWith("language-", StringComparison.OrdinalIgnoreCase));
        return token?["language-".Length..];
    }

    private static TableBlock? BuildTable(HtmlNode node, CellCopyBudget cells)
    {
        // Every row under the table, including the rows of a table inside one of its cells.
        var rowNodes = node.Rows();
        if (rowNodes.Count == 0) return null;

        var table = new TableBlock();
        foreach (var (rowNode, insideCell) in rowNodes)
        {
            var row = new List<Cell>();
            foreach (var cellNode in rowNode.Children.Where(c => c.Name is "td" or "th"))
            {
                bool isHeader = cellNode.Name == "th";
                var cp = new Para { Bold = isHeader };
                // A row inside a cell holds text that cell has taken already: only such second
                // and later copies are counted against the limit, never the first.
                AddInlines(new InlineSink(cp.Inlines, insideCell ? cells : null), cellNode.Children, default);
                row.Add(new Cell((isHeader ? "TH" : "TD") + AlignmentOf(cellNode.Style), cp));
            }
            table.Rows.Add(row);
        }
        return table;
    }

    /// <summary>":L", ":C" or ":R" for a cell style that sets text-align, else nothing.</summary>
    private static string AlignmentOf(string? style)
    {
        if (style is null || !style.Contains("text-align", StringComparison.OrdinalIgnoreCase))
            return string.Empty;
        if (style.Contains("center", StringComparison.OrdinalIgnoreCase)) return ":C";
        if (style.Contains("right", StringComparison.OrdinalIgnoreCase)) return ":R";
        if (style.Contains("left", StringComparison.OrdinalIgnoreCase)) return ":L";
        return string.Empty;
    }

    private readonly record struct InlineStyle(
        bool Bold = false, bool Italic = false, bool Underline = false,
        bool Strike = false, bool Code = false);

    /// <summary>
    /// Where inline content is being added: a paragraph's inlines, or the inlines of the link
    /// that is open. One is shared by every level of one <see cref="AddInlines(List{Inline}, List{HtmlNode})"/>
    /// call, so that a link can be closed from inside an element nested in it.
    ///
    /// <para>It is also the one place a piece is added, and so the one place a copy is counted:
    /// nothing reaches a paragraph's inlines except through <see cref="Add"/> and
    /// <see cref="OpenLink"/>, which both go through <see cref="Counted"/>.</para>
    /// </summary>
    private sealed class InlineSink(List<Inline> block, CellCopyBudget? copies = null)
    {
        private Link? _open;
        private string _openHref = string.Empty;

        /// <summary>The inlines being added to: those of the open link, or the block's own.</summary>
        private List<Inline> Target => _open?.Inlines ?? block;

        public bool LinkIsOpen => _open is not null;

        /// <summary>True when the content is a counted copy and nothing more of it can be taken.</summary>
        public bool Full => copies is { Left: <= 0 };

        /// <summary>True at the start of the content and right after a line break.</summary>
        public bool AtLineStart => Target.Count == 0 || Target[^1] is Break;

        /// <summary>Adds a piece of text, a line break or a picture; in a counted copy, only if there is room for it.</summary>
        public void Add(Inline inline)
        {
            if (Counted(inline)) Target.Add(inline);
        }

        /// <param name="written">The address as the HTML has it, which an empty link shows.</param>
        /// <param name="kept">The address the link goes to, or null when it may not be kept.</param>
        public Link OpenLink(string written, string? kept)
        {
            var link = new Link { Href = kept };
            Counted(link);
            block.Add(link);
            _open = link;
            _openHref = written;
            return link;
        }

        /// <summary>Ends the open link; content after this goes to the block again.</summary>
        /// <param name="atItsEnd">
        /// True at the link's own end, where a link with an address and nothing in it is given
        /// its address to show. False when another link starting is what ends it: a link cut
        /// short before it held anything shows nothing, as in a browser.
        /// </param>
        public void CloseLink(bool atItsEnd)
        {
            if (atItsEnd && _open is { Inlines.Count: 0 } && _openHref.Length > 0)
                Add(new TextRun(_openHref));
            _open = null;
        }

        public bool IsOpen(Link link) => ReferenceEquals(_open, link);

        /// <summary>
        /// Counts the piece against what copies may still take, when this content is a copy
        /// (see <see cref="CellCopyBudget"/>), and says whether it is to be added. Every piece
        /// is counted as what it is written as (<see cref="Inline.WrittenLength"/>), whatever
        /// kind it is. With no room left: text is cut to what there is room for, a link keeps
        /// its text and loses its address, and anything else is left out, and after it
        /// everything else is too.
        /// </summary>
        private bool Counted(Inline inline)
        {
            if (copies is null) return true;
            switch (inline)
            {
                case TextRun run:
                    run.Text = copies.Take(run.Text, run.WrittenLength - run.Text.Length);
                    return run.Text.Length > 0;

                case Link link:
                    // A long address that there is no room for does not end the copy: text after it may still fit.
                    if (link.WrittenLength > 0 && !copies.Afford(link.WrittenLength, orNothingMore: false))
                        link.Href = null;
                    return true;

                default:
                    long length = inline.WrittenLength;
                    // The writers end a link at a line break and start it again after, so a
                    // line break inside a link has the link's address written once more.
                    if (inline is Break && _open is not null) length += _open.WrittenLength;
                    return copies.Afford(length, orNothingMore: true);
            }
        }
    }

    /// <summary>
    /// How much one read may copy into table cells a second time. A cell holds everything
    /// inside it, a table inside it included, and that table's rows are rows of the outer table
    /// as well; so what is inside tables nested eighty deep is taken eighty times, and a
    /// megabyte of it becomes eighty.
    ///
    /// <para>The first copy of anything is never counted and never dropped: it is what the
    /// outermost cell around it takes. What is counted is every further copy, taken by the
    /// cells of rows that are themselves inside a cell. Each piece of a copy is counted, where
    /// it is added (<see cref="InlineSink"/>), as the most characters any of the three forms
    /// writes for it (<see cref="Inline.WrittenLength"/>): text with the elements its
    /// formatting is written as, a line break, a picture with its source, description and
    /// size, a link's address with its anchor, and that address again for each line break
    /// inside the link. No piece counts as less than sixteen characters more than it holds,
    /// since many thousand tiny pieces cost far more to hold and write than their length
    /// says.</para>
    ///
    /// <para>The limit is seven times the length of the HTML (and never under 64,000
    /// characters). So the copies, all together, are held and written in no more than seven
    /// times the length of the HTML, beyond what the same content is with no table inside a
    /// table, plus the rows and cells themselves, which are never more than the HTML has.
    /// That holds for each of HTML, Markdown and plain text, counting an escaped character as
    /// one (an ampersand is five in HTML wherever it is, in the first copy too). Past the limit
    /// the inner cells take nothing more, except that a link whose address there is no room for
    /// keeps its text while that still fits. Nothing that appears once in the HTML is lost by
    /// it, since every piece is in the outermost cell around it.</para>
    ///
    /// <para>The limit is met only when the copies come to more than seven times the whole
    /// HTML: content inside more than eight tables, one inside another, with next to no markup
    /// around it (ten tables around nothing but words meet it; five do not), or fewer tables
    /// around content broken into very many tiny pieces. A piece is counted as about what the
    /// HTML itself spent on it, so mail with a few layout tables around its content does not
    /// come near it. The converter this one is otherwise held equal to has no limit.</para>
    /// </summary>
    private sealed class CellCopyBudget(string? html)
    {
        public long Left { get; private set; } = Math.Max(64_000L, 7L * (html?.Length ?? 0));

        /// <summary>True when there is room for a piece written in this many characters, and counts it.</summary>
        /// <param name="orNothingMore">True when a piece there is no room for ends the copies: nothing after it is taken.</param>
        public bool Afford(long length, bool orNothingMore)
        {
            if (Left < length)
            {
                if (orNothingMore) Left = 0;
                return false;
            }
            Left -= length;
            return true;
        }

        /// <summary>The text, or as much of its start as there is still room for.</summary>
        /// <param name="around">What is written around the text, counted with it.</param>
        public string Take(string text, long around)
        {
            if (text.Length == 0) return text;
            Left -= around;
            if (text.Length <= Left)
            {
                Left -= text.Length;
                return text;
            }
            int keep = (int)Math.Max(0, Left);
            // Not half of a character written as a pair.
            if (keep > 0 && char.IsHighSurrogate(text[keep - 1])) keep--;
            Left = 0;
            return text[..keep];
        }
    }

    private static void AddInlines(List<Inline> target, List<HtmlNode> nodes) =>
        AddInlines(new InlineSink(target), nodes, default);

    private static void AddInlines(InlineSink sink, List<HtmlNode> nodes, InlineStyle style)
    {
        foreach (var node in nodes)
        {
            EditorWork.Add(1 + node.Text.Length);
            switch (node.Name)
            {
                case "":
                    if (sink.Full) break;
                    // HTML whitespace: runs of whitespace collapse to one space; a space at the
                    // start of a line (the start of the content or right after a <br>) is not shown.
                    var decoded = CollapseWhitespace(WebUtility.HtmlDecode(node.Text));
                    if (sink.AtLineStart)
                        decoded = decoded.TrimStart();
                    if (decoded.Length > 0)
                        sink.Add(StyleRun(new TextRun(decoded), style));
                    break;

                case "br":
                    sink.Add(new Break());
                    break;

                case "strong" or "b":
                    AddInlines(sink, node.Children, style with { Bold = true });
                    break;

                case "em" or "i":
                    AddInlines(sink, node.Children, style with { Italic = true });
                    break;

                case "u" or "ins":
                    AddInlines(sink, node.Children, style with { Underline = true });
                    break;

                case "del" or "s" or "strike":
                    AddInlines(sink, node.Children, style with { Strike = true });
                    break;

                case "code":
                    AddInlines(sink, node.Children, style with { Code = true });
                    break;

                case "a":
                    // A link that starts inside a link ends the open one first, as a browser's
                    // parser does: two links one after the other, never one inside the other.
                    // Formatting around the inner link still applies to it. (The converter this
                    // one is otherwise held equal to builds a WPF document, which refuses a link
                    // inside a link by throwing InvalidOperationException, so one malformed
                    // message could not be opened at all.)
                    if (sink.LinkIsOpen) sink.CloseLink(atItsEnd: false);
                    var href = WebUtility.HtmlDecode(node.Href ?? string.Empty);
                    // The address is kept only when the allow list has it; otherwise the link's
                    // text stays, with no target.
                    var link = sink.OpenLink(href, EditorAddress.Safe(href, AddressUse.Link));
                    AddInlines(sink, node.Children, style);
                    if (sink.IsOpen(link)) sink.CloseLink(atItsEnd: true);
                    break;

                case "img":
                    // Null alt (no attribute) is kept apart from empty alt (decorative).
                    var alt = node.Alt is null ? null : WebUtility.HtmlDecode(node.Alt);
                    if (string.IsNullOrEmpty(alt)
                        && string.Equals(WebUtility.HtmlDecode(node.Title ?? string.Empty), NoDescriptionTitle, StringComparison.Ordinal))
                        alt = null;
                    var src = WebUtility.HtmlDecode(node.Src ?? string.Empty);
                    if (EditorAddress.Safe(src, AddressUse.Picture) is { } source)
                        sink.Add(new Picture(new EditorImage(source, alt, PixelsOf(node.Width), PixelsOf(node.Height))));
                    else if (!string.IsNullOrEmpty(alt))
                        sink.Add(StyleRun(new TextRun($"[{alt}]"), style));
                    break;

                default:
                    AddInlines(sink, node.Children, style);
                    break;
            }
        }
    }

    private static int? PixelsOf(string? value) =>
        int.TryParse(value?.Trim().TrimEnd('x', 'p', 'X', 'P'), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0
            ? n
            : null;

    /// <summary>Collapses every run of whitespace (including newlines) to a single space.</summary>
    private static string CollapseWhitespace(string text)
    {
        var sb = new StringBuilder(text.Length);
        bool pendingSpace = false;
        foreach (var ch in text)
        {
            if (char.IsWhiteSpace(ch)) { pendingSpace = true; continue; }
            if (pendingSpace) { sb.Append(' '); pendingSpace = false; }
            sb.Append(ch);
        }
        if (pendingSpace) sb.Append(' ');
        return sb.ToString();
    }

    private static TextRun StyleRun(TextRun run, InlineStyle style)
    {
        run.Bold = style.Bold;
        run.Italic = style.Italic;
        run.Underline = style.Underline;
        run.Strike = style.Strike;
        run.Code = style.Code;
        return run;
    }

    // ───────────────────────────── paragraphs → HTML ───────────────────────────

    /// <summary>How <see cref="Write"/> writes an empty line.</summary>
    public const string EmptyParagraphHtml = "<p><br /></p>";

    public static string Write(IReadOnlyList<RichParagraph> paragraphs)
    {
        var sb = new StringBuilder();
        EmitBlocks(sb, Build(paragraphs, marksEveryLine: false));
        return sb.ToString().TrimEnd('\n');
    }

    internal static void EmitBlocks(StringBuilder sb, IEnumerable<Block> blocks)
    {
        foreach (var block in blocks)
        {
            EditorWork.Add(1);
            EmitBlock(sb, block);
        }
    }

    internal static void EmitBlock(StringBuilder sb, Block block)
    {
        switch (block)
        {
            case Para p:
                var tag = p.Tag;
                if (tag == TagHr) { sb.Append("<hr />\n"); return; }
                if (IsPreTag(tag))
                {
                    var lang = PreLanguageOf(tag);
                    sb.Append(lang is null
                        ? "<pre><code>"
                        : $"<pre><code class=\"language-{WebUtility.HtmlEncode(lang)}\">");
                    sb.Append(WebUtility.HtmlEncode(InlinesPlainText(p.Inlines)));
                    sb.Append("\n</code></pre>\n");
                    return;
                }
                // An empty line is written as <p><br /></p>: an empty <p></p> has no height in a
                // mail reader, so the recipient would see no blank line at all. It reads back as
                // one empty paragraph.
                if (IsEmptyLine(p))
                {
                    for (int n = EmptyLineCount(p); n > 0; n--) sb.Append(EmptyParagraphHtml).Append('\n');
                    return;
                }
                var (open, close) = tag switch
                {
                    "H1" => ("<h1>", "</h1>"),
                    "H2" => ("<h2>", "</h2>"),
                    "H3" => ("<h3>", "</h3>"),
                    "H4" => ("<h4>", "</h4>"),
                    "H5" => ("<h5>", "</h5>"),
                    "H6" => ("<h6>", "</h6>"),
                    _ => ("<p>", "</p>"),
                };
                sb.Append(open);
                EmitInlines(sb, p.Inlines, p.Bold);
                AppendBlockEndBreak(sb, p.Inlines);
                sb.Append(close).Append('\n');
                break;

            case ListBlock list:
                var listTag = list.Numbered ? "ol" : "ul";
                sb.Append('<').Append(listTag).Append(">\n");
                foreach (var item in list.Items)
                {
                    sb.Append("<li>");
                    // An item that is one paragraph is written as its content; anything richer as blocks.
                    if (item.Count == 1 && item[0] is Para ip)
                    {
                        EmitInlines(sb, ip.Inlines, ip.Bold);
                        AppendBlockEndBreak(sb, ip.Inlines);
                    }
                    else
                        EmitBlocks(sb, item);
                    sb.Append("</li>\n");
                }
                sb.Append("</").Append(listTag).Append(">\n");
                break;

            case TableBlock table:
                sb.Append("<table>\n");
                foreach (var row in table.Rows)
                {
                    sb.Append("<tr>\n");
                    foreach (var cell in row)
                    {
                        var (isHeader, align) = CellInfo(cell);
                        var cellTag = isHeader ? "th" : "td";
                        sb.Append('<').Append(cellTag);
                        if (isHeader) sb.Append(" scope=\"col\"");
                        if (align != null) sb.Append(" style=\"text-align: ").Append(align).Append(";\"");
                        sb.Append('>');
                        EmitInlines(sb, cell.Paragraph.Inlines, cell.Paragraph.Bold);
                        sb.Append("</").Append(cellTag).Append(">\n");
                    }
                    sb.Append("</tr>\n");
                }
                sb.Append("</table>\n");
                break;

            case Quote quote:
                sb.Append("<blockquote>\n");
                EmitBlocks(sb, quote.Blocks);
                sb.Append("</blockquote>\n");
                break;
        }
    }

    /// <param name="baselineBold">True when the paragraph is bold as a whole, so its runs are not marked bold again.</param>
    internal static void EmitInlines(StringBuilder sb, IEnumerable<Inline> inlines, bool baselineBold)
    {
        foreach (var inline in inlines)
        {
            EditorWork.Add(inline is TextRun counted ? 1 + counted.Text.Length : 1);
            switch (inline)
            {
                case Break:
                    sb.Append("<br />\n");
                    break;

                case Picture { Image: var img }:
                    sb.Append("<img src=\"").Append(WebUtility.HtmlEncode(img.Src)).Append('"');
                    // Decorative is alt="" so assistive technology skips the picture. A picture
                    // nobody has described keeps no alt at all rather than claiming to be decorative.
                    if (img.Alt is not null)
                        sb.Append(" alt=\"").Append(WebUtility.HtmlEncode(img.Alt)).Append('"');
                    if (img.Width is > 0 && img.Height is > 0)
                        sb.Append(" width=\"").Append(img.Width.Value).Append("\" height=\"").Append(img.Height.Value)
                          .Append("\" style=\"max-width: 100%; height: auto;\"");
                    sb.Append(" />");
                    break;

                case TextRun run:
                    var openTags = new List<string>();
                    if (run.Bold && !baselineBold) openTags.Add("strong");
                    if (run.Italic) openTags.Add("em");
                    if (run.Underline) openTags.Add("u");
                    if (run.Strike) openTags.Add("del");
                    if (run.Code) openTags.Add("code");
                    foreach (var t in openTags) sb.Append('<').Append(t).Append('>');
                    sb.Append(WebUtility.HtmlEncode(run.Text));
                    for (int i = openTags.Count - 1; i >= 0; i--)
                        sb.Append("</").Append(openTags[i]).Append('>');
                    break;

                case Link link:
                    var href = link.Href ?? string.Empty;
                    if (href.Length == 0)
                    {
                        // No address to go to: the text, without a dead anchor.
                        EmitInlines(sb, link.Inlines, baselineBold);
                        break;
                    }
                    sb.Append("<a href=\"").Append(WebUtility.HtmlEncode(href)).Append("\">");
                    EmitInlines(sb, link.Inlines, baselineBold);
                    sb.Append("</a>");
                    break;
            }
        }
    }

    /// <summary>
    /// A paragraph that ends in a line break shows an empty last line in the editor; in HTML the
    /// &lt;br&gt; that ends a block shows nothing, so one more is written.
    /// </summary>
    private static void AppendBlockEndBreak(StringBuilder sb, List<Inline> inlines)
    {
        if (LastLineBreak(inlines) != null) sb.Append("<br />");
    }

    // ───────────────────────────── Minimal HTML parser ─────────────────────────

    /// <summary>
    /// Small stack-based parser for the bounded HTML subset a message body is written in.
    /// Name is "" for text nodes. Comments and doctype are skipped; a closing tag with no open
    /// element of its name is ignored, and one that has it closes everything opened since.
    /// </summary>
    private sealed class HtmlNode
    {
        public string Name { get; init; } = string.Empty;
        public string Text { get; init; } = string.Empty;
        public string? Href { get; private set; }
        public string? Alt { get; private set; }
        public string? Src { get; private set; }
        public string? Class { get; private set; }
        public string? Style { get; private set; }
        public string? Width { get; private set; }
        public string? Height { get; private set; }
        public string? Title { get; private set; }
        public List<HtmlNode> Children { get; } = [];

        private static readonly HashSet<string> VoidTags =
            ["br", "hr", "img", "meta", "link", "input", "area", "base", "col", "embed", "source", "track", "wbr"];

        /// <summary>Elements that start on a line of their own.</summary>
        private static readonly HashSet<string> StartsALine =
            ["p", "div", "h1", "h2", "h3", "h4", "h5", "h6", "ul", "ol", "li", "blockquote", "pre", "table", "tr"];

        public static HtmlNode Parse(string html)
        {
            var root = new HtmlNode { Name = "root" };
            var stack = new Stack<HtmlNode>();
            stack.Push(root);
            // How many open elements have each name, so a closing tag with nothing to close
            // costs nothing: looking through every open element for each one made a run of
            // stray closing tags after many unclosed elements take time that grew with their product.
            var open = new Dictionary<string, int>(StringComparer.Ordinal) { [root.Name] = 1 };
            // Elements opened deeper than MaxDepth. They are left out of the tree, but their names
            // are kept so that their closing tags close them and not an element higher up.
            var beyond = new List<string>();
            var beyondOpen = new Dictionary<string, int>(StringComparer.Ordinal);
            int i = 0;
            // Work done, for EditorWork: each tag, each character scanned past, each element closed.
            long steps = 0;

            while (i < html.Length)
            {
                int lt = html.IndexOf('<', i);
                steps += 1 + (lt < 0 ? html.Length - i : lt - i);
                if (lt < 0)
                {
                    AppendText(stack.Peek(), html[i..]);
                    break;
                }
                if (lt > i)
                    AppendText(stack.Peek(), html[i..lt]);

                // Comments and doctype.
                if (lt + 3 < html.Length && html[lt + 1] == '!')
                {
                    int endC = html.IndexOf('>', lt);
                    steps += endC < 0 ? html.Length - lt : endC - lt;
                    i = endC < 0 ? html.Length : endC + 1;
                    continue;
                }

                int gt = TagEnd(html, lt + 1);
                steps += gt < 0 ? html.Length - lt : gt - lt;
                if (gt < 0) { AppendText(stack.Peek(), html[lt..]); break; }

                var raw = html[(lt + 1)..gt].Trim();
                i = gt + 1;
                if (raw.Length == 0) continue;

                bool closing = raw.StartsWith('/');
                bool selfClosed = raw.EndsWith('/');
                var body = raw.Trim('/').Trim();
                int nameEnd = 0;
                while (nameEnd < body.Length && char.IsLetterOrDigit(body[nameEnd])) nameEnd++;
                // Lower case because the names are compared with lower-case literals throughout.
#pragma warning disable CA1308
                var name = body[..nameEnd].ToLowerInvariant();
#pragma warning restore CA1308
                if (name.Length == 0) continue;

                if (closing)
                {
                    if (beyondOpen.GetValueOrDefault(name) > 0)
                    {
                        // Closes an element beyond the depth cap, and those opened after it.
                        while (true)
                        {
                            steps++;
                            var last = beyond[^1];
                            beyond.RemoveAt(beyond.Count - 1);
                            beyondOpen[last]--;
                            if (last == name) break;
                        }
                        continue;
                    }
                    // Pop to the matching open element if one exists.
                    if (open.GetValueOrDefault(name) > 0)
                    {
                        steps += beyond.Count;
                        beyond.Clear();
                        beyondOpen.Clear();
                        while (stack.Count > 1)
                        {
                            steps++;
                            var popped = stack.Pop().Name;
                            open[popped]--;
                            if (popped == name) break;
                        }
                    }
                    continue;
                }

                // Raw-content elements: everything to the closing tag is skipped.
                if (name is "script" or "style")
                {
                    int close = html.IndexOf("</" + name, i, StringComparison.OrdinalIgnoreCase);
                    steps += close < 0 ? html.Length - i : close - i;
                    if (close < 0) break;
                    int closeGt = html.IndexOf('>', close);
                    i = closeGt < 0 ? html.Length : closeGt + 1;
                    continue;
                }

                bool leaf = selfClosed || VoidTags.Contains(name);
                if (!leaf && stack.Count > MaxDepth)
                {
                    // Too deep to open another level (see MaxDepth). The element is left out and
                    // what it holds is kept, as content of the deepest element that is open. The
                    // converter this one is otherwise held equal to nests without limit, and a
                    // message nested many thousand deep ends the process when it is walked.
                    beyond.Add(name);
                    beyondOpen[name] = beyondOpen.GetValueOrDefault(name) + 1;
                    // Where a block would have started, a line starts, so that the paragraphs
                    // left out do not run together as one line of text.
                    var deepest = stack.Peek().Children;
                    if (StartsALine.Contains(name) && deepest.Count > 0 && deepest[^1].Name != "br")
                        deepest.Add(new HtmlNode { Name = "br" });
                    continue;
                }

                var attrs = ParseAttributes(body[nameEnd..]);
                var node = new HtmlNode
                {
                    Name = name,
                    Href = attrs.GetValueOrDefault("href"),
                    Alt = attrs.GetValueOrDefault("alt"),
                    Src = attrs.GetValueOrDefault("src"),
                    Class = attrs.GetValueOrDefault("class"),
                    Style = attrs.GetValueOrDefault("style"),
                    Width = attrs.GetValueOrDefault("width"),
                    Title = attrs.GetValueOrDefault("title"),
                    Height = attrs.GetValueOrDefault("height"),
                };
                stack.Peek().Children.Add(node);

                if (leaf) continue;
                stack.Push(node);
                open[name] = open.GetValueOrDefault(name) + 1;
            }

            EditorWork.Add(steps);
            return root;
        }

        private static void AppendText(HtmlNode parent, string text)
        {
            // All text is kept; whitespace is handled where blocks and inlines are built
            // (between inline elements it matters, between block elements it does not).
            if (text.Length == 0) return;
            parent.Children.Add(new HtmlNode { Text = text });
        }

        /// <summary>
        /// The index of the "&gt;" that ends the tag starting before <paramref name="from"/>: a
        /// "&gt;" inside a quoted attribute value does not count. -1 when there is none.
        /// </summary>
        private static int TagEnd(string html, int from)
        {
            char quote = '\0';
            bool afterEquals = false;
            for (int i = from; i < html.Length; i++)
            {
                char c = html[i];
                if (quote != '\0')
                {
                    if (c == quote) quote = '\0';
                    continue;
                }
                if (c == '>') return i;
                if (c == '=') { afterEquals = true; continue; }
                if (afterEquals && c is '"' or '\'') { quote = c; afterEquals = false; continue; }
                if (!char.IsWhiteSpace(c)) afterEquals = false;
            }
            return -1;
        }

        /// <summary>
        /// A tag's attributes read as the HTML tokenizer reads them: a name runs to whitespace, "/"
        /// or "="; a value is quoted, or runs to whitespace. The first of a repeated name wins, as
        /// in a browser. Reading "src=" wherever it appeared would let <c>alt="a src=cid:x"</c>
        /// choose a picture that the real src did not.
        /// </summary>
        private static Dictionary<string, string> ParseAttributes(string rest)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            int i = 0;
            while (i < rest.Length)
            {
                if (char.IsWhiteSpace(rest[i]) || rest[i] == '/') { i++; continue; }
                int start = i;
                i++;
                while (i < rest.Length && !char.IsWhiteSpace(rest[i]) && rest[i] != '/' && rest[i] != '=') i++;
                var name = rest[start..i];
                while (i < rest.Length && char.IsWhiteSpace(rest[i])) i++;
                string value = string.Empty;
                if (i < rest.Length && rest[i] == '=')
                {
                    i++;
                    while (i < rest.Length && char.IsWhiteSpace(rest[i])) i++;
                    if (i < rest.Length && rest[i] is '"' or '\'')
                    {
                        char q = rest[i++];
                        int end = rest.IndexOf(q, i);
                        if (end < 0) end = rest.Length;
                        value = rest[i..end];
                        i = Math.Min(end + 1, rest.Length);
                    }
                    else
                    {
                        int vs = i;
                        while (i < rest.Length && !char.IsWhiteSpace(rest[i])) i++;
                        value = rest[vs..i];
                    }
                }
                result.TryAdd(name, value);
            }
            return result;
        }

        /// <summary>The text inside this element, with a line feed for each &lt;br&gt;.</summary>
        public string InnerText()
        {
            var sb = new StringBuilder();
            AppendInnerText(sb);
            return sb.ToString();
        }

        /// <summary>
        /// Every level writes into the one builder. Making a string of its own at each level
        /// copied the text once for every element around it: 256 times over, at the deepest.
        /// </summary>
        private void AppendInnerText(StringBuilder sb)
        {
            EditorWork.Add(1 + Text.Length);
            if (Name.Length == 0)
            {
                sb.Append(WebUtility.HtmlDecode(Text));
                return;
            }
            foreach (var child in Children)
            {
                if (child.Name == "br") sb.Append('\n');
                else child.AppendInnerText(sb);
            }
        }

        /// <summary>
        /// Every row under this element, in document order, the rows of a table inside a cell
        /// included, each with whether it is inside a cell of a row above it. A row that is has
        /// had its text taken already, by that cell.
        /// </summary>
        public List<(HtmlNode Row, bool InsideCell)> Rows()
        {
            var rows = new List<(HtmlNode Row, bool InsideCell)>();
            AddRows(rows, insideCell: false);
            return rows;
        }

        /// <summary>
        /// Every level adds to the one list. An iterator at each level handed each row up
        /// through every element around it, once per level for every row.
        /// </summary>
        private void AddRows(List<(HtmlNode Row, bool InsideCell)> rows, bool insideCell)
        {
            foreach (var child in Children)
            {
                EditorWork.Add(1);
                if (child.Name == "tr") rows.Add((child, insideCell));
                // Only a cell that is read as one counts: a td or th straight under a row.
                bool isCell = Name == "tr" && child.Name is "td" or "th";
                child.AddRows(rows, insideCell || isCell);
            }
        }
    }
}

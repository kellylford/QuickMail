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
/// which addresses are kept, how deep elements may nest, and how much one read may take
/// (<c>ReadBudget</c>).</para>
/// </summary>
internal static class EditorHtml
{
    // ───────────────────────────── HTML → paragraphs ───────────────────────────

    /// <summary>
    /// The paragraphs the HTML stands for. HTML with no content at all gives one empty
    /// paragraph; a table whose rows have no cells gives none.
    /// </summary>
    public static List<RichParagraph> Read(string? html) => Read(html, out _);

    /// <summary>
    /// <see cref="Read(string)"/>, and what the read was charged (see <see cref="ReadBudget"/>).
    /// For tests: one that reads ordinary mail asserts that nothing was refused, and one that
    /// pins what a refused piece becomes gives an allowance small enough to refuse it.
    /// </summary>
    /// <param name="allowance">The allowance for first copies, in place of the one worked out from the HTML's length.</param>
    internal static List<RichParagraph> Read(string? html, out ReadCharge charge, long? allowance = null)
    {
        html ??= string.Empty;
        var budget = new ReadBudget(html.Length, allowance);
        var root = HtmlNode.Parse(html);
        var blocks = BuildBlocks(root.Children, budget).ToList();
        if (blocks.Count == 0) blocks.Add(new Para());
        charge = new ReadCharge(budget.Allowance, budget.Charged, budget.Refused);
        return Flatten(blocks);
    }

    /// <summary>
    /// What one read was charged. <see cref="Refused"/> is how many pieces there was no room
    /// for, first copies and copies in nested tables alike: zero means the read is exactly
    /// what it would be with no limit at all.
    /// </summary>
    /// <param name="Allowance">What first copies could be charged in all.</param>
    /// <param name="Charged">What first copies were charged.</param>
    /// <param name="Refused">How many pieces there was no room for.</param>
    internal readonly record struct ReadCharge(long Allowance, long Charged, long Refused);

    /// <summary>What first copies may be charged for each character of the HTML.</summary>
    internal const int AllowanceForEachCharacter = 32;

    /// <summary>What first copies may be charged whatever the HTML's length.</summary>
    internal const long AllowanceForAnyHtml = 4_000_000;

    /// <summary>
    /// The most characters any of the three writers writes from what <see cref="Read(string)"/>
    /// gives for HTML of this length, escapes included. See
    /// <see cref="ReadBudget"/> for what it is made of.
    /// </summary>
    internal static long MostWritten(int htmlLength) => (64L * htmlLength) + 16_000_000;

    private static IEnumerable<Block> BuildBlocks(List<HtmlNode> nodes, ReadBudget budget)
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
                    foreach (var inner in BuildBlocks(node.Children, budget))
                        yield return inner;
                    break;

                case "p" or "div":
                    foreach (var b in FlushPending()) yield return b;
                    var para = new Para();
                    AddInlines(para.Inlines, node.Children, budget);
                    DropBlockEndBreak(para.Inlines);
                    yield return para;
                    break;

                case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                    foreach (var b in FlushPending()) yield return b;
                    var heading = new Para { Tag = "H" + (node.Name[1] - '0'), Bold = true };
                    AddInlines(heading.Inlines, node.Children, budget);
                    DropBlockEndBreak(heading.Inlines);
                    yield return heading;
                    break;

                case "ul" or "ol":
                    foreach (var b in FlushPending()) yield return b;
                    var list = new ListBlock { Numbered = node.Name == "ol" };
                    foreach (var li in node.Children.Where(c => c.Name == "li"))
                    {
                        var item = BuildBlocks(li.Children, budget).ToList();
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
                    quote.Blocks.AddRange(BuildBlocks(node.Children, budget));
                    if (quote.Blocks.Count > 0)
                        yield return quote;
                    break;

                case "pre":
                    foreach (var b in FlushPending()) yield return b;
                    var fenceLang = FenceLanguageOf(node);
                    var pre = new Para { Tag = string.IsNullOrEmpty(fenceLang) ? TagPre : TagPre + ":" + fenceLang };
                    // <pre> content is whitespace-significant; lines become line breaks. It is
                    // not charged to the read's budget: it is the HTML's own text, once, written
                    // with a line end for each line and nothing else that could be left out.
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
                    var table = BuildTable(node, budget);
                    if (table != null) yield return table;
                    break;

                case "html" or "body":
                    foreach (var b in FlushPending()) yield return b;
                    foreach (var inner in BuildBlocks(node.Children, budget))
                        yield return inner;
                    break;

                case "script" or "style" or "head":
                    break; // never shown

                default:
                    // Text or inline element at block level: gather it.
                    AddInlines(pendingInlines, [node], budget);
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

    private static TableBlock? BuildTable(HtmlNode node, ReadBudget budget)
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
                // A row inside a cell holds text that cell has taken already: such second and
                // later copies are charged as copies, which may be left out; the first never is.
                AddInlines(new InlineSink(cp.Inlines, budget, isCopy: insideCell), cellNode.Children, default);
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
    /// that is open. One is shared by every level of one <see cref="AddInlines(List{Inline}, List{HtmlNode}, ReadBudget)"/>
    /// call, so that a link can be closed from inside an element nested in it.
    ///
    /// <para>It is also the one place a piece is added, and so the one place a piece is charged
    /// to the read's budget (<see cref="ReadBudget"/>): nothing reaches the inlines of a
    /// paragraph or a cell except through <see cref="Add"/> and <see cref="OpenLink"/>, which
    /// both go through <see cref="Admit"/>. (A code block's text and a rule are put in their
    /// paragraphs directly: see where they are read.)</para>
    /// </summary>
    /// <param name="block">The inlines of the paragraph or cell.</param>
    /// <param name="budget">What the whole read may still take.</param>
    /// <param name="isCopy">True for the cell of a row inside a cell, whose content the outer cell has taken already.</param>
    private sealed class InlineSink(List<Inline> block, ReadBudget budget, bool isCopy = false)
    {
        private Link? _open;
        private string _openHref = string.Empty;

        /// <summary>
        /// What the open link's address and anchor are written in, each time they are written;
        /// zero with no link open, or one that has no address.
        /// </summary>
        private long _openLength;

        /// <summary>
        /// The inlines of the open link while pieces are added to it. Null with no link open,
        /// and for the rest of a link whose address there was no room to write again.
        /// </summary>
        private List<Inline>? _inLink;

        /// <summary>The inlines being added to: those of the open link, or the block's own.</summary>
        private List<Inline> Target => _inLink ?? block;

        public bool LinkIsOpen => _open is not null;

        /// <summary>
        /// True when the content is a copy and nothing more of it can be taken. Asking counts
        /// as a piece refused: it is asked only for a piece that is then left out.
        /// </summary>
        public bool CopyIsFull()
        {
            if (!isCopy || budget.CopiesLeft > 0) return false;
            budget.Refuse();
            return true;
        }

        /// <summary>True at the start of the content and right after a line break.</summary>
        public bool AtLineStart => Target.Count == 0 || Target[^1] is Break;

        /// <summary>Adds a piece of text, a line break or a picture, as the budget admits it.</summary>
        public void Add(Inline inline)
        {
            if (Admit(inline) is { } admitted) Target.Add(admitted);
            else if (_open is not null) _openLostAPiece = true;
        }

        // True when something inside the open link was left out for want of room. Such a link
        // is not an empty link, and is not given its address to show: a picture there was no
        // room for must not turn into a thousand-character address as a word.
        private bool _openLostAPiece;

        /// <param name="written">The address as the HTML has it, which an empty link shows.</param>
        /// <param name="kept">The address the link goes to, or null when it may not be kept.</param>
        public Link OpenLink(string written, string? kept)
        {
            var link = new Link { Href = kept };
            Admit(link);
            block.Add(link);
            _open = link;
            _openHref = written;
            _openLength = link.WrittenLength;
            _inLink = link.Inlines;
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
            // A link whose address ended early is not empty: what it held went to the block.
            if (atItsEnd && !_openLostAPiece && _open is { Inlines.Count: 0 } && _inLink is not null && _openHref.Length > 0)
                Add(new TextRun(_openHref));
            _openLostAPiece = false;
            _open = null;
            _openLength = 0;
            _inLink = null;
        }

        public bool IsOpen(Link link) => ReferenceEquals(_open, link);

        /// <summary>
        /// Charges the piece to the read's budget as what it is written as
        /// (<see cref="Inline.WrittenLength"/>), whatever kind it is, and gives what is to be
        /// added: the piece, the piece with less to it, or nothing. What a piece there is no
        /// room for becomes depends on whether it is a copy: see <see cref="ReadBudget"/>.
        /// </summary>
        private Inline? Admit(Inline inline) => isCopy ? AdmitCopy(inline) : AdmitFirst(inline);

        /// <summary>
        /// A first copy with no room keeps its words. Text loses its formatting; a link loses
        /// its address and keeps its text; a picture becomes its description, unformatted, in
        /// the brackets a picture whose source is refused gets; a line break stays. A piece there is no room for is
        /// not charged, so a smaller piece after it may still fit.
        /// </summary>
        private Inline? AdmitFirst(Inline inline)
        {
            switch (inline)
            {
                case TextRun run:
                    if (!budget.Afford(run.WrittenLength))
                        run.Bold = run.Italic = run.Underline = run.Strike = run.Code = false;
                    return run;

                case Link link:
                    if (link.WrittenLength > 0 && !budget.Afford(link.WrittenLength))
                        link.Href = null;
                    return link;

                case Break:
                    // The writers end a link at a line break and start it again after, so a
                    // line break inside a link has the link's address written once more. With
                    // no room for that, the address ends here: the lines the link has keep it,
                    // and the rest of what is inside the link is added as text.
                    if (_openLength > 0 && !budget.Afford(_openLength))
                    {
                        _openLength = 0;
                        _inLink = null;
                    }
                    budget.Afford(inline.WrittenLength);
                    return inline;

                case Picture picture:
                    if (budget.Afford(picture.WrittenLength)) return picture;
                    return string.IsNullOrEmpty(picture.Image.Alt) ? null : new TextRun($"[{picture.Image.Alt}]");

                default:
                    return inline;
            }
        }

        /// <summary>
        /// A copy with no room is left out: text is cut to what there is room for, a link keeps
        /// its text and loses its address, and anything else is left out, and after it
        /// everything else is too.
        /// </summary>
        private Inline? AdmitCopy(Inline inline)
        {
            switch (inline)
            {
                case TextRun run:
                    run.Text = budget.TakeCopy(run.Text, run.WrittenLength - run.Text.Length);
                    return run.Text.Length > 0 ? run : null;

                case Link link:
                    // A long address that there is no room for does not end the copy: text after it may still fit.
                    if (link.WrittenLength > 0 && !budget.AffordCopy(link.WrittenLength, orNothingMore: false))
                        link.Href = null;
                    return link;

                default:
                    // A line break inside a link has the link's address written once more.
                    long length = inline.WrittenLength + (inline is Break ? _openLength : 0);
                    return budget.AffordCopy(length, orNothingMore: true) ? inline : null;
            }
        }
    }

    /// <summary>
    /// How much one read may take: the one bound on how much HTML can make the writers write.
    /// HTML can ask for far more to be written than it holds by having one thing written many
    /// times: a link's address once for every line break inside the link, or what is inside
    /// tables nested eighty deep once for every table around it. So every piece is charged,
    /// where it is added (<see cref="InlineSink"/>), as the most characters any of the three
    /// forms writes for it (<see cref="Inline.WrittenLength"/>): text with the elements its
    /// formatting is written as, a line break, a picture with its source, description and
    /// size, a link's address with its anchor, and that address again for each line break
    /// inside the link. No piece counts as less than sixteen characters more than it holds,
    /// since many thousand tiny pieces cost far more to hold and write than their length
    /// says. A new kind of piece needs no rule of its own here: it is charged what it says it
    /// is written as.
    ///
    /// <para><b>First copies</b> are every piece but those in the cells of a row inside a
    /// cell. They may be charged <see cref="AllowanceForEachCharacter"/> (32) times the length
    /// of the HTML and <see cref="AllowanceForAnyHtml"/> (4,000,000) more. Their words are
    /// never left out: all the text of first copies is no longer than the HTML it came from.
    /// With no room for a piece, what goes is what is written around the words. Text loses its
    /// formatting. A link loses its address and keeps its text. A link with no room to have
    /// its address written again after a line break keeps the address on the lines it has, and
    /// the rest of what is inside it is text. A picture becomes its description in brackets,
    /// as a picture whose source is refused does, but with no formatting, and one with no
    /// description leaves nothing.
    /// A line break stays. A piece there is no room for is not charged, so a smaller piece
    /// after it may still fit: long addresses go first, and formatting, the smallest, last.</para>
    ///
    /// <para><b>Copies</b> are the pieces in the cells of rows that are themselves inside a
    /// cell. A cell holds everything inside it, a table inside it included, and that table's
    /// rows are rows of the outer table as well; so what is inside tables nested eighty deep is
    /// taken eighty times. The first of those, taken by the outermost cell, is a first copy.
    /// The rest are charged to an allowance of their own, seven times the length of the HTML
    /// (and never under 64,000), because a copy can be left out whole, words and all, where a
    /// first copy cannot, and so that the copies of one row's text cannot cost another row,
    /// or anything else in the message, what it holds. Past it the inner cells take nothing
    /// more, except that a link whose address there is no room for keeps its text while that
    /// still fits. Nothing that appears once in the HTML is lost by it.</para>
    ///
    /// <para><b>The bound.</b> From HTML of n characters, what <see cref="Read(string)"/>
    /// gives is written by each of <see cref="Write"/>, <see cref="EditorMarkdown.Write"/> and
    /// <see cref="EditorPlainText.Write"/> in no more than 64 n + 16,000,000 characters
    /// (<see cref="MostWritten"/>). That is made of: the pieces charged, at most
    /// 32 n + 4,000,000 for first copies and 7 n (or 64,000) for copies; the pieces not
    /// charged, which are the words of first copies, at most n before they are escaped and six n
    /// after, and line breaks, at most a quarter of n of them at up to fourteen characters each
    /// (an empty paragraph is written as a paragraph holding a break); and what is written for paragraphs,
    /// list items, rows, cells and quotes, which is a few characters for each element the HTML
    /// has, and the marks and empty cells that <see cref="EditorDocument.MaxNestingWritten"/> and
    /// <see cref="EditorDocument.MaxTablePaddingWritten"/> allow, which do not grow with n. A code block's
    /// text and a rule are not charged either: each is written once, as long as the HTML has it.</para>
    ///
    /// <para>A piece is charged as it is written, escapes included
    /// (<see cref="EditorDocument.EscapedLength"/>): HTML writes an ampersand as five characters
    /// and a quote mark as six, in text and in an address alike, so an address made of such
    /// characters is charged several times its length each time it is written. The words that
    /// are not charged can also be written longer than the HTML had them, up to six times (a
    /// quote mark is one character there and six here); that is within the 64 n.</para>
    ///
    /// <para><b>Ordinary mail does not come near either allowance.</b> A piece is charged about
    /// what the HTML itself spent on it: the mail of other mail programs, and what the editor
    /// writes, are charged between one and four times their length. The most a well-formed
    /// body can be charged is about fifteen times: every line one letter long and in all five
    /// formats is fifty-eight for the letter and seventeen for the line break, from five
    /// characters of HTML. The one ordinary shape charged at a higher rate is a link around
    /// many lines (twenty times when those same lines are inside a link with a short address,
    /// and more as the address grows), and the 4,000,000 is there for it: to be refused anything, a body has to
    /// be charged more than that, which takes an address longer than a thousand characters
    /// around more than four thousand lines. Copies meet their allowance only inside more
    /// than eight tables, one inside another, with next to no markup around the content (ten
    /// tables around nothing but words meet it; five do not). A test reads every sample of the
    /// corpus the converters are proven on and fails if any piece was refused, or if a sample
    /// was charged more than half of 32 times its length. The converter this one is otherwise
    /// held equal to has no limit.</para>
    /// </summary>
    private sealed class ReadBudget
    {
        private long _left;

        /// <param name="htmlLength">The length of the HTML being read.</param>
        /// <param name="allowance">For tests: the allowance for first copies, in place of the one the length gives.</param>
        public ReadBudget(int htmlLength, long? allowance = null)
        {
            Allowance = allowance ?? AllowanceForAnyHtml + ((long)AllowanceForEachCharacter * htmlLength);
            _left = Allowance;
            CopiesLeft = Math.Max(64_000L, 7L * htmlLength);
        }

        /// <summary>What first copies may be charged in all.</summary>
        public long Allowance { get; }

        /// <summary>What first copies have been charged.</summary>
        public long Charged => Allowance - _left;

        /// <summary>What copies may still be charged.</summary>
        public long CopiesLeft { get; private set; }

        /// <summary>How many pieces there was no room for, first copies and copies alike.</summary>
        public long Refused { get; private set; }

        public void Refuse() => Refused++;

        /// <summary>True when there is room for a first copy written in this many characters, and charges it.</summary>
        public bool Afford(long length)
        {
            if (_left < length)
            {
                Refused++;
                return false;
            }
            _left -= length;
            return true;
        }

        /// <summary>True when there is room for a piece of a copy written in this many characters, and charges it.</summary>
        /// <param name="orNothingMore">True when a piece there is no room for ends the copies: nothing after it is taken.</param>
        public bool AffordCopy(long length, bool orNothingMore)
        {
            if (CopiesLeft < length)
            {
                Refused++;
                if (orNothingMore) CopiesLeft = 0;
                return false;
            }
            CopiesLeft -= length;
            return true;
        }

        /// <summary>The text of a copy, or as much of its start as there is still room for.</summary>
        /// <param name="around">What is written around the text, charged with it.</param>
        public string TakeCopy(string text, long around)
        {
            if (text.Length == 0) return text;
            CopiesLeft -= around;
            if (text.Length <= CopiesLeft)
            {
                CopiesLeft -= text.Length;
                return text;
            }
            Refused++;
            int keep = (int)Math.Max(0, CopiesLeft);
            // Not half of a character written as a pair.
            if (keep > 0 && char.IsHighSurrogate(text[keep - 1])) keep--;
            CopiesLeft = 0;
            return text[..keep];
        }
    }

    private static void AddInlines(List<Inline> target, List<HtmlNode> nodes, ReadBudget budget) =>
        AddInlines(new InlineSink(target, budget), nodes, default);

    private static void AddInlines(InlineSink sink, List<HtmlNode> nodes, InlineStyle style)
    {
        foreach (var node in nodes)
        {
            EditorWork.Add(1 + node.Text.Length);
            switch (node.Name)
            {
                case "":
                    if (sink.CopyIsFull()) break;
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
                    EditorWork.Add(img.Src.Length + (img.Alt?.Length ?? 0)); // the characters written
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
                    EditorWork.Add(href.Length); // the address, written each time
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

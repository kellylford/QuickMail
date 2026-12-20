using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Documents;
using QuickMail.Models;
using QuickMail.Services;

namespace QuickMail.Helpers;

/// <summary>
/// FlowDocument → Markdown. Switching a message from HTML to Markdown and back must give back the
/// same message (#1360), so this writes everything the editor can hold in a form
/// <see cref="MarkdownService.ToHtml"/> reads back as the same thing, and escapes exactly the text
/// that Markdown would otherwise read as formatting. The Markdown is what the user reads and edits,
/// so it stays conventional: a backslash only before a character that would otherwise be read as
/// Markdown, no HTML entities, and the few forms standard Markdown lacks are the ones
/// <see cref="ComposeMarkdownExtension"/> describes (extra blank lines for empty lines, a trailing
/// backslash for a line break that ends a block, "++" for underline, &lt;br&gt; in a table cell,
/// a picture's size in its title).
/// </summary>
public static partial class RichTextDocumentConverter
{
    public static string ToMarkdown(FlowDocument doc) => BlocksMarkdown(doc.Blocks, edges: true);

    /// <summary>
    /// Blocks separated by one blank line, with one more blank line for each empty line between
    /// them. <paramref name="edges"/>: empty lines before the first block and after the last are
    /// written as blank lines too (a document, a quote); a list item has no way to write them.
    /// </summary>
    private static string BlocksMarkdown(IEnumerable<Block> blocks, bool edges)
    {
        var sb = new StringBuilder();
        int empties = 0;
        bool any = false;
        Block? previous = null;
        bool previousAlternate = false;
        foreach (var block in FlattenSections(blocks))
        {
            if (IsEmptyLine(block))
            {
                empties += EmptyLineCount((Paragraph)block);
                continue;
            }

            // Two lists of one kind in a row are one list in Markdown, whatever is between them, so
            // the second is written with the other marker ("*" after "-", "1)" after "1.").
            bool alternate = block is List list && previous is List previousList
                             && IsOrdered(list) == IsOrdered(previousList) && !previousAlternate;
            var text = BlockMarkdown(block, alternate);

            if (!any)
            {
                if (edges) sb.Append('\n', empties);
            }
            else
            {
                // A nested list straight after its item's paragraph joins with one line break: a
                // blank line would make the list loose.
                bool tight = !edges && empties == 0 && block is List && previous is Paragraph;
                sb.Append(tight ? "\n" : "\n\n").Append('\n', empties);
            }
            sb.Append(text);
            empties = 0;
            any = true;
            previous = block;
            previousAlternate = alternate;
        }
        if (!any) return edges ? new string('\n', Math.Max(empties - 1, 0)) : string.Empty;
        if (edges) sb.Append('\n', empties);
        return sb.ToString();
    }

    private static IEnumerable<Block> FlattenSections(IEnumerable<Block> blocks)
    {
        foreach (var block in blocks)
        {
            if (block is Section section && !IsQuote(section))
            {
                foreach (var inner in FlattenSections(section.Blocks)) yield return inner;
            }
            else yield return block;
        }
    }

    private static bool IsOrdered(List list) => list.MarkerStyle == System.Windows.TextMarkerStyle.Decimal;

    private static string BlockMarkdown(Block block, bool alternate)
    {
        switch (block)
        {
            case Paragraph p:
                var tag = p.Tag as string;
                if (tag == TagHr) return "---";
                if (IsPreTag(tag)) return FencedCodeMarkdown(InlinesPlainText(p.Inlines), PreLanguageOf(tag));
                int level = tag switch
                {
                    TagH1 => 1, TagH2 => 2, TagH3 => 3, TagH4 => 4, TagH5 => 5, TagH6 => 6, _ => 0,
                };
                return level > 0 ? HeadingMarkdown(p, level) : ParagraphMarkdown(p);

            case List list:
                return ListMarkdown(list, alternate);

            case Table table:
                return TableMarkdown(table);

            case Section quote when IsQuote(quote):
                // Every line gets "> "; an empty line inside the quote is a bare ">".
                var inner = BlocksMarkdown(quote.Blocks, edges: true);
                return string.Join("\n", inner.Split('\n').Select(l => l.Length == 0 ? ">" : "> " + l));

            default:
                return string.Empty;
        }
    }

    private static string FencedCodeMarkdown(string code, string? language)
    {
        // A fence longer than any run of backticks in the code, so the code can't close it.
        int longest = 0, run = 0;
        foreach (var c in code)
        {
            run = c == '`' ? run + 1 : 0;
            longest = Math.Max(longest, run);
        }
        var fence = new string('`', Math.Max(3, longest + 1));
        return fence + (language ?? string.Empty) + "\n" + code + "\n" + fence;
    }

    private static string ListMarkdown(List list, bool alternate)
    {
        bool ordered = IsOrdered(list);
        var sb = new StringBuilder();
        int n = 1;
        foreach (var item in list.ListItems)
        {
            var marker = ordered ? $"{n}{(alternate ? ')' : '.')} " : alternate ? "* " : "- ";
            n++;
            // Continuation lines are indented to the marker's width ("1. " needs three spaces).
            var indent = new string(' ', marker.Length);
            var body = BlocksMarkdown(item.Blocks, edges: false);
            var lines = body.Split('\n').Select((l, i) => i == 0 || l.Length == 0 ? l : indent + l);
            if (sb.Length > 0) sb.Append('\n');
            sb.Append(marker.TrimEnd()).Append(body.Length > 0 ? " " : string.Empty).Append(string.Join("\n", lines));
        }
        return sb.ToString();
    }

    // ── Paragraphs and headings ──────────────────────────────────────────────

    /// <summary>
    /// A paragraph's lines. A line break is a new line; an empty line between two is a lone
    /// backslash (a CommonMark hard break), so it stays inside the paragraph rather than ending it;
    /// and a line break at the very end is a backslash after the last line.
    /// </summary>
    private static string ParagraphMarkdown(Paragraph p)
    {
        var (lines, trailingBreak) = SplitLines(Tokens(p.Inlines, BaselineOf(p)));
        // A line of pipes over a line of dashes would be a table, which can start mid-paragraph.
        var context = new MarkdownContext(EscapePipes: lines.Count > 1 || trailingBreak);
        var written = lines.Select(line => LineStart(RenderLine(line, context))).ToList();
        for (int i = 0; i < written.Count; i++)
            if (written[i].Length == 0) written[i] = "\\";
        // A space before the mark, so a path typed in Markdown that ends in a backslash stays text.
        if (trailingBreak && written[^1] != "\\") written[^1] += " \\";
        return string.Join("\n", written);
    }

    /// <summary>
    /// A heading is one line in Markdown, so a heading with line breaks is written as one heading
    /// line per line, each but the last ending in a backslash; <see cref="ComposeMarkdownExtension"/>
    /// joins them back.
    /// </summary>
    private static string HeadingMarkdown(Paragraph p, int level)
    {
        var (lines, trailingBreak) = SplitLines(Tokens(p.Inlines, BaselineOf(p)));
        var hashes = new string('#', level);
        var context = new MarkdownContext(EscapePipes: false);
        var sb = new StringBuilder();
        for (int i = 0; i < lines.Count; i++)
        {
            var text = RenderLine(lines[i], context);
            bool last = i == lines.Count - 1;
            if (last && !trailingBreak) text = EscapeClosingHashes(text);
            if (i > 0) sb.Append('\n');
            sb.Append(hashes);
            if (text.Length > 0 || !last || trailingBreak) sb.Append(' ');
            sb.Append(text);
            if (!last || trailingBreak) sb.Append(text.Length > 0 ? " \\" : "\\");
        }
        return sb.ToString();
    }

    /// <summary>"# a #" ends in a closing sequence, which Markdown drops; escape it so it stays.</summary>
    private static string EscapeClosingHashes(string text)
    {
        int start = text.Length;
        while (start > 0 && text[start - 1] == '#') start--;
        if (start == text.Length) return text;
        if (start == 0 || text[start - 1] is ' ' or '\t') return text[..start] + "\\" + text[start..];
        return text;
    }

    [GeneratedRegex(@"^(\d{1,9})([.)])(?=[ \t]|$)", RegexOptions.CultureInvariant)]
    private static partial Regex OrderedMarker();

    [GeneratedRegex(@"^(?:=+|-+(?:[ \t]*-)*|(?:\*[ \t]*){3,}|(?:_[ \t]*){3,})[ \t]*$", RegexOptions.CultureInvariant)]
    private static partial Regex WholeLineMarker();

    /// <summary>
    /// Escapes what would make a line the start of a block: "# ", "- ", "+ ", "* ", "&gt;", "1. ",
    /// "~~~", or a line of "=" or "-" (a heading underline, a rule) or of "*" or "_".
    /// </summary>
    private static string LineStart(string line)
    {
        if (line.Length == 0) return line;
        if (WholeLineMarker().IsMatch(line)) return "\\" + line;
        var ordered = OrderedMarker().Match(line);
        if (ordered.Success) return ordered.Groups[1].Value + "\\" + line[ordered.Groups[1].Length..];
        char c = line[0];
        bool spaceOrEnd = line.Length == 1 || line[1] is ' ' or '\t';
        if (c == '>' || line.StartsWith("~~~", StringComparison.Ordinal)
            || (c is '-' or '+' or '*' && spaceOrEnd))
            return "\\" + line;
        if (c == '#')
        {
            int n = 0;
            while (n < line.Length && line[n] == '#') n++;
            if (n <= 6 && (n == line.Length || line[n] is ' ' or '\t')) return "\\" + line;
        }
        return line;
    }

    // ── Tables ───────────────────────────────────────────────────────────────

    /// <summary>
    /// A pipe table. Its header row is the first row when that row is all header cells; otherwise
    /// the header row is left empty and is dropped when read back. Alignment is per column in
    /// Markdown: each column takes the first alignment set in it. A line break in a cell is
    /// &lt;br&gt;.
    /// </summary>
    private static string TableMarkdown(Table table)
    {
        var rows = table.RowGroups.SelectMany(g => g.Rows).ToList();
        if (rows.Count == 0) return string.Empty;
        int columns = rows.Max(r => r.Cells.Count);
        if (columns == 0) return string.Empty;

        bool header = rows[0].Cells.Count > 0 && rows[0].Cells.All(c => CellInfo(c).IsHeader);

        string RowLine(IList<TableCell> cells) =>
            "| " + string.Join(" | ", Enumerable.Range(0, columns)
                .Select(i => i < cells.Count ? CellMarkdown(cells[i]) : string.Empty)) + " |";

        var sb = new StringBuilder();
        sb.Append(header ? RowLine(rows[0].Cells) : RowLine([])).Append('\n');
        var delimiters = Enumerable.Range(0, columns).Select(i =>
            rows.Select(r => i < r.Cells.Count ? CellInfo(r.Cells[i]).Align : null).FirstOrDefault(a => a != null) switch
            {
                "center" => ":---:",
                "right" => "---:",
                "left" => ":---",
                _ => "---",
            });
        sb.Append("| ").Append(string.Join(" | ", delimiters)).Append(" |");
        foreach (var row in header ? rows.Skip(1) : rows)
            sb.Append('\n').Append(RowLine(row.Cells));
        return sb.ToString();
    }

    private static string CellMarkdown(TableCell cell)
    {
        var tokens = new List<MdToken>();
        foreach (var block in cell.Blocks)
        {
            if (block is not Paragraph p) continue;
            // Two paragraphs in a cell are two lines, as ToHtml writes them.
            if (tokens.Count > 0) tokens.Add(new MdBreak());
            AddTokens(tokens, p.Inlines, BaselineOf(p));
        }
        var lines = new List<List<MdToken>> { new() };
        foreach (var token in tokens)
        {
            if (token is MdBreak) lines.Add([]);
            else lines[^1].Add(token);
        }
        var context = new MarkdownContext(EscapePipes: true, InCell: true);
        return string.Join("<br>", lines.Select(l => RenderLine(l, context)));
    }

    // ── Inline content ───────────────────────────────────────────────────────

    private abstract record MdToken;
    private sealed record MdText(string Text, InlineStyle Style) : MdToken;
    private sealed record MdBreak : MdToken;
    private sealed record MdImage(ComposeImage Image) : MdToken;
    private sealed record MdLink(Hyperlink Link, string Url, InlineStyle Baseline) : MdToken;

    /// <param name="EscapePipes">A "|" could make a table here.</param>
    /// <param name="InCell">In a table cell, where "&lt;br&gt;" is a line break.</param>
    /// <param name="InBrackets">In link text or a picture description, where "]" ends it.</param>
    private sealed record MarkdownContext(bool EscapePipes, bool InCell = false, bool InBrackets = false);

    private static List<MdToken> Tokens(InlineCollection inlines, InlineStyle baseline)
    {
        var tokens = new List<MdToken>();
        AddTokens(tokens, inlines, baseline);
        return tokens;
    }

    private static void AddTokens(List<MdToken> tokens, IEnumerable<Inline> inlines, InlineStyle baseline)
    {
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case LineBreak:
                    tokens.Add(new MdBreak());
                    break;
                case InlineUIContainer { Tag: ComposeImage image }:
                    tokens.Add(new MdImage(image));
                    break;
                case Run run when run.Text.Length > 0:
                    var style = EffectiveStyle(run, baseline);
                    // Neighbouring runs with the same formatting are one piece of text.
                    if (tokens.Count > 0 && tokens[^1] is MdText previous && previous.Style == style)
                        tokens[^1] = previous with { Text = previous.Text + run.Text };
                    else
                        tokens.Add(new MdText(run.Text, style));
                    break;
                case Hyperlink link:
                    var url = link.Tag as string ?? link.NavigateUri?.ToString() ?? string.Empty;
                    if (url.Length == 0) AddTokens(tokens, link.Inlines, baseline); // no target: just its text
                    else tokens.Add(new MdLink(link, url, baseline));
                    break;
                case Span span:
                    AddTokens(tokens, span.Inlines, baseline);
                    break;
            }
        }
    }

    /// <summary>The tokens line by line; a line break at the very end is reported, not a line.</summary>
    private static (List<List<MdToken>> Lines, bool TrailingBreak) SplitLines(List<MdToken> tokens)
    {
        var lines = new List<List<MdToken>> { new() };
        foreach (var token in tokens)
        {
            if (token is MdBreak) lines.Add([]);
            else lines[^1].Add(token);
        }
        bool trailing = lines.Count > 1 && lines[^1].All(t => t is MdText { Text: var s } && string.IsNullOrWhiteSpace(s));
        if (trailing) lines.RemoveAt(lines.Count - 1);
        return (lines, trailing);
    }

    // Opened in this order, so bold inside struck text closes before the strike does.
    private const string StrikeMarker = "~~";
    private const string UnderlineMarker = "++";
    private const string BoldMarker = "**";
    private const string ItalicMarker = "*";

    private static List<string> MarkersOf(InlineStyle style)
    {
        var markers = new List<string>(4);
        if (style.Strike) markers.Add(StrikeMarker);
        if (style.Underline) markers.Add(UnderlineMarker);
        if (style.Bold) markers.Add(BoldMarker);
        if (style.Italic) markers.Add(ItalicMarker);
        return markers;
    }

    /// <summary>
    /// One line of inline content. Formatting markers open and close as the formatting changes,
    /// hugging the text (Markdown ignores a marker next to a space), so a space at the edge of
    /// formatted text ends up just outside it. Leading and trailing spaces are dropped, as
    /// Markdown and HTML both drop them.
    /// </summary>
    private static string RenderLine(List<MdToken> tokens, MarkdownContext context)
    {
        tokens = KeepMarkersWhereTheyWork(tokens);
        var sb = new StringBuilder();
        var open = new List<string>();
        var pendingSpace = string.Empty;

        void CloseTo(int keep)
        {
            for (int i = open.Count - 1; i >= keep; i--) sb.Append(open[i]);
            if (open.Count > keep) open.RemoveRange(keep, open.Count - keep);
        }

        void FlushSpace()
        {
            if (sb.Length > 0) sb.Append(pendingSpace);
            pendingSpace = string.Empty;
        }

        void OpenFor(List<string> wanted)
        {
            int keep = 0;
            while (keep < open.Count && wanted.Contains(open[keep])) keep++;
            CloseTo(keep);
            FlushSpace();
            foreach (var marker in wanted.Where(m => !open.Contains(m)))
            {
                sb.Append(marker);
                open.Add(marker);
            }
        }

        for (int t = 0; t < tokens.Count; t++)
        {
            bool lastToken = t == tokens.Count - 1;
            switch (tokens[t])
            {
                case MdText { Style.Code: true } code:
                    // Code keeps its spaces; only the markers around it hug it.
                    OpenFor(MarkersOf(code.Style with { Code = false }));
                    sb.Append(CodeSpan(code.Text));
                    break;

                case MdText text:
                    var s = text.Text;
                    int lead = s.Length - s.TrimStart().Length;
                    var core = s.Trim();
                    if (core.Length == 0) { pendingSpace += s; break; }
                    pendingSpace += s[..lead];
                    var trailing = s[(lead + core.Length)..];
                    OpenFor(MarkersOf(text.Style));
                    bool linkNext = !lastToken && trailing.Length == 0 && tokens[t + 1] is MdLink;
                    EscapeText(sb, core, context, string.Concat(open), lastToken, linkNext);
                    pendingSpace = trailing;
                    break;

                case MdImage image:
                    OpenFor([]);
                    sb.Append(ImageMarkdown(image.Image, context));
                    break;

                case MdLink link:
                    // A bare address is read as one only between spaces: text against it would
                    // join the address, or keep it from being one.
                    bool spaceBefore = sb.Length == 0 || pendingSpace.Length > 0;
                    bool spaceAfter = lastToken || tokens[t + 1] is MdText { Text: var after } && after.Length > 0 && char.IsWhiteSpace(after[0]);
                    OpenFor([]);
                    sb.Append(LinkMarkdown(link, context, bareAllowed: spaceBefore && spaceAfter));
                    break;
            }
        }
        CloseTo(0);
        return sb.ToString();
    }

    /// <summary>
    /// A formatting marker only works with a space or punctuation on its outer side when there is
    /// punctuation on its inner side: "**Note:**text" stays asterisks. Where that would happen, the
    /// punctuation at the edge takes the formatting of the text beside it, so one character's
    /// formatting is lost rather than the whole span's (#1360 review). Code can't be split; its
    /// other formatting is dropped instead.
    /// </summary>
    private static List<MdToken> KeepMarkersWhereTheyWork(List<MdToken> tokens)
    {
        static bool Outer(char c) => char.IsWhiteSpace(c) || IsPunctuationOrSymbol(c);
        static char LastOf(MdToken? t) => t switch
        {
            MdText { Text.Length: > 0 } x => x.Text[^1],
            null => ' ',
            _ => ')',
        };
        static char FirstOf(MdToken? t) => t switch
        {
            MdText { Text.Length: > 0 } x => x.Text[0],
            null => ' ',
            MdLink => '[',
            _ => '!',
        };

        for (int pass = 0; pass < 4; pass++)
        {
            bool changed = false;
            var result = new List<MdToken>(tokens.Count + 2);
            for (int i = 0; i < tokens.Count; i++)
            {
                if (tokens[i] is not MdText text || MarkersOf(text.Style).Count == 0 || text.Text.Trim().Length == 0)
                {
                    result.Add(tokens[i]);
                    continue;
                }
                var prev = i > 0 ? tokens[i - 1] : null;
                var next = i + 1 < tokens.Count ? tokens[i + 1] : null;
                var s = text.Text;
                // Code is written between backticks, so its edges are punctuation.
                char first = text.Style.Code ? '`' : s[0], last = text.Style.Code ? '`' : s[^1];
                bool openerFails = !char.IsWhiteSpace(first) && IsPunctuationOrSymbol(first) && !Outer(LastOf(prev));
                bool closerFails = !char.IsWhiteSpace(last) && IsPunctuationOrSymbol(last) && !Outer(FirstOf(next));
                if (!openerFails && !closerFails)
                {
                    result.Add(text);
                    continue;
                }
                changed = true;
                if (text.Style.Code)
                {
                    result.Add(text with { Style = new InlineStyle(Code: true) });
                    continue;
                }
                int start = 0, end = s.Length;
                if (openerFails) while (start < end && IsPunctuationOrSymbol(s[start])) start++;
                if (closerFails) while (end > start && IsPunctuationOrSymbol(s[end - 1])) end--;
                var before = (prev as MdText)?.Style ?? default;
                var after = (next as MdText)?.Style ?? default;
                if (start > 0) result.Add(new MdText(s[..start], before with { Code = false }));
                if (end > start) result.Add(new MdText(s[start..end], text.Style));
                if (end < s.Length) result.Add(new MdText(s[end..], after with { Code = false }));
            }
            // Pieces that now share their neighbor's formatting are one piece of text again.
            var merged = new List<MdToken>(result.Count);
            foreach (var token in result)
            {
                if (token is MdText t && merged.Count > 0 && merged[^1] is MdText p && p.Style == t.Style)
                    merged[^1] = p with { Text = p.Text + t.Text };
                else
                    merged.Add(token);
            }
            tokens = merged;
            if (!changed) break;
        }
        return tokens;
    }

    private static string CodeSpan(string code)
    {
        int longest = 0, run = 0;
        foreach (var c in code)
        {
            run = c == '`' ? run + 1 : 0;
            longest = Math.Max(longest, run);
        }
        var fence = new string('`', longest + 1);
        // One space inside each end is stripped when both are there; add it when the code itself
        // starts or ends with a backtick, or starts and ends with a space.
        bool pad = code.StartsWith('`') || code.EndsWith('`')
                   || (code.Length > 1 && code[0] == ' ' && code[^1] == ' ' && code.Trim().Length > 0);
        return pad ? $"{fence} {code} {fence}" : fence + code + fence;
    }

    private static string ImageMarkdown(ComposeImage image, MarkdownContext context)
    {
        var alt = new StringBuilder();
        EscapeText(alt, image.Alt ?? string.Empty, context with { InBrackets = true }, openMarkers: string.Empty, lineEndNext: true, linkNext: false);
        var title = ComposeMarkdownExtension.PictureTitle(image.Alt is null ? NoDescriptionTitle : null, image.Width, image.Height);
        var sb = new StringBuilder("![").Append(alt).Append("](").Append(Destination(image.Src));
        if (title != null) sb.Append(" \"").Append(title).Append('"');
        return sb.Append(')').ToString();
    }

    private static string LinkMarkdown(MdLink link, MarkdownContext context, bool bareAllowed)
    {
        var tokens = new List<MdToken>();
        AddTokens(tokens, link.Link.Inlines, link.Baseline);
        // A web address that is its own text stays bare, as it was typed.
        if (bareAllowed && tokens is [MdText { Style: var style, Text: var text }] && style == default
            && string.Equals(text, link.Url, StringComparison.Ordinal) && BareUrl().IsMatch(link.Url))
            return link.Url;
        var (lines, _) = SplitLines(tokens);
        var inner = string.Join("\n", lines.Select(l => RenderLine(l, context with { InBrackets = true })));
        return "[" + inner + "](" + Destination(link.Url) + ")";
    }

    [GeneratedRegex(@"^https?://[^\s<>()\[\]*_~`\\]+[A-Za-z0-9/]$", RegexOptions.CultureInvariant)]
    private static partial Regex BareUrl();

    private static string Destination(string url)
    {
        if (url.Any(c => char.IsWhiteSpace(c) || c is '<' or '>'))
            return "<" + url.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("<", "\\<", StringComparison.Ordinal)
                             .Replace(">", "\\>", StringComparison.Ordinal) + ">";
        var sb = new StringBuilder(url.Length);
        for (int i = 0; i < url.Length; i++)
        {
            char c = url[i];
            if (c is '(' or ')' || (c == '\\' && i + 1 < url.Length && IsAsciiPunctuation(url[i + 1]))
                || (c == '&' && Entity().IsMatch(url[i..])))
                sb.Append('\\');
            sb.Append(c);
        }
        return sb.ToString();
    }

    [GeneratedRegex(@"^&(?:#[0-9]{1,7}|#[xX][0-9a-fA-F]{1,6}|[A-Za-z][A-Za-z0-9]{1,31});", RegexOptions.CultureInvariant)]
    private static partial Regex Entity();

    [GeneratedRegex(@"^<(?:[A-Za-z][A-Za-z0-9+.\-]{1,31}:[^\s<>]*|[^\s<>@]+@[^\s<>]+)>", RegexOptions.CultureInvariant)]
    private static partial Regex AutolinkAhead();

    [GeneratedRegex(@"(?:^|[\s(*_~])(?:mailto|tel)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AutolinkScheme();

    [GeneratedRegex(@"^<br\s*/?>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CellBreakAhead();

    /// <summary>
    /// Appends <paramref name="text"/> with a backslash before each character Markdown would read
    /// as formatting there, and no other. <paramref name="insideMarkers"/>: formatting is open, so
    /// a "*", "_", "~~" or "++" that could close it is escaped too. A neighbor outside this text is
    /// taken to be a letter, the case that escapes the most.
    /// </summary>
    private static void EscapeText(StringBuilder sb, string text, MarkdownContext context, string openMarkers,
                                   bool lineEndNext, bool linkNext)
    {
        bool insideMarkers = openMarkers.Length > 0;
        char before = sb.Length > 0 ? sb[^1] : ' ';
        char after = lineEndNext ? ' ' : 'a';
        char Prev(int i) => i > 0 ? text[i - 1] : before;

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            switch (c)
            {
                case '*' or '_' or '~' or '+':
                    int end = i;
                    while (end < text.Length && text[end] == c) end++;
                    int length = end - i;
                    char runPrev = Prev(i), runNext = end < text.Length ? text[end] : after;
                    // "~~" and "++" need two; one next to a marker of the same character is part of a longer run.
                    bool counts = c is '*' or '_' || length >= 2 || runPrev == c || runNext == c;
                    // At the end, right before an open marker of the same character, it would join it.
                    bool escape = (end == text.Length && openMarkers.Contains(c))
                                  || (counts && DelimiterRunActive(c, runPrev, runNext, insideMarkers));
                    for (int k = i; k < end; k++)
                    {
                        if (escape) sb.Append('\\');
                        sb.Append(c);
                    }
                    i = end - 1;
                    continue;

                case '\\':
                    // Before punctuation it would escape it; at the end it could be a line-break mark.
                    if (i + 1 >= text.Length || IsAsciiPunctuation(text[i + 1]))
                        sb.Append('\\');
                    break;

                case '`':
                    sb.Append('\\');
                    break;

                case '[':
                    if (OpensLink(text, i)) sb.Append('\\');
                    break;

                case ']':
                    if (context.InBrackets) sb.Append('\\');
                    break;

                case '!':
                    if (i == text.Length - 1 && linkNext) sb.Append('\\');
                    break;

                case '<':
                    var rest = text[i..];
                    if (AutolinkAhead().IsMatch(rest) || (context.InCell && CellBreakAhead().IsMatch(rest))
                        || (!rest.Contains('>') && i + 1 < text.Length && !char.IsWhiteSpace(text[i + 1])))
                        sb.Append('\\');
                    break;

                case ':':
                    // "mailto:" and "tel:" would become a link showing only what follows them.
                    if (AutolinkScheme().IsMatch(text[..i]) ) sb.Append('\\');
                    break;

                case '&':
                    if (Entity().IsMatch(text[i..])) sb.Append('\\');
                    break;

                case '|':
                    if (context.EscapePipes) sb.Append('\\');
                    break;
            }
            sb.Append(c);
        }
    }

    /// <summary>
    /// True when a run of <paramref name="c"/> between these neighbors could open emphasis, or could
    /// close emphasis that is open (CommonMark's left- and right-flanking rules).
    /// </summary>
    private static bool DelimiterRunActive(char c, char prev, char next, bool insideMarkers)
    {
        bool prevSpace = char.IsWhiteSpace(prev), nextSpace = char.IsWhiteSpace(next);
        bool prevPunct = IsPunctuationOrSymbol(prev), nextPunct = IsPunctuationOrSymbol(next);
        bool leftFlanking = !nextSpace && (!nextPunct || prevSpace || prevPunct);
        bool rightFlanking = !prevSpace && (!prevPunct || nextSpace || nextPunct);
        bool canOpen = c == '_' ? leftFlanking && (!rightFlanking || prevPunct) : leftFlanking;
        bool canClose = c == '_' ? rightFlanking && (!leftFlanking || nextPunct) : rightFlanking;
        return canOpen || (canClose && insideMarkers);
    }

    private static bool IsPunctuationOrSymbol(char c) => char.IsPunctuation(c) || char.IsSymbol(c);

    private static bool IsAsciiPunctuation(char c) => c < 128 && (char.IsPunctuation(c) || char.IsSymbol(c));

    /// <summary>
    /// A "[" is a link's start only with a "]" after it followed by "(", "[" or ":" (an inline,
    /// reference, or definition); with no "]" in this text the rest of the line is unknown.
    /// "[x] done" stays as it is.
    /// </summary>
    private static bool OpensLink(string text, int at)
    {
        bool sawClose = false;
        for (int i = at + 1; i < text.Length; i++)
        {
            if (text[i] != ']') continue;
            sawClose = true;
            if (i + 1 >= text.Length || text[i + 1] is '(' or '[' or ':') return true;
        }
        return !sawClose;
    }

    /// <summary>
    /// Markdown text with its backslash escapes and line-break marks taken out: the text a reader
    /// sees, for comparing Markdown with plain text.
    /// </summary>
    public static string WithoutMarkdownEscapes(string markdown)
    {
        var sb = new StringBuilder(markdown.Length);
        for (int i = 0; i < markdown.Length; i++)
        {
            char c = markdown[i];
            if (c == '\\')
            {
                if (i + 1 < markdown.Length && IsAsciiPunctuation(markdown[i + 1]))
                {
                    sb.Append(markdown[++i]);
                    continue;
                }
                if (i + 1 >= markdown.Length || markdown[i + 1] is '\n' or '\r')
                {
                    // A line-break mark, and the space written before it.
                    while (sb.Length > 0 && sb[^1] == ' ') sb.Length--;
                    continue;
                }
            }
            sb.Append(c);
        }
        return sb.ToString();
    }
}

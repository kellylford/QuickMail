using System.Windows.Documents;
using QuickMail.Helpers;
using QuickMail.Services;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Switching a new message from HTML to Markdown and back keeps it as it was (#1360). Each case
/// is a document the HTML editor can hold, written as the HTML that loads it. The message after
/// HTML → Markdown → HTML must be the same document as the one the editor would have after saving
/// and reopening a draft (<c>FromHtml(ToHtml(doc))</c>, the editor's own normal form), and the
/// Markdown must come back the same when switched again.
/// </summary>
[Collection("WpfTests")]
public class ComposeModeRoundTripTests
{
    private static readonly MarkdownService Svc = new();

    private static FlowDocument Doc(string html) => RichTextDocumentConverter.FromHtml(html);

    private static string Html(FlowDocument doc) => RichTextDocumentConverter.ToHtml(doc);

    private static string Md(FlowDocument doc) => RichTextDocumentConverter.ToMarkdown(doc);

    /// <summary>What switching to Markdown and back to HTML leaves in the editor.</summary>
    private static FlowDocument ThroughMarkdown(FlowDocument doc) => Doc(Svc.ToHtml(Md(doc)));

    private static void AssertHtmlRoundTrip(string html)
    {
        var expected = Html(Doc(Html(Doc(html))));
        var markdown = Md(Doc(html));
        var back = ThroughMarkdown(Doc(html));

        Assert.Equal(expected, Html(back));
        // And again: the Markdown written the second time is the same text.
        Assert.Equal(markdown, Md(back));
    }

    // ── Each loss found in review, and what already survived ─────────────────

    [StaTheory]
    // 1. Empty lines the user typed (every empty line is an empty paragraph since #1130).
    [InlineData("<p>Thanks</p><p><br /></p><p>Kelly</p>")]
    [InlineData("<p>Hi Bob,</p><p><br /></p><p>Body text.</p><p><br /></p><p><br /></p><p>Thanks</p><p>Kelly</p>")]
    [InlineData("<p><br /></p><p><br /></p><p>Starts with two empty lines</p>")]
    [InlineData("<p>Ends with an empty line</p><p><br /></p>")]
    [InlineData("<p>a</p><p><br /></p><p><br /></p><p><br /></p>")]
    [InlineData("<blockquote><p>q</p><p><br /></p><p>r</p></blockquote>")]
    [InlineData("<blockquote><p><br /></p><p>q</p><p><br /></p></blockquote><p>after</p>")]
    [InlineData("<blockquote><p>q</p></blockquote><p><br /></p><blockquote><p>r</p></blockquote>")]
    [InlineData("<ul><li>a</li></ul><p><br /></p><p>after the list</p>")]
    [InlineData("<h2>Title</h2><p><br /></p><p>text</p>")]
    [InlineData("<pre><code>code\n\nwith a blank line\n</code></pre><p><br /></p><p>text</p>")]
    [InlineData("<p><br /></p><p><br /></p>")]
    // 2. Underline.
    [InlineData("<p>This is <u>underlined</u> text.</p>")]
    [InlineData("<p><u>whole line</u></p>")]
    [InlineData("<p><strong><u>bold and underlined</u></strong> and <em><u>both</u></em></p>")]
    [InlineData("<p>C++ and ++i and a++b</p>")]
    // 3. Picture sizes, with and without a description.
    [InlineData("<p><img src=\"cid:a@quickmail\" alt=\"Chart\" width=\"320\" height=\"200\" style=\"max-width: 100%; height: auto;\" /></p>")]
    [InlineData("<p><img src=\"cid:b@quickmail\" width=\"64\" height=\"48\" /></p>")]
    [InlineData("<p><img src=\"cid:c@quickmail\" alt=\"\" width=\"10\" height=\"10\" /></p>")]
    [InlineData("<p>Before <img src=\"https://example.com/x.png\" alt=\"X\" /> after</p>")]
    // 4. Text that looks like Markdown stays text.
    [InlineData("<p>1. not a list</p>")]
    [InlineData("<p>12) not a list either</p>")]
    [InlineData("<p>- not a list</p>")]
    [InlineData("<p>* not a list</p>")]
    [InlineData("<p>+ not a list</p>")]
    [InlineData("<p>&gt; not a quote</p>")]
    [InlineData("<p># not a heading</p>")]
    [InlineData("<p>###### not a heading</p>")]
    [InlineData("<p>a *note* and _this_ and 2*3*4 and snake_case_name</p>")]
    [InlineData("<p>**not bold** and __not bold__</p>")]
    [InlineData("<p>`not code` and ``two``</p>")]
    [InlineData("<p>[not a link](cid:x) and [x] done</p>")]
    [InlineData("<p>![not a picture](cid:y)</p>")]
    [InlineData("<p>~~not struck~~ and ~one~ and a~b</p>")]
    [InlineData("<p>ends with a backslash \\</p>")]
    [InlineData("<p>C:\\Users\\kelly and \\* and \\\\</p>")]
    [InlineData("<p>| not | a table |</p>")]
    [InlineData("<p>a | b<br />--|--<br />c | d</p>")]
    [InlineData("<p>Kelly<br />---</p>")]
    [InlineData("<p>Kelly<br />===</p>")]
    [InlineData("<p>---</p>")]
    [InlineData("<p>***</p>")]
    [InlineData("<p>___</p>")]
    [InlineData("<p>~~~</p>")]
    [InlineData("<p>```</p>")]
    [InlineData("<p>&lt;https://example.com&gt; and &lt;a@b.com&gt; and x &lt; y</p>")]
    [InlineData("<p>&amp;amp; and &amp;nbsp; and &amp;#42; and Q&amp;A</p>")]
    [InlineData("<p>[ref]: /path</p>")]
    [InlineData("<p>Wow!<a href=\"https://example.com\">link</a></p>")]
    [InlineData("<p>line one<br />- line two<br /># line three<br />&gt; line four<br />1. line five</p>")]
    [InlineData("<p>    indented text</p>")]
    // 5. Shift+Enter inside a heading, and at the end of a block.
    [InlineData("<h2>First line<br />second line</h2>")]
    [InlineData("<h3>a<br /><br />b</h3>")]
    [InlineData("<h1>Title<br /><br /></h1><p>b</p>")]
    [InlineData("<h2>Title<br /><br /><br /></h2><p>b</p>")]
    [InlineData("<h4>C# #</h4>")]
    [InlineData("<h2>#</h2>")]
    [InlineData("<p>Kelly<br /><br /></p>")]
    [InlineData("<p>a<br /><br /><br /></p><p>b</p>")]
    [InlineData("<p>a<br /><br />b</p>")]
    [InlineData("<p>a<br /><br /><br />b</p>")]
    [InlineData("<p><br />starts with a line break</p>")]
    [InlineData("<ul><li>item ending in Shift+Enter<br /><br /></li><li>b</li></ul>")]
    [InlineData("<blockquote><p>quoted<br /><br /></p></blockquote>")]
    // 6. Tables.
    [InlineData("<table><tr><td>a</td><td>b</td></tr><tr><td>c</td><td>d</td></tr></table>")]
    [InlineData("<table><tr><th scope=\"col\">H1</th><th scope=\"col\">H2</th></tr><tr><td>a</td><td>b</td></tr></table>")]
    [InlineData("<table><tr><th style=\"text-align: right;\">N</th></tr><tr><td style=\"text-align: right;\">1</td></tr></table>")]
    [InlineData("<table><tr><td style=\"text-align: center;\">a</td><td>b</td></tr><tr><td style=\"text-align: center;\">c</td><td>d</td></tr></table>")]
    [InlineData("<table><tr><th>H</th></tr><tr><td>line one<br />line two</td></tr></table>")]
    [InlineData("<table><tr><th>H</th></tr><tr><td>a | b and &lt;br&gt; as text</td></tr></table>")]
    [InlineData("<table><tr><th>H</th></tr><tr><td><strong>bold</strong> <a href=\"https://example.com\">link</a></td></tr></table>")]
    // 7. Inline code with other formatting.
    [InlineData("<p><strong><code>bold code</code></strong> and <em><code>italic code</code></em></p>")]
    [InlineData("<p><del><code>struck code</code></del> and <u><code>underlined code</code></u></p>")]
    [InlineData("<p><code>code with ` a backtick</code> and <code>`starts</code></p>")]
    // 8. Two lists of the same kind in a row.
    [InlineData("<ul><li>a</li></ul><ul><li>b</li></ul>")]
    [InlineData("<ol><li>a</li></ol><ol><li>b</li></ol><ol><li>c</li></ol>")]
    [InlineData("<ul><li>a</li></ul><p><br /></p><ul><li>b</li></ul>")]
    [InlineData("<ul><li>a</li></ul><ol><li>b</li></ol>")]
    // Mixed formatting.
    [InlineData("<p><strong>bold <em>both</em> bold</strong> plain</p>")]
    [InlineData("<p><strong>a</strong><em>b</em></p>")]
    [InlineData("<p><del>struck <strong>and bold</strong></del></p>")]
    [InlineData("<p><a href=\"https://example.com\"><strong>bold link</strong></a></p>")]
    [InlineData("<p><a href=\"https://en.wikipedia.org/wiki/C_(programming_language)\">C</a></p>")]
    [InlineData("<p><a href=\"mailto:a@b.com\">a@b.com</a> and <a href=\"https://example.com/\">https://example.com/</a></p>")]
    // Already survived: headings, nested lists, quotes, code, rules, links, pictures, strike, Shift+Enter.
    [InlineData("<h1>One</h1><h2>Two</h2><h6>Six</h6>")]
    [InlineData("<ul><li>parent<ul><li>child</li></ul></li><li>next</li></ul>")]
    [InlineData("<ol><li>one<ol><li>one point one</li></ol></li></ol>")]
    [InlineData("<blockquote><p>q</p><blockquote><p>nested</p></blockquote></blockquote>")]
    [InlineData("<blockquote><h2>Heading in a quote</h2><ul><li>list in a quote</li></ul></blockquote>")]
    [InlineData("<pre><code class=\"language-csharp\">var x = 1;\nvar y = \"```\";\n</code></pre>")]
    [InlineData("<hr /><p>after a rule</p>")]
    [InlineData("<p><a href=\"https://example.com\">QuickMail</a></p>")]
    [InlineData("<p><img src=\"cid:d@quickmail\" alt=\"Logo\" /> and <img src=\"cid:e@quickmail\" /></p>")]
    [InlineData("<p><del>struck</del></p>")]
    [InlineData("<p>Line one<br />Line two</p>")]
    // Found in review.
    [InlineData("<p><a href=\"https://example.com\">https://example.com</a>abc</p>")]
    [InlineData("<p><a href=\"https://example.com\">https://example.com</a>/more</p>")]
    [InlineData("<p>x<a href=\"https://example.com\">https://example.com</a></p>")]
    [InlineData("<p><a href=\"https://example.com\">https://example.com</a><strong>bold</strong></p>")]
    [InlineData("<p><u>C+</u></p>")]
    [InlineData("<p><del>a~</del> b</p>")]
    [InlineData("<p><em>a*</em> b</p>")]
    [InlineData("<table><tr><th>H</th></tr><tr><td>a<br /><br /></td></tr></table>")]
    [InlineData("<table><tr><th>H</th></tr><tr><td><p>a</p><p><br /></p></td></tr></table>")]
    [InlineData("<p>a <code>  </code> b and <code> a </code></p>")]
    [InlineData("<p>mailto:a@b.com and tel:123</p>")]
    public void HtmlToMarkdownToHtmlKeepsTheMessage(string html) => AssertHtmlRoundTrip(html);

    // ── What the Markdown reads like ─────────────────────────────────────────

    [StaTheory]
    [InlineData("<p>Thanks</p><p><br /></p><p>Kelly</p>", "Thanks\n\n\nKelly")]
    [InlineData("<p>Thanks</p><p>Kelly</p>", "Thanks\n\nKelly")]
    [InlineData("<p>This is <u>underlined</u>.</p>", "This is ++underlined++.")]
    [InlineData("<p><img src=\"cid:a@quickmail\" alt=\"Chart\" width=\"320\" height=\"200\" /></p>", "![Chart](cid:a@quickmail \"320x200\")")]
    [InlineData("<p><img src=\"cid:b@quickmail\" width=\"64\" height=\"48\" /></p>", "![](cid:b@quickmail \"no description, 64x48\")")]
    [InlineData("<p>1. not a list</p>", "1\\. not a list")]
    [InlineData("<p>- a *note*</p>", "\\- a \\*note*")]
    [InlineData("<p>snake_case and C++ and a * b</p>", "snake_case and C++ and a * b")]
    [InlineData("<p>- [x] done</p>", "\\- [x] done")]
    [InlineData("<h2>First<br />second</h2>", "## First \\\n## second")]
    [InlineData("<p>Kelly<br /><br /></p>", "Kelly \\")]
    [InlineData("<p>a<br /><br />b</p>", "a\n\\\nb")]
    [InlineData("<table><tr><td>a</td><td>b<br />c</td></tr></table>", "|  |  |\n| --- | --- |\n| a | b<br>c |")]
    [InlineData("<ul><li>a</li></ul><ul><li>b</li></ul>", "- a\n\n* b")]
    [InlineData("<ol><li>a</li></ol><ol><li>b</li></ol>", "1. a\n\n1) b")]
    [InlineData("<p><strong><code>x</code></strong></p>", "**`x`**")]
    [InlineData("<blockquote><p>q</p><p><br /></p><p>r</p></blockquote>", "> q\n>\n>\n> r")]
    public void HtmlToMarkdownReadsAsWritten(string html, string markdown)
    {
        Assert.Equal(markdown, Md(Doc(html)));
    }

    // ── Markdown → HTML → Markdown ───────────────────────────────────────────

    [StaTheory]
    [InlineData("Alpha\n\n\nBeta")]
    [InlineData("Alpha\n\n\n\nBeta")]
    [InlineData("\nLeading empty line")]
    [InlineData("Trailing empty line\n")]
    [InlineData("This is ++underlined++.")]
    [InlineData("![Chart](cid:a@quickmail \"320x200\")")]
    [InlineData("![](cid:b@quickmail \"no description, 64x48\")")]
    [InlineData("## First \\\n## second")]
    [InlineData("Kelly \\")]
    [InlineData("a\n\\\nb")]
    [InlineData("|  |  |\n| --- | --- |\n| a | b<br>c |")]
    [InlineData("- a\n\n* b")]
    [InlineData("1. a\n\n1) b")]
    [InlineData("**`x`**")]
    [InlineData("> q\n>\n>\n> r")]
    [InlineData("1\\. not a list")]
    [InlineData("snake_case and C++ and a * b and 2\\*3")]
    [InlineData("Hello **world**, *you*, ~~old~~ and `code`.")]
    public void MarkdownToHtmlToMarkdownIsExact(string markdown)
    {
        Assert.Equal(markdown, Md(Doc(Svc.ToHtml(markdown))));
    }

    [StaTheory]
    // Normalized, and reads the same.
    [InlineData("_a_ and __b__", "*a* and **b**")]
    [InlineData("* a\n* b", "- a\n- b")]
    [InlineData("- a\n\n- b", "- a\n- b")]
    [InlineData("Title\n=====", "# Title")]
    [InlineData("    code", "```\ncode\n```")]
    public void MarkdownToHtmlToMarkdownNormalizes(string markdown, string expected)
    {
        Assert.Equal(expected, Md(Doc(Svc.ToHtml(markdown))));
    }

    // ── How it reads in a sent Markdown message ──────────────────────────────

    [Fact]
    public void SentMarkdownUnderlineIsInsAndASizedPictureKeepsItsSize()
    {
        Assert.Equal("<p>a <ins>b</ins></p>\n", Svc.ToHtml("a ++b++"));
        var html = Svc.ToHtml("![Chart](cid:a@quickmail \"320x200\")");
        Assert.Contains("width=\"320\"", html);
        Assert.Contains("height=\"200\"", html);
        Assert.DoesNotContain("title=", html);
    }

    [Fact]
    public void SentMarkdownAnUndescribedPictureKeepsItsMarkAndSize()
    {
        var html = Svc.ToHtml("![](cid:b@quickmail \"no description, 64x48\")");
        Assert.Contains("title=\"no description\"", html);
        Assert.Contains("width=\"64\"", html);
    }

    [Fact]
    public void SentMarkdownATitleEndingInASizeStaysATitle()
    {
        var html = Svc.ToHtml("![t](https://example.com/a.png \"Screenshot, 1920x1080\")");
        Assert.Contains("title=\"Screenshot, 1920x1080\"", html);
        Assert.DoesNotContain("width=", html);
    }

    [Fact]
    public void SentMarkdownABackslashEndingAWordStaysText()
    {
        Assert.Equal("<p>Save it to C:\\Temp\\</p>\n", Svc.ToHtml("Save it to C:\\Temp\\"));
    }

    [Fact]
    public void SentMarkdownATitleThatIsNotASizeStaysATitle()
    {
        var html = Svc.ToHtml("![a](https://example.com/a.png \"A chart, 2024\")");
        Assert.Contains("title=\"A chart, 2024\"", html);
        Assert.DoesNotContain("width=", html);
    }

    [Theory]
    // Ordinary Markdown renders as it did.
    [InlineData("# Title\n\nPara one\n\nPara two", "<h1>Title</h1>\n<p>Para one</p>\n<p>Para two</p>\n")]
    [InlineData("- a\n- b", "<ul>\n<li>a</li>\n<li>b</li>\n</ul>\n")]
    [InlineData("C++ and a\\b", "<p>C++ and a\\b</p>\n")]
    [InlineData("| A | B |\n| --- | --- |\n| 1 | 2 |", "<table>\n<thead>\n<tr>\n<th>A</th>\n<th>B</th>\n</tr>\n</thead>\n<tbody>\n<tr>\n<td>1</td>\n<td>2</td>\n</tr>\n</tbody>\n</table>\n")]
    public void SentMarkdownOrdinaryMarkdownIsUnchanged(string markdown, string html)
    {
        Assert.Equal(html, Svc.ToHtml(markdown));
    }

    [Fact]
    public void SentMarkdownExtraBlankLinesAreEmptyLines()
    {
        Assert.Equal("<p>a</p>\n<p><br /></p>\n<p>b</p>\n", Svc.ToHtml("a\n\n\nb"));
    }

    [Fact]
    public void SentMarkdownABrInACellIsALineBreakOnlyInACell()
    {
        Assert.Contains("<td>a<br />", Svc.ToHtml("| H |\n| --- |\n| a<br>b |"));
        Assert.Contains("<td>a&lt;br&gt;b</td>", Svc.ToHtml("| H |\n| --- |\n| a\\<br>b |"));
        Assert.Equal("<p>a&lt;br&gt;b</p>\n", Svc.ToHtml("a<br>b"));
    }

    [Fact]
    public void SentMarkdownHtmlStaysDisabled()
    {
        var html = Svc.ToHtml("<script>alert(1)</script>\n\n<b onclick=\"x\">b</b> ++<i>u</i>++");
        Assert.DoesNotContain("<script", html);
        Assert.DoesNotContain("<b ", html);
        Assert.DoesNotContain("<i>", html);
    }

    [Fact]
    public void SentMarkdownASizeCanOnlyBeNumbers()
    {
        var html = Svc.ToHtml("![a](cid:x \"1x1\\\" onload=\\\"y\")");
        Assert.DoesNotContain("onload=\"", html);
        Assert.DoesNotContain("width=", html);
    }

    [StaTheory]
    // Markdown has no way to put a marker between punctuation and a letter, so the punctuation at
    // that edge takes the formatting beside it; the rest keeps its formatting, and no asterisks show.
    [InlineData("<p><strong>Note:</strong>text</p>", "<p><strong>Note</strong>:text</p>")]
    [InlineData("<p><em>Hello.</em>World</p>", "<p><em>Hello</em>.World</p>")]
    [InlineData("<p>Price<strong>(5)</strong></p>", "<p>Price(<strong>5)</strong></p>")]
    [InlineData("<p>a<strong>.</strong>b</p>", "<p>a.b</p>")]
    [InlineData("<p><del>a.</del>b</p>", "<p><del>a</del>.b</p>")]
    [InlineData("<p>a<strong><code>x</code></strong></p>", "<p>a<code>x</code></p>")]
    public void FormattingAtAPunctuationEdgeKeepsAllButThatCharacter(string html, string expected)
    {
        Assert.Equal(expected, Html(ThroughMarkdown(Doc(html))));
    }

    [StaFact]
    public void ALinkAddressWithAngleBracketsStaysALink()
    {
        // Markdown writes the brackets percent-encoded, which is the same address.
        var back = ThroughMarkdown(Doc("<p><a href=\"https://x.com/a&lt;b&gt;c\">lt</a></p>"));
        Assert.Equal("<p><a href=\"https://x.com/a%3Cb%3Ec\">lt</a></p>", Html(back));
    }

    [StaFact]
    public void AWebAddressTypedAsTextBecomesALink()
    {
        // The one deliberate difference: Markdown links a bare address, as the reading pane and
        // other mail programs do. The text itself is unchanged.
        var back = ThroughMarkdown(Doc("<p>See https://example.com/page today</p>"));
        Assert.Equal("<p>See <a href=\"https://example.com/page\">https://example.com/page</a> today</p>", Html(back));
    }

    // ── Plain Text is not affected ───────────────────────────────────────────

    [StaFact]
    public void WithoutMarkdownEscapesGivesTheTextBack()
    {
        var doc = Doc("<p>a *note*, 2*3, [x](y), C:\\dir and # hash</p><p>- dash</p><p>Kelly<br /><br /></p>");
        Assert.Equal(
            RichTextDocumentConverter.ToPlainText(doc).Replace("\r\n", "\n").TrimEnd('\n'),
            RichTextDocumentConverter.WithoutMarkdownEscapes(Md(doc)).Replace("\n\n", "\n"));
    }
}

using QuickMail.Services;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Tests for MarkdownService: Markdown → HTML rendering, plain-text conversion,
/// plain-text escaping, and the email document wrapper.
/// </summary>
public class MarkdownServiceTests
{
    private readonly MarkdownService _svc = new();

    [Fact]
    public void ToHtml_BasicMarkdown_RendersStrongAndEm()
    {
        var html = _svc.ToHtml("This is **bold** and *italic*.");
        Assert.Contains("<strong>bold</strong>", html);
        Assert.Contains("<em>italic</em>", html);
    }

    [Fact]
    public void ToHtml_Heading_RendersH2()
    {
        var html = _svc.ToHtml("## Section");
        Assert.Contains("<h2", html);
        Assert.Contains("Section", html);
    }

    [Fact]
    public void ToHtml_Table_RendersHtmlTable()
    {
        var html = _svc.ToHtml("| A | B |\n|---|---|\n| 1 | 2 |");
        Assert.Contains("<table>", html);
        Assert.Contains("<td>1</td>", html);
    }

    [Fact]
    public void ToHtml_FencedCodeBlock_RendersPreCode()
    {
        var html = _svc.ToHtml("```\nvar x = 1;\n```");
        Assert.Contains("<pre><code>", html);
        Assert.Contains("var x = 1;", html);
    }

    [Fact]
    public void ToHtml_Link_RendersAnchor()
    {
        var html = _svc.ToHtml("[QuickMail](https://example.com)");
        Assert.Contains("<a href=\"https://example.com\">QuickMail</a>", html);
    }

    [Fact]
    public void ToHtml_SoftLineBreak_BecomesBr()
    {
        var html = _svc.ToHtml("line one\nline two");
        Assert.Contains("<br", html);
    }

    [Fact]
    public void ToHtml_RawHtml_IsNeutralized()
    {
        // DisableHtml: raw markup in Markdown must not pass through as active HTML.
        var html = _svc.ToHtml("<script>alert(1)</script>");
        Assert.DoesNotContain("<script>", html);
    }

    [Fact]
    public void ToHtml_Empty_ReturnsEmpty()
    {
        Assert.Equal(string.Empty, _svc.ToHtml(""));
    }

    [Fact]
    public void ToPlainText_StripsFormatting()
    {
        var text = _svc.ToPlainText("# Hello\n\nThis is **bold**.");
        Assert.Contains("Hello", text);
        Assert.Contains("This is bold.", text);
        Assert.DoesNotContain("**", text);
        Assert.DoesNotContain("#", text);
    }

    [Fact]
    public void ToPlainText_Link_KeepsUrl()
    {
        var text = _svc.ToPlainText("[Click here](https://example.com)");
        Assert.Contains("Click here", text);
        Assert.Contains("https://example.com", text);
    }

    [Fact]
    public void PlainTextToHtml_EscapesEntities()
    {
        var html = _svc.PlainTextToHtml("a < b & c > d");
        Assert.Contains("&lt;", html);
        Assert.Contains("&amp;", html);
        Assert.DoesNotContain("a < b", html);
    }

    [Fact]
    public void PlainTextToHtml_ParagraphsAndLineBreaks()
    {
        var html = _svc.PlainTextToHtml("para one\nstill para one\n\npara two");
        // One line is one paragraph, and the empty line an empty paragraph of its own (#1130).
        Assert.Equal("<p>para one</p>\n<p>still para one</p>\n<p><br /></p>\n<p>para two</p>\n", html);
    }

    [Fact]
    public void PlainTextToHtml_LeadingBlankParagraph_PreservesTypingArea()
    {
        // Reply bodies start with "\n\n" so there is a blank paragraph above the
        // attribution. That blank paragraph must survive conversion so the cursor
        // lands in it rather than directly on the quoted text.
        var html = _svc.PlainTextToHtml("\n\nOn Monday, alice wrote:\n> hello");
        Assert.StartsWith("<p><br /></p>", html);
        Assert.Contains("<p>On Monday, alice wrote:</p>", html);
    }

    [Fact]
    public void PlainTextToHtml_QuotedLines_BecomeABlockquote()
    {
        // #729: a reply switched to HTML used to send literal ">" characters.
        var html = _svc.PlainTextToHtml("\n\nOn Monday, alice wrote:\n> hello\n> there\n>\n> > older");
        // Every line is kept as one line (#1130): two empty paragraphs above the attribution, and
        // the quote's bare ">" line an empty paragraph inside the quote.
        Assert.Equal(
            "<p><br /></p>\n<p><br /></p>\n<p>On Monday, alice wrote:</p>\n" +
            "<blockquote>\n<p>hello</p>\n<p>there</p>\n<p><br /></p>\n" +
            "<blockquote>\n<p>older</p>\n</blockquote>\n</blockquote>\n",
            html);
        Assert.DoesNotContain("&gt;", html);
    }

    [Fact]
    public void PlainTextToHtml_TextAfterAQuote_ClosesIt()
    {
        var html = _svc.PlainTextToHtml("> quoted\n-- \nsig");
        Assert.Equal("<blockquote>\n<p>quoted</p>\n</blockquote>\n<p>-- </p>\n<p>sig</p>\n", html);
    }

    [Fact]
    public void WrapDocument_ProducesValidHtml5Document()
    {
        var doc = _svc.WrapDocument("<p>hi</p>", "Lunch Friday");
        Assert.StartsWith("<!DOCTYPE html>", doc);
        Assert.Contains("<html lang=\"", doc);
        Assert.Contains("<meta charset=\"utf-8\" />", doc);
        Assert.Contains("<title>Lunch Friday</title>", doc);
        Assert.Contains("font-family", doc);
        Assert.Contains("<p>hi</p>", doc);
        Assert.EndsWith("</html>", doc);
    }

    [Fact]
    public void WrapDocument_NoSubject_StillHasTitle()
    {
        var doc = _svc.WrapDocument("<p>hi</p>");
        Assert.Contains("<title>Email message</title>", doc);
    }

    [Fact]
    public void WrapDocument_TitleIsEncoded()
    {
        var doc = _svc.WrapDocument("<p>hi</p>", "Q3 <results> & more");
        Assert.Contains("<title>Q3 &lt;results&gt; &amp; more</title>", doc);
        Assert.DoesNotContain("<title>Q3 <results>", doc);
    }

    [Fact]
    public void ToHtml_TaskListSyntax_StaysLiteralText_NoInputElements()
    {
        // Task-list checkboxes render as unlabeled <input> elements, which fail
        // WCAG 4.1.2 and are stripped by most mail clients — the pipeline keeps
        // the bracket syntax as literal, accessible text instead.
        var html = _svc.ToHtml("- [x] done\n- [ ] not yet");
        Assert.DoesNotContain("<input", html);
        Assert.Contains("[x] done", html);
    }

    [Fact]
    public void ToHtml_Strikethrough_RendersDel()
    {
        var html = _svc.ToHtml("~~gone~~");
        Assert.Contains("<del>gone</del>", html);
    }

    [Fact]
    public void HtmlToPlainText_DelegatesToStripper()
    {
        Assert.Equal("hello world", _svc.HtmlToPlainText("<p>hello <strong>world</strong></p>"));
    }
}

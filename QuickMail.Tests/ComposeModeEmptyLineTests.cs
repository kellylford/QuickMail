using System.Collections.Generic;
using System.Linq;
using System.Windows.Documents;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Empty lines survive a switch between Plain Text and HTML (#1130). Typing "Alpha", Enter twice,
/// "Beta gamma delta", Enter, "Hi" in Plain Text and switching to HTML used to lose the empty line:
/// <see cref="MarkdownService.PlainTextToHtml"/> read a blank line as the boundary between two
/// paragraphs, and the editor shows paragraphs as lines. Each empty line is now an empty paragraph,
/// and <see cref="RichTextDocumentConverter.ToPlainText"/> turns each empty paragraph back into one
/// empty line. Markdown keeps its own meaning: there a blank line separates paragraphs.
/// </summary>
[Collection("WpfTests")]
public class ComposeModeEmptyLineTests
{
    private static readonly MarkdownService Markdown = new();

    private const string Repro = "Alpha\n\nBeta gamma delta\nHi";

    private static FlowDocument PlainToDocument(string plain) =>
        RichTextDocumentConverter.FromHtml(Markdown.PlainTextToHtml(plain));

    private static string DocumentToPlain(FlowDocument doc) =>
        RichTextDocumentConverter.ToPlainText(doc).Replace("\r\n", "\n");

    /// <summary>Each top-level paragraph's text, with an empty paragraph as "".</summary>
    private static List<string> Lines(FlowDocument doc) =>
        doc.Blocks.OfType<Paragraph>()
            .Select(p => new TextRange(p.ContentStart, p.ContentEnd).Text.Replace("\r\n", "\n"))
            .ToList();

    // ── Plain Text → HTML ─────────────────────────────────────────────────────

    [StaFact]
    public void Repro_TheEmptyLineIsAnEmptyParagraph()
    {
        var doc = PlainToDocument(Repro);

        Assert.Equal(["Alpha", "", "Beta gamma delta\nHi"], Lines(doc));
        Assert.Empty(((Paragraph)doc.Blocks.ElementAt(1)).Inlines);
    }

    [StaTheory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void EmptyLinesBetweenText_AreEachAnEmptyParagraph(int emptyLines)
    {
        var plain = "First" + new string('\n', emptyLines + 1) + "Second";

        var expected = new List<string> { "First" };
        expected.AddRange(Enumerable.Repeat(string.Empty, emptyLines));
        expected.Add("Second");
        Assert.Equal(expected, Lines(PlainToDocument(plain)));
    }

    [StaFact]
    public void LeadingEmptyLine_IsAnEmptyParagraph()
    {
        Assert.Equal(["", "Alpha"], Lines(PlainToDocument("\nAlpha")));
    }

    [StaFact]
    public void TrailingEmptyLine_IsAnEmptyParagraph()
    {
        Assert.Equal(["Alpha", ""], Lines(PlainToDocument("Alpha\n")));
    }

    [StaFact]
    public void WindowsLineEnds_KeepTheEmptyLineToo()
    {
        Assert.Equal(["Alpha", "", "Beta gamma delta\nHi"], Lines(PlainToDocument(Repro.Replace("\n", "\r\n"))));
    }

    [StaFact]
    public void ABrowserEmptyLine_LoadsAsOneEmptyParagraph()
    {
        // <p><br /></p> is what PlainTextToHtml writes, and Gmail writes <div><br></div>: a browser
        // shows each as one blank line, not two.
        var doc = RichTextDocumentConverter.FromHtml("<p>a</p><p><br /></p><div><br></div><p>b</p>");

        Assert.Equal(["a", "", "", "b"], Lines(doc));
        Assert.All(doc.Blocks.OfType<Paragraph>().Skip(1).Take(2), p => Assert.Empty(p.Inlines));
    }

    [StaFact]
    public void ALineBreakWithTextAround_IsKept()
    {
        var doc = RichTextDocumentConverter.FromHtml("<p>a<br />b</p>");
        Assert.Equal(["a\nb"], Lines(doc));
    }

    // ── Plain Text → HTML → Plain Text ────────────────────────────────────────

    [StaTheory]
    [InlineData(Repro)]
    [InlineData("First\n\nSecond")]
    [InlineData("First\n\n\nSecond")]
    [InlineData("First\n\n\n\nSecond")]
    [InlineData("\nAlpha\nBeta")]
    [InlineData("Alpha\nBeta\n")]
    [InlineData("\n\nAlpha\n\n\nBeta\n\n")]
    [InlineData("Line one\nLine two\nLine three")]
    [InlineData("Para one line one\nPara one line two\n\nPara two")]
    public void PlainToHtmlToPlain_GivesBackTheSameText(string plain)
    {
        Assert.Equal(plain, DocumentToPlain(PlainToDocument(plain)));
    }

    [StaFact]
    public void EmptyDocument_IsEmptyText()
    {
        Assert.Equal(string.Empty, DocumentToPlain(RichTextDocumentConverter.FromHtml("")));
    }

    // ── HTML → Plain Text ────────────────────────────────────────────────────

    [StaFact]
    public void HtmlParagraphsWithText_StaySeparatedByOneBlankLine()
    {
        // Lines typed in the HTML editor with Enter are paragraphs; going to Plain Text they keep
        // the blank line between them that they have always had.
        Assert.Equal("a\n\nb", DocumentToPlain(RichTextDocumentConverter.FromHtml("<p>a</p><p>b</p>")));
    }

    [StaTheory]
    [InlineData("<p>a</p><p></p><p>b</p>", "a\n\nb")]
    [InlineData("<p>a</p><p></p><p></p><p>b</p>", "a\n\n\nb")]
    [InlineData("<p>a</p><p></p><p></p><p></p><p>b</p>", "a\n\n\n\nb")]
    [InlineData("<p></p><p>a</p>", "\na")]
    [InlineData("<p>a</p><p></p>", "a\n")]
    public void EmptyParagraphs_AreEachOneEmptyLine(string html, string expected)
    {
        Assert.Equal(expected, DocumentToPlain(RichTextDocumentConverter.FromHtml(html)));
    }

    [StaFact]
    public void EmptyParagraphInAQuote_IsABareQuoteMarker()
    {
        var doc = RichTextDocumentConverter.FromHtml("<p>Reply</p><blockquote><p>one</p><p></p><p></p><p>two</p></blockquote>");
        Assert.Equal("Reply\n\n> one\n>\n>\n> two", DocumentToPlain(doc));
    }

    // ── Through the view model ───────────────────────────────────────────────

    private static ComposeViewModel NewVm() => new(new StubSmtpService(), new StubAccountService(),
        new StubCredentialService(), new StubImapMailService(), new StubTemplateService());

    [StaFact]
    public void SetMode_Repro_PlainToHtmlAndBack_KeepsTheEmptyLine_WithoutAsking()
    {
        var vm = NewVm();
        vm.Body = Repro;
        string? loaded = null;
        vm.LoadHtmlIntoEditorRequested += html => loaded = html;

        Assert.True(vm.SetMode(ComposeMode.Html));
        Assert.NotNull(loaded);
        var doc = RichTextDocumentConverter.FromHtml(loaded!);
        Assert.Equal(["Alpha", "", "Beta gamma delta\nHi"], Lines(doc));

        // Back to Plain Text: nothing to lose, so no question (#887), and the same text.
        vm.RichBodyProvider = () => RichTextDocumentConverter.Snapshot(doc);
        bool asked = false;
        vm.ConfirmationRequested = (_, _) => { asked = true; return true; };
        Assert.True(vm.SetMode(ComposeMode.PlainText));
        Assert.False(asked);
        Assert.Equal(Repro, vm.Body.Replace("\r\n", "\n"));
    }

    [StaTheory]
    [InlineData("First\n\n\nSecond")]
    [InlineData("First\n\n\n\nSecond")]
    [InlineData("\nAlpha\n")]
    public void SetMode_SeveralEmptyLines_RoundTripWithoutAsking(string plain)
    {
        var vm = NewVm();
        vm.Body = plain;
        string? loaded = null;
        vm.LoadHtmlIntoEditorRequested += html => loaded = html;
        Assert.True(vm.SetMode(ComposeMode.Html));
        var doc = RichTextDocumentConverter.FromHtml(loaded!);

        vm.RichBodyProvider = () => RichTextDocumentConverter.Snapshot(doc);
        bool asked = false;
        vm.ConfirmationRequested = (_, _) => { asked = true; return true; };
        Assert.True(vm.SetMode(ComposeMode.PlainText));
        Assert.False(asked);
        Assert.Equal(plain, vm.Body.Replace("\r\n", "\n"));
    }

    // ── Markdown → HTML keeps Markdown's meaning ─────────────────────────────

    [StaTheory]
    [InlineData("Alpha\n\nBeta")]
    [InlineData("Alpha\n\n\n\nBeta")]
    public void Markdown_BlankLinesSeparateParagraphs_WithNoEmptyParagraph(string markdown)
    {
        var doc = RichTextDocumentConverter.FromHtml(Markdown.ToHtml(markdown));
        Assert.Equal(["Alpha", "Beta"], Lines(doc));
    }

    [StaFact]
    public void SetMode_MarkdownToHtml_DoesNotAddEmptyParagraphs()
    {
        var vm = NewVm();
        vm.SetMode(ComposeMode.Markdown);
        vm.Body = Repro;
        string? loaded = null;
        vm.LoadHtmlIntoEditorRequested += html => loaded = html;

        Assert.True(vm.SetMode(ComposeMode.Html));
        var doc = RichTextDocumentConverter.FromHtml(loaded!);
        // In Markdown the blank line ends the first paragraph; the single line break inside the
        // second is a hard break (the pipeline treats soft breaks as hard ones).
        Assert.Equal(["Alpha", "Beta gamma delta\nHi"], Lines(doc));
    }
}

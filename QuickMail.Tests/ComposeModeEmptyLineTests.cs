using System;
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
/// One line is one line between Plain Text and HTML (#1130). Typing "Alpha", Enter twice, "Beta
/// gamma delta", Enter, "Hi" in Plain Text and switching to HTML used to lose the empty line:
/// <see cref="MarkdownService.PlainTextToHtml"/> read a blank line as the boundary between two
/// paragraphs. Now each line is a paragraph of its own and each empty line an empty paragraph, as
/// Enter makes them in the HTML editor, and <see cref="RichTextDocumentConverter.ToPlainText"/>
/// turns each paragraph back into one line, so switching either way neither adds nor removes a
/// line. Empty lines are sent as <c>&lt;p&gt;&lt;br /&gt;&lt;/p&gt;</c> so the recipient sees them,
/// except at the very end of a sent message. Markdown keeps its own meaning: there a blank line
/// separates paragraphs.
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

    private static FlowDocument Doc(string html) => RichTextDocumentConverter.FromHtml(html);

    private static string Html(FlowDocument doc) => RichTextDocumentConverter.ToHtml(doc);

    /// <summary>Each top-level paragraph's text, with an empty paragraph as "".</summary>
    private static List<string> Lines(FlowDocument doc) =>
        doc.Blocks.OfType<Paragraph>()
            .Select(p => new TextRange(p.ContentStart, p.ContentEnd).Text.Replace("\r\n", "\n"))
            .ToList();

    // ── Plain Text → HTML ─────────────────────────────────────────────────────

    [StaFact]
    public void Repro_EachLineIsAParagraph_AndTheEmptyLineAnEmptyOne()
    {
        var doc = PlainToDocument(Repro);

        Assert.Equal(["Alpha", "", "Beta gamma delta", "Hi"], Lines(doc));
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
    public void WindowsLineEnds_GiveTheSameLines()
    {
        Assert.Equal(["Alpha", "", "Beta gamma delta", "Hi"], Lines(PlainToDocument(Repro.Replace("\n", "\r\n"))));
    }

    [StaFact]
    public void QuotedEmptyLines_StayInTheQuote()
    {
        var doc = PlainToDocument("Thanks\n\n> one\n>\n> two");

        Assert.Equal(["Thanks", ""], Lines(doc));
        var quote = Assert.IsType<Section>(doc.Blocks.LastBlock);
        Assert.Equal(["one", "", "two"], quote.Blocks.OfType<Paragraph>()
            .Select(p => new TextRange(p.ContentStart, p.ContentEnd).Text).ToList());
    }

    // ── Loading HTML ─────────────────────────────────────────────────────────

    [StaFact]
    public void ABrowserEmptyLine_LoadsAsOneEmptyParagraph()
    {
        // <p><br /></p> is what Thunderbird and QuickMail write, and Gmail writes <div><br></div>:
        // a browser shows each as one blank line, not two.
        var doc = Doc("<p>a</p><p><br /></p><div><br></div><p>b</p>");

        Assert.Equal(["a", "", "", "b"], Lines(doc));
        Assert.All(doc.Blocks.OfType<Paragraph>().Skip(1).Take(2), p => Assert.Empty(p.Inlines));
    }

    [StaFact]
    public void ABareLineBreakBetweenBlocks_LoadsAsOneEmptyParagraph()
    {
        // Outlook and older HTML put a bare <br> between blocks for a blank line.
        var doc = Doc("<div>a</div><br><div>b</div>");

        Assert.Equal(["a", "", "b"], Lines(doc));
        Assert.Empty(((Paragraph)doc.Blocks.ElementAt(1)).Inlines);
        Assert.Equal("a\n\nb", DocumentToPlain(doc));
    }

    [StaFact]
    public void OutlookNbspParagraph_LoadsAsOneEmptyParagraph()
    {
        var doc = Doc("<p class=MsoNormal>a</p><p class=MsoNormal><o:p>&nbsp;</o:p></p><p class=MsoNormal>b</p>");
        Assert.Equal("a\n\nb", DocumentToPlain(doc));
    }

    [StaFact]
    public void ALineBreakWithTextAround_IsKept()
    {
        var doc = Doc("<p>a<br />b</p>");
        Assert.Equal(["a\nb"], Lines(doc));
        Assert.Equal("a\nb", DocumentToPlain(doc));
    }

    // ── Plain Text → HTML → Plain Text ────────────────────────────────────────

    [StaTheory]
    [InlineData(Repro)]
    [InlineData("First\nSecond")]
    [InlineData("First\n\nSecond")]
    [InlineData("First\n\n\nSecond")]
    [InlineData("First\n\n\n\nSecond")]
    [InlineData("\nAlpha\nBeta")]
    [InlineData("Alpha\nBeta\n")]
    [InlineData("\n\nAlpha\n\n\nBeta\n\n")]
    [InlineData("Thanks\n\nOn Monday, Sam wrote:\n> one\n>\n> two\n> > older")]
    public void PlainToHtmlToPlain_GivesBackTheSameText(string plain)
    {
        Assert.Equal(plain, DocumentToPlain(PlainToDocument(plain)));
    }

    [StaFact]
    public void EmptyDocument_IsEmptyText()
    {
        Assert.Equal(string.Empty, DocumentToPlain(Doc("")));
    }

    // ── HTML → Plain Text ────────────────────────────────────────────────────

    [StaFact]
    public void LinesTypedWithEnter_AreOneLineEach()
    {
        // "Thanks", Enter, "Kelly" in the HTML editor is two paragraphs: two lines, no blank
        // line between them, as Gmail writes the text/plain part.
        Assert.Equal("Thanks\nKelly", DocumentToPlain(Doc("<p>Thanks</p><p>Kelly</p>")));
    }

    [StaTheory]
    [InlineData("<p>a</p><p></p><p>b</p>", "a\n\nb")]
    [InlineData("<p>a</p><p></p><p></p><p>b</p>", "a\n\n\nb")]
    [InlineData("<p>a</p><p></p><p></p><p></p><p>b</p>", "a\n\n\n\nb")]
    [InlineData("<p></p><p>a</p>", "\na")]
    [InlineData("<p>a</p><p></p>", "a\n")]
    public void EmptyParagraphs_AreEachOneEmptyLine(string html, string expected)
    {
        Assert.Equal(expected, DocumentToPlain(Doc(html)));
    }

    [StaFact]
    public void QuotedLines_AreOneLineEach()
    {
        var doc = Doc("<p>Reply</p><blockquote><p>one</p><p></p><p></p><p>two</p></blockquote>");
        Assert.Equal("Reply\n> one\n>\n>\n> two", DocumentToPlain(doc));
    }

    [StaFact]
    public void ListItems_AreOneLineEach()
    {
        Assert.Equal("Agenda\n• one\n• two\nEnd", DocumentToPlain(Doc("<p>Agenda</p><ul><li>one</li><li>two</li></ul><p>End</p>")));
    }

    // ── HTML → Plain Text → HTML ─────────────────────────────────────────────

    [StaTheory]
    [InlineData("<p>Thanks</p><p>Kelly</p>")]
    [InlineData("<div>Hi Sam,</div><div><br></div><div>See you then.</div><div>Kelly</div>")]
    [InlineData("<p>Thanks</p><p><br /></p><blockquote><p>one</p><p>two</p></blockquote>")]
    [InlineData("<p>Reply</p><blockquote><div>line one</div><div>line two</div><div><br></div><div>line four</div></blockquote>")]
    [InlineData("<blockquote><p>outer</p><blockquote><p>inner</p></blockquote></blockquote>")]
    [InlineData("<p><br /></p><p>a</p><p><br /></p><p><br /></p><p>b</p><p><br /></p>")]
    public void HtmlToPlainToHtml_GivesBackTheSameLines(string html)
    {
        var before = Doc(html);
        var after = PlainToDocument(DocumentToPlain(before));
        Assert.Equal(Html(before), Html(after));
    }

    [StaFact]
    public void GmailQuotedDivLines_StayOneLineEach()
    {
        var doc = Doc("<blockquote><div>line one</div><div>line two</div></blockquote>");
        Assert.Equal("> line one\n> line two", DocumentToPlain(doc));
    }

    // ── What is written as HTML (drafts and the sent message) ────────────────

    [StaFact]
    public void ToHtml_WritesAnEmptyLineSoItShows()
    {
        Assert.Equal("<p>a</p>\n<p><br /></p>\n<p>b</p>", Html(Doc("<p>a</p><p></p><p>b</p>")));
    }

    [StaFact]
    public void ToHtml_ALineBreakAlone_IsOneEmptyLine()
    {
        // Shift+Enter on an empty line.
        var doc = new FlowDocument();
        doc.Blocks.Add(new Paragraph(new Run("a")));
        doc.Blocks.Add(new Paragraph(new LineBreak()));
        doc.Blocks.Add(new Paragraph(new Run("b")));

        Assert.Equal("<p>a</p>\n<p><br /></p>\n<p>b</p>", Html(doc));
        Assert.Equal("a\n\nb", DocumentToPlain(doc));
    }

    [StaFact]
    public void ToHtml_IsStableWhenLoadedBack()
    {
        // A draft, the Outbox and a theme refresh all reload what ToHtml wrote.
        var first = Html(Doc("<p></p><p>a</p><p></p><p></p><p>b</p><p></p>"));
        var second = Html(Doc(first));

        Assert.Equal(first, second);
        Assert.Equal(["", "a", "", "", "b", ""], Lines(Doc(first)));
    }

    [StaFact]
    public void ToHtml_AnEmptyHeadingIsNotAnEmptyLine()
    {
        var doc = Doc("<h2>x</h2>");
        ((Paragraph)doc.Blocks.FirstBlock).Inlines.Clear();
        Assert.Equal("<h2></h2>", Html(doc));
    }

    [Theory]
    [InlineData("<p>a</p>\n<p><br /></p>\n<p><br /></p>", "<p>a</p>")]
    [InlineData("<p>a</p>\n<p><br /></p>\n<p>b</p>", "<p>a</p>\n<p><br /></p>\n<p>b</p>")]
    [InlineData("<p><br /></p>\n<p>a</p>\n<p><br /></p>", "<p><br /></p>\n<p>a</p>")]
    [InlineData("<p>a</p>", "<p>a</p>")]
    public void WithoutTrailingEmptyLines_DropsOnlyTheEnd(string html, string expected)
    {
        Assert.Equal(expected, RichTextDocumentConverter.WithoutTrailingEmptyLines(html));
    }

    // ── Through the view model ───────────────────────────────────────────────

    private static ComposeViewModel NewVm() => new(new StubSmtpService(), new StubAccountService(),
        new StubCredentialService(), new StubImapMailService(), new StubTemplateService());

    [StaFact]
    public void SetMode_Repro_PlainToHtmlAndBack_KeepsEveryLine_WithoutAsking()
    {
        var vm = NewVm();
        vm.Body = Repro;
        string? loaded = null;
        vm.LoadHtmlIntoEditorRequested += html => loaded = html;

        Assert.True(vm.SetMode(ComposeMode.Html));
        Assert.NotNull(loaded);
        var doc = Doc(loaded!);
        Assert.Equal(["Alpha", "", "Beta gamma delta", "Hi"], Lines(doc));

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
    [InlineData("Thanks\nKelly")]
    public void SetMode_PlainToHtmlAndBack_WithoutAsking(string plain)
    {
        var vm = NewVm();
        vm.Body = plain;
        string? loaded = null;
        vm.LoadHtmlIntoEditorRequested += html => loaded = html;
        Assert.True(vm.SetMode(ComposeMode.Html));
        var doc = Doc(loaded!);

        vm.RichBodyProvider = () => RichTextDocumentConverter.Snapshot(doc);
        bool asked = false;
        vm.ConfirmationRequested = (_, _) => { asked = true; return true; };
        Assert.True(vm.SetMode(ComposeMode.PlainText));
        Assert.False(asked);
        Assert.Equal(plain, vm.Body.Replace("\r\n", "\n"));
    }

    [StaFact]
    public void SetMode_HtmlWithFormatting_StillAsks()
    {
        var vm = NewVm();
        vm.SetMode(ComposeMode.Html);
        var doc = Doc("<p>Thanks</p><p></p><p><strong>Kelly</strong></p>");
        vm.RichBodyProvider = () => RichTextDocumentConverter.Snapshot(doc);
        bool asked = false;
        vm.ConfirmationRequested = (_, _) => { asked = true; return true; };

        Assert.True(vm.SetMode(ComposeMode.PlainText));
        Assert.True(asked);
    }

    private static ComposeViewModel HtmlVm(string html)
    {
        var vm = NewVm();
        vm.SetMode(ComposeMode.Html);
        var doc = Doc(html);
        vm.RichBodyProvider = () => RichTextDocumentConverter.Snapshot(doc);
        return vm;
    }

    [StaFact]
    public void SentMessage_LeavesOffTheEmptyLinesAtTheEnd()
    {
        var vm = HtmlVm("<p>a</p><p></p><p>b</p><p></p><p></p>");

        var sent = vm.BuildComposeModel(Guid.NewGuid(), forSending: true);

        Assert.Equal("a\n\nb", sent.Body);
        Assert.Contains("<p>a</p>\n<p><br /></p>\n<p>b</p>\n</body>", sent.HtmlBody);
    }

    [StaFact]
    public void Draft_KeepsTheEmptyLinesAtTheEnd()
    {
        var vm = HtmlVm("<p>a</p><p></p><p>b</p><p></p><p></p>");

        var draft = vm.BuildComposeModel(Guid.NewGuid());

        Assert.Equal("a\n\nb\n\n", draft.Body);
        Assert.Contains("<p>b</p>\n<p><br /></p>\n<p><br /></p>\n</body>", draft.HtmlBody);
    }

    // ── Markdown keeps its own meaning ───────────────────────────────────────

    [StaTheory]
    [InlineData("Alpha\n\nBeta")]
    [InlineData("Alpha\n\n\n\nBeta")]
    public void Markdown_BlankLinesSeparateParagraphs_WithNoEmptyParagraph(string markdown)
    {
        Assert.Equal(["Alpha", "Beta"], Lines(Doc(Markdown.ToHtml(markdown))));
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
        // In Markdown the blank line ends the first paragraph; the single line break inside the
        // second is a hard break (the pipeline treats soft breaks as hard ones).
        Assert.Equal(["Alpha", "Beta gamma delta\nHi"], Lines(Doc(loaded!)));
    }

    [StaFact]
    public void HtmlToMarkdown_LinesStayParagraphs()
    {
        // HTML → Markdown is unchanged: each paragraph is a Markdown paragraph, and an empty line
        // only adds blank lines Markdown ignores.
        var doc = Doc("<p>Thanks</p><p></p><p>Kelly</p>");
        var markdown = RichTextDocumentConverter.ToMarkdown(doc);

        Assert.DoesNotContain("<", markdown);
        Assert.Equal(["Thanks", "Kelly"], Lines(Doc(Markdown.ToHtml(markdown))));
    }
}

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
/// separates paragraphs, and each blank line beyond that one is an empty line (#1360).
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
    public void ToHtml_ALineBreakAlone_IsTheTwoEmptyLinesTheEditorDraws()
    {
        // Shift+Enter on an empty line: the editor draws the line and the one after the break.
        var doc = new FlowDocument();
        doc.Blocks.Add(new Paragraph(new Run("a")));
        doc.Blocks.Add(new Paragraph(new LineBreak()));
        doc.Blocks.Add(new Paragraph(new Run("b")));

        Assert.Equal("<p>a</p>\n<p><br /></p>\n<p><br /></p>\n<p>b</p>", Html(doc));
        Assert.Equal("a\n\n\nb", DocumentToPlain(doc));
    }

    // ── The <br> that ends a block (browser rule) ────────────────────────────

    [StaTheory]
    [InlineData("<div dir=\"ltr\">a<br></div><div>b</div>", "a\nb")]       // Gmail
    [InlineData("<p>a<br></p><p>b</p>", "a\nb")]                            // Thunderbird
    [InlineData("<blockquote><div>a<br></div><div>b<br></div></blockquote>", "> a\n> b")]
    [InlineData("<div>a<br><br></div><div>b</div>", "a\n\nb")]              // one blank line shows
    [InlineData("<div>a</div>c<br><div>b</div>", "a\nc\nb")]                // bare text ending in <br>
    public void ABreakThatEndsABlock_AddsNoLine(string html, string expected)
    {
        Assert.Equal(expected, DocumentToPlain(Doc(html)));
    }

    [StaFact]
    public void ShiftEnterThenEnter_KeepsAVisibleGap_AndRoundTrips()
    {
        // "a", Shift+Enter, Enter, "b": the editor shows a, an empty line, b.
        var doc = new FlowDocument();
        var first = new Paragraph(new Run("a"));
        first.Inlines.Add(new LineBreak());
        doc.Blocks.Add(first);
        doc.Blocks.Add(new Paragraph(new Run("b")));

        var html = Html(doc);
        // The extra <br /> is what makes a browser show the empty line.
        Assert.Equal("<p>a<br />\n<br /></p>\n<p>b</p>", html);
        Assert.Equal("a\n\nb", DocumentToPlain(doc));

        var reloaded = Doc(html);
        Assert.Equal(html, Html(reloaded));
        Assert.Equal("a\n\nb", DocumentToPlain(reloaded));
        Assert.Equal(DocumentToPlain(doc), DocumentToPlain(PlainToDocument(DocumentToPlain(doc))));
    }

    // ── Headings keep the space above them ───────────────────────────────────

    [StaFact]
    public void Headings_HaveTheSameSpaceAboveInTheEditorAsInTheMessage()
    {
        var p = new Paragraph(new Run("Title"));
        RichTextBlockEditing.SetHeading(p, 1);
        Assert.Equal(RichTextDocumentConverter.HeadingMargin(1), p.Margin);
        Assert.Equal(16, p.Margin.Top, 3); // 12pt

        RichTextBlockEditing.SetHeading(p, 0);
        Assert.Equal(System.Windows.DependencyProperty.UnsetValue, p.ReadLocalValue(Block.MarginProperty));

        var loaded = (Paragraph)Doc("<h5>Small</h5>").Blocks.FirstBlock;
        Assert.Equal(RichTextDocumentConverter.HeadingMargin(5), loaded.Margin);
        Assert.Contains("<h5 style=\"margin: 8pt 0 0 0;\">Small</h5>",
            RichTextDocumentConverter.ToMailHtml(Html(Doc("<h5>Small</h5>"))));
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
    [InlineData("<p>Thanks</p>\n<p>Kelly<br />\n<br /></p>", "<p>Thanks</p>\n<p>Kelly</p>")]
    [InlineData("<p>Kelly<br />\n<br />\n<br /></p>\n<p><br /></p>", "<p>Kelly</p>")]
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
        Assert.Contains(P + "a</p>\n" + P + "<br /></p>\n" + P + "b</p>\n</body>", sent.HtmlBody);
    }

    private const string P = "<p style=\"margin: 0;\">";

    [StaFact]
    public void SentMessage_ATrailingShiftEnter_EndsBothPartsAtTheSameLine()
    {
        var vm = HtmlVm("<p>Thanks</p><p>Kelly<br /><br /></p>");

        var sent = vm.BuildComposeModel(Guid.NewGuid(), forSending: true);

        Assert.Equal("Thanks\nKelly", sent.Body);
        Assert.Contains(P + "Kelly</p>\n</body>", sent.HtmlBody);
    }

    [StaFact]
    public void Draft_KeepsTheEmptyLinesAtTheEnd()
    {
        var vm = HtmlVm("<p>a</p><p></p><p>b</p><p></p><p></p>");

        var draft = vm.BuildComposeModel(Guid.NewGuid());

        Assert.Equal("a\n\nb\n\n", draft.Body);
        Assert.Contains(P + "b</p>\n" + P + "<br /></p>\n" + P + "<br /></p>\n</body>", draft.HtmlBody);
    }

    [StaFact]
    public void Draft_LoadsBackAsTheSameDocument()
    {
        // A draft (or an Outbox row) is reopened from the HtmlBody it saved: the margin styles
        // must not add or change anything.
        const string html = "<p></p><p>a</p><p></p><p>b</p><blockquote><p>q</p><p></p><p>r</p></blockquote><ul><li>x</li></ul><h2>t</h2><p></p>";
        var written = Html(Doc(html));

        var saved = RichTextDocumentConverter.ToMailHtml(written);

        Assert.NotEqual(written, saved);
        Assert.Equal(written, Html(Doc(saved)));
    }

    [StaTheory]
    [InlineData("Hi\n\n", "Hi")]
    [InlineData("Hi\r\n\r\n  \r\n", "Hi")]
    [InlineData("\nHi\n\nthere", "\nHi\n\nthere")]
    public void SentPlainText_LeavesOffTheEmptyLinesAtTheEnd_DraftKeepsThem(string body, string sent)
    {
        var vm = NewVm();
        vm.Body = body;

        Assert.Equal(sent, vm.BuildComposeModel(Guid.NewGuid(), forSending: true).Body);
        Assert.Equal(body, vm.BuildComposeModel(Guid.NewGuid()).Body);
    }

    [StaFact]
    public void SentMarkdown_LeavesOffTheEmptyLinesAtTheEnd()
    {
        var vm = NewVm();
        vm.SetMode(ComposeMode.Markdown);
        vm.Body = "**Hi**\n\n";

        Assert.Equal("**Hi**", vm.BuildComposeModel(Guid.NewGuid(), forSending: true).Body);
    }

    // ── Mail HTML: each line one line high ───────────────────────────────────

    [Fact]
    public void ToMailHtml_TakesTheMarginsOffLinesListsAndQuotes()
    {
        var html = "<p>a</p>\n<p><br /></p>\n<blockquote>\n<p>b</p>\n</blockquote>\n<ul>\n<li>x</li>\n</ul>\n<h2>t</h2>\n<pre><code>c\n</code></pre>";

        Assert.Equal(
            P + "a</p>\n" + P + "<br /></p>\n" +
            "<blockquote style=\"margin: 0 0 0 0.8ex; border-left: 1px solid #ccc; padding-left: 1ex;\">\n" + P + "b</p>\n</blockquote>\n" +
            "<ul style=\"margin-top: 0; margin-bottom: 0;\">\n<li>x</li>\n</ul>\n" +
            "<h2 style=\"margin: 12pt 0 0 0;\">t</h2>\n<pre style=\"margin: 0;\"><code>c\n</code></pre>",
            RichTextDocumentConverter.ToMailHtml(html));
    }

    [StaFact]
    public void ToMailHtml_LeavesTextAlone()
    {
        var html = Html(Doc("<p>&lt;p&gt; is a tag</p>"));
        Assert.Contains("&lt;p&gt; is a tag</p>", RichTextDocumentConverter.ToMailHtml(html));
    }

    [StaFact]
    public void Editor_ParagraphsHaveNoMargin()
    {
        // What is seen while writing is what is sent: one line per line.
        var (window, vm) = ComposeWindowSpellCheckTests.NewHeadlessComposeWindowWithVm(checkSpellingAsYouType: false);
        var rich = window.FindName("RichBodyBox") as System.Windows.Controls.RichTextBox;
        Assert.NotNull(rich);
        window.Show();
        try
        {
            vm.Body = "one\n\ntwo\n> quoted";
            vm.SetMode(ComposeMode.Html);
            window.UpdateLayout();

            var paragraphs = AllParagraphs(rich!.Document.Blocks).ToList();
            Assert.True(paragraphs.Count >= 4);
            Assert.All(paragraphs, p => Assert.Equal(new System.Windows.Thickness(0), p.Margin));
        }
        finally { window.Close(); }
    }

    private static IEnumerable<Paragraph> AllParagraphs(BlockCollection blocks) =>
        blocks.SelectMany<Block, Paragraph>(b => b switch
        {
            Paragraph p => new[] { p },
            Section s => AllParagraphs(s.Blocks),
            _ => Enumerable.Empty<Paragraph>(),
        });

    // ── Line breaks inside paragraphs (Shift+Enter) ──────────────────────────

    [StaFact]
    public void TwoLineBreaksInAParagraph_KeepTheirEmptyLine()
    {
        var doc = new FlowDocument();
        doc.Blocks.Add(new Paragraph(new Run("a")));
        ((Paragraph)doc.Blocks.FirstBlock).Inlines.Add(new LineBreak());
        ((Paragraph)doc.Blocks.FirstBlock).Inlines.Add(new LineBreak());
        ((Paragraph)doc.Blocks.FirstBlock).Inlines.Add(new Run("b"));

        Assert.Equal("a\n\nb", DocumentToPlain(doc));
    }

    [StaFact]
    public void AnEmptyParagraphWithTwoLineBreaks_IsTheThreeEmptyLinesTheEditorDraws()
    {
        var doc = new FlowDocument();
        doc.Blocks.Add(new Paragraph(new Run("a")));
        var empty = new Paragraph();
        empty.Inlines.Add(new LineBreak());
        empty.Inlines.Add(new LineBreak());
        doc.Blocks.Add(empty);
        doc.Blocks.Add(new Paragraph(new Run("b")));

        Assert.Equal("a\n\n\n\nb", DocumentToPlain(doc));
        Assert.Equal("<p>a</p>\n<p><br /></p>\n<p><br /></p>\n<p><br /></p>\n<p>b</p>", Html(doc));
    }

    [StaFact]
    public void TwoBareLineBreaksBetweenBlocks_AreTwoEmptyLines()
    {
        var doc = Doc("<div>a</div><br><br><div>b</div>");

        Assert.Equal("a\n\n\nb", DocumentToPlain(doc));
        Assert.Equal(Html(doc), Html(PlainToDocument(DocumentToPlain(doc))));
    }

    // ── Plain-text replies and forwards ──────────────────────────────────────

    [StaTheory]
    [InlineData("Thanks\n\nOn Monday, Sam wrote:\n> one\n> two")]
    [InlineData("Thanks\n\nOn Monday, Sam wrote:\n> one\n>\n> two\n> > older\n> > again")]
    public void SetMode_QuotedReply_PlainToHtmlAndBack_WithoutAsking(string plain)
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

    private static MailMessageDetail Original() => new()
    {
        MessageId = "1", From = "sam@example.com", To = "me@example.com", Subject = "Lunch",
        Date = new DateTimeOffset(2026, 11, 28, 20, 4, 0, TimeSpan.Zero),
        PlainTextBody = "Are you free?", HtmlBody = "<p>Are you free?</p>",
    };

    [StaFact]
    public void HtmlReply_OpensWithTwoEmptyLinesAboveTheAttribution()
    {
        var html = ComposeViewModel.CreateReply(Original(), Guid.NewGuid()).HtmlBody!;
        var lines = Lines(Doc(html));

        Assert.Equal("", lines[0]);
        Assert.Equal("", lines[1]);
        Assert.StartsWith("On ", lines[2]);
    }

    [StaFact]
    public void HtmlForward_OpensWithTwoEmptyLinesAboveTheHeader()
    {
        var html = ComposeViewModel.CreateForward(Original(), Guid.NewGuid()).HtmlBody!;
        var lines = Lines(Doc(html));

        Assert.Equal("", lines[0]);
        Assert.Equal("", lines[1]);
        Assert.StartsWith("---------- Forwarded message", lines[2]);
    }

    // ── Markdown keeps its own meaning ───────────────────────────────────────

    [StaFact]
    public void MarkdownABlankLineSeparatesParagraphsWithNoEmptyParagraph()
    {
        Assert.Equal(["Alpha", "Beta"], Lines(Doc(Markdown.ToHtml("Alpha\n\nBeta"))));
    }

    [StaFact]
    public void MarkdownEachBlankLineBeyondTheFirstIsAnEmptyLine()
    {
        // The form HTML → Markdown writes an empty line in (#1360).
        Assert.Equal(["Alpha", "", "", "Beta"], Lines(Doc(Markdown.ToHtml("Alpha\n\n\n\nBeta"))));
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
        // Each paragraph is a Markdown paragraph, and an empty line is one more blank line, which
        // comes back as the empty line it was (#1360).
        var doc = Doc("<p>Thanks</p><p></p><p>Kelly</p>");
        var markdown = RichTextDocumentConverter.ToMarkdown(doc);

        Assert.Equal("Thanks\n\n\nKelly", markdown);
        Assert.Equal(["Thanks", "", "Kelly"], Lines(Doc(Markdown.ToHtml(markdown))));
    }

    // ── Repeated round trips ─────────────────────────────────────────────────

    [StaTheory]
    [InlineData("<ul><li>a<br /><br /></li><li>b</li></ul>")]   // a list item ending in Shift+Enter
    [InlineData("<h2>Title<br /><br /></h2><p>b</p>")]          // a heading ending in Shift+Enter
    [InlineData("<p>a<br /><br /><br /></p><p>b</p>")]          // two trailing line breaks
    public void TrailingBreaks_AreStableOverRepeatedRoundTrips(string html)
    {
        var first = Html(Doc(html));
        var second = Html(Doc(first));
        var third = Html(Doc(second));

        Assert.Equal(first, second);
        Assert.Equal(second, third);
        Assert.Equal(DocumentToPlain(Doc(first)), DocumentToPlain(Doc(third)));
    }

    // ── In the real editor ───────────────────────────────────────────────────

    private static (QuickMail.Views.ComposeWindow Window, ComposeViewModel Vm, System.Windows.Controls.RichTextBox Editor)
        HtmlEditor(string plainBody)
    {
        var (window, vm) = ComposeWindowSpellCheckTests.NewHeadlessComposeWindowWithVm(checkSpellingAsYouType: false);
        var editor = window.FindName("RichBodyBox") as System.Windows.Controls.RichTextBox;
        Assert.NotNull(editor);
        // Shown, because editing commands do nothing in a RichTextBox that was never laid out.
        window.Show();
        vm.Body = plainBody;
        vm.SetMode(ComposeMode.Html);
        window.UpdateLayout();
        editor!.Focus();
        return (window, vm, editor);
    }

    private static string AllText(System.Windows.Controls.RichTextBox editor) =>
        new TextRange(editor.Document.ContentStart, editor.Document.ContentEnd).Text;

    [StaFact]
    public void ShiftEnter_ThenATypedAndDeletedCharacter_RoundTrips()
    {
        var (window, _, editor) = HtmlEditor("a");
        try
        {
            editor.CaretPosition = ((Paragraph)editor.Document.Blocks.LastBlock).ContentEnd;
            System.Windows.Documents.EditingCommands.EnterLineBreak.Execute(null, editor);
            editor.Selection.Text = "x";
            System.Windows.Documents.EditingCommands.Backspace.Execute(null, editor);
            Assert.DoesNotContain("x", AllText(editor));

            var html = Html(editor.Document);
            Assert.Equal("<p>a<br />\n<br /></p>", html);
            Assert.Equal(html, Html(Doc(html)));
            Assert.Equal("a\n", DocumentToPlain(editor.Document));
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void HeadingMargin_FollowsUndoAndRedo()
    {
        var (window, _, editor) = HtmlEditor("Title");
        try
        {
            editor.CaretPosition = ((Paragraph)editor.Document.Blocks.FirstBlock).ContentStart;
            window.ApplyHeading(1);
            Assert.Equal(RichTextDocumentConverter.HeadingMargin(1), ((Paragraph)editor.Document.Blocks.FirstBlock).Margin);

            Assert.True(editor.Undo());
            Assert.Equal(new System.Windows.Thickness(0), ((Paragraph)editor.Document.Blocks.FirstBlock).Margin);

            Assert.True(editor.Redo());
            Assert.Equal(RichTextDocumentConverter.HeadingMargin(1), ((Paragraph)editor.Document.Blocks.FirstBlock).Margin);
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void AHeadingMovedIntoAList_IsNoLongerAHeading()
    {
        var (window, _, editor) = HtmlEditor("Title");
        try
        {
            editor.CaretPosition = ((Paragraph)editor.Document.Blocks.FirstBlock).ContentStart;
            window.ApplyHeading(2);
            window.ToggleList(ordered: false);

            var item = RichTextBlockEditing.EnumerateBlocks(editor.Document.Blocks).OfType<Paragraph>().Single();
            Assert.IsType<ListItem>(item.Parent);
            Assert.Equal(0, RichTextBlockEditing.HeadingLevel(item));
            Assert.Equal(new System.Windows.Thickness(0), item.Margin);
            Assert.Equal("<ul>\n<li>Title</li>\n</ul>", Html(editor.Document));
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void RichPaste_ClearsItsSpacing_AndIsOneUndoStep()
    {
        var (window, _, editor) = HtmlEditor("Start");
        try
        {
            editor.CaretPosition = ((Paragraph)editor.Document.Blocks.LastBlock).ContentEnd;
            const string rtf = @"{\rtf1\ansi{\fonttbl{\f0 Calibri;}}\f0\sb120\sa240 Pasted one\par\sb120\sa240 Pasted two\par}";

            window.PasteAsOneUndoStep(() =>
            {
                using var stream = new System.IO.MemoryStream(System.Text.Encoding.ASCII.GetBytes(rtf));
                new TextRange(editor.Selection.Start, editor.Selection.End).Load(stream, System.Windows.DataFormats.Rtf);
            });

            Assert.Contains("Pasted one", AllText(editor));
            Assert.All(RichTextBlockEditing.EnumerateBlocks(editor.Document.Blocks).OfType<Paragraph>(),
                p => Assert.Equal(System.Windows.DependencyProperty.UnsetValue, p.ReadLocalValue(Block.MarginProperty)));

            // One Ctrl+Z takes the pasted text away, not only its spacing.
            Assert.True(editor.Undo());
            Assert.DoesNotContain("Pasted", AllText(editor));
            Assert.Contains("Start", AllText(editor));

            Assert.True(editor.Redo());
            Assert.Contains("Pasted one", AllText(editor));
            Assert.Contains("Pasted two", AllText(editor));
        }
        finally { window.Close(); }
    }
}

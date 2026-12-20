using System;
using System.Threading.Tasks;
using System.Windows.Documents;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// A stray switch between HTML and Markdown and straight back gives back exactly the message that
/// was left, even where the conversion itself can't (#1360). An edit in between, a template or
/// picture, or Plain Text drops the kept copy, and drafts and sending never use it.
/// </summary>
[Collection("WpfTests")]
public class ComposeModeMemoryTests
{
    // Underline, empty lines and sized pictures, plus two things Markdown can't carry: bold that
    // ends in punctuation right before a letter, and alignment that differs cell by cell.
    private const string RichHtml =
        "<p>Hi <u>Bob</u>,</p><p><br /></p>"
        + "<p><img src=\"cid:a@quickmail\" alt=\"Chart\" width=\"320\" height=\"200\" /></p><p><br /></p><p><br /></p>"
        + "<p><strong>Note.</strong>Next</p>"
        + "<table><tr><td style=\"text-align: right;\">a</td></tr><tr><td>b</td></tr></table>"
        + "<p>Thanks</p>";

    private sealed class Editor
    {
        public FlowDocument Document { get; } = new();
        public int Loads { get; private set; }
        public string? LastLoaded { get; private set; }
        public int Snapshots { get; private set; }

        public void Attach(ComposeViewModel vm)
        {
            vm.LoadHtmlIntoEditorRequested += html =>
            {
                Loads++;
                LastLoaded = html;
                RichTextDocumentConverter.LoadInto(Document, html);
            };
            vm.RichBodyProvider = () => { Snapshots++; return RichTextDocumentConverter.Snapshot(Document); };
            vm.RichHtmlProvider = () => RichTextDocumentConverter.ToHtml(Document);
        }

        public string Html => RichTextDocumentConverter.ToHtml(Document);
    }

    private static (ComposeViewModel Vm, Editor Editor) HtmlMessage(string html)
    {
        var vm = new ComposeViewModel(new StubSmtpService(), new StubAccountService(),
            new StubCredentialService(), new StubImapMailService(), new StubTemplateService());
        var editor = new Editor();
        editor.Attach(vm);
        Assert.True(vm.SetMode(ComposeMode.Html));
        // What the user wrote in the HTML editor.
        RichTextDocumentConverter.LoadInto(editor.Document, html);
        return (vm, editor);
    }

    private static (ComposeViewModel Vm, Editor Editor) MarkdownMessage(string markdown)
    {
        var vm = new ComposeViewModel(new StubSmtpService(), new StubAccountService(),
            new StubCredentialService(), new StubImapMailService(), new StubTemplateService());
        var editor = new Editor();
        editor.Attach(vm);
        Assert.True(vm.SetMode(ComposeMode.Markdown));
        vm.Body = markdown;
        return (vm, editor);
    }

    // ── The memory itself ────────────────────────────────────────────────────

    [Fact]
    public void MemoryGivesBackTheSourceOnlyForTheUnchangedBodyAndTheModeItLeft()
    {
        var memory = new ComposeModeMemory();
        Assert.Null(memory.Restore(ComposeMode.Html, "md"));

        memory.Remember(ComposeMode.Html, "<p>html</p>", "md");
        Assert.True(memory.HasCopy);
        Assert.Equal("<p>html</p>", memory.Restore(ComposeMode.Html, "md"));
        Assert.Null(memory.Restore(ComposeMode.Html, "md edited"));
        Assert.Null(memory.Restore(ComposeMode.Markdown, "md"));

        memory.Forget();
        Assert.False(memory.HasCopy);
        Assert.Null(memory.Restore(ComposeMode.Html, "md"));
    }

    // ── A stray switch and back ──────────────────────────────────────────────

    [StaFact]
    public void HtmlToMarkdownAndBackWithNoEditIsTheSameMessage()
    {
        var (vm, editor) = HtmlMessage(RichHtml);
        var before = editor.Html;

        Assert.True(vm.SetMode(ComposeMode.Markdown));
        Assert.True(vm.SetMode(ComposeMode.Html));

        Assert.Equal(before, editor.LastLoaded);
        Assert.Equal(before, editor.Html);
    }

    [StaFact]
    public void HtmlToMarkdownAndBackTwiceIsStillTheSameMessage()
    {
        var (vm, editor) = HtmlMessage(RichHtml);
        var before = editor.Html;

        for (int i = 0; i < 2; i++)
        {
            vm.SetMode(ComposeMode.Markdown);
            vm.SetMode(ComposeMode.Html);
        }

        Assert.Equal(before, editor.Html);
    }

    [StaFact]
    public void MarkdownToHtmlAndBackWithNoEditIsTheSameText()
    {
        // Ordinary Markdown that the editor writes back in its own way.
        const string markdown = "_a_ and __b__\n\n* one\n* two\n\nTitle\n=====\n\n    code";
        var (vm, _) = MarkdownMessage(markdown);

        Assert.True(vm.SetMode(ComposeMode.Html));
        Assert.True(vm.SetMode(ComposeMode.Markdown));

        Assert.Equal(markdown, vm.Body);
    }

    [StaFact]
    public void MarkdownToHtmlAndBackFromConvertedHtmlIsTheSameText()
    {
        var (vm, editor) = HtmlMessage(RichHtml);
        vm.SetMode(ComposeMode.Markdown);
        var markdown = vm.Body;

        vm.SetMode(ComposeMode.Html);
        vm.SetMode(ComposeMode.Markdown);

        Assert.Equal(markdown, vm.Body);
        Assert.Contains("++Bob++", markdown);
        Assert.Contains("\"320x200\"", markdown);
        Assert.NotEqual(string.Empty, editor.Html);
    }

    // ── An edit in between drops the kept copy ───────────────────────────────

    [StaFact]
    public void AnEditInMarkdownConvertsTheEditedText()
    {
        var (vm, editor) = HtmlMessage(RichHtml);
        vm.SetMode(ComposeMode.Markdown);
        vm.Body += "\n\nP.S.";
        Assert.False(vm.HasKeptModeBody);

        vm.SetMode(ComposeMode.Html);

        Assert.Contains("P.S.", editor.Html);
        // The edited Markdown went through the converter: bold before a letter can't come back.
        Assert.DoesNotContain("<strong>Note.</strong>Next", editor.Html);
    }

    [StaFact]
    public void AnEditInMarkdownThatIsUndoneConvertsAgain()
    {
        // Any edit drops the kept copy, even one that is typed and then deleted again: the
        // Markdown is converted on the way back rather than the HTML being restored.
        var (vm, editor) = HtmlMessage(RichHtml);
        vm.SetMode(ComposeMode.Markdown);
        var markdown = vm.Body;
        Assert.True(vm.HasKeptModeBody);

        vm.Body = markdown + " x";
        vm.Body = markdown;
        Assert.False(vm.HasKeptModeBody);

        var loadsBefore = editor.Loads;
        vm.SetMode(ComposeMode.Html);

        Assert.Equal(loadsBefore + 1, editor.Loads);
        Assert.Equal(new QuickMail.Services.MarkdownService().ToHtml(markdown), editor.LastLoaded);
        // Converted, so the parts Markdown can't carry (cell-by-cell alignment) are gone.
        Assert.NotEqual(RichTextDocumentConverter.ToHtml(RichTextDocumentConverter.FromHtml(RichHtml)), editor.Html);
    }

    [StaFact]
    public void SwitchingFromMarkdownToHtmlReadsOnlyTheEditorsHtml()
    {
        // The full snapshot also runs the Markdown and plain-text writers; going to HTML needs neither.
        var (vm, editor) = MarkdownMessage("Hi ++Bob++,\n\n\n\nThanks");
        var before = editor.Snapshots;
        Assert.True(vm.SetMode(ComposeMode.Html));
        Assert.Equal(before, editor.Snapshots);
        Assert.True(vm.HasKeptModeBody);
        Assert.Contains("<u>Bob</u>", editor.Html);
    }

    [StaFact]
    public void AnEditInTheHtmlEditorConvertsTheEditedDocument()
    {
        const string markdown = "_a_ and __b__";
        var (vm, editor) = MarkdownMessage(markdown);
        vm.SetMode(ComposeMode.Html);

        // The user types in the editor; the window reports it.
        ((Paragraph)editor.Document.Blocks.LastBlock).Inlines.Add(new Run(" c"));
        vm.MarkBodyDirty();
        Assert.False(vm.HasKeptModeBody);

        vm.SetMode(ComposeMode.Markdown);
        Assert.Equal("*a* and **b** c", vm.Body);
    }

    [StaFact]
    public void AChangedEditorDocumentIsConvertedEvenWithoutAReport()
    {
        var (vm, editor) = MarkdownMessage("_a_");
        vm.SetMode(ComposeMode.Html);

        ((Paragraph)editor.Document.Blocks.LastBlock).Inlines.Add(new Run(" b"));
        vm.SetMode(ComposeMode.Markdown);

        Assert.Equal("*a* b", vm.Body);
    }

    [StaFact]
    public async Task ATemplateInsertDropsTheKeptCopy()
    {
        var (vm, _) = HtmlMessage(RichHtml);
        vm.SetMode(ComposeMode.Markdown);
        vm.SetMode(ComposeMode.Html);
        Assert.True(vm.HasKeptModeBody);

        vm.InsertTextIntoEditorRequested += _ => { };
        vm.InsertTemplateRequested += () => Task.FromResult<MessageTemplate?>(new MessageTemplate { Title = "T", Body = "x" });
        await vm.InsertTemplateCommand.ExecuteAsync(null);

        Assert.False(vm.HasKeptModeBody);
    }

    [StaFact]
    public void PlainTextDropsTheKeptCopy()
    {
        var (vm, editor) = MarkdownMessage("_a_");
        vm.SetMode(ComposeMode.Html);
        Assert.True(vm.HasKeptModeBody);

        vm.SetMode(ComposeMode.PlainText);
        Assert.False(vm.HasKeptModeBody);
        vm.SetMode(ComposeMode.Markdown);
        vm.SetMode(ComposeMode.Html);
        vm.SetMode(ComposeMode.Markdown);

        // From Plain Text the Markdown is "a"; the "_a_" kept earlier is gone.
        Assert.Equal("a", vm.Body);
        Assert.NotNull(editor.LastLoaded);
    }

    // ── Drafts and sending use the mode the message is in ────────────────────

    [StaFact]
    public void DraftsAndSendingUseTheCurrentModesBodyNotTheKeptCopy()
    {
        var (vm, _) = HtmlMessage(RichHtml);
        vm.SetMode(ComposeMode.Markdown);
        Assert.True(vm.HasKeptModeBody);

        var draft = vm.BuildComposeModel(Guid.NewGuid());
        var sent = vm.BuildComposeModel(Guid.NewGuid(), forSending: true);

        Assert.Equal(ComposeMode.Markdown, draft.Mode);
        Assert.Equal(vm.Body, draft.Body);
        Assert.Contains("++Bob++", draft.Body);
        Assert.Contains("<ins>Bob</ins>", sent.HtmlBody);
        Assert.Contains("width=\"320\"", sent.HtmlBody);
    }
}

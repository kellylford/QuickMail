using System.Windows.Controls;
using System.Windows.Documents;
using QuickMail.Helpers;
using QuickMail.Models;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The stray-switch guarantee of #1360 in the real compose window: the HTML editor, the Markdown
/// text box bound to the body, and the window's own load and change handling. A switch to Markdown
/// and straight back must leave the editor's document exactly as it was, and typing in between
/// must still be converted. Opens a window, so it runs on CI or in a test VM.
/// </summary>
[Collection("WpfTests")]
public class ComposeModeSwitchWindowTests
{
    private const string RichHtml =
        "<p>Hi <u>Bob</u>,</p><p><br /></p>"
        + "<p><img src=\"cid:a@quickmail\" alt=\"Chart\" width=\"320\" height=\"200\" /></p><p><br /></p><p><br /></p>"
        + "<p><strong>Note.</strong>Next</p>"
        + "<p>Kelly<br /><br /></p>";

    [StaFact]
    public void StraySwitchToMarkdownAndBack_LeavesTheEditorAsItWas()
    {
        var (window, vm) = ComposeWindowSpellCheckTests.NewHeadlessComposeWindowWithVm(checkSpellingAsYouType: false);
        try
        {
            var editor = window.FindName("RichBodyBox") as RichTextBox;
            var bodyBox = window.FindName("BodyBox") as TextBox;
            Assert.NotNull(editor);
            Assert.NotNull(bodyBox);
            window.Show();
            vm.SetMode(ComposeMode.Html);
            RichTextDocumentConverter.LoadInto(editor!, RichHtml);
            window.UpdateLayout();
            var before = RichTextDocumentConverter.ToHtml(editor!.Document);

            Assert.True(vm.SetMode(ComposeMode.Markdown));
            window.UpdateLayout();
            // The text box shows the Markdown, and showing it is not an edit.
            Assert.Equal(vm.Body, bodyBox!.Text);
            Assert.True(vm.HasKeptModeBody);

            Assert.True(vm.SetMode(ComposeMode.Html));
            window.UpdateLayout();

            Assert.Equal(before, RichTextDocumentConverter.ToHtml(editor.Document));
            // Loading it back is not an edit either: Markdown is kept for the way back.
            Assert.True(vm.HasKeptModeBody);
            var markdown = RichTextDocumentConverter.ToMarkdown(editor.Document);
            Assert.True(vm.SetMode(ComposeMode.Markdown));
            Assert.Equal(markdown, vm.Body);
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void TypingInMarkdown_IsConvertedOnTheWayBack()
    {
        var (window, vm) = ComposeWindowSpellCheckTests.NewHeadlessComposeWindowWithVm(checkSpellingAsYouType: false);
        try
        {
            var editor = window.FindName("RichBodyBox") as RichTextBox;
            var bodyBox = window.FindName("BodyBox") as TextBox;
            Assert.NotNull(editor);
            Assert.NotNull(bodyBox);
            window.Show();
            vm.SetMode(ComposeMode.Html);
            RichTextDocumentConverter.LoadInto(editor!, RichHtml);

            vm.SetMode(ComposeMode.Markdown);
            window.UpdateLayout();
            bodyBox!.CaretIndex = bodyBox.Text.Length;
            bodyBox.SelectedText = "\n\nP.S. ++late++";
            Assert.False(vm.HasKeptModeBody);

            vm.SetMode(ComposeMode.Html);
            var html = RichTextDocumentConverter.ToHtml(editor!.Document);
            Assert.Contains("P.S. <u>late</u>", html);
            Assert.Contains("<u>Bob</u>", html);
            Assert.Contains("width=\"320\"", html);
        }
        finally { window.Close(); }
    }
}

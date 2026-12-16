using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// #1173 in a real compose window, in each default compose mode: a new message on an account
/// with a signature opens with the body's caret on the first empty line, above the "-- "
/// separator, so text typed there stays apart from the signature.
/// </summary>
[Collection("WpfTests")]
public class NewMessageSignatureWindowTests
{
    private const string Sig = "Kelly (home signature)";

    private sealed class OneAccount(AccountModel account) : IAccountService
    {
        public List<AccountModel> LoadAccounts() => [account];
        public void SaveAccounts(List<AccountModel> accounts) { }
        public void SetDefaultAccount(Guid accountId) { }
    }

    private static (ComposeWindow Window, ComposeViewModel Vm) OpenNewMessage(ComposeMode defaultMode, string to = "")
    {
        var config = new StubConfigService();
        config.Load().DefaultComposeMode = defaultMode;
        var account = new AccountModel { Id = Guid.NewGuid(), IsDefault = true, Username = "me@example.com", Signature = Sig };
        var vm = new ComposeViewModel(
            new StubSmtpService(), new OneAccount(account), new StubCredentialService(),
            new StubImapMailService(), new StubTemplateService());
        vm.Seed(new ComposeModel { Kind = ComposeKind.NewMessage, AccountId = account.Id, To = to });
        var window = new ComposeWindow(vm, new StubContactService(), new StubTemplateService(), config)
        {
            WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false, ConfirmSaveOnClose = null,
        };
        window.Show();
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
        return (window, vm);
    }

    [StaTheory]
    [InlineData(ComposeMode.PlainText)]
    [InlineData(ComposeMode.Markdown)]
    public void PlainEditors_CaretStartsOnTheFirstEmptyLine_AboveTheSeparator(ComposeMode mode)
    {
        var (window, vm) = OpenNewMessage(mode);
        try
        {
            Assert.Equal(mode, vm.CurrentMode);
            var box = window.FindName("BodyBox") as TextBox;
            Assert.NotNull(box);
            Assert.Equal("\n\n-- \n" + Sig, box!.Text);
            Assert.Equal(0, box.CaretIndex);
            Assert.Equal(0, box.GetLineIndexFromCharacterIndex(box.CaretIndex));
            Assert.Equal("-- ", box.GetLineText(2).TrimEnd('\r', '\n'));

            // Typing at the caret: the text stays on its own line, away from the signature.
            box.SelectedText = "Gamma";
            Assert.StartsWith("Gamma\n\n-- \n" + Sig, vm.Body);
        }
        finally { window.Close(); }
    }

    // A new message that opens with To filled in (an email link, the address book) starts in the
    // body rather than in To; the caret is still on the first empty line.
    [StaFact]
    public void PlainEditor_WithToFilledIn_CaretStartsOnTheFirstEmptyLine()
    {
        var (window, vm) = OpenNewMessage(ComposeMode.PlainText, to: "alice@example.com");
        try
        {
            var box = window.FindName("BodyBox") as TextBox;
            Assert.NotNull(box);
            Assert.Equal("\n\n-- \n" + Sig, box!.Text);
            Assert.Equal(0, box.CaretIndex);
            box.SelectedText = "Gamma";
            Assert.StartsWith("Gamma\n\n-- \n" + Sig, vm.Body);
        }
        finally { window.Close(); }
    }

    [StaTheory]
    [InlineData("")]
    [InlineData("alice@example.com")]
    public void HtmlEditor_CaretStartsInAnEmptyParagraph_AboveTheSeparator(string to)
    {
        var (window, vm) = OpenNewMessage(ComposeMode.Html, to);
        try
        {
            Assert.Equal(ComposeMode.Html, vm.CurrentMode);
            var editor = window.FindName("RichBodyBox") as RichTextBox;
            Assert.NotNull(editor);

            var blocks = editor!.Document.Blocks.OfType<Paragraph>().ToList();
            string Text(Paragraph p) => new TextRange(p.ContentStart, p.ContentEnd).Text;
            Assert.True(blocks.Count >= 4, $"expected two empty lines, the separator and the signature; got {blocks.Count} paragraphs");
            Assert.Equal(string.Empty, Text(blocks[0]));
            Assert.Equal(string.Empty, Text(blocks[1]));
            Assert.Equal("--", Text(blocks[2]).Trim());
            Assert.Contains(Sig, Text(blocks[3]));

            var caretParagraph = editor.CaretPosition.Paragraph;
            Assert.Same(blocks[0], caretParagraph);
        }
        finally { window.Close(); }
    }
}

using System;
using System.Collections.Generic;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// #1173: a new message on an account with a signature starts with empty lines, then the "-- "
/// separator and the signature, so what is typed at the top never runs into the signature.
/// Replies and forwards, which already have text, keep the signature below it as before.
/// The caret checks that need a real window are in <see cref="NewMessageSignatureWindowTests"/>.
/// </summary>
public class NewMessageSignatureTests
{
    private const string Sig = "Kelly (home signature)";

    private sealed class OneAccount(AccountModel account) : IAccountService
    {
        public List<AccountModel> LoadAccounts() => [account];
        public void SaveAccounts(List<AccountModel> accounts) { }
        public void SetDefaultAccount(Guid accountId) { }
    }

    private static (ComposeViewModel Vm, AccountModel Account) NewVm(string signature = Sig)
    {
        var account = new AccountModel { Id = Guid.NewGuid(), IsDefault = true, Username = "me@example.com", Signature = signature };
        var vm = new ComposeViewModel(
            new StubSmtpService(), new OneAccount(account), new StubCredentialService(),
            new StubImapMailService(), new StubTemplateService());
        return (vm, account);
    }

    [Fact]
    public void NewMessage_StartsWithTwoEmptyLines_ThenTheSeparator_ThenTheSignature()
    {
        var (vm, account) = NewVm();
        vm.Seed(new ComposeModel { Kind = ComposeKind.NewMessage, AccountId = account.Id });

        Assert.Equal("\n\n-- \n" + Sig, vm.Body);
        Assert.False(vm.IsDirty);
    }

    // Markdown drops a document's leading empty lines, so an untouched new message leaving Markdown
    // must not go through it: the caret would land on the "--" line and typing would run into it.
    [Fact]
    public void NewMessage_InMarkdown_SwitchedToHtml_KeepsTheEmptyLines()
    {
        var (vm, account) = NewVm();
        string? loaded = null;
        vm.LoadHtmlIntoEditorRequested += html => loaded = html;
        vm.Seed(new ComposeModel { Kind = ComposeKind.NewMessage, AccountId = account.Id });
        vm.SetMode(ComposeMode.Markdown);
        vm.SetMode(ComposeMode.Html);

        Assert.NotNull(loaded);
        Assert.StartsWith("<p><br /></p>\n<p><br /></p>\n<p>-- </p>", loaded);
    }

    [Fact]
    public void NewMessage_InMarkdown_SwitchedToPlainText_KeepsTheBodyWithoutAsking()
    {
        var (vm, account) = NewVm();
        var asked = false;
        vm.ConfirmationRequested = (_, _) => { asked = true; return true; };
        vm.Seed(new ComposeModel { Kind = ComposeKind.NewMessage, AccountId = account.Id });
        vm.SetMode(ComposeMode.Markdown);

        Assert.True(vm.SetMode(ComposeMode.PlainText));
        Assert.False(asked);
        Assert.Equal("\n\n-- \n" + Sig, vm.Body);
    }

    // Once the user has written in Markdown, leaving it converts what they wrote, as before.
    [Fact]
    public void NewMessage_InMarkdown_AfterTyping_IsConvertedAsMarkdown()
    {
        var (vm, account) = NewVm();
        string? loaded = null;
        vm.LoadHtmlIntoEditorRequested += html => loaded = html;
        vm.Seed(new ComposeModel { Kind = ComposeKind.NewMessage, AccountId = account.Id });
        vm.SetMode(ComposeMode.Markdown);
        vm.Body = "**Hi**" + vm.Body;
        vm.SetMode(ComposeMode.Html);

        Assert.NotNull(loaded);
        Assert.Contains("<strong>Hi</strong>", loaded);
    }

    [Fact]
    public void NewMessage_WithAMultiLineSignature_KeepsEveryLine()
    {
        var (vm, account) = NewVm("Kelly\nThe Idea Place");
        vm.Seed(new ComposeModel { Kind = ComposeKind.NewMessage, AccountId = account.Id });

        Assert.Equal("\n\n-- \nKelly\nThe Idea Place", vm.Body);
    }

    [Fact]
    public void NewMessage_WithNoSignature_HasAnEmptyBody()
    {
        var (vm, account) = NewVm(string.Empty);
        vm.Seed(new ComposeModel { Kind = ComposeKind.NewMessage, AccountId = account.Id });

        Assert.Equal(string.Empty, vm.Body);
    }

    [Fact]
    public void NewMessage_SwitchedToHtml_KeepsTheEmptyLinesAboveTheSeparator()
    {
        var (vm, account) = NewVm();
        string? loaded = null;
        vm.LoadHtmlIntoEditorRequested += html => loaded = html;
        vm.Seed(new ComposeModel { Kind = ComposeKind.NewMessage, AccountId = account.Id });
        vm.SetMode(ComposeMode.Html);

        Assert.NotNull(loaded);
        Assert.StartsWith("<p><br /></p>\n<p><br /></p>\n<p>-- </p>", loaded);
    }

    // A reply or forward already has text: the signature goes below it after one empty line,
    // exactly as before #1173.
    [Theory]
    [InlineData("\n\nOn Monday, Alice wrote:\n> Hi", "\n\nOn Monday, Alice wrote:\n> Hi\n\n-- \n" + Sig)]
    [InlineData("Template text\n", "Template text\n\n-- \n" + Sig)]
    public void ABodyWithText_GetsTheSignatureBelowIt_Unchanged(string body, string expected)
    {
        var (vm, account) = NewVm();
        vm.Seed(new ComposeModel { Kind = ComposeKind.Reply, AccountId = account.Id, Body = body });

        Assert.Equal(expected, vm.Body);
    }

    [Theory]
    [InlineData(null, "\n\n-- \nS")]
    [InlineData("", "\n\n-- \nS")]
    [InlineData("  \n", "\n\n-- \nS")]
    [InlineData("Hi", "Hi\n\n-- \nS")]
    [InlineData("Hi\n", "Hi\n\n-- \nS")]
    public void AppendSignature_PutsOneSeparatorInEveryCase(string? body, string expected) =>
        Assert.Equal(expected, ComposeViewModel.AppendSignature(body, "S"));

    [Fact]
    public void ADraft_GetsNoSecondSignature()
    {
        var (vm, account) = NewVm();
        vm.Seed(new ComposeModel
        {
            Kind = ComposeKind.EditDraft, AccountId = account.Id, DraftMessageId = "42",
            Body = "\n\n-- \n" + Sig,
        });

        Assert.Equal("\n\n-- \n" + Sig, vm.Body);
    }
}

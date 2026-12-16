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

    [Fact]
    public void NewMessage_TypingAtTheTop_StaysOnItsOwnLine()
    {
        var (vm, account) = NewVm();
        vm.Seed(new ComposeModel { Kind = ComposeKind.NewMessage, AccountId = account.Id });

        // What typing "Gamma" at caret 0 makes of the body: the reported "GammaKelly" must not happen.
        var typed = "Gamma" + vm.Body;
        var lines = typed.Split('\n');
        Assert.Equal("Gamma", lines[0]);
        Assert.Equal(string.Empty, lines[1]);
        Assert.Equal("-- ", lines[2]);
        Assert.Equal(Sig, lines[3]);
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
    public void NewMessage_SeededInHtml_GetsTheEmptyLinesInItsHtmlToo()
    {
        var (vm, account) = NewVm();
        string? loaded = null;
        vm.LoadHtmlIntoEditorRequested += html => loaded = html;
        vm.Seed(new ComposeModel { Kind = ComposeKind.NewMessage, AccountId = account.Id, Mode = ComposeMode.Html, HtmlBody = string.Empty });
        vm.SetMode(ComposeMode.Html);

        Assert.NotNull(loaded);
        Assert.StartsWith("<p><br /></p><p><br /></p><p>-- <br />", loaded);
        Assert.Contains(Sig, loaded);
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

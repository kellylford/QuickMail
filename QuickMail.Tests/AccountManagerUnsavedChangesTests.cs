using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// #1132: in Manage Accounts, a typed signature was lost when Escape closed the dialog, because Save
/// is the only thing that writes the editor's fields to the account and nothing asked first. The VM
/// now says whether there are unsaved changes; these pin what counts as one.
/// </summary>
public class AccountManagerUnsavedChangesTests
{
    private static readonly ProviderCatalog Catalog = new();

    internal static AccountManagerViewModel NewVm(IAccountService? accounts = null) =>
        new(accounts ?? new StubAccountService(), new StubCredentialService(), new StubImapMailService(),
            new StubOAuthService(), new StubLocalStoreService(), new StubConfigService(),
            new StubFeatureGate(), Catalog);

    internal static AccountModel Select(AccountManagerViewModel vm, string signature = "")
    {
        var account = new AccountModel
        {
            Id = Guid.NewGuid(),
            AccountName = "Work",
            Username = "kelly@example.com",
            AuthType = AuthType.Password,
            ImapHost = "imap.example.com",
            SmtpHost = "smtp.example.com",
            Signature = signature,
        };
        vm.Accounts.Add(account);
        vm.SelectedAccount = account;
        return account;
    }

    [Fact]
    public void NoAccountSelected_HasNoUnsavedChanges()
    {
        var vm = NewVm();
        vm.Signature = "typed with nothing selected";
        Assert.False(vm.HasUnsavedChanges);
    }

    [Fact]
    public void AnAccountJustLoaded_HasNoUnsavedChanges()
    {
        var vm = NewVm();
        Select(vm, "Kelly\nThe Idea Place");
        Assert.False(vm.HasUnsavedChanges);
    }

    [Fact]
    public void TypingASignature_IsAnUnsavedChange()
    {
        var vm = NewVm();
        Select(vm);
        vm.Signature = "Kelly";
        Assert.True(vm.HasUnsavedChanges);
    }

    [Fact]
    public void TypingASignatureBackToWhatWasSaved_IsNoChange()
    {
        var vm = NewVm();
        Select(vm, "Kelly");
        vm.Signature = "Kelly F";
        vm.Signature = "Kelly";
        Assert.False(vm.HasUnsavedChanges);
    }

    [Fact]
    public void ASignatureThatOnlyDiffersInLineEndings_IsNoChange()
    {
        // A text box can hand back \r\n for a saved \n; asking about it would be a question with
        // nothing visible to answer it about.
        var vm = NewVm();
        Select(vm, "Kelly\nThe Idea Place");
        vm.Signature = "Kelly\r\nThe Idea Place";
        Assert.False(vm.HasUnsavedChanges);
    }

    public static IEnumerable<object[]> FieldEdits() =>
    [
        [(Action<AccountManagerViewModel>)(vm => vm.AccountName = "Home"), "account name"],
        [(Action<AccountManagerViewModel>)(vm => vm.DisplayName = "Kelly Ford"), "sender display name"],
        [(Action<AccountManagerViewModel>)(vm => vm.Username = "kelly@example.org"), "email address"],
        [(Action<AccountManagerViewModel>)(vm => vm.LoginUsername = "kford"), "login username"],
        [(Action<AccountManagerViewModel>)(vm => vm.Password = "new password"), "password"],
        [(Action<AccountManagerViewModel>)(vm => vm.ImapHost = "mail.example.com"), "IMAP host"],
        [(Action<AccountManagerViewModel>)(vm => vm.SmtpPort = 465), "SMTP port"],
        [(Action<AccountManagerViewModel>)(vm => vm.SmtpAcceptInvalidCert = true), "SMTP certificate"],
        [(Action<AccountManagerViewModel>)(vm => vm.Pop3LeaveMailOnServer = false), "POP3 leave on server"],
        [(Action<AccountManagerViewModel>)(vm => vm.AuthTypeIndex = 1), "authentication"],
    ];

    [Theory]
    [MemberData(nameof(FieldEdits))]
    public void EditingAnyFieldSaveWrites_IsAnUnsavedChange(Action<AccountManagerViewModel> edit, string field)
    {
        var vm = NewVm();
        Select(vm);
        edit(vm);
        Assert.True(vm.HasUnsavedChanges, $"{field} edit not seen as unsaved");
    }

    [Fact]
    public void TheSyncToggles_AreNotUnsavedChanges()
    {
        // They apply themselves as they change (#256, #282); there is nothing for Save to do.
        var vm = NewVm();
        Select(vm);
        vm.SyncContacts = true;
        vm.SyncCalendar = true;
        vm.NotifyOnNewMail = true;
        Assert.False(vm.HasUnsavedChanges);
    }

    [Fact]
    public void Saving_WritesTheSignature_AndClearsTheChange()
    {
        var store = new RecordingAccountService();
        var vm = NewVm(store);
        var account = Select(vm);
        vm.Signature = "Kelly";

        vm.SaveAccountCommand.Execute(null);

        Assert.False(vm.HasUnsavedChanges);
        Assert.Equal("Kelly", account.Signature);
        Assert.Equal("Kelly", Assert.Single(store.Saved!).Signature);
    }

    [Fact]
    public void ARefusedSave_LeavesTheChangeUnsaved()
    {
        // The dialog keeps itself open on a Yes whose save was refused, so the user hears why.
        var vm = NewVm();
        Select(vm);
        vm.Signature = "Kelly";
        vm.Username = "not an address";

        vm.SaveAccountCommand.Execute(null);

        Assert.True(vm.HasUnsavedChanges);
    }

    [Fact]
    public void ChoosingAnotherAccount_MeasuresFromThatAccount()
    {
        var vm = NewVm();
        Select(vm);
        vm.Signature = "typed for the first account";
        Select(vm, "second account's signature");
        Assert.False(vm.HasUnsavedChanges);
        Assert.Equal("second account's signature", vm.Signature);
    }

    [Fact]
    public void ThePrompt_NamesTheAccount()
    {
        var vm = NewVm();
        Select(vm);
        Assert.Equal("Do you want to save the changes to Work before closing?", vm.UnsavedChangesPrompt);
    }

    private sealed class RecordingAccountService : IAccountService
    {
        public List<AccountModel>? Saved { get; private set; }
        public List<AccountModel> LoadAccounts() => [];
        public void SaveAccounts(List<AccountModel> accounts) => Saved = [.. accounts];
        public void SetDefaultAccount(Guid accountId) { }
    }
}

/// <summary>
/// #1132, the dialog half: Escape, Close and the close box ask before unsaved changes are lost, and
/// Escape that belongs to an open combo box list is left to the list. The question is answered
/// through <see cref="AccountManagerDialog.AskToSaveChanges"/>, so no real message box opens.
/// </summary>
[Collection("WpfTests")]
public class AccountManagerUnsavedChangesDialogTests
{
    private static AccountManagerDialog Show(AccountManagerViewModel vm, List<string> asked,
        MessageBoxResult answer)
    {
        var window = new AccountManagerDialog(vm)
        {
            WindowStyle = WindowStyle.None,
            ShowInTaskbar = false,
            ShowActivated = false,
        };
        window.AskToSaveChanges = prompt => { asked.Add(prompt); return answer; };
        window.Show();
        window.UpdateLayout();
        TabOrderWalker.Drain();
        return window;
    }

    private static bool PressEscape(Window window, UIElement target)
    {
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, Key.Escape)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent,
        };
        target.RaiseEvent(args);
        TabOrderWalker.Drain();
        return args.Handled;
    }

    private static bool IsOpen(Window window) => PresentationSource.FromVisual(window) is not null;

    private static void CloseWithoutAsking(AccountManagerDialog window)
    {
        if (!IsOpen(window)) return;
        window.AskToSaveChanges = _ => MessageBoxResult.No;
        window.Close();
    }

    [StaFact]
    public void ShowingTheDialog_LeavesNoUnsavedChanges_WithAdvancedOpen()
    {
        // The bindings must not write anything back on load, or every close would ask.
        var vm = AccountManagerUnsavedChangesTests.NewVm();
        AccountManagerUnsavedChangesTests.Select(vm, "Kelly\nThe Idea Place");
        var asked = new List<string>();
        var window = Show(vm, asked, MessageBoxResult.Cancel);
        try
        {
            vm.IsAdvancedExpanded = true;
            window.UpdateLayout();
            TabOrderWalker.Drain();
            Assert.False(vm.HasUnsavedChanges);
        }
        finally { CloseWithoutAsking(window); }
    }

    [StaFact]
    public void Escape_WithNoChanges_ClosesWithoutAsking()
    {
        var vm = AccountManagerUnsavedChangesTests.NewVm();
        AccountManagerUnsavedChangesTests.Select(vm);
        var asked = new List<string>();
        var window = Show(vm, asked, MessageBoxResult.Cancel);
        try
        {
            Assert.True(PressEscape(window, window));
            Assert.Empty(asked);
            Assert.False(IsOpen(window));
        }
        finally { CloseWithoutAsking(window); }
    }

    [StaFact]
    public void Escape_AfterTypingASignature_Asks_AndCancelStays()
    {
        var vm = AccountManagerUnsavedChangesTests.NewVm();
        AccountManagerUnsavedChangesTests.Select(vm);
        var asked = new List<string>();
        var window = Show(vm, asked, MessageBoxResult.Cancel);
        try
        {
            vm.Signature = "Kelly";
            PressEscape(window, window);
            Assert.Equal("Do you want to save the changes to Work before closing?", Assert.Single(asked));
            Assert.True(IsOpen(window));
            Assert.Equal("Kelly", vm.Signature);
        }
        finally { CloseWithoutAsking(window); }
    }

    [StaFact]
    public void Escape_AfterTypingASignature_YesSavesAndCloses()
    {
        var vm = AccountManagerUnsavedChangesTests.NewVm();
        var account = AccountManagerUnsavedChangesTests.Select(vm);
        var asked = new List<string>();
        var window = Show(vm, asked, MessageBoxResult.Yes);
        try
        {
            vm.Signature = "Kelly";
            PressEscape(window, window);
            Assert.Single(asked);
            Assert.False(IsOpen(window));
            Assert.Equal("Kelly", account.Signature);
        }
        finally { CloseWithoutAsking(window); }
    }

    [StaFact]
    public void Escape_AfterTypingASignature_NoClosesWithoutSaving()
    {
        var vm = AccountManagerUnsavedChangesTests.NewVm();
        var account = AccountManagerUnsavedChangesTests.Select(vm);
        var asked = new List<string>();
        var window = Show(vm, asked, MessageBoxResult.No);
        try
        {
            vm.Signature = "Kelly";
            PressEscape(window, window);
            Assert.Single(asked);
            Assert.False(IsOpen(window));
            Assert.Equal(string.Empty, account.Signature);
        }
        finally { CloseWithoutAsking(window); }
    }

    [StaFact]
    public void Yes_WhenTheSaveIsRefused_StaysOpen()
    {
        var vm = AccountManagerUnsavedChangesTests.NewVm();
        AccountManagerUnsavedChangesTests.Select(vm);
        var asked = new List<string>();
        var window = Show(vm, asked, MessageBoxResult.Yes);
        try
        {
            vm.Username = "not an address";
            PressEscape(window, window);
            Assert.Single(asked);
            Assert.True(IsOpen(window));
        }
        finally { CloseWithoutAsking(window); }
    }

    [StaFact]
    public void CloseButton_AfterTypingASignature_AsksOnce()
    {
        var vm = AccountManagerUnsavedChangesTests.NewVm();
        AccountManagerUnsavedChangesTests.Select(vm);
        var asked = new List<string>();
        var window = Show(vm, asked, MessageBoxResult.No);
        try
        {
            vm.Signature = "Kelly";
            var close = window.FindName("CloseButton") as Button;
            Assert.NotNull(close);
            close!.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            TabOrderWalker.Drain();
            Assert.Single(asked);
            Assert.False(IsOpen(window));
        }
        finally { CloseWithoutAsking(window); }
    }

    [StaFact]
    public void Escape_InAnOpenComboList_IsLeftToTheList()
    {
        var vm = AccountManagerUnsavedChangesTests.NewVm();
        AccountManagerUnsavedChangesTests.Select(vm);
        var asked = new List<string>();
        var window = Show(vm, asked, MessageBoxResult.No);
        try
        {
            vm.IsAdvancedExpanded = true;
            window.UpdateLayout();
            TabOrderWalker.Drain();
            var combo = window.FindName("AuthTypeCombo") as ComboBox;
            Assert.NotNull(combo);
            combo!.IsDropDownOpen = true;
            Assert.True(combo.IsDropDownOpen, "test premise: the list must actually be open");

            var handledByWindow = PressEscape(window, combo);

            Assert.False(handledByWindow);
            Assert.Empty(asked);
            Assert.True(IsOpen(window));
        }
        finally { CloseWithoutAsking(window); }
    }
}

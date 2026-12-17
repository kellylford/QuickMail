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
        MessageBoxResult answer, List<string>? refused = null)
    {
        var window = new AccountManagerDialog(vm)
        {
            WindowStyle = WindowStyle.None,
            ShowInTaskbar = false,
            ShowActivated = false,
        };
        window.AskToSaveChanges = prompt => { asked.Add(prompt); return answer; };
        // Never a real box: a refused save in a test that did not ask to see it is recorded and dropped.
        window.ShowSaveRefused = reason => refused?.Add(reason);
        window.Show();
        window.UpdateLayout();
        TabOrderWalker.Drain();
        return window;
    }

    /// <summary>
    /// The signature box, where #1132 happened: Advanced opened so it exists, and focus put on it
    /// where the window can take it. Where it can't (an inactive test window), focus is cleared rather
    /// than left on whatever an earlier test had, which the dialog's Escape check also looks at.
    /// </summary>
    private static TextBox SignatureBox(AccountManagerDialog window, AccountManagerViewModel vm)
    {
        vm.IsAdvancedExpanded = true;
        window.UpdateLayout();
        TabOrderWalker.Drain();
        var box = window.FindName("SignatureBox") as TextBox;
        Assert.NotNull(box);
        Assert.True(box!.IsVisible, "test premise: the signature box must be showing");
        Keyboard.ClearFocus();
        box.Focus();
        return box;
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
            SignatureBox(window, vm);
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
            Assert.True(PressEscape(window, SignatureBox(window, vm)));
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
            var box = SignatureBox(window, vm);
            box.Text = "Kelly";   // through the binding, as typing does
            Assert.Equal("Kelly", vm.Signature);
            PressEscape(window, box);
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
            var box = SignatureBox(window, vm);
            box.Text = "Kelly";
            PressEscape(window, box);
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
            var box = SignatureBox(window, vm);
            box.Text = "Kelly";
            PressEscape(window, box);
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
            PressEscape(window, SignatureBox(window, vm));
            Assert.Single(asked);
            Assert.True(IsOpen(window));
        }
        finally { CloseWithoutAsking(window); }
    }

    /// <summary>
    /// Records what is announced, and stops recording when disposed. The observer is global, so only
    /// the refusal's own words are asserted on, never that nothing at all was said.
    /// </summary>
    private sealed class Heard : IDisposable
    {
        public List<string> Texts { get; } = [];
        public Heard() => AccessibilityHelper.AnnouncementObserver = (text, _) => Texts.Add(text);
        public void Dispose() => AccessibilityHelper.AnnouncementObserver = null;
    }

    /// <summary>
    /// Focus is on the address box: keyboard focus where the window can take it, else the window's
    /// logical focus (a test window that is not active cannot hold keyboard focus).
    /// </summary>
    private static void AssertFocusOnTheAddress(Window window)
    {
        var box = window.FindName("UsernameBox") as TextBox;
        Assert.NotNull(box);
        Assert.True(box!.IsKeyboardFocused || ReferenceEquals(FocusManager.GetFocusedElement(window), box),
            $"focus is on {Keyboard.FocusedElement} (logical: {FocusManager.GetFocusedElement(window)}), not the address box");
    }

    /// <summary>
    /// After "Save Changes?" and Yes, a refused save is reported in an OK box, not announced: with JAWS
    /// the announcement was cut off by the speech for the dialog and the field (#1132 acceptance,
    /// step 8). Then focus goes to the address box, the field to fix.
    /// </summary>
    [StaFact]
    public void Yes_WhenTheSaveIsRefused_ShowsWhyInABox_ThenPutsFocusOnTheAddress()
    {
        var vm = AccountManagerUnsavedChangesTests.NewVm();
        AccountManagerUnsavedChangesTests.Select(vm);
        var asked = new List<string>();
        var refused = new List<string>();
        var window = Show(vm, asked, MessageBoxResult.Yes, refused);
        using var heard = new Heard();
        try
        {
            vm.Username = "abc";
            PressEscape(window, SignatureBox(window, vm));

            Assert.Single(asked);
            Assert.Contains("\"abc\" is not an email address", Assert.Single(refused));
            Assert.DoesNotContain(heard.Texts, t => t.Contains("not an email address", StringComparison.Ordinal));
            Assert.Equal(string.Empty, vm.StatusText);
            Assert.True(IsOpen(window));
            Assert.True(vm.IsAdvancedExpanded);
            AssertFocusOnTheAddress(window);
        }
        finally { CloseWithoutAsking(window); }
    }

    /// <summary>The Save button's refusal behaves the same way: the box, no announcement, then the field.</summary>
    [StaFact]
    public void Save_WhenRefused_ShowsWhyInABox_ThenPutsFocusOnTheAddress()
    {
        var vm = AccountManagerUnsavedChangesTests.NewVm();
        AccountManagerUnsavedChangesTests.Select(vm);
        var asked = new List<string>();
        var refused = new List<string>();
        var window = Show(vm, asked, MessageBoxResult.No, refused);
        using var heard = new Heard();
        try
        {
            var save = window.FindName("SaveButton") as Button;
            Assert.NotNull(save);
            Keyboard.ClearFocus();
            save!.Focus();
            vm.Username = "abc";
            // The button runs its bound command; this is what activating it does.
            Assert.Same(vm.SaveAccountCommand, save.Command);
            save.Command.Execute(null);
            TabOrderWalker.Drain();

            Assert.Empty(asked);
            Assert.Contains("\"abc\" is not an email address", Assert.Single(refused));
            Assert.DoesNotContain(heard.Texts, t => t.Contains("not an email address", StringComparison.Ordinal));
            Assert.True(vm.IsAdvancedExpanded);
            AssertFocusOnTheAddress(window);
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
    public void WhileTheAppIsExiting_UnsavedChangesDoNotAsk()
    {
        // Application.Shutdown (File, Exit; the tray's Exit; Windows signing out) closes this window
        // ignoring a cancel, so a question here would be shown for nothing and hold sign-out up.
        var vm = AccountManagerUnsavedChangesTests.NewVm();
        var account = AccountManagerUnsavedChangesTests.Select(vm);
        var asked = new List<string>();
        var window = Show(vm, asked, MessageBoxResult.Cancel);
        try
        {
            window.IsAppExiting = () => true;
            vm.Signature = "Kelly";
            window.Close();
            TabOrderWalker.Drain();
            Assert.Empty(asked);
            Assert.False(IsOpen(window));
            Assert.Equal(string.Empty, account.Signature);
        }
        finally { CloseWithoutAsking(window); }
    }

    /// <summary>
    /// Import Settings is offered only with no accounts, when nothing can be unsaved; the account is
    /// selected without being in the list here so the order inside its handler is still pinned: ask
    /// first, and record the choice only once the dialog is really going to close.
    /// </summary>
    private static AccountManagerViewModel ImportOfferedWithAnUnsavedEdit()
    {
        var vm = AccountManagerUnsavedChangesTests.NewVm();
        vm.OfferImportSettings = true;
        vm.SelectedAccount = new AccountModel
        {
            Id = Guid.NewGuid(), AccountName = "Work", Username = "kelly@example.com",
            AuthType = AuthType.Password, ImapHost = "imap.example.com", SmtpHost = "smtp.example.com",
        };
        vm.Signature = "Kelly";
        Assert.True(vm.ShowImportSettings, "test premise: Import Settings must be offered");
        Assert.True(vm.HasUnsavedChanges, "test premise: there must be an unsaved edit");
        return vm;
    }

    private static void PressImportSettings(Window window)
    {
        var import = window.FindName("ImportSettingsButton") as Button;
        Assert.NotNull(import);
        import!.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        TabOrderWalker.Drain();
    }

    [StaFact]
    public void ImportSettings_WithUnsavedChanges_CancelStays_AndImportsNothing()
    {
        var vm = ImportOfferedWithAnUnsavedEdit();
        var asked = new List<string>();
        var window = Show(vm, asked, MessageBoxResult.Cancel);
        try
        {
            PressImportSettings(window);
            Assert.Single(asked);
            Assert.True(IsOpen(window));
            Assert.False(vm.ImportSettingsChosen);
        }
        finally { CloseWithoutAsking(window); }
    }

    [StaFact]
    public void ImportSettings_WithUnsavedChanges_NoClosesAndImports()
    {
        var vm = ImportOfferedWithAnUnsavedEdit();
        var asked = new List<string>();
        var window = Show(vm, asked, MessageBoxResult.No);
        try
        {
            PressImportSettings(window);
            Assert.Single(asked);   // once: the close that follows does not ask again
            Assert.False(IsOpen(window));
            Assert.True(vm.ImportSettingsChosen);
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
            combo.UpdateLayout();
            TabOrderWalker.Drain();
            Assert.True(combo.IsDropDownOpen, "test premise: the list must actually be open");

            // The key comes from the list's item, as it does when the list is open: focus is on it.
            var item = combo.ItemContainerGenerator.ContainerFromIndex(combo.SelectedIndex) as ComboBoxItem;
            Assert.NotNull(item);
            Assert.True(item!.IsVisible, "test premise: the item must be showing in the open list");
            Keyboard.ClearFocus();
            item.Focus();

            var handledByWindow = PressEscape(window, item);

            Assert.False(handledByWindow);
            Assert.Empty(asked);
            Assert.True(IsOpen(window));
        }
        finally { CloseWithoutAsking(window); }
    }
}

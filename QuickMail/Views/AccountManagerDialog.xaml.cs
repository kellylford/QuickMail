using System;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Navigation;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;
using QuickMail.ViewModels;

namespace QuickMail.Views;

public partial class AccountManagerDialog : Window
{
    private readonly AccountManagerViewModel _vm;

    public AccountManagerDialog(AccountManagerViewModel vm)
    {
        _vm = vm;
        AskToSaveChanges = prompt => SafeModal.MessageBox(this, prompt, Strings.AccountManager_SaveChangesTitle,
            MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        ShowSaveRefused = reason => SafeModal.MessageBox(this, reason, Strings.AccountManager_NotSavedTitle,
            MessageBoxButton.OK, MessageBoxImage.Warning);
        InitializeComponent();
        DataContext = vm;
        vm.PropertyChanged += (_, e) =>
        {
            // Not while Add Account is open over this window (#834): it commits the account itself
            // and says so, and this window's "Account added." — or a sync result arriving while the
            // user types the next account — would be a second voice from a window that is behind.
            // Follow-up failures are collected by the VM and reported when the adding ends.
            if (e.PropertyName == nameof(vm.StatusText) && !string.IsNullOrEmpty(vm.StatusText) && !_addingAccounts)
                // The VM classifies its own status text — a refused save is a Result, not progress,
                // and must not be silent for a user who has progress announcements off (#396).
                AccessibilityHelper.Announce(this, vm.StatusText,
                    interrupt: vm.StatusCategory == AnnouncementCategory.Result,
                    category: vm.StatusCategory);
        };
        // #202: warn with a focus-grabbing dialog when a different identity than the one entered signs
        // in (typically an admin approving consent) — the account stays bound to the entered user.
        vm.SignInIdentityMismatch += WarnIdentityMismatch;
        // A PasswordBox cannot be data-bound, so the View has to be told when the VM drops the
        // password itself — otherwise the box keeps showing dots for a password that is gone.
        vm.PasswordCleared += OnPasswordCleared;
        vm.ReportEmailAddressRejected = OnEmailAddressRejected;
        vm.Accounts.CollectionChanged += OnAccountsChanged;
        // Every account removal is confirmed (#834); a parent's prompt names the shared mailboxes it
        // takes with it (#31). No is the default: the prompt can be reached by a stray Alt+D or "d",
        // and a Yes/No box ignores Escape, so a default of Yes would let the next Enter delete.
        vm.ConfirmAccountRemoval = message =>
            MessageBox.Show(this, message, Strings.MainVm_RemoveAccountTitle,
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
        // #529 step 4: the convert re-downloads the mailbox and can leave older mail off this PC — confirm
        // first. A plain Yes/No MessageBox (no editable field) is safe here, the same as the cascade
        // confirmation above; an unset callback fails closed in the VM, so nothing converts unconfirmed.
        vm.ConfirmConvertToGraph = message =>
            MessageBox.Show(this, message, Strings.AccountManager_ConvertTitle,
                MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;
    }

    private void AddSharedMailboxButton_Click(object sender, RoutedEventArgs e)
    {
        var addVm = _vm.CreateAddSharedMailboxViewModel();
        // No shared-capable account to read through: don't open a dead-end form the user can't complete.
        // Report why in the manager's status line, where it is announced as a Result.
        if (addVm.ParentOptions.Count == 0)
        {
            _vm.SetStatusOutcome(AddSharedMailboxViewModel.NoEligibleParentMessage);
            return;
        }

        // Commit + persist, then drive the shared-mailbox consent (#31). async void is the sanctioned
        // View pattern for a fire-and-forget UI reaction; CommitNewSharedMailboxAsync handles its own
        // consent failures (leaving the mailbox added but disconnected), so this only guards the add.
        async void OnSharedMailboxAdded(AccountModel shared)
        {
            try { await _vm.CommitNewSharedMailboxAsync(shared); }
            catch (Exception ex) { LogService.Log($"AccountManagerDialog: committing shared mailbox failed — {ex.Message}"); }
        }

        addVm.SharedMailboxAdded += OnSharedMailboxAdded;   // the add window closes itself on the same event
        // Modeless (Show), not ShowDialog: this window has an editable field and can sit over the main
        // window's live WebView2. Note the manager itself is modal (ShowDialog), so the editable field is
        // already inside a nested modal loop — the same position the manager's own text boxes occupy and
        // use without issue; Show() keeps this window from adding a SECOND nested loop. Verify with a
        // screen reader before default-on (spec §7 modal rule; PR review finding 5).
        var window = new AddSharedMailboxWindow(addVm) { Owner = this };
        // Don't let repeated presses stack several add windows.
        AddSharedButton.IsEnabled = false;
        window.Closed += (_, _) =>
        {
            addVm.SharedMailboxAdded -= OnSharedMailboxAdded;   // pair the += so no ghost callback survives
            AddSharedButton.IsEnabled = true;
            // Focus restoration (New-Window-Checklist): a modeless window does not reliably return focus
            // to its launcher, so put it back on the button that opened this dialog.
            AddSharedButton.Focus();
        };
        window.Show();
    }

    private void OnPasswordCleared()
    {
        if (PasswordBox.Password.Length > 0) PasswordBox.Clear();
    }

    /// <summary>
    /// A refused save names the Login username box under Advanced settings, so open it — otherwise
    /// the instruction points at a control that is not in the visual tree, and there is no keyboard
    /// route to it. Focus goes to the address box, which is the field that has to change.
    ///
    /// <para>The reason is shown in an OK box first, from Save and from Yes to "Save Changes?" alike.
    /// It used to be a status announcement followed by the focus move, and with JAWS the speech for
    /// the field (and, after "Save Changes?", for the dialog too) came straight after and could cut
    /// it off (#1132 acceptance, step 8). The box's text is the screen reader's to read as it opens,
    /// as for any Windows message box, and the focus move waits until it is dismissed. It is not
    /// also announced.</para>
    /// </summary>
    private void OnEmailAddressRejected(string reason)
    {
        _vm.IsAdvancedExpanded = true;
        ShowSaveRefused(reason);
        // Queued, not done here: when the box closes, Windows reactivates this dialog and WPF puts
        // focus back where it was before the box (Save, or the field Escape was pressed in). This runs
        // after that, so the address box is where focus ends up.
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!UsernameBox.IsVisible) return;
            // The window's remembered focus too, so the address box is where focus returns when the
            // dialog is next activated, and so it holds even when the window cannot take keyboard focus.
            FocusManager.SetFocusedElement(this, UsernameBox);
            UsernameBox.Focus();
            Keyboard.Focus(UsernameBox);
        }), System.Windows.Threading.DispatcherPriority.Input);
    }

    protected override void OnClosed(EventArgs e)
    {
        // OnClosed, not OnClosing: the window can still cancel a close and stay open.
        _vm.SignInIdentityMismatch -= WarnIdentityMismatch;
        _vm.PasswordCleared -= OnPasswordCleared;
        _vm.ReportEmailAddressRejected = null;
        _vm.Accounts.CollectionChanged -= OnAccountsChanged;
        base.OnClosed(e);
    }

    private void WarnIdentityMismatch(string entered, string actual)
    {
        // #606: same behavior as Add Account — offer to sign in again as `entered` (Yes re-runs the sign-in,
        // which now succeeds if an admin just granted consent; No returns to the screen) rather than a
        // dead-end OK. Re-invoked via the dispatcher so the current sign-in call unwinds first.
        var answer = MessageBox.Show(this,
            Helpers.AccountSignInMessages.IdentityMismatchPrompt(entered, actual, _vm.IsOAuth2),
            Strings.AddAccount_IdentityMismatchTitle,
            MessageBoxButton.YesNo, MessageBoxImage.Question);

        if (answer != MessageBoxResult.Yes) return;
        var retry = _vm.IsOAuth2 ? _vm.SignInMicrosoftCommand : _vm.SignInGoogleCommand;
        Dispatcher.BeginInvoke(() => retry.Execute(null), System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>
    /// Speaks a field's usage hint on focus. Not AutomationProperties.HelpText: that is read by the
    /// screen reader directly and so ignores the user's announcement preferences, where
    /// AccessibilityHelper.Announce respects AnnounceHints.
    /// </summary>
    private void OnFieldFocused(object sender, KeyboardFocusChangedEventArgs e)
    {
        // Keyboard focus arrives at the SAME control repeatedly through no action of the user's:
        // the window is re-activated after the OAuth sign-in window closes, a ComboBox dropdown
        // closes and hands focus back. Repeating the hint each time is noise, so a hint is spoken
        // only when the focused control actually changed.
        var repeat = ReferenceEquals(e.NewFocus, _lastFocusHinted);
        _lastFocusHinted = e.NewFocus;
        if (repeat) return;

        var hint = HintFor(e.NewFocus);
        if (hint is not null)
            AccessibilityHelper.Announce(this, hint, category: AnnouncementCategory.Hint);
    }

    /// <summary>The control the last focus hint was evaluated for. See <see cref="OnFieldFocused"/>.</summary>
    private IInputElement? _lastFocusHinted;

    private string? HintFor(IInputElement? focused)
    {
        // Hints the Add Account dialog shows for the same field live in AccountFieldHints, so the two
        // dialogs cannot describe one control two different ways. The rest are specific to this one.
        if (ReferenceEquals(focused, AccountNameBox))
            return AccountFieldHints.AccountName;
        if (ReferenceEquals(focused, PasswordBox))
            return AccountFieldHints.Password;
        if (ReferenceEquals(focused, LoginUsernameBox))
            return AccountFieldHints.LoginUsername;
        if (ReferenceEquals(focused, SyncContactsCheckBox))
            return Strings.AccountManager_SyncContactsHint;
        if (ReferenceEquals(focused, SyncCalendarCheckBox))
            return AccountFieldHints.SyncCalendar;
        if (ReferenceEquals(focused, SmtpImplicitSslCheckBox))
            return AccountFieldHints.SmtpImplicitSsl;
        if (ReferenceEquals(focused, Pop3LeaveOnServerCheckBox))
            return AccountFieldHints.Pop3LeaveOnServer;
        if (ReferenceEquals(focused, SignatureBox))
            return AccountFieldHints.Signature;
        return null;
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (_vm.Accounts.Count == 0)
        {
            // First-run "new account" experience: there's no account row to land on, so put keyboard
            // focus on the Add button — otherwise focus is left unset and the user has to hunt for it.
            NewButton.Focus();
            Keyboard.Focus(NewButton);
            return;
        }

        // Land keyboard focus on an account item (not the list container, which a screen reader
        // announces as "0 items"), and SELECT it too (#834). Focus used to land on the first row
        // without selecting it, so the user heard an account and pressed Delete or Set Default and
        // nothing happened: those act on the selection, and there was none. The row is the one
        // the caller pre-selected (Account Settings… from the main window), else the first.
        var target = _vm.SelectedAccount ?? _vm.Accounts[0];
        _vm.SelectedAccount = target;
        AccountListBox.ScrollIntoView(target);
        AccountListBox.UpdateLayout();
        if (AccountListBox.ItemContainerGenerator.ContainerFromItem(target) is ListBoxItem first)
        {
            first.Focus();
            Keyboard.Focus(first);
        }
        else
        {
            AccountListBox.Focus();
        }
    }

    /// <summary>
    /// A deleted row takes keyboard focus with it, which leaves focus on the list itself — read as
    /// just "Account list" — while the next account has been selected in its place (#834). When focus
    /// was in the list, put it on the selected row. Delete pressed from its button keeps focus there.
    /// </summary>
    private void OnAccountsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action != NotifyCollectionChangedAction.Remove) return;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!AccountListBox.IsKeyboardFocusWithin || _vm.SelectedAccount is not { } selected) return;
            AccountListBox.ScrollIntoView(selected);
            AccountListBox.UpdateLayout();
            if (AccountListBox.ItemContainerGenerator.ContainerFromItem(selected) is ListBoxItem row)
            {
                row.Focus();
                Keyboard.Focus(row);
            }
        }), System.Windows.Threading.DispatcherPriority.Input);
    }

    private void PasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (sender is PasswordBox pb)
            _vm.Password = pb.Password;
    }

    private void AppPasswordLink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        // Open in the default browser rather than anything embedded — this is an external provider
        // page where the user will sign in. Through the policy like every other link (#1231), which
        // logs a failure itself.
        Helpers.ExternalUriPolicy.TryOpenExternal(e.Uri.AbsoluteUri);
        e.Handled = true;
    }

    private void NewButton_Click(object sender, RoutedEventArgs e)
    {
        // #834: Add Account saves the account itself and then offers Add another account or Done,
        // rather than dropping the user back here with the new account selected and its settings
        // next in the Tab order. Add another opens a fresh form; Done closes this window too, and
        // the main window puts focus on the account just added.
        _addingAccounts = true;
        try { RunAddAccountDialogs(); }
        finally { _addingAccounts = false; }
    }

    /// <summary>True while Add Account dialogs are open over this window; mutes its status announcements.</summary>
    private bool _addingAccounts;

    private void RunAddAccountDialogs()
    {
        if (AddAccountDialog.RunUntilDone(this, _vm) == AddAccountOutcome.Done)
        {
            // The window that opened this one reports any contact/calendar failure, once the
            // follow-ups finish (MainWindow.ReportNewAccountFollowUpsAsync).
            _vm.ShowAddedAccountAfterClose = true;
            DialogResult = true;
            Close();
            return;
        }

        // Back in this window (Cancel on a fresh form): say anything that failed while the
        // Add Account dialog had the floor and this window was muted.
        var failures = _vm.TakeNewAccountFailures();
        if (failures.Count > 0) _vm.SetStatusOutcome(string.Join(" ", failures));
    }

    // #507: the import itself opens after this dialog has closed (MainWindow.OpenAccountManager),
    // never inside its modal loop over the reading pane.
    private void ImportSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmLeavingUnsavedChanges()) return;
        _vm.ChooseImportSettings();
        Close();
    }

    // No DialogResult here or in Import Settings: nothing that opens this dialog reads it (the contact
    // and calendar toggles apply as they change, so the caller refreshes either way). OnClosing asks
    // about unsaved changes.
    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>
    /// Escape closes the dialog, as Close does, asking first when there are unsaved changes (#1132).
    /// It used to be the Close button's IsCancel, which closed without a look at the fields and lost
    /// a typed signature. Not when the Escape belongs to an open combo box list or a menu: that closes
    /// first, and the dialog stays.
    /// </summary>
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || Keyboard.Modifiers != ModifierKeys.None) return;
        // The same two-sided check as MainWindow and MessageWindow: what holds focus, and where the key
        // came from, so an open combo box list, a menu or a popup gets its own Escape.
        if (EscapeOwnership.BelongsToOpenUi(Keyboard.FocusedElement as DependencyObject, this)
            || EscapeOwnership.BelongsToOpenUi(e.OriginalSource as DependencyObject, this))
            return;
        e.Handled = true;
        Close();
    }

    /// <summary>
    /// Asks the save-before-closing question. Yes, No or Cancel, in the same words and shape as
    /// compose's "Save Draft?". A seam so a window test can answer it without a real message box.
    /// </summary>
    internal Func<string, MessageBoxResult> AskToSaveChanges { get; set; }

    /// <summary>
    /// Shows why a save was refused, in an OK box owned by this dialog. A seam so a window test can
    /// record it without a real message box.
    /// </summary>
    internal Action<string> ShowSaveRefused { get; set; }

    /// <summary>
    /// True while QuickMail is exiting: File, Exit or the tray's Exit, or Windows signing out or
    /// shutting down. Application.Shutdown closes this window ignoring a cancel, so the question would
    /// be shown and its Cancel thrown away, and at sign-out it would hold Windows up. The main window
    /// sets this to its own exit state; unset, nothing is exiting.
    /// </summary>
    internal Func<bool> IsAppExiting { get; set; } = static () => false;

    /// <summary>Set once the user has answered the question, so the close that follows does not ask again.</summary>
    private bool _leaveConfirmed;

    /// <summary>
    /// True when the dialog may close. With unsaved changes it asks: Yes saves (and stays open if the
    /// save is refused: an OK box says why and focus goes to the field to fix), No closes and
    /// discards, Cancel stays.
    /// </summary>
    private bool ConfirmLeavingUnsavedChanges()
    {
        if (_leaveConfirmed || IsAppExiting() || !_vm.HasUnsavedChanges) return true;

        switch (AskToSaveChanges(_vm.UnsavedChangesPrompt))
        {
            case MessageBoxResult.Yes:
                _vm.SaveAccountCommand.Execute(null);
                if (_vm.HasUnsavedChanges) return false;   // refused; OnEmailAddressRejected showed why
                break;
            case MessageBoxResult.No:
                break;
            default:
                return false;
        }

        _leaveConfirmed = true;
        return true;
    }

    /// <summary>The title bar's close box and Alt+F4 reach the window here, not through Close.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        if (!e.Cancel && !ConfirmLeavingUnsavedChanges())
            e.Cancel = true;
        base.OnClosing(e);
    }

    // The "Sync contacts" checkbox applies immediately (issue #256): checking it prompts for consent
    // and pulls contacts; unchecking purges them. Click fires only on real user interaction, so
    // switching accounts (which sets IsChecked programmatically) does not trigger this. async void is
    // the sanctioned pattern for a fire-and-forget UI reaction in a View; the VM method handles its
    // own errors.
    private async void SyncContactsCheckBox_Click(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { IsChecked: { } isChecked })
            await _vm.SetContactSyncAsync(isChecked);
    }

    // The "Sync calendar" checkbox applies immediately (#282), same pattern as contacts above:
    // checking prompts for consent where needed and pulls events; unchecking removes them. Click
    // fires only on real user interaction, so programmatic re-selection does not trigger it.
    private async void SyncCalendarCheckBox_Click(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { IsChecked: { } isChecked })
            await _vm.SetCalendarSyncAsync(isChecked);
    }

    // The shared-mailbox "Notify me of new mail" checkbox (#31 PR 5) applies immediately and persists,
    // same pattern as the sync toggles. Click fires only on real user interaction, so the programmatic
    // assignment in OnSelectedAccountChanged does not re-trigger it.
    private void SharedNotifyCheckBox_Click(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { IsChecked: { } isChecked })
            _vm.SetNotifyOnNewMail(isChecked);
    }
}

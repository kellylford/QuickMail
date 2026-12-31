using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.ViewModels;
using QuickMail.Resources;

namespace QuickMail.Views;

public partial class GroupManagerWindow : Window
{
    private readonly GroupManagerViewModel _vm;

    public GroupManagerWindow(GroupManagerViewModel vm)
    {
        _vm = vm;
        AskYesNo = (question, title) =>
            MessageBox.Show(this, question, title, MessageBoxButton.YesNo, MessageBoxImage.Question)
            == MessageBoxResult.Yes;
        InitializeComponent();
        DataContext = vm;
        Loaded += async (_, _) =>
        {
            // Subscribe BEFORE LoadAsync so announcements and confirmations
            // raised during the first refresh are captured. (The dialog is
            // modal but the events are still safe — there's no nested message
            // loop that mutates WPF objects while a dialog is up.)
            vm.AnnouncementRequested += OnAnnouncement;
            vm.ConfirmRequested     += OnConfirm;
            vm.RenameStarted        += OnRenameStarted;
            vm.RenameFinished       += OnRenameFinished;
            vm.GroupRemoving        += OnGroupRemoving;
            vm.GroupDeleted         += OnGroupDeleted;
            await vm.LoadAsync();
            // The first group, focused and selected (#1470).
            ListRowFocus.OpenOnRow(GroupsList);
        };
        Closed += (_, _) =>
        {
            // Always pair += with -= so the VM can be GC'd if the dialog
            // is short-lived (e.g. unit tests).
            vm.AnnouncementRequested -= OnAnnouncement;
            vm.ConfirmRequested     -= OnConfirm;
            vm.RenameStarted        -= OnRenameStarted;
            vm.RenameFinished       -= OnRenameFinished;
            vm.GroupRemoving        -= OnGroupRemoving;
            vm.GroupDeleted         -= OnGroupDeleted;
        };
    }

    private void OnAnnouncement(string text, AnnouncementCategory category)
    {
        AccessibilityHelper.Announce(this, text, category: category);
    }

    private Task<bool> OnConfirm(string title, string body) => Task.FromResult(AskYesNo(body, title));

    /// <summary>
    /// Shows the Yes/No box (question, title); true for Yes. Replaced by tests, which cannot answer a
    /// real modal box, so the focus that follows a delete can still be checked.
    /// </summary>
    internal Func<string, string, bool> AskYesNo { get; set; }

    // ── Focus ────────────────────────────────────────────────────────────────

    private void OnRenameStarted(string name)
    {
        NewGroupNameBox.Focus();
        NewGroupNameBox.SelectAll();
        // The same words as the address book's Groups tab.
        OnAnnouncement(StringsHelper.Format(Strings.AddressBook_RenameGroupHint, name),
            AnnouncementCategory.Hint);
    }

    // Enter in the name box goes back to the group. From the Rename button, focus stays on the button.
    private void OnRenameFinished()
    {
        if (NewGroupNameBox.IsKeyboardFocusWithin) ListRowFocus.FocusSelectedRow(GroupsList);
    }

    // Leaving the name box for anything but the buttons that use its text drops an unfinished rename.
    // Left on, a name typed there much later would rename that group and not make a new one.
    private void Window_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (!_vm.IsRenaming || ReferenceEquals(e.NewFocus, this)) return;
        if (ReferenceEquals(e.NewFocus, NewGroupNameBox) || ReferenceEquals(e.NewFocus, NewGroupButton)
            || ReferenceEquals(e.NewFocus, RenameButton)) return;
        _vm.CancelRename();
    }

    // Before the deleted row goes: focus in the list moves to the group taking its place, so it never
    // falls to the list itself on the way. Focus anywhere else, such as the Delete button, stays. With
    // no group left to go to, the row still there is the one being deleted, not to be selected again.
    private void OnGroupRemoving()
    {
        if (_vm.HasSelectedGroup && GroupsList.IsKeyboardFocusWithin) ListRowFocus.FocusSelectedRow(GroupsList);
    }

    // After the last group goes, its row and the Delete button, now disabled, cannot keep focus.
    // Queued, so WPF has first moved focus off whatever cannot hold it.
    private void OnGroupDeleted() =>
        Dispatcher.InvokeAsync(() =>
        {
            if (!IsLoaded) return;
            if (Keyboard.FocusedElement is UIElement { IsEnabled: true, IsVisible: true } focused
                && !ReferenceEquals(focused, this)) return;
            ListRowFocus.FocusSelectedRow(GroupsList);
        }, DispatcherPriority.Input);

    // ── Keyboard wiring ──────────────────────────────────────────────────────

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Only the framework-level Esc-to-close shortcut lives here. All
        // user-facing actions are registered in the command registry (see
        // MainWindow.xaml.cs) and dispatched via the address book window
        // when this dialog is open.
        if (e.Key == Key.Escape)
        {
            // Escape first leaves a rename, as on the address book's Groups tab, then closes.
            if (_vm.IsRenaming)
            {
                _vm.CancelRename();
                ListRowFocus.FocusSelectedRow(GroupsList);
            }
            else
            {
                Close();
            }
            e.Handled = true;
        }
    }

    private async void NewGroupNameBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Return) return;
        // Handled before the await: once this handler yields, routing has moved on.
        e.Handled = true;
        // Creates a group, unless F2 or Rename started an edit of the selected one.
        await _vm.SubmitNameCommand.ExecuteAsync(null);
    }

    // Rename and Delete. A button's Click comes before its command, and Alt+R and Alt+D leave focus on
    // the group's row.
    private void GroupButton_Click(object sender, RoutedEventArgs e) => SelectFocusedGroup();

    // The group with focus, which Ctrl+Up and Ctrl+Down can leave different from the selected one, is
    // the one F2, Delete and the buttons act on.
    private void SelectFocusedGroup()
    {
        if (GroupsList.IsKeyboardFocusWithin && Keyboard.FocusedElement is ListBoxItem { DataContext: GroupModel focused })
            _vm.SelectedGroup = focused;
    }

    private void GroupsList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.F2 or Key.Delete)) return;

        SelectFocusedGroup();
        if (_vm.SelectedGroup is null) return;

        if (e.Key == Key.F2) _vm.BeginRename();
        else _vm.DeleteSelectedCommand.Execute(null);
        e.Handled = true;
    }

    private void MembersList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete && MembersList.SelectedItem is ContactModel c)
        {
            _vm.RemoveMemberCommand.Execute(c);
            e.Handled = true;
        }
    }

    private void CandidatesList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && CandidatesList.SelectedItem is ContactModel c)
        {
            // Toggle: adds if not yet a member, removes if already one.
            // This prevents repeated Enter presses from firing repeated "Added" announcements.
            _vm.ToggleMemberCommand.Execute(c);
            e.Handled = true;
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}

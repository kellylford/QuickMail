using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;

namespace QuickMail.Views;

// What happens to the user's row when the message list, or the grouped tree in its place, is filled again: by a sync, by
// another folder, or because messages have left it. The row is selected here. Whether focus goes to it is the director's
// to say, so someone who is anywhere else stays there (#719).
public partial class MainWindow
{
    private sealed record GroupedTreePlace(TreeView Tree, MailFolderModel? Folder, object Item, int Index);

    /// <summary>Where the user was in a grouped tree. Only good for that tree, in that folder.</summary>
    private GroupedTreePlace? _placeBeforeRebuild;

    /// <summary>
    /// Where the user lands when the groups are next made again, instead of where they were. After a removal it is good
    /// only until they press a key or click: then where they went is their place.
    /// </summary>
    private (GroupedPlace.Landing Place, MailFolderModel? Folder, bool AfterRemoval)? _landing;

    /// <summary>
    /// The open message, when a cleared search has yet to bring its row into the groups. Used once, when they are next made
    /// again, and only until the user goes somewhere in them.
    /// </summary>
    private (MailMessageSummary Row, MailFolderModel? Folder)? _openMessagesRow;

    /// <summary>The folder that was open when the folder tree last followed it (#719).</summary>
    private MailFolderModel? _treeSyncedFolder;

    // Compared by account and name, not by object: a folder refresh raises SelectedFolder for the very same mailbox, and an
    // aggregate or a reconnect can hand it a new object for it.
    private static bool IsSameFolder(MailFolderModel? a, MailFolderModel? b) =>
        a != null && b != null && TreeViewFocusHelper.FoldersMatch(a, b);

    private TreeView? TreeShowing(string? property) => property switch
    {
        nameof(MainViewModel.Conversations) => ConversationTree,
        nameof(MainViewModel.SenderGroups)  => SenderGroupTree,
        nameof(MainViewModel.ToGroups)      => ToGroupTree,
        _ => null,
    };

    /// <summary>
    /// The user went to another folder: a click on it, a saved view's key, or a command that goes there and hasn't asked
    /// for the list itself. The rows on show are still the last folder's, so this waits for the new ones.
    /// </summary>
    private void OnAnotherFolderOpened()
    {
        _landing = (new GroupedPlace.Landing(0), _vm.SelectedFolder, AfterRemoval: false);
        _hasNoRowsYet = true;
        _foldersOpened++;
        _askedForTheFolder = IsActive && !_focus.HasPendingMove
            ? _focus.Request(Pane.List, FocusRequestKind.Return, "another folder is open", FocusWait.List, at: static () => false)
            : null;
    }

    /// <summary>The folder that was opened last has yet to fill the list.</summary>
    private bool _hasNoRowsYet;
    private int _foldersOpened;
    private FocusRequest? _askedForTheFolder;

    /// <summary>
    /// The folder has loaded. When that brought no rows, as when the server can't be reached and nothing is kept here, the
    /// list still has the last folder's. Nothing is waiting for the next ones any more, so that a sync much later doesn't
    /// take focus to them. Queued behind the rows it did bring, and by then the user can have gone to another folder.
    /// </summary>
    private void OnFolderLoadEnded() => QueueEndOfFolderLoad(_foldersOpened);

    private void QueueEndOfFolderLoad(int opened) => Dispatcher.InvokeAsync(() =>
    {
        if (!_hasNoRowsYet || opened != _foldersOpened) return;
        _hasNoRowsYet = false;
        if (_landing is { AfterRemoval: false }) _landing = null;
        if (_askedForTheFolder is { } asked) _focus.Cancel(asked);
        _askedForTheFolder = null;
    }, DispatcherPriority.Input);

    private void OnMessagesReplaced()
    {
        _hasNoRowsYet = false;
        if (_vm.RowKeptByReplacement is { } kept) KeepSelectedOnceLaidOut(kept);
        // The calendar has rows of its own, and a grouped tree is made again after this.
        if (_vm.IsCalendarView || !_vm.IsMessagesView) return;
        // With a message open, here or in a window, the user is reading, and the row they were on stays as it is.
        var isReading = _vm.IsMessageOpen || _vm.IsMessageOpenInWindow;
        // The rows go with the old list. On the list itself focus outlasts them, or Shift+F10 opened the system menu.
        if (!isReading && IsActive && MessageList.IsKeyboardFocusWithin) MessageList.Focus();
        Dispatcher.InvokeAsync(() => ListHasFilled(keepsARow: !isReading), DispatcherPriority.Input);
    }

    /// <summary>What was waiting for the rows goes to them, and someone who was on a row that has gone goes to the selected one.</summary>
    private void ListHasFilled(bool keepsARow)
    {
        _focus.ListReady();
        if (keepsARow && IsActive)
            _focus.Request(Pane.List, FocusRequestKind.Repair, "the list has filled", at: IsBesideTheListsRows);
    }

    /// <summary>
    /// Once the new rows are laid out, WPF focuses whichever row sits at the old focused index, and focusing a row selects
    /// it, so the row the view model kept loses to its neighbor. That happens after an Input-priority operation queued here
    /// would run (measured), so this runs at Background, after every other move, and has the last word.
    /// </summary>
    private void KeepSelectedOnceLaidOut(MailMessageSummary kept)
    {
        var keysBefore = _messageListKeyPresses;
        Dispatcher.InvokeAsync(() =>
        {
            if (keysBefore != _messageListKeyPresses) return;   // the user has moved on themselves
            if (ReferenceEquals(MessageList.SelectedItem, kept) || !MessageList.Items.Contains(kept)) return;
            LogService.Debug("[FOCUS] Replacement moved the selection; putting it back on the kept row");
            MessageList.SelectedItem = kept;
            if (IsActive && MessageList.IsKeyboardFocusWithin) GoToTheSelectedRowNow("a new list moved it off the kept row");
        }, DispatcherPriority.Background);
    }

    /// <summary>
    /// Notes where the user is in a grouped tree while the tree still holds the old groups. By the time PropertyChanged runs
    /// the binding has already replaced them.
    /// </summary>
    private void NotePlaceInGroups(TreeView tree)
    {
        // No selection means the last rebuild's has not been put back yet (mail arriving quickly): that place still stands.
        if (tree.SelectedItem is { } item)
            _placeBeforeRebuild = new GroupedTreePlace(tree, _vm.SelectedFolder, item, GroupedPlace.IndexOf(GroupsIn(tree), item));
    }

    /// <summary>
    /// Selects the user's place in groups that have been made again: where a delete or another folder said, or else the
    /// message or group they were on, and failing that whatever now sits at its position.
    /// </summary>
    private void OnGroupsReplaced(TreeView tree)
    {
        var landing = _landing is { } asked && IsSameFolder(asked.Folder, _vm.SelectedFolder) ? asked.Place : null;
        var open = _openMessagesRow is { } comingBack && IsSameFolder(comingBack.Folder, _vm.SelectedFolder) ? comingBack.Row : null;
        if (tree.Items.Count > 0) (_landing, _openMessagesRow) = (null, null);   // cleared on the way to another folder, it has yet to fill
        var place = _placeBeforeRebuild is { } noted && noted.Tree == tree && IsSameFolder(noted.Folder, _vm.SelectedFolder) ? noted : null;
        var messageOpen = _vm.IsMessageOpen;

        // Queued, so that the binding has finished replacing the items.
        Dispatcher.InvokeAsync(() =>
        {
            var groups = GroupsIn(tree);
            var (group, message) = open is not null && GroupedPlace.IndexOf(groups, open) >= 0 ? RowInGroups(tree, groups, open)
                : landing is not null ? GroupedPlace.Find(groups, landing)
                : GroupedPlace.Find(groups, place?.Item, place?.Index ?? 0, messageOpen, m => GroupKeyFor(tree, m));
            if (group is not null) SelectInGroups(tree, groups.IndexOf(group), group, message);
            // With nothing to select, going to a row would select one, and Delete would act on mail the user can't see.
            ListHasFilled(keepsARow: group is not null || groups.Count == 0);
        }, DispatcherPriority.Input);
    }

    /// <summary>
    /// A search has been cleared with a message open, and its row is the selected one. The groups are made again a while
    /// after, unless they already hold everything the list does. The row is selected in the ones on show too, when it is in
    /// them, so that Escape goes straight to it.
    /// </summary>
    private void OnOpenMessagesRowSelected(MailMessageSummary row)
    {
        if (ActiveGroupedTree is not { } tree) return;
        var groups = GroupsIn(tree);
        var isMadeAgain = groups.Sum(g => GroupedPlace.MessagesOf(g)?.Count ?? 0) != _vm.Messages.Count;
        _openMessagesRow = isMadeAgain ? (row, _vm.SelectedFolder) : null;
        var (group, message) = RowInGroups(tree, groups, row);
        if (group is not null) SelectInGroups(tree, groups.IndexOf(group), group, message);
    }

    /// <summary>
    /// A message's row in these groups: its own, or its group's when it is the only one there, which is where it was opened
    /// from. A larger group is never the answer, because Delete would take all of it.
    /// </summary>
    private (object? Group, MailMessageSummary? Message) RowInGroups(TreeView tree, List<object> groups, MailMessageSummary message)
    {
        var index = GroupedPlace.IndexOf(groups, message);
        if (index < 0) return (null, null);
        var key = GroupKeyFor(tree, message);
        var isAlone = _vm.Messages.Count(m => string.Equals(GroupKeyFor(tree, m), key, StringComparison.OrdinalIgnoreCase)) == 1;
        var isOpen = groups[index] is ConversationGroup { IsExpanded: true } or SenderGroup { IsExpanded: true };
        return (groups[index], isAlone && !isOpen ? null : message);
    }

    private static List<object> GroupsIn(TreeView tree) => [.. tree.Items.Cast<object>()];

    private static void SelectInGroups(TreeView tree, int index, object group, MailMessageSummary? message)
    {
        if (message is not null
            && TreeViewItemRealizer.FocusMessage(tree, index, group, message,
                GroupedPlace.MessagesOf(group)!.ToList().IndexOf(message), takeFocus: false) != GroupedMessageFocus.None) return;
        TreeViewItemRealizer.SelectGroup(tree, index, group, takeFocus: false);
    }

    private string? GroupKeyFor(TreeView tree, MailMessageSummary message)
    {
        if (tree == ConversationTree) return ConversationBuilder.NormalizeSubject(message.Subject);
        return tree == ToGroupTree ? SenderGroupBuilder.ToKey(message) : SenderGroupBuilder.FromKey(message);
    }

    // ── Messages leaving ────────────────────────────────────────────────────

    /// <summary>
    /// Messages are about to leave the list: by a command, which can have waited for the server while the user went on, or
    /// because the server says so. The view model says which. The director says whether focus moves, from where it is now,
    /// before the page closes. It moves in what this returns, while the rows are still there (#667).
    /// </summary>
    private Func<NextRow> OnMessagesLeaving(LeavingMessages leaving)
    {
        var selected = _vm.SelectedMessage;
        var selectedGoes = selected is null || leaving.Messages.Contains(selected);
        var focused = FocusedOrBeforeTheMenu();
        var rowGoes = leaving.TakeTheUsersRow(selected, (focused as FrameworkElement)?.DataContext,
            isOnTheListItself: focused is not null && ReferenceEquals(focused, ListOrTreeInFocus(Pane.List)), _vm.IsCalendarView);
        // A control outside the panes, such as the tutorial's, is somewhere.
        var losesItsPlace = (FocusedPane != Pane.Nowhere || IsFocusInAMenu || IsFocusNowhere)
                            && _focus.LosesItsPlace(rowGoes, leaving.ClosesPage);
        return () =>
        {
            if (ActiveGroupedTree is { } tree) LandAfter(tree, leaving.Messages);
            // Groups and the calendar are made again a while after, and focus is seen to then. Nothing is when no row goes.
            var isTheList = ReferenceEquals(ListOnShow, MessageList);
            var isMadeAgain = !isTheList && !_vm.IsCalendarView && leaving.Messages.Any(_vm.Messages.Contains);
            if (!losesItsPlace || isMadeAgain)
            {
                if (isTheList && selectedGoes) return IsActive ? NextRow.Selected : NextRow.Read;
                return losesItsPlace || !IsActive ? NextRow.ReadSoon : NextRow.NotRead;
            }
            if (isTheList && !IsFocusInAMenu && GoToTheSelectedRowNow("its row or message is about to go")) return NextRow.Read;
            // From a menu once it closes. A message that stays on show covers the list, and is gone to when it can be.
            if (!_vm.IsMessageListAreaVisible) return NextRow.NotRead;
            ReturnToTheList("its row or message has gone");
            return _vm.IsCalendarView ? NextRow.NotRead : NextRow.ReadSoon;
        };
    }

    /// <summary>What has focus, or had it before the menu that is open.</summary>
    private IInputElement? FocusedOrBeforeTheMenu() =>
        IsFocusInAMenu ? FocusManager.GetFocusedElement(this) : Keyboard.FocusedElement;

    /// <summary>
    /// Goes to the selected row before this returns, or to the list itself when none is, as when every row is leaving
    /// (#670). A move that waited its turn would come after the rows have gone.
    /// </summary>
    private bool GoToTheSelectedRowNow(string reason) => _focus.MoveNow(Pane.List, reason, () =>
    {
        // The view model's selection, which the list's own may not have caught up with.
        if (_vm.SelectedMessage is not { } target) return MessageList.Focus();
        var index = MessageList.Items.IndexOf(target);
        if (index < 0) return false;
        MessageList.ScrollIntoView(target);
        MessageList.UpdateLayout();   // makes the row, when it was out of view
        return MessageList.ItemContainerGenerator.ContainerFromIndex(index) is ListViewItem row && row.Focus();
    });

    /// <summary>
    /// When the group or message selected in the tree is one of those leaving, the user lands on what follows it once the
    /// groups are made again. One that stays keeps its place, whatever else goes.
    /// </summary>
    private void LandAfter(TreeView tree, IReadOnlyList<MailMessageSummary> leaving)
    {
        var goes = tree.SelectedItem switch
        {
            // Still on show, it has only left this view. Its neighbor is one the user can't see, and Delete would act on it.
            MailMessageSummary message => leaving.Contains(message) && !(_vm.IsMessageOpen && ReferenceEquals(message, _vm.OpenMessage)),
            { } group                  => GroupedPlace.MessagesOf(group)?.All(leaving.Contains) == true,
            null                       => false,
        };
        if (goes) _landing = (GroupedPlace.After(GroupsIn(tree), tree.SelectedItem!), _vm.SelectedFolder, AfterRemoval: true);
    }

    /// <summary>The user has pressed a key or clicked, so a landing nothing has used yet is not where they are.</summary>
    private void DropLandingAfterRemoval()
    {
        if (_landing is { AfterRemoval: true }) _landing = null;
    }
}

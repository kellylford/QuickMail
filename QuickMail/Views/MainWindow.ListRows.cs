using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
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

    /// <summary>Where the user lands when the groups are next made again, instead of where they were.</summary>
    private (GroupedPlace.Landing Place, MailFolderModel? Folder, long AskedAt)? _landing;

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
        LandInGroups(new GroupedPlace.Landing(0));
        if (IsActive && !_focus.HasPendingMove)
            _focus.Request(Pane.List, FocusRequestKind.Return, "another folder is open", FocusWait.List, at: static () => false);
    }

    private void OnMessagesReplaced()
    {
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
            if (IsActive && MessageList.IsKeyboardFocusWithin) FocusSelectedMessageRowNow();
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
        var landing = LandingNow();
        if (tree.Items.Count > 0) _landing = null;   // cleared on the way to another folder, it has yet to fill
        var place = _placeBeforeRebuild is { } noted && noted.Tree == tree && IsSameFolder(noted.Folder, _vm.SelectedFolder) ? noted : null;
        var messageOpen = _vm.IsMessageOpen;

        // Queued, so that the binding has finished replacing the items.
        Dispatcher.InvokeAsync(() =>
        {
            var groups = GroupsIn(tree);
            var (group, message) = landing is not null ? GroupedPlace.Find(groups, landing)
                : GroupedPlace.Find(groups, place?.Item, place?.Index ?? 0, messageOpen, m => GroupKeyFor(tree, m));
            if (group is not null) SelectInGroups(tree, groups.IndexOf(group), group, message);
            // With nothing to select, going to a row would select one, and Delete would act on mail the user can't see.
            ListHasFilled(keepsARow: group is not null || groups.Count == 0);
        }, DispatcherPriority.Input);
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

    // ── Landing after messages have left a group ────────────────────────────

    /// <summary>Says where the user lands when the groups are next made again. In a view without groups it says nothing.</summary>
    private void LandInGroups(GroupedPlace.Landing landing)
    {
        if (!_vm.IsMessagesView) _landing = (landing, _vm.SelectedFolder, Environment.TickCount64);
    }

    // Asked for around a server call, a landing can outlive the rebuild it was meant for, and the next can be long after.
    private GroupedPlace.Landing? LandingNow() =>
        _landing is { } asked && IsSameFolder(asked.Folder, _vm.SelectedFolder) && Environment.TickCount64 - asked.AskedAt <= 60_000
            ? asked.Place : null;

    /// <summary>Delete in a grouped tree: the message the user is on, or every message of the group.</summary>
    private async Task DeleteFromGroupsAsync(TreeView tree)
    {
        if (tree.SelectedItem is not { } leaving) return;
        var landing = GroupedPlace.After(GroupsIn(tree), leaving);
        // Only once the delete is going ahead: a No to the Delete-from-Trash question (#1282) must leave no landing behind.
        await _vm.DeleteMessagesAsync(leaving is MailMessageSummary message ? [message] : [.. GroupedPlace.MessagesOf(leaving) ?? []],
            beforeRemoval: () => LandInGroups(landing));
    }

    /// <summary>Archive in a grouped tree (#318), as <see cref="DeleteFromGroupsAsync"/> does.</summary>
    private async Task ArchiveFromGroupsAsync(TreeView tree, Func<object, Task> archiveGroup)
    {
        if (tree.SelectedItem is not { } leaving) return;
        LandInGroups(GroupedPlace.After(GroupsIn(tree), leaving));   // before the rebuild
        if (leaving is MailMessageSummary message)
        {
            _vm.SelectedMessage = message;
            await _vm.ArchiveMessageCommand.ExecuteAsync(null);
        }
        else await archiveGroup(leaving);
    }
}

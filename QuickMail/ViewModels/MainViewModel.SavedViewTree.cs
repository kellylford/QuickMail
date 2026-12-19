using System;
using System.Linq;
using System.Threading.Tasks;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;

namespace QuickMail.ViewModels;

/// <summary>
/// A saved view's entries in the folder tree (#1102). The Views section lists each view as an item
/// that looks like a folder but carries a sentinel (<c>\0View:{id}</c>, and <c>\0ViewAll:{id}</c> for
/// a multi-folder view's "— All" entry) and no account. Folder actions reached that item with an
/// empty account id and handed it to the mail backend, which answered "Account 00000000-… is not
/// connected." Here the tree's folder actions find out whether an item is a view before anything
/// else, so Delete deletes the view and the folder-only actions say what the item is.
/// </summary>
public partial class MainViewModel
{
    /// <summary>
    /// The saved view <paramref name="node"/> stands for: the view's own entry in the Views section,
    /// or its "— All" entry. Null for anything else, including a real folder listed under a view,
    /// which is that folder and not the view.
    /// </summary>
    public SavedView? SavedViewForNode(FolderTreeNode? node)
    {
        if (node is null || node.IsHeader || node.Folder is not { } folder) return null;
        if (!TryGetViewIdFromSentinel(folder.FullName, out var id) &&
            !TryGetViewAllIdFromSentinel(folder.FullName, out id))
            return null;
        return SavedViews.FirstOrDefault(v => v.Id == id);
    }

    /// <summary>
    /// Why <paramref name="node"/> cannot be deleted as a folder, or null when it can. Every item in
    /// the folder tree has the context menu's Delete Folder, so this is asked first, at the entry
    /// point, and nothing that is not a real folder of a known account reaches the mail backend. A
    /// saved view is not refused here: the caller deletes it as a view (<see cref="DeleteSavedViewAsync"/>).
    /// </summary>
    public string? DeleteFolderRefusal(FolderTreeNode? node)
    {
        if (node is null)
            return Strings.MainVmParts_SelectFolderInTreeFirst;
        if (node.IsCalendarNode || (node.Folder is { } cal && IsCalendarFolderName(cal.FullName)))
            return StringsHelper.Format(Strings.MainVmParts_DeleteRefusedCalendar, node.Label);
        if (node.IsHeader && node.AccountId is not null)
            return StringsHelper.Format(Strings.MainVmParts_DeleteRefusedAccount, node.Label);
        if (node.IsHeader)
            return StringsHelper.Format(Strings.MainVmParts_DeleteRefusedHeading, node.Label);
        if (node.Folder is not { } folder)
            return StringsHelper.Format(Strings.MainVmParts_DeleteRefusedPathPart, node.Label);
        if (IsViewSentinel(folder.FullName))
            return StringsHelper.Format(Strings.MainVmParts_DeleteRefusedSavedView, node.Label);
        // All Inboxes, an account's All Mail and the like: no account, or a sentinel no server has.
        // An account this ViewModel has not heard of is let through, as FolderCrudRefusal does; the
        // backend answers for that one itself.
        if (folder.AccountId == Guid.Empty || folder.FullName.Length == 0 || folder.FullName[0] == '\0')
            return StringsHelper.Format(Strings.MainVmParts_DeleteRefusedView, node.Label);
        return FolderCrudRefusal(folder, FolderCrudAction.Delete);
    }

    /// <summary>
    /// Deletes a saved view after asking, and takes it out of the folder tree, the View menu and the
    /// command palette. Only the view goes: its folders and their mail are not touched, and the
    /// question says so. Returns true when the view was deleted.
    /// <para>
    /// The confirmation is a modal box, and everything that rebuilds the main window (the tree, the
    /// menus, the view commands) runs only after it has returned, never inside its message loop
    /// (CLAUDE.md, Modal Dialog Rules).
    /// </para>
    /// </summary>
    public async Task<bool> DeleteSavedViewAsync(SavedView view)
    {
        // The same question Manage Views asks.
        if (ConfirmationRequested?.Invoke(
                ViewManagerViewModel.DeleteViewQuestion(view.Name),
                ViewManagerViewModel.DeleteViewTitle) != true)
            return false;

        try
        {
            _viewService.Save(SavedViews.Where(v => v.Id != view.Id).ToList());
        }
        catch (Exception ex)
        {
            LogService.Log("DeleteSavedView", ex);
            SetStatus(StringsHelper.Format(Strings.MainVmParts_ViewDeleteFailed, view.Name, ex.Message), AnnouncementCategory.Result);
            return false;
        }

        // An outcome, so said as a Result, and before leaving the view, whose loading can take a
        // round trip to the server.
        SetStatus(StringsHelper.Format(Strings.MainVmParts_ViewDeleted, view.Name), AnnouncementCategory.Result);

        await ReloadSavedViewsAsync();
        return true;
    }

    /// <summary>
    /// Takes up the saved views as they now are on disk, after a delete from the folder tree or
    /// after Manage Views has closed (#1102). Reloads them, re-registers the view commands (which
    /// drops a deleted view's, and prunes its key from hotkeys.json as an orphan) and rebuilds the
    /// folder tree. When the view being shown is no longer among them, leaves it the way Clear View
    /// does: a multi-folder view goes back to All Mail, and a one-folder view leaves its folder with
    /// the folder's own settings. Without that, deleting the applied view in Manage Views left it
    /// applied: the window title still named it, and Refresh could apply it again.
    /// <para>Call only once no modal dialog is open: it rebuilds the main window.</para>
    /// <para>Not an async method on purpose: the reload is synchronous, so a fault in it is thrown
    /// to the caller as it happens, and only leaving the view (which may fetch) is in the task.</para>
    /// </summary>
    public Task ReloadSavedViewsAsync() =>
        ReloadSavedViews() ? ClearViewAsync() : Task.CompletedTask;

    /// <summary>
    /// The synchronous half of <see cref="ReloadSavedViewsAsync"/>: reloads, re-registers and
    /// rebuilds, and returns true when the view on screen is gone, so the caller can leave it with
    /// <see cref="LeaveDeletedViewAsync"/>, or apply another view instead (Manage Views' Apply View).
    /// </summary>
    public bool ReloadSavedViews()
    {
        var showing = ShowingViewId();
        UpdateSavedViews();
        return showing is { } id && SavedViews.All(v => v.Id != id);
    }

    /// <summary>Leaves a view that no longer exists, the way Clear View does.</summary>
    public Task LeaveDeletedViewAsync() => ClearViewAsync();

    /// <summary>The saved view on screen: the applied one, or the one a view sentinel names.</summary>
    private Guid? ShowingViewId()
    {
        if (ActiveView is { } active) return active.Id;
        if (SelectedFolder is { } sel &&
            (TryGetViewIdFromSentinel(sel.FullName, out var id) || TryGetViewAllIdFromSentinel(sel.FullName, out id)))
            return id;
        return null;
    }
}

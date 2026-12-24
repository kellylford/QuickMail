using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;

namespace QuickMail.ViewModels;

/// <summary>
/// Rename Folder (#1083). The server renames the folder; this carries along everything QuickMail
/// keeps that names it — see <see cref="FolderRenameReferences"/> for the settings, plus the message
/// cache, the remembered list views and what is in memory — so nothing is left pointing at a name
/// that no longer exists. The standard folders, views, accounts and headings cannot be renamed, and
/// each says why rather than doing nothing.
/// </summary>
public partial class MainViewModel
{
    /// <summary>
    /// Raised after a rename, once the main window's folder tree has caught up. The Rules window
    /// listens, so a rule open in its editor cannot save the old name back over the updated one.
    /// From inside a picker it is raised only when the picker has closed
    /// (<see cref="CommitPendingFolderTreeRebuild"/>): the windows that listen are behind it.
    /// </summary>
    public event Action<FolderRename>? FolderRenamed;

    /// <summary>
    /// Raised as soon as the messages in memory have the folder's new name, inside a picker too. Message
    /// windows listen: one left with the old name could not reach its message on the server. A handler
    /// must only rename what it holds.
    /// </summary>
    public event Action<FolderRename>? LoadedMessagesRenamed;

    // Renames made inside a modal picker, announced once it has closed.
    private readonly List<FolderRename> _pendingFolderRenames = [];

    private bool _folderRenameInProgress;

    /// <summary>
    /// Set by the View: whether a modal dialog's message loop is running on the UI thread now. A
    /// rename from the modeless Rename Folder window can finish while the user has a picker or
    /// another dialog open, and then the tree rebuild has to wait for it to close, exactly as for a
    /// rename made inside a picker. Null (tests, no View) means none is.
    /// </summary>
    public Func<bool>? IsModalDialogOpen { get; set; }

    /// <summary>
    /// After the rename call failed: whether the server renamed the folder anyway — a timeout after
    /// the command was sent, or a step after the rename itself. Read from a fresh folder list: done
    /// when the old folder is gone and one with the new name stands where it was (IMAP), or the
    /// id-named folder now has the new name (Microsoft 365, POP3). Returns its full name now and the
    /// list read. Any doubt — the list cannot be read, or the old folder is still there — is "not done".
    /// </summary>
    private async Task<(bool Done, string? NewFullName, List<MailFolderModel>? Listed)> RenameHappenedAnywayAsync(
        AccountModel account, string oldFullName, string newName, char? separator)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var listed = await _imap.GetFoldersAsync(account.Id, cts.Token);

            if (account.BackendKind != BackendKind.ImapSmtp || separator is not { } sep)
            {
                var same = listed.FirstOrDefault(f => string.Equals(f.FullName, oldFullName, StringComparison.Ordinal));
                return same is not null && string.Equals(same.DisplayName, newName, StringComparison.Ordinal)
                    ? (true, oldFullName, listed)
                    : (false, null, null);
            }

            var cut = oldFullName.LastIndexOf(sep);
            var expected = (cut < 0 ? string.Empty : oldFullName[..(cut + 1)]) + newName;
            var oldGone = listed.All(f => !string.Equals(f.FullName, oldFullName, StringComparison.Ordinal));
            var newThere = listed.Any(f => string.Equals(f.FullName, expected, StringComparison.Ordinal));
            return oldGone && newThere ? (true, expected, listed) : (false, null, null);
        }
        catch (Exception ex)
        {
            LogService.Log("RenameFolder: checking whether the rename happened", ex);
            return (false, null, null);
        }
    }

    /// <summary>
    /// Why the folder tree item <paramref name="node"/> cannot be renamed, or null when it can. Each
    /// reason says what the item is instead, so the user is not left to guess why nothing happened.
    /// </summary>
    public string? RenameFolderRefusal(FolderTreeNode? node)
    {
        if (node is null)
            return Strings.MainVmParts_SelectFolderInTreeFirst;
        if (node.IsCalendarNode || (node.Folder is { } cal && IsCalendarFolderName(cal.FullName)))
            return StringsHelper.Format(Strings.MainVmParts_RenameRefusedCalendar, node.Label);
        if (node.IsHeader && node.AccountId is not null)
            return StringsHelper.Format(Strings.MainVmParts_RenameRefusedAccount, node.Label);
        if (node.IsHeader)
            return StringsHelper.Format(Strings.MainVmParts_RenameRefusedHeading, node.Label);
        if (node.Folder is null)
            return StringsHelper.Format(Strings.MainVmParts_RenameRefusedPathPart, node.Label);
        return RenameFolderRefusal(node.Folder, node.Label);
    }

    /// <summary>
    /// Why <paramref name="folder"/> cannot be renamed, or null when it can. What the folder pickers
    /// ask, which hold folders rather than tree items.
    /// </summary>
    public string? RenameFolderRefusal(MailFolderModel? folder, string? label = null)
    {
        if (folder is null)
            return Strings.MainVmParts_SelectFolderFirst;
        var name = string.IsNullOrEmpty(label) ? folder.ShownName : label;
        if (folder.IsHeader)
            return StringsHelper.Format(Strings.MainVmParts_RenameRefusedAccount, name);
        if (IsCalendarFolderName(folder.FullName))
            return StringsHelper.Format(Strings.MainVmParts_RenameRefusedCalendar, name);
        if (folder.FullName.StartsWith(ViewPrefix, StringComparison.Ordinal) ||
            folder.FullName.StartsWith(ViewAllPrefix, StringComparison.Ordinal))
            return StringsHelper.Format(Strings.MainVmParts_RenameRefusedSavedView, name);
        if (folder.AccountId == Guid.Empty || folder.FullName.Length == 0 || folder.FullName[0] == '\0' ||
            Accounts.All(a => a.Id != folder.AccountId))
            return StringsHelper.Format(Strings.MainVmParts_RenameRefusedView, name);
        if (IsStandardFolder(folder))
            return StringsHelper.Format(Strings.MainVmParts_RenameRefusedStandard, folder.ShownName);
        return null;
    }

    /// <summary>
    /// The account's own standard folders, as Outlook has it: its Inbox, and the folder it uses as
    /// Sent, Drafts, Trash, Junk and Archive, Gmail's All Mail, Important and Starred, and POP3's
    /// four built-in folders. The server, other mail programs and QuickMail's own virtual folders
    /// all find them by what they are, and a renamed or deleted Sent folder is one every other
    /// program would go on looking for. Neither Rename nor Delete Folder acts on one (#1281). A
    /// folder that only shares a standard folder's name ("Clients/Archive", a second "Deleted
    /// Messages") is the user's: the backend marks it <see cref="MailFolderModel.IsOwnStandard"/>
    /// false, and both act on it. Unmarked counts as the account's own.
    /// </summary>
    internal static bool IsStandardFolder(MailFolderModel folder) =>
        folder.FullName.Equals("INBOX", StringComparison.OrdinalIgnoreCase) ||
        (folder.Kind != SpecialFolderKind.None && folder.IsOwnStandard != false);

    /// <summary>
    /// Renames <paramref name="folder"/> to <paramref name="proposedName"/> on the server and carries
    /// every reference to it, and to the folders inside it, across. Never throws: every failure comes
    /// back as a <see cref="FolderRenameResult"/> whose message says why, for the caller to show and
    /// say, and nothing local changes unless the server rename succeeded.
    /// </summary>
    /// <param name="insideModal">
    /// True when called from a modal folder picker. Files and the cache are updated straight away, but
    /// the folder tree rebuild and <see cref="FolderRenamed"/> wait for
    /// <see cref="CommitPendingFolderTreeRebuild"/>, because rebuilding the main window while the
    /// picker's message loop runs is the re-entrancy crash in CLAUDE.md's Modal Dialog Rules. When the
    /// View supplies <see cref="IsModalDialogOpen"/>, that is asked instead, at the end, so a rename from
    /// anywhere waits for whatever modal is open then, and only for that.
    /// </param>
    public async Task<FolderRenameResult> RenameFolderAsync(MailFolderModel folder, string? proposedName, bool insideModal = false)
    {
        if (RenameFolderRefusal(folder) is { } refusal)
            return FolderRenameResult.Refused(refusal);
        if (_folderRenameInProgress)
            return FolderRenameResult.Refused(Strings.MainVmParts_RenameAlreadyRunning);

        var account = Accounts.First(a => a.Id == folder.AccountId);
        var hadCachedFolders = _cachedFolders.TryGetValue(account.Id, out var cached) && cached.Count > 0;
        List<MailFolderModel> accountFolders = hadCachedFolders ? cached! : [folder];
        // The live copy: the caller's may be from a list the cache has since replaced.
        var live = accountFolders.FirstOrDefault(f => string.Equals(f.FullName, folder.FullName, StringComparison.Ordinal));
        if (live is null)
            return FolderRenameResult.Refused(StringsHelper.Format(Strings.MainVmParts_RenameFolderGone, folder.ShownName));

        var (name, invalid) = FolderRenameReferences.ValidateName(live, proposedName, accountFolders, account.BackendKind);
        if (invalid is not null)
            return FolderRenameResult.Refused(invalid);

        var oldFullName    = live.FullName;
        var oldDisplayName = live.DisplayName;
        // Read before the rename, while the folder list still describes the account as it was.
        char? separator = account.BackendKind == BackendKind.ImapSmtp
            ? FolderRenameReferences.ImapSeparator(live, accountFolders)
            : null;

        _folderRenameInProgress = true;
        IsBusy = true;
        SetStatus(StringsHelper.Format(Strings.MainVmParts_RenamingFolder, oldDisplayName), AnnouncementCategory.Status);
        try
        {
            string newFullName;
            IReadOnlyList<MailFolderModel>? listedAfterFailure = null;
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                newFullName = await _imap.RenameFolderAsync(account.Id, oldFullName, name!, null, cts.Token);
            }
            catch (Exception ex)
            {
                LogService.Log("RenameFolder", ex);
                // A failure, or a timeout, can come after the server has already renamed the folder.
                // Reporting that as a failure would leave every rule and setting on a name that no
                // longer exists, and a retry would only be told the folder is gone. So ask the server
                // what it has now, and carry on as a success if the rename did happen.
                var (done, renamedTo, listed) = await RenameHappenedAnywayAsync(account, oldFullName, name!, separator);
                if (!done)
                {
                    // A timeout's own message is "A task was canceled", which tells a listener nothing.
                    var reason = ex is OperationCanceledException ? Strings.MainVmParts_RenameServerTimedOut : ex.Message;
                    var failed = StringsHelper.Format(Strings.MainVmParts_RenameFailed, oldDisplayName, reason);
                    SetStatus(failed, AnnouncementCategory.Silent);   // the caller says it, in its own window
                    return new FolderRenameResult(false, failed, failed);
                }
                newFullName = renamedTo!;
                listedAfterFailure = listed;
            }
            if (string.IsNullOrEmpty(newFullName)) newFullName = oldFullName;

            var rename = new FolderRename(
                account.Id, oldFullName, newFullName,
                string.Equals(oldFullName, newFullName, StringComparison.Ordinal) ? null : separator,
                oldDisplayName, name!);

            // From here the folder has its new name on the server, so nothing below may report the
            // rename as failed: what could not be carried across is said, by name, alongside it.
            var problems = new List<string>();
            var report = new FolderRenameReferences.Report();
            IReadOnlyList<MailFolderModel> fresh = accountFolders;
            try
            {
                report = UpdateFolderReferences(rename, account, problems);

                if (rename.NamesChange && rename.Separator is { } sep)
                {
                    // Off the UI thread: Microsoft.Data.Sqlite's async calls run synchronously, and a
                    // large folder's rows (and the search index trigger on each) take a moment.
                    try { await Task.Run(() => _localStore.RenameFolderAsync(account.Id, oldFullName, newFullName, sep)); }
                    catch (Exception ex)
                    {
                        LogService.Log("RenameFolder: local store", ex);
                        problems.Add(Strings.MainVmParts_RenameProblemLocalStore);
                    }
                }

                if (rename.NamesChange)
                {
                    try { _folderViewState?.Rename(account.Id, rename.Map); }
                    catch (Exception ex) { LogService.Log("RenameFolder: folder views", ex); }
                }

                RemapLoadedState(rename, accountFolders);

                try
                {
                    List<MailFolderModel> list;
                    if (listedAfterFailure is { Count: > 0 })
                        list = [.. listedAfterFailure];
                    else
                    {
                        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                        list = await _imap.GetFoldersAsync(account.Id, cts.Token);
                    }
                    // The merge still matters here (it brings in the server's counts and hierarchy
                    // separator, and any folder that changed meanwhile), but what it says about the
                    // tree's shape is not asked: RemapLoadedState has already renamed the cached models
                    // in place, so the rename itself may not register as a change, and a rename always
                    // rebuilds (or defers a rebuild of) the tree below.
                    SetCachedFolders(account.Id, list);
                    ApplyFolderListing(account.Id, list, "folder-renamed");
                    // The cache's merged list: what follows works on the models the tree shares.
                    fresh = _cachedFolders[account.Id];
                }
                catch (Exception ex)
                {
                    // The list in hand has already been renamed in place (RemapLoadedState), so it is
                    // right; keep it, and it is what the next launch draws from. Only a real list,
                    // though: the one-folder stand-in for an account with nothing cached would replace
                    // the stored folder list with a single folder.
                    LogService.Log("RenameFolder: refresh after rename", ex);
                    if (hadCachedFolders) SetCachedFolders(account.Id, [.. accountFolders]);
                }

                // Decided now, not when the rename started: from the Rename Folder window the user can
                // open a picker or another dialog while the server works, and rebuilding the tree
                // inside that dialog's message loop is the re-entrancy crash in CLAUDE.md's Modal
                // Dialog Rules. The View commits a deferred rebuild when the dialog closes.
                // Where the View can say, its answer decides, so a picker closed while the server was
                // still working does not leave the tree waiting for some later dialog to close.
                if (IsModalDialogOpen?.Invoke() ?? insideModal)
                {
                    _folderTreeRebuildPending = true;
                    _pendingFolderRenames.Add(rename);
                }
                else
                {
                    RebuildFolderListFromCache();
                    FolderRenamed?.Invoke(rename);
                }
            }
            catch (Exception ex)
            {
                // Something unforeseen while catching up. The rename itself stands, so it is reported
                // as done, with what went wrong, rather than as a rename that failed.
                LogService.Log("RenameFolder: after the server renamed it", ex);
                problems.Add(Strings.MainVmParts_RenameProblemUnfinished);
            }

            var announcement = report.Summary();
            if (problems.Count > 0)
                announcement = (announcement.Length > 0 ? announcement + " " : string.Empty)
                               + StringsHelper.Format(Strings.MainVmParts_RenameButProblems, FolderRenameReferences.JoinWithAnd(problems));
            var message = StringsHelper.Format(Strings.MainVmParts_Renamed, oldDisplayName, name) + (announcement.Length > 0 ? " " + announcement : string.Empty);
            // Silent: focus landing on the renamed folder says its new name, and the caller says the
            // rest (the announcement) in its own window, which may not be this one.
            SetStatus(message, AnnouncementCategory.Silent);
            return new FolderRenameResult(true, message, announcement, rename, fresh);
        }
        finally
        {
            IsBusy = false;
            _folderRenameInProgress = false;
        }
    }

    /// <summary>
    /// Rewrites and saves the stored references: rules, saved views, config.ini and the account.
    /// Each store is saved on its own, so one that cannot be written does not stop the others, and
    /// is added to <paramref name="problems"/> by name.
    /// </summary>
    private FolderRenameReferences.Report UpdateFolderReferences(FolderRename rename, AccountModel account, List<string> problems)
    {
        List<MailRule>? rules;
        try { rules = _ruleService.LoadRules(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not read as none: saving an empty list would replace every rule (#700).
            LogService.Log("RenameFolder: rules could not be read", ex);
            rules = null;
            if (rename.NamesChange)
                problems.Add(Strings.MainVmParts_RenameProblemRulesUnread);
        }

        var views = _viewService.Load();
        var cfg = _configService.Load();
        var report = FolderRenameReferences.Apply(rename, rules, views, cfg, account);

        if (rules is not null && report.UpdatedRules.Count > 0)
        {
            try { _ruleService.SaveRules(rules); }
            catch (Exception ex)
            {
                LogService.Log("RenameFolder: rules could not be saved", ex);
                problems.Add(StringsHelper.Count(report.UpdatedRules.Count,
                    Strings.MainVmParts_RenameProblemRulesUnsaved_One, Strings.MainVmParts_RenameProblemRulesUnsaved_Other,
                    FolderRenameReferences.JoinWithAnd(report.UpdatedRules)));
                report.UpdatedRules.Clear();
            }
        }

        if (report.ViewsChanged)
        {
            try { _viewService.Save(views); }
            catch (Exception ex)
            {
                LogService.Log("RenameFolder: views could not be saved", ex);
                problems.Add(Strings.MainVmParts_RenameProblemViewsUnsaved);
                report.UpdatedViews.Clear();
            }
            // The views in memory are what the tree and the view commands use until the next load.
            FolderRenameReferences.Apply(rename, null, [.. SavedViews], new ConfigModel(), null);
        }

        if (report.ConfigChanged)
        {
            try { _configService.Save(cfg); }
            catch (Exception ex)
            {
                LogService.Log("RenameFolder: settings could not be saved", ex);
                problems.Add(Strings.MainVmParts_RenameProblemSettingsUnsaved);
                report.StartupFolderUpdated = false;
            }
        }

        if (report.AccountChanged)
        {
            try { _accountService.SaveAccounts([.. Accounts]); }
            catch (Exception ex)
            {
                LogService.Log("RenameFolder: accounts could not be saved", ex);
                problems.Add(Strings.MainVmParts_RenameProblemAccountUnsaved);
            }
        }

        return report;
    }

    /// <summary>
    /// Brings what is in memory up to date without waiting for a reload: the account's folder models
    /// (which the tree, the selection, any open picker and anything else holding one share), and the
    /// folder of every message held anywhere — the list, open tabs, the message clipboard, and the loaded
    /// bodies, which are matched to their messages by folder. Updating
    /// the shared objects is what keeps a Move or Delete on a message already in hand from going to
    /// the old name. Nothing here raises a change notification, so it is safe inside a modal picker.
    /// </summary>
    private void RemapLoadedState(FolderRename rename, IReadOnlyList<MailFolderModel> accountFolders)
    {
        void RemapFolder(MailFolderModel f)
        {
            if (f.AccountId != rename.AccountId) return;
            var isTheFolder = rename.IsTheFolder(f.FullName);
            if (rename.Map(f.FullName) is { } mapped) f.FullName = mapped;
            if (isTheFolder) f.DisplayName = rename.NewDisplayName;
        }

        foreach (var f in accountFolders) RemapFolder(f);
        if (SelectedFolder is { } open && !accountFolders.Contains(open)) RemapFolder(open);
        // A folder renamed to a special folder's word ("Archief" beside the account's Archive), or away
        // from it, changes which special folders may be worded.
        Helpers.FolderPaths.DecideSpecialNames(accountFolders);

        if (!rename.NamesChange) return;

        var held = _rawMessages
            .Concat(Messages)
            .Concat(OpenTabs.OfType<MessageTabViewModel>().Select(t => t.Summary))
            .Concat(OpenTabs.OfType<MessageTabViewModel>().Select(t => t.Detail).OfType<MailMessageDetail>())
            .Concat(MessageClipboard.Messages);
        if (SelectedMessage is { } selected) held = held.Append(selected);
        if (OpenMessage is { } reading) held = held.Append(reading);
        if (MessageDetail is { } body) held = held.Append(body);

        foreach (var m in held.Distinct(ReferenceEqualityComparer.Instance).Cast<MailMessageSummary>())
            if (m.AccountId == rename.AccountId && rename.Map(m.FolderName) is { } mapped)
                m.FolderName = mapped;

        LoadedMessagesRenamed?.Invoke(rename);
    }

    /// <summary>
    /// Raises <see cref="FolderRenamed"/> for renames made inside a picker that has now closed.
    /// Called from <see cref="CommitPendingFolderTreeRebuild"/>, after the tree has caught up.
    /// </summary>
    private void FlushPendingFolderRenames()
    {
        if (_pendingFolderRenames.Count == 0) return;
        var renames = _pendingFolderRenames.ToList();
        _pendingFolderRenames.Clear();
        foreach (var rename in renames) FolderRenamed?.Invoke(rename);
    }
}

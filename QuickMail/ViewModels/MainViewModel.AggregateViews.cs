using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Services;

namespace QuickMail.ViewModels;

/// <summary>
/// How All Mail, an account's own All Mail and a saved view take in what the server returned, and how
/// any view lets a message go (#1385).
///
/// <para>Two rules. A fetch only ever adds and updates rows: leaving a message out of a reply never
/// removes it. And a message leaves because its copy left its folder, which the sync learns from the
/// folder's full id listing and reports through <see cref="ISyncService.MessagesRemoved"/>;
/// <see cref="OnMessagesRemoved"/> is then the one place that decides whether the message is gone or is
/// still in the view as another copy.</para>
/// </summary>
public partial class MainViewModel
{
    // ── Taking in a fetch ────────────────────────────────────────────────────────

    /// <summary>What the server returned for a view made of several folders.</summary>
    private sealed class AggregateFetch
    {
        public List<MailMessageSummary> Messages { get; } = [];
        public HashSet<(Guid AccountId, string FolderName)> Answered { get; } = [];
        public HashSet<(Guid AccountId, string FolderName)> Failed { get; } = [];

        public static AggregateFetch Combine(IEnumerable<AggregateFetch> parts)
        {
            var all = new AggregateFetch();
            foreach (var part in parts)
            {
                all.Messages.AddRange(part.Messages);
                all.Answered.UnionWith(part.Answered);
                all.Failed.UnionWith(part.Failed);
            }
            return all;
        }
    }

    /// <summary>
    /// Adds what the server returned to the rows already loaded, and brings the ones it returned again up
    /// to date. Every new row joins <see cref="_rawMessages"/>, shown or not: a search, filter or sort
    /// rebuilds the list from there, and a live arrival is checked against it.
    /// </summary>
    private void MergeFetched(AggregateFetch fetched)
    {
        if (fetched.Messages.Count == 0) return;

        // These rows do not pass through SetMessages, so their folder label and watch mark are set here.
        ApplyFolderDisplayNames(fetched.Messages);
        StampWatchedFlags(fetched.Messages);

        // By the message, not the copy: a Gmail message's Inbox and All Mail copies are one row (#220).
        var rows = new Dictionary<string, MailMessageSummary>(_rawMessages.Count, StringComparer.Ordinal);
        foreach (var row in _rawMessages) rows.TryAdd(MessageDeduplicator.CollapseKeyFor(row), row);

        var arrivals = new List<MailMessageSummary>();
        var changed  = new List<MailMessageSummary>();
        foreach (var msg in fetched.Messages.OrderByDescending(m => m.Date))
        {
            if (IsBeingRemoved(msg)) continue;
            var key = MessageDeduplicator.CollapseKeyFor(msg);
            if (rows.TryGetValue(key, out var row))
            {
                var wasShown = ShouldShowInList(row);
                ReconcileMessageState(row, msg);
                if (ShouldShowInList(row) != wasShown) changed.Add(row);
                continue;
            }
            _rawMessages.Add(msg);
            rows[key] = msg;
            if (ShouldShowInList(msg)) arrivals.Add(msg);
        }
        ApplyArrivalsAndStateChanges(arrivals, changed);
    }

    /// <summary>The rows loaded as a fetch begins, and whether they are this view's own.</summary>
    private (HashSet<MailMessageSummary> Rows, bool IsReload) RowsBeforeFetch() =>
        (new HashSet<MailMessageSummary>(_rawMessages, ReferenceEqualityComparer.Instance), IsReloadOfShownFolder());

    /// <summary>
    /// Online mode, which has no cache to compare with: the view becomes what the server listed, plus what
    /// that listing cannot speak for. Those are rows that arrived while it was being fetched, and, on a
    /// reload, the rows of a folder that did not answer or of an account that could not be asked.
    /// </summary>
    private void ShowServerListing(AggregateFetch fetched, HashSet<MailMessageSummary> shownBefore, bool isReload)
    {
        var listed = fetched.Messages.Select(MessageDeduplicator.PerFolderKeyFor).ToHashSet(StringComparer.Ordinal);
        var asked = fetched.Answered.Concat(fetched.Failed).Select(f => f.AccountId).ToHashSet();
        var disconnected = Accounts.Select(a => a.Id).Where(id => !asked.Contains(id)).ToHashSet();
        var kept = _rawMessages.Where(m =>
            (!shownBefore.Contains(m)
                || (isReload && (disconnected.Contains(m.AccountId) || fetched.Failed.Contains((m.AccountId, m.FolderName)))))
            && !listed.Contains(MessageDeduplicator.PerFolderKeyFor(m)));
        SetMessages(fetched.Messages.Concat(kept).OrderByDescending(m => m.Date).ToList());
    }

    // ── Letting messages go ──────────────────────────────────────────────────────

    /// <summary>What the user is taking out, shared with the sync so that neither puts it back.</summary>
    private readonly RemovalGate _removals;

    /// <summary>
    /// The gate every row passes on its way into the list. Where one row stands for all of a message's
    /// copies, deleting it hides the others too. A list of one kind of folder (All Sent, say) shows the
    /// copies in those folders, so there only the copy itself counts.
    /// </summary>
    private bool IsBeingRemoved(MailMessageSummary m) => _removals.Hides(m, ShowsMessagesNotCopies, IsInTrash);

    private bool ShowsMessagesNotCopies =>
        SelectedFolder is { } shown && IsVirtualFolder(shown) && !IsFolderScopedAggregate(shown.FullName);

    private bool IsInTrash(MailMessageSummary m) => ResolveFolderKind(m) == SpecialFolderKind.Trash;

    /// <summary>The server has taken these out. A row that got back meanwhile, by a reload or by going away
    /// and coming back, goes with them.</summary>
    private void RemovalDone(RemovalGate.Removal removal, IReadOnlyCollection<MailMessageSummary> done)
    {
        removal.Done(done);
        DropRowsTakenBy(removal);
    }

    private void DropRowsTakenBy(RemovalGate.Removal removal)
    {
        var byMessage = ShowsMessagesNotCopies;
        // Messages too: deleting from a message window takes the window's own object, not the list's row.
        var rows = _rawMessages.Concat(Messages).Where(m => removal.Took(m, byMessage, IsInTrash))
            .Distinct(ReferenceEqualityComparer.Instance).Cast<MailMessageSummary>().ToList();
        if (rows.Count == 0) return;
        TakeOut(rows);
        RebuildActiveGroupView();
    }

    /// <summary>
    /// In Gmail a message is one message with labels: putting it in Trash takes it out of every other
    /// folder. The cache still has a copy for each, which would stand in for the one deleted until each
    /// folder was next checked.
    /// </summary>
    private async Task ForgetGmailCopiesAsync(Guid accountId, IReadOnlyCollection<MailMessageSummary> trashed)
    {
        var account = Accounts.FirstOrDefault(a => a.Id == accountId);
        if (account is not { BackendKind: BackendKind.ImapSmtp }
            || !string.Equals(account.ImapHost, "imap.gmail.com", StringComparison.OrdinalIgnoreCase)) return;
        var ids = trashed.Select(m => m.InternetMessageId).Where(id => id.Length > 0).ToHashSet(StringComparer.Ordinal);
        var copies = await _localStore.LoadCopiesAsync(accountId, ids);
        foreach (var folder in copies.Where(c => !IsInTrash(c)).GroupBy(c => c.FolderName))
            await _localStore.DeleteSummariesAsync(accountId, folder.Key, folder.Select(c => c.MessageId).ToList());
    }

    // While a check of several folders runs, each folder's removals leave the status to the check, which
    // says it once at the end in the view's own words.
    private int _removalChecksRunning;

    /// <summary>How long a check of a folder's id list is good for when a view is merely opened.</summary>
    private static readonly TimeSpan FolderCheckKeepsFor = TimeSpan.FromMinutes(1);

    /// <summary>True while a refresh the user asked for loads its view.</summary>
    private bool _userAskedToRefresh;

    private bool _rowsLeftDuringCheck;

    /// <summary>
    /// After a view of several folders has loaded, compares each folder that answered with the server's
    /// full id list, so mail deleted or moved by another client leaves (the check opening a folder makes,
    /// #366). New mail does not wait for it. It runs on the load's token: navigating away stops it.
    /// </summary>
    private async Task RemoveDeletedElsewhereAsync(
        AggregateFetch fetched, Func<int, string> describe,
        int loadVersion, MailFolderModel? expectedFolder, CancellationToken ct)
    {
        // Accounts is UI-thread-owned, so resolve before the first await.
        // Opening the view again moments later asks for nothing new. A refresh the user asked for does.
        var perAccount = fetched.Answered
            .Where(f => _userAskedToRefresh || !_syncService.WasReconciledWithin(f.AccountId, f.FolderName, FolderCheckKeepsFor))
            .GroupBy(f => f.AccountId)
            .Where(g => _imap.ListingIsAuthoritativeForDeletions(g.Key))
            .Select(g => (Account: Accounts.FirstOrDefault(a => a.Id == g.Key), Folders: g.Select(f => f.FolderName).ToList()))
            .Where(g => g.Account != null)
            .ToList();
        if (perAccount.Count == 0) return;

        _rowsLeftDuringCheck = false;   // any left by a check of an earlier view were that view's
        _removalChecksRunning++;
        try
        {
            // The sync posts its removals here before its task ends, so they have run once this resumes.
            await Task.WhenAll(perAccount.Select(g => ReconcileFoldersAsync(g.Account!, g.Folders, ct)));
            await _lettingGo;
        }
        catch (OperationCanceledException) { return; }
        finally { _removalChecksRunning--; }

        if (!_rowsLeftDuringCheck || !IsCurrentFolderLoad(loadVersion, expectedFolder)) return;
        _rowsLeftDuringCheck = false;
        StatusText = describe(Messages.Count);
    }

    private async Task ReconcileFoldersAsync(AccountModel account, List<string> folderNames, CancellationToken ct)
    {
        foreach (var name in folderNames)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var folder = new MailFolderModel { AccountId = account.Id, FullName = name, DisplayName = name };
                await _syncService.ReconcileFolderAsync(account, folder, ct);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                // A listing that failed says nothing about the folder's mail, so its rows stay.
                LogService.Log($"Reconcile after view load {account.AccountLabel}/{name}", ex);
            }
            // Paced as the periodic sweep is: Graph answers a burst of listings with 503.
            if (account.BackendKind == BackendKind.MicrosoftGraph)
                await Task.Delay(TimeSpan.FromMilliseconds(250), ct);
        }
    }

    /// <summary>Removals still being worked through; complete when none are.</summary>
    private Task _lettingGo = Task.CompletedTask;

    // CA1859: the parameter type is fixed by the MessagesRemoved delegate.
#pragma warning disable CA1859
    private void OnMessagesRemoved(IReadOnlyList<MailMessageSummary> removed)
#pragma warning restore CA1859
    {
        var letGo = LetGoAsync(removed);
        letGo.LogFaults("messages removed");
        _lettingGo = _lettingGo.IsCompleted ? letGo : Task.WhenAll(_lettingGo, letGo);
    }

    /// <summary>
    /// These copies have left their folders. A row standing for one goes too, unless the view also lists
    /// another copy of the message that is still there, as when Gmail mail is archived elsewhere: out of
    /// the Inbox, still in All Mail. The row then becomes that copy, and keeps its place, the selection
    /// and the open message.
    /// </summary>
    private async Task LetGoAsync(IReadOnlyList<MailMessageSummary> removed)
    {
        var removedIds  = removed.Select(m => m.MessageId).ToHashSet(StringComparer.Ordinal);
        var removedKeys = removed.Select(MessageDeduplicator.PerFolderKeyFor).ToHashSet(StringComparer.Ordinal);
        // The id first: building a key for every row of a large mailbox is what would hold the UI thread.
        List<MailMessageSummary> Held() => _rawMessages.Concat(Messages)
            .Where(m => removedIds.Contains(m.MessageId) && removedKeys.Contains(MessageDeduplicator.PerFolderKeyFor(m)))
            .Distinct(ReferenceEqualityComparer.Instance).Cast<MailMessageSummary>().ToList();

        var held = Held();
        var copies = new Dictionary<string, MailMessageSummary>(StringComparer.Ordinal);
        if (!OnlineMode && SelectedFolder is { } shown && IsVirtualFolder(shown) && CopiesListedIn(shown) is { } isListed)
        {
            foreach (var account in held.Where(m => m.InternetMessageId.Length > 0).GroupBy(m => m.AccountId))
            {
                var found = await _localStore.LoadCopiesAsync(account.Key, account.Select(m => m.InternetMessageId).ToHashSet());
                var usable = found.Where(c =>
                    MessageDeduplicator.PerFolderKeyFor(c) is var key
                    && !removedKeys.Contains(key) && !_removals.IsLeaving(c) && !IsBeingRemoved(c) && isListed(c));
                foreach (var copy in MessageDeduplicator.CollapseForAggregate(usable, ResolveFolderKind))
                    copies[MessageDeduplicator.CollapseKeyFor(copy)] = copy;
            }
            if (copies.Count > 0) await ResolveFlagNamesAsync([.. copies.Values]);

            // The user may have deleted one, or gone to another view, during the waits.
            held = Held();
            if (!ReferenceEquals(shown, SelectedFolder)) copies.Clear();
            // A list that does not collapse copies may already have a row for the other one.
            else if (copies.Count > 0)
            {
                var messageIds = copies.Values.Select(c => c.InternetMessageId).ToHashSet(StringComparer.Ordinal);
                foreach (var row in _rawMessages.Where(m => messageIds.Contains(m.InternetMessageId)
                    && !removedKeys.Contains(MessageDeduplicator.PerFolderKeyFor(m))))
                    copies.Remove(MessageDeduplicator.CollapseKeyFor(row));
            }
        }

        var gone    = new List<MailMessageSummary>();
        var swapped = new List<MailMessageSummary>();
        foreach (var row in held)
        {
            if (copies.Remove(MessageDeduplicator.CollapseKeyFor(row), out var copy))
            {
                BecomeCopy(row, copy);
                swapped.Add(row);
            }
            else gone.Add(row);
        }

        if (swapped.Count > 0)
        {
            ApplyFolderDisplayNames(swapped);
            StampWatchedFlags(swapped);
            ApplyArrivalsAndStateChanges([], swapped);
        }

        UpdateAccountCountsAfterRemoval(gone);
        var left = TakeOut(gone);

        SettleOpenMessage(removedKeys);

        if (_removalChecksRunning > 0) _rowsLeftDuringCheck |= left > 0;
        else if (left > 0) StatusText = $"{Messages.Count} messages";

        if (held.Count > 0) RebuildActiveGroupView();
    }

    /// <summary>Takes rows whose messages are gone out of the list, landing the user first and closing the
    /// open message if it is one of them. Returns how many of them were showing.</summary>
    private int TakeOut(List<MailMessageSummary> gone)
    {
        if (gone.Count == 0) return 0;
        var goneSet = new HashSet<MailMessageSummary>(gone, ReferenceEqualityComparer.Instance);
        _rawMessages.RemoveAll(goneSet.Contains);
        var leaving = Messages.Where(goneSet.Contains).ToList();
        LandBeforeBackgroundRemoval(leaving, closeOpenMessage: true);
        // Few at a time, so the focused row stays; many as one replacement.
        if (leaving.Count <= MaxInPlaceListEdits)
            foreach (var row in leaving) Messages.Remove(row);
        else
            ReplaceMessagesKeepingPosition(new BatchObservableCollection<MailMessageSummary>(
                Messages.Where(m => !goneSet.Contains(m))));
        return leaving.Count;
    }

    /// <summary>
    /// Which copies the shown view lists, or null when it lists none. Only where a copy is counts: its
    /// message already belongs, and a search that matched the body, or a flag only the old copy carried,
    /// cannot be judged from the new copy's row. One in Trash or Junk is a deleted message, not another
    /// place it lives, unless the view was made to list that folder.
    /// </summary>
    private Func<MailMessageSummary, bool>? CopiesListedIn(MailFolderModel shown)
    {
        if (TryGetViewIdFromSentinel(shown.FullName, out var viewId) || TryGetViewAllIdFromSentinel(shown.FullName, out viewId))
        {
            if (SavedViews.FirstOrDefault(v => v.Id == viewId) is not { } view) return null;
            return c => view.Folders.Any(f =>
                f.AccountId == c.AccountId
                && string.Equals(f.FolderFullName, c.FolderName, StringComparison.OrdinalIgnoreCase));
        }
        if (IsFolderScopedAggregate(shown.FullName)) return ArrivalFilter(shown);

        Func<MailMessageSummary, bool> inScope = c => !IsSharedAccountId(c.AccountId);
        if (TryGetAccountIdFromSentinel(shown.FullName, out var accountId))
            inScope = c => c.AccountId == accountId;
        else if (TryGetSearchResultsFromSentinel(shown.FullName, out var text, out var chosen))
        {
            var (query, accounts) = ResolveSearchAccounts(text, chosen);
            inScope = c => accounts.Contains(c.AccountId)
                && (query.Folders.Count == 0 || query.Folders.Any(n =>
                    SearchFolderNameFor(c).Contains(n, StringComparison.OrdinalIgnoreCase)));
        }
        return c => inScope(c) && ResolveFolderKind(c) is not (SpecialFolderKind.Trash or SpecialFolderKind.Junk);
    }

    /// <summary>
    /// The open message's copy is gone and it had no row to go with: a reload read the cache between the
    /// copy leaving it and this being told, and has already dropped the row or given it another copy.
    /// </summary>
    private void SettleOpenMessage(HashSet<string> removedKeys)
    {
        if (!IsMessageOpen || MessageDetail is not { } open) return;
        var openKey = MessageDeduplicator.PerFolderKeyFor(open);
        if (!removedKeys.Contains(openKey)) return;

        var collapseKey = MessageDeduplicator.CollapseKeyFor(open);
        if (IsVirtualFolder(SelectedFolder)
            && _rawMessages.FirstOrDefault(m => MessageDeduplicator.CollapseKeyFor(m) == collapseKey) is { } copy)
        {
            PointAt(openKey, copy);
            return;
        }

        // Asked before closing, as LandBeforeBackgroundRemoval does.
        var focusIsHere = MessageListHasFocusQuery?.Invoke() == true || ReadingPaneHasFocusQuery?.Invoke() == true;
        MessageDetail = null;
        IsMessageOpen = false;
        SelectedMessage ??= Messages.MinBy(m => (m.Date - open.Date).Duration());
        if (focusIsHere && ViewMode == ViewMode.Messages) MessageListFocusNowRequested?.Invoke();
    }

    /// <summary>Points a row at another copy of its message, along with everything else holding the old one.</summary>
    private void BecomeCopy(MailMessageSummary row, MailMessageSummary copy)
    {
        PointAt(MessageDeduplicator.PerFolderKeyFor(row), copy);
        // The row has what the user, or the last check, did to the message. The other copy was cached
        // whenever its folder was last read, and may be from before that.
        copy.IsRead          = row.IsRead;
        copy.IsReplied       = row.IsReplied;
        copy.IsForwarded     = row.IsForwarded;
        copy.IsServerFlagged = row.IsServerFlagged;
        copy.FlagId          = row.FlagId;
        copy.FlagName        = row.FlagName;
        copy.FlagColorHex    = row.FlagColorHex;
        copy.Preview = _showPreview ? TruncatePreview(copy.Preview, _previewLines) : string.Empty;
        row.CopyLoadedStateFrom(copy);
    }

    /// <summary>
    /// The open message, message tabs and the message clipboard hold their own objects. Any for
    /// <paramref name="oldKey"/> now name <paramref name="copy"/>, so that Delete, Archive, Paste and an
    /// attachment download go to the copy that exists. Message windows are told through
    /// <see cref="MessageCopyChanged"/>, as they are of a renamed folder.
    /// </summary>
    private void PointAt(string oldKey, MailMessageSummary copy)
    {
        var holders = OpenTabs.OfType<MessageTabViewModel>().Select(t => t.Summary)
            .Concat(MessageClipboard.Messages);
        if (MessageDetail is { } open) holders = holders.Append(open);
        foreach (var held in holders.Where(m => MessageDeduplicator.PerFolderKeyFor(m) == oldKey).ToList())
        {
            held.MessageId  = copy.MessageId;
            held.FolderName = copy.FolderName;
        }
        MessageCopyChanged?.Invoke(oldKey, copy);
    }

    /// <summary>A message now stands for another copy: the key it had (<see
    /// cref="MessageDeduplicator.PerFolderKeyFor"/>), and the copy.</summary>
    public event Action<string, MailMessageSummary>? MessageCopyChanged;

    /// <summary>
    /// Adds what the live sync cached for a saved view while its folders were being fetched, one after
    /// another. Such a view takes no live arrivals, so a message cached once its folder had answered was in
    /// nothing the view read (#1309).
    /// </summary>
    private async Task<AggregateFetch> CachedSinceAsync(SavedView view, HashSet<string> seen)
    {
        var late = new AggregateFetch();
        foreach (var vf in view.Folders)
        {
            if (vf.FolderFullName.StartsWith('\x00')) continue;
            // Off the UI thread: the ids of a large folder take a moment, and there is rarely anything new.
            var rows = await Task.Run(async () =>
            {
                bool IsNew(string id) => !seen.Contains(MessageDeduplicator.PerFolderKeyFor(
                    new MailMessageSummary { MessageId = id, AccountId = vf.AccountId, FolderName = vf.FolderFullName }));
                var ids = await _localStore.GetAllMessageIdsAsync(vf.AccountId, vf.FolderFullName);
                if (!ids.Any(IsNew)) return [];
                var all = await _localStore.LoadFolderSummariesAsync(vf.AccountId, vf.FolderFullName);
                return all.Where(m => IsNew(m.MessageId)).ToList();
            });
            foreach (var m in rows) m.FolderDisplayName = vf.FolderDisplayName;
            late.Messages.AddRange(rows);
        }
        await ResolveFlagNamesAsync(late.Messages);
        return late;
    }
}

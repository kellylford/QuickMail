using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Services;

namespace QuickMail.ViewModels;

/// <summary>
/// The one owner of an account's connection state (#1137).
///
/// "Connected" used to live in four places kept in step by hand at about ten call sites: the
/// connected set (<see cref="_connectedAccountIds"/>), the row's <see cref="AccountModel.IsConnected"/>,
/// the connectivity service's per-account verdict, and the <see cref="ConnectionTruthProbe"/>. Each
/// site updated a different subset, and five separate fixes (#126, #312/#402, #657, #516, #1136)
/// each patched one of them. Now:
/// <list type="bullet">
/// <item>The connected set is the truth. Every reader asks it (<see cref="IsAccountReady"/>).</item>
/// <item>The row's <see cref="AccountModel.IsConnected"/> mirrors the set and is written only here.
/// It cannot derive from the set itself: <see cref="AccountModel"/> is the serialized account,
/// rebuilt from disk on every reload, and knows nothing of the view model.</item>
/// <item>The connectivity service is told only what a call that reached the server says
/// (<see cref="ServerEvidence"/>). Whether a call reached the server has one answer, the backend's
/// <see cref="IMailService.CallReachesServer"/>: a folder list from the local store (POP3) never
/// did, and neither did anything in <c>--online</c> POP3 or an opened message file.</item>
/// <item>The truth probe is told whenever the row ends up disconnected, and when it connects.</item>
/// </list>
/// Every method resolves the account by id in the live <see cref="Accounts"/> list, so a result that
/// arrives after an await for an account deleted (or a list reloaded) meanwhile updates nothing and
/// gives the connectivity service no ghost entry. All of it runs on the UI thread.
///
/// <para>The background passes in <see cref="SyncService"/> (attachment flags, offline bodies, sender
/// addresses) still report unreachable straight to the connectivity service. They only ever report
/// a transport failure, and the verdict comes back here through <c>OnAccountOnlineChanged</c>.</para>
/// </summary>
public partial class MainViewModel
{
    /// <summary>What an outcome says about the account's server, for the connectivity service.</summary>
    internal enum ServerEvidence
    {
        /// <summary>Nothing: the outcome did not involve the server, or the service is where it came from.</summary>
        None,
        /// <summary>The server answered (even to refuse).</summary>
        Reachable,
        /// <summary>The server could not be reached.</summary>
        Unreachable,
    }

    /// <summary>
    /// The account is connected: it joins the connected set, its row says so, and the truth probe stops
    /// verifying it. Quiet when it was already connected — nothing is raised that was not already true.
    /// </summary>
    /// <param name="folders">The folder list just fetched, for the row's unread total; null takes the cached list.</param>
    internal void MarkAccountConnected(Guid accountId, IReadOnlyList<MailFolderModel>? folders, ServerEvidence evidence, string source)
    {
        Debug.Assert(_ui.CheckAccess(), "Connection state is UI-thread-owned.");
        var account = Accounts.FirstOrDefault(a => a.Id == accountId);
        if (account == null) return;   // deleted, or not in this list: nothing to show, nothing to report

        var rowWas = account.IsConnected;
        var joined = _connectedAccountIds.Add(accountId);

        if (!rowWas)
        {
            ConnectionJournal.Record(
                ConnectionEventKind.Status, account.AccountLabel, account.ImapHost,
                "ui-shows-connected", $"source={source}");
        }
        _truthProbe?.NoteConnected(accountId, source);
        _lastConnectFailure.TryRemove(accountId, out _);
        if (evidence == ServerEvidence.Reachable)
            _connectivity?.NoteAccountReachable(accountId, source);

        account.IsConnected = true;
        // Exclude Gmail's virtual folders (All Mail / Important / Starred): their counts overlap the
        // Inbox and labels, so summing them double-counts and inflates the account total (#227).
        // A disconnected row shows no count (it is zeroed then), so one coming back takes it again.
        var counted = folders ?? (_cachedFolders.TryGetValue(accountId, out var cached) ? cached : null);
        if (counted != null)
            account.TotalUnread = counted.Where(f => !f.SuppressUnreadCount).Sum(f => f.UnreadCount);

        // A shared mailbox's queued mail goes out now (#614). One disconnected for want of a sign-in
        // (its parent signed out) comes back without the network ever having gone, so the Outbox's
        // own network-returned drain never runs for it. A drain of EVERY account, not just this
        // one: only one drain runs at a time and any other that arrives meanwhile — the startup
        // drain, the network-returned one — is skipped, which loses nothing only if the drain that
        // is running covers all accounts. Shared mailboxes only, so ordinary connects add no drains.
        if (!rowWas && account.IsShared)
            _outbox?.FlushAsync().LogFaults($"Outbox drain after {account.AccountLabel} connected");

        if (joined) UpdateConnectionStatusText();
    }

    /// <summary>
    /// The account is not connected: it leaves the connected set (so sweeps, watchers and All Mail
    /// stop being aimed at it, and the reconnect passes pick it up), its row says so, and the truth
    /// probe verifies it.
    /// </summary>
    internal void MarkAccountDisconnected(Guid accountId, ServerEvidence evidence, string source)
    {
        Debug.Assert(_ui.CheckAccess(), "Connection state is UI-thread-owned.");
        var account = Accounts.FirstOrDefault(a => a.Id == accountId);
        if (account == null) return;

        var rowWas = account.IsConnected;
        var left = _connectedAccountIds.Remove(accountId);

        if (rowWas)
        {
            account.IsConnected = false;
            // A disconnected row shows no count (AccountModel.StatusLabel), and RefreshFolderCountDisplays
            // leaves it alone while disconnected, so it is zeroed once, here, on the change.
            account.TotalUnread = 0;
            ConnectionJournal.Record(
                ConnectionEventKind.Status, account.AccountLabel, account.ImapHost,
                "ui-shows-disconnected",
                $"source={source} — the account list now shows this account as disconnected");
        }
        // Every time the row ends up disconnected: the probe journals a repeat and restarts a
        // verification loop that had stopped (ConnectionTruthProbe.NoteDisconnected).
        _truthProbe?.NoteDisconnected(accountId, source);

        switch (evidence)
        {
            case ServerEvidence.Unreachable: _connectivity?.NoteAccountUnreachable(accountId, source); break;
            case ServerEvidence.Reachable:   _connectivity?.NoteAccountReachable(accountId, source);   break;
            default: break;
        }

        if (left) UpdateConnectionStatusText();
    }

    /// <summary>
    /// The account is gone. It leaves the connected set and the connectivity service forgets it, so it
    /// can neither hold the app "Offline" nor come back as a ghost.
    /// </summary>
    internal void ForgetAccountConnection(Guid accountId)
    {
        Debug.Assert(_ui.CheckAccess(), "Connection state is UI-thread-owned.");
        var left = _connectedAccountIds.Remove(accountId);
        _lastConnectFailure.TryRemove(accountId, out _);
        _connectivity?.Forget(accountId);
        // A removed account that was showing disconnected is never marked connected again, so its
        // verification loop would otherwise go on probing a mailbox the user has removed.
        _truthProbe?.RetainOnly(Accounts.Select(a => a.Id));
        if (left) UpdateConnectionStatusText();
    }

    /// <summary>
    /// The account's server settings changed (Manage Accounts): the connections it has are for the old
    /// server. Out of the connected set, it is in AccountsNeedingConnect, so the reconnect pass that
    /// follows connects it again. The connectivity service keeps its verdict until that connect gives
    /// it a real one: forgetting it here could say "Back online." for an account that is still down,
    /// or start an offline countdown for one that is up.
    /// </summary>
    private void ResetAccountConnection(Guid accountId, string source)
    {
        Debug.Assert(_ui.CheckAccess(), "Connection state is UI-thread-owned.");
        var left = _connectedAccountIds.Remove(accountId);
        _lastConnectFailure.TryRemove(accountId, out _);
        var account = Accounts.FirstOrDefault(a => a.Id == accountId);
        if (account is { IsConnected: true })
        {
            account.IsConnected = false;
            account.TotalUnread = 0;
        }
        _truthProbe?.NoteDisconnected(accountId, source);
        if (left) UpdateConnectionStatusText();
    }

    /// <summary>
    /// Applies the outcome of a connect (ConnectAsync and then a folder listing): folders mean the
    /// server answered and the account is connected; null means it is not, and what the failed
    /// connect recorded says what that tells the connectivity service (#637): a server that refused
    /// is reachable, one that could not be reached is not, and a connect never attempted (no stored
    /// password, a sign-in the user has to do) says nothing. A POP3 connect opens a real session
    /// (Pop3MailService.ConnectAsync), so this holds for every backend.
    /// </summary>
    internal void ApplyConnectResult(Guid accountId, IReadOnlyList<MailFolderModel>? folders, string source)
    {
        if (folders != null)
        {
            MarkAccountConnected(accountId, folders, ServerEvidence.Reachable, source);
            return;
        }
        MarkAccountDisconnected(accountId, EvidenceFromConnectFailure(accountId), source);
    }

    /// <summary>
    /// Applies a folder listing that was not part of a connect (Refresh, Send and Receive, after a
    /// folder was created, renamed or deleted). From a server it is proof the account is connected;
    /// from the local store (POP3) it is proof of nothing, and the account's state is left alone. A
    /// POP3 account's server is heard from when it connects and when its Inbox is collected: opening
    /// the Inbox, Send and Receive, and the periodic check (which also retries its connect).
    /// </summary>
    internal void ApplyFolderListing(Guid accountId, IReadOnlyList<MailFolderModel> folders, string source)
    {
        if (!_imap.CallReachesServer(accountId, null)) return;
        MarkAccountConnected(accountId, folders, ServerEvidence.Reachable, source);
    }

    /// <summary>
    /// What a POP3 collection (an Inbox fetch from a store-backed account: Send and Receive, the
    /// periodic check) says about the account. Its server answered, or could not be reached. A
    /// timeout says neither (slow, not necessarily gone; a large first collection can run past it).
    /// For any other account the folder listing and the connect decide, and this does nothing.
    /// </summary>
    private void ApplyCollectOutcome(Guid accountId, string inboxFullName, bool reached, Exception? error, string source)
    {
        if (!_imap.FoldersLiveInLocalStore(accountId)) return;
        if (!_imap.CallReachesServer(accountId, inboxFullName)) return;
        if (reached)
            MarkAccountConnected(accountId, null, ServerEvidence.Reachable, source);
        else if (error is not null and not OperationCanceledException
                 && ConnectionFailure.IsConnectionFailure(error, CancellationToken.None))
            MarkAccountDisconnected(accountId, ServerEvidence.Unreachable, source);
    }

    /// <summary>
    /// What a failed connect said about the server, consuming what <see cref="ConnectOneAccountAsync"/>
    /// recorded. Callers that record nothing (the new-mail watcher, a failed fetch) are transport
    /// failures by construction.
    /// </summary>
    private ServerEvidence EvidenceFromConnectFailure(Guid accountId)
    {
        if (!_lastConnectFailure.TryRemove(accountId, out var kind))
            kind = ConnectFailureKind.Transport;
        return kind switch
        {
            ConnectFailureKind.Transport     => ServerEvidence.Unreachable,
            ConnectFailureKind.ServerRefused => ServerEvidence.Reachable,
            _                                => ServerEvidence.None,
        };
    }

    /// <summary>Reports a fetch that succeeded, when it really reached the server.</summary>
    private void NoteFetchReachable(Guid accountId, string? folderFullName, string source)
    {
        if (_imap.CallReachesServer(accountId, folderFullName))
            _connectivity?.NoteAccountReachable(accountId, source);
    }

    /// <summary>Reports a fetch that failed, when it really involved the server.</summary>
    private void NoteFetchOutcome(Guid accountId, string? folderFullName, Exception ex, string source, CancellationToken ct = default)
    {
        if (_imap.CallReachesServer(accountId, folderFullName))
            _connectivity?.NoteOperationOutcome(accountId, ex, source, ct);
    }

    /// <summary>Reports a fetch that could not reach the server, when it really involved the server.</summary>
    private void NoteFetchUnreachable(Guid accountId, string? folderFullName, string source)
    {
        if (_imap.CallReachesServer(accountId, folderFullName))
            _connectivity?.NoteAccountUnreachable(accountId, source);
    }

    /// <summary>
    /// The store-backed (POP3) accounts that are not connected: never signed in this session, or
    /// dropped since. Nothing else retries them while other accounts keep the app online — they have
    /// no new-mail watcher, and the offline retry loop runs only while the whole app is offline — so
    /// Send and Receive and the periodic check try them, as other mail programs try every account.
    /// UI thread.
    /// </summary>
    private List<AccountModel> DisconnectedStoreAccounts() =>
        Accounts.Where(a => !a.IsShared
                            && _imap.FoldersLiveInLocalStore(a.Id)
                            && !_connectedAccountIds.Contains(a.Id)
                            && !_reconnecting.Contains(a.Id))
                .ToList();

    /// <summary>
    /// Connects each account once (no retries), off the UI thread, applying each result on it as it
    /// lands. Returns how many connected. Used by Send and Receive and the periodic check for the
    /// accounts <see cref="DisconnectedStoreAccounts"/> names.
    /// </summary>
    private async Task<int> ConnectAccountsOnceAsync(IReadOnlyList<AccountModel> accounts, string source)
    {
        var connected = 0;
        foreach (var account in accounts)
        {
            var result = await Task.Run(() => ConnectOneAccountAsync(account, maxAttempts: 1)).ConfigureAwait(false);
            _ui.Invoke(() =>
            {
                // Removed, or the list reloaded without it, while connecting: neither show nor cache it.
                if (!Accounts.Any(a => a.Id == result.Id)) return;
                ApplyConnectResult(result.Id, result.Folders, source);
                if (result.Folders == null) return;
                connected++;
                if (SetCachedFolders(result.Id, result.Folders)) RebuildFolderListFromCache();
            });
        }
        if (connected > 0) _ui.Invoke(WireUpWatchers);
        return connected;
    }

    /// <summary>
    /// The periodic check's retry (StartFallbackSyncAsync, once per interval): connects each POP3
    /// account that is not connected, once. Skipped while the app is known offline, where the offline
    /// retry loop reconnects every account on its own backoff. Callable from any thread.
    /// </summary>
    internal async Task<int> RetryDisconnectedStoreAccountsAsync()
    {
        if (IsKnownOffline) return 0;
        List<AccountModel> retry = [];
        _ui.Invoke(() => retry = DisconnectedStoreAccounts());
        return retry.Count == 0 ? 0 : await ConnectAccountsOnceAsync(retry, "periodic-check-connect").ConfigureAwait(false);
    }

    /// <summary>
    /// Brings the rows of a freshly loaded account list into line with the connected set, after
    /// <see cref="LoadAccountList"/> replaced every <see cref="AccountModel"/>. An account whose server
    /// settings changed is reset (<see cref="ResetAccountConnection"/>); accounts no longer listed are
    /// forgotten.
    /// </summary>
    private void ReconcileConnectionStateAfterReload(
        IReadOnlyDictionary<Guid, AccountModel> previous, IReadOnlyList<AccountModel> accounts, ISet<Guid> reconfigured)
    {
        var listed = accounts.Select(a => a.Id).ToHashSet();
        foreach (var id in previous.Keys.Where(id => !listed.Contains(id)).ToList())
            ForgetAccountConnection(id);
        // Anything left in the set that is not listed (never expected) goes too, so the set only
        // ever names accounts the list shows.
        foreach (var id in _connectedAccountIds.Where(id => !listed.Contains(id)).ToList())
            ForgetAccountConnection(id);

        foreach (var account in accounts)
            account.IsConnected = _connectedAccountIds.Contains(account.Id);
        foreach (var id in reconfigured)
            ResetAccountConnection(id, "account-reconfigured");
    }
}

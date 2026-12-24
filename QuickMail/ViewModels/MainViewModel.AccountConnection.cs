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
        _certificateExplained.Remove(accountId);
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
    internal void MarkAccountDisconnected(Guid accountId, ServerEvidence evidence, string source, Exception? cause = null)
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
            case ServerEvidence.Unreachable: _connectivity?.NoteAccountUnreachable(accountId, source, cause); break;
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
        _certificateExplained.Remove(accountId);
        _storeConnectRefused.Remove(accountId);
        _lastConnectError.TryRemove(accountId, out _);
        BumpConnectGeneration(accountId);   // a connect still running for it is discarded when it lands
        // Drop the backend's registration and connections: a POP3 one would otherwise keep its
        // credentials and keep answering that its Inbox fetch reaches a server (#1137).
        _imap.DisconnectAsync(accountId).LogFaults($"Disconnect removed account {accountId}");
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
        // New settings deserve a new try: a password refused before may be the one just fixed.
        _storeConnectRefused.Remove(accountId);
        _lastConnectError.TryRemove(accountId, out _);
        // A connect still running with the old settings is discarded when it lands, and the account
        // is connected again with the new ones (ClaimIsCurrent, ReleaseConnectClaim).
        BumpConnectGeneration(accountId);
        // A POP3 registration holds the OLD server and password; drop it so nothing collects with
        // them and an Inbox fetch cannot count as this account's server answering. (POP3's disconnect
        // completes at once. IMAP and Graph are left alone: their ConnectAsync replaces a pool whose
        // settings changed, and a disconnect still running when the reconnect pass connects could
        // remove the registration that connect just made.)
        if (_imap.FoldersLiveInLocalStore(accountId))
            _imap.DisconnectAsync(accountId).LogFaults($"Disconnect reconfigured account {accountId}");
        // After a reload the row is a new object that was never shown connected, so "was connected"
        // is the set's answer, not the row's.
        var account = Accounts.FirstOrDefault(a => a.Id == accountId);
        if (account != null && (left || account.IsConnected))
        {
            account.IsConnected = false;
            account.TotalUnread = 0;
            ConnectionJournal.Record(
                ConnectionEventKind.Status, account.AccountLabel, account.ImapHost,
                "ui-shows-disconnected",
                $"source={source} — the account list now shows this account as disconnected");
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
        _lastConnectError.TryRemove(accountId, out var error);
        if (folders != null)
        {
            _storeConnectRefused.Remove(accountId);
            MarkAccountConnected(accountId, folders, ServerEvidence.Reachable, source);
            return;
        }
        // A POP3 server that refused the sign-in is not retried by the periodic check until the user
        // does something (#1137): fix the settings, Reconnect, or Send and Receive. Retrying a refused
        // password every few minutes is what gets an account locked by its provider or banned by
        // fail2ban; other mail programs stop and ask for the password instead. Only a real refusal
        // (IsRefusedSignIn): a mailbox in use, or a server temporarily unable, is retried as usual.
        if (error != null && IsRefusedSignIn(error) && _imap.FoldersLiveInLocalStore(accountId))
            _storeConnectRefused.Add(accountId);
        MarkAccountDisconnected(accountId, EvidenceFromConnectFailure(accountId), source, error);
    }

    /// <summary>
    /// Whether a failed connect or session means the server refused the sign-in itself: an
    /// authentication failure that is not one of the transient POP3 replies — [IN-USE] (another
    /// session holds the maildrop), [LOGIN-DELAY] (signing in again too soon), [SYS/TEMP] (the server
    /// cannot serve the mailbox right now) (RFC 2449, RFC 3206), or an older server's "unable to lock
    /// maildrop" with no response code at all. MailKit raises a POP3 sign-in refusal as an
    /// AuthenticationException that says only "Authentication failed."; Pop3MailService adds the
    /// server's reply, response code included (Pop3SignInRefusalTests checks this against MailKit itself).
    /// </summary>
    internal static bool IsRefusedSignIn(Exception ex)
    {
        for (Exception? e = ex; e != null; e = e.InnerException)
        {
            if (e is not MailKit.Security.AuthenticationException) continue;
            var text = e.Message ?? string.Empty;
            return !TransientSignInReplies.Any(t => text.Contains(t, StringComparison.OrdinalIgnoreCase));
        }
        return false;
    }

    private static readonly string[] TransientSignInReplies =
        ["[IN-USE]", "[LOGIN-DELAY]", "[SYS/TEMP]", "unable to lock maildrop"];

    /// <summary>
    /// POP3 accounts whose server refused the sign-in on their last connect. The periodic check skips
    /// them; Send and Receive, Reconnect and a settings change try them again. UI-thread-owned.
    /// </summary>
    private readonly HashSet<Guid> _storeConnectRefused = [];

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
            MarkAccountDisconnected(accountId, ServerEvidence.Unreachable, source, error);
        else if (error != null && IsRefusedSignIn(error))
        {
            // The password stopped working mid-session (changed elsewhere): as for a refused connect,
            // show it disconnected and leave it for the user rather than retry it every interval.
            _storeConnectRefused.Add(accountId);
            MarkAccountDisconnected(accountId, ServerEvidence.Reachable, source);
        }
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
    private void NoteFetchUnreachable(Guid accountId, string? folderFullName, string source, Exception? cause)
    {
        if (_imap.CallReachesServer(accountId, folderFullName))
            _connectivity?.NoteAccountUnreachable(accountId, source, cause);
    }

    /// <summary>
    /// The store-backed (POP3) accounts that are not connected: never signed in this session, or
    /// dropped since. Nothing else retries them while other accounts keep the app online — they have
    /// no new-mail watcher, and the offline retry loop runs only while the whole app is offline — so
    /// Send and Receive and the periodic check try them, as other mail programs try every account.
    /// An account with a connect already in flight (<see cref="_connectClaims"/>) is left to it: two
    /// sessions against one POP3 maildrop are refused by the server ("-ERR [IN-USE]"). With
    /// <paramref name="includeRefused"/> false, accounts whose server refused the sign-in are left out
    /// too (the periodic check). UI thread.
    /// </summary>
    private List<AccountModel> DisconnectedStoreAccounts(bool includeRefused) =>
        Accounts.Where(a => !a.IsShared
                            && _imap.FoldersLiveInLocalStore(a.Id)
                            && !_connectedAccountIds.Contains(a.Id)
                            && !ConnectInFlight(a.Id)
                            && (includeRefused || !_storeConnectRefused.Contains(a.Id)))
                .ToList();

    /// <summary>
    /// Connects each account once (no retries), off the UI thread, applying each result on it as that
    /// connect finishes. Accounts on different hosts connect in parallel, so one dead server costs one
    /// timeout rather than one per account; accounts sharing a host connect one after another, as at
    /// startup (<see cref="ConnectAllAccountsAsync"/>), to stay under per-IP connection limits. Each
    /// goes through <see cref="WithConnectClaimAsync"/>, so an account another path is connecting is
    /// left to it. Returns how many connected. Used by Send and Receive and the periodic check for the
    /// accounts <see cref="DisconnectedStoreAccounts"/> names.
    /// </summary>
    private async Task<int> ConnectAccountsOnceAsync(IReadOnlyList<AccountModel> accounts, string source)
    {
        var connected = 0;
        await Task.WhenAll(accounts
            .GroupBy(a => a.IncomingHost, StringComparer.OrdinalIgnoreCase)
            .Select(group => Task.Run(async () =>
            {
                foreach (var account in group)
                {
                    var (_, ok) = await WithConnectClaimAsync(account.Id, async claim =>
                    {
                        // Another path may have connected it since the list was taken.
                        var already = false;
                        _ui.Invoke(() => already = _connectedAccountIds.Contains(claim.Id));
                        return !already && await ConnectAndApplyClaimedAsync(claim, maxAttempts: 1, source, rebuildTree: true).ConfigureAwait(false);
                    }).ConfigureAwait(false);
                    if (ok) Interlocked.Increment(ref connected);
                }
            }))).ConfigureAwait(false);

        if (connected > 0) _ui.Invoke(WireUpWatchers);
        return connected;
    }

    // Taken inside the UI-thread delegate, never around Invoke (that could deadlock against the UI
    // thread). On the UI thread it is uncontended; where Invoke runs inline on the caller's thread
    // (tests), it keeps two hosts' results from being applied at once.
    private readonly object _connectApplyGate = new();

    // ── One connect, from claim to release ────────────────────────────────────

    /// <summary>
    /// An account claimed for one connect: its id, the connect generation it started under, and the
    /// account as the list held it when claimed (so the connect uses the settings of that generation).
    /// </summary>
    private sealed record ConnectClaim(Guid Id, int Generation, AccountModel Account);

    /// <summary>
    /// Accounts with a connect in flight, each with the connect generation it started under. Every
    /// connect path — startup, the automatic reconnect, Reconnect, Select account, Send and Receive,
    /// the periodic check, the Graph conversion — claims an id here for the whole connect and leaves
    /// alone any id another path holds: two connects for one account race over what the account list
    /// shows, and two logins to one POP3 maildrop are refused ("-ERR [IN-USE]"). UI-thread-owned.
    /// </summary>
    private readonly Dictionary<Guid, int> _connectClaims = [];

    /// <summary>
    /// Bumped when an account's server settings change (and when it is removed). A connect's result is
    /// applied only if the generation it started under is still current: one started with the old
    /// settings would otherwise register them again, or mark the account connected to a server it no
    /// longer points at. UI-thread-owned.
    /// </summary>
    private readonly Dictionary<Guid, int> _connectGeneration = [];

    /// <summary>Accounts whose conversion to Microsoft 365 is waiting for another path's connect to finish.</summary>
    private readonly HashSet<Guid> _conversionWaitingForClaim = [];

    private int ConnectGeneration(Guid accountId) => _connectGeneration.GetValueOrDefault(accountId);

    private void BumpConnectGeneration(Guid accountId) =>
        _connectGeneration[accountId] = ConnectGeneration(accountId) + 1;

    private bool ConnectInFlight(Guid accountId) => _connectClaims.ContainsKey(accountId);

    /// <summary>
    /// Claims the account for a connect, or null when it is not in the list or another path holds it.
    /// UI thread. Pair with <see cref="ReleaseConnectClaim"/> in a finally, or use
    /// <see cref="WithConnectClaimAsync"/>, which does.
    /// </summary>
    private ConnectClaim? TryClaimConnect(Guid accountId)
    {
        Debug.Assert(_ui.CheckAccess(), "Connect claims are UI-thread-owned.");
        var account = Accounts.FirstOrDefault(a => a.Id == accountId);
        if (account == null || !_connectClaims.TryAdd(accountId, ConnectGeneration(accountId))) return null;
        return new ConnectClaim(accountId, _connectClaims[accountId], account);
    }

    /// <summary>Whether a claimed connect's result may be applied: the account is still listed and its settings have not changed. UI thread.</summary>
    private bool ClaimIsCurrent(ConnectClaim claim) =>
        Accounts.Any(a => a.Id == claim.Id) && ConnectGeneration(claim.Id) == claim.Generation;

    /// <summary>
    /// Ends a claimed connect, whatever its outcome — success, failure, exception or early return.
    /// <list type="bullet">
    /// <item>If the account was removed or its settings changed meanwhile, what the connect registered
    /// is dropped: a POP3 registration holds the server and password it connected with. (IMAP and
    /// Graph replace a stale pool on their next connect, and a removed account's pool is dropped by
    /// <see cref="ForgetAccountConnection"/>.)</item>
    /// <item>If its settings changed, the reconnect pass runs again for it: that pass skipped the
    /// account while this claim was held, and nothing else would connect it with the new settings.</item>
    /// <item>A conversion to Microsoft 365 that found the account claimed runs now.</item>
    /// </list>
    /// UI thread.
    /// </summary>
    private void ReleaseConnectClaim(ConnectClaim claim)
    {
        Debug.Assert(_ui.CheckAccess(), "Connect claims are UI-thread-owned.");
        _connectClaims.Remove(claim.Id);
        var listed = Accounts.Any(a => a.Id == claim.Id);
        var superseded = listed && ConnectGeneration(claim.Id) != claim.Generation;
        if (!listed || superseded)
        {
            _lastConnectFailure.TryRemove(claim.Id, out _);
            _lastConnectError.TryRemove(claim.Id, out _);
            if (_imap.FoldersLiveInLocalStore(claim.Id))
                _imap.DisconnectAsync(claim.Id).LogFaults($"Drop the registration of a superseded or removed connect for {claim.Id}");
        }
        if (superseded)
            _ui.Post(() => ReconnectOfflineAccountsAsync("settings-changed-while-connecting")
                .LogFaults("reconnect after settings changed during a connect"));
        if (_conversionWaitingForClaim.Remove(claim.Id) && listed)
            _ui.Post(() => FinishGraphConversionAsync(claim.Id, CancellationToken.None)
                .LogFaults("FinishGraphConversion after another connect finished"));
    }

    /// <summary>
    /// Owns one connect from claim to release: claims the account on the UI thread, runs
    /// <paramref name="body"/> with the claim, and releases it in a finally. Claimed is false, and the
    /// body never runs, when the account is not listed or another path is connecting it. Callable
    /// from any thread.
    /// </summary>
    private async Task<(bool Claimed, T Result)> WithConnectClaimAsync<T>(Guid accountId, Func<ConnectClaim, Task<T>> body)
    {
        ConnectClaim? claim = null;
        _ui.Invoke(() => claim = TryClaimConnect(accountId));
        if (claim is null) return (false, default!);
        try
        {
            return (true, await body(claim).ConfigureAwait(false));
        }
        finally
        {
            _ui.Invoke(() => ReleaseConnectClaim(claim));
        }
    }

    /// <summary>
    /// The body most connect paths share: connect the claimed account, then apply the result on the UI
    /// thread if the claim is still current. An exception from either half is logged and goes no
    /// further, so one account's failure never stops the accounts after it, and the caller's release
    /// still runs. True when it connected.
    /// </summary>
    private async Task<bool> ConnectAndApplyClaimedAsync(ConnectClaim claim, int maxAttempts, string source, bool rebuildTree)
    {
        List<MailFolderModel>? folders = null;
        try { folders = (await ConnectOneAccountAsync(claim.Account, maxAttempts).ConfigureAwait(false)).Folders; }
        catch (Exception ex) { LogService.Log($"Connect {claim.Account.AccountLabel} ({source})", ex); }

        var connected = false;
        _ui.Invoke(() =>
        {
            lock (_connectApplyGate)
            {
                try { connected = ApplyClaimedResult(claim, folders, source, rebuildTree); }
                catch (Exception ex) { LogService.Log($"Apply the connect of {claim.Account.AccountLabel} ({source})", ex); }
            }
        });
        return connected;
    }

    /// <summary>Applies a claimed connect's result unless the account was removed or its settings changed meanwhile. True when it connected. UI thread.</summary>
    private bool ApplyClaimedResult(ConnectClaim claim, List<MailFolderModel>? folders, string source, bool rebuildTree)
    {
        if (!ClaimIsCurrent(claim)) return false;   // released below, which deals with what the connect left
        ApplyConnectResult(claim.Id, folders, source);
        if (folders == null) return false;
        if (SetCachedFolders(claim.Id, folders) && rebuildTree) RebuildFolderListFromCache();
        return true;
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
        // Not a server that refused the password: that waits for the user (see _storeConnectRefused).
        _ui.Invoke(() => retry = DisconnectedStoreAccounts(includeRefused: false));
        return retry.Count == 0 ? 0 : await ConnectAccountsOnceAsync(retry, "periodic-check-connect").ConfigureAwait(false);
    }

    /// <summary>
    /// Brings the rows of a freshly loaded account list into line with the connected set, after
    /// <see cref="LoadAccountList"/> replaced every <see cref="AccountModel"/>. An account whose server
    /// settings changed is reset (<see cref="ResetAccountConnection"/>); accounts no longer listed are
    /// forgotten.
    /// </summary>
    private void ReconcileConnectionStateAfterReload(
        IReadOnlyDictionary<Guid, AccountModel> previous, IReadOnlyList<AccountModel> accounts, HashSet<Guid> reconfigured)
    {
        var listed = accounts.Select(a => a.Id).ToHashSet();
        foreach (var id in previous.Keys.Where(id => !listed.Contains(id)).ToList())
            ForgetAccountConnection(id);
        // Anything left in the set that is not listed (never expected) goes too, so the set only
        // ever names accounts the list shows.
        foreach (var id in _connectedAccountIds.Where(id => !listed.Contains(id)).ToList())
            ForgetAccountConnection(id);

        // A reconfigured account's new row stays false (reset below) rather than flipping true then false.
        foreach (var account in accounts.Where(a => !reconfigured.Contains(a.Id)))
            account.IsConnected = _connectedAccountIds.Contains(account.Id);
        foreach (var id in reconfigured)
            ResetAccountConnection(id, "account-reconfigured");
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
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
/// <item>The connectivity service is told only what a real server result says (<see cref="ServerEvidence"/>).
/// A folder list read from the local store (POP3, <see cref="IMailService.FoldersLiveInLocalStore"/>)
/// says nothing about the server and is never reported.</item>
/// <item>The truth probe is told when the row changes, as before.</item>
/// </list>
/// Every method resolves the account by id in the live <see cref="Accounts"/> list, so a result that
/// arrives after an await for an account deleted (or a list reloaded) meanwhile updates nothing and
/// gives the connectivity service no ghost entry. All of it runs on the UI thread.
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
    /// <param name="folders">The folder list just fetched, for the row's unread total; null leaves the total.</param>
    internal void MarkAccountConnected(Guid accountId, IReadOnlyList<MailFolderModel>? folders, ServerEvidence evidence, string source)
    {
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
        if (folders != null)
            account.TotalUnread = folders.Where(f => !f.SuppressUnreadCount).Sum(f => f.UnreadCount);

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
    /// probe starts verifying it.
    /// </summary>
    internal void MarkAccountDisconnected(Guid accountId, ServerEvidence evidence, string source)
    {
        var account = Accounts.FirstOrDefault(a => a.Id == accountId);
        if (account == null) return;

        var rowWas = account.IsConnected;
        var left = _connectedAccountIds.Remove(accountId);

        account.IsConnected = false;
        account.TotalUnread = 0;
        if (rowWas)
        {
            ConnectionJournal.Record(
                ConnectionEventKind.Status, account.AccountLabel, account.ImapHost,
                "ui-shows-disconnected",
                $"source={source} — the account list now shows this account as disconnected");
        }
        // Told on a change of the row, and on every fresh failure: a failure restarts a verification
        // loop that has stopped (ConnectionTruthProbe.NoteDisconnected).
        if (rowWas || left || evidence != ServerEvidence.None)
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
    /// The account is gone (removed), or its server settings changed so that nothing known about its
    /// connection still applies. It leaves the connected set and the connectivity service forgets it,
    /// so it can neither hold the app "Offline" nor come back as a ghost.
    /// </summary>
    internal void ForgetAccountConnection(Guid accountId)
    {
        var left = _connectedAccountIds.Remove(accountId);
        _lastConnectFailure.TryRemove(accountId, out _);
        _connectivity?.Forget(accountId);
        // A removed account that was showing disconnected is never marked connected again, so its
        // verification loop would otherwise go on probing a mailbox the user has removed.
        _truthProbe?.RetainOnly(Accounts.Select(a => a.Id));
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
    /// POP3 account's server is heard from on connect, when its new-mail check runs, and when Send
    /// and Receive collects.
    /// </summary>
    internal void ApplyFolderListing(Guid accountId, IReadOnlyList<MailFolderModel> folders, string source)
    {
        if (_imap.FoldersLiveInLocalStore(accountId)) return;
        MarkAccountConnected(accountId, folders, ServerEvidence.Reachable, source);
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

    /// <summary>
    /// Whether a fetch from this account and folder talks to its server. Everything does except an
    /// account whose mail lives in the local store (POP3): there only the Inbox fetch collects from
    /// the server, and only once the account has signed in (before that it returns what is stored).
    /// </summary>
    private bool FetchReachesServer(Guid accountId, string? folderFullName)
    {
        if (!_imap.FoldersLiveInLocalStore(accountId)) return true;
        return folderFullName != null
               && string.Equals(folderFullName, Pop3MailService.InboxFolder, StringComparison.OrdinalIgnoreCase)
               && _imap.IsConnected(accountId);
    }

    /// <summary>Reports a fetch that succeeded, when it really reached the server.</summary>
    private void NoteFetchReachable(Guid accountId, string? folderFullName, string source)
    {
        if (FetchReachesServer(accountId, folderFullName))
            _connectivity?.NoteAccountReachable(accountId, source);
    }

    /// <summary>Reports a fetch that failed, when it really involved the server.</summary>
    private void NoteFetchOutcome(Guid accountId, string? folderFullName, Exception ex, string source, System.Threading.CancellationToken ct = default)
    {
        if (FetchReachesServer(accountId, folderFullName))
            _connectivity?.NoteOperationOutcome(accountId, ex, source, ct);
    }

    /// <summary>
    /// Brings the rows of a freshly loaded account list into line with the connected set, after
    /// <see cref="LoadAccountList"/> replaced every <see cref="AccountModel"/>. An account whose server
    /// settings changed is forgotten first: the connections it has are for the old server, and
    /// leaving it out of the set is what makes the reconnect pass connect it again. Accounts no
    /// longer listed are forgotten too.
    /// </summary>
    private void ReconcileConnectionStateAfterReload(
        IReadOnlyDictionary<Guid, AccountModel> previous, IReadOnlyList<AccountModel> accounts, ISet<Guid> reconfigured)
    {
        var listed = accounts.Select(a => a.Id).ToHashSet();
        foreach (var id in previous.Keys.Where(id => !listed.Contains(id)).ToList())
            ForgetAccountConnection(id);
        foreach (var id in reconfigured)
            ForgetAccountConnection(id);
        // Anything left in the set that is not listed (never expected) goes too, so the set only
        // ever names accounts the list shows.
        foreach (var id in _connectedAccountIds.Where(id => !listed.Contains(id)).ToList())
            ForgetAccountConnection(id);

        foreach (var account in accounts)
            account.IsConnected = _connectedAccountIds.Contains(account.Id);
    }
}

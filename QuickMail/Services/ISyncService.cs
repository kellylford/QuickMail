using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using QuickMail.Models;

namespace QuickMail.Services;

public interface ISyncService
{
    /// <summary>
    /// Fired on the UI thread after each folder is synced, with only the
    /// messages that were not already in the local store.
    /// </summary>
    event Action<IReadOnlyList<MailMessageSummary>>? FolderSynced;

    /// <summary>
    /// Fired on the UI thread when messages that exist locally are no longer
    /// present on the server (deleted by another client).
    /// </summary>
    event Action<IReadOnlyList<MailMessageSummary>>? MessagesRemoved;

    /// <summary>
    /// Fired on the UI thread when the periodic sweep finds that a cached message's read/unread state
    /// was changed by another client (#462). Carries the affected messages with their new
    /// <see cref="MailMessageSummary.IsRead"/>; the store has already been updated. The view updates the
    /// matching rows and refreshes folder counts. Distinct from <see cref="FolderSynced"/> so a read
    /// change never triggers a new-mail toast or touches flag state.
    /// </summary>
    event Action<IReadOnlyList<MailMessageSummary>>? FolderReadStatesReconciled;

    /// <summary>
    /// Fired on the UI thread after rules have been applied to incoming messages.
    /// The int is the number of messages matched by rules.
    /// </summary>
    event Action<int>? RulesApplied;

    /// <summary>
    /// Fired on the UI thread as folders complete during SyncAllAccountsAsync.
    /// Parameters are (completedFolders, totalFolders) for progress reporting.
    /// </summary>
    event Action<int, int>? SyncProgressChanged;

    Task SyncAllAccountsAsync(
        IEnumerable<AccountModel> accounts,
        IReadOnlyDictionary<Guid, List<MailFolderModel>> cachedFolders,
        CancellationToken ct);

    /// <summary>
    /// Syncs a single folder for one account. Used by the IDLE watcher for targeted
    /// inbox sync without a full account-wide sweep. Returns the messages fetched this pass
    /// (empty when none) so the caller can decide which are genuinely new for notification.
    /// </summary>
    Task<IReadOnlyList<MailMessageSummary>> SyncOneFolderAsync(AccountModel account, MailFolderModel folder, CancellationToken ct);

    /// <summary>
    /// Online-mode variant: fetches the most recent messages directly from IMAP without
    /// touching the local store, then fires <see cref="FolderSynced"/> so the UI updates.
    /// Returns the messages fetched this pass (empty when none).
    /// </summary>
    Task<IReadOnlyList<MailMessageSummary>> SyncOneFolderOnlineAsync(AccountModel account, MailFolderModel folder, CancellationToken ct);

    /// <summary>
    /// Full sync of one folder: fetches new messages (raising <see cref="FolderSynced"/>) and
    /// reconciles remote deletions (raising <see cref="MessagesRemoved"/>). Used by the periodic
    /// all-folder sweep to keep non-Inbox folders — which have no live watcher — current with mail a
    /// server-side rule filed there while the app runs (#366). Returns the new arrivals (empty when none).
    /// </summary>
    Task<IReadOnlyList<MailMessageSummary>> SyncFolderFullAsync(AccountModel account, MailFolderModel folder, CancellationToken ct);

    /// <summary>
    /// Reconciles one folder's local cache against the server, removing (and raising
    /// <see cref="MessagesRemoved"/> for) any message deleted or moved away by another client. Used
    /// to reconcile a folder on open and on the periodic tick, since the live/add-only sync paths do
    /// not. Backend-agnostic. Returns the number of ghost messages removed (0 when in sync or no local
    /// data yet).
    /// </summary>
    Task<int> ReconcileFolderAsync(AccountModel account, MailFolderModel folder, CancellationToken ct);

    /// <summary>
    /// Marks the given accounts as freshly cache-wiped by the one-time immutable-id rebuild (#366), so
    /// the first persisted sync of each of their folders caches its messages but does NOT run client
    /// rules on them (pre-existing mail already processed on first arrival, not new arrivals). Rules
    /// resume on genuinely-new mail from the next sync. Call once at startup, after the rebuild clears
    /// the cache and before any sync runs.
    /// </summary>
    void SeedRebuildBaseline(IEnumerable<Guid> accountIds);

    /// <summary>
    /// Runs client rules on arriving Inbox mail that has been cached but not yet run through them — mail stored by a path
    /// that does not run rules itself, such as opening a folder (#712) — and raises what they did, as a sync does.
    /// For any other folder it only records the folder's cached mail as needing no rules. Cheap when nothing waits.
    /// </summary>
    Task ApplyPendingRulesAsync(AccountModel account, MailFolderModel folder, CancellationToken ct);

    /// <summary>
    /// Fired on the UI thread as the offline-bodies pass (#637) downloads message bodies:
    /// (done, total), where total is what this pass set out to fetch. Intermediate only; done is
    /// always below total here.
    /// </summary>
    event Action<int, int>? OfflineBodyProgressChanged;

    /// <summary>
    /// Fired once, on the UI thread, when an offline-bodies pass ends: (downloaded, planned).
    /// downloaded is what was actually cached; it is below planned when a server went away.
    /// </summary>
    event Action<int, int>? OfflineBodyPassCompleted;

    /// <summary>
    /// Fired on the UI thread after each batch of the one-time sender-address backfill (#803) fetches from the
    /// server: (done, total), where total is how many IMAP rows the pass set out to fill. Intermediate only.
    /// </summary>
    event Action<int, int>? SenderEmailBackfillProgressChanged;

    /// <summary>
    /// Fired once, on the UI thread, when a sender-address backfill pass that had work to do ends, however it ends —
    /// finished, stopped by a server, or cancelled — so whatever showed its progress can be cleared (review of
    /// #806): (filled, planned). filled is below planned when a server went away, no longer has some of the
    /// messages, or the pass was cancelled. Not fired when there was nothing to fetch.
    /// </summary>
    event Action<int, int>? SenderEmailBackfillEnded;

    /// <summary>
    /// Fired on the UI thread when the one-time attachment-flag pass (#931) finds that cached messages have
    /// attachments: (account, folder, ids), so rows already on screen can say so. Default: never raised.
    /// </summary>
    event Action<Guid, string, IReadOnlyCollection<string>>? AttachmentFlagsFound { add { } remove { } }

    /// <summary>
    /// The offline-bodies pass on its own (#637): downloads the bodies of recent Inbox messages
    /// inside <see cref="ConfigModel.EffectiveOfflineBodyDays"/> that have no cached body yet, for
    /// the given (connected) accounts. A no-op when the setting is off, and when a pass is already
    /// running. Sync runs it after the startup sync; the view model runs it after each periodic
    /// sweep and when Settings widens the window.
    /// </summary>
    Task BackfillOfflineBodiesAsync(
        IEnumerable<AccountModel> accounts,
        IReadOnlyDictionary<Guid, List<MailFolderModel>> cachedFolders,
        CancellationToken ct);

    /// <summary>
    /// Returns the UTC time of the last completed sync for the given account,
    /// or null if the account has never been synced in this session.
    /// </summary>
    DateTimeOffset? LastSyncedUtc(Guid accountId);

    /// <summary>What the user is taking out, which a sync must not put back. Null when this service has none
    /// to share.</summary>
    RemovalGate? Removals => null;

    /// <summary>Whether the folder's mail was compared with the server's full id list this recently.</summary>
    bool WasReconciledWithin(Guid accountId, string folderName, TimeSpan age) => false;
}

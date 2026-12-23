using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using QuickMail.Models;

namespace QuickMail.Services;

public interface ILocalStoreService
{
    void Initialize();

    Task UpsertSummariesAsync(IEnumerable<MailMessageSummary> summaries);
    Task<List<MailMessageSummary>> LoadAllSummariesAsync();
    Task<List<MailMessageSummary>> LoadAllSummariesAsync(Guid accountId);
    Task<List<MailMessageSummary>> LoadFolderSummariesAsync(Guid accountId, string folderName, int? limit = null);

    /// <summary>
    /// The folder's summaries dated <paramref name="since"/> or later, filtered in SQL rather than in
    /// memory. The POP3 backend's window fetch is a store read (its mail lives nowhere else), and a
    /// mailbox that is never pruned by a server grows without bound — so loading every row to discard
    /// most of them is a cost that grows with the account's whole history, every sweep.
    /// </summary>
    Task<List<MailMessageSummary>> LoadFolderSummariesSinceAsync(Guid accountId, string folderName, DateTimeOffset since);
    Task DeleteSummariesAsync(Guid accountId, string folderName, IEnumerable<string> messageIds);
    Task DeleteAccountDataAsync(Guid accountId);

    /// <summary>Clears cached mail (summaries, bodies, delta cursors) for the given accounts only —
    /// the one-time Graph immutable-id rebuild (#366). Calendar events are not touched.</summary>
    Task ClearCachedMailAsync(IEnumerable<Guid> accountIds);

    /// <summary>
    /// Drops the cached body of each message in these accounts that may have been decoded as Latin-1
    /// before the legacy code pages were registered (#1280): a part with a non-ASCII character and none
    /// above U+00FF, or with an escape character (see <c>LegacyCharsetCacheRepair.MayBeLatin1Decoded</c>).
    /// Each downloads again the next time it is opened or fetched for offline reading. The list preview of
    /// a dropped body, and any preview with a sure mark of the bad decode, is cleared (see #1338 for
    /// when it is rebuilt). A message whose body backs a calendar
    /// invite is left alone. Returns how many bodies were dropped. Never give it a POP3 account: there the
    /// cache is the only copy. With <paramref name="onlySureMarks"/>, only bodies and previews with an
    /// escape or C1 control character go (see <c>LegacyCharsetCacheRepair.HasSureMark</c>): mail labeled
    /// iso-8859-1 or us-ascii that was really windows-1252, read before #1341.
    /// </summary>
    Task<int> ForgetLegacyCharsetBodiesAsync(IEnumerable<Guid> accountIds, bool onlySureMarks = false);

    /// <summary>
    /// Deletes calendar events for accounts not in <paramref name="knownAccountIds"/> (orphans from a
    /// removed-and-re-added account or a cache rebuild). Local events (<see cref="Guid.Empty"/>) are kept.
    /// </summary>
    Task PurgeCalendarEventsForUnknownAccountsAsync(IReadOnlyCollection<Guid> knownAccountIds);

    // ── Folders (#516) ───────────────────────────────────────────────────────────
    // The folder list is persisted so the startup folder can be resolved — and the folder tree
    // drawn — before any account connects. Without this, folder metadata exists only in
    // MainViewModel._cachedFolders, populated by GetFoldersAsync after connect, so nothing at
    // launch knows which folders exist or which of them are Inboxes.

    /// <summary>
    /// Replaces the stored folder list for one account, in a single transaction. Replace rather than
    /// upsert: a folder deleted or renamed on the server must disappear locally. Header rows and rows
    /// with an empty <c>FullName</c> are skipped — they are display artifacts, not server folders.
    /// Other accounts are untouched, so a partial connect refreshes only what it reached.
    /// </summary>
    Task SaveFoldersAsync(Guid accountId, IReadOnlyList<MailFolderModel> folders);

    /// <summary>
    /// Every stored folder, grouped by account and in the order it was last saved. Shaped to drop
    /// straight into <c>MainViewModel._cachedFolders</c>.
    /// </summary>
    Task<Dictionary<Guid, List<MailFolderModel>>> LoadFoldersAsync();

    /// <summary>
    /// Deletes folders for accounts not in <paramref name="knownAccountIds"/> — orphans left by an
    /// account removed while the app was closed, or removed and re-added under a new id.
    /// </summary>
    Task PurgeFoldersForUnknownAccountsAsync(IReadOnlyCollection<Guid> knownAccountIds);
    Task UpdateIsReadAsync(Guid accountId, string folderName, string messageId, bool isRead);
    Task UpdateIsReadBatchAsync(IEnumerable<(Guid AccountId, string FolderName, string MessageId)> items, bool isRead);
    /// <summary>The same for a state the server reported, asked for at <paramref name="askedAt"/>. A message marked
    /// here since keeps its mark (#1416, <see cref="ReadStateLedger"/>).</summary>
    Task UpdateIsReadFromServerAsync(IEnumerable<(Guid AccountId, string FolderName, string MessageId)> items, bool isRead, long askedAt)
        => UpdateIsReadBatchAsync(items, isRead);
    Task UpdatePreviewAsync(Guid accountId, string folderName, string messageId, string preview);

    /// <summary>
    /// Batch-update preview text for many messages in one transaction. Used by SyncService
    /// after fetching previews so a folder of N messages doesn't issue N round-trips.
    /// </summary>
    Task UpdatePreviewsBatchAsync(Guid accountId, string folderName, IEnumerable<(string MessageId, string Preview)> updates);
    Task<bool> HasSummariesMissingRecipientsAsync();

    Task UpsertDetailAsync(MailMessageDetail detail);
    Task<MailMessageDetail?> LoadDetailAsync(Guid accountId, string folderName, string messageId);

    // ── POP3 raw message bytes (#128) ────────────────────────────────────────────

    /// <summary>
    /// Stores the raw RFC 5322 bytes of a POP3 message so its attachments can be extracted later
    /// without a second download — POP3 has no per-part fetch, so the bytes are the only way back to
    /// the parts — and so Save can write the original as a .eml (#728). Pass null to clear. Called only by <c>Pop3MailService</c>, and only after
    /// <see cref="UpsertDetailAsync"/>; IMAP and Graph messages leave this null.
    /// </summary>
    Task StoreMimeBytesAsync(Guid accountId, string folderName, string messageId, byte[]? mimeBytes);

    /// <summary>
    /// Returns the bytes previously stored by <see cref="StoreMimeBytesAsync"/>, or null if none
    /// were stored (IMAP/Graph messages, and POP3 messages collected before 0.8.47 that had no
    /// attachments — until then only messages with attachments kept their bytes).
    /// </summary>
    Task<byte[]?> LoadMimeBytesAsync(Guid accountId, string folderName, string messageId);

    // ── POP3 collected-UIDL ledger (#128) ────────────────────────────────────────
    // The persistent memory of which server UIDLs this profile has ever collected or destroyed.
    // Message rows cannot carry this: a row moves out of the Inbox (delete, rule, manual filing) or
    // leaves the store entirely (Empty Trash), and with leave-on-server on the UIDL is still listed
    // by the server — without the ledger every one of those messages is re-downloaded into the
    // Inbox as new mail on the next sweep, forever.

    /// <summary>Every UIDL ever recorded for this account by <see cref="AddPop3CollectedUidlsAsync"/>.</summary>
    Task<HashSet<string>> LoadPop3CollectedUidlsAsync(Guid accountId);

    /// <summary>Records UIDLs as collected (or deliberately destroyed). Idempotent.</summary>
    Task AddPop3CollectedUidlsAsync(Guid accountId, IEnumerable<string> uidls);

    /// <summary>
    /// Forgets UIDLs the server no longer lists. Pruning only — a UIDL absent from the server can
    /// never be offered again, so remembering it buys nothing.
    /// </summary>
    Task RemovePop3CollectedUidlsAsync(Guid accountId, IEnumerable<string> uidls);

    // ── POP3 local folders (#794) ────────────────────────────────────────────────
    // The folders a user made on a POP3 account. Only the store knows them: the server has no
    // folders, and the Folder cache is rewritten from a listing that is itself built from these rows.

    /// <summary>Every folder the user has made on this POP3 account.</summary>
    Task<List<Pop3LocalFolder>> LoadPop3LocalFoldersAsync(Guid accountId);

    /// <summary>Creates the folder, or replaces the row with the same id (rename, move).</summary>
    Task SavePop3LocalFolderAsync(Guid accountId, Pop3LocalFolder folder);

    /// <summary>
    /// Forgets these folders and refiles every message in them to <paramref name="refileTo"/>, in
    /// one transaction, so no message is left filed under a folder that no longer exists.
    /// </summary>
    Task DeletePop3LocalFoldersAsync(Guid accountId, IEnumerable<string> folderIds, string refileTo);

    /// <summary>
    /// Returns the highest message key stored for this folder, or "0" if none. For the IMAP
    /// backend this is the numeric high-water UID, computed as MAX(CAST(unique_id AS INTEGER))
    /// and rendered as a decimal string; the Graph backend does not use it (it tracks a delta token).
    /// </summary>
    Task<string> GetMaxMessageKeyAsync(Guid accountId, string folderName);

    /// <summary>Returns all message ids stored locally for this folder.</summary>
    Task<HashSet<string>> GetAllMessageIdsAsync(Guid accountId, string folderName);

    /// <summary>
    /// Returns id → is_read for every message stored locally in this folder. The periodic sweep uses it
    /// to reconcile read/unread state changed by another client (#462): it diffs this against the
    /// server's read state from the id listing and updates only the rows that differ, no message fetch.
    /// The key set is also the folder's cached-id set (drives the addition/deletion diff), so this one
    /// query replaces a separate <see cref="GetAllMessageIdsAsync"/> on the sweep path.
    /// </summary>
    Task<Dictionary<string, bool>> LoadFolderReadStatesAsync(Guid accountId, string folderName);

    /// <summary>
    /// Id, date and read state for every message in the folder — the three columns an id listing is
    /// made of, and nothing else. The POP3 backend answers <c>GetFolderMessageIdDatesAsync</c> from
    /// the cache, which otherwise means materialising every fifteen-column summary in the folder
    /// (bodies excepted) on every sweep, to project three fields out of each.
    /// </summary>
    Task<IReadOnlyList<(string Id, DateTimeOffset Date, bool IsRead)>> LoadFolderMessageStatesAsync(
        Guid accountId, string folderName);

    /// <summary>
    /// The folder's cached messages that client rules have not yet run on, oldest first (#712). Every message
    /// <see cref="UpsertSummariesAsync"/> adds starts out waiting, whichever path cached it; mail already cached
    /// when this was introduced counts as done, so upgrading never runs rules over old mail.
    /// </summary>
    Task<List<MailMessageSummary>> LoadRulesPendingSummariesAsync(Guid accountId, string folderName);

    /// <summary>Records that client rules have run on these messages, so no later pass runs them again.</summary>
    Task MarkRulesAppliedAsync(Guid accountId, string folderName, IEnumerable<string> messageIds);

    /// <summary>
    /// Records every waiting message in the folder as done without running rules — for a folder rules don't act on,
    /// an account whose rules don't run, or mail that must not be treated as new (a rebuild baseline).
    /// </summary>
    Task MarkFolderRulesAppliedAsync(Guid accountId, string folderName);

    /// <summary>
    /// Where arriving mail begins, for a folder whose rules have run before (#712): the highest numeric id and the newest
    /// date client rules have settled there. Both null for a folder rules have never settled. A view that fetches a wider
    /// window than the sync caches older mail for the first time, and this is what tells that mail apart from mail that
    /// has just arrived. It never goes down: mail a rule has since moved out, taking its row with it, still counts.
    /// </summary>
    Task<(long? MaxNumericId, long? MaxDateTicks)> GetRulesSettledBoundaryAsync(Guid accountId, string folderName);

    /// <summary>
    /// Draws a folder's first arrival line, unless it already has one — two passes can draw it at once, and the first line
    /// written stands (#712).
    /// </summary>
    Task EnsureRulesWatermarkAsync(Guid accountId, string folderName, long maxNumericId, long maxDateTicks);

    /// <summary>
    /// Whether any of the account's cached mail, in any folder, is recorded done with rules, leaving out ids that start
    /// with <paramref name="exceptIdsStartingWith"/>. POP3 asks this, leaving out the mail it wrote itself (Sent, Drafts),
    /// to tell whether the account has collected mail before — a first collection's backlog from new mail (#712).
    /// </summary>
    Task<bool> AccountHasRulesSettledMailAsync(Guid accountId, string exceptIdsStartingWith);

    /// <summary>
    /// Ids of summaries in the folder dated <paramref name="since"/> or later that have no
    /// MessageDetail row, newest first, at most <paramref name="limit"/>. Drives the offline-bodies
    /// pass (#637).
    /// </summary>
    Task<List<string>> GetMessageIdsMissingDetailAsync(Guid accountId, string folderName, DateTimeOffset since, int limit);

    // ── One-time sender-address backfill (#803) ──────────────────────────────────

    /// <summary>
    /// Fills in from_email for every cached row that lacks it and whose address the database already holds: a
    /// Graph row's "Name &lt;address&gt;" (split, so from_disp keeps the name alone, as #801 has Graph write it
    /// now), a cached body's full sender, or, on a Graph row only, a display text that is itself a bare address.
    /// Leaves the rest — IMAP rows with no cached body, whose display text can't be trusted to be an address — for
    /// <see cref="GetMessageIdsMissingSenderEmailAsync"/>. Returns how many rows it filled. Safe to run again: it
    /// only touches rows whose from_email is still empty.
    /// </summary>
    Task<int> BackfillSenderEmailsLocallyAsync(IReadOnlyCollection<Guid> graphAccountIds);

    /// <summary>Ids of the account's rows with a sender but no from_email, grouped by folder, newest first.</summary>
    Task<Dictionary<string, List<string>>> GetMessageIdsMissingSenderEmailAsync(Guid accountId);

    /// <summary>
    /// Sets from_email on rows that still lack it, where the row's Message-ID matches the one fetched with the
    /// address or the row has none: after a server renumbers a folder, a stored id can name another message (review
    /// of #806). Never overwrites an address already there. Returns how many rows it filled.
    /// </summary>
    Task<int> UpdateSenderEmailsBatchAsync(
        Guid accountId, string folderName, IEnumerable<(string MessageId, string FromEmail, string InternetMessageId)> updates);

    // ── One-time attachment-flag pass (#931) ─────────────────────────────────────

    /// <summary>
    /// Ids of the account's rows whose attachment flag has never been checked, grouped by folder, newest first:
    /// IMAP rows cached before IMAP summaries carried the flag. Every row a summary writes is checked.
    /// </summary>
    Task<Dictionary<string, List<string>>> GetMessageIdsWithUncheckedAttachmentsAsync(Guid accountId)
        => Task.FromResult(new Dictionary<string, List<string>>());

    /// <summary>
    /// Records <paramref name="checkedIds"/> as checked, and sets the attachment flag on each row in
    /// <paramref name="withAttachments"/> whose Message-ID is the one given or which has none to compare: after a server
    /// renumbers a folder, a stored id can name another message (as in the sender-address pass). A flag already set is
    /// never cleared. Returns the ids it flagged.
    /// </summary>
    Task<IReadOnlyList<string>> UpdateAttachmentFlagsBatchAsync(
        Guid accountId, string folderName, IEnumerable<string> checkedIds,
        IReadOnlyDictionary<string, string> withAttachments)
        => Task.FromResult<IReadOnlyList<string>>([]);

    /// <summary>
    /// Counts all message summaries stored for the given account.
    /// Returns 0 if the account has no messages or does not exist.
    /// </summary>
    Task<int> CountSummariesAsync(Guid accountId);

    /// <summary>
    /// Cached message-summary count per folder for one account, keyed by folder_name, in a single
    /// grouped scan (#462 sweep instrumentation). One query per account beats one per folder — it keeps
    /// the measurement's own cost off the timed region and off the per-folder hot path.
    /// </summary>
    Task<Dictionary<string, int>> CountSummariesByFolderAsync(Guid accountId);

    /// <summary>
    /// Total and unread message counts per folder for one account, in a single <c>GROUP BY</c>. What
    /// the POP3 folder tree and Inbox status are asking for: they need four folders' counts and
    /// nothing else, and reading them off <see cref="LoadFolderReadStatesAsync"/> means building a
    /// dictionary of every id in each folder to then count it.
    /// </summary>
    Task<Dictionary<string, (int Total, int Unread)>> CountMessagesByFolderAsync(Guid accountId);

    // ── Local re-filing (#128) ───────────────────────────────────────────────────
    // POP3's folders are QuickMail's own, so moving a message between them is a store operation with
    // no server side at all.

    /// <summary>
    /// Re-files stored messages from one folder to another, moving the summary row, the detail row
    /// and the raw MIME bytes intact — no column is read into managed memory and written back, so a
    /// field the model gains later cannot be dropped in transit. When
    /// <paramref name="copy"/> is true the rows are duplicated instead, leaving the originals.
    /// Ids already present in <paramref name="toFolder"/> are replaced. Returns how many messages
    /// were found in <paramref name="fromFolder"/> and re-filed.
    /// </summary>
    Task<int> RefileMessagesAsync(
        Guid accountId, string fromFolder, string toFolder, IEnumerable<string> messageIds, bool copy);

    /// <summary>
    /// Follows an IMAP folder rename (#1083): everything cached under <paramref name="oldFullName"/>,
    /// and under every folder inside it (<paramref name="oldFullName"/> + <paramref name="separator"/>
    /// + …), is re-filed under the new path — messages, bodies, the search index (by trigger), the
    /// rule watermark, a calendar invite's link back to its message and a queued message's draft folder.
    /// Without it the renamed folder
    /// downloads again from nothing, and its mail is offered as new. Returns how many messages moved.
    /// A server keeps a renamed mailbox's UIDs, so the ids stay right; one that renumbers is caught
    /// the way any renumbering is, by the next sync of the folder.
    /// </summary>
    Task<int> RenameFolderAsync(Guid accountId, string oldFullName, string newFullName, char separator);

    /// <summary>
    /// Returns the oldest message date stored for the given account, or null if no messages exist.
    /// Used to display the cache window in Account Properties.
    /// </summary>
    Task<DateTimeOffset?> GetOldestMessageDateAsync(Guid accountId);

    /// <summary>
    /// Sets or clears the named-flag assignment on a single message.
    /// Pass null for flagId to clear the flag.
    /// </summary>
    Task UpdateFlagIdAsync(Guid accountId, string folderName, string messageId, string? flagId);

    /// <summary>
    /// Batch-sets or clears the named-flag assignment on multiple messages in a single transaction.
    /// Pass null for flagId to clear all flags in the batch.
    /// </summary>
    Task UpdateFlagIdBatchAsync(
        IEnumerable<(Guid AccountId, string FolderName, string MessageId)> items,
        string? flagId);

    // ── Calendar events ──────────────────────────────────────────────────────────

    /// <summary>Upserts a calendar event by (Uid, AccountId).</summary>
    Task UpsertCalendarEventAsync(CalendarEvent evt);

    /// <summary>Loads all calendar events, ordered by start time ascending (nulls last).</summary>
    Task<List<CalendarEvent>> LoadCalendarEventsAsync();

    /// <summary>
    /// Returns every account's calendars, as the sync recorded them from the provider's own calendar
    /// list — so a calendar with no events in it is still here, and each says whether it can be
    /// written to. Feeds the per-calendar nodes in the folder tree and the editor's Calendar picker.
    ///
    /// <para>
    /// An account the sync has not enumerated yet falls back to the distinct calendars its synced
    /// rows are tagged with, all assumed writable — which is the whole list this used to return, and
    /// keeps the folder tree populated on a profile upgraded between releases.
    /// </para>
    /// </summary>
    Task<IReadOnlyList<CalendarSourceInfo>> LoadCalendarSourcesAsync();

    /// <summary>Records one account's calendar list, as the provider reports it (replaces what was there).</summary>
    Task ReplaceCalendarSourcesAsync(Guid accountId, IReadOnlyList<CalendarSourceInfo> sources);

    /// <summary>Forgets an account's calendar list (calendar sync switched off, or the account removed).</summary>
    Task DeleteCalendarSourcesAsync(Guid accountId);

    /// <summary>Updates only the response status for an event.</summary>
    Task UpdateCalendarResponseStatusAsync(string uid, Guid accountId, CalendarResponseStatus status);

    /// <summary>Deletes a calendar event by Uid + AccountId.</summary>
    Task DeleteCalendarEventAsync(string uid, Guid accountId);

    /// <summary>
    /// Replaces all Graph-synced calendar rows (<c>is_graph = 1</c>) for the account with the
    /// supplied fresh set, in one transaction. Rows are stored with <c>is_graph = 1</c> regardless
    /// of each event's flag. Harvested-invite and locally-authored rows are untouched. Used by
    /// <see cref="GraphCalendarSyncService"/>'s replace-slice sync (read-down v1, no delta tokens).
    /// </summary>
    Task ReplaceGraphCalendarEventsAsync(Guid accountId, IReadOnlyList<CalendarEvent> events);

    /// <summary>
    /// Returns all non-empty calendar_ics rows from MessageDetail, for harvesting.
    /// Each item is (AccountId, FolderName, MessageId, IcsText).
    /// </summary>
    Task<List<(Guid AccountId, string FolderName, string MessageId, string IcsText)>> LoadAllCalendarIcsAsync();

    /// <summary>
    /// Clears source_message_id and source_folder on any CalendarEvent whose source
    /// message no longer exists in MessageDetail. Called after each harvest so that
    /// events whose invite emails were purged from the local cache don't produce
    /// "message not found" errors when the user tries to open the invitation.
    /// </summary>
    Task ClearOrphanedCalendarSourceLinksAsync();

    /// <summary>
    /// Returns the stored Microsoft Graph delta cursor (a full <c>@odata.deltaLink</c> URL) for an
    /// account+folder, or null if none has been persisted yet (first poll). See dev spec §6.12.
    /// </summary>
    Task<string?> GetDeltaTokenAsync(Guid accountId, string folderId);

    /// <summary>Persists the Graph delta cursor for an account+folder, replacing any existing value.</summary>
    Task SetDeltaTokenAsync(Guid accountId, string folderId, string deltaToken);

    // ── Outbox (#637) ────────────────────────────────────────────────────────────

    /// <summary>
    /// Writes or replaces one queued item: the row, the compose model as JSON (attachments stripped),
    /// and every loaded attachment as its own blob row, in one transaction. Sets
    /// <see cref="OutboxItem.HasAttachments"/> and <see cref="OutboxItem.UpdatedUtc"/> on the way.
    /// </summary>
    Task UpsertOutboxItemAsync(OutboxItem item, ComposeModel compose);

    /// <summary>Every queued item across all accounts, newest first. Reads no JSON and no blobs.</summary>
    Task<List<OutboxItem>> LoadOutboxItemsAsync();

    Task<OutboxItem?> LoadOutboxItemAsync(string id);

    /// <summary>The stored compose model with attachment bytes rehydrated and <see cref="ComposeModel.OutboxId"/> set; null when the row is gone.</summary>
    Task<ComposeModel?> LoadOutboxComposeAsync(string id);

    Task UpdateOutboxStateAsync(string id, OutboxState state, int attempts, string? lastError, DateTimeOffset? nextAttemptUtc);

    /// <summary>Removes the row and its attachment blobs. A missing id is a no-op.</summary>
    Task DeleteOutboxItemAsync(string id);

    Task<int> CountOutboxItemsAsync();

    // ── Full-text search (#717) ──────────────────────────────────────────────────

    /// <summary>False when the SQLite build lacks FTS5 or the index could not be created; search then
    /// matches only what the message list holds.</summary>
    bool IsSearchIndexAvailable { get; }

    /// <summary>Starts indexing pending messages in the background, now and after each write that adds work.</summary>
    void StartBackgroundSearchIndexing();

    /// <summary>Indexes up to <paramref name="maxRows"/> pending messages, newest first; returns how many.</summary>
    Task<int> IndexPendingSearchAsync(int maxRows, System.Threading.CancellationToken ct = default);

    /// <summary>
    /// Cached messages matching an FTS5 expression, limited to the given folders when not null. Indexes one
    /// batch of pending work first unless told not to. Throws for an expression FTS5 rejects.
    /// </summary>
    Task<List<SearchHit>> FindMessagesAsync(
        string match,
        IReadOnlyCollection<(Guid AccountId, string FolderName)>? folders,
        bool indexPendingFirst = true,
        System.Threading.CancellationToken ct = default);

    /// <summary>
    /// How many cached messages in the given folders are dated <paramref name="since"/> or later, and how many
    /// of those have their full text — what the status bar reports about offline reading (#717).
    /// </summary>
    Task<(int Total, int Downloaded)> CountOfflineBodiesAsync(
        IReadOnlyCollection<(Guid AccountId, string FolderName)> folders, DateTimeOffset since,
        System.Threading.CancellationToken ct = default);

    /// <summary>
    /// Every cached message in the given accounts matching the query, newest first — a Search Results
    /// folder. <c>account:</c> conditions are left to the caller, which narrows the account list instead.
    /// </summary>
    Task<List<MailMessageSummary>> SearchSummariesAsync(
        MessageSearchQuery query, IReadOnlyCollection<Guid> accountIds, System.Threading.CancellationToken ct = default);
}

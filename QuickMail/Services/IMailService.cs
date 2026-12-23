using System;
using System.IO;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using QuickMail.Models;

namespace QuickMail.Services;

public interface IMailService : IDisposable
{
    Task ConnectAsync(AccountModel account, string? password = null, CancellationToken ct = default);
    Task DisconnectAsync(Guid accountId, CancellationToken ct = default);

    /// <summary>
    /// True if the account currently has a live backend registration (Graph: the resolved-account
    /// registration; IMAP: a connection pool). Used to decide whether an account needs a
    /// fresh <see cref="ConnectAsync"/> — e.g. after a mid-session re-consent that changed its
    /// token/scopes (#219), so an account that's stale in the VM but unregistered in the backend is
    /// reconnected without requiring an app restart.
    /// </summary>
    bool IsConnected(Guid accountId);
    Task<List<MailFolderModel>> GetFoldersAsync(Guid accountId, CancellationToken ct = default);
    Task<List<MailMessageSummary>> GetMessageSummariesAsync(
        Guid accountId, string folderName, int maxMessages, CancellationToken ct = default);

    /// <summary>
    /// Fetches messages delivered on or after <paramref name="since"/> using IMAP SEARCH SINCE.
    /// Results are sorted newest-first.
    /// </summary>
    Task<List<MailMessageSummary>> GetMessagesSinceDateAsync(
        Guid accountId, string folderName, DateTime since, CancellationToken ct = default);

    /// <summary>
    /// Incremental fetch for background sync.
    /// When <paramref name="sinceMessageId"/> is "0" (first sync), returns the last
    /// <paramref name="initialCount"/> messages. Otherwise the IMAP backend parses it as a UID and
    /// returns only messages with UID &gt; that value. The Graph backend ignores this argument and
    /// uses the folder's stored delta token instead (see the GraphChangeNotifier spec).
    /// </summary>
    Task<List<MailMessageSummary>> GetMessagesSinceAsync(
        Guid accountId, string folderName, string sinceMessageId, int initialCount, CancellationToken ct = default);
    Task<MailMessageDetail> GetMessageDetailAsync(
        Guid accountId, string folderName, string messageId, CancellationToken ct = default);

    /// <summary>
    /// Same as <see cref="GetMessageDetailAsync"/> but uses a background IMAP lease
    /// and does NOT set the Seen flag on the server. Intended for prefetching nearby
    /// messages into the local cache so subsequent opens are instant.
    /// </summary>
    Task<MailMessageDetail> PrefetchMessageDetailAsync(
        Guid accountId, string folderName, string messageId, CancellationToken ct = default);
    Task MarkReadAsync(Guid accountId, string folderName, string messageId, CancellationToken ct = default);
    Task MarkReadBatchAsync(Guid accountId, string folderName, IList<string> messageIds, CancellationToken ct = default);

    /// <summary>Sets or clears the server \Flagged flag on a single message.</summary>
    Task SetMessageFlaggedAsync(Guid accountId, string folderName, string messageId, bool flagged, CancellationToken ct = default);
    Task MoveToTrashAsync(Guid accountId, string folderName, string messageId, CancellationToken ct = default);
    Task MoveToTrashBatchAsync(Guid accountId, string folderName, IList<string> messageIds, CancellationToken ct = default);
    /// <summary>Permanently deletes messages already in Trash by setting \Deleted and expunging.</summary>
    Task PermanentlyDeleteBatchAsync(Guid accountId, string folderName, IList<string> messageIds, CancellationToken ct = default);
    /// <summary>Sends IMAP NOOP to keep the connection alive. Silently discards the client if the connection is stale.</summary>
    Task NoOpAsync(Guid accountId, CancellationToken ct = default);

    /// <summary>
    /// Counts messages in the Trash folder without opening other folders. 0 means known to be empty:
    /// this throws if that can't be found out, <see cref="TrashFolderNotFoundException"/> if there is no such folder.
    /// </summary>
    Task<int> CountTrashMessagesAsync(Guid accountId, CancellationToken ct = default);

    /// <summary>
    /// Permanently deletes everything in the Trash folder, and returns how many messages that was.
    /// Throws <see cref="TrashFolderNotFoundException"/> if the account has no such folder.
    /// </summary>
    Task<int> EmptyTrashAsync(Guid accountId, CancellationToken ct = default);

    /// <summary>
    /// Whether a cached id absent from this backend's listings means the message was deleted
    /// elsewhere, and so may be dropped from the local cache. True for every backend that lists a
    /// server-side mailbox.
    ///
    /// <para>False for POP3 (#128), where it is <b>not</b> a statement about efficiency but about
    /// safety: a POP3 server legitimately stops listing a message the moment it has been collected,
    /// and once collected the local store is the only copy in existence. Reconciling deletions
    /// against such a listing would delete the user's mail permanently, on the sweep after it
    /// arrived.</para>
    ///
    /// <para><b>This flag is a second lock, not a replacement for the first.</b>
    /// <c>Pop3MailService.MergeListing</c> unions its cached ids into every listing it returns, which
    /// is what makes the deletion arithmetic empty; that union stays load-bearing and must not be
    /// removed on the strength of this flag. The router resolves an unregistered account to the
    /// default (IMAP) backend, so a POP3 account that never registered would read as authoritative
    /// here and the union would be the only thing left standing between the sweep and the user's
    /// mail. What this flag adds is that the invariant is now visible to <c>SyncService</c>, instead
    /// of being an arithmetic coincidence it could break without noticing.</para>
    /// </summary>
    bool ListingIsAuthoritativeForDeletions(Guid accountId) => true;

    /// <summary>
    /// Whether this account's folders live in the local store rather than on a server, so that
    /// listing a folder reads the store and everything listed is already stored. False for every
    /// backend that fetches from a server mailbox.
    ///
    /// <para>True for POP3 (#1113), and two things follow from it in <c>MainViewModel</c>:</para>
    /// <list type="bullet">
    /// <item><b>View → Sync Range does not limit what a folder lists.</b> The store is the only copy of
    /// the mail, and the folder's unread count is a count of that store. Applying the range to the list
    /// downloads nothing less; it only hides mail the count still includes, with nothing in the folder
    /// to act on.</item>
    /// <item><b>A folder load is not written back to the store.</b> The rows were just read from it, and
    /// mail collected on the call was stored as it arrived, so the write would rewrite every row of the
    /// folder for nothing, on the UI thread, on every open.</item>
    /// </list>
    /// <para>This is about folder loads only: the sweep's window, and
    /// <see cref="GetMessagesSinceDateAsync"/>'s role as POP3's download trigger, are unchanged.</para>
    /// </summary>
    bool FoldersLiveInLocalStore(Guid accountId) => false;

    /// <summary>
    /// Whether a successful call for this account talked to its server, so that its outcome says
    /// whether the server can be reached (#1137). The app's online/offline verdict and the account
    /// list are fed only from calls this answers true for.
    /// <para><paramref name="folderName"/> is the folder a message fetch reads; null for any other
    /// call (a folder listing, reading one message or attachment).</para>
    /// <para>True for every backend that serves its mail from a server. A backend whose folders live
    /// in the local store answers false by default: what it returns came from the store. POP3
    /// overrides this for the one call that does reach its server, a fetch of the Inbox, which
    /// collects (once signed in, and only with a store to collect into). A backend with no server at
    /// all (opened message files) answers false for everything.</para>
    /// </summary>
    bool CallReachesServer(Guid accountId, string? folderName) => !FoldersLiveInLocalStore(accountId);

    Task<IList<string>> GetFolderMessageIdsAsync(Guid accountId, string folderName, CancellationToken ct = default);

    /// <summary>
    /// Every message id in the folder and, where the server can say so cheaply, which of them are unread.
    /// Throws when the listing fails or is cut short: a short listing would read as deletions.
    /// </summary>
    async Task<FolderListing> ListFolderAsync(Guid accountId, string folderName, CancellationToken ct = default)
        => new(await GetFolderMessageIdsAsync(accountId, folderName, ct).ConfigureAwait(false), UnreadIds: null);

    /// <summary>As <see cref="GetFolderMessageIdDatesAsync"/>, with whether it took more than one page; see
    /// <see cref="FolderListing.Paged"/>.</summary>
    async Task<(IReadOnlyList<(string Id, DateTimeOffset ReceivedUtc, bool IsRead)> Messages, bool Paged)> ListFolderDatesAsync(
        Guid accountId, string folderName, CancellationToken ct = default)
        => (await GetFolderMessageIdDatesAsync(accountId, folderName, ct).ConfigureAwait(false), Paged: false);

    /// <summary>
    /// Asks the server for messages matching <paramref name="query"/> (#717, phase 3), newest first, at most
    /// <paramref name="maxResults"/>. <paramref name="folderNames"/> are the folders to search where the server
    /// searches one folder at a time (IMAP); a server that searches the whole mailbox at once (Gmail, Microsoft
    /// Graph) may ignore them. Results are not cached. The default — POP3, and any backend with no search —
    /// finds nothing.
    /// </summary>
    Task<List<MailMessageSummary>> SearchServerAsync(
        Guid accountId, MessageSearchQuery query, IReadOnlyList<string> folderNames, int maxResults,
        CancellationToken ct = default)
        => Task.FromResult(new List<MailMessageSummary>());

    /// <summary>
    /// Lists every message in a folder as (id, receivedDateUtc, isRead) — the id listing plus each
    /// message's received timestamp and read state, in one server round-trip. The periodic sweep uses it
    /// to decide whether to fetch (#462): a folder's local cache only holds mail inside the SyncDays
    /// window, so it compares the <em>within-window</em> server ids against the cache to detect
    /// genuinely-new mail (fetching only then), while the full id set drives the deletion reconcile. The
    /// read state lets the sweep also reconcile read/unread changed by another client without a message
    /// fetch — which the pre-#462 full-window re-fetch did as a side effect. Same id-only cost profile as
    /// <see cref="GetFolderMessageIdsAsync"/> plus two projected fields.
    /// </summary>
    Task<IReadOnlyList<(string Id, DateTimeOffset ReceivedUtc, bool IsRead)>> GetFolderMessageIdDatesAsync(
        Guid accountId, string folderName, CancellationToken ct = default);

    /// <summary>
    /// Fetches plain-text previews for the given message ids in one folder open.
    /// Returns a mapping of message id → preview string (empty entries omitted).
    /// </summary>
    Task<IReadOnlyDictionary<string, string>> FetchPreviewsAsync(
        Guid accountId, string folderName, IList<string> messageIds,
        int maxLines, CancellationToken ct = default);

    /// <summary>
    /// The bare sender address(es) of the given messages in one folder, keyed by message id — what
    /// <see cref="MailMessageSummary.FromEmail"/> holds — for the one-time backfill of rows cached before that
    /// field existed (#803), each with the message's Message-ID, so the caller can check the id still names the
    /// message it cached (review of #806). Only IMAP needs it: Graph and POP3 rows can be filled from what is
    /// already cached, so the default finds nothing. Ids the server no longer has are simply missing from the result.
    /// </summary>
    Task<IReadOnlyDictionary<string, FetchedSender>> FetchSenderEmailsAsync(
        Guid accountId, string folderName, IList<string> messageIds, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyDictionary<string, FetchedSender>>(new Dictionary<string, FetchedSender>());

    /// <summary>
    /// Whether each of the given messages in one folder has an attachment, keyed by message id, with its Message-ID so
    /// the caller can check the id still names the message it cached (a renumbered folder), for the one-time
    /// pass over mail cached before the list carried the flag (#931). Only IMAP needs it: Graph and POP3 summaries
    /// always carried it, so the default finds nothing. Ids the server no longer has are missing from the result.
    /// </summary>
    Task<IReadOnlyDictionary<string, FetchedAttachmentFlag>> FetchAttachmentFlagsAsync(
        Guid accountId, string folderName, IList<string> messageIds, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyDictionary<string, FetchedAttachmentFlag>>(new Dictionary<string, FetchedAttachmentFlag>());

    Task<int> PollAsync(Guid accountId, string folderName, CancellationToken ct = default);

    /// <summary>
    /// Returns (Total, Unread) for the account's INBOX using an IMAP STATUS command.
    /// Cheaper than <see cref="GetFoldersAsync"/> — does not open any folder.
    /// </summary>
    Task<(int Total, int Unread)> GetInboxStatusAsync(Guid accountId, CancellationToken ct = default);

    /// <summary>Returns the full name of the Drafts folder, or null if none.</summary>
    Task<string?> FindDraftsFolderNameAsync(Guid accountId, CancellationToken ct = default);

    /// <summary>
    /// The folder Delete, Empty Trash and Delete Folder use as this account's Trash, looked up afresh,
    /// so a question can name it or a refusal can be given before the user is asked (#1211).
    /// <see cref="TrashLookup.None"/> only when the folders were listed and none is Trash, the one case
    /// where Delete Folder deletes a folder's mail for good (#1263); <see cref="TrashLookup.Unknown"/>
    /// when the folders could not be listed, or when the backend has no folder to name (Graph's
    /// Deleted Items is fixed, and the server itself refuses deleting it; POP3's Trash is built in).
    /// Throws when the connection drops or the lookup is cancelled.
    /// </summary>
    Task<TrashLookup> FindTrashFolderAsync(Guid accountId, CancellationToken ct = default) =>
        Task.FromResult(TrashLookup.Unknown);

    /// <summary>
    /// <see cref="FindTrashFolderAsync"/> and the number of messages in that Trash now, for the Empty
    /// Trash question (#1325). The count is null when it could not be had, without losing the lookup.
    /// A backend that can do both on one connection does (IMAP: one lease, one folder list); this
    /// default asks for one after the other. Throws as <see cref="FindTrashFolderAsync"/> does.
    /// </summary>
    async Task<(TrashLookup Lookup, int? Count)> FindTrashFolderAndCountAsync(Guid accountId, CancellationToken ct = default)
    {
        var lookup = await FindTrashFolderAsync(accountId, ct).ConfigureAwait(false);
        if (lookup.AccountHasNoTrash) return (lookup, null);
        try
        {
            return (lookup, await CountTrashMessagesAsync(accountId, ct).ConfigureAwait(false));
        }
        catch (Exception ex)
        {
            LogService.Debug($"Trash count failed for {accountId}: {ex.Message}");
            return (lookup, null);
        }
    }

    /// <summary>
    /// Saves a draft to the server Drafts folder.
    /// If <paramref name="replaceMessageId"/> is provided the old draft is deleted first.
    /// Returns the message id of the newly appended message.
    /// </summary>
    Task<string> AppendDraftAsync(Guid accountId, ComposeModel draft, string? replaceMessageId, CancellationToken ct = default);

    /// <summary>
    /// Appends a sent message to the server Sent folder so it appears in the Sent view.
    /// Providers that file their own copy of sent mail (Gmail, iCloud, Outlook.com) are detected
    /// by <see cref="ComposeModel.OutgoingMessageId"/> where the backend can look, and then
    /// nothing is added (#811).
    /// </summary>
    Task AppendToSentAsync(Guid accountId, ComposeModel sent, CancellationToken ct = default);

    /// <summary>Downloads and decodes a single attachment by its IMAP body-part specifier.</summary>
    Task<byte[]> DownloadAttachmentAsync(Guid accountId, string folderName, string messageId, string partSpecifier, CancellationToken ct = default);

    /// <summary>
    /// Writes the original message — every byte as the server holds it, attachments included — to
    /// <paramref name="destination"/>, for saving as a .eml file (#728). Streamed, not returned as an
    /// array: a message can be hundreds of megabytes, and holding copies of it in memory is a
    /// denial of service a hostile server or sender can aim at. Never a copy rebuilt from the cached
    /// parts: a saved file that claims to be the original must be. Must not mark the message read.
    /// <para>Throws <see cref="MessageOriginalUnavailableException"/> when the original exists nowhere
    /// QuickMail can reach; a connection failure propagates as itself, so the caller can tell
    /// "offline, try later" from "gone". On any failure <paramref name="destination"/> may hold part
    /// of the message; the caller discards it. The default is for backends with no way to get it.</para>
    /// </summary>
    Task CopyOriginalMessageToAsync(Guid accountId, string folderName, string messageId, Stream destination, CancellationToken ct = default)
        => Task.FromException(new MessageOriginalUnavailableException("This account cannot provide the original message."));

    /// <summary>
    /// The message's header block as the server holds it — every header line, folding intact, up to
    /// the blank line that starts the body — for Full headers in Message Properties. Fetches the
    /// headers and nothing more where the backend can: the body and its attachments may be hundreds
    /// of megabytes. Must not mark the message read.
    /// <para>Throws <see cref="MessageOriginalUnavailableException"/> as
    /// <see cref="CopyOriginalMessageToAsync"/> does; a connection failure propagates as itself. The
    /// default is for backends with no way to get them.</para>
    /// </summary>
    Task<MessageHeaders> GetRawHeadersAsync(Guid accountId, string folderName, string messageId, CancellationToken ct = default)
        => Task.FromException<MessageHeaders>(new MessageOriginalUnavailableException("This account cannot provide the message's headers."));

    // ── Copy / Move messages ─────────────────────────────────────────────────
    /// <summary>
    /// Whether <see cref="AppendMessageAsync"/> works for this account: whether messages from another
    /// account can be moved or copied into it (#929). False by default.
    /// </summary>
    bool CanAppendMessages(Guid accountId) => false;

    /// <summary>
    /// Adds a message to <paramref name="folderName"/> from its original (the bytes
    /// <see cref="CopyOriginalMessageToAsync"/> writes), keeping whether it was read and flagged and,
    /// where the backend can, when it arrived. How messages move and copy between accounts (#929):
    /// <see cref="MoveMessagesAsync"/> and <see cref="CopyMessagesAsync"/> work by folder name over the
    /// source account's own connection and cannot reach another account.
    /// </summary>
    Task AppendMessageAsync(Guid accountId, string folderName, Stream original, bool isRead, bool isFlagged,
                            DateTimeOffset received, CancellationToken ct = default)
        => Task.FromException(new NotSupportedException("This account cannot take messages from another account."));
    Task CopyMessagesAsync(Guid accountId, string folderName, IList<string> messageIds, string destinationFolder, CancellationToken ct = default);
    Task MoveMessagesAsync(Guid accountId, string folderName, IList<string> messageIds, string destinationFolder, CancellationToken ct = default);

    // ── Folder CRUD ──────────────────────────────────────────────────────────
    Task CreateFolderAsync(Guid accountId, string? parentFolderName, string name, CancellationToken ct = default);
    Task DeleteFolderAsync(Guid accountId, string folderName, CancellationToken ct = default);

    /// <summary>
    /// Deletes a folder, its mail going to Trash. On an account with no Trash the mail would be deleted
    /// for good, which happens only when <paramref name="deleteMailIfNoTrash"/> says the user agreed to
    /// that; otherwise a folder that holds mail is left alone and <see cref="TrashFolderNotFoundException"/>
    /// is thrown, so the caller can ask (#1263). The overload without it never deletes mail for good.
    /// Backends whose folder delete is always recoverable (Graph, POP3) ignore the flag.
    /// </summary>
    Task DeleteFolderAsync(Guid accountId, string folderName, bool deleteMailIfNoTrash, CancellationToken ct = default)
        => DeleteFolderAsync(accountId, folderName, ct);
    /// <summary>
    /// Renames a folder and optionally moves it under <paramref name="newParentFolderName"/>. A null
    /// or empty parent keeps the folder where it is, on every backend (#1083); to move a folder,
    /// including to the top level, use <see cref="MoveFolderAsync"/>, whose null means the top level.
    /// <para>Returns the folder's <see cref="Models.MailFolderModel.FullName"/> after the rename. On
    /// IMAP that is a new path, and the paths of every folder inside it change with it; Microsoft 365
    /// and POP3 name folders by id, which a rename keeps, so they return <paramref name="folderName"/>.</para>
    /// </summary>
    Task<string> RenameFolderAsync(Guid accountId, string folderName, string newName, string? newParentFolderName, CancellationToken ct = default);

    /// <summary>
    /// Moves a folder, keeping its name, under <paramref name="newParentFolderName"/>; null moves it
    /// to the top level of the account, beside Inbox (#954). A backend that cannot put a folder there
    /// throws with a sentence the caller can show as is. Default: not supported, for test doubles and
    /// any backend with no folders of its own.
    /// </summary>
    Task MoveFolderAsync(Guid accountId, string folderName, string? newParentFolderName, CancellationToken ct = default)
        => Task.FromException(new NotSupportedException("This account cannot move folders."));
    /// <summary>Recursively copies a folder and all its messages into a new parent folder.</summary>
    Task CopyFolderAsync(Guid accountId, string folderName, string? destinationParentName, CancellationToken ct = default);
}

/// <summary>
/// What a folder holds on the server. <see cref="UnreadIds"/> is null when the backend did not say.
/// <see cref="Paged"/> is true when it was read in more than one page: mail moving in or out meanwhile can
/// shift a message past a page boundary, so that no page lists it.
/// </summary>
public sealed record FolderListing(IList<string> Ids, IReadOnlySet<string>? UnreadIds, bool Paged = false);

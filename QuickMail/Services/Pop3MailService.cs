using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MailKit.Net.Pop3;
using MimeKit;
using QuickMail.Helpers;
using QuickMail.Models;

namespace QuickMail.Services;

/// <summary>
/// <see cref="IMailService"/> implementation for POP3/SMTP accounts (#128). Send goes through the
/// ordinary <see cref="SmtpService"/> path — only receive is POP3.
///
/// <para>How it differs from <see cref="ImapMailService"/>, and why the difference is structural
/// rather than incidental:</para>
/// <list type="bullet">
/// <item>POP3 has one mailbox drop, no folders, no server-side per-message state, and no way to
/// fetch part of a message. So every message is downloaded whole at sync time and everything the
/// user does to it afterwards — read/unread, flags, move, delete-to-Trash — is local.</item>
/// <item><b>The local store is the only copy.</b> Once a message is collected (and, with
/// leave-on-server off, dropped from the server) nothing can fetch it again. That single fact drives
/// the sync contract below: no code path may delete cached mail because a server listing did not
/// mention it.</item>
/// <item>Four built-in folders are exposed — Inbox, Sent, Drafts, Trash — and only the Inbox is
/// backed by the server. Any other folder is one the user made (#794): it exists only in the store
/// (<see cref="Pop3LocalFolder"/>), is filed under an opaque id that never changes, and nests by
/// <see cref="MailFolderModel.ParentId"/> — the shape Microsoft 365 folders already have, so the
/// tree, the pickers and folder paths need nothing new. The built-in four cannot be renamed, moved or
/// deleted.</item>
/// </list>
///
/// <para><b>The sync contract (#462).</b> <c>SyncService</c> routes any folder whose max message key
/// is "0" — which is every POP3 folder, since UIDLs are not numeric — through its id-diff sweep. That
/// sweep asks a backend three things, and each answer here is chosen so the sweep behaves correctly
/// against a mailbox the server keeps deleting from:</para>
/// <list type="number">
/// <item><see cref="GetFolderMessageIdDatesAsync"/> returns the UNION of the server's UIDLs and the
/// ids already cached. The union is what makes the sweep's deletion reconcile a no-op: cached ids
/// are never "missing from the server", so collected mail is never purged. Cached rows report their
/// cached read state (so the read reconcile is a no-op too — POP3 has no server-side read state to
/// reconcile against), and UIDLs we have never seen are reported as arriving now, which is what
/// tells the sweep there is something to fetch.</item>
/// <item><see cref="GetMessagesSinceDateAsync"/> is therefore the download trigger, not a store
/// read: the sweep calls it when the listing showed something new, and the messages it returns are
/// what reaches rules, the message list and the new-mail toast.</item>
/// <item><see cref="GetFolderMessageIdsAsync"/> answers from the store alone, so the older
/// <c>ReconcileFolderAsync</c> path (taken when a server happens to issue numeric UIDLs, giving the
/// folder a real high-water mark) also diffs the cache against itself and deletes nothing.</item>
/// </list>
/// </summary>
public class Pop3MailService : IMailService
{
    internal const string InboxFolder  = "Inbox";
    internal const string SentFolder   = "Sent";
    internal const string DraftsFolder = "Drafts";
    internal const string TrashFolder  = "Trash";

    /// <summary>Prefix for the synthetic ids of locally-authored messages (sent mail, drafts).
    /// A real UIDL never collides with it, and <see cref="PermanentlyDeleteBatchAsync"/> uses it to
    /// know an id was never on the server.</summary>
    internal const string LocalIdPrefix = "local-";

    /// <summary>The built-in folders of a POP3 account. Every other folder is a <see cref="Pop3LocalFolder"/>.</summary>
    internal static readonly string[] BuiltInFolders = [InboxFolder, SentFolder, DraftsFolder, TrashFolder];

    /// <summary>Prefix of a local folder's id (#794). No built-in name starts with it.</summary>
    internal const string LocalFolderPrefix = "folder-";

    /// <summary>
    /// <see cref="MailFolderModel.ParentId"/> of a top-level local folder. Not null, because a null
    /// ParentId means "IMAP-style path in FullName" to <c>FolderTreeBuilder</c> and
    /// <c>FolderPaths</c>, and this folder's FullName is an opaque id; an id that matches no folder is
    /// how both of them already root a Microsoft 365 top-level folder.
    /// </summary>
    internal const string TopLevelParentId = "";

    private readonly ILocalStoreService _store;
    private readonly bool _onlineMode;

    private readonly ConcurrentDictionary<Guid, AccountModel> _accounts  = new();
    private readonly ConcurrentDictionary<Guid, string>       _passwords = new();

    /// <summary>
    /// One POP3 session per account at a time. Not an optimization: RFC 1939 gives the server an
    /// exclusive-access lock on the maildrop for the life of a session, so a second concurrent
    /// connection is refused outright by most servers. The sweep can call the listing and the
    /// download back to back, so this is load-bearing.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _locks = new();

    /// <summary>
    /// Serializes filing mail against changing folders (#794). Each checks that a folder exists and
    /// then writes, so without this a rule could file a message into a folder between a delete
    /// reading the folder list and removing it — leaving the message under an id no folder has,
    /// unreachable from every part of the UI. Local and quick, so one lock serves every account.
    /// </summary>
    private readonly SemaphoreSlim _folderLock = new(1, 1);

    private bool _disposed;

    public Pop3MailService(ILocalStoreService store, bool onlineMode = false)
    {
        _store      = store;
        _onlineMode = onlineMode;
    }

    // ── Connect / Disconnect ──────────────────────────────────────────────────

    public async Task ConnectAsync(AccountModel account, string? password = null, CancellationToken ct = default)
    {
        ThrowIfDisposed();

        if (string.IsNullOrEmpty(password))
            throw new InvalidOperationException(
                $"POP3 account {account.AuthUsername} has no password. POP3 accounts authenticate with a password; " +
                "OAuth is not offered for this backend.");

        // Probe first, register second, so a failed sign-in does not leave the account looking
        // connected to IsConnected (and so the router never dispatches work at a bad credential).
        // A failed probe also drops any earlier registration (#1137): after the server or password
        // changed, that one would go on collecting with the OLD settings, and an Inbox fetch would
        // count as the server answering for an account that no longer points at it.
        //
        // The probe takes the account's maildrop lock like every other session (RunMaildropSessionAsync),
        // so a connect never overlaps another connect for the account or QuickMail's own collection:
        // a second concurrent session is refused by most servers ("-ERR [IN-USE]"), which would read as
        // the server refusing the sign-in.
        var sem = _locks.GetOrAdd(account.Id, _ => new SemaphoreSlim(1, 1));
        // The wait has its own limit, shorter than any caller's connect timeout, so running out of it is
        // told apart from a real cancellation: QuickMail's own session held the maildrop (a long first
        // collection, say), the server was never asked, and the caller records a connect not attempted
        // rather than an unreachable server. A cancellation of ct (the user cancelling, or the caller's
        // own timeout) propagates as one.
        if (!await sem.WaitAsync(MaildropLockWait, ct))
            throw new MaildropBusyException();
        try
        {
            // The registration this call found. A failed probe removes that one only — under the lock
            // nothing else can register meanwhile, and TryRemove with the pair says so in code.
            _accounts.TryGetValue(account.Id, out var found);
            _passwords.TryGetValue(account.Id, out var foundPassword);
            try
            {
                using var client = await OpenConnectionAsync(account, password, ct);
                await client.DisconnectAsync(quit: false, ct);
            }
            catch
            {
                if (found is not null)
                    _accounts.TryRemove(new KeyValuePair<Guid, AccountModel>(account.Id, found));
                if (foundPassword is not null)
                    _passwords.TryRemove(new KeyValuePair<Guid, string>(account.Id, foundPassword));
                throw;
            }

            _accounts[account.Id]  = account;
            _passwords[account.Id] = password;
        }
        finally
        {
            sem.Release();
        }
    }

    /// <summary>
    /// Forgets the account's registration and credential, so nothing can open a new session for it.
    /// <para>The maildrop lock is deliberately left in <see cref="_locks"/>. Disposing it here would
    /// be safe only if no session were in flight, and this is reachable while one is: a sweep holding
    /// the semaphore would get <see cref="ObjectDisposedException"/> out of its <c>finally</c>, and a
    /// reconnect would then build a second semaphore and allow the concurrent maildrop session
    /// RFC 1939 forbids.</para>
    /// <para>The cost is that Test Connection, which mints a throwaway account id per press, leaves
    /// one semaphore behind each time — a few dozen bytes, bounded by button presses. That is the
    /// cheaper side of the trade: the other side risks breaking a sweep mid-collection, and for POP3
    /// the sweep is what holds the only copy of the user's mail. All of them are released in
    /// <see cref="Dispose"/>.</para>
    /// </summary>
    public Task DisconnectAsync(Guid accountId, CancellationToken ct = default)
    {
        _accounts.TryRemove(accountId, out _);
        _passwords.TryRemove(accountId, out _);
        return Task.CompletedTask;
    }

    /// <summary>
    /// True once <see cref="ConnectAsync"/> has authenticated successfully. POP3 holds no persistent
    /// connection — a session is opened per operation — so registration, not a live socket, is the
    /// analogue of IMAP's connection pool.
    /// </summary>
    public bool IsConnected(Guid accountId) => _accounts.ContainsKey(accountId);

    /// <summary>
    /// Never. A POP3 server stops listing a message as soon as it has been collected, and by then
    /// this store holds the only copy — so "the server no longer lists it" must never mean "delete
    /// it". See the sync contract on this class.
    /// </summary>
    public bool ListingIsAuthoritativeForDeletions(Guid accountId) => false;

    /// <summary>
    /// Always (#1113). Every folder here is read from the store, which holds the only copy, and
    /// <see cref="GetFoldersAsync"/> counts every row of it. A folder listed through the Sync Range
    /// hid mail older than the range while its unread count still included it: a user who deleted
    /// everything a folder showed was left with "600 unread" and nothing to select.
    /// </summary>
    public bool FoldersLiveInLocalStore(Guid accountId) => true;

    /// <summary>
    /// Only a fetch of the Inbox talks to the server, because that fetch collects
    /// (<see cref="DownloadNewMessagesAsync"/>), and only once the account has signed in and there is
    /// a store to collect into. Everything else, the folder list included, is read from the store.
    /// </summary>
    public bool CallReachesServer(Guid accountId, string? folderName) =>
        CallReachesServer(_onlineMode, folderName, signedIn: _accounts.ContainsKey(accountId));

    /// <summary>
    /// How long a connect waits for the account's maildrop lock before giving up as "busy". Shorter
    /// than the 30-second first connect attempt, so it is never mistaken for that timeout. Settable so
    /// tests do not wait.
    /// </summary>
    internal TimeSpan MaildropLockWait { get; set; } = TimeSpan.FromSeconds(20);

    /// <summary>
    /// The rule behind <see cref="CallReachesServer(Guid, string?)"/>, on its own so a test double
    /// standing in for this service answers exactly as it does rather than restating the rule.
    /// </summary>
    internal static bool CallReachesServer(bool onlineMode, string? folderName, bool signedIn) =>
        !onlineMode && folderName is not null && IsInbox(folderName) && signedIn;

    // ── Folders ───────────────────────────────────────────────────────────────

    /// <summary>
    /// The four built-in folders and every folder the user made, with counts read from the local
    /// store so the folder tree shows real unread numbers (there is no server-side STATUS to ask).
    /// </summary>
    public async Task<List<MailFolderModel>> GetFoldersAsync(Guid accountId, CancellationToken ct = default)
    {
        var folders = new List<MailFolderModel>
        {
            new() { AccountId = accountId, FullName = InboxFolder,  DisplayName = "Inbox",  Kind = SpecialFolderKind.Inbox },
            new() { AccountId = accountId, FullName = SentFolder,   DisplayName = "Sent",   Kind = SpecialFolderKind.Sent,   ExcludeFromAllMail = true },
            new() { AccountId = accountId, FullName = DraftsFolder, DisplayName = "Drafts", Kind = SpecialFolderKind.Drafts, ExcludeFromAllMail = true },
            new() { AccountId = accountId, FullName = TrashFolder,  DisplayName = "Trash",  Kind = SpecialFolderKind.Trash,  ExcludeFromAllMail = true },
        };

        if (_onlineMode) return folders;

        // Not caught: a listing without the user's folders would replace the cached folder list and
        // make them vanish from the tree without a word. Throwing leaves the caller's last good list
        // in place, as for an IMAP account whose server cannot be reached.
        foreach (var local in await _store.LoadPop3LocalFoldersAsync(accountId))
            folders.Add(new()
            {
                AccountId   = accountId,
                FullName    = local.Id,
                DisplayName = local.DisplayName,
                ParentId    = local.ParentId ?? TopLevelParentId,
            });

        try
        {
            // One grouped aggregate for every folder, rather than a scan per folder that each build a
            // dictionary of every id in a folder only to count it.
            var counts = await _store.CountMessagesByFolderAsync(accountId);
            foreach (var f in folders)
            {
                if (!counts.TryGetValue(f.FullName, out var c)) continue;
                f.MessageCount = c.Total;
                f.UnreadCount  = c.Unread;
            }
        }
        catch (Exception ex)
        {
            // Counts are cosmetic; a store hiccup must not cost the user their folder list.
            LogService.Log($"POP3: failed to count folders for account {accountId}", ex);
        }
        return folders;
    }

    // ── Message fetch ─────────────────────────────────────────────────────────

    public async Task<List<MailMessageSummary>> GetMessageSummariesAsync(
        Guid accountId, string folderName, int maxMessages, CancellationToken ct = default)
        => await LoadFromStoreAsync(accountId, folderName, maxMessages);

    /// <summary>
    /// The sweep's fetch, and therefore the download trigger — see the sync contract on the class.
    /// Collects anything new from the server first, then returns the folder's messages inside the
    /// window PLUS everything collected on this call, so the sweep surfaces every arrival through
    /// the ordinary path (rules, list, toast).
    /// <para>The union matters: the window test reads the message's own Date header, and a message
    /// arriving today can carry an older one — delayed delivery, resent mail, spam forging its
    /// date. Filtering the return by header date alone would download and store such a message
    /// while permanently hiding it from rules and the open list.</para>
    /// <para>The one deliberate exception is the account's first collection ever, which stays
    /// window-filtered: a first sync of a mailbox holding a years-long backlog puts all of it in
    /// the Inbox without announcing each message as a new arrival.</para>
    /// </summary>
    public async Task<List<MailMessageSummary>> GetMessagesSinceDateAsync(
        Guid accountId, string folderName, DateTime since, CancellationToken ct = default)
    {
        List<MailMessageSummary> downloaded = [];
        bool firstCollection = false;
        if (IsInbox(folderName))
            (downloaded, firstCollection) = await DownloadNewMessagesAsync(accountId, ct);

        var sinceUtc = since.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(since, DateTimeKind.Utc)
            : since.ToUniversalTime();

        // Date-filtered in SQL. The store is the whole of a POP3 account's mail and nothing prunes
        // it, so loading the folder to discard most of it costs more every year the account exists.
        var window = await LoadFromStoreAsync(accountId, folderName, sinceUtc);
        if (firstCollection || downloaded.Count == 0) return window;

        // Anything downloaded on this call but dated outside the window still has to be returned —
        // see the union note above. The instance StoreMessageAsync returned is what goes back: it is
        // the row that was just written, and a message arriving off a POP3 server carries no flag,
        // so there is no user flag state for a store re-read to protect.
        var inWindow = new HashSet<string>(window.Select(m => m.MessageId), StringComparer.Ordinal);
        window.AddRange(downloaded.Where(d => !inWindow.Contains(d.MessageId)));
        return window;
    }

    /// <summary>
    /// Incremental fetch. <paramref name="sinceMessageId"/> is ignored — POP3 has no high-water mark
    /// and UIDLs carry no order, so the local store's id set is what decides which messages are new.
    /// Returns only the messages actually downloaded on this call.
    /// </summary>
    public async Task<List<MailMessageSummary>> GetMessagesSinceAsync(
        Guid accountId, string folderName, string sinceMessageId, int initialCount, CancellationToken ct = default)
        => IsInbox(folderName)
            ? (await DownloadNewMessagesAsync(accountId, ct)).Downloaded
            : [];

    public async Task<MailMessageDetail> GetMessageDetailAsync(
        Guid accountId, string folderName, string messageId, CancellationToken ct = default)
    {
        if (_onlineMode)
            throw new InvalidOperationException(OnlineModeExplanation);

        var detail = await _store.LoadDetailAsync(accountId, folderName, messageId);
        if (detail is null)
            throw new InvalidOperationException(
                $"POP3 message {messageId} is not in the local store. POP3 messages are only readable " +
                "after they have been downloaded by a sync.");
        return detail;
    }

    public Task<MailMessageDetail> PrefetchMessageDetailAsync(
        Guid accountId, string folderName, string messageId, CancellationToken ct = default)
        => GetMessageDetailAsync(accountId, folderName, messageId, ct);

    // ── State mutations (local-only) ──────────────────────────────────────────

    public async Task MarkReadAsync(Guid accountId, string folderName, string messageId, CancellationToken ct = default)
    {
        if (_onlineMode) return;
        await _store.UpdateIsReadAsync(accountId, folderName, messageId, isRead: true);
    }

    public async Task MarkReadBatchAsync(Guid accountId, string folderName, IList<string> messageIds, CancellationToken ct = default)
    {
        if (_onlineMode) return;
        await _store.UpdateIsReadBatchAsync(messageIds.Select(id => (accountId, folderName, id)), isRead: true);
    }

    public async Task MarkUnreadBatchAsync(Guid accountId, string folderName, IList<string> messageIds, CancellationToken ct = default)
    {
        if (_onlineMode) return;
        await _store.UpdateIsReadBatchAsync(messageIds.Select(id => (accountId, folderName, id)), isRead: false);
    }

    public async Task SetMessageFlaggedAsync(Guid accountId, string folderName, string messageId, bool flagged, CancellationToken ct = default)
    {
        if (_onlineMode) return;
        await _store.UpdateFlagIdAsync(accountId, folderName, messageId,
            flagged ? FlagDefinition.BuiltInFlagId.ToString() : null);
    }

    // ── Delete (local Trash, then the server) ─────────────────────────────────

    public Task MoveToTrashAsync(Guid accountId, string folderName, string messageId, CancellationToken ct = default)
        => MoveLocalAsync(accountId, folderName, TrashFolder, [messageId], copy: false);

    public Task MoveToTrashBatchAsync(Guid accountId, string folderName, IList<string> messageIds, CancellationToken ct = default)
        => MoveLocalAsync(accountId, folderName, TrashFolder, messageIds, copy: false);

    /// <summary>
    /// Removes messages from the local store, and — only when the account is set to remove collected
    /// mail from the server — issues the matching DELEs first. If the server can't be reached this
    /// throws with the local copies still there, so the delete can be tried again; removing them
    /// first left nothing for a retry to act on, and the mail stayed on the server for good.
    /// <para>The DELE is addressed by index, and indexes are only meaningful within one session, so
    /// every id is re-resolved against a fresh UIDL listing first. An id no longer listed (another
    /// client collected it) is skipped rather than deleted by position: deleting the wrong message
    /// off a POP3 server destroys the only copy.</para>
    /// </summary>
    public async Task PermanentlyDeleteBatchAsync(
        Guid accountId, string folderName, IList<string> messageIds, CancellationToken ct = default)
    {
        if (_onlineMode) return;   // nothing was ever collected; see LoadFromStoreAsync

        // Locally-authored mail (sent, drafts) was never on the server; nothing to delete there.
        var serverIds = messageIds.Where(id => !id.StartsWith(LocalIdPrefix, StringComparison.Ordinal)).ToList();

        // Record the destruction BEFORE any early return. With leave-on-server on, the server
        // keeps listing these UIDLs — the ledger is the only thing standing between "Empty Trash"
        // and the same mail re-downloading into the Inbox on the very next sweep.
        await _store.AddPop3CollectedUidlsAsync(accountId, serverIds);

        if (!_accounts.TryGetValue(accountId, out var account) || account.Pop3LeaveMailOnServer || serverIds.Count == 0)
        {
            await _store.DeleteSummariesAsync(accountId, folderName, messageIds);
            return;
        }

        var wanted = new HashSet<string>(serverIds, StringComparer.Ordinal);
        var anyDeleted = await RunMaildropSessionAsync(accountId, async client =>
        {
            var uidls = await client.GetMessageUidsAsync(ct);

            bool deleted = false;
            for (int i = 0; i < uidls.Count; i++)
            {
                if (!wanted.Contains(uidls[i])) continue;
                await client.DeleteMessageAsync(i, ct);
                deleted = true;
            }

            return (Result: deleted, Quit: deleted);
        }, ct);

        await _store.DeleteSummariesAsync(accountId, folderName, messageIds);

        LogService.Log($"POP3 [{account.AccountLabel}]: permanently deleted {serverIds.Count} message(s) locally, {(anyDeleted ? "and on the server" : "none still on the server")}.");
    }

    public async Task<int> EmptyTrashAsync(Guid accountId, CancellationToken ct = default)
    {
        if (_onlineMode) return 0;

        var trashIds = await _store.GetAllMessageIdsAsync(accountId, TrashFolder);
        if (trashIds.Count == 0) return 0;
        await PermanentlyDeleteBatchAsync(accountId, TrashFolder, trashIds.ToList(), ct);
        return trashIds.Count;
    }

    public async Task<int> CountTrashMessagesAsync(Guid accountId, CancellationToken ct = default)
        => _onlineMode ? 0 : (await _store.GetAllMessageIdsAsync(accountId, TrashFolder)).Count;

    // ── Sent / Drafts (local-only) ────────────────────────────────────────────

    public async Task AppendToSentAsync(Guid accountId, ComposeModel sent, CancellationToken ct = default)
    {
        // The message has already been sent over SMTP by the time this is called; with no store there
        // is simply nowhere to file the copy, which is the same bargain --online makes for IMAP.
        if (_onlineMode) return;

        _accounts.TryGetValue(accountId, out var account);
        var msg = MimeMessageBuilder.Build(sent, account ?? new AccountModel { Id = accountId }, null);
        var id  = NewLocalId();
        await StoreMessageAsync(accountId, id, msg, SentFolder, isRead: true, ct);
    }

    public async Task<string> AppendDraftAsync(
        Guid accountId, ComposeModel draft, string? replaceMessageId, CancellationToken ct = default)
    {
        if (_onlineMode)
            throw new InvalidOperationException(OnlineModeExplanation);

        if (replaceMessageId is not null)
            await _store.DeleteSummariesAsync(accountId, DraftsFolder, [replaceMessageId]);

        _accounts.TryGetValue(accountId, out var account);
        var msg = MimeMessageBuilder.Build(draft, account ?? new AccountModel { Id = accountId }, null);
        var id  = NewLocalId();
        await StoreMessageAsync(accountId, id, msg, DraftsFolder, isRead: true, ct);
        return id;
    }

    public Task<string?> FindDraftsFolderNameAsync(Guid accountId, CancellationToken ct = default)
        => Task.FromResult<string?>(DraftsFolder);

    // ── Attachments (served from the stored message bytes) ────────────────────

    public async Task<byte[]> DownloadAttachmentAsync(
        Guid accountId, string folderName, string messageId, string partSpecifier, CancellationToken ct = default)
    {
        if (_onlineMode)
            throw new InvalidOperationException(OnlineModeExplanation);

        var mimeBytes = await _store.LoadMimeBytesAsync(accountId, folderName, messageId)
            ?? throw new InvalidOperationException(
                $"No stored message bytes for POP3 message {messageId} in {folderName}, so its attachment " +
                "cannot be extracted. POP3 cannot re-fetch a single part from the server.");

        using var ms = new MemoryStream(mimeBytes);
        var message  = await MimeMessage.LoadAsync(ms, ct);

        return await ExtractPartAsync(message, messageId, partSpecifier, ct);
    }

    /// <summary>
    /// One part of a parsed message, as DownloadAttachmentAsync returns it: an inline picture by its
    /// Content-ID, or an attachment by its index in <see cref="MimeMessage.Attachments"/>. Shared with
    /// <see cref="OpenedMessageService"/>, which holds .eml files the same way this holds collected mail.
    /// </summary>
    internal static async Task<byte[]> ExtractPartAsync(MimeMessage message, string messageId, string partSpecifier, CancellationToken ct)
    {
        // A picture sent inside the message is addressed by its Content-ID (#729; see InlineImagesOf).
        if (partSpecifier.StartsWith(InlinePartPrefix, StringComparison.Ordinal))
        {
            var cid = partSpecifier[InlinePartPrefix.Length..];
            var inlinePart = message.BodyParts.OfType<MimePart>()
                .FirstOrDefault(p => string.Equals(p.ContentId, cid, StringComparison.OrdinalIgnoreCase)
                                     && p.Content is not null)
                ?? throw new InvalidOperationException($"Picture '{cid}' is not in POP3 message {messageId}.");
            using var inlineBuf = new MemoryStream();
            await inlinePart.Content!.DecodeToAsync(inlineBuf, ct);
            return inlineBuf.ToArray();
        }

        var parts    = message.Attachments.ToList();

        if (!int.TryParse(partSpecifier, out var idx) || idx < 0 || idx >= parts.Count)
            throw new InvalidOperationException(
                $"Attachment '{partSpecifier}' is out of range for POP3 message {messageId} ({parts.Count} attachment(s)).");

        // A forwarded email attached as message/rfc822 is a MessagePart, not a MimePart. Serialize
        // the embedded message as .eml bytes — the same answer ImapMailService gives for this part
        // type — rather than throwing at the only copy the user will ever have.
        if (parts[idx] is MessagePart msgPart && msgPart.Message is not null)
        {
            using var eml = new MemoryStream();
            await msgPart.Message.WriteToAsync(eml, ct);
            return eml.ToArray();
        }

        if (parts[idx] is not MimePart part || part.Content is null)
            throw new InvalidOperationException(
                $"Attachment {idx} of POP3 message {messageId} is not a decodable MIME part.");

        using var buf = new MemoryStream();
        await part.Content.DecodeToAsync(buf, ct);
        return buf.ToArray();
    }

    // ── Poll / keepalive / status ─────────────────────────────────────────────

    public async Task<int> PollAsync(Guid accountId, string folderName, CancellationToken ct = default)
        => (await DownloadNewMessagesAsync(accountId, ct)).Downloaded.Count;

    /// <summary>No-op: POP3 keeps no connection open between operations, so there is nothing to keep alive.</summary>
    public Task NoOpAsync(Guid accountId, CancellationToken ct = default) => Task.CompletedTask;

    public async Task<(int Total, int Unread)> GetInboxStatusAsync(Guid accountId, CancellationToken ct = default)
    {
        if (_onlineMode) return (0, 0);

        var counts = await _store.CountMessagesByFolderAsync(accountId);
        return counts.TryGetValue(InboxFolder, out var inbox) ? inbox : (0, 0);
    }

    // ── Id listings (the sweep's input — see the sync contract on the class) ──

    /// <summary>
    /// Store-backed by design. The deletion reconcile diffs the cache against this, so answering
    /// from the server would delete every message the server has already dropped — which, with
    /// leave-on-server off, is all of them.
    /// </summary>
    public async Task<IList<string>> GetFolderMessageIdsAsync(
        Guid accountId, string folderName, CancellationToken ct = default)
        => _onlineMode ? [] : (await _store.GetAllMessageIdsAsync(accountId, folderName)).ToList();

    /// <summary>
    /// The union of what the server lists and what the cache holds — see the sync contract on the
    /// class for why each half is there.
    /// <para>Cached rows carry their cached date and read state. Server UIDLs we have not seen are
    /// reported as received now: their real date is inside the message, which POP3 cannot show us
    /// without downloading it, and "now" is the answer that puts them inside the sweep's window so
    /// the fetch actually happens.</para>
    /// <para>Only the Inbox contacts the server; every other folder has no server side, and in
    /// <c>--online</c> mode there is no store, so both answer from what they have.</para>
    /// </summary>
    public async Task<IReadOnlyList<(string Id, DateTimeOffset ReceivedUtc, bool IsRead)>> GetFolderMessageIdDatesAsync(
        Guid accountId, string folderName, CancellationToken ct = default)
    {
        // Id, date and read state only — this answer is an id listing, and materialising every
        // summary in the folder to project three fields out of each is a cost that grows with a
        // store nothing prunes.
        var cached = _onlineMode
            ? []
            : await _store.LoadFolderMessageStatesAsync(accountId, folderName);

        if (!IsInbox(folderName) || _onlineMode || !_accounts.ContainsKey(accountId))
            return MergeListing(cached, [], new HashSet<string>(), DateTimeOffset.UtcNow);

        // The ledger keeps a collected-then-moved (or deliberately destroyed) UIDL from reading as
        // a new arrival: it is no longer cached in the Inbox, but it is not new mail either, and
        // stamping it "now" would make the sweep fetch phantom arrivals every cycle forever.
        var collected = await _store.LoadPop3CollectedUidlsAsync(accountId);

        // Not caught (#1137). A failed UIDL session used to return the cached half alone, which the
        // sync read as "the server has nothing new": the collection never ran, yet the sync succeeded,
        // so Send and Receive said "No new messages." and the account showed connected with its server
        // down. Throwing makes the sync fail as the server did, and so the one answer to "did this
        // collection reach the server" is whether it threw. Skipping the sync's deletion and read
        // reconciles is as safe as running them against the cached half: they change nothing either way.
        var serverUidls = await ListServerUidlsAsync(accountId, ct);

        return MergeListing(cached, serverUidls, collected, DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// The sync contract's arithmetic, in one place so it can be tested directly: every cached
    /// message, plus every server UIDL not already cached and never collected before.
    ///
    /// <para>Cached rows keep their own date and read state — the sweep's read reconcile compares
    /// against them, and POP3 has no server-side read state that could disagree. Genuinely unseen
    /// UIDLs are stamped <paramref name="now"/> and unread, which is what puts them inside the
    /// sweep's window so it fetches them.</para>
    ///
    /// <para><paramref name="collectedUidls"/> is the ledger of everything ever collected. A server
    /// UIDL in it but not in <paramref name="cached"/> is a message the user moved out of this
    /// folder or destroyed while leave-on-server keeps it listed — reporting it as arriving now
    /// would make every sweep fetch phantom mail, so it is omitted entirely.</para>
    ///
    /// <para>Cached ids are never dropped, whatever the server says. That is the whole point: the
    /// sweep deletes cached ids missing from this list, and a POP3 server legitimately stops listing
    /// a message the moment it is collected.</para>
    /// </summary>
    internal static IReadOnlyList<(string Id, DateTimeOffset ReceivedUtc, bool IsRead)> MergeListing(
        IReadOnlyList<(string Id, DateTimeOffset Date, bool IsRead)> cached, IEnumerable<string> serverUidls,
        IReadOnlySet<string> collectedUidls, DateTimeOffset now)
    {
        var result = cached
            .Select(m => (m.Id, ReceivedUtc: m.Date, m.IsRead))
            .ToList();

        var known = new HashSet<string>(result.Select(r => r.Id), StringComparer.Ordinal);
        foreach (var uidl in serverUidls)
            if (!collectedUidls.Contains(uidl) && known.Add(uidl))
                result.Add((uidl, now, false));

        return result;
    }

    /// <summary>
    /// Previews are built at download time and live in the store, so this needs no server round trip.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, string>> FetchPreviewsAsync(
        Guid accountId, string folderName, IList<string> messageIds,
        int maxLines, CancellationToken ct = default)
    {
        if (_onlineMode) return new Dictionary<string, string>();

        var wanted = new HashSet<string>(messageIds, StringComparer.Ordinal);
        var summaries = await _store.LoadFolderSummariesAsync(accountId, folderName);
        return summaries
            .Where(s => wanted.Contains(s.MessageId) && !string.IsNullOrEmpty(s.Preview))
            .ToDictionary(s => s.MessageId, s => s.Preview, StringComparer.Ordinal);
    }

    // ── Copy / Move (between this account's folders) ──────────────────────────

    public Task CopyMessagesAsync(
        Guid accountId, string folderName, IList<string> messageIds, string destinationFolder, CancellationToken ct = default)
        => MoveLocalAsync(accountId, folderName, destinationFolder, messageIds, copy: true);

    public Task MoveMessagesAsync(
        Guid accountId, string folderName, IList<string> messageIds, string destinationFolder, CancellationToken ct = default)
        => MoveLocalAsync(accountId, folderName, destinationFolder, messageIds, copy: false);

    // ── Taking messages from another account (#929) ───────────────────────────

    public bool CanAppendMessages(Guid accountId) => !_onlineMode;

    /// <summary>
    /// Files a message from another account into one of this account's local folders: stored exactly
    /// as collected mail is, with its original kept, so it opens, saves and forwards like any other.
    /// The date shown is the message's own Date header, as for every POP3 message.
    /// </summary>
    public async Task AppendMessageAsync(Guid accountId, string folderName, Stream original, bool isRead, bool isFlagged,
                                         DateTimeOffset received, CancellationToken ct = default)
    {
        if (_onlineMode)
            throw new InvalidOperationException(OnlineModeExplanation);

        using var buffer = new MemoryStream();
        await original.CopyToAsync(buffer, ct);
        var raw = buffer.ToArray();
        buffer.Position = 0;
        var msg = await MimeMessage.LoadAsync(buffer, ct);

        var id = NewLocalId();
        await StoreMessageAsync(accountId, id, msg, folderName, isRead, ct, raw);
        if (isFlagged)
            await SetMessageFlaggedAsync(accountId, folderName, id, true, ct);
    }
    // ── Local folders (#794) ──────────────────────────────────────────────────
    // POP3 has no folder namespace on the server, so the folders a user makes live in the store
    // alone. Each failure throws with a sentence the caller shows as is ("Failed to create folder:
    // …"), because every one of them is something the user did and can correct. Each runs under
    // _folderLock, as filing mail does.

    public Task CreateFolderAsync(Guid accountId, string? parentFolderName, string name, CancellationToken ct = default)
        => UnderFolderLockAsync(() => CreateFolderCoreAsync(accountId, parentFolderName, name), ct);

    // A local folder is named by its id, which a rename keeps (#1083).
    public async Task<string> RenameFolderAsync(Guid accountId, string folderName, string newName, string? newParentFolderName, CancellationToken ct = default)
    {
        await UnderFolderLockAsync(() => RenameFolderCoreAsync(accountId, folderName, newName, newParentFolderName), ct);
        return folderName;
    }

    public Task MoveFolderAsync(Guid accountId, string folderName, string? newParentFolderName, CancellationToken ct = default)
        => UnderFolderLockAsync(() => MoveFolderCoreAsync(accountId, folderName, newParentFolderName), ct);

    public Task DeleteFolderAsync(Guid accountId, string folderName, CancellationToken ct = default)
        => UnderFolderLockAsync(() => DeleteFolderCoreAsync(accountId, folderName), ct);

    public Task CopyFolderAsync(Guid accountId, string folderName, string? destinationParentName, CancellationToken ct = default)
        => UnderFolderLockAsync(() => CopyFolderCoreAsync(accountId, folderName, destinationParentName), ct);

    private async Task UnderFolderLockAsync(Func<Task> action, CancellationToken ct)
    {
        await _folderLock.WaitAsync(ct);
        try { await action(); }
        finally { _folderLock.Release(); }
    }

    private async Task CreateFolderCoreAsync(Guid accountId, string? parentFolderName, string name)
    {
        ThrowIfOnlineMode();
        var locals = await _store.LoadPop3LocalFoldersAsync(accountId);
        var parent = ResolveParent(parentFolderName, locals);
        var clean  = ValidateName(name, parent, locals, renaming: null);
        await _store.SavePop3LocalFolderAsync(accountId, new Pop3LocalFolder(NewFolderId(), clean, parent));
    }

    /// <summary>
    /// Renames and/or moves a local folder. A null or empty <paramref name="newParentFolderName"/>
    /// keeps the folder where it is — the contract <c>GraphMailService</c> has, the other backend
    /// whose folders nest by parent reference. The id does not change, so the folder's mail stays
    /// filed under it and every rule targeting it keeps working.
    /// </summary>
    private async Task RenameFolderCoreAsync(Guid accountId, string folderName, string newName, string? newParentFolderName)
    {
        ThrowIfOnlineMode();
        ThrowIfBuiltIn(folderName, "renamed or moved");
        var locals = await _store.LoadPop3LocalFoldersAsync(accountId);
        var folder = FindLocal(folderName, locals);

        var parent = string.IsNullOrEmpty(newParentFolderName)
            ? folder.ParentId
            : ResolveParent(newParentFolderName, locals);
        if (parent != null && SubtreeIds(folder.Id, locals).Contains(parent))
            throw new InvalidOperationException(
                $"'{folder.DisplayName}' cannot be moved into itself or into a folder inside it.");

        var clean = ValidateName(newName, parent, locals, renaming: folder.Id);
        await _store.SavePop3LocalFolderAsync(accountId, folder with { DisplayName = clean, ParentId = parent });
    }

    /// <summary>
    /// Moves a local folder, keeping its name, under <paramref name="newParentFolderName"/> — null or
    /// empty for the top level, beside the built-in four (#954). Unlike
    /// <see cref="RenameFolderCoreAsync"/>, a null parent here is a destination, not "stay put". The
    /// name is checked against its new siblings, so a folder cannot land beside one of the same name,
    /// built-in or not.
    /// </summary>
    private async Task MoveFolderCoreAsync(Guid accountId, string folderName, string? newParentFolderName)
    {
        ThrowIfOnlineMode();
        ThrowIfBuiltIn(folderName, "moved");
        var locals = await _store.LoadPop3LocalFoldersAsync(accountId);
        var folder = FindLocal(folderName, locals);

        var parent = ResolveParent(newParentFolderName, locals);
        if (parent != null && SubtreeIds(folder.Id, locals).Contains(parent))
            throw new InvalidOperationException(
                $"'{folder.DisplayName}' cannot be moved into itself or into a folder inside it.");

        var clean = ValidateName(folder.DisplayName, parent, locals, renaming: folder.Id);
        await _store.SavePop3LocalFolderAsync(accountId, folder with { DisplayName = clean, ParentId = parent });
    }

    /// <summary>
    /// Deletes a local folder and every folder inside it. Their mail goes to Trash first, never
    /// straight out of the store: this store is the only copy of POP3 mail, and the confirmation the
    /// user just answered promised Trash. The store refiles the mail and drops the folders in one
    /// transaction, and <see cref="_folderLock"/> keeps a move from filing into one of them part way
    /// through, so no message is ever left filed under a folder that no longer exists.
    /// </summary>
    private async Task DeleteFolderCoreAsync(Guid accountId, string folderName)
    {
        ThrowIfOnlineMode();
        ThrowIfBuiltIn(folderName, "deleted");
        var locals = await _store.LoadPop3LocalFoldersAsync(accountId);
        await _store.DeletePop3LocalFoldersAsync(
            accountId, SubtreeIds(FindLocal(folderName, locals).Id, locals), refileTo: TrashFolder);
    }

    /// <summary>
    /// Copies a folder, the folders inside it and all their mail under
    /// <paramref name="destinationParentName"/> (null or empty: the top level). The source may be a
    /// built-in folder — copying the Inbox makes an ordinary local folder called Inbox.
    /// </summary>
    private async Task CopyFolderCoreAsync(Guid accountId, string folderName, string? destinationParentName)
    {
        ThrowIfOnlineMode();
        var locals = await _store.LoadPop3LocalFoldersAsync(accountId);
        var parent = ResolveParent(destinationParentName, locals);

        var builtIn = BuiltInName(folderName);
        var source  = builtIn is not null
            ? new Pop3LocalFolder(builtIn, builtIn, null)
            : FindLocal(folderName, locals);
        if (parent != null && SubtreeIds(source.Id, locals).Contains(parent))
            throw new InvalidOperationException(
                $"'{source.DisplayName}' cannot be copied into itself or into a folder inside it.");

        var name = ValidateName(source.DisplayName, parent, locals, renaming: null);
        await CopyFolderTreeAsync(accountId, source, name, parent, locals);
    }

    private async Task CopyFolderTreeAsync(
        Guid accountId, Pop3LocalFolder source, string name, string? parent, List<Pop3LocalFolder> locals)
    {
        var copy = new Pop3LocalFolder(NewFolderId(), name, parent);
        await _store.SavePop3LocalFolderAsync(accountId, copy);

        var ids = await _store.GetAllMessageIdsAsync(accountId, source.Id);
        if (ids.Count > 0)
            await _store.RefileMessagesAsync(accountId, source.Id, copy.Id, ids, copy: true);

        // Children of the source as it was before this copy began — `locals` is that snapshot, and
        // the new folders are not in it, so the walk cannot descend into what it is creating.
        foreach (var child in locals.Where(f => string.Equals(f.ParentId, source.Id, StringComparison.Ordinal)))
            await CopyFolderTreeAsync(accountId, child, child.DisplayName, copy.Id, locals);
    }

    /// <summary>The canonical built-in name <paramref name="folderName"/> refers to, or null.</summary>
    private static string? BuiltInName(string? folderName) =>
        BuiltInFolders.FirstOrDefault(f => string.Equals(f, folderName, StringComparison.OrdinalIgnoreCase));

    private static void ThrowIfBuiltIn(string folderName, string what)
    {
        if (BuiltInName(folderName) is { } builtIn)
            throw new NotSupportedException(
                $"{builtIn} is one of the four built-in folders of a POP3 account, so it cannot be {what}.");
    }

    private void ThrowIfOnlineMode()
    {
        if (_onlineMode) throw new InvalidOperationException(OnlineModeExplanation);
    }

    private static Pop3LocalFolder FindLocal(string folderName, List<Pop3LocalFolder> locals) =>
        locals.FirstOrDefault(f => string.Equals(f.Id, folderName, StringComparison.Ordinal))
        ?? throw new InvalidOperationException("That folder no longer exists on this account.");

    /// <summary>The stored parent for a folder going under <paramref name="parentFolderName"/>:
    /// null for the top level, else the canonical built-in name or an existing local folder's id.</summary>
    private static string? ResolveParent(string? parentFolderName, List<Pop3LocalFolder> locals)
    {
        if (string.IsNullOrEmpty(parentFolderName)) return null;
        return BuiltInName(parentFolderName) ?? FindLocal(parentFolderName, locals).Id;
    }

    /// <summary><paramref name="rootId"/> and the id of every local folder inside it.</summary>
    private static HashSet<string> SubtreeIds(string rootId, List<Pop3LocalFolder> locals)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal) { rootId };
        bool grew = true;
        while (grew)
        {
            grew = false;
            foreach (var f in locals)
                if (f.ParentId != null && ids.Contains(f.ParentId) && ids.Add(f.Id))
                    grew = true;
        }
        return ids;
    }

    /// <summary>
    /// The trimmed name, after refusing one that is blank, contains a slash or a control character,
    /// or repeats a sibling's. The slash is refused because folder paths are shown and matched with
    /// '/' between the names ("Inbox/Lists"); at the top level the built-in four count as siblings.
    /// </summary>
    internal static string ValidateName(string? name, string? parent, IEnumerable<Pop3LocalFolder> locals, string? renaming)
    {
        var clean = (name ?? string.Empty).Trim();
        if (clean.Length == 0)
            throw new ArgumentException("A folder needs a name.");
        if (clean.Contains('/'))
            throw new ArgumentException("A folder name cannot contain a slash (/).");
        if (clean.Any(char.IsControl))
            throw new ArgumentException("A folder name cannot contain control characters.");

        var siblings = locals
            .Where(f => string.Equals(f.ParentId, parent, StringComparison.Ordinal) &&
                        !string.Equals(f.Id, renaming, StringComparison.Ordinal))
            .Select(f => f.DisplayName);
        if (parent is null) siblings = siblings.Concat(BuiltInFolders);

        if (siblings.Any(s => string.Equals(s, clean, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"There is already a folder named '{clean}' there.");
        return clean;
    }

    private static string NewFolderId() => LocalFolderPrefix + Guid.NewGuid().ToString("N");

    // ── Download ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Collects every UIDL the server holds that this profile has never collected, storing each
    /// message whole. Returns the messages downloaded on this call (empty when there is nothing
    /// new) and whether this was the account's first collection ever.
    /// <para>Deduplication is by UIDL against the collected-UIDL ledger plus every folder's stored
    /// ids — NOT against the Inbox rows alone. A collected message does not stay in the Inbox: the
    /// user deletes it (row moves to Trash), a rule files it, Empty Trash removes it entirely — and
    /// with leave-on-server on the server still lists its UIDL. Only a memory independent of the
    /// message rows keeps all of those from being re-downloaded into the Inbox as new mail.</para>
    /// <para>With leave-on-server off, a UIDL we already collected but the server still lists gets
    /// its DELE re-issued: DELEs only commit at QUIT, so a connection lost mid-collection rolls
    /// every pending DELE back (RFC 1939), and without this the stale copies would sit on the
    /// server forever. Never data loss — a UIDL is only in the seen set once its message is in the
    /// store, or after the user deliberately destroyed it.</para>
    /// </summary>
    private async Task<(List<MailMessageSummary> Downloaded, bool FirstCollection)> DownloadNewMessagesAsync(
        Guid accountId, CancellationToken ct)
    {
        var downloaded = new List<MailMessageSummary>();

        if (_onlineMode)
        {
            // POP3 keeps mail nowhere but the store, so with no store there is nothing to sync into.
            LogService.Log($"POP3: skipping sync for account {accountId} — --online mode has no local store.");
            return (downloaded, false);
        }

        if (!_accounts.TryGetValue(accountId, out var account))
            return (downloaded, false);

        var ledger = await _store.LoadPop3CollectedUidlsAsync(accountId);
        var seen   = new HashSet<string>(ledger, StringComparer.Ordinal);
        bool anyServerDerivedRow = false;
        // Every folder, the user's own included (#794): a message a rule filed into one is as
        // collected as one left in the Inbox, and missing it here would download it again.
        var allFolders = BuiltInFolders.Concat(
            (await _store.LoadPop3LocalFoldersAsync(accountId)).Select(f => f.Id));
        foreach (var folder in allFolders)
        {
            foreach (var id in await _store.GetAllMessageIdsAsync(accountId, folder))
            {
                if (id.StartsWith(LocalIdPrefix, StringComparison.Ordinal)) continue;
                seen.Add(id);
                anyServerDerivedRow = true;
            }
        }

        // First collection = no ledger and no server-derived row anywhere: this profile has never
        // taken anything off this maildrop. GetMessagesSinceDateAsync uses it to keep a first-run
        // backlog quiet while still announcing every later arrival.
        var firstCollection = ledger.Count == 0 && !anyServerDerivedRow;

        var uidls = await RunMaildropSessionAsync(accountId, async client =>
        {
            // Index into this list is the session-scoped message number the RETR/DELE commands take.
            IList<string> listed = client.Count == 0
                ? new List<string>()
                : await client.GetMessageUidsAsync(ct);
            bool anyDeleted = false;

            for (int i = 0; i < listed.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var uidl = listed[i];
                if (seen.Contains(uidl))
                {
                    if (!account.Pop3LeaveMailOnServer)
                    {
                        // Already collected (or deliberately destroyed) — the server copy should
                        // be gone under this setting. Covers DELEs rolled back by a lost
                        // connection, and mail collected before the setting was turned off.
                        await client.DeleteMessageAsync(i, ct);
                        anyDeleted = true;
                    }
                    continue;
                }

                MimeMessage msg;
                byte[] raw;
                try
                {
                    // The bytes exactly as the server sent them, kept as the message's original (#728),
                    // and parsed from those same bytes — not parsed first and written back out.
                    using (var stream = await client.GetStreamAsync(i, false, ct))
                    using (var buffer = new MemoryStream())
                    {
                        await stream.CopyToAsync(buffer, ct);
                        raw = buffer.ToArray();
                    }
                    using var parse = new MemoryStream(raw, writable: false);
                    msg = await MimeMessage.LoadAsync(parse, ct);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    // One unreadable message must not stop the rest of the mailbox from arriving.
                    LogService.Log($"POP3 [{account.AccountLabel}]: failed to download UIDL {uidl}", ex);
                    continue;
                }

                var summary = await StoreMessageAsync(accountId, uidl, msg, InboxFolder, isRead: false, ct, raw);
                downloaded.Add(summary);

                if (!account.Pop3LeaveMailOnServer)
                {
                    // Only after the message is committed to the store. DELEs take effect at QUIT.
                    await client.DeleteMessageAsync(i, ct);
                    anyDeleted = true;
                }
            }

            if (downloaded.Count > 0)
                LogService.Log($"POP3 [{account.AccountLabel}]: downloaded {downloaded.Count} new message(s)" +
                               (anyDeleted ? ", removed from the server" : ", left on the server") + ".");

            return (Result: listed, Quit: anyDeleted);
        }, ct);

        // Ledger upkeep, after the session so it never extends the maildrop lock's hold time.
        // Both writes are recoverable if the app dies before them: the messages are already in
        // the store, so the next sweep's seen set still covers them and re-records here.
        //   Record: everything downloaded this call, plus store-known UIDLs the ledger lacked
        //   (rows collected by a build before the ledger existed).
        //   Prune: ledger entries the server no longer lists — those can never be offered again.
        var serverSet = new HashSet<string>(uidls, StringComparer.Ordinal);
        var record = downloaded.Select(m => m.MessageId)
            .Concat(serverSet.Where(u => seen.Contains(u) && !ledger.Contains(u)))
            .ToList();
        await _store.AddPop3CollectedUidlsAsync(accountId, record);
        await _store.RemovePop3CollectedUidlsAsync(accountId, ledger.Where(u => !serverSet.Contains(u)).ToList());

        return (downloaded, firstCollection);
    }

    /// <summary>Lists the server's UIDLs without retrieving anything. One short session.</summary>
    private Task<IList<string>> ListServerUidlsAsync(Guid accountId, CancellationToken ct)
        => RunMaildropSessionAsync<IList<string>>(accountId, async client =>
            (Result: client.Count == 0 ? new List<string>() : await client.GetMessageUidsAsync(ct),
             // Nothing was marked for deletion, so there is nothing for a QUIT to commit.
             Quit: false), ct);

    // ── Session ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Runs <paramref name="body"/> as one POP3 session: takes the account's maildrop lock, connects,
    /// hands the body the open client, disconnects, releases. Every server-touching operation goes
    /// through here so the RFC 1939 exclusive-access rule is structural rather than three separate
    /// remembered-to-do-its — a second concurrent session against the same maildrop is refused by
    /// most servers outright.
    ///
    /// <para>The body returns its result alongside whether the session must <c>QUIT</c>. QUIT is the
    /// only command that commits pending DELEs; a plain disconnect abandons them (RFC 1939), which is
    /// the behaviour a body that deleted nothing wants and the one a body that did must not get.</para>
    ///
    /// <para>A body that throws leaves the client to the <c>using</c> — dropped without a QUIT, so a
    /// failed collection rolls its DELEs back rather than destroying mail it never stored.</para>
    /// </summary>
    private async Task<T> RunMaildropSessionAsync<T>(
        Guid accountId, Func<Pop3Client, Task<(T Result, bool Quit)>> body, CancellationToken ct)
    {
        var sem = _locks.GetOrAdd(accountId, _ => new SemaphoreSlim(1, 1));
        await sem.WaitAsync(ct);
        try
        {
            using var client = await OpenConnectionAsync(accountId, ct);
            var (result, quit) = await body(client);
            await client.DisconnectAsync(quit, ct);
            return result;
        }
        finally
        {
            sem.Release();
        }
    }

    // ── Storage ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Writes one downloaded (or locally authored) message to the store as summary + detail, keeping
    /// the raw bytes of every message. They were once kept only for messages with attachments, so the
    /// attachments could be extracted later (#128); since #728 they are also what Save writes as a
    /// .eml, and once a collected message leaves the server the store holds the only original there is.
    /// </summary>
    /// <param name="raw">
    /// The bytes as the server sent them, for a downloaded message. Null for one QuickMail wrote itself
    /// (a sent copy, a draft), whose original is the message as QuickMail serializes it.
    /// </param>
    private async Task<MailMessageSummary> StoreMessageAsync(
        Guid accountId, string messageId, MimeMessage msg, string folderName, bool isRead, CancellationToken ct,
        byte[]? raw = null)
    {
        var summary = BuildSummary(accountId, messageId, msg, folderName, isRead);
        var detail  = BuildDetail(accountId, messageId, msg, folderName, isRead);

        await _store.UpsertSummariesAsync([summary]);
        await _store.UpsertDetailAsync(detail);

        if (raw is null)
        {
            using var ms = new MemoryStream();
            await msg.WriteToAsync(ms, ct);
            raw = ms.ToArray();
        }
        await _store.StoreMimeBytesAsync(accountId, folderName, messageId, raw);

        return summary;
    }

    /// <summary>
    /// The header block of the kept original. POP3 has no way to ask for headers alone that would
    /// hold up (TOP is optional, and a reused UIDL must be checked against the whole message), so this
    /// reads the original the way Save does — the bytes already kept, or downloaded once and kept —
    /// and the headers come from the start of it.
    /// </summary>
    public async Task<MessageHeaders> GetRawHeadersAsync(Guid accountId, string folderName, string messageId, CancellationToken ct = default)
    {
        using var original = new MemoryStream();
        await CopyOriginalMessageToAsync(accountId, folderName, messageId, original, ct);
        original.Position = 0;
        return await Helpers.MessageHeaderBlock.ReadAsync(original, ct);
    }

    /// <summary>
    /// The original of a POP3 message (#728): the bytes kept when it was collected, or — for a message
    /// collected before every original was kept, and still on the server — downloaded again by its
    /// UIDL and kept from then on. Never rebuilt from the cached parts: either the original exists or
    /// Save says it does not.
    /// <para>A POP3 message has to be held in memory whole regardless — the store keeps it as one
    /// blob, and collection already downloads it that way — so this writes out bytes it already has.</para>
    /// </summary>
    public async Task CopyOriginalMessageToAsync(Guid accountId, string folderName, string messageId, Stream destination, CancellationToken ct = default)
    {
        if (_onlineMode)
            throw new MessageOriginalUnavailableException(OnlineModeExplanation);

        var stored = await _store.LoadMimeBytesAsync(accountId, folderName, messageId);
        if (stored is { Length: > 0 })
        {
            await destination.WriteAsync(stored, ct);
            return;
        }

        const string notKept =
            "QuickMail did not keep the original of this message when it was downloaded, and it is no longer on the server.";

        // A message written here (a sent copy, a draft) never came from the server to be fetched again.
        if (messageId.StartsWith(LocalIdPrefix, StringComparison.Ordinal))
            throw new MessageOriginalUnavailableException(notKept);

        // What the cached copy says the message is, to check the server hands back the same one: a
        // server may reuse a UIDL (RFC 1939 allows it once the old message is gone), and keeping the
        // wrong message's bytes would make it this message's original — and its attachments — for good.
        var cached = await _store.LoadDetailAsync(accountId, folderName, messageId);
        var expectedId = cached?.InternetMessageId?.Trim('<', '>', ' ');

        var bytes = await RunMaildropSessionAsync<byte[]?>(accountId, async client =>
        {
            if (client.Count == 0) return (Result: null, Quit: false);
            var uidls = await client.GetMessageUidsAsync(ct);
            var index = uidls.IndexOf(messageId);
            if (index < 0) return (Result: null, Quit: false);

            // The raw bytes as the server sent them, not a parse-and-reserialize of them.
            using var raw = await client.GetStreamAsync(index, false, ct);
            using var ms  = new MemoryStream();
            await raw.CopyToAsync(ms, ct);
            // Nothing was marked for deletion, so there is nothing for a QUIT to commit.
            return (Result: ms.ToArray(), Quit: false);
        }, ct);

        if (bytes is null) throw new MessageOriginalUnavailableException(notKept);

        using (var check = new MemoryStream(bytes, writable: false))
        {
            var fetched = await MimeMessage.LoadAsync(check, ct);
            // The Message-ID when the cached copy has one; otherwise the subject and date together —
            // weaker, but a reused UIDL landing on a message with the same subject AND the same
            // Date header is not a coincidence a server produces.
            var same = !string.IsNullOrEmpty(expectedId)
                ? string.Equals(expectedId, fetched.MessageId?.Trim('<', '>', ' '), StringComparison.Ordinal)
                : cached is not null
                  && string.Equals(cached.Subject ?? string.Empty, fetched.Subject ?? string.Empty, StringComparison.Ordinal)
                  && cached.Date == fetched.Date;
            if (!same)
            {
                LogService.Log($"POP3: UIDL {messageId} now names a different message on the server; not keeping it as the original.");
                throw new MessageOriginalUnavailableException(notKept);
            }
        }

        // Keep it, so the next save needs no server and survives the server letting it go.
        await _store.StoreMimeBytesAsync(accountId, folderName, messageId, bytes);
        await destination.WriteAsync(bytes, ct);
    }

    /// <summary>
    /// Loads a folder from the store for a caller on a sync path.
    /// <para>The stamp matters: <c>SyncService</c> upserts whatever a fetch returns, and
    /// <c>UpsertSummariesAsync</c> derives the stored flag from <see cref="MailMessageSummary.IsServerFlagged"/>
    /// — an IMAP-shaped rule where the server is the authority on flags. POP3 has no server flag
    /// state, so the local flag IS the state of record; without restating it, every sweep would
    /// re-upsert these rows as unflagged and silently clear the user's flags.</para>
    /// </summary>
    private Task<List<MailMessageSummary>> LoadFromStoreAsync(Guid accountId, string folderName, int? limit = null)
        => RestatedAsync(() => _store.LoadFolderSummariesAsync(accountId, folderName, limit));

    /// <summary>The same load, restricted to messages dated <paramref name="sinceUtc"/> or later.</summary>
    private Task<List<MailMessageSummary>> LoadFromStoreAsync(Guid accountId, string folderName, DateTime sinceUtc)
        => RestatedAsync(() => _store.LoadFolderSummariesSinceAsync(
            accountId, folderName, new DateTimeOffset(sinceUtc, TimeSpan.Zero)));

    private async Task<List<MailMessageSummary>> RestatedAsync(Func<Task<List<MailMessageSummary>>> load)
    {
        // --online skips LocalStoreService.Initialize(), so the tables do not exist. Reading anyway
        // raises "no such table: MessageSummary" from every aggregate load — an error in the log for
        // a supported configuration. A POP3 account in --online mode simply has no mail.
        if (_onlineMode) return [];

        var summaries = await load();
        foreach (var s in summaries)
            s.IsServerFlagged = s.IsFlagged;
        return summaries;
    }

    /// <summary>
    /// Copies or moves messages between this account's folders, built-in or local, carrying everything that makes the
    /// message what it is: the stored rows themselves (so no field is lost when the model gains one),
    /// the flag, the body and the raw bytes. The re-file happens in the store, in SQL — nothing about
    /// a message is read into managed memory to be written straight back out, which for a POP3
    /// mailbox means not round-tripping every MIME blob through the heap to move a row.
    /// </summary>
    private async Task MoveLocalAsync(
        Guid accountId, string fromFolder, string toFolder, IList<string> messageIds, bool copy)
    {
        if (_onlineMode) return;   // no store, so there is nothing filed anywhere to move

        // Under the folder lock: the check below and the refile after it must not straddle a delete.
        await UnderFolderLockAsync(() => MoveLocalCoreAsync(accountId, fromFolder, toFolder, messageIds, copy),
                                   CancellationToken.None);
    }

    private async Task MoveLocalCoreAsync(
        Guid accountId, string fromFolder, string toFolder, IList<string> messageIds, bool copy)
    {
        // A rule created against another account, or a mixed-account move offering an IMAP folder
        // name, can hand this any string. Filing rows under a name GetFoldersAsync never returns
        // makes them unreachable from every part of the UI — and this store may hold the only copy
        // of the message. Refuse loudly instead — and canonicalize a built-in name's casing, since
        // the store's folder lookups compare exactly. A local folder's id is matched exactly: it is
        // generated, never typed, and a rule left pointing at a deleted folder must not match.
        toFolder = BuiltInName(toFolder)
            ?? (await _store.LoadPop3LocalFoldersAsync(accountId))
                   .FirstOrDefault(f => string.Equals(f.Id, toFolder, StringComparison.Ordinal))?.Id
            ?? throw new NotSupportedException(toFolder.StartsWith(LocalFolderPrefix, StringComparison.Ordinal)
                // A local folder's id means nothing to the user: this is a rule still aimed at a
                // folder deleted since, or one brought from another computer where it never existed.
                ? "That folder no longer exists on this account, so the messages were not filed there."
                : $"'{toFolder}' is not a folder of this POP3 account, so the messages were not filed there.");

        if (string.Equals(fromFolder, toFolder, StringComparison.OrdinalIgnoreCase)) return;

        // Rows move whole, so the named-flag restatement the old field-by-field version needed is
        // gone with it: flag_id travels with the row rather than being re-derived from
        // IsServerFlagged by an upsert built for a backend where the server owns flags.
        await _store.RefileMessagesAsync(accountId, fromFolder, toFolder, messageIds, copy);
    }

    // ── Model building ────────────────────────────────────────────────────────

    // BuildSummary/BuildDetail are internal rather than private so the mapping from a downloaded
    // MimeMessage to QuickMail's models can be tested directly, without standing up a POP3 server.
    internal static MailMessageSummary BuildSummary(
        Guid accountId, string messageId, MimeMessage msg, string folderName, bool isRead) =>
        new()
        {
            MessageId         = messageId,
            AccountId         = accountId,
            FolderName        = folderName,
            InternetMessageId = msg.MessageId ?? string.Empty,
            // Display form in the summary, full addresses in the detail — the formatters IMAP uses too, so the
            // message list reads the same whichever backend fetched the message.
            From              = AddressListFormat.Display(msg.From),
            FromEmail         = AddressListFormat.Emails(msg.From),
            To                = AddressListFormat.Full(msg.To),
            Cc                = AddressListFormat.Full(msg.Cc),
            Subject           = string.IsNullOrEmpty(msg.Subject) ? MailSubject.Placeholder : msg.Subject,
            Date              = NormalizeDate(msg.Date),
            IsRead            = isRead,
            Preview           = BuildPreview(msg),
            HasAttachments    = msg.Attachments.Any(),
            IsMailingList     = !string.IsNullOrEmpty(msg.Headers["List-Id"]),
        };

    /// <summary>Part-specifier prefix for a picture sent inside the message: the rest is its Content-ID.</summary>
    internal const string InlinePartPrefix = "cid:";

    /// <summary>Pictures sent inside the message (image parts with a Content-ID), as metadata for a later download.</summary>
    internal static List<AttachmentModel> InlineImagesOf(MimeMessage msg) =>
        msg.BodyParts.OfType<MimePart>()
            .Where(p => !string.IsNullOrEmpty(p.ContentId)
                        && p.ContentType.MediaType.Equals("image", StringComparison.OrdinalIgnoreCase))
            .Select(p => new AttachmentModel
            {
                FileName      = p.FileName ?? "image",
                ContentType   = p.ContentType.MimeType,
                FileSize      = DecodedSize(p),
                ContentId     = p.ContentId,
                PartSpecifier = InlinePartPrefix + p.ContentId,
            })
            .ToList();

    internal static MailMessageDetail BuildDetail(
        Guid accountId, string messageId, MimeMessage msg, string folderName, bool isRead)
    {
        var attachments = new List<AttachmentModel>();
        int idx = 0;
        foreach (var part in msg.Attachments)
        {
            attachments.Add(new AttachmentModel
            {
                FileName    = part.ContentDisposition?.FileName
                              ?? part.ContentType?.Name
                              ?? $"attachment{idx}",
                ContentType = part.ContentType?.MimeType ?? "application/octet-stream",
                FileSize    = DecodedSize(part),
                // Index into MimeMessage.Attachments — the same enumeration DownloadAttachmentAsync
                // walks when it re-parses the stored bytes, so the two always agree.
                PartSpecifier = idx.ToString(System.Globalization.CultureInfo.InvariantCulture),
            });
            idx++;
        }

        var detail = new MailMessageDetail
        {
            MessageId         = messageId,
            AccountId         = accountId,
            FolderName        = folderName,
            InternetMessageId = msg.MessageId ?? string.Empty,
            From              = AddressListFormat.Full(msg.From),
            To                = AddressListFormat.Full(msg.To),
            Cc                = AddressListFormat.Full(msg.Cc),
            Bcc               = AddressListFormat.Full(msg.Bcc),
            ReplyTo           = AddressListFormat.Full(msg.ReplyTo),
            Subject           = string.IsNullOrEmpty(msg.Subject) ? MailSubject.Placeholder : msg.Subject,
            Date              = NormalizeDate(msg.Date),
            IsRead            = isRead,
            PlainTextBody     = MimeText.Body(msg, MimeKit.Text.TextFormat.Plain) ?? string.Empty,
            HtmlBody          = MimeText.Body(msg, MimeKit.Text.TextFormat.Html) ?? string.Empty,
            Attachments       = attachments,
            InlineImages      = InlineImagesOf(msg),
            DraftComposeMode  = ImapMailService.ParseComposeMode(msg.Headers["X-QuickMail-Compose-Mode"]),
        };

        ImapMailService.PopulateCalendar(detail, ImapMailService.FindCalendarText(msg));
        return detail;
    }

    /// <summary>
    /// Decoded byte count for an attachment, measured rather than guessed: the encoded length on the
    /// wire is what the stream reports, and for base64 that overstates the file by a third.
    /// </summary>
    private static long DecodedSize(MimeEntity entity)
    {
        try
        {
            using var measuring = new MimeKit.IO.MeasuringStream();
            switch (entity)
            {
                case MimePart { Content: not null } part:
                    part.Content.DecodeTo(measuring);
                    return measuring.Length;
                case MessagePart { Message: not null } msgPart:
                    // A forwarded email attached as message/rfc822: its size is the serialized .eml,
                    // which is also exactly what DownloadAttachmentAsync hands back for it.
                    msgPart.Message.WriteTo(measuring);
                    return measuring.Length;
                default:
                    return 0;
            }
        }
        catch (Exception ex)
        {
            LogService.Log($"POP3: could not measure attachment '{(entity as MimePart)?.FileName ?? entity.ContentType?.MimeType ?? "attachment"}'", ex);
            return 0;
        }
    }

    /// <summary>
    /// A message with no (or an unparseable) Date header sorts to the top of the list rather than to
    /// 1/1/0001 at the bottom, and — because the sweep's window test reads this date — is treated as
    /// having just arrived, which is what it is from this mailbox's point of view.
    /// </summary>
    private static DateTimeOffset NormalizeDate(DateTimeOffset date) =>
        date == default ? DateTimeOffset.UtcNow : date;

    /// <summary>
    /// The message list's preview line. Built here at download time rather than fetched on demand —
    /// POP3 cannot re-read part of a message — but from the same three-line rule
    /// <see cref="ImapMailService.ExtractPreviewLines"/> applies. The 200-character cap is this
    /// backend's alone, because this string is stored rather than recomputed per repaint.
    /// </summary>
    private static string BuildPreview(MimeMessage msg)
    {
        var text = MimeText.Body(msg, MimeKit.Text.TextFormat.Plain);
        if (string.IsNullOrWhiteSpace(text))
            // includeLinkTargets: false because this is a preview — see HtmlStripper.
            text = Helpers.HtmlStripper.ToPlainText(MimeText.Body(msg, MimeKit.Text.TextFormat.Html), includeLinkTargets: false);
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;

        var joined = ImapMailService.ExtractPreviewLines(text, 3);
        return joined.Length > 200 ? joined[..200] : joined;
    }

    // ── Connection ────────────────────────────────────────────────────────────

    private Task<Pop3Client> OpenConnectionAsync(Guid accountId, CancellationToken ct)
    {
        if (!_accounts.TryGetValue(accountId, out var account))
            throw new InvalidOperationException($"Account {accountId} is not registered with the POP3 backend.");
        if (!_passwords.TryGetValue(accountId, out var password) || string.IsNullOrEmpty(password))
            throw new InvalidOperationException($"No password is available for POP3 account {account.AuthUsername}.");
        return OpenConnectionAsync(account, password, ct);
    }

    private static async Task<Pop3Client> OpenConnectionAsync(AccountModel account, string password, CancellationToken ct)
    {
        var lastReply = new LastServerReply();
        var client = new Pop3Client(lastReply);
        try
        {
            if (account.Pop3AcceptInvalidCert)
            {
#pragma warning disable CA5359 // Accepting an invalid certificate is this account's explicit setting.
                client.ServerCertificateValidationCallback = (_, _, _, _) => true;
#pragma warning restore CA5359
            }

            await client.ConnectAsync(account.Pop3Host, account.Pop3Port, MailSecurity.ForPop3(account), ct);
            try
            {
                await client.AuthenticateAsync(account.AuthUsername, password, ct);
            }
            catch (MailKit.Security.AuthenticationException ex) when (lastReply.Text is { Length: > 0 } reply)
            {
                // MailKit reports a refused USER/PASS as just "Authentication failed.", dropping the
                // server's reply. That reply is the only way to tell a refused password from a mailbox
                // in use or a server that is busy ([IN-USE], [LOGIN-DELAY], [SYS/TEMP]), which must be
                // retried rather than left for the user (#1137, MainViewModel.IsRefusedSignIn).
                throw new MailKit.Security.AuthenticationException($"{ex.Message} The server replied: {WithoutSecret(reply, password)}", ex);
            }
            lastReply.Stop();   // signed in: nothing after this is needed, and a download is large
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Keeps the last line the server sent until sign-in completes, so a refused sign-in can say what
    /// the server answered (see OpenConnectionAsync). Never records what the client sends, so it never
    /// holds a password.
    /// </summary>
    private sealed class LastServerReply : MailKit.IProtocolLogger
    {
        private volatile bool _stopped;
        public string? Text { get; private set; }
        public MailKit.IAuthenticationSecretDetector? AuthenticationSecretDetector { get; set; }

        public void Stop() => _stopped = true;
        public void LogConnect(Uri uri) { }
        public void LogClient(byte[] buffer, int offset, int count) { }

        // A reply can arrive across reads ("-ERR [IN-" then "USE] locked"), so text after the last line
        // break is kept until its line is complete. Capped: a sign-in reply is one short line.
        private readonly System.Text.StringBuilder _partial = new();
        private const int MaxLine = 1024;

        public void LogServer(byte[] buffer, int offset, int count)
        {
            if (_stopped || count <= 0) return;
            lock (_partial)
            {
                _partial.Append(System.Text.Encoding.ASCII.GetString(buffer, offset, count));
                var text = _partial.ToString();
                var lastBreak = text.LastIndexOf('\n');
                if (lastBreak >= 0)
                {
                    var complete = text[..lastBreak].Split('\n');
                    for (var i = complete.Length - 1; i >= 0; i--)
                    {
                        var line = complete[i].TrimEnd('\r').Trim();
                        if (line.Length == 0) continue;
                        Text = line.Length > MaxLine ? line[..MaxLine] : line;
                        break;
                    }
                    text = text[(lastBreak + 1)..];
                }
                _partial.Clear().Append(text.Length > MaxLine ? text[^MaxLine..] : text);
            }
        }

        public void Dispose() { }
    }

    /// <summary>
    /// The server's reply with the password taken out, should a server ever echo it (plain or as the
    /// base64 a SASL exchange carries). Defense in depth: the reply goes into an exception message,
    /// which reaches the log and the status bar.
    /// </summary>
    internal static string WithoutSecret(string reply, string? password)
    {
        if (string.IsNullOrEmpty(password)) return reply;
        var cleaned = reply.Replace(password, "***", StringComparison.Ordinal);
        var base64 = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(password));
        return cleaned.Replace(base64, "***", StringComparison.Ordinal);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Why an operation that needs the local store cannot run. POP3 keeps mail nowhere else, so
    /// <c>--online</c> — which is defined as "no local store" — leaves a POP3 account with nothing to
    /// read, file or attach. Said plainly rather than surfaced as a SQLite "no such table" error.
    /// </summary>
    private const string OnlineModeExplanation =
        "POP3 accounts store their mail locally, and --online mode runs without the local store. " +
        "Restart QuickMail without --online to use this account.";

    private static bool IsInbox(string folderName) =>
        string.Equals(folderName, InboxFolder, StringComparison.OrdinalIgnoreCase);

    private static string NewLocalId() => LocalIdPrefix + Guid.NewGuid().ToString("N");

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    public void Dispose()
    {
        _disposed = true;
        foreach (var sem in _locks.Values)
            sem.Dispose();
        _locks.Clear();
        _folderLock.Dispose();
        _accounts.Clear();
        _passwords.Clear();
        GC.SuppressFinalize(this);
    }
}

/// <summary>
/// A POP3 connect gave up waiting for the account's maildrop lock, held by QuickMail's own session
/// (a long collection). The server was not asked, so the connect counts as not attempted, never as the
/// server being unreachable or refusing (#1137).
/// </summary>
public sealed class MaildropBusyException : Exception
{
    // The message can reach the status bar (Select account shows "Connection failed: …"), so it names
    // no account id.
    public MaildropBusyException()
        : base("QuickMail is still collecting mail from this account, so it did not connect again yet.") { }
    public MaildropBusyException(string message) : base(message) { }
    public MaildropBusyException(string message, Exception inner) : base(message, inner) { }
}

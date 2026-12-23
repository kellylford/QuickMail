using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MimeKit;
using QuickMail.Models;
using QuickMail.Services.Graph;

namespace QuickMail.Services;

/// <summary>
/// <see cref="IMailService"/> implementation backed by Microsoft Graph (v1.0). PR 4 implements the
/// read path (connect, folders, summaries, detail, mark-read, status); mutations, attachment
/// download, folder CRUD, and change notifications throw and are lit up in PRs 5–7.
/// </summary>
public class GraphMailService : IMailService, IConnectionProbe
{
    private readonly GraphClient _client;
    private readonly IConfigService? _config;

    /// <summary>The shared Graph HTTP client, reused by <see cref="GraphChangeNotifier"/> for delta polling.</summary>
    internal GraphClient Client => _client;

    // accountId -> the connected AccountModel, so per-accountId calls can acquire the right token.
    private readonly ConcurrentDictionary<Guid, AccountModel> _accounts = new();

    // accountId -> { folder id -> special kind }, resolved at connect from Graph's well-known folder
    // names so special-folder detection is locale- and rename-proof (see Issue #61).
    private readonly ConcurrentDictionary<Guid, Dictionary<string, SpecialFolderKind>> _wellKnownFolders = new();

    private static readonly Dictionary<string, SpecialFolderKind> EmptyWellKnown = new();

    // Graph well-known folder names (stable across locales) -> our SpecialFolderKind.
    private static readonly (string Name, SpecialFolderKind Kind)[] WellKnownFolders =
    {
        ("inbox",        SpecialFolderKind.Inbox),
        ("sentitems",    SpecialFolderKind.Sent),
        ("drafts",       SpecialFolderKind.Drafts),
        ("deleteditems", SpecialFolderKind.Trash),
        ("junkemail",    SpecialFolderKind.Junk),
        ("archive",      SpecialFolderKind.Archive),
    };

    public GraphMailService(IOAuthService oauth, IConfigService? config = null, HttpClient? http = null)
    {
        _client = new GraphClient(oauth, http);
        _config = config;
    }

    // ── Connect ────────────────────────────────────────────────────────────────────
    public async Task ConnectAsync(AccountModel account, string? password = null, CancellationToken ct = default)
    {
        if (account.IsShared)
        {
            // #31: a shared mailbox has no /me identity of its own — its token is the parent's, and the
            // bare /users/{address} directory object needs a permission we don't hold. So skip the
            // identity reconciliation (Username is already the shared address, fixed at add time) and
            // probe a MAIL endpoint instead. This proves the .Shared grant and the address are good, and
            // FAILS the connect (→ disconnected, surfaced) rather than returning an empty mailbox — the
            // well-known folder resolve below swallows per-folder errors, so it can't be the check.
            _ = await _client.GetAsync<GraphMailFolder>(account, "/me/mailFolders/Inbox?$select=id", ct)
                ?? throw new InvalidOperationException(
                    $"Shared mailbox '{account.SharedAddress}' returned no Inbox — check that access is " +
                    "granted and the address is correct.");
        }
        else
        {
            var me = await _client.GetAsync<GraphMe>(account, "/me?$select=id,userPrincipalName", ct);
            if (string.IsNullOrEmpty(me?.UserPrincipalName))
                throw new InvalidOperationException("Graph /me returned no userPrincipalName.");
            if (!string.Equals(account.Username, me.UserPrincipalName, StringComparison.OrdinalIgnoreCase))
            {
                LogService.Log($"GraphMailService: token UPN {me.UserPrincipalName} differs from account.Username {account.Username}; updating.");
                account.Username = me.UserPrincipalName;
            }
        }
        var wellKnown = await ResolveWellKnownFolderIdsAsync(account, ct);

        // Register the account only after every connect-time fetch succeeds, so a cancelled or
        // failed connect never leaves a half-registered account — one that passes the Account()
        // guard but has no well-known folder map, which would classify every folder as None.
        _wellKnownFolders[account.Id] = wellKnown;
        _accounts[account.Id] = account;
        LogService.Log($"GraphMailService: connected for {account.AccountLabel} ({account.Username}).");
    }

    public bool IsConnected(Guid accountId) => _accounts.ContainsKey(accountId);

    /// <summary>
    /// Resolves the stable IDs of the well-known folders (Inbox, Sent, Drafts, Deleted, Junk) by
    /// their Graph well-known names, so detection survives localized display names and user renames.
    /// A folder that doesn't exist (e.g. no Junk) is simply skipped.
    /// </summary>
    private async Task<Dictionary<string, SpecialFolderKind>> ResolveWellKnownFolderIdsAsync(AccountModel account, CancellationToken ct)
    {
        var lookups = WellKnownFolders.Select(async wk =>
        {
            try
            {
                var f = await _client.GetAsync<GraphMailFolder>(account, $"/me/mailFolders/{wk.Name}?$select=id", ct);
                return (Id: f?.Id, wk.Kind);
            }
            catch (OperationCanceledException)
            {
                throw; // propagate cancellation — a cancelled connect must not look like success
            }
            catch (Exception ex)
            {
                // A 404 means the folder genuinely doesn't exist (e.g. no Junk). Other failures
                // (401/403/503) shouldn't silently degrade folder classification, so log at
                // warning level — not Debug — and skip just this one.
                LogService.Log($"GraphMailService: well-known folder '{wk.Name}' not resolved: {ex.Message}");
                return (Id: (string?)null, wk.Kind);
            }
        });

        var map = new Dictionary<string, SpecialFolderKind>();
        foreach (var (id, kind) in await Task.WhenAll(lookups))
            if (!string.IsNullOrEmpty(id)) map[id] = kind;
        return map;
    }

    public Task DisconnectAsync(Guid accountId, CancellationToken ct = default) => Task.CompletedTask;

    /// <inheritdoc />
    /// <remarks>
    /// Graph has no held connection to test, so "reachable" means a live authenticated API call
    /// succeeded: acquiring a token and reading the Inbox's counts. That exercises the same auth
    /// and network path the mail UI depends on, which is what the question is really about.
    /// </remarks>
    public async Task<ProbeResult> ProbeAccountAsync(Guid accountId, CancellationToken ct = default)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();

        if (!_accounts.TryGetValue(accountId, out var account))
        {
            return new ProbeResult(ProbeOutcome.NotSupported, sw.ElapsedMilliseconds,
                "account is not registered with the Graph service, so there is nothing to test");
        }

        try
        {
            var inbox = await _client.GetAsync<GraphMailFolder>(
                account, "/me/mailFolders/Inbox?$select=totalItemCount,unreadItemCount", ct);

            return inbox == null
                ? new ProbeResult(ProbeOutcome.Unreachable, sw.ElapsedMilliseconds,
                    "Graph returned no Inbox for this account")
                : new ProbeResult(ProbeOutcome.Reachable, sw.ElapsedMilliseconds,
                    $"Inbox count={inbox.TotalItemCount} unread={inbox.UnreadItemCount} (Microsoft Graph)");
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            return new ProbeResult(ProbeOutcome.Unreachable, sw.ElapsedMilliseconds,
                LogService.FormatException(ex));
        }
    }

    private AccountModel Account(Guid accountId)
        => _accounts.TryGetValue(accountId, out var a)
            ? a
            : throw new AccountNotConnectedException(accountId);

    // ── Folders ──────────────────────────────────────────────────────────────────
    public async Task<List<MailFolderModel>> GetFoldersAsync(Guid accountId, CancellationToken ct = default)
    {
        var account = Account(accountId);

        // Graph's /me/mailFolders returns ONLY top-level folders. Nested folders live under each
        // folder's /childFolders endpoint, so walk down into any folder that reports children —
        // otherwise sub-folders (e.g. Inbox/Projects/2026) never appear in the tree at all.
        const string select =
            "$select=id,displayName,parentFolderId,childFolderCount,totalItemCount,unreadItemCount";

        var all = await _client.GetAllPagesAsync<GraphMailFolder>(
            account, $"/me/mailFolders?$top=100&{select}", ct);

        var wellKnown = _wellKnownFolders.TryGetValue(accountId, out var map) ? map : EmptyWellKnown;
        // A folder deleted via Graph is moved under Deleted Items (a soft delete), so don't descend
        // into the Trash folder — surfacing those recoverable folders back in the tree makes a delete
        // look like it didn't take. We still show Deleted Items itself, just not its sub-folders.
        var trashId = wellKnown.FirstOrDefault(kv => kv.Value == SpecialFolderKind.Trash).Key;
        if (trashId == null)
            LogService.Log($"GraphMailService: Trash folder id unresolved for account {accountId}; " +
                           "cannot filter recoverable sub-folders out of the tree.");

        // Breadth-first descent: each iteration fetches the children of folders known to have them.
        var pending = new Queue<GraphMailFolder>(all.Where(f => f.ChildFolderCount > 0 && (trashId == null || f.Id != trashId)));
        while (pending.Count > 0)
        {
            var parent = pending.Dequeue();
            var children = await _client.GetAllPagesAsync<GraphMailFolder>(
                account, $"/me/mailFolders/{parent.Id}/childFolders?$top=100&{select}", ct);
            all.AddRange(children);
            foreach (var c in children.Where(c => c.ChildFolderCount > 0 && (trashId == null || c.Id != trashId)))
                pending.Enqueue(c);
        }

        // Prefer the well-known folder ID resolved at connect (locale- and rename-proof);
        // fall back to display-name matching for anything not resolved.
        var kinds = all.Select(f => wellKnown.TryGetValue(f.Id, out var k) ? k : MapWellKnownFolder(f.DisplayName)).ToList();
        var own = OwnStandardFolderIds(
            all.Select((f, i) => (f.Id, f.ParentFolderId, kinds[i])).ToList(), wellKnown);

        return all.Select((f, i) =>
        {
            var kind = kinds[i];
            return new MailFolderModel
            {
                AccountId = accountId,
                FullName = f.Id,             // Graph uses opaque folder IDs as the "folder name"
                ParentId = f.ParentFolderId, // hierarchy is by parent reference, not a path separator
                DisplayName = f.DisplayName,
                UnreadCount = f.UnreadItemCount,
                MessageCount = f.TotalItemCount,
                Kind = kind,
                IsOwnStandard = kind == SpecialFolderKind.None ? null : own.Contains(f.Id),
                ExcludeFromAllMail = IsExcludedKind(kind),
            };
        }).ToList();
    }

    // ── Message summaries ────────────────────────────────────────────────────────
    public Task<List<MailMessageSummary>> GetMessageSummariesAsync(
        Guid accountId, string folderName, int maxMessages, CancellationToken ct = default)
        => FetchSummariesAsync(Account(accountId), folderName, maxMessages, since: null, ct);

    public Task<List<MailMessageSummary>> GetMessagesSinceDateAsync(
        Guid accountId, string folderName, DateTime since, CancellationToken ct = default)
        => FetchSummariesAsync(Account(accountId), folderName, 999, since, ct);

    // Graph ignores sinceMessageId (its message IDs are non-numeric). Until delta polling lands in
    // PR 7, an incremental sync just re-fetches the recent N; the store/VM dedupe by MessageId.
    public Task<List<MailMessageSummary>> GetMessagesSinceAsync(
        Guid accountId, string folderName, string sinceMessageId, int initialCount, CancellationToken ct = default)
        => FetchSummariesAsync(Account(accountId), folderName, initialCount, since: null, ct);

    private async Task<List<MailMessageSummary>> FetchSummariesAsync(
        AccountModel account, string folderName, int limit, DateTime? since, CancellationToken ct)
    {
        var top = limit > 0 ? Math.Min(limit, 999) : 500;
        // internetMessageId is REQUIRED: it is the RFC 5322 Message-ID, the stable cross-copy identity
        // aggregate views (All Mail etc.) use to collapse duplicates (MessageDeduplicator). Without it
        // every Graph summary has an empty Message-ID, so dedup falls back to (folder, per-fetch id) —
        // and any path that yields a slightly different folder/id representation shows the SAME message
        // twice. Omitting it here is what caused duplicate rows in All Mail (#366).
        var path = $"/me/mailFolders/{folderName}/messages?$top={top}&$orderby=receivedDateTime desc" +
                   "&$select=id,internetMessageId,subject,from,toRecipients,ccRecipients,receivedDateTime,isRead,bodyPreview,hasAttachments,flag";
        if (since.HasValue)
            path += $"&$filter=receivedDateTime ge {since.Value.ToUniversalTime():yyyy-MM-ddTHH:mm:ssZ}";

        // Single page only — $top bounds the result like IMAP's initialCount (no nextLink following).
        var page = await _client.GetAsync<GraphCollection<GraphMessage>>(account, path, GraphHeaders.ImmutableId, ct);
        return (page?.Value ?? new List<GraphMessage>())
            .Select(m => MapToSummary(m, account.Id, folderName)).ToList();
    }

    /// <summary>
    /// Server search (#717, phase 3): Graph's <c>$search</c> over the whole mailbox, following pages until
    /// <paramref name="maxResults"/>. Graph orders search results by relevance and allows no <c>$orderby</c>
    /// with <c>$search</c>, so they are sorted newest first here. <paramref name="folderNames"/> is ignored;
    /// each result carries its own folder.
    /// </summary>
    public async Task<List<MailMessageSummary>> SearchServerAsync(
        Guid accountId, MessageSearchQuery query, IReadOnlyList<string> folderNames, int maxResults, CancellationToken ct = default)
    {
        var kql = Helpers.ServerSearchQuery.ToGraphKql(query);
        if (kql == null || maxResults <= 0) return [];
        var account = Account(accountId);
        var top = Math.Min(maxResults, 250);
        string? path = "/me/messages?$search=" + Uri.EscapeDataString("\"" + kql + "\"") + $"&$top={top}" +
                       "&$select=id,internetMessageId,subject,from,toRecipients,ccRecipients,receivedDateTime,isRead,bodyPreview,hasAttachments,flag,parentFolderId";
        var found = new List<MailMessageSummary>();
        while (path != null && found.Count < maxResults)
        {
            var page = await _client.GetAsync<GraphCollection<GraphMessage>>(account, path, GraphHeaders.ImmutableId, ct);
            if (page?.Value == null) break;
            found.AddRange(page.Value
                .Where(m => !string.IsNullOrEmpty(m.ParentFolderId))
                .Select(m => MapToSummary(m, accountId, m.ParentFolderId!)));
            path = page.NextLink;
        }
        LogService.Log($"SearchServer (Graph): {found.Count} found");
        return [.. found.OrderByDescending(m => m.Date).Take(maxResults)];
    }

    // ── Message detail ───────────────────────────────────────────────────────────
    public async Task<MailMessageDetail> GetMessageDetailAsync(
        Guid accountId, string folderName, string messageId, CancellationToken ct = default)
    {
        var path = $"/me/messages/{messageId}" +
                   "?$select=id,subject,body,from,toRecipients,ccRecipients,replyTo,internetMessageId,receivedDateTime,isRead,hasAttachments" +
                   "&$expand=attachments($select=id,name,contentType,size,isInline)";
        var m = await _client.GetAsync<GraphMessage>(Account(accountId), path, GraphHeaders.ImmutableId, ct)
            ?? throw new InvalidOperationException($"Graph message {messageId} not found.");
        var detail = MapToDetail(m, accountId, folderName);
        await TryAttachCalendarInviteAsync(accountId, messageId, m, detail, ct);
        return detail;
    }

    // Graph's message JSON never surfaces the text/calendar MIME part, so a meeting request arrives
    // with no invite to drive the reading-pane Accept/Decline card. For those messages only, fetch
    // the raw RFC 822 MIME ($value) and extract the ICS — reusing IcsModel and the existing IMAP RSVP
    // flow (MainViewModel.RespondToCalendarInviteAsync). CalendarIcs is set alongside CalendarInvite so
    // the invite survives caching (see the ImapMailService note; same prefetch-vs-open race). Issue #332.
    private async Task TryAttachCalendarInviteAsync(
        Guid accountId, string messageId, GraphMessage m, MailMessageDetail detail, CancellationToken ct)
    {
        if (!IsMeetingMessage(m.ODataType)) return;
        try
        {
            var mime = await _client.GetBytesAsync(Account(accountId), $"/me/messages/{messageId}/$value", GraphHeaders.ImmutableId, ct);
            using var stream = new MemoryStream(mime);
            var message = await MimeMessage.LoadAsync(stream, ct);
            // The same part query and the same assignment rule the other two backends use — the
            // CalendarIcs-with-CalendarInvite invariant is stated once, in PopulateCalendar.
            ImapMailService.PopulateCalendar(detail, ImapMailService.FindCalendarText(message));
        }
        catch (Exception ex)
        {
            // A missing/garbled invite must never break opening the message — fall through to the
            // normal (invite-less) detail, exactly as the IMAP path does on a parse failure.
            LogService.Log($"GraphMailService: failed to fetch/parse calendar invite for {messageId}: {ex.Message}");
        }
    }

    /// <summary>True when the message instance is a meeting-related derived type (invite, response,
    /// or cancellation), signalled by Graph's <c>@odata.type</c> annotation.</summary>
    private static bool IsMeetingMessage(string? odataType)
        => odataType != null && odataType.Contains("eventMessage", StringComparison.OrdinalIgnoreCase);

    // Graph GET does not set the Seen flag, so prefetch is identical to a normal detail fetch.
    public Task<MailMessageDetail> PrefetchMessageDetailAsync(
        Guid accountId, string folderName, string messageId, CancellationToken ct = default)
        => GetMessageDetailAsync(accountId, folderName, messageId, ct);

    public Task MarkReadAsync(Guid accountId, string folderName, string messageId, CancellationToken ct = default)
        => _client.PatchAsync(Account(accountId), $"/me/messages/{messageId}", new { isRead = true }, GraphHeaders.ImmutableId, ct);

    public Task SetMessageFlaggedAsync(Guid accountId, string folderName, string messageId, bool flagged, CancellationToken ct = default)
    {
        var status = flagged ? "flagged" : "notFlagged";
        return _client.PatchAsync(Account(accountId), $"/me/messages/{messageId}",
            new { flag = new { flagStatus = status } }, GraphHeaders.ImmutableId, ct);
    }

    // ── Status / reconciliation ──────────────────────────────────────────────────
    public async Task<(int Total, int Unread)> GetInboxStatusAsync(Guid accountId, CancellationToken ct = default)
    {
        var f = await _client.GetAsync<GraphMailFolder>(
            Account(accountId), "/me/mailFolders/Inbox?$select=totalItemCount,unreadItemCount", ct);
        return (f?.TotalItemCount ?? 0, f?.UnreadItemCount ?? 0);
    }

    public async Task<IList<string>> GetFolderMessageIdsAsync(Guid accountId, string folderName, CancellationToken ct = default)
    {
        var msgs = await _client.GetAllPagesAsync<GraphMessage>(
            Account(accountId), $"/me/mailFolders/{folderName}/messages?$select=id&$top=999",
            scopes: null, silentOnly: false, GraphHeaders.ImmutableId, onPage: NotePages(accountId, folderName), ct);
        return msgs.Select(m => m.Id).ToList();
    }

    // Whether each folder's latest listing took more than one page.
    private readonly ConcurrentDictionary<(Guid Account, string Folder), bool> _listedInPages = new();

    private Action<int> NotePages(Guid accountId, string folderName) =>
        page => _listedInPages[(accountId, folderName)] = page > 1;

    /// <summary>
    /// Mail moving in or out while Graph is being read page by page can shift a message past the page
    /// boundary, so that no page lists it. Before such a message is taken for gone, it is asked for by id.
    /// </summary>
    public async Task<IReadOnlyList<string>> ConfirmGoneAsync(
        Guid accountId, string folderName, IReadOnlyList<string> messageIds, CancellationToken ct = default)
    {
        if (!_listedInPages.GetValueOrDefault((accountId, folderName))) return messageIds;

        var account = Account(accountId);
        // The folder's own id: the name it was listed by can be a well-known one, such as "inbox".
        var folderId = (await _client.GetAsync<GraphMailFolder>(account, $"/me/mailFolders/{folderName}?$select=id", ct))?.Id;
        var gone = new List<string>();
        foreach (var id in messageIds)
        {
            try
            {
                var found = await _client.GetAsync<GraphMessage>(
                    account, $"/me/messages/{id}?$select=id,parentFolderId", GraphHeaders.ImmutableId, ct);
                if (folderId != null && found?.ParentFolderId is { } parent && parent != folderId) gone.Add(id);
            }
            catch (HttpRequestException ex) when (IsAlreadyGone(ex)) { gone.Add(id); }
        }
        if (gone.Count < messageIds.Count)
            LogService.Log($"Graph: {messageIds.Count - gone.Count} message(s) missing from a paged listing are still in the folder");
        return gone;
    }

    public async Task<IReadOnlyList<(string Id, DateTimeOffset ReceivedUtc, bool IsRead)>> GetFolderMessageIdDatesAsync(
        Guid accountId, string folderName, CancellationToken ct = default)
    {
        // Same paged id-listing as GetFolderMessageIdsAsync, with receivedDateTime and isRead added to the
        // projection so the sweep can window-filter and reconcile read state without a message fetch (#462).
        var msgs = await _client.GetAllPagesAsync<GraphMessage>(
            Account(accountId), $"/me/mailFolders/{folderName}/messages?$select=id,receivedDateTime,isRead&$top=999",
            scopes: null, silentOnly: false, GraphHeaders.ImmutableId, onPage: NotePages(accountId, folderName), ct);
        return msgs.Select(m => (m.Id, m.ReceivedDateTime.ToUniversalTime(), m.IsRead ?? false)).ToList();
    }

    public Task<string?> FindDraftsFolderNameAsync(Guid accountId, CancellationToken ct = default)
        => Task.FromResult<string?>("Drafts"); // Graph well-known folder name; valid as a folder ID

    // ── Safe no-ops (Graph has no persistent connection / IDLE; previews are native) ──
    public Task NoOpAsync(Guid accountId, CancellationToken ct = default) => Task.CompletedTask;
    public Task<int> PollAsync(Guid accountId, string folderName, CancellationToken ct = default) => Task.FromResult(0);
    public async Task<int> CountTrashMessagesAsync(Guid accountId, CancellationToken ct = default)
    {
        var f = await _client.GetAsync<GraphMailFolder>(
            Account(accountId), $"/me/mailFolders/{DeletedItemsFolderId}?$select=totalItemCount", ct);
        return f?.TotalItemCount ?? throw new InvalidOperationException("Deleted Items gave no count.");
    }
    public Task<IReadOnlyDictionary<string, string>> FetchPreviewsAsync(
        Guid accountId, string folderName, IList<string> messageIds, int maxLines, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>()); // bodyPreview is fetched inline

    // ── Mutations / attachments / folder CRUD ────────────────────────────────────
    // Graph well-known folder names double as folder ids in URLs.
    private const string DeletedItemsFolderId = "deleteditems";
    private const string RootFolderId         = "msgfolderroot";

    public async Task MarkReadBatchAsync(Guid accountId, string folderName, IList<string> messageIds, CancellationToken ct = default)
    {
        var account = Account(accountId);
        foreach (var id in messageIds)
            await _client.PatchAsync(account, $"/me/messages/{id}", new { isRead = true }, GraphHeaders.ImmutableId, ct);
    }

    public Task MoveToTrashAsync(Guid accountId, string folderName, string messageId, CancellationToken ct = default)
        => MoveMessagesAsync(accountId, folderName, new[] { messageId }, DeletedItemsFolderId, ct);

    public Task MoveToTrashBatchAsync(Guid accountId, string folderName, IList<string> messageIds, CancellationToken ct = default)
        => MoveMessagesAsync(accountId, folderName, messageIds, DeletedItemsFolderId, ct);

    // Graph message ids are mutable — they change when a message moves between folders (server rules,
    // Outlook, any move), so a cached id can go stale and a delete/move against it returns 404
    // ErrorItemNotFound (#366). A 404 means the message is already gone from that id, so the caller's
    // intent (remove it from here) is satisfied: treat it as done instead of throwing, which would
    // otherwise drive the "delete may not have completed — refreshing" path that re-syncs the folder
    // and makes the message reappear. Immutable ids (Part B / #366) remove the staleness; this keeps
    // a stray stale id from resurrecting a message in the meantime.
    private static bool IsAlreadyGone(HttpRequestException ex) => ex.StatusCode == HttpStatusCode.NotFound;

    public async Task PermanentlyDeleteBatchAsync(Guid accountId, string folderName, IList<string> messageIds, CancellationToken ct = default)
    {
        var account = Account(accountId);
        foreach (var id in messageIds)
        {
            try { await _client.DeleteAsync(account, $"/me/messages/{id}", GraphHeaders.ImmutableId, ct); }
            catch (HttpRequestException ex) when (IsAlreadyGone(ex))
            { LogService.Debug($"GraphMailService: delete {id} → 404, already gone; treating as deleted (#366)."); }
        }
    }

    public async Task<int> EmptyTrashAsync(Guid accountId, CancellationToken ct = default)
    {
        var account = Account(accountId);
        var msgs = await _client.GetAllPagesAsync<GraphMessage>(
            account, $"/me/mailFolders/{DeletedItemsFolderId}/messages?$select=id&$top=999",
            scopes: null, silentOnly: false, GraphHeaders.ImmutableId, ct);
        foreach (var m in msgs)
        {
            try { await _client.DeleteAsync(account, $"/me/messages/{m.Id}", GraphHeaders.ImmutableId, ct); }
            catch (HttpRequestException ex) when (IsAlreadyGone(ex))
            { LogService.Debug($"GraphMailService: empty-trash delete {m.Id} → 404, already gone (#366)."); }
        }
        return msgs.Count;
    }

    public async Task<string> AppendDraftAsync(Guid accountId, ComposeModel draft, string? replaceMessageId, CancellationToken ct = default)
    {
        var account = Account(accountId);

        // POST the new draft to /me/messages (base64, text/plain) FIRST — Graph files it under Drafts
        // and returns the created message. Only then delete the old copy: Graph's DELETE is an
        // immediate, unrecoverable hard delete (unlike IMAP's deferred expunge), so a failure between
        // the two must leave the content recoverable (at worst a duplicate draft) rather than gone.
        var mime = MimeMessageBuilder.Build(draft, account, MimeMessageBuilder.AppUserAgent);
        var body = await MimeMessageBuilder.ToBase64BytesAsync(mime, ct);
        var created = await _client.PostRawReadAsync<GraphMessage>(account, "/me/messages", body, "text/plain", GraphHeaders.ImmutableId, ct);
        var newId = created?.Id ?? string.Empty;

        if (!string.IsNullOrEmpty(replaceMessageId) && !string.IsNullOrEmpty(newId))
        {
            // The prior draft's id may be stale (a 404) — the new copy is already saved, so a
            // failure to remove the old one is at worst a duplicate draft, never lost content (#366).
            try { await _client.DeleteAsync(account, $"/me/messages/{replaceMessageId}", GraphHeaders.ImmutableId, ct); }
            catch (HttpRequestException ex) when (IsAlreadyGone(ex))
            { LogService.Debug($"GraphMailService: replace-draft delete {replaceMessageId} → 404, already gone (#366)."); }
        }

        return newId;
    }

    // Graph's /sendMail auto-saves the sent message to the Sent folder, so there is nothing to append.
    public Task AppendToSentAsync(Guid accountId, ComposeModel sent, CancellationToken ct = default)
        => Task.CompletedTask;

    public Task<byte[]> DownloadAttachmentAsync(Guid accountId, string folderName, string messageId, string partSpecifier, CancellationToken ct = default)
        // partSpecifier carries the Graph attachment id (set by MapToDetail).
        => _client.GetBytesAsync(Account(accountId), $"/me/messages/{messageId}/attachments/{partSpecifier}/$value", GraphHeaders.ImmutableId, ct);

    /// <summary>
    /// The whole message as Exchange stores it (#728) — the same <c>$value</c> MIME download the
    /// meeting-invite path uses. A GET never changes the read state.
    /// </summary>
    public async Task CopyOriginalMessageToAsync(Guid accountId, string folderName, string messageId, Stream destination, CancellationToken ct = default)
    {
        try
        {
            await _client.CopyToAsync(Account(accountId), $"/me/messages/{messageId}/$value",
                GraphHeaders.ImmutableId, destination, ct);
        }
        catch (System.Net.Http.HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            throw new MessageOriginalUnavailableException(
                "The message is no longer on the server. It may have been moved or deleted from another device.");
        }
    }

    /// <summary>
    /// The header block from the start of the message's <c>$value</c> MIME, read no further than the
    /// blank line that ends it — not the message body or its attachments. (Disposing a part-read
    /// response may still drain a little more, up to about 1 MB, to reuse the connection.) Not
    /// <c>internetMessageHeaders</c>: that gives the headers unfolded and, as documented, not for every
    /// message, where this is the text as Exchange holds it.
    /// </summary>
    public async Task<MessageHeaders> GetRawHeadersAsync(Guid accountId, string folderName, string messageId, CancellationToken ct = default)
    {
        try
        {
            return await _client.ReadAsync(Account(accountId), $"/me/messages/{messageId}/$value",
                GraphHeaders.ImmutableId, Helpers.MessageHeaderBlock.ReadAsync, ct);
        }
        catch (System.Net.Http.HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            throw new MessageOriginalUnavailableException(
                "The message is no longer on the server. It may have been moved or deleted from another device.");
        }
    }

    public async Task CopyMessagesAsync(Guid accountId, string folderName, IList<string> messageIds, string destinationFolder, CancellationToken ct = default)
    {
        var account = Account(accountId);
        foreach (var id in messageIds)
            await _client.PostAsync(account, $"/me/messages/{id}/copy", new { destinationId = destinationFolder }, GraphHeaders.ImmutableId, ct);
    }

    public async Task MoveMessagesAsync(Guid accountId, string folderName, IList<string> messageIds, string destinationFolder, CancellationToken ct = default)
    {
        var account = Account(accountId);
        foreach (var id in messageIds)
        {
            // Includes move-to-trash (delete). A 404 means this id already moved/was reassigned, so
            // the message isn't here to move — treat as done rather than surfacing a hard failure that
            // would re-sync and resurrect it (#366).
            try { await _client.PostAsync(account, $"/me/messages/{id}/move", new { destinationId = destinationFolder }, GraphHeaders.ImmutableId, ct); }
            catch (HttpRequestException ex) when (IsAlreadyGone(ex))
            { LogService.Debug($"GraphMailService: move {id} → 404, already gone/moved; treating as done (#366)."); }
        }
    }

    public async Task CreateFolderAsync(Guid accountId, string? parentFolderName, string name, CancellationToken ct = default)
    {
        var account = Account(accountId);
        // null parent = account root; otherwise create under the parent's childFolders collection.
        var path = string.IsNullOrEmpty(parentFolderName)
            ? "/me/mailFolders"
            : $"/me/mailFolders/{parentFolderName}/childFolders";
        await _client.PostAsync(account, path, new { displayName = name }, ct);
    }

    public Task DeleteFolderAsync(Guid accountId, string folderName, CancellationToken ct = default)
        // Graph moves a deleted folder to Deleted Items (recoverable), matching the IMAP safety behaviour.
        => _client.DeleteAsync(Account(accountId), $"/me/mailFolders/{folderName}", ct);

    public async Task<string> RenameFolderAsync(Guid accountId, string folderName, string newName, string? newParentFolderName, CancellationToken ct = default)
    {
        var account = Account(accountId);
        // Rename: set the display name. Only move when a new parent is actually requested — a
        // rename-only call (null newParentFolderName) must not POST a redundant move-to-root.
        await _client.PatchAsync(account, $"/me/mailFolders/{folderName}", new { displayName = newName }, ct);
        if (!string.IsNullOrEmpty(newParentFolderName))
            await _client.PostAsync(account, $"/me/mailFolders/{folderName}/move", new { destinationId = newParentFolderName }, ct);
        // A folder's id survives both a rename and a move, so everything that refers to it by id
        // (rules, the cache, favorites) is still right.
        return folderName;
    }

    public Task MoveFolderAsync(Guid accountId, string folderName, string? newParentFolderName, CancellationToken ct = default)
    {
        // The name is unchanged, so no PATCH: only the move. The top level of a mailbox is the
        // hidden msgfolderroot that Inbox and Sent Items sit in, a well-known id Graph accepts as a
        // destination (#954).
        var destination = string.IsNullOrEmpty(newParentFolderName) ? RootFolderId : newParentFolderName;
        return _client.PostAsync(Account(accountId), $"/me/mailFolders/{folderName}/move", new { destinationId = destination }, ct);
    }

    public Task CopyFolderAsync(Guid accountId, string folderName, string? destinationParentName, CancellationToken ct = default)
    {
        // Graph copies the folder and all of its messages (and sub-folders) server-side in one call.
        var destination = string.IsNullOrEmpty(destinationParentName) ? RootFolderId : destinationParentName;
        return _client.PostAsync(Account(accountId), $"/me/mailFolders/{folderName}/copy", new { destinationId = destination }, ct);
    }

    public void Dispose()
    {
        _client.Dispose();
        GC.SuppressFinalize(this);
    }

    // ── Mapping helpers ──────────────────────────────────────────────────────────
    private static MailMessageSummary MapToSummary(GraphMessage m, Guid accountId, string folderName) => new()
    {
        MessageId = m.Id,
        AccountId = accountId,
        FolderName = folderName,
        InternetMessageId = m.InternetMessageId ?? string.Empty,
        // Name alone in the list, address beside it for matching (#801, #803) — as IMAP and POP3 rows have it.
        // The detail below keeps the full "Name <address>".
        From = m.From?.EmailAddress?.AsDisplayString() ?? string.Empty,
        FromEmail = m.From?.EmailAddress?.Address ?? string.Empty,
        To = JoinRecipients(m.ToRecipients),
        Cc = JoinRecipients(m.CcRecipients),
        Subject = m.Subject ?? MailSubject.Placeholder,
        Date = m.ReceivedDateTime,
        IsRead          = m.IsRead ?? false,
        Preview         = m.BodyPreview ?? string.Empty,
        HasAttachments  = m.HasAttachments,
        IsServerFlagged = m.Flag?.FlagStatus == "flagged",
    };

    private static MailMessageDetail MapToDetail(GraphMessage m, Guid accountId, string folderName)
    {
        var isHtml = string.Equals(m.Body?.ContentType, "html", StringComparison.OrdinalIgnoreCase);
        var attachments = (m.Attachments ?? new List<GraphAttachment>())
            .Where(a => !a.IsInline)
            .Select(a => new AttachmentModel
            {
                FileName = a.Name ?? "(attachment)",
                ContentType = a.ContentType ?? "application/octet-stream",
                FileSize = a.Size,
                PartSpecifier = a.Id, // Graph attachment id; used by DownloadAttachment in PR 5/6
            }).ToList();

        return new MailMessageDetail
        {
            MessageId = m.Id,
            AccountId = accountId,
            FolderName = folderName,
            From = m.From?.EmailAddress?.AsHeaderString() ?? string.Empty,
            To = JoinRecipients(m.ToRecipients),
            Cc = JoinRecipients(m.CcRecipients),
            ReplyTo = JoinRecipients(m.ReplyTo),
            Subject = m.Subject ?? MailSubject.Placeholder,
            Date = m.ReceivedDateTime,
            IsRead = m.IsRead ?? false,
            InternetMessageId = m.InternetMessageId ?? string.Empty,
            PlainTextBody = isHtml ? string.Empty : (m.Body?.Content ?? string.Empty),
            HtmlBody = isHtml ? (m.Body?.Content ?? string.Empty) : string.Empty,
            Attachments = attachments,
        };
    }

    private static string JoinRecipients(List<GraphRecipient>? recipients)
        => string.Join(", ", (recipients ?? new List<GraphRecipient>())
            .Select(r => r.EmailAddress?.AsHeaderString() ?? string.Empty)
            .Where(s => s.Length > 0));

    private static SpecialFolderKind MapWellKnownFolder(string displayName) => displayName.Trim().ToLowerInvariant() switch
    {
        "inbox" => SpecialFolderKind.Inbox,
        "sent items" or "sent" => SpecialFolderKind.Sent,
        "drafts" => SpecialFolderKind.Drafts,
        "deleted items" or "trash" => SpecialFolderKind.Trash,
        "junk email" or "junk" => SpecialFolderKind.Junk,
        "archive" => SpecialFolderKind.Archive,
        _ => SpecialFolderKind.None,
    };

    /// <summary>
    /// The ids of the account's own standard folders (#1281): each well-known folder resolved at
    /// connect, and, for a kind with no well-known folder known (a mailbox with no Archive, or a
    /// shared mailbox, where none are resolved), the one folder named as that kind nearest the top
    /// of the mailbox, the first listed among equals, as IMAP chooses one by name. A folder that only
    /// shares a standard folder's name, such as an "Archive" inside another folder, is the user's.
    /// </summary>
    internal static HashSet<string> OwnStandardFolderIds(
        IReadOnlyList<(string Id, string? ParentId, SpecialFolderKind Kind)> folders,
        IReadOnlyDictionary<string, SpecialFolderKind> wellKnown)
    {
        var own = new HashSet<string>(wellKnown.Keys, StringComparer.Ordinal);
        var parents = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var f in folders) parents.TryAdd(f.Id, f.ParentId);
        // How many of the listed folders it sits inside; the mailbox root is not listed. Bounded, so
        // a parent loop in a bad reply cannot spin.
        int Depth(string id)
        {
            var depth = 0;
            for (var p = parents[id]; p != null && parents.TryGetValue(p, out var next) && depth < folders.Count; p = next)
                depth++;
            return depth;
        }

        foreach (var group in folders.Where(f => f.Kind != SpecialFolderKind.None).GroupBy(f => f.Kind))
        {
            // Only a well-known folder that is in the list stands for its kind.
            if (wellKnown.Any(kv => kv.Value == group.Key && parents.ContainsKey(kv.Key))) continue;
            own.Add(group.OrderBy(f => Depth(f.Id)).First().Id);
        }
        return own;
    }

    private static bool IsExcludedKind(SpecialFolderKind kind)
        => kind is SpecialFolderKind.Sent or SpecialFolderKind.Drafts
            or SpecialFolderKind.Trash or SpecialFolderKind.Junk;
}

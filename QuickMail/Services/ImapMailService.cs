using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;
using MailKit.Security;
using MimeKit;
using QuickMail.Helpers;
using QuickMail.Models;

namespace QuickMail.Services;

public class ImapMailService : IMailService, IChangeNotifier, IConnectionProbe
{
    private static readonly string[] ComposeModeHeaders = ["X-QuickMail-Compose-Mode"];

    private const int DefaultMaxConnectionsPerAccount = 6;
    private const int AbsoluteMaxConnectionsPerAccount = 15;
    private const int ForegroundReservedConnectionCount = 2;

    private readonly IOAuthService _oauth;
    private readonly IConfigService? _config;
    private readonly ConcurrentDictionary<Guid, AccountConnectionPool> _pools = new();
    private readonly ConcurrentDictionary<Guid, AccountModel> _accounts = new();
    private readonly ConcurrentDictionary<Guid, string>  _passwords     = new();
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _poolLocks = new();
    private readonly ConcurrentDictionary<Guid, CancellationTokenSource> _idleCts = new();
    private readonly ConcurrentDictionary<Guid, int> _idleRetryCount = new();
    private bool _disposed;

    public event Action<Guid, bool, Exception?>? AccountReachabilityChanged;
    public event Action<Guid>? InboxNewMailDetected;
#pragma warning disable CS0067 // IMAP IDLE reports new mail but gives no removal signal; declared to satisfy IChangeNotifier. IMAP removals are caught by reconcile-on-open / periodic reconcile (#366).
    public event Action<Guid, IReadOnlyList<string>>? InboxMessagesRemoved;
#pragma warning restore CS0067

    public ImapMailService(IOAuthService oauth, IConfigService? config = null)
    {
        _oauth  = oauth;
        _config = config;
    }

    private enum ImapLeasePriority
    {
        Foreground,
        Background
    }

    // ── Connect / disconnect ─────────────────────────────────────────────────────

    public async Task ConnectAsync(AccountModel account, string? password = null, CancellationToken ct = default)
    {
        ThrowIfDisposed();

        if (account.AuthType == AuthType.Password)
        {
            if (password is null && !_passwords.TryGetValue(account.Id, out password))
                throw new InvalidOperationException($"No password is available for account {account.Username}.");
        }

        var maxConnections = GetMaxConnectionsPerAccount();
        var poolLock = _poolLocks.GetOrAdd(account.Id, _ => new SemaphoreSlim(1, 1));
        await poolLock.WaitAsync(ct);
        try
        {
            if (_pools.TryGetValue(account.Id, out var existing) &&
                existing.Matches(account, maxConnections))
            {
                existing.UpdateAccount(account, password);
                _accounts[account.Id] = CloneAccount(account);
                if (password is not null)
                    _passwords[account.Id] = password;

                using var existingWarmLease = await existing.RentAsync(ImapLeasePriority.Foreground, ct);
                return;
            }

            if (_pools.TryRemove(account.Id, out var stalePool))
                await stalePool.DisconnectAsync(ct);

            var pool = new AccountConnectionPool(this, account, password, maxConnections);
            _pools[account.Id]   = pool;
            _accounts[account.Id] = CloneAccount(account);
            if (password is not null)
                _passwords[account.Id] = password;

            using var newWarmLease = await pool.RentAsync(ImapLeasePriority.Foreground, ct);
        }
        finally
        {
            poolLock.Release();
        }
    }

    public bool IsConnected(Guid accountId) => _pools.ContainsKey(accountId);

    /// <summary>
    /// Single funnel for <see cref="AccountReachabilityChanged"/>. Every raise carries a reason and
    /// is journaled, because the symptom under investigation is an account showing as disconnected
    /// with no way to tell what decided that. Bare <c>Invoke</c> calls defeat the whole exercise —
    /// raise reachability through here.
    /// </summary>
    private void RaiseReachability(Guid accountId, bool reachable, string reason, Exception? cause = null)
    {
        var label = _accounts.TryGetValue(accountId, out var a) ? a.AccountLabel : accountId.ToString();
        var host  = a?.ImapHost ?? "-";

        ConnectionJournal.Record(
            ConnectionEventKind.Status, label, host,
            reachable ? "reachable" : "unreachable", reason);

        AccountReachabilityChanged?.Invoke(accountId, reachable, cause);
    }

    public async Task DisconnectAsync(Guid accountId, CancellationToken ct = default)
    {
        if (_idleCts.TryRemove(accountId, out var watcherCts))
        {
            try { watcherCts.Cancel(); watcherCts.Dispose(); } catch { }
        }

        if (_pools.TryRemove(accountId, out var pool))
            await pool.DisconnectAsync(ct);

        _accounts.TryRemove(accountId, out _);
        _passwords.TryRemove(accountId, out _);
    }

    // ── Folder list ──────────────────────────────────────────────────────────────

    public async Task<List<MailFolderModel>> GetFoldersAsync(Guid accountId, CancellationToken ct = default)
    {
        using var lease = await RentClientAsync(accountId, ImapLeasePriority.Foreground, ct);
        var client = lease.Client;
        var result = new List<MailFolderModel>();

        // Use IMAP STATUS for all folders — faster than EXAMINE (no select/deselect
        // round-trips) and gives accurate UNSEEN counts that EXAMINE often omits.

        // Always put INBOX first — many servers don't return it via GetFoldersAsync.
        try
        {
            var inbox = client.Inbox!;
            await inbox.StatusAsync(StatusItems.Count | StatusItems.Unread, ct);
            LogService.Log($"INBOX: FullName={inbox.FullName} Count={inbox.Count} Unread={inbox.Unread}");
            result.Add(new MailFolderModel
            {
                FullName     = inbox.FullName,
                HierarchySeparator = inbox.DirectorySeparator,
                DisplayName  = "Inbox",
                UnreadCount  = inbox.Unread,
                MessageCount = inbox.Count,
                AccountId    = accountId,
                Kind         = SpecialFolderKind.Inbox
            });
        }
        // A dropped connection fails the folder listing just below too, which reports it; a cancellation is not
        // a failure at all. Logging either here as an error only added to the startup and reconnect noise (#278).
        catch (Exception ex) when (ConnectionFailure.IsConnectionFailure(ex, ct)
                                   || (ex is OperationCanceledException && ct.IsCancellationRequested))
        {
            LogService.Debug($"GetFolders/Inbox skipped: {LogService.FormatException(ex)}");
        }
        catch (Exception ex) { LogService.Log("GetFolders/Inbox", ex); }

        var folders = await client.GetFoldersAsync(client.PersonalNamespaces[0], cancellationToken: ct);
        LogService.Log($"GetFoldersAsync returned {folders.Count} folders");

        // #613: Exchange and Outlook.com expose the mailbox's calendar, contacts and task folders as
        // ordinary selectable IMAP folders, which then fail to open as mail (Graph's mail folder list
        // leaves them out). Some housekeeping folders are hidden too; see ExchangeNonMailFolders.
        var isMicrosoft = _accounts.TryGetValue(accountId, out var folderAccount) && IsMicrosoftImapAccount(folderAccount);

        // Which folder of each kind is the account's own, so Delete Folder and Rename refuse only
        // those (#1281); Kind alone also marks a user folder that only shares the name.
        var own = OwnStandardFolders(client, folders);

        foreach (var folder in folders)
        {
            if ((folder.Attributes & FolderAttributes.NonExistent) != 0) continue;
            if ((folder.Attributes & FolderAttributes.NoSelect)    != 0) continue;
            if (folder.FullName == client.Inbox!.FullName)              continue;
            if (isMicrosoft && IsExchangeNonMailFolder(folder.FullName, folder.DirectorySeparator))
            {
                LogService.Debug($"  Skipping Exchange non-mail folder: {folder.FullName}");
                continue;
            }

            try
            {
                await folder.StatusAsync(StatusItems.Count | StatusItems.Unread, ct);
                LogService.Log($"  Folder: {folder.FullName} Count={folder.Count} Unread={folder.Unread}");
                result.Add(new MailFolderModel
                {
                    FullName           = folder.FullName,
                    HierarchySeparator = folder.DirectorySeparator,
                    DisplayName        = folder.Name,
                    UnreadCount        = folder.Unread,
                    MessageCount       = folder.Count,
                    AccountId          = accountId,
                    ExcludeFromAllMail = IsExcludedFromAllMail(folder.Attributes, folder.Name),
                    Kind               = GetSpecialFolderKind(folder.Attributes, folder.Name),
                    IsOwnStandard      = own.Contains(folder.FullName),
                });
            }
            catch (Exception ex)
            {
                LogService.Log($"  Cannot get status for folder {folder.FullName}: {ex.Message}");
                result.Add(new MailFolderModel
                {
                    FullName           = folder.FullName,
                    HierarchySeparator = folder.DirectorySeparator,
                    DisplayName        = folder.Name,
                    UnreadCount        = 0,
                    AccountId          = accountId,
                    ExcludeFromAllMail = IsExcludedFromAllMail(folder.Attributes, folder.Name),
                    Kind               = GetSpecialFolderKind(folder.Attributes, folder.Name),
                    IsOwnStandard      = own.Contains(folder.FullName),
                });
            }
        }

        LogService.Log($"GetFoldersAsync: returning {result.Count} folders");
        return result;
    }

    public async Task<(int Total, int Unread)> GetInboxStatusAsync(Guid accountId, CancellationToken ct = default)
    {
        using var lease = await RentClientAsync(accountId, ImapLeasePriority.Background, ct);
        var inbox = lease.Client.Inbox!;
        await inbox.StatusAsync(StatusItems.Count | StatusItems.Unread, ct);
        LogService.Debug($"GetInboxStatus: account={accountId} Total={inbox.Count} Unread={inbox.Unread}");
        return (inbox.Count, inbox.Unread);
    }

    // ── Message lists ────────────────────────────────────────────────────────────

    public async Task<List<MailMessageSummary>> GetMessageSummariesAsync(
        Guid accountId, string folderName, int maxMessages, CancellationToken ct = default)
    {
        LogService.Log($"GetMessageSummaries: folder={folderName} maxMessages={maxMessages}");
        using var lease = await RentClientAsync(accountId, ImapLeasePriority.Foreground, ct);
        var client = lease.Client;
        var folder = await client.GetFolderAsync(folderName, ct);
        await folder.OpenAsync(FolderAccess.ReadOnly, ct);
        LogService.Log($"  Opened. Count={folder.Count} Unread={folder.Unread}");
        try
        {
            if (folder.Count == 0) return new List<MailMessageSummary>();

            var startIndex = Math.Max(0, folder.Count - maxMessages);
            var summaries  = await folder.FetchAsync(
                startIndex, -1,
                MessageSummaryItems.UniqueId
                | MessageSummaryItems.Envelope
                | MessageSummaryItems.Flags
                | MessageSummaryItems.PreviewText    // free if server supports PREVIEW
                | MessageSummaryItems.BodyStructure, // whether it has attachments (#931)
                _mailingListHeaders,
                ct);

            var result = summaries
                .OrderByDescending(s => s.Envelope?.Date ?? DateTimeOffset.MinValue)
                .Select(s => SummaryToModel(s, accountId, folderName))
                .ToList();

            LogService.Log($"  Returning {result.Count} summaries (preview={result.Count(r => !string.IsNullOrEmpty(r.Preview))} prefilled)");
            return result;
        }
        finally { await folder.CloseAsync(false, ct); }
    }

    public async Task<List<MailMessageSummary>> GetMessagesSinceDateAsync(
        Guid accountId, string folderName, DateTime since, CancellationToken ct = default)
    {
        LogService.Log($"GetMessagesSinceDate: folder={folderName} since={since:yyyy-MM-dd}");
        using var lease = await RentClientAsync(accountId, ImapLeasePriority.Background, ct);
        var client = lease.Client;
        var folder = await client.GetFolderAsync(folderName, ct);
        await folder.OpenAsync(FolderAccess.ReadOnly, ct);
        try
        {
            var query   = SearchQuery.DeliveredAfter(since.Date);
            var uids    = await folder.SearchAsync(query, ct);
            if (uids.Count == 0) return new List<MailMessageSummary>();

            var items = MessageSummaryItems.UniqueId
                      | MessageSummaryItems.Envelope
                      | MessageSummaryItems.Flags
                      | MessageSummaryItems.PreviewText
                      | MessageSummaryItems.BodyStructure;   // whether it has attachments (#931)

            var summaries = await folder.FetchAsync(uids, items, _mailingListHeaders, ct);
            var result    = summaries
                .OrderByDescending(s => s.Envelope?.Date ?? DateTimeOffset.MinValue)
                .Select(s => SummaryToModel(s, accountId, folderName))
                .ToList();

            LogService.Log($"  Returning {result.Count} summaries since {since:yyyy-MM-dd}");
            return result;
        }
        finally { await folder.CloseAsync(false, ct); }
    }

    /// <summary>
    /// Server search (#717, phase 3). Gmail searches its whole mailbox in one request with its own syntax
    /// (X-GM-RAW, against All Mail); any other server is asked one folder at a time with SEARCH. Each folder
    /// contributes at most <paramref name="maxResults"/> of its newest matches, and the whole is cut to that.
    /// A folder that has gone or refuses the search is skipped; losing the connection is not.
    /// </summary>
    public async Task<List<MailMessageSummary>> SearchServerAsync(
        Guid accountId, MessageSearchQuery query, IReadOnlyList<string> folderNames, int maxResults, CancellationToken ct = default)
    {
        if (maxResults <= 0) return [];
        using var lease = await RentClientAsync(accountId, ImapLeasePriority.Foreground, ct);
        var client = lease.Client;
        var items = MessageSummaryItems.UniqueId
                  | MessageSummaryItems.Envelope
                  | MessageSummaryItems.Flags
                  | MessageSummaryItems.PreviewText
                  | MessageSummaryItems.BodyStructure;   // whether it has attachments (#931)

        // Gmail searches the whole mailbox in one request — but All Mail is one folder as far as the result
        // is concerned, so a search that names a folder has to go folder by folder like any other server.
        if (query.Folders.Count == 0
            && client.Capabilities.Contains(ImapCapability.GMailExt1)
            && Helpers.ServerSearchQuery.ToGmailRaw(query) is { } raw)
        {
            IMailFolder? allMail = null;
            try { allMail = client.GetFolder(SpecialFolder.All); }
            catch (NotSupportedException) { /* no special-use folders: fall back to per-folder SEARCH */ }
            if (allMail != null)
            {
                var gmail = new List<MailMessageSummary>();
                await allMail.OpenAsync(FolderAccess.ReadOnly, ct);
                try
                {
                    var uids = await allMail.SearchAsync(SearchQuery.GMailRawSearch(raw), ct);
                    if (uids.Count > 0)
                    {
                        var newest = uids.OrderByDescending(u => u.Id).Take(maxResults).ToList();
                        var summaries = await allMail.FetchAsync(newest, items, _mailingListHeaders, ct);
                        gmail.AddRange(summaries.Select(s => SummaryToModel(s, accountId, allMail.FullName)));
                    }
                }
                finally { await allMail.CloseAsync(false, ct); }
                LogService.Log($"SearchServer (Gmail): {gmail.Count} found");
                return [.. gmail.OrderByDescending(m => m.Date).Take(maxResults)];
            }
        }

        var criteria = Helpers.ServerSearchQuery.ToImap(query);
        if (criteria == null) return [];

        // Two passes over the matches: first every folder's hits with their dates alone, which is a cheap
        // fetch, then the envelopes and previews of only the newest maxResults of the whole account. Asking
        // for the expensive fields per folder would fetch a hundred folders' worth to keep two hundred.
        var hits = new List<(IMailFolder Folder, UniqueId Uid, DateTimeOffset Date)>();
        foreach (var name in folderNames)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var folder = await client.GetFolderAsync(name, ct);
                await folder.OpenAsync(FolderAccess.ReadOnly, ct);
                try
                {
                    var uids = await folder.SearchAsync(criteria, ct);
                    if (uids.Count == 0) continue;
                    var newest = uids.OrderByDescending(u => u.Id).Take(maxResults).ToList();
                    var dates = await folder.FetchAsync(newest, MessageSummaryItems.UniqueId | MessageSummaryItems.InternalDate, ct);
                    foreach (var d in dates)
                        hits.Add((folder, d.UniqueId, d.InternalDate ?? DateTimeOffset.MinValue));
                }
                finally { await folder.CloseAsync(false, ct); }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) when (ex is FolderNotFoundException or ImapCommandException or FolderNotOpenException)
            {
                LogService.Log($"SearchServer: skipped folder {name}", ex);
            }
        }

        var results = new List<MailMessageSummary>();
        foreach (var group in hits.OrderByDescending(h => h.Date).Take(maxResults).GroupBy(h => h.Folder))
        {
            ct.ThrowIfCancellationRequested();
            var folder = group.Key;
            try
            {
                await folder.OpenAsync(FolderAccess.ReadOnly, ct);
                try
                {
                    var summaries = await folder.FetchAsync([.. group.Select(h => h.Uid)], items, _mailingListHeaders, ct);
                    results.AddRange(summaries.Select(s => SummaryToModel(s, accountId, folder.FullName)));
                }
                finally { await folder.CloseAsync(false, ct); }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) when (ex is FolderNotFoundException or ImapCommandException or FolderNotOpenException)
            {
                LogService.Log($"SearchServer: could not read matches in {folder.FullName}", ex);
            }
        }
        LogService.Log($"SearchServer: {results.Count} of {hits.Count} matches read, from {folderNames.Count} folders");
        return [.. results.OrderByDescending(m => m.Date)];
    }

    public async Task<List<MailMessageSummary>> GetMessagesSinceAsync(
        Guid accountId, string folderName, string sinceMessageId, int initialCount, CancellationToken ct = default)
    {
        using var lease = await RentClientAsync(accountId, ImapLeasePriority.Background, ct);
        var client = lease.Client;
        var folder = await client.GetFolderAsync(folderName, ct);
        await folder.OpenAsync(FolderAccess.ReadOnly, ct);
        try
        {
            var items = MessageSummaryItems.UniqueId
                      | MessageSummaryItems.Envelope
                      | MessageSummaryItems.Flags
                      | MessageSummaryItems.PreviewText    // free if server supports PREVIEW
                      | MessageSummaryItems.BodyStructure; // whether it has attachments (#931)

            IList<IMessageSummary> summaries;
            if (sinceMessageId == "0")
            {
                if (folder.Count == 0) return new List<MailMessageSummary>();
                var count = initialCount > 0 ? initialCount : folder.Count;
                var startIndex = Math.Max(0, folder.Count - count);
                summaries = await folder.FetchAsync(startIndex, -1, items, _mailingListHeaders, ct);
            }
            else
            {
                var sinceUid = uint.Parse(sinceMessageId, CultureInfo.InvariantCulture);
                var range = new UniqueIdRange(new UniqueId(sinceUid + 1), UniqueId.MaxValue);
                summaries = await folder.FetchAsync((IList<UniqueId>)range, items, _mailingListHeaders, ct);
            }

            return summaries.Select(s => SummaryToModel(s, accountId, folderName)).ToList();
        }
        finally { await folder.CloseAsync(false, ct); }
    }

    // ── Message detail ───────────────────────────────────────────────────────────

    public Task<MailMessageDetail> GetMessageDetailAsync(
        Guid accountId, string folderName, string messageId, CancellationToken ct = default) =>
        GetMessageDetailCoreAsync(accountId, folderName, messageId, markRead: true, ImapLeasePriority.Foreground, ct);

    public Task<MailMessageDetail> PrefetchMessageDetailAsync(
        Guid accountId, string folderName, string messageId, CancellationToken ct = default) =>
        GetMessageDetailCoreAsync(accountId, folderName, messageId, markRead: false, ImapLeasePriority.Background, ct);

    private async Task<MailMessageDetail> GetMessageDetailCoreAsync(
        Guid accountId, string folderName, string messageId,
        bool markRead, ImapLeasePriority priority, CancellationToken ct)
    {
        using var lease = await RentClientAsync(accountId, priority, ct);
        var client = lease.Client;
        var folder = await client.GetFolderAsync(folderName, ct);
        var access = markRead ? FolderAccess.ReadWrite : FolderAccess.ReadOnly;
        await folder.OpenAsync(access, ct);

        try
        {
            var mailKitUid = ToUid(messageId);
            var summaries  = await folder.FetchAsync(
                new[] { mailKitUid },
                MessageSummaryItems.UniqueId
                | MessageSummaryItems.Envelope
                | MessageSummaryItems.Flags
                | MessageSummaryItems.BodyStructure,
                ComposeModeHeaders,
                ct);

            var s = summaries.FirstOrDefault()
                ?? throw new InvalidOperationException($"Message UID {messageId} not found.");

            string plainText = string.Empty;
            string htmlText  = string.Empty;

            if (s.HtmlBody != null)
            {
                try
                {
                    var bodyPart = await folder.GetBodyPartAsync(mailKitUid, s.HtmlBody, ct);
                    if (bodyPart is TextPart tp) htmlText = MimeText.Read(tp);
                }
                catch (Exception ex)
                {
                    LogService.Log($"ImapMailService: failed to fetch HTML body for UID {messageId} in {folderName}: {ex.Message}");
                }
            }

            if (s.TextBody != null)
            {
                try
                {
                    var bodyPart = await folder.GetBodyPartAsync(mailKitUid, s.TextBody, ct);
                    if (bodyPart is TextPart tp) plainText = MimeText.Read(tp);
                }
                catch (Exception ex)
                {
                    LogService.Log($"ImapMailService: failed to fetch plain-text body for UID {messageId} in {folderName}: {ex.Message}");
                }
            }

            if (markRead)
                await folder.AddFlagsAsync(mailKitUid, MessageFlags.Seen, true, ct);

            var attachments = ExtractAttachments(s.Body);

            // Detect text/calendar MIME parts (ICS calendar invites). Only the fetch is done
            // here; parsing and field assignment live in PopulateCalendar so the invariant
            // "CalendarInvite set => CalendarIcs set" is enforced (and testable) in one place.
            string? rawCalendarIcs = null;
            var calendarPart = FindCalendarPart(s.Body);

            if (calendarPart != null)
            {
                try
                {
                    var decoded = await folder.GetBodyPartAsync(mailKitUid, calendarPart, ct);
                    if (decoded is TextPart tp)
                        rawCalendarIcs = tp.Text;
                }
                catch (Exception ex)
                {
                    LogService.Log($"ImapMailService: failed to fetch calendar part for UID {messageId}: {ex.Message}");
                }
            }

            var detail = new MailMessageDetail
            {
                MessageId     = messageId,
                AccountId     = accountId,
                FolderName    = folderName,
                From          = AddressListFormat.Full(s.Envelope?.From),
                To            = AddressListFormat.Full(s.Envelope?.To),
                Cc            = AddressListFormat.Full(s.Envelope?.Cc),
                Bcc           = AddressListFormat.Full(s.Envelope?.Bcc),
                ReplyTo       = AddressListFormat.Full(s.Envelope?.ReplyTo),
                Subject       = s.Envelope?.Subject ?? MailSubject.Placeholder,
                Date          = s.Envelope?.Date ?? DateTimeOffset.MinValue,
                IsRead        = markRead || (s.Flags & MessageFlags.Seen) != 0,
                InternetMessageId = s.Envelope?.MessageId ?? string.Empty,
                PlainTextBody = plainText,
                HtmlBody      = htmlText,
                Attachments   = attachments,
                InlineImages  = ExtractInlineImages(s.Body),
                DraftComposeMode = ParseComposeMode(s.Headers?["X-QuickMail-Compose-Mode"]),
            };

            PopulateCalendar(detail, rawCalendarIcs);
            return detail;
        }
        finally { await folder.CloseAsync(false, ct); }
    }

    /// <summary>
    /// Populates <see cref="MailMessageDetail.CalendarIcs"/> and
    /// <see cref="MailMessageDetail.CalendarInvite"/> from a raw <c>text/calendar</c> body.
    /// Invariant: <c>CalendarInvite</c> is never set without <c>CalendarIcs</c>. CalendarInvite
    /// lives only in memory; CalendarIcs is the column the local store caches. Persisting the
    /// parse result without the raw text means a freshly fetched invite shows its Accept/Decline
    /// card, but the moment the row is cached — which prefetch does almost immediately — the
    /// stored calendar_ics is empty, so every later cache-served open reconstructs a null invite
    /// and the card silently vanishes (the root cause of #297, really a prefetch-vs-open race).
    /// </summary>
    internal static void PopulateCalendar(MailMessageDetail detail, string? rawIcs)
    {
        if (string.IsNullOrWhiteSpace(rawIcs))
            return;

        detail.CalendarIcs = rawIcs;
        try
        {
            detail.CalendarInvite = IcsModel.Parse(rawIcs);
        }
        catch (Exception ex)
        {
            // Raw ICS stays cached even when parsing fails, so a later fix to the parser
            // retroactively revives the invite card for already-cached rows.
            LogService.Log($"ImapMailService: failed to parse calendar part for UID {detail.MessageId}: {ex.Message}");
        }
    }

    // ── Mutations ────────────────────────────────────────────────────────────────

    public Task MarkReadAsync(Guid accountId, string folderName, string messageId, CancellationToken ct = default)
        => SetSeenBatchAsync(accountId, folderName, [messageId], seen: true, ct);

    public Task MarkReadBatchAsync(Guid accountId, string folderName, IList<string> messageIds, CancellationToken ct = default)
        => SetSeenBatchAsync(accountId, folderName, messageIds, seen: true, ct);

    public Task MarkUnreadBatchAsync(Guid accountId, string folderName, IList<string> messageIds, CancellationToken ct = default)
        => SetSeenBatchAsync(accountId, folderName, messageIds, seen: false, ct);

    private async Task SetSeenBatchAsync(Guid accountId, string folderName, IList<string> messageIds, bool seen, CancellationToken ct)
    {
        if (messageIds.Count == 0) return;
        var uids = messageIds.Select(ToUid).ToList();
        // Retry once on a fresh connection if the pooled one was silently dropped (#311): the mark has
        // already been reported as done. Setting or clearing a flag twice does no harm.
        await ExecuteWithReconnectAsync(accountId, ImapLeasePriority.Foreground, async (client, token) =>
        {
            var folder = await client.GetFolderAsync(folderName, token);
            await folder.OpenAsync(FolderAccess.ReadWrite, token);
            try
            {
                if (seen) await folder.AddFlagsAsync(uids, MessageFlags.Seen, true, token);
                else      await folder.RemoveFlagsAsync(uids, MessageFlags.Seen, true, token);
            }
            finally { await folder.CloseAsync(false, token); }
        }, ct);
    }

    public async Task SetMessageFlaggedAsync(Guid accountId, string folderName, string messageId, bool flagged, CancellationToken ct = default)
    {
        using var lease = await RentClientAsync(accountId, ImapLeasePriority.Foreground, ct);
        var client = lease.Client;
        var folder = await client.GetFolderAsync(folderName, ct);
        await folder.OpenAsync(FolderAccess.ReadWrite, ct);
        try
        {
            var uid = ToUid(messageId);
            if (flagged)
                await folder.AddFlagsAsync(uid, MessageFlags.Flagged, true, ct);
            else
                await folder.RemoveFlagsAsync(uid, MessageFlags.Flagged, true, ct);
        }
        finally { await folder.CloseAsync(false, ct); }
    }

    /// <summary>
    /// Moves the messages to the account's Trash. Throws <see cref="TrashFolderNotFoundException"/>,
    /// having changed nothing, when the account has no Trash folder (#999). It used to set \Deleted
    /// instead and close the folder without expunging, so the messages stayed on the server while
    /// the caller, told it had worked, removed them from the list and the cache. Whether to delete
    /// them for good instead is the user's decision, so it is left to the caller to ask.
    /// </summary>
    public Task MoveToTrashBatchAsync(Guid accountId, string folderName, IList<string> messageIds, CancellationToken ct = default) =>
        // Retry once on a fresh connection if the pooled one was silently dropped (issue #311).
        ExecuteWithReconnectAsync(accountId, ImapLeasePriority.Foreground, async (client, token) =>
        {
            // Looked up before the source folder is opened, so a missing Trash leaves nothing open.
            var trash = await FindSpecialFolderAsync(client, token, SpecialFolder.Trash);
            if (trash == null)
            {
                LogService.Log($"MoveToTrash: no Trash folder found for account {accountId}; nothing moved");
                throw new TrashFolderNotFoundException();
            }

            var folder = await client.GetFolderAsync(folderName, token);
            await folder.OpenAsync(FolderAccess.ReadWrite, token);
            try
            {
                await folder.MoveToAsync(messageIds.Select(ToUid).ToList(), trash, token);
            }
            catch (Exception ex) when (IsFolderRefusal(ex))
            {
                ForgetListedSpecialFolders(client);
                throw;
            }
            finally { await folder.CloseAsync(false, token); }
        }, ct);

    public async Task MoveToTrashAsync(Guid accountId, string folderName, string messageId, CancellationToken ct = default)
    {
        using var lease = await RentClientAsync(accountId, ImapLeasePriority.Foreground, ct);
        var client = lease.Client;
        var folder = await client.GetFolderAsync(folderName, ct);
        await folder.OpenAsync(FolderAccess.ReadWrite, ct);
        try
        {
            var trash = await FindSpecialFolderAsync(client, ct, SpecialFolder.Trash);
            var mailKitUid = ToUid(messageId);
            if (trash != null) await folder.MoveToAsync(mailKitUid, trash, ct);
            else               await folder.AddFlagsAsync(mailKitUid, MessageFlags.Deleted, true, ct);
        }
        catch (Exception ex) when (IsFolderRefusal(ex))
        {
            ForgetListedSpecialFolders(client);
            throw;
        }
        finally { await folder.CloseAsync(false, ct); }
    }

    // ── Drafts ───────────────────────────────────────────────────────────────────

    public async Task<string?> FindDraftsFolderNameAsync(Guid accountId, CancellationToken ct = default)
    {
        using var lease = await RentClientAsync(accountId, ImapLeasePriority.Foreground, ct);
        var client = lease.Client;
        var drafts = await FindSpecialFolderAsync(client, ct, SpecialFolder.Drafts);
        return drafts?.FullName;
    }

    public async Task<TrashLookup> FindTrashFolderAsync(Guid accountId, CancellationToken ct = default)
    {
        using var lease = await RentClientAsync(accountId, ImapLeasePriority.Foreground, ct);
        var client = lease.Client;
        // Afresh, as Empty Trash and Delete Folder look it up: this answers for one of them.
        ForgetListedSpecialFolders(client);
        return (await LookUpTrashAsync(client, ct)).Lookup;
    }

    /// <summary>
    /// One lease and one folder list for both (#1325): the Empty Trash question used to look the
    /// Trash up and count it on two connections at once, listing the folders on each.
    /// </summary>
    public async Task<(TrashLookup Lookup, int? Count)> FindTrashFolderAndCountAsync(Guid accountId, CancellationToken ct = default)
    {
        // Foreground: the question waits on this, and a background lease waits behind sync.
        using var lease = await RentClientAsync(accountId, ImapLeasePriority.Foreground, ct);
        var client = lease.Client;
        ForgetListedSpecialFolders(client);
        var (lookup, trash) = await LookUpTrashAsync(client, ct);
        if (trash == null) return (lookup, null);
        try
        {
            return (lookup, await CountAllAsync(trash, ct));
        }
        catch (Exception ex)
        {
            // The lookup still names the folder; the question falls back to the cached count.
            LogService.Debug($"Trash count failed for {accountId}: {ex.Message}");
            return (lookup, null);
        }
    }

    // The account's Trash, as FindTrashFolderAsync reports it, with the folder itself for a count.
    private static async Task<(TrashLookup Lookup, IMailFolder? Folder)> LookUpTrashAsync(ImapClient client, CancellationToken ct)
    {
        var (trash, known, byName) = await FindSpecialFolderOrSayAsync(client, ct, SpecialFolder.Trash);
        if (trash == null)
            return (known ? TrashLookup.None : TrashLookup.Unknown, null);
        var nsPath = client.PersonalNamespaces.Count > 0 ? client.PersonalNamespaces[0].Path : string.Empty;
        // A folder the server itself marks as Trash is the account's own, wherever it sits: Gmail's
        // is "[Gmail]/Trash", and naming that path in a question only confuses. Only a Trash found by
        // its name inside another folder, such as "Clients/Trash", is worth naming.
        return (TrashLookup.Found(new TrashFolderInfo(trash.FullName,
            byName && IsNestedFolder(trash.FullName, trash.DirectorySeparator, nsPath))), trash);
    }

    private static async Task<int> CountAllAsync(IMailFolder folder, CancellationToken ct)
    {
        await folder.OpenAsync(FolderAccess.ReadOnly, ct);
        try
        {
            return (await folder.SearchAsync(SearchQuery.All, ct)).Count;
        }
        finally
        {
            await folder.CloseAsync(false, ct);
        }
    }

    /// <summary>
    /// Whether a folder sits inside another one, below the account's top level. The namespace is
    /// not a folder of the user's: on a server that keeps everything inside INBOX, "INBOX.Trash" is
    /// at the top level. MailKit gives the namespace path without its trailing separator ("INBOX"
    /// for a server that announces "INBOX."); either form is accepted, and the prefix is stripped
    /// only up to a separator, so "INBOXes/Trash" is not taken for "INBOX" + "es/Trash".
    /// </summary>
    internal static bool IsNestedFolder(string fullName, char separator, string namespacePath)
    {
        if (separator == '\0') return false;
        var root = namespacePath.TrimEnd(separator);
        var relative = root.Length > 0 && fullName.StartsWith(root + separator, StringComparison.Ordinal)
            ? fullName[(root.Length + 1)..]
            : fullName;
        return relative.Contains(separator);
    }

    public async Task<string> AppendDraftAsync(
        Guid accountId, ComposeModel draft, string? replaceMessageId, CancellationToken ct = default)
    {
        using var lease = await RentClientAsync(accountId, ImapLeasePriority.Foreground, ct);
        var client  = lease.Client;
        var account = _accounts[accountId];

        var draftsFolder = await FindSpecialFolderAsync(client, ct, SpecialFolder.Drafts)
            ?? throw new InvalidOperationException("No Drafts folder found for this account.");

        var msg = MimeMessageBuilder.Build(draft, account);

        // Append the new copy FIRST and only then remove the old one (#780). The other order left
        // the server with no draft at all when the append failed after the expunge — a dropped
        // connection mid-save lost every edit since the last good one. Now a failure between the
        // two leaves at worst a duplicate draft, the same guarantee GraphMailService gives.
        try { await draftsFolder.OpenAsync(FolderAccess.ReadWrite, ct); }
        catch (Exception ex) when (IsFolderRefusal(ex))
        {
            ForgetListedSpecialFolders(client);
            throw;
        }
        UniqueId? newUid;
        try
        {
            newUid = await draftsFolder.AppendAsync(msg, MessageFlags.Draft, ct);
        }
        catch (Exception ex)
        {
            if (IsFolderRefusal(ex)) ForgetListedSpecialFolders(client);
            try { await CloseDraftsBoundedAsync(draftsFolder); } catch { }
            throw;
        }
        LogService.Log($"AppendDraft: saved draft to {draftsFolder.FullName} UID={newUid?.Id}");

        // From here the new draft is on the server, so nothing may make this call fail: a throw
        // would lose the new UID, tell the user the save failed when it did not, and leave the
        // copy behind as a permanent duplicate. Cancellation included — the timeout firing during
        // cleanup does not undo the append.
        if (!string.IsNullOrEmpty(replaceMessageId))
        {
            try
            {
                var oldUid = ToUid(replaceMessageId);
                // A recreated Drafts folder can hand out the old number again; never delete the
                // draft just saved.
                if (newUid?.Id != oldUid.Id)
                {
                    await draftsFolder.AddFlagsAsync(oldUid, MessageFlags.Deleted, true, ct);
                    // UID EXPUNGE where offered, so only the superseded draft goes — not anything
                    // else in Drafts that some other client marked deleted.
                    if (client.Capabilities.Contains(ImapCapability.UidPlus))
                        await draftsFolder.ExpungeAsync(new[] { oldUid }, ct);
                    else
                        await draftsFolder.ExpungeAsync(ct);
                }
            }
            catch (Exception ex)
            {
                LogService.Log($"AppendDraft: removing superseded draft UID={replaceMessageId} failed", ex);
            }
        }

        try { await CloseDraftsBoundedAsync(draftsFolder); }
        catch (Exception ex) { LogService.Log("AppendDraft: closing Drafts after the save failed", ex); }

        // Empty (not "0") signals "server didn't echo a UID" so the next save appends a new
        // draft instead of issuing a delete against the invalid UID 0.
        return newUid?.Id is uint id ? id.ToString(CultureInfo.InvariantCulture) : string.Empty;
    }

    /// <summary>
    /// Closes Drafts after a draft save without the caller's token — the timeout firing must not
    /// undo a save that already happened — but not without any limit either. CLOSE on a connection
    /// that died after the append was the one wait in a draft save that QuickMail did not bound
    /// itself: it was left to MailKit's socket timeout, holding the lease (and, before #781, the
    /// compose window's auto-save) for as long as that took.
    /// </summary>
    private static async Task CloseDraftsBoundedAsync(IMailFolder draftsFolder)
    {
        using var closeCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await draftsFolder.CloseAsync(false, closeCts.Token);
    }

    /// <summary>
    /// How long to wait before each look in Sent for a copy the server filed itself (#811). Gmail,
    /// iCloud and Outlook.com file what they relay, not always by the time the send returns, so a
    /// first look that finds nothing is repeated before QuickMail adds its own. Settable for tests.
    /// </summary>
    internal TimeSpan[] SentCopyChecks { get; set; } =
        [TimeSpan.Zero, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(3)];

    /// <summary>Test hook: raised after a look in Sent that found no copy, with the look's index.</summary>
    internal event Action<int>? SentCopyLookMissed;

    /// <summary>
    /// Files <paramref name="sent"/> in the account's Sent folder, unless the server has already
    /// filed its own copy (#811). That copy is recognised by <see cref="ComposeModel.OutgoingMessageId"/>,
    /// which the send stamped, so a compose that never went through <see cref="SmtpService"/> is
    /// filed without looking.
    /// </summary>
    public async Task AppendToSentAsync(
        Guid accountId, ComposeModel sent, CancellationToken ct = default)
    {
        var account = _accounts[accountId];
        // Built once, and the id looked for is the one actually written: MimeKit may normalise
        // what it was given.
        var msg = MimeMessageBuilder.Build(sent, account);
        var messageId = string.IsNullOrEmpty(sent.OutgoingMessageId) ? null : msg.MessageId;

        TimeSpan[] checks = messageId == null || SentCopyChecks.Length == 0 ? [TimeSpan.Zero] : SentCopyChecks;
        for (int i = 0; i < checks.Length; i++)
        {
            if (checks[i] > TimeSpan.Zero)
                await Task.Delay(checks[i], ct);

            // A lease per look, so other work on this account is not held up while we wait.
            using var lease = await RentClientAsync(accountId, ImapLeasePriority.Foreground, ct);
            var client = lease.Client;

            var sentFolder = await FindSpecialFolderAsync(client, ct, SpecialFolder.Sent);
            if (sentFolder == null)
            {
                LogService.Log($"AppendToSent: no Sent folder found for account {accountId}");
                return;
            }

            if (messageId != null && await SentHoldsMessageAsync(sentFolder, messageId, ct))
            {
                LogService.Log($"AppendToSent: {sentFolder.FullName} already has the server's copy; not adding another");
                return;
            }
            if (i < checks.Length - 1)
            {
                SentCopyLookMissed?.Invoke(i);
                continue;
            }

            // APPEND does not need the folder selected.
            UniqueId? uid;
            try { uid = await sentFolder.AppendAsync(msg, MessageFlags.Seen, ct); }
            catch (Exception ex) when (IsFolderRefusal(ex))
            {
                ForgetListedSpecialFolders(client);
                throw;
            }
            LogService.Log($"AppendToSent: appended to {sentFolder.FullName} UID={uid?.Id}");
        }
    }

    /// <summary>
    /// Whether <paramref name="sentFolder"/> already holds the message with this Message-ID. The
    /// search only narrows the field: some servers ignore a HEADER condition and return everything,
    /// so each hit's own Message-ID is compared. A search the server refuses counts as "no": a
    /// second copy beats losing the only one.
    /// </summary>
    private static async Task<bool> SentHoldsMessageAsync(
        IMailFolder sentFolder, string messageId, CancellationToken ct)
    {
        await sentFolder.OpenAsync(FolderAccess.ReadOnly, ct);
        try
        {
            var found = await sentFolder.SearchAsync(SearchQuery.HeaderContains("Message-ID", messageId), ct);
            if (found.Count == 0) return false;

            // Newest last; a filed copy is among the most recent, which bounds the fetch.
            var recent = found.Skip(Math.Max(0, found.Count - 50)).ToList();
            var summaries = await sentFolder.FetchAsync(recent, MessageSummaryItems.Envelope, ct);
            return SentCopyMatches(summaries.Select(s => s.Envelope?.MessageId), messageId);
        }
        catch (Exception ex) when (ex is ImapCommandException or NotSupportedException)
        {
            LogService.Log("AppendToSent: searching Sent for the server's copy failed; appending anyway", ex);
            return false;
        }
        finally
        {
            try { await sentFolder.CloseAsync(false, CancellationToken.None); }
            catch (Exception ex) { LogService.Log("AppendToSent: closing Sent after the look failed", ex); }
        }
    }

    /// <summary>Whether any of <paramref name="foundIds"/> is <paramref name="messageId"/>, brackets and case aside.</summary>
    internal static bool SentCopyMatches(IEnumerable<string?> foundIds, string messageId)
    {
        var wanted = MessageDeduplicator.Normalize(messageId);
        return wanted.Length > 0 && foundIds.Any(id => MessageDeduplicator.Normalize(id) == wanted);
    }

    // ── Copy / Move messages ─────────────────────────────────────────────────────

    public async Task CopyMessagesAsync(Guid accountId, string folderName, IList<string> messageIds, string destinationFolder, CancellationToken ct = default)
    {
        using var lease = await RentClientAsync(accountId, ImapLeasePriority.Foreground, ct);
        var client = lease.Client;
        var folder = await client.GetFolderAsync(folderName, ct);
        var dest   = await client.GetFolderAsync(destinationFolder, ct);
        await folder.OpenAsync(FolderAccess.ReadOnly, ct);
        try   { await folder.CopyToAsync(messageIds.Select(ToUid).ToList(), dest, ct); }
        finally { await folder.CloseAsync(false, ct); }
    }

    public bool CanAppendMessages(Guid accountId) => true;

    /// <summary>
    /// APPEND, the standard IMAP way to put a message into a folder (#929). Keeps the read and flagged
    /// state, and the arrival time as the folder's internal date, so the message sorts where it did.
    /// APPEND does not need the folder selected.
    /// </summary>
    public async Task AppendMessageAsync(Guid accountId, string folderName, Stream original, bool isRead, bool isFlagged,
                                         DateTimeOffset received, CancellationToken ct = default)
    {
        var message = await MimeMessage.LoadAsync(original, ct);
        var flags = (isRead ? MessageFlags.Seen : MessageFlags.None) | (isFlagged ? MessageFlags.Flagged : MessageFlags.None);

        using var lease = await RentClientAsync(accountId, ImapLeasePriority.Foreground, ct);
        var dest = await lease.Client.GetFolderAsync(folderName, ct);
        var request = new AppendRequest(message, flags);
        if (received != default) request.InternalDate = received;
        await dest.AppendAsync(request, ct);
    }
    public async Task MoveMessagesAsync(Guid accountId, string folderName, IList<string> messageIds, string destinationFolder, CancellationToken ct = default)
    {
        using var lease = await RentClientAsync(accountId, ImapLeasePriority.Foreground, ct);
        var client = lease.Client;
        var folder = await client.GetFolderAsync(folderName, ct);
        var dest   = await client.GetFolderAsync(destinationFolder, ct);
        await folder.OpenAsync(FolderAccess.ReadWrite, ct);
        try   { await folder.MoveToAsync(messageIds.Select(ToUid).ToList(), dest, ct); }
        finally { await folder.CloseAsync(false, ct); }
    }

    // ── Folder CRUD ──────────────────────────────────────────────────────────────

    public async Task CreateFolderAsync(Guid accountId, string? parentFolderName, string name, CancellationToken ct = default)
    {
        using var lease = await RentClientAsync(accountId, ImapLeasePriority.Foreground, ct);
        var client = lease.Client;
        IMailFolder parent = string.IsNullOrEmpty(parentFolderName)
            ? client.GetFolder(client.PersonalNamespaces[0])
            : await client.GetFolderAsync(parentFolderName, ct);
        var created = await parent.CreateAsync(name, true, ct);
        ForgetListedSpecialFolders();
        await SubscribeAsync(created, ct);
    }

    // ── Subscriptions (#943) ─────────────────────────────────────────────────────
    //
    // Outlook, Thunderbird, phones and webmail show only the folders an account is SUBSCRIBEd to.
    // QuickMail lists every folder itself, so a folder it made without subscribing looked fine here
    // and was missing everywhere else. Each step is best effort: a server that does not do
    // subscriptions still creates, renames and deletes, and a subscription that fails is logged rather
    // than undoing the change the user asked for.

    private static async Task SubscribeAsync(IMailFolder? folder, CancellationToken ct)
    {
        if (folder == null) return;
        try { await folder.SubscribeAsync(ct); }
        catch (Exception ex) when (ex is ImapCommandException or NotSupportedException)
        {
            LogService.Log($"IMAP: could not subscribe to {folder.FullName}: {ex.Message}");
        }
    }

    private static async Task UnsubscribeAsync(IMailFolder folder, CancellationToken ct)
    {
        try { await folder.UnsubscribeAsync(ct); }
        catch (Exception ex) when (ex is ImapCommandException or NotSupportedException)
        {
            LogService.Log($"IMAP: could not unsubscribe from {folder.FullName}: {ex.Message}");
        }
    }

    /// <summary>A folder and every folder beneath it, parents first.</summary>
    private static async Task<List<IMailFolder>> WithDescendantsAsync(IMailFolder folder, CancellationToken ct)
    {
        var all = new List<IMailFolder> { folder };
        foreach (var sub in await folder.GetSubfoldersAsync(false, ct))
            all.AddRange(await WithDescendantsAsync(sub, ct));
        return all;
    }

    public Task DeleteFolderAsync(Guid accountId, string folderName, CancellationToken ct = default)
        => DeleteFolderAsync(accountId, folderName, deleteMailIfNoTrash: false, ct);

    internal const string InboxCannotBeDeleted = "This is the account's Inbox, so it can't be deleted.";
    internal const string StandardFolderCannotBeDeleted = "This is one of the account's standard folders, so it can't be deleted.";
    internal const string StandardFolderCannotBeRenamed = "This is one of the account's standard folders, so it can't be renamed.";

    public async Task DeleteFolderAsync(Guid accountId, string folderName, bool deleteMailIfNoTrash, CancellationToken ct = default)
    {
        // The server refuses to delete INBOX, but only once every message in it has been moved to
        // Trash below. Refused here first, before anything is moved.
        if (string.Equals(folderName, "INBOX", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(InboxCannotBeDeleted);

        using var lease = await RentClientAsync(accountId, ImapLeasePriority.Foreground, ct);
        var client = lease.Client;
        var folder = await client.GetFolderAsync(folderName, ct);
        // The same folder by what the server says it is, whatever it was asked for by.
        if ((folder.Attributes & FolderAttributes.Inbox) != 0 ||
            string.Equals(folder.FullName, "INBOX", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(InboxCannotBeDeleted);

        // A folder the server tags for a use, which Delete Folder refuses before asking (#1281).
        // Refused here too, before any mail is moved: Gmail's All Mail would otherwise send every
        // message to Trash. MailKit has the tags from its login LIST of every folder on a
        // SPECIAL-USE server, and from the LIST of this one folder otherwise. Trash is left to the
        // lookup below, which says so in its own words.
        var tagged = KindFromAttributes(folder.Attributes);
        if (tagged is not SpecialFolderKind.None and not SpecialFolderKind.Trash)
            throw new InvalidOperationException(StandardFolderCannotBeDeleted);

        // Its mail goes to Trash, so Trash itself cannot be deleted this way: its mail would be
        // moved into itself and then deleted with it (#1211). Looked up afresh, as Empty Trash does,
        // since what is decided here cannot be undone.
        ForgetListedSpecialFolders(client);
        var (trash, known, _) = await FindSpecialFolderOrSayAsync(client, ct, SpecialFolder.Trash);
        if (trash != null && string.Equals(trash.FullName, folder.FullName, StringComparison.Ordinal))
            throw new InvalidOperationException("This is the account's Trash folder, so it can't be deleted.");
        // No Trash means the folder's mail is deleted for good below. That must come from a folder
        // list that was read and had no Trash, never from one the server would not give.
        if (trash == null && !known)
            throw new InvalidOperationException("Couldn't check this account for a Trash folder, so the folder wasn't deleted.");

        // The rest of the account's own standard folders, by the rule the folder tree marks them by
        // (OwnStandardFolders): a second tagged Trash, and on a server that tags nothing, the folder
        // the account uses as Sent, Drafts, Junk or Archive by its name. A folder that only shares
        // the name is the user's, and is deleted like any other. The list is the one the Trash lookup
        // just read, if it needed one; a list the server refuses stops the delete.
        var listed = await ListFoldersForSpecialUseAsync(client, ct)
            ?? throw new InvalidOperationException("Couldn't check this account's folders, so the folder wasn't deleted.");
        if (OwnStandardFolders(client, listed).Contains(folder.FullName))
            throw new InvalidOperationException(StandardFolderCannotBeDeleted);

        // Move all messages to Trash first. With no Trash they are deleted with the folder, but only
        // when the caller says the user agreed to that (#1263): the question was asked from a lookup
        // of its own, and this one can find what that one could not.
        await folder.OpenAsync(FolderAccess.ReadWrite, ct);
        try
        {
            var uids = await folder.SearchAsync(SearchQuery.All, ct);
            if (uids.Count > 0)
            {
                if (trash != null) await folder.MoveToAsync(uids, trash, ct);
                else if (deleteMailIfNoTrash) await folder.AddFlagsAsync(uids, MessageFlags.Deleted, true, ct);
                else throw new TrashFolderNotFoundException("This account has no Trash folder, so the folder's messages would be deleted permanently.");
            }
        }
        catch (Exception ex) when (IsFolderRefusal(ex))
        {
            ForgetListedSpecialFolders(client);
            throw;
        }
        finally { await folder.CloseAsync(false, ct); }

        await UnsubscribeAsync(folder, ct);
        try { await folder.DeleteAsync(ct); }
        finally { ForgetListedSpecialFolders(); }
    }

    public async Task<string> RenameFolderAsync(Guid accountId, string folderName, string newName, string? newParentFolderName, CancellationToken ct = default)
    {
        using var lease = await RentClientAsync(accountId, ImapLeasePriority.Foreground, ct);
        var client = lease.Client;
        var folder = await client.GetFolderAsync(folderName, ct);
        // The account's own standard folders are not renamed (#1281). The view model refuses them
        // from the folder list it has; this is the server's answer now, in case that list is out of
        // date. A list the server would not give is no reason to refuse a rename, which loses nothing.
        if ((folder.Attributes & FolderAttributes.Inbox) != 0 ||
            string.Equals(folder.FullName, "INBOX", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(StandardFolderCannotBeRenamed);
        ForgetListedSpecialFolders(client);
        if (await ListFoldersForSpecialUseAsync(client, ct) is { } listed &&
            OwnStandardFolders(client, listed).Contains(folder.FullName))
            throw new InvalidOperationException(StandardFolderCannotBeRenamed);
        // Rename Folder (#1083) renames in place: a null parent keeps the folder under the parent it
        // already has, as Microsoft 365 and POP3 do. That is the folder's own parent rather than the
        // namespace root, so a folder inside INBOX on a prefix-namespace server ("INBOX.Lists") stays
        // there. MailKit resolves the parent chain when it looks a folder up; the namespace root is
        // the fallback only for a server that answered without one.
        IMailFolder parent = string.IsNullOrEmpty(newParentFolderName)
            ? folder.ParentFolder
              ?? (client.PersonalNamespaces.Count > 0
                  ? client.GetFolder(client.PersonalNamespaces[0])
                  : throw new NotSupportedException("This mail server did not say where the folder is, so it cannot be renamed."))
            : await client.GetFolderAsync(newParentFolderName, ct);
        await RenameUnderAsync(folder, parent, newName, ct);
        // MailKit updates the folder's own FullName on a successful RENAME, so this is the server's
        // path for it now — what everything that names the folder has to be rewritten to.
        return folder.FullName;
    }

    public async Task MoveFolderAsync(Guid accountId, string folderName, string? newParentFolderName, CancellationToken ct = default)
    {
        using var lease = await RentClientAsync(accountId, ImapLeasePriority.Foreground, ct);
        var client = lease.Client;
        var folder = await client.GetFolderAsync(folderName, ct);
        var parent = string.IsNullOrEmpty(newParentFolderName)
            ? TopLevelFolder(client)
            : await client.GetFolderAsync(newParentFolderName, ct);
        // The server's own leaf name, not the display name: the display name can be a friendlier
        // label than the mailbox is called.
        await RenameUnderAsync(folder, parent, folder.Name, ct);
    }

    /// <summary>
    /// The folder a move or copy to "the top level of the account" goes into (#954): the root of the
    /// personal namespace, which is where Inbox's siblings live on almost every server. Some servers
    /// (Courier and older Cyrus) put every folder inside INBOX — a namespace of "INBOX." — and there
    /// a folder cannot go beside INBOX at all. Moving it into that namespace would land it under
    /// INBOX in the folder tree, which is not what the user chose, so it is refused in words they can
    /// act on instead.
    /// </summary>
    private static IMailFolder TopLevelFolder(ImapClient client)
    {
        if (client.PersonalNamespaces.Count == 0)
            throw new NotSupportedException(
                "This mail server did not say where its top-level folders are, so a folder cannot be moved or copied to the top level.");

        var ns = client.PersonalNamespaces[0];
        var prefix = ns.Path.TrimEnd(ns.DirectorySeparator);
        // No "choose X instead": the prefix is not always a folder the picker can open (a "Mail/"
        // namespace is only a path segment), and a direct child of INBOX is already in it.
        if (prefix.Length > 0)
            throw new NotSupportedException(
                $"This mail server keeps every folder inside {prefix}, so a folder cannot be moved or copied to the top level.");

        return client.GetFolder(ns);
    }

    /// <summary>Renames <paramref name="folder"/> to <paramref name="newName"/> under <paramref name="parent"/>, carrying its subscriptions across.</summary>
    private static async Task RenameUnderAsync(IMailFolder folder, IMailFolder parent, string newName, CancellationToken ct)
    {
        // A subscription is to a name, so it does not follow a rename: the new names are subscribed
        // and the old ones dropped, for every folder beneath it too (#943).
        // The old names are dropped before the rename, while they still exist to be named; a rename the
        // server refuses puts them back, so a failed rename changes nothing.
        var before = await WithDescendantsAsync(folder, ct);
        foreach (var old in before) await UnsubscribeAsync(old, ct);
        try
        {
            await folder.RenameAsync(parent, newName, ct);
        }
        catch
        {
            foreach (var old in before) await SubscribeAsync(old, CancellationToken.None);
            throw;
        }
        finally { ForgetListedSpecialFolders(); }
        // Best effort from here: the server has renamed the folder, so nothing after this may make the
        // rename look as if it failed (#1083) — a caller told "could not rename" would leave every rule
        // and setting on the old name while the server has the new one. A subscription that cannot be
        // made is logged, as SubscribeAsync does for a server that refuses one. Its own short timeout,
        // so the caller's token running out mid-way cannot turn a done rename into a failure either.
        try
        {
            using var subscribe = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            foreach (var renamed in await WithDescendantsAsync(folder, subscribe.Token))
                await SubscribeAsync(renamed, subscribe.Token);
        }
        catch (Exception ex)
        {
            LogService.Log($"IMAP: renamed {folder.FullName}, but could not subscribe to it afresh: {ex.Message}");
        }
    }

    public async Task CopyFolderAsync(Guid accountId, string folderName, string? destinationParentName, CancellationToken ct = default)
    {
        using var lease = await RentClientAsync(accountId, ImapLeasePriority.Foreground, ct);
        await CopyFolderCoreAsync(lease.Client, folderName, destinationParentName, ct);
    }

    private static async Task CopyFolderCoreAsync(ImapClient client, string folderName, string? destinationParentName, CancellationToken ct)
    {
        var srcFolder = await client.GetFolderAsync(folderName, ct);

        // Only the top call can be given no parent; the recursion below always names one.
        IMailFolder destParent = string.IsNullOrEmpty(destinationParentName)
            ? TopLevelFolder(client)
            : await client.GetFolderAsync(destinationParentName, ct);

        var newFolder = await destParent.CreateAsync(srcFolder.Name, true, ct)
            ?? throw new InvalidOperationException($"Failed to create destination folder '{srcFolder.Name}'.");
        await SubscribeAsync(newFolder, ct);

        await srcFolder.OpenAsync(FolderAccess.ReadOnly, ct);
        try
        {
            if (srcFolder.Count > 0)
            {
                var uids = await srcFolder.SearchAsync(SearchQuery.All, ct);
                if (uids.Count > 0)
                    await srcFolder.CopyToAsync(uids, newFolder, ct);
            }
        }
        finally { await srcFolder.CloseAsync(false, ct); }

        var subfolders = await srcFolder.GetSubfoldersAsync(false, ct);
        foreach (var sub in subfolders)
            await CopyFolderCoreAsync(client, sub.FullName, newFolder.FullName, ct);
    }

    public Task<int> EmptyTrashAsync(Guid accountId, CancellationToken ct = default) =>
        EmptyTrashAsync(accountId, askedAbout: null, ct);

    public Task<int> EmptyTrashFolderAsync(Guid accountId, string folderName, CancellationToken ct = default) =>
        EmptyTrashAsync(accountId, folderName, ct);

    private async Task<int> EmptyTrashAsync(Guid accountId, string? askedAbout, CancellationToken ct)
    {
        using var lease = await RentClientAsync(accountId, ImapLeasePriority.Foreground, ct);
        var client = lease.Client;
        // Trash only. This expunges what it finds, so it must never fall back on another folder, and
        // it lists the folders afresh rather than trust what this connection remembered: a Trash
        // renamed in webmail since then must not leave its old name pointing at another folder.
        ForgetListedSpecialFolders(client);
        var trash  = await FindSpecialFolderAsync(client, ct, SpecialFolder.Trash);

        if (trash == null)
        {
            LogService.Log($"EmptyTrash: no Trash folder found for account {accountId}");
            throw new TrashFolderNotFoundException();
        }
        if (askedAbout != null && !string.Equals(trash.FullName, askedAbout, StringComparison.Ordinal))
        {
            LogService.Log($"EmptyTrash: asked about {askedAbout}, but the Trash folder of account {accountId} is now {trash.FullName}");
            throw new TrashFolderChangedException();
        }

        await trash.OpenAsync(FolderAccess.ReadWrite, ct);
        try
        {
            var uids = await trash.SearchAsync(SearchQuery.All, ct);
            if (uids.Count == 0) return 0;
            LogService.Log($"EmptyTrash: expunging {uids.Count} messages from {trash.FullName}");
            await trash.AddFlagsAsync(uids, MessageFlags.Deleted, true, ct);
            await trash.ExpungeAsync(ct);
            return uids.Count;
        }
        finally { await trash.CloseAsync(false, ct); }
    }

    // ── UID queries ──────────────────────────────────────────────────────────────

    public async Task<IList<string>> GetFolderMessageIdsAsync(Guid accountId, string folderName, CancellationToken ct = default)
    {
        using var lease = await RentClientAsync(accountId, ImapLeasePriority.Background, ct);
        var client = lease.Client;
        var folder = await client.GetFolderAsync(folderName, ct);
        await folder.OpenAsync(FolderAccess.ReadOnly, ct);
        try
        {
            if (folder.Count == 0) return (IList<string>)Array.Empty<string>();
            var uids = await folder.SearchAsync(SearchQuery.All, ct);
            return (IList<string>)uids.Select(u => u.Id.ToString(CultureInfo.InvariantCulture)).ToList();
        }
        finally { await folder.CloseAsync(false, ct); }
    }

    // The sweep never routes an IMAP folder here: it only lists when a folder's numeric high-water mark is
    // "0", which for IMAP means an empty cache, and that case short-circuits to the initial fetch (IMAP UIDs
    // are numeric, so a populated folder always takes the incremental branch). Client rules call it once per
    // Inbox, to draw that Inbox's first arrival line (#712 — SyncService.DrawFirstLineAsync), which reads
    // only the UIDs. Two things to know: (1) FetchAsync(0, -1) pulls every message in the folder — not cheap
    // on a large folder, which is why rules ask only once; (2) INTERNALDATE is date-granular the same way
    // IMAP SEARCH SINCE is, so unlike Graph the gate's full-precision ReceivedUtc comparison and
    // GetMessagesSinceDateAsync's SEARCH SINCE would not agree at the edge.
    public async Task<IReadOnlyList<(string Id, DateTimeOffset ReceivedUtc, bool IsRead)>> GetFolderMessageIdDatesAsync(
        Guid accountId, string folderName, CancellationToken ct = default)
    {
        using var lease = await RentClientAsync(accountId, ImapLeasePriority.Background, ct);
        var client = lease.Client;
        var folder = await client.GetFolderAsync(folderName, ct);
        await folder.OpenAsync(FolderAccess.ReadOnly, ct);
        try
        {
            if (folder.Count == 0) return Array.Empty<(string, DateTimeOffset, bool)>();
            // UID + INTERNALDATE + FLAGS for every message — the id listing plus each message's
            // server-received timestamp and read state, so the sweep can window-filter and reconcile
            // read/unread without fetching envelopes (#462).
            var summaries = await folder.FetchAsync(
                0, -1, MessageSummaryItems.UniqueId | MessageSummaryItems.InternalDate | MessageSummaryItems.Flags, ct);
            return summaries
                .Select(s => (s.UniqueId.Id.ToString(CultureInfo.InvariantCulture),
                              (s.InternalDate ?? DateTimeOffset.MinValue).ToUniversalTime(),
                              ((s.Flags ?? MessageFlags.None) & MessageFlags.Seen) != 0))
                .ToList();
        }
        finally { await folder.CloseAsync(false, ct); }
    }

    // ── Body-download preview fallback (used when server lacks IMAP PREVIEW) ────

    public async Task<IReadOnlyDictionary<string, string>> FetchPreviewsAsync(
        Guid accountId, string folderName, IList<string> messageIds,
        int maxLines, CancellationToken ct = default)
    {
        if (messageIds.Count == 0 || maxLines <= 0)
            return new Dictionary<string, string>();

        using var lease = await RentClientAsync(accountId, ImapLeasePriority.Background, ct);
        var client = lease.Client;
        var folder = await client.GetFolderAsync(folderName, ct);
        await folder.OpenAsync(FolderAccess.ReadOnly, ct);
        try
        {
            var result = new Dictionary<string, string>();
            var mailKitUids = messageIds.Select(ToUid).ToList();
            var summaries   = await folder.FetchAsync(
                mailKitUids,
                MessageSummaryItems.UniqueId | MessageSummaryItems.BodyStructure,
                ct);

            foreach (var s in summaries)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    string text = string.Empty;
                    if (s.TextBody != null)
                    {
                        var part = await folder.GetBodyPartAsync(s.UniqueId, s.TextBody, ct);
                        if (part is TextPart tp) text = MimeText.Read(tp);
                    }
                    else if (s.HtmlBody != null)
                    {
                        var part = await folder.GetBodyPartAsync(s.UniqueId, s.HtmlBody, ct);
                        // HtmlPreview, over HtmlStripper, not a tag-stripping regex: it decodes entities and skips
                        // script/style/head content, which the regex left in — HTML mail routinely
                        // previewed as a run of CSS. It is what the POP3 backend already builds
                        // previews with, so the same message reads the same way whichever fetched it.
                        if (part is TextPart tp)
                            text = Helpers.HtmlPreview.ToText(MimeText.Read(tp));
                    }

                    var preview = ExtractPreviewLines(text, maxLines);
                    if (!string.IsNullOrEmpty(preview)) result[s.UniqueId.Id.ToString(CultureInfo.InvariantCulture)] = preview;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { LogService.Log($"FetchPreview/{s.UniqueId}", ex); }
            }
            return (IReadOnlyDictionary<string, string>)result;
        }
        finally { await folder.CloseAsync(false, ct); }
    }

    // ── One-time sender-address backfill (#803) ──────────────────────────────────

    public async Task<IReadOnlyDictionary<string, FetchedSender>> FetchSenderEmailsAsync(
        Guid accountId, string folderName, IList<string> messageIds, CancellationToken ct = default)
    {
        var result = new Dictionary<string, FetchedSender>();
        if (messageIds.Count == 0) return result;

        // Background lease, read-only open, and the From and Message-ID headers alone (BODY.PEEK, so no \Seen): a
        // couple of hundred bytes a message, where an ENVELOPE runs to a kilobyte. On a large cache that is the
        // difference between a few megabytes and a hundred.
        using var lease = await RentClientAsync(accountId, ImapLeasePriority.Background, ct);
        var folder = await lease.Client.GetFolderAsync(folderName, ct);
        await folder.OpenAsync(FolderAccess.ReadOnly, ct);
        try
        {
            var request = new FetchRequest(MessageSummaryItems.UniqueId)
            {
                Headers = new HeaderSet([HeaderId.From, HeaderId.MessageId]),
            };
            var summaries = await folder.FetchAsync(messageIds.Select(ToUid).ToList(), request, ct);
            foreach (var s in summaries)
            {
                // Parsed from the raw bytes, not the decoded text: an encoded "Ford, Kelly" decodes to an unquoted
                // comma, which would read as two addresses.
                var from = s.Headers?.FirstOrDefault(h => h.Id == HeaderId.From);
                if (from is null || !InternetAddressList.TryParse(from.RawValue, out var list)) continue;
                var emails = AddressListFormat.Emails(list);
                if (emails.Length == 0) continue;
                // Without angle brackets, as the ENVELOPE's Message-ID the sync cached was.
                var messageIdHeader = s.Headers?.FirstOrDefault(h => h.Id == HeaderId.MessageId)?.Value;
                var messageId = string.IsNullOrWhiteSpace(messageIdHeader)
                    ? string.Empty
                    : MimeKit.Utils.MimeUtils.ParseMessageId(messageIdHeader) ?? messageIdHeader.Trim();
                result[s.UniqueId.Id.ToString(CultureInfo.InvariantCulture)] = new FetchedSender(emails, messageId);
            }
            return result;
        }
        finally { await folder.CloseAsync(false, ct); }
    }

    // ── One-time attachment-flag pass (#931) ─────────────────────────────────────

    public async Task<IReadOnlyDictionary<string, FetchedAttachmentFlag>> FetchAttachmentFlagsAsync(
        Guid accountId, string folderName, IList<string> messageIds, CancellationToken ct = default)
    {
        var result = new Dictionary<string, FetchedAttachmentFlag>();
        if (messageIds.Count == 0) return result;

        // Background lease, read-only open, the BODYSTRUCTURE and the Message-ID header alone (BODY.PEEK): no
        // envelope, no bodies, nothing marked read.
        using var lease = await RentClientAsync(accountId, ImapLeasePriority.Background, ct);
        var folder = await lease.Client.GetFolderAsync(folderName, ct);
        await folder.OpenAsync(FolderAccess.ReadOnly, ct);
        try
        {
            var request = new FetchRequest(MessageSummaryItems.UniqueId | MessageSummaryItems.BodyStructure)
            {
                Headers = new HeaderSet([HeaderId.MessageId]),
            };
            var summaries = await folder.FetchAsync(messageIds.Select(ToUid).ToList(), request, ct);
            foreach (var s in summaries)
            {
                if (s.Body == null) continue;   // nothing to decide by: left unchecked
                // Without angle brackets, as the ENVELOPE's Message-ID the sync cached was.
                var header = s.Headers?.FirstOrDefault(h => h.Id == HeaderId.MessageId)?.Value;
                var messageId = string.IsNullOrWhiteSpace(header)
                    ? string.Empty
                    : MimeKit.Utils.MimeUtils.ParseMessageId(header) ?? header.Trim();
                result[s.UniqueId.Id.ToString(CultureInfo.InvariantCulture)] = new FetchedAttachmentFlag(HasAttachments(s.Body), messageId);
            }
            return result;
        }
        finally { await folder.CloseAsync(false, ct); }
    }

    // ── IDLE watchers (IChangeNotifier) ──────────────────────────────────────────
    // IMAP's change-notification strategy is a held IDLE connection per account. It lives here
    // rather than in a separate notifier class because it is bound to the IMAP connection lifecycle:
    // DisconnectAsync cancels an account's watcher and Dispose stops them all. See IChangeNotifier.

    public void StartWatchers(IReadOnlyList<AccountModel> accounts, CancellationToken ct = default)
    {
        // The change-notifier router fans the full account list out to every notifier; IMAP IDLE only
        // handles IMAP accounts (a Graph account here would spin up a doomed IMAP connection).
        var desired = accounts
            .Where(a => a.BackendKind == BackendKind.ImapSmtp)
            .Select(a => a.Id)
            .ToList();

        // Watchers self-exit without removing their _idleCts entry, so a cancelled/finished entry can
        // linger. Purge those first, disposing the dead CTS, so the remaining keys are exactly the
        // live watchers — that makes the reconcile below an accurate start/stop diff.
        foreach (var kv in _idleCts.ToArray())
        {
            if (kv.Value.IsCancellationRequested && _idleCts.TryRemove(kv.Key, out var dead))
            {
                try { dead.Dispose(); } catch { }
            }
        }

        // Only start watchers for accounts that just joined, and stop watchers for accounts that left.
        // Crucially, an account that already has a live watcher is left untouched — restarting every
        // account's IDLE connection whenever the set changes is what made adding one account
        // disconnect the others (regression of #126). See WatcherReconciler.
        var (toStart, toStop) = WatcherReconciler.Reconcile(_idleCts.Keys, desired);

        // The #126 regression was exactly this call restarting healthy watchers. Journal the diff so
        // a recurrence is visible as data rather than inferred from a burst of reconnects.
        ConnectionJournal.Record(
            ConnectionEventKind.Idle, "-", "-", "watchers-reconciled",
            $"desired={desired.Count} running={_idleCts.Count} " +
            $"starting={toStart.Count} stopping={toStop.Count}");

        foreach (var accountId in toStop)
        {
            if (_idleCts.TryRemove(accountId, out var old))
            {
                var stopped = _accounts.TryGetValue(accountId, out var sa) ? sa.AccountLabel : accountId.ToString();
                ConnectionJournal.Record(
                    ConnectionEventKind.Idle, stopped, "-", "watcher-stopped",
                    "account left the connected set");
                try { old.Cancel(); old.Dispose(); } catch { }
            }
        }

        var toStartSet = new HashSet<Guid>(toStart);
        foreach (var account in accounts.Where(a => toStartSet.Contains(a.Id)))
        {
            var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            _idleCts[account.Id] = linked;

            // Copy for capture — account object in _accounts may be updated later.
            var accountId = account.Id;
            _ = Task.Run(() => RunIdleWatcherAsync(accountId, linked.Token), linked.Token);
        }
    }

    public void StopWatchers()
    {
        foreach (var kvp in _idleCts)
        {
            if (_idleCts.TryRemove(kvp.Key, out var cts))
            {
                try { cts.Cancel(); cts.Dispose(); } catch { }
            }
        }
    }

    private async Task RunIdleWatcherAsync(Guid accountId, CancellationToken ct)
    {
        var failures = new WatcherFailures();
        // Retry loop — reconnect on transient failures with exponential backoff.
        while (!ct.IsCancellationRequested)
        {
            ImapClient? client = null;
            IMailFolder? inbox  = null;
            try
            {
                if (!_accounts.TryGetValue(accountId, out var account))
                {
                    ConnectionJournal.Record(
                        ConnectionEventKind.Idle, accountId.ToString(), "-", "watcher-exit-account-gone",
                        "account no longer in the connected set");
                    return; // account removed — exit permanently
                }

                _passwords.TryGetValue(accountId, out var password);
                client = await CreateAuthenticatedClientAsync(account, password, ct);

                if (!client.Capabilities.Contains(ImapCapability.Idle))
                {
                    LogService.Log($"IDLE watcher [{account.Username}]: server does not support IDLE — watcher disabled.");
                    // A permanent exit. Worth journaling loudly: from here on this account has no
                    // reachability source at all, so its status can only ever be set by the UI layer.
                    ConnectionJournal.Record(
                        ConnectionEventKind.Idle, account.AccountLabel, account.ImapHost,
                        "watcher-exit-no-idle-support",
                        "server does not advertise IDLE; this account will never raise reachability again");
                    DisposeClient(client);
                    return;
                }

                inbox = client.Inbox ?? throw new InvalidOperationException("Server has no INBOX.");
                await inbox.OpenAsync(FolderAccess.ReadOnly, ct);

                LogService.Log($"IDLE watcher [{account.Username}]: watching INBOX (Count={inbox.Count}).");
                ConnectionJournal.Record(
                    ConnectionEventKind.Idle, account.AccountLabel, account.ImapHost, "watcher-established",
                    () => $"inboxCount={inbox.Count} {HostConnectionCensus.Describe(account.ImapHost)}");

                // Successfully connected — reset retry count and fire reachability event.
                failures.Connected();
                if (_idleRetryCount.TryGetValue(accountId, out var retryCount) && retryCount > 0)
                {
                    _idleRetryCount[accountId] = 0;
                    RaiseReachability(accountId, true,
                        $"IDLE watcher reconnected after {retryCount} failed attempt(s)");
                }

                inbox.CountChanged += OnCountChanged;
                var idleSessionSw = Stopwatch.StartNew();
                try
                {
                    // Re-IDLE every 25 minutes — most servers time out at 30 minutes.
                    while (!ct.IsCancellationRequested)
                    {
                        using var idleTimeoutCts = new CancellationTokenSource(TimeSpan.FromMinutes(25));
                        using var combinedCts    = CancellationTokenSource.CreateLinkedTokenSource(ct, idleTimeoutCts.Token);
                        LogService.Debug($"IDLE watcher [{account.Username}]: entering IDLE (session elapsed {idleSessionSw.Elapsed:mm\\:ss})");
                        try
                        {
                            await client.IdleAsync(combinedCts.Token, ct);
                            LogService.Debug($"IDLE watcher [{account.Username}]: IdleAsync returned normally after {idleSessionSw.Elapsed:mm\\:ss}");
                        }
                        catch (OperationCanceledException) when (idleTimeoutCts.IsCancellationRequested && !ct.IsCancellationRequested)
                        {
                            // 25-minute timeout fired — send NOOP to keep the connection alive then re-enter IDLE.
                            LogService.Debug($"IDLE watcher [{account.Username}]: 25-min timeout, sending NOOP at {idleSessionSw.Elapsed:mm\\:ss}");
                            await client.NoOpAsync(ct);
                        }
                    }
                }
                finally
                {
                    inbox.CountChanged -= OnCountChanged;
                }
            }
            catch (OperationCanceledException)
            {
                break; // ct cancelled — clean exit
            }
            catch (Exception ex)
            {
                // Exponential backoff: 30s, 60s, 120s cap, plus ±30% randomized jitter.
                // When a server kicks every connection at once (e.g. "Server shutting down"),
                // all watchers fail within milliseconds. Without jitter they would all retry on
                // the identical schedule and reconnect simultaneously, re-tripping the per-IP
                // connection limit that kicked them — a self-perpetuating storm. Jitter spreads
                // the reconnects out so they don't arrive in lockstep.
                var retryCount = _idleRetryCount.AddOrUpdate(accountId, 1, (_, rc) => rc + 1);
                var baseSeconds = retryCount == 1 ? 30 : retryCount == 2 ? 60 : 120;
                var delaySeconds = baseSeconds * (0.7 + Random.Shared.NextDouble() * 0.6);

                var acct     = _accounts.TryGetValue(accountId, out var found) ? found : null;
                var username = acct?.Username ?? accountId.ToString();
                var label    = acct?.AccountLabel ?? accountId.ToString();
                var host     = acct?.ImapHost ?? "-";
                LogService.Log($"IDLE watcher [{username}] error (attempt {retryCount}) — will retry in {delaySeconds:F0}s: {LogService.FormatException(ex)}");

                if (ConnectionJournal.Enabled)
                {
                    ConnectionJournal.RecordError(
                        ConnectionEventKind.Idle, label, host, "watcher-error", ex,
                        $"attempt={retryCount} retryIn={delaySeconds:F0}s {HostConnectionCensus.Describe(host)}");
                }

                // Mark account as unreachable on first retry failure, and again on the first retry that
                // finds the certificate could not be checked, which gives the reason (#1503).
                //
                // NOTE for the analysis: this is the ONLY place an IMAP account is ever marked
                // unreachable. It fires on a single IDLE failure, before any retry has been tried,
                // and nothing else in the app — fetch, counts, sync, delete — ever contradicts it.
                // If the journal shows this firing while probes come back REACHABLE, the label is
                // wrong and the bug is here, not in the network.
                if (failures.ShouldReport(retryCount, ex, out var cause))
                    RaiseReachability(accountId, false,
                        retryCount == 1
                            ? $"IDLE watcher failed once ({ex.GetType().Name}); not yet retried"
                            : $"IDLE watcher could not check the certificate on attempt {retryCount}", cause);

                if (client != null) DisposeClient(client);
                client = null;

                try { await Task.Delay(TimeSpan.FromSeconds(delaySeconds), ct); }
                catch (OperationCanceledException) { break; }
            }
            finally
            {
                if (inbox != null)
                    try { await inbox.CloseAsync(false, CancellationToken.None); } catch { }
                if (client != null)
                    await DisconnectAndDisposeAsync(client, CancellationToken.None);
            }
        }

        void OnCountChanged(object? sender, EventArgs e)
        {
            LogService.Log($"IDLE watcher [{accountId}]: CountChanged — new mail detected.");
            InboxNewMailDetected?.Invoke(accountId);
        }
    }

    public async Task<int> PollAsync(Guid accountId, string folderName, CancellationToken ct = default)
    {
        using var lease = await RentClientAsync(accountId, ImapLeasePriority.Background, ct);
        var client = lease.Client;
        var folder = await client.GetFolderAsync(folderName, ct);
        await folder.OpenAsync(FolderAccess.ReadOnly, ct);
        try   { await folder.CheckAsync(ct); return folder.Unread; }
        finally { await folder.CloseAsync(false, ct); }
    }

    // ── Attachment download ───────────────────────────────────────────────────────

    public async Task<byte[]> DownloadAttachmentAsync(
        Guid accountId, string folderName, string messageId, string partSpecifier, CancellationToken ct = default)
    {
        using var lease = await RentClientAsync(accountId, ImapLeasePriority.Foreground, ct);
        var client = lease.Client;
        var folder = await client.GetFolderAsync(folderName, ct);
        await folder.OpenAsync(FolderAccess.ReadOnly, ct);
        try
        {
            var mailKitUid = ToUid(messageId);
            var summaries  = await folder.FetchAsync(
                new[] { mailKitUid },
                MessageSummaryItems.UniqueId | MessageSummaryItems.BodyStructure,
                ct);

            var s        = summaries.FirstOrDefault()
                ?? throw new InvalidOperationException($"Message UID {messageId} not found.");
            var bodyPart = FindBodyPartBySpecifier(s.Body, partSpecifier)
                ?? throw new InvalidOperationException($"Body part '{partSpecifier}' not found.");

            var decoded = await folder.GetBodyPartAsync(mailKitUid, bodyPart, ct);
            using var stream = new MemoryStream();
            // MimeKit 5 hands back a part with no content when the server's part headers are malformed,
            // where 4.x threw. Say what happened rather than fail with a null reference.
            if (decoded is MimePart mp)
            {
                if (mp.Content is null)
                    throw new InvalidOperationException("The mail server sent this attachment in a form that could not be read.");
                mp.Content.DecodeTo(stream, CancellationToken.None);
            }
            else if (decoded is MessagePart msgPart)
                await msgPart.Message!.WriteToAsync(stream, ct);
            return stream.ToArray();
        }
        finally { await folder.CloseAsync(false, ct); }
    }

    /// <summary>
    /// The whole message as the server stores it (#728). The folder is opened read-only (EXAMINE) and
    /// MailKit fetches with BODY.PEEK[], so saving a message never marks it read. Fetched through the
    /// streaming callback: MailKit still buffers the literal once before handing it over, but that one
    /// copy goes straight to <paramref name="destination"/> — where GetStreamAsync plus a MemoryStream
    /// and ToArray held three.
    /// </summary>
    public async Task CopyOriginalMessageToAsync(
        Guid accountId, string folderName, string messageId, Stream destination, CancellationToken ct = default)
    {
        using var lease = await RentClientAsync(accountId, ImapLeasePriority.Foreground, ct);
        var client = lease.Client;
        var folder = await client.GetFolderAsync(folderName, ct);
        await folder.OpenAsync(FolderAccess.ReadOnly, ct);
        try
        {
            var found = false;
            if (folder is ImapFolder imap)
            {
                await imap.GetStreamsAsync(new[] { ToUid(messageId) }, async (_, _, _, source, token) =>
                {
                    found = true;
                    await source.CopyToAsync(destination, token);
                }, ct);
            }
            else
            {
                using var source = await folder.GetStreamAsync(ToUid(messageId), ct);
                await source.CopyToAsync(destination, ct);
                found = true;
            }
            if (!found) throw new MessageNotFoundException($"Message UID {messageId} not found.");
        }
        catch (MessageNotFoundException)
        {
            throw new MessageOriginalUnavailableException(
                "The message is no longer on the server. It may have been moved or deleted from another device.");
        }
        finally { await folder.CloseAsync(false, ct); }
    }

    /// <summary>
    /// The header block alone: <c>BODY.PEEK[HEADER]&lt;0.n&gt;</c> on a read-only (EXAMINE) folder, so
    /// nothing past the headers is downloaded and the message is never marked read. The partial fetch
    /// asks for no more than <see cref="Helpers.MessageHeaderBlock.MaxReadBytes"/>, so a hostile
    /// message's enormous header section is not sent, and held in memory, only to be cut at 1 MB.
    /// </summary>
    public async Task<MessageHeaders> GetRawHeadersAsync(
        Guid accountId, string folderName, string messageId, CancellationToken ct = default)
    {
        using var lease = await RentClientAsync(accountId, ImapLeasePriority.Foreground, ct);
        var client = lease.Client;
        var folder = await client.GetFolderAsync(folderName, ct);
        await folder.OpenAsync(FolderAccess.ReadOnly, ct);
        try
        {
            using var source = await folder.GetStreamAsync(
                ToUid(messageId), "HEADER", 0, Helpers.MessageHeaderBlock.MaxReadBytes, ct);
            return await Helpers.MessageHeaderBlock.ReadAsync(source, ct);
        }
        catch (MessageNotFoundException)
        {
            throw new MessageOriginalUnavailableException(
                "The message is no longer on the server. It may have been moved or deleted from another device.");
        }
        finally { await folder.CloseAsync(false, ct); }
    }

    // ── Helpers ──────────────────────────────────────────────────────────────────

    /// <summary>
    /// Leases one authenticated client for a single IMAP operation. MailKit clients
    /// are single-command objects, so every concurrent operation gets its own client.
    /// </summary>
    private async Task<ImapClientLease> RentClientAsync(
        Guid accountId, ImapLeasePriority priority, CancellationToken ct)
    {
        ThrowIfDisposed();

        if (!_pools.TryGetValue(accountId, out var pool))
        {
            if (!_accounts.TryGetValue(accountId, out var account))
                throw new AccountNotConnectedException(accountId);

            _passwords.TryGetValue(accountId, out var password);
            await ConnectAsync(account, password, ct);
            if (!_pools.TryGetValue(accountId, out pool))
                throw new AccountNotConnectedException(accountId);
        }

        return await pool.RentAsync(priority, ct);
    }

    // True for exceptions that mean "the connection is gone" (as opposed to a genuine server-side
    // rejection of a valid command). Per MailKit's author: IOException always disconnects the client,
    // ImapProtocolException usually does, and ServiceNotConnectedException is thrown when a command is
    // issued on an already-dead client. These are the drops worth transparently retrying.
    private static bool IsConnectionDrop(Exception ex) =>
        ex is ServiceNotConnectedException or IOException or ImapProtocolException or SocketException;

    /// <summary>
    /// Runs an IMAP operation, retrying once on a freshly leased client if the first attempt fails
    /// because the pooled connection had been silently dropped. MailKit does not auto-reconnect and
    /// its <c>IsConnected</c> is a cached flag, so a hot-reused connection (younger than the pool's
    /// 30s stale-probe threshold) can be dead on arrival. Without this, the first such drop surfaces
    /// to the user — e.g. issue #311's "Delete may not have completed." The dead client is discarded
    /// when its lease returns, so the retry gets a newly created/authenticated connection.
    /// Use only for operations that are safe to repeat (moves/deletes by UID are: a UID already gone
    /// from the source folder is simply ignored on the retry; so are flag changes).
    /// </summary>
    private async Task ExecuteWithReconnectAsync(
        Guid accountId, ImapLeasePriority priority,
        Func<ImapClient, CancellationToken, Task> operation, CancellationToken ct)
    {
        const int maxAttempts = 2;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var lease = await RentClientAsync(accountId, priority, ct);
                await operation(lease.Client, ct);
                return;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) when (attempt < maxAttempts && IsConnectionDrop(ex))
            {
                LogService.Log(
                    $"IMAP op dropped (attempt {attempt}/{maxAttempts}) — reconnecting and retrying: " +
                    $"{ex.GetType().Name}: {ex.Message}");

                // Retries that succeed are invisible today. They are the clearest evidence of how
                // often connections are really dropping, independent of whether the user ever saw it.
                var acct = _accounts.TryGetValue(accountId, out var a) ? a : null;
                ConnectionJournal.RecordError(
                    ConnectionEventKind.Retry, acct?.AccountLabel ?? accountId.ToString(),
                    acct?.ImapHost ?? "-", "op-dropped-retrying", ex,
                    $"attempt={attempt}/{maxAttempts}");
            }
        }
    }

    private async Task<ImapClient> CreateAuthenticatedClientAsync(
        AccountModel account, string? password, CancellationToken ct)
    {
        var client = new PreviewImapClient();   // table cells kept apart in previews (#1430)
        var sw = Stopwatch.StartNew();
        var connected = false;
        try
        {
            var ssl = MailSecurity.ForImap(account);

            LogService.Log($"Connecting to {account.ImapHost}:{account.ImapPort} ssl={ssl} auth={account.AuthType}");
            LogService.Debug($"  user={account.Username}");

            // Census BEFORE the attempt: if a per-IP limit is what kicks us, the interesting number
            // is how many sockets were already open when this attempt was made, not after.
            ConnectionJournal.Record(
                ConnectionEventKind.Connect, account.AccountLabel, account.ImapHost, "connect-begin",
                () => $"port={account.ImapPort} ssl={ssl} auth={account.AuthType} " +
                      HostConnectionCensus.Describe(account.ImapHost));

            await CertificateRevocation.ConnectAsync(client, account.ImapHost, account.ImapPort, ssl, account.ImapAcceptInvalidCert, ct);
            connected = true;
            HostConnectionCensus.Opened(account.ImapHost, account.Id, client);

            if (account.AuthType is AuthType.OAuth2Microsoft or AuthType.OAuth2Google)
            {
                var token = await _oauth.GetAccessTokenAsync(account, ct);
                await client.AuthenticateAsync(new SaslMechanismOAuth2(account.Username, token), ct);
            }
            else
            {
                if (password is null)
                    throw new InvalidOperationException($"No password is available for account {account.Username}.");
                await client.AuthenticateAsync(account.AuthUsername, password, ct);
            }

            LogService.Log($"Connected. Capabilities: {client.Capabilities}");
            ConnectionJournal.Record(
                ConnectionEventKind.Connect, account.AccountLabel, account.ImapHost, "connect-ok",
                () => $"elapsed={sw.ElapsedMilliseconds}ms {HostConnectionCensus.Describe(account.ImapHost)}");
            return client;
        }
        catch (Exception ex)
        {
            // A server that is refusing us because of a connection limit says so in the greeting or
            // the failure response ("Maximum number of connections from user+IP exceeded"), and
            // MailKit surfaces that text in the exception message. FormatException walks the whole
            // inner chain including SocketError and native code, so the reason survives here.
            if (ConnectionJournal.Enabled)
            {
                ConnectionJournal.RecordError(
                    ConnectionEventKind.Connect, account.AccountLabel, account.ImapHost,
                    connected ? "auth-failed" : "connect-failed", ex,
                    $"elapsed={sw.ElapsedMilliseconds}ms {HostConnectionCensus.Describe(account.ImapHost)}");
            }

            DisposeClient(client);   // releases the census registration
            throw;
        }
    }

    /// <inheritdoc />
    public async Task<ProbeResult> ProbeAccountAsync(Guid accountId, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();

        if (!_accounts.TryGetValue(accountId, out var account))
        {
            // NOT "unreachable". This fires for any account this backend does not own — including a
            // Microsoft Graph account — and reporting that as a failure is what made the first live
            // run flag a healthy account as broken. Nothing is known here, so say exactly that.
            return new ProbeResult(ProbeOutcome.NotSupported, sw.ElapsedMilliseconds,
                "account is not registered with the IMAP service (not an IMAP account, or never connected)");
        }

        _passwords.TryGetValue(accountId, out var password);

        ImapClient? client = null;
        try
        {
            // CreateAuthenticatedClientAsync deliberately, so the probe exercises the same connect,
            // TLS, and auth path the app uses — a probe that connected differently could come back
            // healthy while the real path fails, which would be worse than no probe at all.
            client = await CreateAuthenticatedClientAsync(account, password, ct);

            var inbox = client.Inbox ?? throw new InvalidOperationException("server has no INBOX");
            await inbox.StatusAsync(StatusItems.Count | StatusItems.Unread, ct);
            await client.NoOpAsync(ct);

            var detail = $"INBOX count={inbox.Count} unread={inbox.Unread} " +
                         $"idleSupported={client.Capabilities.Contains(ImapCapability.Idle)}";
            return new ProbeResult(ProbeOutcome.Reachable, sw.ElapsedMilliseconds, detail);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new ProbeResult(ProbeOutcome.Unreachable, sw.ElapsedMilliseconds, ProbeFailureDetail(ex));
        }
        finally
        {
            // Always hand the socket back. A probe that leaked connections would make a per-IP
            // limit worse — and this probe runs precisely when we suspect one.
            if (client != null)
                await DisconnectAndDisposeAsync(client, CancellationToken.None);
        }
    }

    /// <summary>
    /// The detail Connection Diagnostics shows and speaks. The whole chain, except for a certificate that
    /// could not be checked (#1503), where the explanation says it all; the failed connect that
    /// <see cref="CreateAuthenticatedClientAsync"/> journals keeps the chain either way.
    /// </summary>
    internal static string ProbeFailureDetail(Exception ex) =>
        CertificateRevocation.IsCause(ex) ? CertificateRevocation.Explanation : LogService.FormatException(ex);

    private int GetMaxConnectionsPerAccount()
    {
        var configured = _config?.Load().MaxImapConnectionsPerAccount
                         ?? DefaultMaxConnectionsPerAccount;
        return Math.Clamp(configured, 1, AbsoluteMaxConnectionsPerAccount);
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    private static bool SameConnectionSettings(AccountModel left, AccountModel right) =>
        left.Id == right.Id &&
        left.Username == right.Username &&
        // Part of the connection, not the label: a pooled client authenticated under the old login
        // name must not be reused after the user corrects it in Manage Accounts.
        left.LoginUsername == right.LoginUsername &&
        left.AuthType == right.AuthType &&
        left.ImapHost == right.ImapHost &&
        left.ImapPort == right.ImapPort &&
        left.ImapUseSsl == right.ImapUseSsl &&
        // Part of how the connection is made, not just of how it is labelled: a pooled client that
        // negotiated under StartTlsWhenAvailable must not be reused for an account that now requires
        // STARTTLS.
        left.RequireStartTls == right.RequireStartTls &&
        left.ImapAcceptInvalidCert == right.ImapAcceptInvalidCert;

    private static AccountModel CloneAccount(AccountModel account) =>
        new()
        {
            Id                    = account.Id,
            AccountName           = account.AccountName,
            DisplayName           = account.DisplayName,
            Username              = account.Username,
            LoginUsername         = account.LoginUsername,
            AuthType              = account.AuthType,
            ImapHost              = account.ImapHost,
            ImapPort              = account.ImapPort,
            ImapUseSsl            = account.ImapUseSsl,
            ImapAcceptInvalidCert = account.ImapAcceptInvalidCert,
            SmtpHost              = account.SmtpHost,
            SmtpPort              = account.SmtpPort,
            SmtpUseSsl            = account.SmtpUseSsl,
            SmtpAcceptInvalidCert = account.SmtpAcceptInvalidCert,
            RequireStartTls       = account.RequireStartTls,
            IsDefault             = account.IsDefault,
        };

    private static bool IsClientUsable(ImapClient client)
    {
        try { return client.IsConnected && client.IsAuthenticated; }
        catch { return false; }
    }

    // Actively verifies a pooled connection is alive by issuing a NOOP. IsConnected only reflects the
    // last known socket state, so a connection the server silently dropped during a long idle passes
    // IsClientUsable but fails on the next real command. A NOOP forces that failure here, letting the
    // pool discard the dead client and reconnect instead of surfacing "An existing connection was
    // forcibly closed by the remote host" to the caller (#268). Cancellation propagates; any other
    // failure means the connection is dead.
    private static async Task<bool> IsConnectionAliveAsync(ImapClient client, CancellationToken ct)
    {
        try
        {
            await client.NoOpAsync(ct);
            return true;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            LogService.Debug($"IMAP pool: stale connection discarded after NOOP probe — {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    private static void DisposeClient(ImapClient client)
    {
        // Release the per-host census first: Dispose may throw, and a socket that is going away
        // must stop counting either way or the census drifts upward for the rest of the session.
        HostConnectionCensus.Released(client);
        try { client.Dispose(); } catch { /* best effort */ }
    }

    private static async Task DisconnectAndDisposeAsync(ImapClient client, CancellationToken ct)
    {
        try
        {
            if (client.IsConnected)
                await client.DisconnectAsync(true, ct);
        }
        catch (Exception ex) { LogService.Log("IMAP disconnect", ex); }
        finally { DisposeClient(client); }
    }

    private sealed class ImapClientLease : IDisposable
    {
        private AccountConnectionPool? _pool;

        public ImapClientLease(
            AccountConnectionPool pool, ImapClient client, bool releaseBackgroundSlot)
        {
            _pool = pool;
            Client = client;
            ReleaseBackgroundSlot = releaseBackgroundSlot;
        }

        public ImapClient Client { get; }
        private bool ReleaseBackgroundSlot { get; }

        public void Dispose()
        {
            var pool = Interlocked.Exchange(ref _pool, null);
            pool?.Return(Client, ReleaseBackgroundSlot);
        }
    }

    private sealed class AccountConnectionPool : IDisposable
    {
        private readonly ImapMailService _owner;
        private readonly SemaphoreSlim _slots;
        private readonly SemaphoreSlim _backgroundSlots;
        private readonly object _gate = new();
        private readonly Stack<ImapClient> _idle = new();
        private readonly HashSet<ImapClient> _all = new();
        // When each idle client was returned to the pool. A client that has been sitting idle longer
        // than StaleProbeThreshold is liveness-probed (NOOP) before reuse — see RentAsync (#268).
        private readonly Dictionary<ImapClient, DateTimeOffset> _returnedUtc = new();
        private bool _disposed;

        // A pooled connection idle longer than this is NOOP-probed before reuse. IsConnected is a
        // cached flag; a server that silently drops the socket during a long idle still reports
        // connected until the next I/O, so without a probe the caller gets "An existing connection
        // was forcibly closed by the remote host." Hot reuse (under the threshold) skips the probe to
        // avoid an extra round-trip on every rent.
        private static readonly TimeSpan StaleProbeThreshold = TimeSpan.FromSeconds(30);

        public AccountConnectionPool(
            ImapMailService owner, AccountModel account, string? password, int maxConnections)
        {
            _owner = owner;
            Account = CloneAccount(account);
            Password = password;
            MaxConnections = maxConnections;
            _slots = new SemaphoreSlim(maxConnections, maxConnections);
            var reservedForegroundSlots = maxConnections >= 3
                ? Math.Min(ForegroundReservedConnectionCount, maxConnections - 1)
                : 0;
            var backgroundCapacity = Math.Max(1, maxConnections - reservedForegroundSlots);
            _backgroundSlots = new SemaphoreSlim(backgroundCapacity, backgroundCapacity);
        }

        public AccountModel Account { get; private set; }
        public string? Password { get; private set; }
        public int MaxConnections { get; }

        public bool Matches(AccountModel account, int maxConnections) =>
            MaxConnections == maxConnections && SameConnectionSettings(Account, account);

        public void UpdateAccount(AccountModel account, string? password)
        {
            lock (_gate)
            {
                if (_disposed) return;
                Account = CloneAccount(account);
                if (password is not null)
                    Password = password;
            }
        }

        public async Task<ImapClientLease> RentAsync(ImapLeasePriority priority, CancellationToken ct)
        {
            var hasBackgroundSlot = false;
            if (priority == ImapLeasePriority.Background)
            {
                await _backgroundSlots.WaitAsync(ct);
                hasBackgroundSlot = true;
            }

            try
            {
                await _slots.WaitAsync(ct);
            }
            catch
            {
                if (hasBackgroundSlot)
                    _backgroundSlots.Release();
                throw;
            }

            ImapClient? client = null;
            var discardedUnusable = 0;
            var rentSw = Stopwatch.StartNew();

            try
            {
                while (client == null)
                {
                    ImapClient? reuse = null;
                    var reuseIsStale = false;

                    lock (_gate)
                    {
                        ObjectDisposedException.ThrowIf(_disposed, this);

                        while (_idle.Count > 0)
                        {
                            var candidate = _idle.Pop();
                            if (IsClientUsable(candidate))
                            {
                                reuse = candidate;
                                reuseIsStale = !_returnedUtc.TryGetValue(candidate, out var returned)
                                    || DateTimeOffset.UtcNow - returned > StaleProbeThreshold;
                                _returnedUtc.Remove(candidate);
                                break;
                            }

                            _all.Remove(candidate);
                            _returnedUtc.Remove(candidate);
                            DisposeClient(candidate);
                            discardedUnusable++;
                        }
                    }

                    if (discardedUnusable > 0)
                    {
                        var unusable = discardedUnusable;
                        ConnectionJournal.Record(
                            ConnectionEventKind.Pool, Account.AccountLabel, Account.ImapHost,
                            "discard-unusable",
                            () => $"count={unusable} — client reported not connected/authenticated before reuse. {Census()}");
                        discardedUnusable = 0;
                    }

                    if (reuse != null)
                    {
                        // A client idle beyond the threshold may have been silently dropped by the
                        // server; probe it with a NOOP before handing it out so we reconnect here
                        // instead of throwing in the caller (#268). Hot reuse skips the probe.
                        bool alive;
                        try
                        {
                            alive = !reuseIsStale || await IsConnectionAliveAsync(reuse, ct);
                        }
                        catch
                        {
                            // Probe cancelled (or threw) after we popped `reuse` from _idle. `client` is
                            // still null, so the outer catch won't clean it up — discard it here so the
                            // connection isn't orphaned in _all for the rest of the session.
                            lock (_gate) { _all.Remove(reuse); }
                            DisposeClient(reuse);
                            throw;
                        }

                        if (alive)
                        {
                            client = reuse;
                            // Hot reuse skips the probe entirely, so a socket the server dropped
                            // seconds ago is handed out as healthy — that was #311. Distinguish the
                            // two cases in the journal: if failures follow "reuse-hot" and not
                            // "reuse-probed", the 30s threshold is the problem.
                            ConnectionJournal.Record(
                                ConnectionEventKind.Pool, Account.AccountLabel, Account.ImapHost,
                                reuseIsStale ? "reuse-probed" : "reuse-hot",
                                () => $"priority={priority} waited={rentSw.ElapsedMilliseconds}ms {Census()}");
                            break;
                        }

                        ConnectionJournal.Record(
                            ConnectionEventKind.Pool, Account.AccountLabel, Account.ImapHost,
                            "probe-failed-discard",
                            () => $"NOOP probe failed on an idle connection; discarding and reconnecting. {Census()}");

                        lock (_gate) { _all.Remove(reuse); }
                        DisposeClient(reuse);
                        continue; // dead connection — try the next idle client or create a fresh one
                    }

                    AccountModel account;
                    string? password;
                    lock (_gate)
                    {
                        ObjectDisposedException.ThrowIf(_disposed, this);
                        account = CloneAccount(Account);
                        password = Password;
                    }

                    client = await _owner.CreateAuthenticatedClientAsync(account, password, ct);

                    lock (_gate)
                    {
                        ObjectDisposedException.ThrowIf(_disposed, this);
                        _all.Add(client);
                    }

                    ConnectionJournal.Record(
                        ConnectionEventKind.Pool, Account.AccountLabel, Account.ImapHost, "created-new",
                        () => $"priority={priority} waited={rentSw.ElapsedMilliseconds}ms {Census()}");
                }

                return new ImapClientLease(this, client, hasBackgroundSlot);
            }
            catch
            {
                if (client != null)
                {
                    lock (_gate) { _all.Remove(client); }
                    DisposeClient(client);
                }
                _slots.Release();
                if (hasBackgroundSlot)
                    _backgroundSlots.Release();
                throw;
            }
        }

        public void Return(ImapClient client, bool releaseBackgroundSlot)
        {
            var keep = false;

            lock (_gate)
            {
                if (!_disposed && IsClientUsable(client))
                {
                    _idle.Push(client);
                    _returnedUtc[client] = DateTimeOffset.UtcNow;
                    keep = true;
                }
                else
                {
                    _all.Remove(client);
                    _returnedUtc.Remove(client);
                }
            }

            if (!keep)
            {
                // Only a genuine death is worth recording. `keep` is also false when the pool has
                // been disposed (account disconnect, app exit), and journaling those as dead
                // connections would manufacture drop evidence in the one log built to count real
                // drops — the log we then read as proof of what happened.
                bool poolClosed;
                lock (_gate) { poolClosed = _disposed; }

                if (!poolClosed)
                {
                    ConnectionJournal.Record(
                        ConnectionEventKind.Pool, Account.AccountLabel, Account.ImapHost,
                        "returned-dead",
                        () => $"connection was not usable when the operation finished; discarded. {Census()}");
                }
                DisposeClient(client);
            }

            _slots.Release();
            if (releaseBackgroundSlot)
                _backgroundSlots.Release();
        }

        /// <summary>
        /// Pool occupancy plus the per-host socket picture, appended to every pool event.
        /// Cheap enough to compute on each rent (a couple of counter reads and a cached DNS entry).
        /// </summary>
        private string Census()
        {
            int idle, all;
            lock (_gate) { idle = _idle.Count; all = _all.Count; }
            return $"pool={all - idle}/{all} inUse, max={MaxConnections}; " +
                   HostConnectionCensus.Describe(Account.ImapHost);
        }

        public async Task DisconnectAsync(CancellationToken ct)
        {
            List<ImapClient> clients;
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                clients = _all.ToList();
                _idle.Clear();
                _all.Clear();
                _returnedUtc.Clear();
            }

            ConnectionJournal.Record(
                ConnectionEventKind.Pool, Account.AccountLabel, Account.ImapHost, "pool-torn-down",
                $"closing {clients.Count} connection(s)");

            foreach (var client in clients)
                await DisconnectAndDisposeAsync(client, ct);
        }

        public void Dispose()
        {
            List<ImapClient> clients;
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                clients = _all.ToList();
                _idle.Clear();
                _all.Clear();
                _returnedUtc.Clear();
            }

            foreach (var client in clients)
                DisposeClient(client);
        }
    }

    // IMAP message keys are decimal UID strings (MailMessageSummary.MessageId). Parse one back to
    // a MailKit UniqueId at the service boundary.
    private static UniqueId ToUid(string messageId)
    {
        Debug.Assert(!string.IsNullOrEmpty(messageId), "IMAP MessageId must be a non-empty decimal UID string");
        return new UniqueId(uint.Parse(messageId, CultureInfo.InvariantCulture));
    }

    private static MailMessageSummary SummaryToModel(IMessageSummary s, Guid accountId, string folderName) =>
        new()
        {
            MessageId   = s.UniqueId.Id.ToString(CultureInfo.InvariantCulture),
            AccountId   = accountId,
            FolderName  = folderName,
            // RFC 5322 Message-ID — stable across every folder/label a message appears in, so
            // aggregate views can collapse Gmail's per-folder duplicate copies (issue #220).
            InternetMessageId = s.Envelope?.MessageId ?? string.Empty,
            From        = AddressListFormat.Display(s.Envelope?.From),
            FromEmail   = AddressListFormat.Emails(s.Envelope?.From),
            To          = AddressListFormat.Full(s.Envelope?.To),
            Cc          = AddressListFormat.Full(s.Envelope?.Cc),
            Subject     = s.Envelope?.Subject ?? MailSubject.Placeholder,
            Date        = s.Envelope?.Date ?? DateTimeOffset.MinValue,
            IsRead         = (s.Flags & MessageFlags.Seen)     != 0,
            IsReplied      = (s.Flags & MessageFlags.Answered) != 0,
            IsForwarded    = s.Keywords?.Any(k =>
                                 k.Equals("$Forwarded", StringComparison.OrdinalIgnoreCase) ||
                                 k.Equals("Forwarded",  StringComparison.OrdinalIgnoreCase)) == true,
            IsServerFlagged = (s.Flags & MessageFlags.Flagged) != 0,
            // Populated by IMAP PREVIEW, or by MailKit from the first bytes of the body where the server
            // lacks it. Either way it was decoded without the windows-1252 rule (#1341), so repair it.
            Preview         = MimeText.RepairC1(s.PreviewText),
            IsMailingList   = !string.IsNullOrEmpty(s.Headers?["List-Id"]),
            HasAttachments  = HasAttachments(s.Body),
            AttachmentsKnown = s.Body != null,
        };

    /// <summary>
    /// Whether a message has an attachment, by the same rule its attachment list uses
    /// (<see cref="CollectAttachments"/>), so the list's flag agrees with what opening it shows and
    /// with what Save All Attachments saves (#931). False when no BODYSTRUCTURE was fetched.
    /// </summary>
    internal static bool HasAttachments(BodyPart? body) => ExtractAttachments(body).Count > 0;

    /// <summary>
    /// The folder an action uses as the account's Trash, Sent, Drafts or Junk, chosen by the same
    /// rule the folder tree labels folders with (<see cref="GetSpecialFolderKind"/>), so Delete,
    /// Empty Trash, Delete Folder and draft save use a folder the tree shows as that kind (#1211).
    /// Tagged folders win over named ones, as in the tree; when the tree shows several, one is
    /// chosen by the order below. The Sent copy is the one exception, explained where it is made.
    /// </summary>
    private static async Task<IMailFolder?> FindSpecialFolderAsync(
        ImapClient client, CancellationToken ct, params SpecialFolder[] candidates)
        => (await FindSpecialFolderOrSayAsync(client, ct, candidates)).Folder;

    /// <summary>
    /// <see cref="FindSpecialFolderAsync"/>, also saying whether the answer is known: a null folder
    /// with <c>Known</c> true means the folders were listed and none is that kind; false means the
    /// server would not list them (#1263). Said here rather than read back from the remembered list,
    /// which another connection's folder change can clear at any moment.
    /// </summary>
    private static async Task<(IMailFolder? Folder, bool Known, bool ByName)> FindSpecialFolderOrSayAsync(
        ImapClient client, CancellationToken ct, params SpecialFolder[] candidates)
    {
        var announcesSpecialUse = client.Capabilities.Contains(ImapCapability.SpecialUse)
                               || client.Capabilities.Contains(ImapCapability.XList);

        // A server that announces SPECIAL-USE told MailKit its tags at login, so this needs no round
        // trip. MailKit returns null, rather than throwing, when such a server tags no folder for that
        // use; that null must fall through to the folder list, not end the search.
        if (announcesSpecialUse)
        {
            foreach (var sf in candidates)
            {
                var tagged = client.GetFolder(sf);
                if (tagged != null) return (tagged, true, false);
            }
        }

        var listed = await ListFoldersForSpecialUseAsync(client, ct);
        if (listed == null) return (null, false, false);

        foreach (var sf in candidates)
        {
            var kind = ToKind(sf);
            if (kind == SpecialFolderKind.None) continue;

            // Sent on a server that tags without announcing SPECIAL-USE: Outlook.com, Hotmail and
            // Microsoft 365 over IMAP, which file their own copy of what is sent. QuickMail found their
            // Sent folder only when it was called "Sent" (Outlook.com's), and added no copy where it was
            // "Sent Items" (Microsoft 365's); finding that now would add a second copy whenever the
            // server files late. So only the server's own tagged folder counts, and only by its name:
            // never an untagged "Sent" elsewhere, such as Archive/Sent after a migration, where the
            // server's copy would never be and QuickMail would file one on every send.
            if (kind == SpecialFolderKind.Sent && !announcesSpecialUse
                && listed.Any(f => KindFromAttributes(f.Attributes) == SpecialFolderKind.Sent))
            {
                var tagged = listed.FirstOrDefault(f =>
                    KindFromAttributes(f.Attributes) == SpecialFolderKind.Sent && KindFromName(f.Name) == SpecialFolderKind.Sent);
                if (tagged != null) return (tagged, true, false);
                continue;
            }

            // Tagged in the LIST reply.
            var byTag = listed.FirstOrDefault(f => KindFromAttributes(f.Attributes) == kind);
            if (byTag != null) return (byTag, true, false);

            // Named, for a folder with no tag of its own.
            if (TryNearestByName(listed, kind, Describe, out var byName)) return (byName, true, true);
        }
        return (null, true, false);
    }

    /// <summary>What <see cref="OwnStandardFolders"/> and the name rule need to know of a listed folder.</summary>
    internal readonly record struct ListedFolder(string FullName, string Name, FolderAttributes Attributes, char Separator);

    private static ListedFolder Describe(IMailFolder f) => new(f.FullName, f.Name, f.Attributes, f.DirectorySeparator);

    /// <summary>
    /// The untagged folder named as <paramref name="kind"/> that the account uses when nothing is
    /// tagged that kind: by its own leaf name, never a split of the full name ("Projects.Trash" on a
    /// "/" server is not Trash); nearest the top first, so a top-level "Trash" wins over one inside
    /// another folder; then in the order the names are listed in KindFromName, so "Trash" wins over
    /// "Deleted Messages" whatever order the server lists them in. Between two folders of the same
    /// name at the same depth ("Projects/Spam", "Clients/Spam"), the first listed wins.
    /// </summary>
    private static bool TryNearestByName<T>(IEnumerable<T> folders, SpecialFolderKind kind, Func<T, ListedFolder> describe, out T chosen)
    {
        var ordered = folders
            .Select(f => (Folder: f, D: describe(f)))
            .Where(x => KindFromAttributes(x.D.Attributes) == SpecialFolderKind.None && KindFromName(x.D.Name) == kind)
            .OrderBy(x => x.D.Separator == '\0' ? 0 : x.D.FullName.Count(c => c == x.D.Separator))
            .ThenBy(x => NamePreference(x.D.Name));
        foreach (var x in ordered)
        {
            chosen = x.Folder;
            return true;
        }
        chosen = default!;
        return false;
    }

    /// <summary>
    /// The account's own standard folders among <paramref name="folders"/>, by full name: every
    /// folder the server tags for a use (Sent, Drafts, Trash, Junk, Archive, Gmail's All Mail,
    /// Important and Starred), and, for a kind no folder is tagged as, the one folder the account
    /// uses as that kind by its name (<see cref="TryNearestByName"/>, the rule Delete, draft save and
    /// the Sent copy go by). A folder that only shares a standard folder's name, such as
    /// "Clients/Archive" or a second "Deleted Messages", is not one of them (#1281): Delete Folder
    /// and Rename act on it like any folder of the user's. MailKit carries a SPECIAL-USE server's
    /// tags on every folder from its login LIST.
    /// </summary>
    internal static HashSet<string> OwnStandardFolders(IReadOnlyCollection<ListedFolder> folders) =>
        OwnStandardFolders(folders, specialUse: []);

    /// <summary>
    /// <see cref="OwnStandardFolders(IReadOnlyCollection{ListedFolder})"/> on a connection: the
    /// listed folders, plus the folders a SPECIAL-USE server named for each use at login, which
    /// <see cref="FindSpecialFolderOrSayAsync"/> asks first, in case a plain LIST left the tags out.
    /// </summary>
    private static HashSet<string> OwnStandardFolders(ImapClient client, IEnumerable<IMailFolder> listed)
    {
        var specialUse = new List<string>();
        if (client.Capabilities.Contains(ImapCapability.SpecialUse) || client.Capabilities.Contains(ImapCapability.XList))
        {
            foreach (var sf in new[] { SpecialFolder.Trash, SpecialFolder.Sent, SpecialFolder.Drafts, SpecialFolder.Junk,
                                       SpecialFolder.Archive, SpecialFolder.All, SpecialFolder.Important, SpecialFolder.Flagged })
            {
                if (client.GetFolder(sf) is { } tagged) specialUse.Add(tagged.FullName);
            }
        }
        return OwnStandardFolders(
            listed.Where(f => (f.Attributes & (FolderAttributes.NonExistent | FolderAttributes.NoSelect)) == 0)
                  .Select(Describe).ToList(),
            specialUse);
    }

    private static HashSet<string> OwnStandardFolders(IReadOnlyCollection<ListedFolder> folders, IEnumerable<string> specialUse)
    {
        var own = new HashSet<string>(specialUse, StringComparer.Ordinal);
        foreach (var f in folders)
            if (KindFromAttributes(f.Attributes) != SpecialFolderKind.None) own.Add(f.FullName);

        foreach (var kind in new[] { SpecialFolderKind.Trash, SpecialFolderKind.Junk, SpecialFolderKind.Sent,
                                     SpecialFolderKind.Drafts, SpecialFolderKind.Archive })
        {
            if (folders.Any(f => KindFromAttributes(f.Attributes) == kind)) continue;
            if (TryNearestByName(folders, kind, f => f, out var chosen)) own.Add(chosen.FullName);
        }
        return own;
    }

    private static SpecialFolderKind ToKind(SpecialFolder sf) => sf switch
    {
        SpecialFolder.Trash  => SpecialFolderKind.Trash,
        SpecialFolder.Junk   => SpecialFolderKind.Junk,
        SpecialFolder.Sent   => SpecialFolderKind.Sent,
        SpecialFolder.Drafts => SpecialFolderKind.Drafts,
        _                    => SpecialFolderKind.None
    };

    /// <summary>
    /// The folder list <see cref="FindSpecialFolderAsync"/> chooses from, remembered per connection.
    /// Without it every delete, send and draft save listed every folder. Weak keys, so an entry goes
    /// with its connection; cleared whenever this service creates, deletes, renames or moves a
    /// folder, and for one connection when the server refuses a command on a folder it chose.
    /// </summary>
    private static readonly ConditionalWeakTable<ImapClient, IReadOnlyList<IMailFolder>> ListedSpecialFolders = new();

    /// <summary>
    /// Raised by every <see cref="ForgetListedSpecialFolders()"/>, so a LIST that was already running
    /// on another connection when the folders changed does not store the list from before the change.
    /// </summary>
    private static int _listedSpecialFoldersGeneration;

    /// <summary>Forget every connection's remembered folder list, after the folder list changed.</summary>
    internal static void ForgetListedSpecialFolders()
    {
        Interlocked.Increment(ref _listedSpecialFoldersGeneration);
        ListedSpecialFolders.Clear();
    }

    /// <summary>
    /// Forget what this connection remembered, after the server refused a command on a special
    /// folder: it may have been renamed or deleted elsewhere, in webmail or another program. The
    /// next lookup lists the folders again instead of failing the same way for the rest of the
    /// connection's life.
    /// </summary>
    private static void ForgetListedSpecialFolders(ImapClient client) => ListedSpecialFolders.Remove(client);

    private static bool IsFolderRefusal(Exception ex) => ex is ImapCommandException or FolderNotFoundException;

    /// <summary>
    /// The selectable folders in the namespace the folder tree lists (<see cref="GetFoldersAsync"/>),
    /// remembered per connection. Null when the server would not list them: a cancellation or a
    /// dropped connection propagates (a timed-out draft save is not a missing Drafts folder, #781),
    /// and any other failure is logged and not remembered.
    /// </summary>
    private static async Task<IReadOnlyList<IMailFolder>?> ListFoldersForSpecialUseAsync(ImapClient client, CancellationToken ct)
    {
        if (ListedSpecialFolders.TryGetValue(client, out var remembered)) return remembered;
        if (client.PersonalNamespaces.Count == 0) return null;

        var generation = Volatile.Read(ref _listedSpecialFoldersGeneration);
        try
        {
            var all = await client.GetFoldersAsync(client.PersonalNamespaces[0], cancellationToken: ct);
            IReadOnlyList<IMailFolder> selectable = all
                .Where(f => (f.Attributes & (FolderAttributes.NonExistent | FolderAttributes.NoSelect)) == 0)
                .ToList();
            // Used for this lookup either way, but kept only if no folder changed while it ran. Checked
            // again after storing, since a change can land between the check and the store.
            if (Volatile.Read(ref _listedSpecialFoldersGeneration) == generation)
            {
                ListedSpecialFolders.AddOrUpdate(client, selectable);
                if (Volatile.Read(ref _listedSpecialFoldersGeneration) != generation)
                    ListedSpecialFolders.Remove(client);
            }
            return selectable;
        }
        catch (Exception ex) when (ex is not OperationCanceledException && !IsConnectionDrop(ex))
        {
            LogService.Log($"Special folder lookup: could not list the folders: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Every picture part with a Content-ID — what an HTML body shows as <c>cid:</c> — as metadata
    /// for a later download by part specifier (#729). Wherever it sits: usually inside
    /// multipart/related, which <see cref="CollectAttachments"/> deliberately skips.
    /// </summary>
    internal static List<AttachmentModel> ExtractInlineImages(BodyPart? body)
    {
        var result = new List<AttachmentModel>();
        void Walk(BodyPart? part)
        {
            switch (part)
            {
                case BodyPartMultipart multi:
                    foreach (var child in multi.BodyParts) Walk(child);
                    break;
                case BodyPartBasic basic when !string.IsNullOrEmpty(basic.ContentId)
                        && basic.ContentType.MediaType.Equals("image", StringComparison.OrdinalIgnoreCase):
                    result.Add(new AttachmentModel
                    {
                        FileName      = basic.ContentDisposition?.FileName ?? basic.ContentType.Name ?? "image",
                        ContentType   = basic.ContentType.MimeType,
                        FileSize      = (long)basic.Octets,
                        PartSpecifier = basic.PartSpecifier,
                        ContentId     = basic.ContentId.Trim('<', '>'),
                    });
                    break;
            }
        }
        Walk(body);
        return result;
    }

    private static List<AttachmentModel> ExtractAttachments(BodyPart? body)
    {
        var result = new List<AttachmentModel>();
        if (body != null) CollectAttachments(body, result);
        return result;
    }

    private static void CollectAttachments(BodyPart part, List<AttachmentModel> result)
    {
        if (part is BodyPartMultipart multi)
        {
            // Skip alternative (body variants) and related (inline images) — recurse into everything else
            var subtype = multi.ContentType.MediaSubtype;
            if (subtype.Equals("alternative", StringComparison.OrdinalIgnoreCase) ||
                subtype.Equals("related",     StringComparison.OrdinalIgnoreCase))
                return;
            foreach (var child in multi.BodyParts)
                CollectAttachments(child, result);
        }
        else if (part is BodyPartBasic basic)
        {
            var disposition = basic.ContentDisposition?.Disposition ?? string.Empty;
            var fileName    = basic.ContentDisposition?.FileName ?? basic.ContentType.Name;

            bool isExplicit = disposition.Equals("attachment", StringComparison.OrdinalIgnoreCase);
            bool isTextBody = basic is BodyPartText bt &&
                              (bt.ContentType.MediaSubtype.Equals("plain", StringComparison.OrdinalIgnoreCase) ||
                               bt.ContentType.MediaSubtype.Equals("html",  StringComparison.OrdinalIgnoreCase));

            if (isExplicit || (!isTextBody && !string.IsNullOrEmpty(fileName)))
            {
                result.Add(new AttachmentModel
                {
                    FileName      = fileName ?? $"attachment.{basic.ContentType.MediaSubtype}",
                    ContentType   = basic.ContentType.MimeType,
                    FileSize      = (long)basic.Octets,
                    PartSpecifier = basic.PartSpecifier,
                });
            }
        }
    }

    private static BodyPart? FindBodyPartBySpecifier(BodyPart? part, string specifier)
    {
        if (part == null) return null;
        if (part.PartSpecifier == specifier) return part;
        if (part is BodyPartMultipart multi)
            foreach (var child in multi.BodyParts)
            {
                var found = FindBodyPartBySpecifier(child, specifier);
                if (found != null) return found;
            }
        return null;
    }

    /// <summary>
    /// Finds the first text/calendar body part in the MIME tree, if any.
    /// Returns null if no calendar part is present.
    /// </summary>
    private static BodyPart? FindCalendarPart(BodyPart? part)
    {
        if (part == null) return null;
        if (part is BodyPartBasic basic &&
            basic.ContentType.MediaType.Equals("text", StringComparison.OrdinalIgnoreCase) &&
            basic.ContentType.MediaSubtype.Equals("calendar", StringComparison.OrdinalIgnoreCase))
            return part;
        if (part is BodyPartMultipart multi)
            foreach (var child in multi.BodyParts)
            {
                var found = FindCalendarPart(child);
                if (found != null) return found;
            }
        return null;
    }

    /// <summary>Shared with <see cref="Pop3MailService"/>: the message list shows both backends'
    /// messages side by side, so the preview text has to be built the same way in both.</summary>
    internal static string ExtractPreviewLines(string text, int maxLines) =>
        Helpers.HtmlPreview.FirstLines(text, maxLines);

    // #613: top-level folders Exchange creates that are not the user's mail. Calendar, Contacts and
    // Tasks report their items over IMAP but cannot be opened as mail; Suggested Contacts and
    // Journal hold non-mail items too. Outbox, Sync Issues and Conversation History are mailbox
    // housekeeping rather than mail (QuickMail has its own Outbox). Notes and RSS Feeds open like
    // mail and are deliberately left visible. RFC 6154 has no special-use flag for any of these, so
    // the name is all there is. Only the top-level segment is matched, where Exchange puts these
    // folders: a user's "Inbox/Notes" is theirs and stays. A user could still make a top-level mail
    // folder with one of these names in a mailbox that lacks the default one, and it would be hidden
    // too. The names are English; a mailbox in another language keeps showing its translated ones.
    private static readonly HashSet<string> ExchangeNonMailFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Calendar", "Contacts", "Suggested Contacts", "Tasks", "Journal", "Conversation History",
        "Sync Issues", "Outbox",
    };

    // Hosts that serve Exchange Online and Outlook.com over IMAP.
    private static readonly string[] MicrosoftImapHosts =
        ["outlook.office365.com", "outlook.office.com", "imap-mail.outlook.com", "imap.outlook.com"];

    /// <summary>
    /// Whether this IMAP account is an Exchange Online or Outlook.com mailbox — the only servers whose
    /// folder list is filtered by <see cref="IsExchangeNonMailFolder"/>, so a folder called "Calendar"
    /// on any other server is left alone.
    /// </summary>
    internal static bool IsMicrosoftImapAccount(AccountModel account)
    {
        if (account.AuthType == AuthType.OAuth2Microsoft) return true;
        var host = account.ImapHost?.Trim().TrimEnd('.');
        return !string.IsNullOrEmpty(host)
            && MicrosoftImapHosts.Any(h => string.Equals(host, h, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// True for a folder under one of Exchange's non-mail top-level folders, or that folder itself
    /// (<c>Calendar</c>, <c>Calendar/Birthdays</c>, <c>Sync Issues/Conflicts</c>).
    /// </summary>
    internal static bool IsExchangeNonMailFolder(string fullName, char separator)
    {
        if (string.IsNullOrEmpty(fullName)) return false;
        var top = separator == '\0' ? fullName : fullName.Split(separator)[0];
        return ExchangeNonMailFolders.Contains(top);
    }

    private static bool IsExcludedFromAllMail(FolderAttributes attrs, string leafName)
    {
        var kind = GetSpecialFolderKind(attrs, leafName);
        return kind is SpecialFolderKind.Trash or SpecialFolderKind.Junk
                    or SpecialFolderKind.Sent  or SpecialFolderKind.Drafts;
    }

    /// <summary>
    /// What a folder is, by its LIST tag first and its name second. The one rule both the folder tree
    /// and <see cref="FindSpecialFolderAsync"/> go by, so an action uses a folder the tree shows as
    /// that kind (#1211). Takes the folder's own name (<see cref="IMailFolder.Name"/>), not its path.
    /// </summary>
    internal static SpecialFolderKind GetSpecialFolderKind(FolderAttributes attrs, string leafName)
    {
        var byTag = KindFromAttributes(attrs);
        return byTag != SpecialFolderKind.None ? byTag : KindFromName(leafName);
    }

    private static SpecialFolderKind KindFromAttributes(FolderAttributes attrs)
    {
        if ((attrs & FolderAttributes.Trash)  != 0) return SpecialFolderKind.Trash;
        if ((attrs & FolderAttributes.Junk)   != 0) return SpecialFolderKind.Junk;
        if ((attrs & FolderAttributes.Sent)   != 0) return SpecialFolderKind.Sent;
        if ((attrs & FolderAttributes.Drafts) != 0) return SpecialFolderKind.Drafts;
        if ((attrs & FolderAttributes.Archive) != 0) return SpecialFolderKind.Archive;
        // Gmail virtual folders (\All, \Important, \Flagged). Recognized so the deduplicator can
        // deprioritize them as the representative copy. Not excluded from sync — [Gmail]/All Mail
        // is the sole home of archived mail.
        if ((attrs & FolderAttributes.All)       != 0) return SpecialFolderKind.AllMail;
        if ((attrs & FolderAttributes.Important) != 0) return SpecialFolderKind.Important;
        if ((attrs & FolderAttributes.Flagged)   != 0) return SpecialFolderKind.Starred;
        return SpecialFolderKind.None;
    }

    /// <summary>Name-based fallback for servers that don't tag their folders (e.g. Courier IMAP).</summary>
    /// <param name="leafName">
    /// The folder's own name, as MailKit gives it (<see cref="IMailFolder.Name"/>), not its full
    /// path: "Projects.Trash" on a server that separates with "/" is a folder called that, not Trash.
    /// </param>
    internal static SpecialFolderKind KindFromName(string leafName)
    {
        foreach (var (name, kind) in SpecialFolderNames)
            if (leafName.Equals(name, StringComparison.OrdinalIgnoreCase)) return kind;
        return SpecialFolderKind.None;
    }

    /// <summary>
    /// The names a folder is recognised by when its server tags none, most preferred first within
    /// each kind: when a server has both a "Trash" and a "Deleted Messages", Delete uses "Trash".
    /// </summary>
    private static readonly (string Name, SpecialFolderKind Kind)[] SpecialFolderNames =
    [
        ("Trash",            SpecialFolderKind.Trash),
        ("Deleted Messages", SpecialFolderKind.Trash),
        ("Deleted Items",    SpecialFolderKind.Trash),
        ("Junk",             SpecialFolderKind.Junk),
        ("Spam",             SpecialFolderKind.Junk),
        ("Sent",             SpecialFolderKind.Sent),
        ("Sent Messages",    SpecialFolderKind.Sent),   // iCloud's and Apple Mail's name (#149)
        ("Drafts",           SpecialFolderKind.Drafts),
        ("Archive",          SpecialFolderKind.Archive),
        ("Archived",         SpecialFolderKind.Archive),
    ];

    private static int NamePreference(string leafName) =>
        Array.FindIndex(SpecialFolderNames, n => leafName.Equals(n.Name, StringComparison.OrdinalIgnoreCase));

    private static readonly string[] _mailingListHeaders = { "List-Id" };

    /// <summary>Shared with <see cref="Pop3MailService"/>, which reads the same header off a
    /// downloaded <c>MimeMessage</c> so a QuickMail-authored draft reopens in the mode it was
    /// written in whichever backend fetched it.</summary>
    internal static ComposeMode ParseComposeMode(string? header) => header?.ToLowerInvariant() switch
    {
        "markdown" => ComposeMode.Markdown,
        "html"     => ComposeMode.Html,
        _          => ComposeMode.PlainText,
    };

    /// <summary>
    /// Raw text of the first text/calendar body part of a downloaded message, or null when it carries
    /// no invite. Feeds <see cref="PopulateCalendar"/>. Lives here, next to it, because both backends
    /// that hold a whole <see cref="MimeMessage"/> need exactly this query: POP3 (every message it
    /// downloads) and Graph (meeting messages, whose JSON never surfaces the MIME part, so it fetches
    /// $value and re-parses).
    /// </summary>
    internal static string? FindCalendarText(MimeMessage message) =>
        message.BodyParts
            .OfType<TextPart>()
            .FirstOrDefault(p => p.ContentType.IsMimeType("text", "calendar"))?.Text;

    public Task PermanentlyDeleteBatchAsync(Guid accountId, string folderName, IList<string> messageIds, CancellationToken ct = default) =>
        // Retry once on a fresh connection if the pooled one was silently dropped (issue #311).
        ExecuteWithReconnectAsync(accountId, ImapLeasePriority.Foreground, async (client, token) =>
        {
            var folder = await client.GetFolderAsync(folderName, token);
            await folder.OpenAsync(FolderAccess.ReadWrite, token);
            try
            {
                var uidList = messageIds.Select(ToUid).ToList();
                await folder.AddFlagsAsync(uidList, MessageFlags.Deleted, true, token);
                // Only these messages where the server allows it (UID EXPUNGE). A plain EXPUNGE also
                // removes anything another client marked \Deleted, which mattered little in Trash and
                // matters in an Inbox, where this now runs for accounts with no Trash (#999).
                if (client.Capabilities.Contains(ImapCapability.UidPlus))
                    await folder.ExpungeAsync(uidList, token);
                else
                    await folder.ExpungeAsync(token);
            }
            finally { await folder.CloseAsync(false, token); }
        }, ct);

    public async Task NoOpAsync(Guid accountId, CancellationToken ct = default)
    {
        if (!_pools.ContainsKey(accountId)) return;
        try
        {
            using var lease = await RentClientAsync(accountId, ImapLeasePriority.Background, ct);
            await lease.Client.NoOpAsync(ct);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            // Pool will discard the dead client on Return via IsClientUsable; just log.
            LogService.Log($"NoOp failed for {accountId}: {ex.GetType().Name}");
        }
    }

    public async Task<int> CountTrashMessagesAsync(Guid accountId, CancellationToken ct = default)
    {
        // Throws rather than answering 0 when it can't look: the caller takes 0 as proof the trash is
        // empty, and a dead connection is the usual reason it's asking.
        using var lease = await RentClientAsync(accountId, ImapLeasePriority.Background, ct);
        var client = lease.Client;
        var trashFolder = await FindSpecialFolderAsync(client, ct, SpecialFolder.Trash)
            ?? throw new TrashFolderNotFoundException();
        return await CountAllAsync(trashFolder, ct);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopWatchers();
        foreach (var pool in _pools.Values)
            pool.Dispose();
        _pools.Clear();
        GC.SuppressFinalize(this);
    }
}

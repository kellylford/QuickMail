using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using QuickMail.Models;

namespace QuickMail.Services;

/// <summary>
/// See <see cref="IOutboxService"/>. Rows live in the local store; this class owns the drain: one at
/// a time, oldest first, each item marked Sending while it is worked on so the Outbox folder shows
/// progress, and each failure classified through <see cref="ConnectionFailure"/> so a dead network
/// keeps a row pending with backoff while a server rejection parks it as Failed for the user.
/// </summary>
public sealed class OutboxService : IOutboxService, IDisposable
{
    private static readonly TimeSpan SendTimeout       = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan DraftTimeout      = TimeSpan.FromSeconds(30);
    // Room for the looks in Sent for the server's own copy (#811) on top of the append itself.
    private static readonly TimeSpan SentAppendTimeout = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan TrashTimeout      = TimeSpan.FromSeconds(15);
    private const int MaxBackoffMinutes = 32;

    /// <summary>
    /// How long a reconnect signal is held before the drain starts, so several accounts returning
    /// together start one drain rather than one each. Settable so tests do not wait on the clock.
    /// </summary>
    internal TimeSpan ReconnectDebounce { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>The most recently scheduled reconnect drain, for tests to await instead of polling.</summary>
    internal Task? LastReconnectFlush { get; private set; }

    private readonly ILocalStoreService _store;
    private readonly IMailService _mail;
    private readonly ISendMailService _send;
    private readonly IAccountService _accounts;
    private readonly ICredentialService _credentials;
    private readonly IConnectivityService? _connectivity;
    private readonly bool _onlineMode;

    private readonly SemaphoreSlim _drain = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly HashSet<string> _held = new(StringComparer.Ordinal);
    private readonly object _heldGate = new();
    private CancellationTokenSource? _reconnectDebounce;
    private bool _staleRowsReset;
    private bool _disposed;

    public OutboxService(
        ILocalStoreService store,
        IMailService mail,
        ISendMailService send,
        IAccountService accounts,
        ICredentialService credentials,
        IConnectivityService? connectivity,
        bool onlineMode)
    {
        _store        = store;
        _mail         = mail;
        _send         = send;
        _accounts     = accounts;
        _credentials  = credentials;
        _connectivity = connectivity;
        _onlineMode   = onlineMode;

        if (_connectivity != null)
        {
            _connectivity.OnlineChanged        += OnOnlineChanged;
            _connectivity.AccountOnlineChanged += OnAccountOnlineChanged;
        }
    }

    public bool IsAvailable => !_onlineMode;

    public event Action? Changed;
    public event Action<OutboxFlushResult>? FlushCompleted;

    // ── Enqueue ─────────────────────────────────────────────────────────────────

    public Task<string> EnqueueDraftAsync(ComposeModel compose, Guid accountId, string? existingId, CancellationToken ct = default)
        => EnqueueAsync(compose, accountId, existingId, OutboxKind.Draft, ct);

    public Task<string> EnqueueSendAsync(ComposeModel compose, Guid accountId, string? existingId, CancellationToken ct = default)
        => EnqueueAsync(compose, accountId, existingId, OutboxKind.Send, ct);

    private async Task<string> EnqueueAsync(ComposeModel compose, Guid accountId, string? existingId, OutboxKind kind, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(compose);
        ThrowIfUnavailable();
        ct.ThrowIfCancellationRequested();

        OutboxItem? item = null;
        if (!string.IsNullOrEmpty(existingId))
            item = await _store.LoadOutboxItemAsync(existingId);

        // A replaced row keeps its id and creation time; everything else is re-derived from the
        // compose so the listing never shows a stale subject. State resets to Pending: a Failed row
        // the user reopened, edited and saved again deserves a fresh attempt.
        item ??= new OutboxItem { Id = OutboxItem.NewId(), CreatedUtc = DateTimeOffset.UtcNow };
        item.AccountId       = accountId;
        item.Kind            = kind;
        item.State           = OutboxState.Pending;
        item.Attempts        = 0;
        item.LastError       = null;
        item.NextAttemptUtc  = null;
        item.ReplaceDraftId  = string.IsNullOrEmpty(compose.DraftMessageId) ? null : compose.DraftMessageId;
        item.DraftFolderName = compose.DraftFolderName;
        item.Subject         = compose.Subject ?? string.Empty;
        item.To              = compose.To ?? string.Empty;
        item.Cc              = compose.Cc ?? string.Empty;
        item.Bcc             = compose.Bcc ?? string.Empty;

        await _store.UpsertOutboxItemAsync(item, compose);
        RaiseChanged();
        return item.Id;
    }

    // ── Hold ────────────────────────────────────────────────────────────────────

    public void Hold(string id)
    {
        if (string.IsNullOrEmpty(id)) return;
        lock (_heldGate) _held.Add(id);
    }

    public void Release(string id)
    {
        if (string.IsNullOrEmpty(id)) return;
        lock (_heldGate) _held.Remove(id);
    }

    private bool IsHeld(string id)
    {
        lock (_heldGate) return _held.Contains(id);
    }

    // ── Read / remove ───────────────────────────────────────────────────────────

    public async Task<IReadOnlyList<OutboxItem>> ListAsync(CancellationToken ct = default)
    {
        if (!IsAvailable) return [];
        return await _store.LoadOutboxItemsAsync();
    }

    public Task<OutboxItem?> GetAsync(string id, CancellationToken ct = default)
        => IsAvailable ? _store.LoadOutboxItemAsync(id) : Task.FromResult<OutboxItem?>(null);

    public Task<ComposeModel?> LoadComposeAsync(string id, CancellationToken ct = default)
        => IsAvailable ? _store.LoadOutboxComposeAsync(id) : Task.FromResult<ComposeModel?>(null);

    public async Task<bool> RemoveAsync(string id, CancellationToken ct = default)
    {
        if (!IsAvailable) return false;
        var existed = await _store.LoadOutboxItemAsync(id) != null;
        await _store.DeleteOutboxItemAsync(id);
        Release(id);
        if (existed) RaiseChanged();
        return existed;
    }

    public Task<int> CountAsync(CancellationToken ct = default)
        => IsAvailable ? _store.CountOutboxItemsAsync() : Task.FromResult(0);

    // ── Drain ───────────────────────────────────────────────────────────────────

    public Task<OutboxFlushResult> FlushAsync(bool force = false, CancellationToken ct = default)
        => FlushCoreAsync(null, force, ct);

    public Task<OutboxFlushResult> FlushAccountAsync(Guid accountId, bool force = false, CancellationToken ct = default)
        => FlushCoreAsync(accountId, force, ct);

    private async Task<OutboxFlushResult> FlushCoreAsync(Guid? onlyAccount, bool force, CancellationToken ct)
    {
        if (!IsAvailable || _disposed) return OutboxFlushResult.Nothing;

        // A drain already running will pick up anything eligible; a second one would race it for
        // the same rows. Report that this call did nothing rather than queue behind it.
        if (!await _drain.WaitAsync(0, ct))
            return OutboxFlushResult.Nothing with { Skipped = 1 };

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token, ct);
        var token = linked.Token;
        int sent = 0, drafts = 0, failed = 0, failedSends = 0, skipped = 0, deferred = 0, awaitingSignIn = 0;
        var touched = false;
        var revocationNotChecked = false;
        try
        {
            var items = await _store.LoadOutboxItemsAsync();

            // A row still marked Sending when no drain has run this session was interrupted by a
            // crash or an exit mid-send; nothing will ever finish it. Give it back to the queue.
            if (!_staleRowsReset)
            {
                _staleRowsReset = true;
                foreach (var stale in items.Where(i => i.State == OutboxState.Sending))
                {
                    stale.State = OutboxState.Pending;
                    await _store.UpdateOutboxStateAsync(stale.Id, OutboxState.Pending, stale.Attempts, stale.LastError, null);
                    touched = true;
                }
            }

            var now = DateTimeOffset.UtcNow;
            // Oldest first, so messages leave in the order they were written.
            foreach (var item in Enumerable.Reverse(items))
            {
                token.ThrowIfCancellationRequested();
                if (onlyAccount.HasValue && item.AccountId != onlyAccount.Value) continue;
                if (!IsEligible(item, now, force)) { skipped++; continue; }

                touched = true;
                var outcome = await ProcessOneAsync(item, force, token);
                switch (outcome)
                {
                    case Outcome.Sent:          sent++;     break;
                    case Outcome.DraftUploaded: drafts++;   break;
                    case Outcome.Failed:
                        failed++;
                        if (item.Kind == OutboxKind.Send) failedSends++;
                        break;
                    case Outcome.Deferred:
                        deferred++;
                        revocationNotChecked |= item.LastError == CertificateRevocation.ShortSentence;
                        break;
                    case Outcome.AwaitingSignIn: awaitingSignIn++; break;
                    default:                    skipped++;  break;
                }
            }
        }
        finally
        {
            _drain.Release();
        }

        var result = new OutboxFlushResult(sent, drafts, failed, skipped, deferred, awaitingSignIn, failedSends, revocationNotChecked);
        if (touched) RaiseChanged();
        if (result.Any)
        {
            try { FlushCompleted?.Invoke(result); }
            catch (Exception ex) { LogService.Log("Outbox: FlushCompleted handler", ex); }
        }
        return result;
    }

    private bool IsEligible(OutboxItem item, DateTimeOffset now, bool force)
    {
        // A row open in a compose window belongs to the user until that window closes: sending it
        // now would send stale content and then delete the edit they are making.
        if (IsHeld(item.Id)) return false;
        if (force) return item.State != OutboxState.Sending;
        if (item.State != OutboxState.Pending) return false;
        if (item.NextAttemptUtc is { } next && next > now) return false;
        if (_connectivity != null && !_connectivity.IsAccountOnline(item.AccountId)) return false;
        return true;
    }

    private enum Outcome { Sent, DraftUploaded, Failed, Deferred, AwaitingSignIn, Vanished }

    private async Task<Outcome> ProcessOneAsync(OutboxItem item, bool force, CancellationToken token)
    {
        var compose = await _store.LoadOutboxComposeAsync(item.Id);
        if (compose == null) return Outcome.Vanished;

        await _store.UpdateOutboxStateAsync(item.Id, OutboxState.Sending, item.Attempts, item.LastError, null);
        RaiseChanged();

        try
        {
            if (item.Kind == OutboxKind.Draft)
            {
                await UploadDraftAsync(item, compose, token);
                await FinishRowAsync(item, "draft uploaded");
                return Outcome.DraftUploaded;
            }

            await SendAsync(item, compose, token);
            await FinishRowAsync(item, "message sent");
            return Outcome.Sent;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Shutdown or the caller gave up: leave the row exactly as it was.
            await _store.UpdateOutboxStateAsync(item.Id, OutboxState.Pending, item.Attempts, item.LastError, item.NextAttemptUtc);
            throw;
        }
        catch (InteractiveSignInRequiredException ex)
        {
            // Nothing was sent: the account (for a shared mailbox, the account it belongs to) needs
            // the user to sign in, which a drain must never prompt for (#206). That is not a strike
            // against the row, and backing off would only delay it: leave it waiting, and the drain
            // that follows the account connecting again sends it (#614).
            await _store.UpdateOutboxStateAsync(item.Id, OutboxState.Pending, item.Attempts, OutboxItem.AwaitingSignInReason, null);
            LogService.Log($"Outbox: {item.Kind} {item.Id} waiting for a sign-in: {ex.Message}");
            return Outcome.AwaitingSignIn;
        }
        catch (PermanentOutboxFailure ex)
        {
            await _store.UpdateOutboxStateAsync(item.Id, OutboxState.Failed, item.Attempts + 1, ex.Message, null);
            LogService.Log($"Outbox: {item.Kind} {item.Id} failed permanently: {ex.Message}");
            return Outcome.Failed;
        }
        catch (Exception ex)
        {
            if (ConnectionFailure.IsConnectionFailure(ex, token))
            {
                item.LastError = CertificateRevocation.IsCause(ex) ? CertificateRevocation.ShortSentence : ex.Message;
                if (force)
                {
                    // The user asked and the network was not there. That is not a strike against the
                    // row: leave the automatic schedule exactly as it was.
                    await _store.UpdateOutboxStateAsync(item.Id, OutboxState.Pending, item.Attempts, item.LastError, item.NextAttemptUtc);
                    LogService.Log($"Outbox: {item.Kind} {item.Id} still unreachable on a manual drain", ex);
                    return Outcome.Deferred;
                }
                var attempts = item.Attempts + 1;
                var next = DateTimeOffset.UtcNow + Backoff(attempts);
                await _store.UpdateOutboxStateAsync(item.Id, OutboxState.Pending, attempts, item.LastError, next);
                LogService.Log($"Outbox: {item.Kind} {item.Id} deferred (attempt {attempts}, next {next:u})", ex);
                return Outcome.Deferred;
            }

            await _store.UpdateOutboxStateAsync(item.Id, OutboxState.Failed, item.Attempts + 1, ex.Message, null);
            LogService.Log($"Outbox: {item.Kind} {item.Id} failed", ex);
            return Outcome.Failed;
        }
    }

    /// <summary>
    /// Removes the row the server now holds — unless a newer save replaced it while the drain was
    /// working (the row is no longer marked Sending). Then the new content stays queued for the
    /// next drain rather than being deleted on the strength of the old content having gone out.
    /// </summary>
    private async Task FinishRowAsync(OutboxItem item, string what)
    {
        var current = await _store.LoadOutboxItemAsync(item.Id);
        if (current != null && current.State != OutboxState.Sending)
        {
            LogService.Log($"Outbox: {what} for {item.Id}, but the row was rewritten meanwhile; keeping the newer copy queued");
            return;
        }
        await _store.DeleteOutboxItemAsync(item.Id);
        LogService.Log($"Outbox: {what} ({item.Id})");
    }

    private async Task UploadDraftAsync(OutboxItem item, ComposeModel compose, CancellationToken token)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
        cts.CancelAfter(DraftTimeout);

        var folder = item.DraftFolderName ?? await _mail.FindDraftsFolderNameAsync(item.AccountId, cts.Token);
        if (folder == null)
            throw new PermanentOutboxFailure("No Drafts folder found on this account.");

        compose.DraftMessageId  = item.ReplaceDraftId;
        compose.DraftFolderName = folder;
        await _mail.AppendDraftAsync(item.AccountId, compose, item.ReplaceDraftId, cts.Token);

        // Older copies the replaced one did not cover (#1349), removed as replacing a draft removes
        // it. After the append, so a failure leaves a duplicate, never no draft; and best effort, so
        // it cannot fail a row whose draft is already up.
        var older = SupersededIds(item, compose);
        if (older.Count == 0) return;
        try
        {
            using var delCts = CancellationTokenSource.CreateLinkedTokenSource(token);
            delCts.CancelAfter(TrashTimeout);
            await _mail.PermanentlyDeleteBatchAsync(item.AccountId, folder, older, delCts.Token);
        }
        catch (Exception ex)
        {
            LogService.Log($"Outbox: {item.Id} uploaded, but removing its older draft copies failed", ex);
        }
    }

    /// <summary>The superseded copies a row carries, without its own replace target.</summary>
    private static List<string> SupersededIds(OutboxItem item, ComposeModel compose) =>
        compose.SupersededDraftIds
            .Where(id => !string.IsNullOrEmpty(id) && !string.Equals(id, item.ReplaceDraftId, StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .ToList();

    private async Task SendAsync(OutboxItem item, ComposeModel compose, CancellationToken token)
    {
        var account = _accounts.LoadAccounts().FirstOrDefault(a => a.Id == item.AccountId)
            ?? throw new PermanentOutboxFailure("The account this message was written from no longer exists.");

        var password = _credentials.GetPassword(account.Id);
        if (string.IsNullOrEmpty(password) && account.AuthType == AuthType.Password)
            throw new PermanentOutboxFailure("No password stored for this account.");

        using (var cts = CancellationTokenSource.CreateLinkedTokenSource(token))
        {
            cts.CancelAfter(SendTimeout);
            await _send.SendAsync(compose, account, password, cts.Token);
        }

        // The same two best-effort steps ComposeViewModel.SendAsync performs after a live send:
        // file a copy in Sent, and trash the server draft this message grew out of. Neither can
        // un-send the message, so neither is allowed to fail the row. Not even a cancelled drain:
        // past this point the message is gone, and a row put back to Pending would be sent again —
        // a race that filing in Sent taking a few seconds (#811) would make easy to hit.
        try
        {
            using var sentCts = CancellationTokenSource.CreateLinkedTokenSource(token);
            sentCts.CancelAfter(SentAppendTimeout);
            await _mail.AppendToSentAsync(account.Id, compose, sentCts.Token);
        }
        catch (Exception ex)
        {
            LogService.Log($"Outbox: {item.Id} sent, but appending to Sent failed", ex);
        }

        if (string.IsNullOrEmpty(item.DraftFolderName)) return;
        // Every server copy of the draft (#1349): the one the row replaces and any older ones beside it.
        var drafts = SupersededIds(item, compose);
        if (!string.IsNullOrEmpty(item.ReplaceDraftId)) drafts.Insert(0, item.ReplaceDraftId);
        foreach (var draftId in drafts)
        {
            try
            {
                using var delCts = CancellationTokenSource.CreateLinkedTokenSource(token);
                delCts.CancelAfter(TrashTimeout);
                await _mail.MoveToTrashAsync(account.Id, item.DraftFolderName, draftId, delCts.Token);
            }
            catch (Exception ex)
            {
                LogService.Log($"Outbox: {item.Id} sent, but trashing its server draft failed", ex);
            }
        }
    }

    internal static TimeSpan Backoff(int attempts)
        => TimeSpan.FromMinutes(Math.Min(Math.Pow(2, Math.Max(1, attempts)), MaxBackoffMinutes));

    // ── Connectivity triggers ───────────────────────────────────────────────────

    private void OnOnlineChanged(bool online)
    {
        if (online) ScheduleReconnectFlush();
    }

    private void OnAccountOnlineChanged(Guid accountId, bool online)
    {
        if (online) ScheduleReconnectFlush();
    }

    // Several accounts coming back within a second or two would otherwise start several drains; the
    // first wins the semaphore and the rest report Skipped, which is harmless but noisy in the log.
    private void ScheduleReconnectFlush()
    {
        if (_disposed || !IsAvailable) return;
        var previous = Interlocked.Exchange(ref _reconnectDebounce, null);
        previous?.Cancel();
        previous?.Dispose();

        var cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _reconnectDebounce = cts;
        var debounce = ReconnectDebounce;
        LastReconnectFlush = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(debounce, cts.Token);
                await FlushAsync(force: false, cts.Token);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { LogService.Log("Outbox: flush after reconnect", ex); }
        });
    }

    // ── Plumbing ────────────────────────────────────────────────────────────────

    private void ThrowIfUnavailable()
    {
        if (!IsAvailable)
            throw new InvalidOperationException("The Outbox is not available in --online mode: there is no local store to keep the message in.");
    }

    private void RaiseChanged()
    {
        try { Changed?.Invoke(); }
        catch (Exception ex) { LogService.Log("Outbox: Changed handler", ex); }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_connectivity != null)
        {
            _connectivity.OnlineChanged        -= OnOnlineChanged;
            _connectivity.AccountOnlineChanged -= OnAccountOnlineChanged;
        }
        _lifetime.Cancel();
        _lifetime.Dispose();
        _reconnectDebounce?.Dispose();
        _drain.Dispose();
    }

    /// <summary>The server (or the account setup) has settled the matter; retrying will not help.</summary>
    private sealed class PermanentOutboxFailure : Exception
    {
        public PermanentOutboxFailure() { }
        public PermanentOutboxFailure(string message) : base(message) { }
        public PermanentOutboxFailure(string message, Exception innerException) : base(message, innerException) { }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using QuickMail.Models;

namespace QuickMail.Services;

/// <summary>
/// The newest known read state of each message marked read or unread here lately (#1416). One instance is
/// shared by everything that sends a mark or applies a fetched state.
///
/// <para>Two things could undo a mark. Opening a message marks it read without waiting for the server, and
/// an account has several connections, so an unread mark made straight after could reach the server first
/// and lose. <see cref="SendAsync"/> therefore sends the marks of one message in the order they were made;
/// other messages don't wait. And a fetch that asked the server before the mark landed carries the old
/// state, for as long as its caller holds it: All Inboxes holds one account's answer until the last account
/// has answered.</para>
///
/// <para>So nothing is corrected as it is fetched. Each fetched message carries when it was asked for
/// (<see cref="MailMessageSummary.ReadStateAskedAt"/>), and the message list and the local store ask here as
/// they apply it. Whichever is newer wins, the mark or the server's answer. A mark still on its way is newer
/// than any answer. A server answer asked for after the mark landed replaces it, so a message read since on
/// a phone still shows as read, and an older answer still held somewhere can't undo that either.</para>
///
/// <para>A mark that fails is forgotten: the server's state is then the true one, and the next sync shows it. A
/// send that never finishes fails when its time is up (<see cref="SendLimit"/>), so it can't hold up the marks
/// and moves behind it for good.</para>
/// </summary>
public sealed class ReadStateLedger
{
    /// <summary>How long a settled record is kept: far longer than any fetched list is held.</summary>
    private static readonly long KeepMilliseconds = (long)TimeSpan.FromHours(1).TotalMilliseconds;

    private sealed class Record(bool isRead)
    {
        public bool IsRead { get; } = isRead;
        /// <summary>When this became the server's state, on <see cref="_clock"/>; null while the mark is on its way.</summary>
        public long? SettledAt { get; set; }
        public long SettledTick { get; set; }
    }

    private readonly Lock _lock = new();
    private readonly Dictionary<(Guid AccountId, string Folder, string Id), Record> _records = [];
    private readonly Dictionary<(Guid AccountId, string Folder, string Id), Task> _lastSend = [];
    private long _clock;

    /// <summary>The longest a send of so many messages may take. A large batch is one request for each message
    /// on Microsoft Graph, so it gets longer.</summary>
    internal Func<int, TimeSpan> SendLimit { get; init; } = messages => TimeSpan.FromSeconds(60 + messages);

    /// <summary>The time to put on a question to the server, taken before asking it.</summary>
    public long AskNow() { lock (_lock) return ++_clock; }

    /// <summary>
    /// Records a mark at once, and sends it when every earlier mark on the same messages has finished,
    /// however it finished. Cancelling stops the wait; a later mark still doesn't pass the earlier one.
    /// </summary>
    /// <param name="send">Given a token that is also cancelled when the time is up. Throws
    /// <see cref="MarksNotSentException"/> when only some of the messages were marked.</param>
    public async Task SendAsync(Guid accountId, string folderName, IList<string> messageIds, bool isRead,
                                Func<CancellationToken, Task> send, CancellationToken ct = default)
    {
        var keys = messageIds.Distinct(StringComparer.Ordinal).Select(id => (accountId, folderName, id)).ToList();
        var record = new Record(isRead);
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task earlier;
        lock (_lock)
        {
            ForgetOldRecords();
            earlier = SendsUnderWay(keys);
            foreach (var key in keys)
            {
                _records[key] = record;
                _lastSend[key] = finished.Task;
            }
        }

        IEnumerable<string> notSent = messageIds;
        try
        {
            await earlier.WaitAsync(ct).ConfigureAwait(false);   // never faults: these are other calls' TaskCompletionSources
            await SendInTimeAsync(send, keys.Count, ct).ConfigureAwait(false);
            notSent = [];
        }
        catch (MarksNotSentException ex)
        {
            notSent = ex.MessageIds;
            throw;
        }
        finally
        {
            lock (_lock)
            {
                foreach (var id in notSent)
                    if (_records.TryGetValue((accountId, folderName, id), out var current) && ReferenceEquals(current, record))
                        _records.Remove((accountId, folderName, id));
                Settle(record);   // for the messages that were marked; nothing else refers to it now
            }
            if (earlier.IsCompleted) Finish();
            else _ = earlier.ContinueWith(_ => Finish(), CancellationToken.None,
                                          TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }

        void Finish()
        {
            lock (_lock)
                foreach (var key in keys)
                    if (_lastSend.TryGetValue(key, out var last) && ReferenceEquals(last, finished.Task))
                        _lastSend.Remove(key);
            finished.SetResult();
        }
    }

    private async Task SendInTimeAsync(Func<CancellationToken, Task> send, int messages, CancellationToken ct)
    {
        var limit = SendLimit(messages);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stop.CancelAfter(limit);
        var sending = send(stop.Token);
        try
        {
            await sending.WaitAsync(stop.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Told to stop, it usually does at once, and can then say which messages it had marked.
            var grace = TimeSpan.FromSeconds(5);
            await Task.WhenAny(sending, Task.Delay(limit < grace ? limit : grace, CancellationToken.None)).ConfigureAwait(false);
            if (sending.IsFaulted || sending.IsCompletedSuccessfully)
            {
                await sending.ConfigureAwait(false);
                return;
            }
            _ = sending.ContinueWith(t => LogService.Log("A read or unread mark failed after it was given up on", t.Exception!),
                CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            if (ct.IsCancellationRequested) throw;
            throw new TimeoutException($"Marking {messages} message(s) took longer than {limit.TotalSeconds:0.#}s.");
        }
    }

    /// <summary>
    /// Waits for marks still on their way to these messages, for at most <paramref name="atMost"/>: a move
    /// gives a message a new id, and a mark sent to the old one would be lost.
    /// </summary>
    public async Task WaitForSendsAsync(Guid accountId, string folderName, IList<string> messageIds, TimeSpan atMost, CancellationToken ct)
    {
        Task sends;
        lock (_lock)
        {
            if (_lastSend.Count == 0) return;
            sends = SendsUnderWay(messageIds.Select(id => (accountId, folderName, id)));
        }
        try
        {
            await sends.WaitAsync(atMost, ct).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            LogService.Log($"A read or unread mark in {folderName} was still being sent after {atMost.TotalSeconds:0.#}s; going on without it");
        }
    }

    /// <summary>The read state to use for a message, given one that was asked for at <paramref name="askedAt"/>
    /// (0 when that isn't known, as for a row from the local store).</summary>
    public bool Resolve(Guid accountId, string folderName, string messageId, bool isRead, long askedAt)
    {
        lock (_lock) return ResolveLocked((accountId, folderName, messageId), isRead, askedAt);
    }

    /// <summary><see cref="Resolve"/> for messages about to be shown.</summary>
    public void BringUpToDate(IEnumerable<MailMessageSummary> messages)
    {
        // Collected first: setting IsRead tells the window, which must not happen under the lock.
        List<MailMessageSummary> outdated;
        lock (_lock)
        {
            if (_records.Count == 0) return;
            outdated = messages
                .Where(m => ResolveLocked((m.AccountId, m.FolderName, m.MessageId), m.IsRead, m.ReadStateAskedAt) != m.IsRead)
                .ToList();
        }
        foreach (var m in outdated) m.IsRead = !m.IsRead;
    }

    /// <summary>The recorded state of a message, or null when it hasn't been marked here lately.</summary>
    public bool? RecordedStateOf(MailMessageSummary message)
    {
        lock (_lock)
            return _records.TryGetValue((message.AccountId, message.FolderName, message.MessageId), out var record) ? record.IsRead : null;
    }

    /// <summary>
    /// A state being set in the local store, and the one to write. A client-side rule's Mark as Unread is set there
    /// alone, so where there is a record it has to be brought into line, or it would put the older state back. A
    /// mark still on its way stands: a rule can be storing its own mark after the user made a newer one.
    /// </summary>
    public bool NoteLocalChange(Guid accountId, string folderName, string messageId, bool isRead)
    {
        lock (_lock)
        {
            var key = (accountId, folderName, messageId);
            if (!_records.TryGetValue(key, out var record)) return isRead;
            if (record.SettledAt is null) return record.IsRead;
            if (record.IsRead != isRead) Settle(_records[key] = new Record(isRead));
            return isRead;
        }
    }

    private bool ResolveLocked((Guid, string, string) key, bool isRead, long askedAt)
    {
        if (!_records.TryGetValue(key, out var record)) return isRead;
        if (record.SettledAt is not { } settledAt || askedAt < settledAt) return record.IsRead;
        // The server's own answer since. A new record, because one mark can cover many messages.
        _records[key] = new Record(isRead) { SettledAt = askedAt, SettledTick = Environment.TickCount64 };
        return isRead;
    }

    private void Settle(Record record)
    {
        record.SettledAt = ++_clock;
        record.SettledTick = Environment.TickCount64;
    }

    private Task SendsUnderWay(IEnumerable<(Guid, string, string)> keys)
    {
        var sends = new HashSet<Task>();
        foreach (var key in keys)
            if (_lastSend.TryGetValue(key, out var last)) sends.Add(last);
        return sends.Count == 0 ? Task.CompletedTask : Task.WhenAll(sends);
    }

    private void ForgetOldRecords()
    {
        var oldest = Environment.TickCount64 - KeepMilliseconds;
        foreach (var key in _records.Where(r => r.Value.SettledAt is not null && r.Value.SettledTick < oldest).Select(r => r.Key).ToList())
            _records.Remove(key);
    }
}

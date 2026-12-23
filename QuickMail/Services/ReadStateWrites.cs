using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using QuickMail.Models;

namespace QuickMail.Services;

/// <summary>
/// Keeps the read and unread marks sent to a server true to what the user did last (#1416).
///
/// <para>Two things could undo Mark as Unread. Opening a message marks it read without waiting for the
/// server, and an account has several connections, so an unread mark made straight after could reach the
/// server first and lose. Marks for one account are therefore sent one at a time, in order. And a sync
/// or refresh that asked the server before the mark arrived comes back with the old state, so what it
/// brings is corrected for every message marked while it ran.</para>
///
/// <para>A mark that fails is forgotten: the server's state is then the true one, and the next sync
/// shows it, as it always has for Mark as Read.</para>
/// </summary>
internal sealed class ReadStateWrites
{
    private sealed class Mark(bool isRead)
    {
        public bool IsRead { get; } = isRead;
        /// <summary>When the server confirmed it, or null while it is on its way.</summary>
        public long? DoneAt { get; set; }
    }

    private readonly Lock _lock = new();
    private readonly Dictionary<Guid, Task> _lastWrite = [];
    private readonly Dictionary<(Guid AccountId, string Folder, string Id), Mark> _marks = [];
    private readonly SortedSet<long> _readsRunning = [];
    private long _clock;

    /// <summary>How many marks are remembered, for tests: none once nothing is running.</summary>
    internal int RememberedMarks { get { lock (_lock) return _marks.Count; } }

    /// <summary>Sends a mark once every earlier one for the account has finished, however it finished.</summary>
    public async Task WriteAsync(Guid accountId, string folderName, IList<string> messageIds, bool isRead, Func<Task> send)
    {
        var keys = messageIds.Select(id => (accountId, folderName, id)).ToList();
        var mark = new Mark(isRead);
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task previous;
        lock (_lock)
        {
            previous = _lastWrite.GetValueOrDefault(accountId, Task.CompletedTask);
            _lastWrite[accountId] = finished.Task;
            foreach (var key in keys) _marks[key] = mark;
        }

        var succeeded = false;
        try
        {
            await previous.ConfigureAwait(false);   // never faults: it is another call's TaskCompletionSource
            await send().ConfigureAwait(false);
            succeeded = true;
        }
        finally
        {
            lock (_lock)
            {
                mark.DoneAt = ++_clock;
                if (!succeeded)
                    foreach (var key in keys)
                        if (_marks.TryGetValue(key, out var current) && ReferenceEquals(current, mark))
                            _marks.Remove(key);
                ForgetSettledMarks();
                if (ReferenceEquals(_lastWrite[accountId], finished.Task)) _lastWrite.Remove(accountId);
            }
            finished.SetResult();
        }
    }

    /// <summary>Runs a message fetch, and corrects the read state of any message marked while it ran.</summary>
    public Task<List<MailMessageSummary>> ReadAsync(Func<Task<List<MailMessageSummary>>> fetch) =>
        RunReadAsync(fetch, (messages, started) =>
        {
            foreach (var m in messages)
                if (MarkedSince(started, (m.AccountId, m.FolderName, m.MessageId)) is { } isRead)
                    m.IsRead = isRead;
            return messages;
        });

    /// <summary>The same for a folder's id listing, which the sync compares with the local store.</summary>
    public Task<IReadOnlyList<(string Id, DateTimeOffset ReceivedUtc, bool IsRead)>> ReadListingAsync(
        Guid accountId, string folderName, Func<Task<IReadOnlyList<(string Id, DateTimeOffset ReceivedUtc, bool IsRead)>>> fetch) =>
        RunReadAsync(fetch, (listing, started) => _marks.Count == 0
            ? listing
            : listing.Select(m => (m.Id, m.ReceivedUtc,
                                   MarkedSince(started, (accountId, folderName, m.Id)) ?? m.IsRead)).ToList());

    private async Task<T> RunReadAsync<T>(Func<Task<T>> fetch, Func<T, long, T> correct)
    {
        long started;
        lock (_lock) _readsRunning.Add(started = ++_clock);
        try
        {
            var result = await fetch().ConfigureAwait(false);
            lock (_lock) return correct(result, started);
        }
        finally
        {
            lock (_lock)
            {
                _readsRunning.Remove(started);
                ForgetSettledMarks();
            }
        }
    }

    private bool? MarkedSince(long started, (Guid, string, string) key) =>
        _marks.TryGetValue(key, out var mark) && (mark.DoneAt is null || mark.DoneAt > started) ? mark.IsRead : null;

    /// <summary>A mark matters only to fetches that began before the server had it.</summary>
    private void ForgetSettledMarks()
    {
        var oldest = _readsRunning.Count == 0 ? long.MaxValue : _readsRunning.Min;
        foreach (var key in _marks.Where(m => m.Value.DoneAt < oldest).Select(m => m.Key).ToList())
            _marks.Remove(key);
    }
}

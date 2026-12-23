using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using QuickMail.Models;

namespace QuickMail.Services;

public enum RemovalKind
{
    /// <summary>The message goes. In a list that shows one row for all its copies, none of them is shown.</summary>
    Delete,
    /// <summary>This copy goes at once; the one in the archive is there to be seen.</summary>
    Archive,
    /// <summary>This copy goes when the server has moved it. Its row stays until then.</summary>
    Move,
}

/// <summary>
/// Knows which messages the user is taking out of a folder, so that nothing puts them back in the list
/// (#1385). The cache and the server go on holding a message until its removal is done, and a fetch that
/// began before that can bring it back afterwards. Every row passes <see cref="Hides"/> on its way into
/// the list, and every fetched message passes <see cref="HidesCopy"/> on its way into the cache.
///
/// <para>A removal that is done stays marked until every load begun before that has ended. One that fails
/// is forgotten, and one that is done is not remembered past <see cref="GiveUpAfter"/>, whatever load has
/// still not ended. Safe on any thread, since syncs ask it off the UI thread.</para>
/// </summary>
public sealed class RemovalGate(TimeProvider? clock = null)
{
    public static readonly TimeSpan GiveUpAfter = TimeSpan.FromMinutes(5);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Lock _lock = new();
    private readonly Dictionary<string, Mark> _copies = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Mark> _messages = new(StringComparer.Ordinal);
    private readonly HashSet<long> _openLoads = [];
    private long _lastLoad;

    internal sealed class Mark
    {
        public RemovalKind Kind { get; init; }
        /// <summary>When the server's answer came. Until then the mark stands, however long that takes.</summary>
        public DateTimeOffset? Since { get; set; }
        /// <summary>Set when the removal is done: the newest load that had begun by then.</summary>
        public long? DoneDuring { get; set; }
    }

    /// <summary>Marks the start of anything that reads the server or the cache to fill the list. Dispose it
    /// once what it read has reached the list.</summary>
    public IDisposable BeginLoad()
    {
        lock (_lock)
        {
            var id = ++_lastLoad;
            _openLoads.Add(id);
            return new Load(this, id);
        }
    }

    /// <param name="everyCopy">Whether deleting this one deletes the message, wherever else it is listed.
    /// Not so for one in Trash, whose other copies are messages the user kept.</param>
    public Removal Begin(
        IEnumerable<MailMessageSummary> messages, RemovalKind kind, Func<MailMessageSummary, bool>? everyCopy = null)
    {
        lock (_lock)
        {
            var removal = new Removal(this);
            foreach (var m in messages)
            {
                var mark = new Mark { Kind = kind };
                var copy = MessageDeduplicator.PerFolderKeyFor(m);
                var message = MessageDeduplicator.CollapseKeyFor(m);
                _copies[copy] = mark;
                // The user has this copy in hand, so an earlier delete of the message no longer speaks for it.
                _messages.Remove(message);
                var all = kind == RemovalKind.Delete && everyCopy?.Invoke(m) == true;
                if (all) _messages[message] = mark;
                removal.Marks[m] = (mark, copy, all ? message : null);
            }
            return removal;
        }
    }

    /// <summary>Whether this copy may not enter the list.</summary>
    /// <param name="byMessage">The list shows one row for all of a message's copies.</param>
    /// <param name="inTrash">Where this copy is: one in Trash is what a delete leaves behind.</param>
    public bool Hides(MailMessageSummary m, bool byMessage, Func<MailMessageSummary, bool> inTrash)
    {
        lock (_lock)
        {
            if (_copies.Count == 0) return false;
            return IsHiding(_copies, MessageDeduplicator.PerFolderKeyFor(m))
                || (byMessage && _messages.Count > 0
                    && IsHiding(_messages, MessageDeduplicator.CollapseKeyFor(m)) && !inTrash(m));
        }
    }

    /// <summary>Whether this very copy is gone or going.</summary>
    public bool HidesCopy(MailMessageSummary m)
    {
        lock (_lock) return _copies.Count > 0 && IsHiding(_copies, MessageDeduplicator.PerFolderKeyFor(m));
    }

    /// <summary>As <see cref="HidesCopy"/>, and also true of one still being moved, whose row is still shown.</summary>
    public bool IsLeaving(MailMessageSummary m)
    {
        lock (_lock)
            return _copies.Count > 0
                && _copies.TryGetValue(MessageDeduplicator.PerFolderKeyFor(m), out var mark) && !Expired(mark);
    }

    private bool IsHiding(Dictionary<string, Mark> marks, string key) =>
        marks.TryGetValue(key, out var mark)
        && (mark.DoneDuring != null || mark.Kind != RemovalKind.Move)
        && !Expired(mark);

    private bool Expired(Mark mark) => _clock.GetUtcNow() - mark.Since > GiveUpAfter;

    private void Forget(string copy, Mark mark, string? message)
    {
        // Only its own: a later removal of the same message has a mark of its own by now.
        if (_copies.TryGetValue(copy, out var held) && ReferenceEquals(held, mark)) _copies.Remove(copy);
        if (message != null) ForgetMessage(message, mark);
    }

    private void ForgetMessage(string message, Mark mark)
    {
        if (_messages.TryGetValue(message, out var held) && ReferenceEquals(held, mark)) _messages.Remove(message);
    }

    private void ForgetSettled()
    {
        var oldest = _openLoads.Count == 0 ? long.MaxValue : _openLoads.Min();
        bool Settled(Mark m) => Expired(m) || m.DoneDuring < oldest;
        foreach (var key in _copies.Where(c => Settled(c.Value)).Select(c => c.Key).ToList()) _copies.Remove(key);
        foreach (var key in _messages.Where(c => Settled(c.Value)).Select(c => c.Key).ToList()) _messages.Remove(key);
    }

    private sealed class Load(RemovalGate gate, long id) : IDisposable
    {
        public void Dispose()
        {
            lock (gate._lock)
                if (gate._openLoads.Remove(id)) gate.ForgetSettled();
        }
    }

    /// <summary>One delete, archive or move. Disposing it forgets every message not reported done.</summary>
    public sealed class Removal : IDisposable
    {
        private readonly RemovalGate _gate;
        private readonly HashSet<string> _doneMessages = new(StringComparer.Ordinal);
        private readonly HashSet<string> _doneCopies = new(StringComparer.Ordinal);

        /// <summary>By the object handed to <see cref="Begin"/>, with the keys it had then.</summary>
        internal Dictionary<MailMessageSummary, (Mark Mark, string Copy, string? Message)> Marks { get; } =
            new(ReferenceEqualityComparer.Instance);

        internal Removal(RemovalGate gate) => _gate = gate;

        /// <summary>The server has taken these out.</summary>
        /// <param name="onlyTheseCopies">Their other copies are still there, whatever was expected.</param>
        public void Done(IEnumerable<MailMessageSummary> messages, bool onlyTheseCopies = false)
        {
            lock (_gate._lock)
            {
                foreach (var m in messages)
                {
                    if (!Marks.Remove(m, out var held)) continue;
                    _doneCopies.Add(held.Copy);
                    if (held.Message != null && onlyTheseCopies) _gate.ForgetMessage(held.Message, held.Mark);
                    else if (held.Message != null) _doneMessages.Add(held.Message);
                    held.Mark.Since = _gate._clock.GetUtcNow();
                    held.Mark.DoneDuring = _gate._lastLoad;
                }
                _gate.ForgetSettled();
            }
        }

        /// <summary>Whether this copy is one the server has taken out, or stands for a message it has.</summary>
        public bool Took(MailMessageSummary m, bool byMessage, Func<MailMessageSummary, bool> inTrash) =>
            _doneCopies.Contains(MessageDeduplicator.PerFolderKeyFor(m))
            || (byMessage && _doneMessages.Count > 0
                && _doneMessages.Contains(MessageDeduplicator.CollapseKeyFor(m)) && !inTrash(m));

        public void Dispose()
        {
            lock (_gate._lock)
            {
                foreach (var (mark, copy, message) in Marks.Values) _gate.Forget(copy, mark, message);
                Marks.Clear();
            }
        }
    }
}

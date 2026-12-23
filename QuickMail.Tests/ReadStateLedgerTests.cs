using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using QuickMail.Services;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Marking read and unread through the router (#1416). Opening a message marks it read without waiting for
/// the server, so an unread mark made straight after used to be able to arrive first and lose. How fetched
/// states are applied, end to end, is in <see cref="ReadStateAppliedTests"/>.
/// </summary>
public class ReadStateLedgerTests
{
    private static readonly Guid Account = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Other = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Fact]
    public async Task AnUnreadMarkWaitsForTheReadMarkBeforeIt()
    {
        var server = new HeldServer();
        using var router = new MailServiceRouter([server]);
        var ct = TestContext.Current.CancellationToken;

        var read = router.MarkReadAsync(Account, "INBOX", "1", ct);
        var unread = router.MarkUnreadBatchAsync(Account, "INBOX", ["1"], ct);
        Assert.Equal(["read 1"], server.Started);   // the unread mark has not been sent yet

        server.Finish(0);
        await read;
        await server.WaitForStartedAsync(2);
        Assert.Equal(["read 1", "unread 1"], server.Started);

        server.Finish(1);
        await unread;
    }

    [Fact]
    public async Task AFailedMarkIsReportedAndDoesNotStopTheNext()
    {
        var server = new HeldServer();
        using var router = new MailServiceRouter([server]);
        var ct = TestContext.Current.CancellationToken;

        var read = router.MarkReadBatchAsync(Account, "INBOX", ["1"], ct);
        var unread = router.MarkUnreadBatchAsync(Account, "INBOX", ["1"], ct);
        server.Fail(0);

        await Assert.ThrowsAsync<InvalidOperationException>(() => read);
        await server.WaitForStartedAsync(2);
        server.Finish(1);
        await unread;
    }

    [Fact]
    public void OnlyTheSameMessagesWait()
    {
        var server = new HeldServer();
        using var router = new MailServiceRouter([server]);
        var ct = TestContext.Current.CancellationToken;

        _ = router.MarkReadAsync(Account, "INBOX", "1", ct);
        _ = router.MarkReadAsync(Account, "INBOX", "2", ct);
        _ = router.MarkUnreadBatchAsync(Account, "Projects", ["1"], ct);
        _ = router.MarkUnreadBatchAsync(Other, "INBOX", ["1"], ct);
        _ = router.MarkUnreadBatchAsync(Account, "INBOX", ["2", "3"], ct);   // waits, for 2
        _ = router.MarkReadAsync(Account, "INBOX", "3", ct);                 // waits, for the one before

        Assert.Equal(["read 1", "read 2", "unread 1", "unread 1"], server.Started);
    }

    [Fact]
    public async Task ACancelledWaitEndsAtOnceAndNothingPassesTheMarkItWaitedFor()
    {
        var server = new HeldServer();
        using var router = new MailServiceRouter([server]);
        var ct = TestContext.Current.CancellationToken;
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(ct);

        var first = router.MarkReadAsync(Account, "INBOX", "1", ct);
        var second = router.MarkReadAsync(Account, "INBOX", "1", cancel.Token);
        var third = router.MarkUnreadBatchAsync(Account, "INBOX", ["1"], ct);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second.WaitAsync(TimeSpan.FromSeconds(10), ct));
        await Task.Delay(50, ct);
        Assert.Equal(["read 1"], server.Started);   // the third still waits for the first

        server.Finish(0);
        await first;
        await server.WaitForStartedAsync(2);
        Assert.Equal(["read 1", "unread 1"], server.Started);
        server.Finish(1);
        await third;
    }

    // ── Moving ───────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AMoveWaitsForAMarkOnTheSameMessage(bool toTrash)
    {
        // The message has another id once it has moved, so a mark still to come would miss it.
        var server = new HeldServer();
        using var router = new MailServiceRouter([server]);
        var ct = TestContext.Current.CancellationToken;

        var mark = router.MarkUnreadBatchAsync(Account, "INBOX", ["1"], ct);
        var move = toTrash ? router.MoveToTrashBatchAsync(Account, "INBOX", ["1", "2"], ct)
                           : router.MoveMessagesAsync(Account, "INBOX", ["1", "2"], "Projects", ct);
        Assert.Equal(["unread 1"], server.Started);

        server.Finish(0);
        await mark;
        await move.WaitAsync(TimeSpan.FromSeconds(10), ct);
        Assert.Equal(["unread 1", "move 1,2"], server.Started);
    }

    [Fact]
    public void AMoveOfOtherMessagesDoesNotWait()
    {
        var server = new HeldServer();
        using var router = new MailServiceRouter([server]);
        var ct = TestContext.Current.CancellationToken;

        _ = router.MarkUnreadBatchAsync(Account, "INBOX", ["1"], ct);
        _ = router.MoveMessagesAsync(Account, "INBOX", ["2"], "Projects", ct);

        Assert.Equal(["unread 1", "move 2"], server.Started);
    }

    [Fact]
    public async Task AMarkThatNeverLandsHoldsAMoveUpOnlySoLong()
    {
        var server = new HeldServer();
        using var router = new MailServiceRouter([server]) { MarkWaitBeforeMove = TimeSpan.FromMilliseconds(50) };
        var ct = TestContext.Current.CancellationToken;

        _ = router.MarkUnreadBatchAsync(Account, "INBOX", ["1"], ct);
        await router.MoveMessagesAsync(Account, "INBOX", ["1"], "Projects", ct).WaitAsync(TimeSpan.FromSeconds(10), ct);

        Assert.Equal(["unread 1", "move 1"], server.Started);
    }

    // ── Which state is the newest ────────────────────────────────────────────

    [Fact]
    public async Task AMarkBeatsWhatWasAskedForBeforeItLanded()
    {
        var ledger = new ReadStateLedger();
        var landed = new TaskCompletionSource();
        var before = ledger.AskNow();
        var mark = ledger.SendAsync(Account, "INBOX", ["1"], isRead: false, _ => landed.Task, TestContext.Current.CancellationToken);
        var during = ledger.AskNow();
        Assert.False(Resolve(ledger, true, during));

        landed.SetResult();
        await mark;

        Assert.False(Resolve(ledger, true, before));
        Assert.False(Resolve(ledger, true, during));
        Assert.False(Resolve(ledger, true, askedAt: 0));   // a row loaded from the store before the mark
        Assert.True(ledger.Resolve(Account, "INBOX", "2", isRead: true, before));   // not marked
    }

    [Fact]
    public async Task AnAnswerAskedForAfterTheMarkIsBelievedAndAnOlderOneCannotUndoIt()
    {
        // Read again on a phone since, while a list from before the mark is still being held.
        var ledger = new ReadStateLedger();
        var ct = TestContext.Current.CancellationToken;
        var held = ledger.AskNow();
        await ledger.SendAsync(Account, "INBOX", ["1", "2"], isRead: false, _ => Task.CompletedTask, ct);
        var after = ledger.AskNow();

        Assert.True(Resolve(ledger, true, after));
        Assert.True(Resolve(ledger, false, held));
        Assert.False(ledger.Resolve(Account, "INBOX", "2", isRead: true, held));   // marked with it, not heard of since
    }

    [Fact]
    public async Task AFailedMarkIsForgotten()
    {
        var ledger = new ReadStateLedger();
        var asked = ledger.AskNow();
        await Assert.ThrowsAsync<InvalidOperationException>(() => ledger.SendAsync(Account, "INBOX", ["1"], isRead: false,
            _ => Task.FromException(new InvalidOperationException()), TestContext.Current.CancellationToken));

        Assert.True(Resolve(ledger, true, asked));
    }

    [Fact]
    public async Task OnlyTheMessagesThatWereNotMarkedAreForgotten()
    {
        var ledger = new ReadStateLedger();
        var asked = ledger.AskNow();
        await Assert.ThrowsAsync<MarksNotSentException>(() => ledger.SendAsync(Account, "INBOX", ["1", "2"], isRead: false,
            _ => Task.FromException(new MarksNotSentException(["2"], new InvalidOperationException())), TestContext.Current.CancellationToken));

        Assert.False(Resolve(ledger, true, asked));
        Assert.True(ledger.Resolve(Account, "INBOX", "2", isRead: true, asked));
        Assert.True(Resolve(ledger, true, ledger.AskNow()));   // settled, so a later answer is believed
    }

    [Fact]
    public async Task ASendThatNeverFinishesDoesNotHoldTheNextForGood()
    {
        var ledger = new ReadStateLedger { SendLimit = _ => TimeSpan.FromMilliseconds(50) };
        var ct = TestContext.Current.CancellationToken;
        var asked = ledger.AskNow();
        var told = false;

        var hung = ledger.SendAsync(Account, "INBOX", ["1"], isRead: true, token =>
        {
            token.Register(() => told = true);
            return new TaskCompletionSource().Task;
        }, ct);
        var next = ledger.SendAsync(Account, "INBOX", ["1"], isRead: false, _ => Task.CompletedTask, ct);

        await Assert.ThrowsAsync<TimeoutException>(() => hung.WaitAsync(TimeSpan.FromSeconds(10), ct));
        await next.WaitAsync(TimeSpan.FromSeconds(10), ct);
        Assert.True(told);
        Assert.False(Resolve(ledger, true, asked));
    }

    [Fact]
    public async Task ABatchStoppedPartWayKeepsWhatItMarked()
    {
        var ledger = new ReadStateLedger { SendLimit = _ => TimeSpan.FromMilliseconds(50) };
        var ct = TestContext.Current.CancellationToken;
        var asked = ledger.AskNow();

        await Assert.ThrowsAsync<MarksNotSentException>(() => ledger.SendAsync(Account, "INBOX", ["1", "2"], isRead: false, async token =>
        {
            try { await Task.Delay(Timeout.Infinite, token); }
            catch (OperationCanceledException ex) { throw new MarksNotSentException(["2"], ex); }
        }, ct).WaitAsync(TimeSpan.FromSeconds(10), ct));

        Assert.False(Resolve(ledger, true, asked));
        Assert.True(ledger.Resolve(Account, "INBOX", "2", isRead: true, asked));
    }

    [Fact]
    public async Task AStateStoredLocallyReplacesASettledMarkButNotOneOnItsWay()
    {
        var ledger = new ReadStateLedger();
        var ct = TestContext.Current.CancellationToken;
        await ledger.SendAsync(Account, "INBOX", ["1"], isRead: true, _ => Task.CompletedTask, ct);
        Assert.False(ledger.NoteLocalChange(Account, "INBOX", "1", isRead: false));   // a rule's Mark as Unread
        Assert.False(Resolve(ledger, true, askedAt: 0));

        var landed = new TaskCompletionSource();
        var mark = ledger.SendAsync(Account, "INBOX", ["1"], isRead: false, _ => landed.Task, ct);
        Assert.False(ledger.NoteLocalChange(Account, "INBOX", "1", isRead: true));   // a rule storing its own older mark
        Assert.False(Resolve(ledger, true, askedAt: 0));
        landed.SetResult();
        await mark;
    }

    private static bool Resolve(ReadStateLedger ledger, bool isRead, long askedAt) =>
        ledger.Resolve(Account, "INBOX", "1", isRead, askedAt);

    /// <summary>A server that answers only when the test says so.</summary>
    private sealed class HeldServer : StubImapMailServiceBase
    {
        private readonly List<TaskCompletionSource> _marks = [];
        private readonly SemaphoreSlim _startedSignal = new(0);

        public List<string> Started { get; } = [];

        public void Finish(int index) => _marks[index].SetResult();
        public void Fail(int index) => _marks[index].SetException(new InvalidOperationException("the server refused"));

        public async Task WaitForStartedAsync(int count)
        {
            while (Started.Count < count)
                Assert.True(await _startedSignal.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken),
                    "the next mark was never sent");
        }

        private Task Hold(string what)
        {
            var mark = new TaskCompletionSource();
            _marks.Add(mark);
            Started.Add(what);
            _startedSignal.Release();
            return mark.Task;
        }

        public override Task MarkReadAsync(Guid accountId, string folderName, string messageId, CancellationToken ct = default) => Hold("read " + messageId);
        public override Task MarkReadBatchAsync(Guid accountId, string folderName, IList<string> messageIds, CancellationToken ct = default) => Hold("read " + string.Join(',', messageIds));
        public override Task MarkUnreadBatchAsync(Guid accountId, string folderName, IList<string> messageIds, CancellationToken ct = default) => Hold("unread " + string.Join(',', messageIds));
        public override Task MoveMessagesAsync(Guid accountId, string folderName, IList<string> messageIds, string destinationFolder, CancellationToken ct = default) => Move(messageIds);
        public override Task MoveToTrashBatchAsync(Guid accountId, string folderName, IList<string> messageIds, CancellationToken ct = default) => Move(messageIds);

        private Task Move(IList<string> messageIds)
        {
            Started.Add("move " + string.Join(',', messageIds));
            return Task.CompletedTask;
        }
    }
}

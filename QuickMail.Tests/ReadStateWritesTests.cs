using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using QuickMail.Models;
using QuickMail.Services;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Marking read and unread through the router (#1416). Opening a message marks it read without waiting for
/// the server, so an unread mark made straight after used to be able to arrive first and lose, and a sync
/// that asked the server in between brought the read state back.
/// </summary>
public class ReadStateWritesTests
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
    public void AnotherAccountDoesNotWait()
    {
        var server = new HeldServer();
        using var router = new MailServiceRouter([server]);
        var ct = TestContext.Current.CancellationToken;

        _ = router.MarkReadAsync(Account, "INBOX", "1", ct);
        _ = router.MarkUnreadBatchAsync(Other, "INBOX", ["2"], ct);

        Assert.Equal(["read 1", "unread 2"], server.Started);
    }

    [Theory]
    [InlineData(true)]    // the mark lands while the server is still answering
    [InlineData(false)]   // the mark is still on its way when the answer comes
    public async Task ASyncThatOverlapsTheMarkKeepsTheMessageUnread(bool markLandsFirst)
    {
        var server = new HeldServer();
        using var router = new MailServiceRouter([server]);
        var ct = TestContext.Current.CancellationToken;

        var listing = router.GetFolderMessageIdDatesAsync(Account, "INBOX", ct);
        var fetch = router.GetMessagesSinceDateAsync(Account, "INBOX", DateTime.UnixEpoch, ct);
        var mark = router.MarkUnreadBatchAsync(Account, "INBOX", ["1"], ct);
        if (markLandsFirst)
        {
            server.Finish(0);
            await mark;
        }
        server.AnswerFetchesWithEverythingRead(Account);

        Assert.Equal([("1", false), ("2", true)], (await listing).Select(m => (m.Id, m.IsRead)));
        Assert.Equal([("1", false), ("2", true)], (await fetch).Select(m => (m.MessageId, m.IsRead)));

        if (!markLandsFirst)
        {
            server.Finish(0);
            await mark;
        }
    }

    [Fact]
    public async Task ASyncAfterTheMarkBelievesTheServer()
    {
        // Read again on the phone since: that must still come through.
        var server = new HeldServer();
        using var router = new MailServiceRouter([server]);
        var ct = TestContext.Current.CancellationToken;

        var mark = router.MarkUnreadBatchAsync(Account, "INBOX", ["1"], ct);
        server.Finish(0);
        await mark;
        var listing = router.GetFolderMessageIdDatesAsync(Account, "INBOX", ct);
        server.AnswerFetchesWithEverythingRead(Account);

        Assert.All(await listing, m => Assert.True(m.IsRead));
    }

    [Fact]
    public async Task ASyncThatOverlapsAFailedMarkBelievesTheServer()
    {
        var server = new HeldServer();
        using var router = new MailServiceRouter([server]);
        var ct = TestContext.Current.CancellationToken;

        var listing = router.GetFolderMessageIdDatesAsync(Account, "INBOX", ct);
        var mark = router.MarkUnreadBatchAsync(Account, "INBOX", ["1"], ct);
        server.Fail(0);
        await Assert.ThrowsAsync<InvalidOperationException>(() => mark);
        server.AnswerFetchesWithEverythingRead(Account);

        Assert.All(await listing, m => Assert.True(m.IsRead));
    }

    [Fact]
    public async Task NothingIsRememberedOnceEverythingHasFinished()
    {
        var writes = new ReadStateWrites();
        var answer = new TaskCompletionSource<List<MailMessageSummary>>();

        var fetch = writes.ReadAsync(() => answer.Task);
        await writes.WriteAsync(Account, "INBOX", ["1", "2"], isRead: false, () => Task.CompletedTask);
        Assert.Equal(2, writes.RememberedMarks);   // the fetch may still bring the old state

        answer.SetResult([]);
        await fetch;
        Assert.Equal(0, writes.RememberedMarks);

        await writes.WriteAsync(Account, "INBOX", ["1"], isRead: true, () => Task.CompletedTask);
        Assert.Equal(0, writes.RememberedMarks);
    }

    /// <summary>A server that answers only when the test says so.</summary>
    private sealed class HeldServer : StubImapMailServiceBase
    {
        private readonly List<TaskCompletionSource> _marks = [];
        private readonly TaskCompletionSource<bool> _fetches = new();
        private readonly SemaphoreSlim _startedSignal = new(0);
        private Guid _account;

        public List<string> Started { get; } = [];

        public void Finish(int index) => _marks[index].SetResult();
        public void Fail(int index) => _marks[index].SetException(new InvalidOperationException("the server refused"));

        public async Task WaitForStartedAsync(int count)
        {
            while (Started.Count < count)
                Assert.True(await _startedSignal.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken),
                    "the next mark was never sent");
        }

        public void AnswerFetchesWithEverythingRead(Guid account)
        {
            _account = account;
            _fetches.SetResult(true);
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

        public override async Task<List<MailMessageSummary>> GetMessagesSinceDateAsync(Guid accountId, string folderName, DateTime since, CancellationToken ct = default)
        {
            var read = await _fetches.Task;
            return Enumerable.Range(1, 2)
                .Select(id => new MailMessageSummary { AccountId = _account, FolderName = folderName, MessageId = $"{id}", IsRead = read })
                .ToList();
        }

        public override async Task<IReadOnlyList<(string Id, DateTimeOffset ReceivedUtc, bool IsRead)>> GetFolderMessageIdDatesAsync(Guid accountId, string folderName, CancellationToken ct = default)
        {
            var read = await _fetches.Task;
            return [("1", DateTimeOffset.UnixEpoch, read), ("2", DateTimeOffset.UnixEpoch, read)];
        }
    }
}

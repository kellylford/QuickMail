using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// A message marked unread stays unread, in the list and in the store, when a state the server gave before
/// the mark is applied after it (#1416). The real store, sync, router and view model run together, against a
/// server that answers when the test lets it: what matters is how long an answer is held on the way.
/// </summary>
public sealed class ReadStateAppliedTests : IDisposable
{
    private static readonly Guid Work = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Home = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"QuickMailReadState-{Guid.NewGuid():N}");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    public enum View { AllInboxes, AllMail, SavedView }

    [Theory]
    [InlineData(View.AllInboxes)]
    [InlineData(View.AllMail)]
    [InlineData(View.SavedView)]
    public async Task OneAccountsAnswerWaitsForTheOthers(View view)
    {
        var f = await Fixture.CreateAsync(_dir);
        await f.OpenAsync(view);
        await Until(() => !f.Vm.IsBusy && f.Vm.Messages.Count == 2, "the view to load");

        // Refresh: Work answers, with the message read; Home has not answered yet.
        f.Server.WorkAnswered = new();
        var home = f.Server.HoldHome = new();
        var refresh = f.Vm.RefreshCommand.ExecuteAsync(null);
        await f.Server.WorkAnswered.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        await f.Vm.MarkMessagesUnreadAsync([f.WorkRow]);
        await Until(() => !f.Server.WorkMessageIsRead, "the mark to land");
        home.SetResult();
        await refresh;
        await Until(() => !f.Vm.IsBusy, "the refresh to finish");

        Assert.False(f.WorkRow.IsRead);
        await f.AssertStoredUnreadAsync();
    }

    [Fact]
    public async Task ASweepsListingIsAppliedAfterItsFetch()
    {
        var f = await Fixture.CreateAsync(_dir);
        await f.OpenAsync(View.AllInboxes);
        await Until(() => !f.Vm.IsBusy && f.Vm.Messages.Count == 2, "the view to load");

        // The message is unread here, and has been read on a phone since. The sweep lists Work's Inbox, with
        // the message read, and goes on to fetch a new message.
        await f.Vm.MarkMessagesUnreadAsync([f.WorkRow]);
        await Until(() => !f.Server.WorkMessageIsRead, "the mark to land");
        f.Server.WorkMessageIsRead = true;
        f.Server.WorkHasNewMail = true;
        f.Server.WorkAnswered = new();
        var fetch = f.Server.HoldWork = new();
        var sweep = f.Sync.SyncFolderFullAsync(f.Vm.Accounts.Single(a => a.Id == Work), Server.Inbox(Work), TestContext.Current.CancellationToken);
        await f.Server.WorkAnswered.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        await f.Vm.MarkMessagesReadAsync([f.WorkRow]);
        await f.Vm.MarkMessagesUnreadAsync([f.WorkRow]);
        await Until(() => !f.Server.WorkMessageIsRead, "the mark to land");
        fetch.SetResult();
        await sweep;

        Assert.False(f.WorkRow.IsRead);
        await f.AssertStoredUnreadAsync();
    }

    [Fact]
    public async Task ASyncedFolderWaitsForTheWindow()
    {
        var f = await Fixture.CreateAsync(_dir);
        await f.OpenAsync(View.AllInboxes);
        await Until(() => !f.Vm.IsBusy && f.Vm.Messages.Count == 2, "the view to load");

        f.Posts.Hold = true;
        await f.Sync.SyncOneFolderAsync(f.Vm.Accounts.Single(a => a.Id == Work), Server.Inbox(Work), TestContext.Current.CancellationToken);
        await f.Vm.MarkMessagesUnreadAsync([f.WorkRow]);
        await Until(() => !f.Server.WorkMessageIsRead, "the mark to land");
        Assert.NotEqual(0, f.Posts.Release());

        Assert.False(f.WorkRow.IsRead);
        await f.AssertStoredUnreadAsync();
    }

    [Fact]
    public async Task ASyncsFetchIsStoredAfterTheMark()
    {
        // Held between the server's answer and the store, with the window out of it: the store has to
        // check for itself, not rely on the list having corrected the same message first.
        var f = await Fixture.CreateAsync(_dir);
        await f.OpenAsync(View.AllInboxes);
        await Until(() => !f.Vm.IsBusy && f.Vm.Messages.Count == 2, "the view to load");

        f.Posts.Hold = true;
        f.Server.WorkAnswered = new();
        var answer = f.Server.HoldWorkAnswer = new();
        var sync = f.Sync.SyncOneFolderAsync(f.Vm.Accounts.Single(a => a.Id == Work), Server.Inbox(Work), TestContext.Current.CancellationToken);
        await f.Server.WorkAnswered.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        await f.Vm.MarkMessagesUnreadAsync([f.WorkRow]);
        await Until(() => !f.Server.WorkMessageIsRead, "the mark to land");
        answer.SetResult();
        await sync;

        await f.AssertStoredUnreadAsync();
    }

    [Fact]
    public async Task AReadMarkWaitingForTheStoreGivesWayToANewerUnreadMark()
    {
        // Opening a message stores that it is read. If the store is busy, Ctrl+U can come before that is written.
        var ct = TestContext.Current.CancellationToken;
        var ledger = new ReadStateLedger();
        var store = new LocalStoreService(new ProfileContext(_dir), ledger);
        store.Initialize();
        await store.UpsertSummariesAsync([new MailMessageSummary { MessageId = "w1", AccountId = Work, FolderName = "INBOX", Date = DateTimeOffset.UtcNow, IsRead = true }]);

        Task storing;
        await using (var busy = new SqliteConnection($"Data Source={Directory.GetFiles(_dir, "*.db", SearchOption.AllDirectories).Single()}"))
        {
            await busy.OpenAsync(ct);
            await using var writing = busy.BeginTransaction();
            storing = Task.Run(() => store.UpdateIsReadAsync(Work, "INBOX", "w1", true), ct);
            await Task.Delay(300, ct);   // it is waiting by now
            Assert.False(storing.IsCompleted);
            _ = ledger.SendAsync(Work, "INBOX", ["w1"], isRead: false, _ => new TaskCompletionSource().Task, ct);
            await writing.RollbackAsync(ct);
        }
        await storing.WaitAsync(TimeSpan.FromSeconds(20), ct);

        Assert.False((await store.LoadFolderReadStatesAsync(Work, "INBOX"))["w1"]);
    }

    [Fact]
    public async Task ReadOnAPhoneSinceTheMarkShowsAsRead()
    {
        var f = await Fixture.CreateAsync(_dir);
        await f.OpenAsync(View.AllInboxes);
        await Until(() => !f.Vm.IsBusy && f.Vm.Messages.Count == 2, "the view to load");
        await f.Vm.MarkMessagesUnreadAsync([f.WorkRow]);
        await Until(() => !f.Server.WorkMessageIsRead, "the mark to land");

        f.Server.WorkMessageIsRead = true;
        await f.Sync.SyncFolderFullAsync(f.Vm.Accounts.Single(a => a.Id == Work), Server.Inbox(Work), TestContext.Current.CancellationToken);

        Assert.True(f.WorkRow.IsRead);
        Assert.True((await f.Store.LoadFolderReadStatesAsync(Work, "INBOX"))["w1"]);
    }

    private static async Task Until(Func<bool> done, string waitingFor)
    {
        var sw = Stopwatch.StartNew();
        while (!done() && sw.ElapsedMilliseconds < 15000)
            await Task.Delay(10, TestContext.Current.CancellationToken);
        Assert.True(done(), $"Gave up waiting for {waitingFor}.");
    }

    private sealed record Fixture(MainViewModel Vm, SyncService Sync, LocalStoreService Store, Server Server, HeldPosts Posts)
    {
        public MailMessageSummary WorkRow => Vm.Messages.Single(m => m.MessageId == "w1");

        public static async Task<Fixture> CreateAsync(string dir)
        {
            var ledger = new ReadStateLedger();
            var store = new LocalStoreService(new ProfileContext(dir), ledger);
            store.Initialize();
            var server = new Server();
            var router = new MailServiceRouter([server], readStates: ledger);
            var config = new StubConfigService();
            var posts = new HeldPosts();
            var sync = new SyncService(router, store, config, new StubRuleService(), posts, readStates: ledger);
            var savedView = new SavedView
            {
                Name = "Both",
                Folders = [.. new[] { Work, Home }.Select(id => new ViewFolder { AccountId = id, FolderFullName = "INBOX", FolderDisplayName = "Inbox" })],
            };
            var vm = new MainViewModel(
                router, new StubAccountService(), new StubCredentialService(), store, new StubOAuthService(), sync, config,
                new StubCommandRegistry(), new FakeViewService([savedView]), new StubRuleService(), new StubSmtpService(),
                readStates: ledger);
            // OAuth only so ConnectAllAccountsAsync connects them without a stored password.
            foreach (var id in new[] { Work, Home })
                vm.Accounts.Add(new AccountModel { Id = id, AccountName = id == Work ? "Work" : "Home", Username = $"{id:N}@example.com", AuthType = AuthType.OAuth2Microsoft });
            await vm.ConnectAllAccountsAsync();
            return new Fixture(vm, sync, store, server, posts);
        }

        public Task OpenAsync(View view) => view switch
        {
            View.AllInboxes => Vm.SelectFolderCommand.ExecuteAsync(MainViewModel.AllInboxesFolder),
            View.AllMail    => Vm.SelectFolderCommand.ExecuteAsync(MainViewModel.AllMailFolder),
            _               => Vm.SelectViewCommand.ExecuteAsync(Vm.SavedViews.Single().Id.ToString()),
        };

        /// <summary>The store's writes are not waited for, so give a wrong one time to arrive.</summary>
        public async Task AssertStoredUnreadAsync()
        {
            await Task.Delay(200, TestContext.Current.CancellationToken);
            Assert.False((await Store.LoadFolderReadStatesAsync(Work, "INBOX"))["w1"]);
        }
    }

    /// <summary>The window's queue: runs at once, or when released.</summary>
    private sealed class HeldPosts : IUiDispatcher
    {
        private readonly List<Action> _held = [];
        public bool Hold { get; set; }
        public void Invoke(Action action) => action();
        public void Post(Action action) { if (Hold) _held.Add(action); else action(); }
        public bool CheckAccess() => true;

        public int Release()
        {
            Hold = false;
            foreach (var action in _held) action();
            return _held.Count;
        }
    }

    /// <summary>Two Inboxes of one message each, listed whole on every fetch, as Graph's are.</summary>
    private sealed class Server : StubImapMailServiceBase
    {
        public bool WorkMessageIsRead { get; set; } = true;
        public bool WorkHasNewMail { get; set; }
        /// <summary>Set once Work has given an answer.</summary>
        public TaskCompletionSource? WorkAnswered { get; set; }
        public TaskCompletionSource? HoldHome { get; set; }
        /// <summary>Holds Work's fetch of messages, after its listing.</summary>
        public TaskCompletionSource? HoldWork { get; set; }
        /// <summary>Holds Work's answer after its state is settled.</summary>
        public TaskCompletionSource? HoldWorkAnswer { get; set; }

        public static MailFolderModel Inbox(Guid account) => new()
        {
            AccountId = account, FullName = "INBOX", DisplayName = "Inbox", Kind = SpecialFolderKind.Inbox,
        };

        public override Task<List<MailFolderModel>> GetFoldersAsync(Guid accountId, CancellationToken ct = default) =>
            Task.FromResult<List<MailFolderModel>>([Inbox(accountId)]);

        public override Task MarkUnreadBatchAsync(Guid accountId, string folderName, IList<string> messageIds, CancellationToken ct = default)
        {
            Assert.Equal((Work, "w1"), (accountId, Assert.Single(messageIds)));
            WorkMessageIsRead = false;
            return Task.CompletedTask;
        }

        public override Task MarkReadAsync(Guid accountId, string folderName, string messageId, CancellationToken ct = default)
        {
            Assert.Equal((Work, "w1"), (accountId, messageId));
            WorkMessageIsRead = true;
            return Task.CompletedTask;
        }

        public override Task<List<MailMessageSummary>> GetMessageSummariesAsync(Guid accountId, string folderName, int maxMessages, CancellationToken ct = default) => AnswerAsync(accountId);
        public override Task<List<MailMessageSummary>> GetMessagesSinceDateAsync(Guid accountId, string folderName, DateTime since, CancellationToken ct = default) => AnswerAsync(accountId);
        public override Task<List<MailMessageSummary>> GetMessagesSinceAsync(Guid accountId, string folderName, string sinceMessageId, int initialCount, CancellationToken ct = default) => AnswerAsync(accountId);

        public override Task<IReadOnlyList<(string Id, DateTimeOffset ReceivedUtc, bool IsRead)>> GetFolderMessageIdDatesAsync(Guid accountId, string folderName, CancellationToken ct = default)
        {
            List<(string, DateTimeOffset, bool)> listing = [("w1", DateTimeOffset.UtcNow.AddHours(-2), WorkMessageIsRead)];
            if (WorkHasNewMail) listing.Add(("w2", DateTimeOffset.UtcNow.AddHours(-1), false));
            return Task.FromResult<IReadOnlyList<(string, DateTimeOffset, bool)>>(listing);
        }

        private async Task<List<MailMessageSummary>> AnswerAsync(Guid account)
        {
            if (account == Home)
            {
                if (HoldHome is { } home) await home.Task;
                return [Msg(Home, "h1", 3, read: true)];
            }
            if (HoldWork is { } work)
            {
                WorkAnswered?.TrySetResult();
                await work.Task;
                return [Msg(Work, "w2", 1, read: false)];
            }
            var answer = Msg(Work, "w1", 2, WorkMessageIsRead);
            WorkAnswered?.TrySetResult();
            if (HoldWorkAnswer is { } onItsWay) await onItsWay.Task;
            return [answer];
        }

        private static MailMessageSummary Msg(Guid account, string id, int hoursAgo, bool read) => new()
        {
            MessageId = id, AccountId = account, FolderName = "INBOX", From = "someone@example.com", To = "me@example.com",
            Subject = $"Subject {id}", IsRead = read, Date = DateTimeOffset.UtcNow.AddHours(-hoursAgo),
        };
    }
}

// All Mail, an account's own All Mail and a saved view show every message their folders hold, and drop
// the ones deleted elsewhere (#1385).
//
// The bug: those views ask the server only for mail newer than the cache holds, and then treated the
// reply as a listing. Any cached message dated after the oldest one in the reply, and not in it, was
// taken for deleted. A folder's highest UID is often not its newest mail by date (a message moved in, a
// delayed delivery), so mail still on the server left the view.
//
// These run the real LocalStoreService and SyncService behind MainViewModel, against a small in-memory
// server, because what matters is how the fetch, the cache and the deletion check work together.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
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

public sealed class AggregateViewDeletionTests : IDisposable
{
    private static readonly Guid Work = Guid.NewGuid();
    private static readonly Guid Home = Guid.NewGuid();
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"QuickMailAggregate-{Guid.NewGuid():N}");

    // Posts, as the app's dispatcher does: a stub that runs everything inline hides ordering mistakes.
    private readonly PumpedUiThread _ui = new();

    public void Dispose()
    {
        _ui.Dispose();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    public enum View { AllMail, AccountMail, SavedView }

    private static MailMessageSummary Msg(Guid account, string folder, string id, int daysAgo, string? messageId = null) => new()
    {
        MessageId  = id,
        AccountId  = account,
        FolderName = folder,
        From       = "someone@example.com",
        To         = "me@example.com",
        Subject    = $"{folder} {id}",
        Date       = Now.AddDays(-daysAgo),
        InternetMessageId = messageId ?? $"<{folder}.{id}@{account:N}>",
    };

    /// <summary>An IMAP-shaped server: UID-ordered folders, and "newer than" answered by UID.</summary>
    private sealed class Server : StubImapMailServiceBase, IMailService
    {
        public Dictionary<(Guid Account, string Folder), List<MailMessageSummary>> Folders { get; } = [];

        /// <summary>Answers "nothing newer" with the folder's last message, as an IMAP server answers
        /// <c>n+1:*</c>. ImapMailService drops it; the view must not depend on that.</summary>
        public bool AnswersWithTheLastMessage { get; init; }

        /// <summary>Folders whose fetch, or whose id listing, fails.</summary>
        public HashSet<string> FetchFails { get; } = [];
        public HashSet<string> ListingFails { get; } = [];
        /// <summary>Awaited after a fetch or listing has its answer and before it is returned, so a test
        /// can change things while the answer is on its way.</summary>
        public Func<string, Task>? BeforeFetchReturns { get; set; }
        public Func<string, Task>? BeforeListingReturns { get; set; }
        public Task DeleteAnswers { get; set; } = Task.CompletedTask;
        public bool Authoritative { get; init; } = true;
        public List<string> Listed { get; } = [];
        public HashSet<int> ListingThreads { get; } = [];

        private async Task<List<MailMessageSummary>> FetchedAsync(string folder, IEnumerable<MailMessageSummary> found)
        {
            var answer = found.Select(Copy).ToList();
            if (FetchFails.Contains(folder)) throw new IOException("The server did not answer.");
            if (BeforeFetchReturns != null) await BeforeFetchReturns(folder);
            return answer;
        }

        bool IMailService.ListingIsAuthoritativeForDeletions(Guid accountId) => Authoritative;

        async Task<FolderListing> IMailService.ListFolderAsync(Guid accountId, string folderName, CancellationToken ct)
        {
            var held = Folders[(accountId, folderName)];
            var answer = new FolderListing(
                held.Select(m => m.MessageId).ToList(), held.Where(m => !m.IsRead).Select(m => m.MessageId).ToHashSet());
            lock (Listed) { Listed.Add(folderName); ListingThreads.Add(Environment.CurrentManagedThreadId); }
            if (ListingFails.Contains(folderName)) throw new IOException("The connection dropped.");
            if (BeforeListingReturns != null) await BeforeListingReturns(folderName);
            return answer;
        }

        public override async Task MoveToTrashBatchAsync(Guid accountId, string folderName, IList<string> messageIds, CancellationToken ct = default)
        {
            await DeleteAnswers;
            Folders[(accountId, folderName)].RemoveAll(m => messageIds.Contains(m.MessageId));
        }

        public override Task<List<MailMessageSummary>> GetMessageSummariesAsync(
            Guid accountId, string folderName, int maxMessages, CancellationToken ct = default) =>
            FetchedAsync(folderName, Folders[(accountId, folderName)]);

        private static MailMessageSummary Copy(MailMessageSummary m) =>
            new()
            {
                MessageId = m.MessageId, AccountId = m.AccountId, FolderName = m.FolderName, From = m.From,
                To = m.To, Subject = m.Subject, Date = m.Date, InternetMessageId = m.InternetMessageId, IsRead = m.IsRead,
            };

        private static long Uid(MailMessageSummary m) =>
            long.TryParse(m.MessageId, NumberStyles.None, CultureInfo.InvariantCulture, out var uid) ? uid : 0;

        public override Task<List<MailFolderModel>> GetFoldersAsync(Guid accountId, CancellationToken ct = default) =>
            Task.FromResult(Folders.Keys.Where(k => k.Account == accountId).Select(k => new MailFolderModel
            {
                AccountId = accountId, FullName = k.Folder, DisplayName = k.Folder,
                Kind = k.Folder switch
                {
                    "INBOX" => SpecialFolderKind.Inbox, "Trash" => SpecialFolderKind.Trash, _ => SpecialFolderKind.None,
                },
            }).ToList());

        public override Task<List<MailMessageSummary>> GetMessagesSinceDateAsync(
            Guid accountId, string folderName, DateTime since, CancellationToken ct = default) =>
            FetchedAsync(folderName, Folders[(accountId, folderName)].Where(m => m.Date.UtcDateTime >= since));

        public override Task<List<MailMessageSummary>> GetMessagesSinceAsync(
            Guid accountId, string folderName, string sinceMessageId, int initialCount, CancellationToken ct = default)
        {
            var all   = Folders[(accountId, folderName)];
            var since = long.Parse(sinceMessageId, CultureInfo.InvariantCulture);
            var newer = all.Where(m => since == 0 || Uid(m) > since).ToList();
            if (newer.Count == 0 && AnswersWithTheLastMessage && all.Count > 0) newer = [all.MaxBy(Uid)!];
            return FetchedAsync(folderName, newer);
        }

        Task<IList<string>> IMailService.GetFolderMessageIdsAsync(Guid accountId, string folderName, CancellationToken ct) =>
            Task.FromResult<IList<string>>(Folders[(accountId, folderName)].Select(m => m.MessageId).ToList());
    }

    private sealed record Fixture(MainViewModel Vm, LocalStoreService Store, Server Server, SyncService Sync)
    {
        public List<string> Shown => Vm.Messages.Select(m => m.Subject).Order(StringComparer.Ordinal).ToList();

        public List<string> OnServer(params Guid[] accounts) => Server.Folders
            .Where(f => accounts.Contains(f.Key.Account)).SelectMany(f => f.Value)
            .Select(m => m.Subject).Order(StringComparer.Ordinal).ToList();
    }

    /// <summary>A profile that has already synced everything the server holds.</summary>
    private async Task<Fixture> SyncedAsync(Server server, bool onlineMode = false)
    {
        var store = new LocalStoreService(new ProfileContext(_dir));
        store.Initialize();
        await store.UpsertSummariesAsync(server.Folders.Values.SelectMany(m => m).ToList());

        var config = new StubConfigService();
        var savedView = new SavedView
        {
            Name = "Everything",
            Folders = server.Folders.Keys
                .Select(k => new ViewFolder { AccountId = k.Account, FolderFullName = k.Folder, FolderDisplayName = k.Folder })
                .ToList(),
        };
        var sync = new SyncService(server, store, config, new StubRuleService(), _ui);
        var vm = new MainViewModel(
            server, new StubAccountService(), new StubCredentialService(), store,
            new StubOAuthService(), sync, config,
            new StubCommandRegistry(), new FakeViewService([savedView]), new StubRuleService(),
            new StubSmtpService(), onlineMode: onlineMode, uiDispatcher: _ui);
        // OAuth only so ConnectAllAccountsAsync connects them without a stored password.
        foreach (var id in server.Folders.Keys.Select(k => k.Account).Distinct())
            vm.Accounts.Add(new AccountModel { Id = id, AccountName = id == Work ? "Work" : "Home", Username = $"{id:N}@example.com", AuthType = AuthType.OAuth2Microsoft });
        await vm.ConnectAllAccountsAsync();
        return new Fixture(vm, store, server, sync);
    }

    private static async Task OpenAsync(Fixture f, View view)
    {
        switch (view)
        {
            case View.AllMail:
                await f.Vm.SelectFolderCommand.ExecuteAsync(MainViewModel.AllMailFolder);
                break;
            case View.AccountMail:
                await f.Vm.SelectFolderCommand.ExecuteAsync(new MailFolderModel
                {
                    FullName = $"{MainViewModel.AccountMailPrefix}{Work}", DisplayName = "Work",
                });
                break;
            case View.SavedView:
                await f.Vm.SelectViewCommand.ExecuteAsync(f.Vm.SavedViews.Single().Id.ToString());
                break;
        }
        await Until(() => !f.Vm.IsBusy, "the view to load");
    }

    private static async Task Until(Func<bool> done, string waitingFor)
    {
        var sw = Stopwatch.StartNew();
        while (!done() && sw.ElapsedMilliseconds < 15000)
            await Task.Delay(20, TestContext.Current.CancellationToken);
        Assert.True(done(), $"Gave up waiting for {waitingFor}.");
    }

    private static Guid[] AccountsIn(View view) => view == View.AccountMail ? [Work] : [Work, Home];

    /// <summary>Two Inboxes whose last message by UID is not their newest by date. Home's is its oldest.</summary>
    private static Server TwoInboxes(bool answersWithTheLastMessage) => new()
    {
        AnswersWithTheLastMessage = answersWithTheLastMessage,
        Folders =
        {
            [(Work, "INBOX")] = [Msg(Work, "INBOX", "1", 9), Msg(Work, "INBOX", "2", 1), Msg(Work, "INBOX", "3", 5)],
            [(Home, "INBOX")] = [Msg(Home, "INBOX", "1", 2), Msg(Home, "INBOX", "2", 4), Msg(Home, "INBOX", "3", 8), Msg(Home, "INBOX", "4", 20)],
        },
    };

    [Theory]
    [InlineData(View.AllMail, false)]
    [InlineData(View.AllMail, true)]
    [InlineData(View.AccountMail, false)]
    [InlineData(View.AccountMail, true)]
    [InlineData(View.SavedView, false)]
    [InlineData(View.SavedView, true)]
    public Task NothingNew_EveryCachedMessageStays(View view, bool answersWithTheLastMessage) => _ui.RunAsync(async () =>
    {
        var f = await SyncedAsync(TwoInboxes(answersWithTheLastMessage));

        await OpenAsync(f, view);
        Assert.Equal(f.OnServer(AccountsIn(view)), f.Shown);

        await f.Vm.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(f.OnServer(AccountsIn(view)), f.Shown);
    });

    [Theory]
    [InlineData(View.AllMail)]
    [InlineData(View.AccountMail)]
    [InlineData(View.SavedView)]
    public Task ADelayedMessageArrives_NewerMailStays(View view) => _ui.RunAsync(async () =>
    {
        // Genuinely new mail with an old date: the reply is right, and still says nothing about the rest.
        var f = await SyncedAsync(TwoInboxes(answersWithTheLastMessage: false));
        f.Server.Folders[(Work, "INBOX")].Add(Msg(Work, "INBOX", "4", 15));

        await OpenAsync(f, view);

        Assert.Contains("INBOX 4", f.Shown);
        Assert.Equal(f.OnServer(AccountsIn(view)), f.Shown);
    });

    [Theory]
    [InlineData(View.AllMail, "1")]
    [InlineData(View.AllMail, "2")]
    [InlineData(View.AllMail, "3")]
    [InlineData(View.AccountMail, "1")]
    [InlineData(View.AccountMail, "3")]
    [InlineData(View.SavedView, "1")]
    [InlineData(View.SavedView, "3")]
    public Task AMessageDeletedElsewhere_LeavesTheViewAndTheCacheOnRefresh(View view, string uid) => _ui.RunAsync(async () =>
    {
        var f = await SyncedAsync(TwoInboxes(answersWithTheLastMessage: false));
        await OpenAsync(f, view);
        f.Server.Folders[(Work, "INBOX")].RemoveAll(m => m.MessageId == uid);

        await f.Vm.RefreshCommand.ExecuteAsync(null);

        await Until(() => !f.Vm.Messages.Any(m => m.AccountId == Work && m.MessageId == uid), "the deleted message to leave the view");
        Assert.Equal(f.OnServer(AccountsIn(view)), f.Shown);
        Assert.DoesNotContain(uid, await f.Store.GetAllMessageIdsAsync(Work, "INBOX"));
    });

    [Fact]
    public Task AMessageArchivedElsewhere_StaysInAllMailAsItsOtherCopy() => _ui.RunAsync(async () =>
    {
        // Gmail lists one message in several folders. Archiving it takes it out of the Inbox only, so
        // All Mail still has it, now as the copy in the other folder (#220).
        const string shared = "<archived@example.com>";
        var server = new Server
        {
            Folders =
            {
                [(Work, "INBOX")]   = [Msg(Work, "INBOX", "1", 3), Msg(Work, "INBOX", "2", 1, shared)],
                [(Work, "Archive")] = [Msg(Work, "Archive", "10", 1, shared)],
            },
        };
        var f = await SyncedAsync(server);
        await OpenAsync(f, View.AllMail);
        Assert.Equal(["INBOX 1", "INBOX 2"], f.Shown);

        server.Folders[(Work, "INBOX")].RemoveAll(m => m.MessageId == "2");
        await f.Vm.RefreshCommand.ExecuteAsync(null);

        await Until(() => f.Shown.SequenceEqual(["Archive 10", "INBOX 1"]), "All Mail to show the archived copy");
    });

    [Fact]
    public Task OnGraph_AMessageDeletedElsewhereLeaves() => _ui.RunAsync(async () =>
    {
        // Graph ids are not numbers, so there is no "newer than": each fetch lists the whole window.
        var server = new Server
        {
            Folders = { [(Work, "INBOX")] = [Msg(Work, "INBOX", "AAa", 1), Msg(Work, "INBOX", "AAb", 2), Msg(Work, "INBOX", "AAc", 3)] },
        };
        var f = await SyncedAsync(server);
        await OpenAsync(f, View.AllMail);
        Assert.Equal(3, f.Vm.Messages.Count);

        server.Folders[(Work, "INBOX")].RemoveAll(m => m.MessageId == "AAb");
        await f.Vm.RefreshCommand.ExecuteAsync(null);

        await Until(() => f.Shown.SequenceEqual(["INBOX AAa", "INBOX AAc"]), "the deleted message to leave");
    });

    // ── Letting a message go ─────────────────────────────────────────────────────

    private const string Shared = "<shared@example.com>";

    /// <summary>A Gmail-shaped account: message 2 is in the Inbox and in another folder too.</summary>
    private static Server SharedMessage(string otherFolder = "Archive") => new()
    {
        Folders =
        {
            [(Work, "INBOX")]     = [Msg(Work, "INBOX", "1", 3), Msg(Work, "INBOX", "2", 1, Shared), Msg(Work, "INBOX", "3", 5)],
            [(Work, otherFolder)] = [Msg(Work, otherFolder, "10", 1, Shared)],
        },
    };

    private static MailMessageSummary Row(Fixture f, string subject) => f.Vm.Messages.Single(m => m.Subject == subject);

    private static void OpenMessage(Fixture f, MailMessageSummary row)
    {
        f.Vm.SelectedMessage = row;
        f.Vm.MessageDetail = new MailMessageDetail
        {
            MessageId = row.MessageId, AccountId = row.AccountId, FolderName = row.FolderName, Subject = row.Subject,
            Date = row.Date, InternetMessageId = row.InternetMessageId,
        };
        f.Vm.IsMessageOpen = true;
    }

    [Theory]
    [InlineData(View.AllMail)]
    [InlineData(View.AccountMail)]
    [InlineData(View.SavedView)]
    public Task TheOpenMessageIsArchivedElsewhere_ItStaysOpenAndSelected(View view) => _ui.RunAsync(async () =>
    {
        var f = await SyncedAsync(SharedMessage());
        await OpenAsync(f, view);
        var row = Row(f, "INBOX 2");
        OpenMessage(f, row);
        var place = f.Vm.Messages.IndexOf(row);
        f.Server.Folders[(Work, "INBOX")].RemoveAll(m => m.MessageId == "2");

        // As the background check finds it, with no refresh.
        await f.Sync.ReconcileFolderAsync(f.Vm.Accounts.Single(), new MailFolderModel { AccountId = Work, FullName = "INBOX" }, default);

        await Until(() => row.FolderName == "Archive", "the row to become the other copy");
        Assert.Same(row, f.Vm.SelectedMessage);
        Assert.Equal(place, f.Vm.Messages.IndexOf(row));
        Assert.True(f.Vm.IsMessageOpen);
        // Delete and Archive act on the open message: it has to name the copy that exists.
        Assert.Equal(("10", "Archive"), (f.Vm.MessageDetail!.MessageId, f.Vm.MessageDetail.FolderName));

        f.Vm.SearchText = "shared-nothing-matches";
        f.Vm.SearchText = "";
        Assert.Equal(1, f.Vm.Messages.Count(m => m.InternetMessageId == Shared));
    });

    [Fact]
    public Task TheOnlyOtherCopyIsInTrash_TheMessageLeaves() => _ui.RunAsync(async () =>
    {
        var f = await SyncedAsync(SharedMessage("Trash"));
        await OpenAsync(f, View.AllMail);
        OpenMessage(f, f.Vm.Messages.Single(m => m.InternetMessageId == Shared));
        f.Server.Folders[(Work, "INBOX")].RemoveAll(m => m.MessageId == "2");

        await f.Sync.ReconcileFolderAsync(f.Vm.Accounts.Single(), new MailFolderModel { AccountId = Work, FullName = "INBOX" }, default);

        await Until(() => f.Vm.Messages.All(m => m.InternetMessageId != Shared), "the deleted message to leave");
        Assert.False(f.Vm.IsMessageOpen);
    });

    [Fact]
    public Task TheSelectedMessageIsDeletedElsewhere_SelectionMovesToANeighborAndUnreadIsRight() => _ui.RunAsync(async () =>
    {
        var server = TwoInboxes(answersWithTheLastMessage: false);
        server.Folders[(Work, "INBOX")][1].IsRead = true;
        var f = await SyncedAsync(server);
        await OpenAsync(f, View.AllMail);
        OpenMessage(f, f.Vm.Messages.Single(m => m.AccountId == Work && m.MessageId == "2"));
        var work = f.Vm.Accounts.Single(a => a.Id == Work);
        work.TotalUnread = 2;
        server.Folders[(Work, "INBOX")].RemoveAll(m => m.MessageId == "2");

        await f.Sync.ReconcileFolderAsync(work, new MailFolderModel { AccountId = Work, FullName = "INBOX" }, default);

        await Until(() => f.Vm.Messages.Count == 6, "the message to leave");
        Assert.False(f.Vm.IsMessageOpen);
        Assert.NotNull(f.Vm.SelectedMessage);
        Assert.Contains(f.Vm.SelectedMessage, f.Vm.Messages);
        Assert.Equal(2, work.TotalUnread);   // it was read
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ARefreshReadsTheCacheBeforeTheRemovalIsHeardOf_TheOpenMessageStillSettles(bool archived) => _ui.RunAsync(async () =>
    {
        var f = await SyncedAsync(archived ? SharedMessage() : TwoInboxes(answersWithTheLastMessage: false));
        await OpenAsync(f, View.AllMail);
        await Settled(f);
        OpenMessage(f, f.Vm.Messages.Single(m => m.AccountId == Work && m.MessageId == "2"));
        f.Server.Folders[(Work, "INBOX")].RemoveAll(m => m.MessageId == "2");

        // This thread is held until the cache has let the message go, so the news of it waits its turn.
        var work = f.Vm.Accounts.Single(a => a.Id == Work);
        var check = f.Sync.ReconcileFolderAsync(work, new MailFolderModel { AccountId = Work, FullName = "INBOX" }, default);
#pragma warning disable xUnit1031 // holding this thread is the point
        Assert.True(check.Wait(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken));
#pragma warning restore xUnit1031
        await f.Vm.RefreshCommand.ExecuteAsync(null);
        await Settled(f);

        Assert.Equal(f.OnServer(Work, Home), f.Shown);
        Assert.Equal(archived, f.Vm.IsMessageOpen);
        if (archived) Assert.Equal(("10", "Archive"), (f.Vm.MessageDetail!.MessageId, f.Vm.MessageDetail.FolderName));
        else Assert.Contains(f.Vm.SelectedMessage, f.Vm.Messages);
    });

    [Theory]
    [InlineData(View.AllMail)]
    [InlineData(View.AccountMail)]
    [InlineData(View.SavedView)]
    public Task AMessageTheUserIsDeleting_DoesNotComeBackDuringARefresh(View view) => _ui.RunAsync(async () =>
    {
        var f = await SyncedAsync(TwoInboxes(answersWithTheLastMessage: false));
        await OpenAsync(f, view);
        var answered = new TaskCompletionSource();
        f.Server.DeleteAnswers = answered.Task;
        var seenAgain = false;

        var deleting = f.Vm.DeleteMessagesAsync([f.Vm.Messages.Single(m => m.AccountId == Work && m.MessageId == "2")]);
        // Another message goes at the same time, so the check has something to act on.
        f.Server.Folders[(Work, "INBOX")].RemoveAll(m => m.MessageId == "3");
        f.Vm.PropertyChanged += (_, _) => seenAgain |= f.Vm.Messages.Any(m => m.AccountId == Work && m.MessageId == "2");
        await f.Vm.RefreshCommand.ExecuteAsync(null);
        await Until(() => !f.Vm.Messages.Any(m => m.AccountId == Work && m.MessageId == "3"), "the other message to leave");
        Assert.DoesNotContain(f.Vm.Messages, m => m.AccountId == Work && m.MessageId == "2");

        answered.SetResult();
        await deleting;
        Assert.False(seenAgain);
        Assert.Equal(f.OnServer(AccountsIn(view)), f.Shown);
    });

    [Fact]
    public Task ACopyTheUserIsDeleting_IsNotUsedInPlaceOfOneRemovedElsewhere() => _ui.RunAsync(async () =>
    {
        var f = await SyncedAsync(SharedMessage());
        await OpenAsync(f, View.AllMail);
        var answered = new TaskCompletionSource();
        f.Server.DeleteAnswers = answered.Task;
        var other = (await f.Store.LoadCopiesAsync(Work, [Shared])).Single(m => m.FolderName == "Archive");
        var deleting = f.Vm.DeleteMessagesAsync([other]);
        f.Server.Folders[(Work, "INBOX")].RemoveAll(m => m.MessageId == "2");

        await f.Sync.ReconcileFolderAsync(f.Vm.Accounts.Single(), new MailFolderModel { AccountId = Work, FullName = "INBOX" }, default);

        await Until(() => f.Vm.Messages.All(m => m.InternetMessageId != Shared), "the message to leave");
        answered.SetResult();
        await deleting;
    });

    // ── Taking in a fetch ────────────────────────────────────────────────────────

    [Theory]
    [InlineData(View.AllMail, false)]
    [InlineData(View.AccountMail, false)]
    [InlineData(View.AllMail, true)]
    [InlineData(View.AccountMail, true)]
    public Task MailArrivesWhileTheViewIsFetching_ItStays(View view, bool onlineMode) => _ui.RunAsync(async () =>
    {
        // Graph-shaped ids: every fetch is a listing of the window, made before the new message came.
        var server = new Server
        {
            Folders = { [(Work, "INBOX")] = [Msg(Work, "INBOX", "AAa", 1), Msg(Work, "INBOX", "AAb", 2)] },
        };
        var f = await SyncedAsync(server, onlineMode);
        await OpenAsync(f, view);

        var arrived = false;
        server.BeforeFetchReturns = async _ =>
        {
            if (arrived) return;
            arrived = true;
            server.Folders[(Work, "INBOX")].Add(Msg(Work, "INBOX", "AAnew", 0));
            var inbox = new MailFolderModel { AccountId = Work, FullName = "INBOX", Kind = SpecialFolderKind.Inbox };
            if (onlineMode) await f.Sync.SyncOneFolderOnlineAsync(f.Vm.Accounts.Single(), inbox, default);
            else await f.Sync.SyncOneFolderAsync(f.Vm.Accounts.Single(), inbox, default);
            await Until(() => f.Vm.Messages.Any(m => m.MessageId == "AAnew"), "the new message to be shown");
        };
        await f.Vm.RefreshCommand.ExecuteAsync(null);
        await Settled(f);

        Assert.True(arrived);
        Assert.Equal(["INBOX AAa", "INBOX AAb", "INBOX AAnew"], f.Shown);
    });

    [Theory]
    [InlineData(View.AllMail)]
    [InlineData(View.AccountMail)]
    [InlineData(View.SavedView)]
    public Task MailTheFetchBrings_OutlastsASearchAndIsListedOnce(View view) => _ui.RunAsync(async () =>
    {
        var f = await SyncedAsync(TwoInboxes(answersWithTheLastMessage: false));
        await OpenAsync(f, view);
        f.Server.Folders[(Work, "INBOX")].Add(Msg(Work, "INBOX", "4", 0));
        // The search hides it as it comes in, and another copy comes in by the live sync.
        f.Vm.SearchText = "INBOX 1";
        await f.Vm.RefreshCommand.ExecuteAsync(null);
        await Settled(f);
        Assert.DoesNotContain("INBOX 4", f.Shown);
        await f.Sync.SyncOneFolderAsync(f.Vm.Accounts.Single(a => a.Id == Work),
            new MailFolderModel { AccountId = Work, FullName = "INBOX", Kind = SpecialFolderKind.Inbox }, default);

        f.Vm.SearchText = "";
        await Until(() => f.Shown.Contains("INBOX 4"), "the list to come back");

        Assert.Equal(f.OnServer(AccountsIn(view)), f.Shown);
    });

    [Theory]
    [InlineData(View.AllMail)]
    [InlineData(View.AccountMail)]
    [InlineData(View.SavedView)]
    public Task TheLiveSyncCachesNewMailWhileTheViewIsBeingBuilt_TheViewHasIt(View view) => _ui.RunAsync(async () =>
    {
        // #1309: a saved view over two Inboxes once showed 18 of 19 messages, without the newest. The live
        // sync caches it after the view has read the cache and before the view asks for what is newer.
        var server = TwoInboxes(answersWithTheLastMessage: false);
        server.Folders[(Work, "News")] = [Msg(Work, "News", "1", 6)];
        var f = await SyncedAsync(server);
        var arrived = false;
        server.BeforeFetchReturns = async _ =>
        {
            if (arrived) return;
            arrived = true;
            foreach (var account in f.Vm.Accounts.ToList())
            {
                server.Folders[(account.Id, "INBOX")].Add(Msg(account.Id, "INBOX", "9", 0));
                await f.Sync.SyncOneFolderAsync(account,
                    new MailFolderModel { AccountId = account.Id, FullName = "INBOX", Kind = SpecialFolderKind.Inbox }, default);
            }
        };

        await OpenAsync(f, view);

        Assert.True(arrived);
        var asked = server.Folders.Keys.First(k => AccountsIn(view).Contains(k.Account));
        // The folder whose answer was already on its way is brought up to date by the next refresh.
        Assert.All(f.Vm.Accounts.Where(a => AccountsIn(view).Contains(a.Id) && a.Id != asked.Account),
            a => Assert.Contains(f.Vm.Messages, m => m.AccountId == a.Id && m.MessageId == "9"));
        await f.Vm.RefreshCommand.ExecuteAsync(null);
        await Settled(f);
        Assert.Equal(f.OnServer(AccountsIn(view)), f.Shown);
    });

    [Fact]
    public Task AFolderThatFails_KeepsItsRowsWhenRecipientsAreRefetched() => _ui.RunAsync(async () =>
    {
        var server = TwoInboxes(answersWithTheLastMessage: false);
        server.Folders[(Work, "Projects")] = [Msg(Work, "Projects", "1", 6)];
        foreach (var m in server.Folders.Values.SelectMany(m => m)) m.To = "";
        var f = await SyncedAsync(server);
        foreach (var m in server.Folders.Values.SelectMany(m => m)) m.To = "me@example.com";
        server.FetchFails.Add("Projects");
        f.Vm.ViewMode = ViewMode.To;

        await OpenAsync(f, View.AllMail);

        Assert.Equal(f.OnServer(Work, Home), f.Shown);
        Assert.All(f.Vm.Messages.Where(m => m.FolderName == "INBOX"), m => Assert.Equal("me@example.com", m.To));
    });

    [Fact]
    public Task InOnlineMode_AFolderThatFailsOnRefreshKeepsItsRows() => _ui.RunAsync(async () =>
    {
        var server = TwoInboxes(answersWithTheLastMessage: false);
        server.Folders[(Work, "Projects")] = [Msg(Work, "Projects", "1", 6)];
        var f = await SyncedAsync(server, onlineMode: true);
        await OpenAsync(f, View.AllMail);
        Assert.Equal(f.OnServer(Work, Home), f.Shown);
        server.FetchFails.Add("Projects");
        server.Folders[(Work, "INBOX")].RemoveAll(m => m.MessageId == "2");

        await f.Vm.RefreshCommand.ExecuteAsync(null);

        await Until(() => f.Vm.Messages.Count == 7, "the deleted message to leave");
        Assert.Equal(f.OnServer(Work, Home), f.Shown);
        Assert.Empty(server.Listed);   // no cache to compare with, so no check
    });

    // ── The check itself ─────────────────────────────────────────────────────────

    /// <summary>Waits until the folder check a refresh starts has listed every folder and settled.</summary>
    private static async Task Settled(Fixture f)
    {
        await Until(() => !f.Vm.IsBusy, "the refresh");
        await Task.Delay(300, TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task OnGraph_TheOldestMessageOrAWholeFolderGoingLeaves(bool wholeFolder) => _ui.RunAsync(async () =>
    {
        var server = new Server
        {
            Folders =
            {
                [(Work, "INBOX")] = [Msg(Work, "INBOX", "AAa", 1), Msg(Work, "INBOX", "AAb", 2), Msg(Work, "INBOX", "AAc", 3)],
                [(Work, "News")]  = [Msg(Work, "News", "AAn", 4)],
            },
        };
        var f = await SyncedAsync(server);
        await OpenAsync(f, View.AllMail);
        server.Folders[(Work, "INBOX")].RemoveAll(m => wholeFolder || m.MessageId == "AAc");

        await f.Vm.RefreshCommand.ExecuteAsync(null);

        await Until(() => f.Shown.SequenceEqual(f.OnServer(Work)), "the deleted mail to leave");
    });

    [Fact]
    public Task AListingThatFails_RemovesNothing_AndOtherFoldersAreStillChecked() => _ui.RunAsync(async () =>
    {
        var server = SharedMessage("News");
        var f = await SyncedAsync(server);
        await OpenAsync(f, View.AllMail);
        server.ListingFails.Add("INBOX");
        server.Folders[(Work, "INBOX")].Clear();
        server.Folders[(Work, "News")].Clear();

        await f.Vm.RefreshCommand.ExecuteAsync(null);

        await Until(() => server.Listed.Contains("News"), "the other folder's check");
        await Settled(f);
        Assert.Equal(["INBOX 1", "INBOX 2", "INBOX 3"], f.Shown);
        Assert.Empty(await f.Store.GetAllMessageIdsAsync(Work, "News"));
    });

    [Fact]
    public Task APop3Account_IsNotChecked() => _ui.RunAsync(async () =>
    {
        // Mail collected from a POP3 server may be gone from it, and is kept here on purpose.
        var server = new Server
        {
            Authoritative = false,
            Folders = { [(Work, "INBOX")] = [Msg(Work, "INBOX", "1", 1), Msg(Work, "INBOX", "2", 2)] },
        };
        var f = await SyncedAsync(server);
        server.Folders[(Work, "INBOX")].Clear();

        await OpenAsync(f, View.AllMail);
        await f.Vm.RefreshCommand.ExecuteAsync(null);
        await Settled(f);

        Assert.Equal(["INBOX 1", "INBOX 2"], f.Shown);
        Assert.Empty(server.Listed);
    });

    [Fact]
    public Task GoingToAnotherFolderDuringTheCheck_StopsItAndLeavesThatFolderAlone() => _ui.RunAsync(async () =>
    {
        var server = SharedMessage("News");
        var f = await SyncedAsync(server);
        await OpenAsync(f, View.AllMail);
        var release = new TaskCompletionSource();
        server.Listed.Clear();
        server.BeforeListingReturns = _ => release.Task;
        server.Folders[(Work, "INBOX")].RemoveAll(m => m.MessageId == "1");
        await f.Vm.RefreshCommand.ExecuteAsync(null);
        await Until(() => server.Listed.Count > 0, "the check to start");

        await f.Vm.SelectFolderCommand.ExecuteAsync(f.Vm.Folders.FirstOrDefault(x => x.FullName == "News")
            ?? new MailFolderModel { AccountId = Work, FullName = "News", DisplayName = "News" });
        await Until(() => f.Shown.SequenceEqual(["News 10"]), "the other folder to open");
        var statuses = new List<string>();
        f.Vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(f.Vm.StatusText)) statuses.Add(f.Vm.StatusText); };
        release.SetResult();
        await Settled(f);

        Assert.Equal(["News 10"], f.Shown);
        Assert.DoesNotContain(statuses, s => s.Contains("across all accounts", StringComparison.Ordinal));
    });

    [Theory]
    [InlineData(View.AllMail, "4 messages across all accounts.")]
    [InlineData(View.AccountMail, "1 messages in Work.")]
    [InlineData(View.SavedView, "4 messages in Everything.")]
    public Task SeveralRemovals_AreReportedOnceInTheViewsWords(View view, string expected) => _ui.RunAsync(async () =>
    {
        var server = TwoInboxes(answersWithTheLastMessage: false);
        server.Folders[(Work, "News")] = [Msg(Work, "News", "1", 1), Msg(Work, "News", "2", 2)];
        var f = await SyncedAsync(server);
        await OpenAsync(f, view);
        await Settled(f);
        server.Folders[(Work, "INBOX")].RemoveAll(m => m.MessageId != "1");
        server.Folders[(Work, "News")].Clear();
        server.Folders[(Home, "INBOX")].RemoveAll(m => m.MessageId == "1");
        var release = new TaskCompletionSource();
        server.BeforeListingReturns = _ => release.Task;
        await f.Vm.RefreshCommand.ExecuteAsync(null);
        await Until(() => !f.Vm.IsBusy, "the refresh");
        var statuses = new List<string>();
        f.Vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(f.Vm.StatusText)) statuses.Add(f.Vm.StatusText); };

        release.SetResult();

        await Until(() => statuses.Count > 0, "the status");
        await Settled(f);
        Assert.Equal([expected], statuses);
        Assert.Equal(f.OnServer(AccountsIn(view)), f.Shown);
    });

    [Fact]
    public Task ARefresh_BringsBackWhatAnotherClientRead_AndListsOffTheUiThread() => _ui.RunAsync(async () =>
    {
        var f = await SyncedAsync(TwoInboxes(answersWithTheLastMessage: false));
        await OpenAsync(f, View.AllMail);
        var newest = f.Vm.Messages.Single(m => m.AccountId == Work && m.MessageId == "3");
        Assert.False(newest.IsRead);
        f.Server.Folders[(Work, "INBOX")].Single(m => m.MessageId == "3").IsRead = true;

        await f.Vm.RefreshCommand.ExecuteAsync(null);

        await Until(() => f.Vm.Messages.Single(m => m.AccountId == Work && m.MessageId == "3").IsRead, "the read state");
        Assert.DoesNotContain(Environment.CurrentManagedThreadId, f.Server.ListingThreads);
    });

    [Fact]
    public Task APeriodicCheckThatFindsNothingNew_StillUpdatesTheSyncedTime() => _ui.RunAsync(async () =>
    {
        var f = await SyncedAsync(TwoInboxes(answersWithTheLastMessage: false));
        f.Vm.FallbackSyncIntervalOverride = TimeSpan.FromMilliseconds(100);
        await f.Vm.StartBackgroundSyncAsync();
        f.Vm.LastSyncText = "";

        await Until(() => f.Vm.LastSyncText.StartsWith("Synced ", StringComparison.Ordinal), "the periodic check to finish");
    });

    [Fact]
    public Task CopiesAreFoundByMessageId_InThatAccountOnly_ThroughAnIndex() => _ui.RunAsync(async () =>
    {
        var server = SharedMessage();
        server.Folders[(Home, "INBOX")] = [Msg(Home, "INBOX", "7", 1, Shared)];
        var f = await SyncedAsync(server);

        var copies = await f.Store.LoadCopiesAsync(Work, [Shared, "<unknown@example.com>"]);

        Assert.Equal(["Archive 10", "INBOX 2"], copies.Select(m => m.Subject).Order(StringComparer.Ordinal));
        Assert.Empty(await f.Store.LoadCopiesAsync(Work, []));
        using var conn = new SqliteConnection($"Data Source={Path.Combine(_dir, "mail.db")}");
        conn.Open();
        using var plan = conn.CreateCommand();
        plan.CommandText = "EXPLAIN QUERY PLAN SELECT unique_id FROM MessageSummary WHERE account_id='a' AND internet_message_id IN ('b');";
        using var steps = plan.ExecuteReader();
        Assert.True(steps.Read());
        Assert.Contains("idx_summary_message_id", steps.GetString(3), StringComparison.Ordinal);
    });
}

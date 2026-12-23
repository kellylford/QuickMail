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

    public void Dispose()
    {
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

        private static MailMessageSummary Copy(MailMessageSummary m) =>
            new()
            {
                MessageId = m.MessageId, AccountId = m.AccountId, FolderName = m.FolderName, From = m.From,
                To = m.To, Subject = m.Subject, Date = m.Date, InternetMessageId = m.InternetMessageId,
            };

        private static long Uid(MailMessageSummary m) =>
            long.TryParse(m.MessageId, NumberStyles.None, CultureInfo.InvariantCulture, out var uid) ? uid : 0;

        public override Task<List<MailFolderModel>> GetFoldersAsync(Guid accountId, CancellationToken ct = default) =>
            Task.FromResult(Folders.Keys.Where(k => k.Account == accountId).Select(k => new MailFolderModel
            {
                AccountId = accountId, FullName = k.Folder, DisplayName = k.Folder,
                Kind = k.Folder == "INBOX" ? SpecialFolderKind.Inbox : SpecialFolderKind.None,
            }).ToList());

        public override Task<List<MailMessageSummary>> GetMessagesSinceDateAsync(
            Guid accountId, string folderName, DateTime since, CancellationToken ct = default) =>
            Task.FromResult(Folders[(accountId, folderName)].Where(m => m.Date.UtcDateTime >= since).Select(Copy).ToList());

        public override Task<List<MailMessageSummary>> GetMessagesSinceAsync(
            Guid accountId, string folderName, string sinceMessageId, int initialCount, CancellationToken ct = default)
        {
            var all   = Folders[(accountId, folderName)];
            var since = long.Parse(sinceMessageId, CultureInfo.InvariantCulture);
            var newer = all.Where(m => Uid(m) > since).ToList();
            if (newer.Count == 0 && AnswersWithTheLastMessage && all.Count > 0) newer = [all.MaxBy(Uid)!];
            return Task.FromResult(newer.Select(Copy).ToList());
        }

        Task<IList<string>> IMailService.GetFolderMessageIdsAsync(Guid accountId, string folderName, CancellationToken ct) =>
            Task.FromResult<IList<string>>(Folders[(accountId, folderName)].Select(m => m.MessageId).ToList());
    }

    private sealed record Fixture(MainViewModel Vm, LocalStoreService Store, Server Server)
    {
        public List<string> Shown => Vm.Messages.Select(m => m.Subject).Order(StringComparer.Ordinal).ToList();

        public List<string> OnServer(params Guid[] accounts) => Server.Folders
            .Where(f => accounts.Contains(f.Key.Account)).SelectMany(f => f.Value)
            .Select(m => m.Subject).Order(StringComparer.Ordinal).ToList();
    }

    /// <summary>A profile that has already synced everything the server holds.</summary>
    private async Task<Fixture> SyncedAsync(Server server)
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
        var vm = new MainViewModel(
            server, new StubAccountService(), new StubCredentialService(), store,
            new StubOAuthService(), new SyncService(server, store, config, new StubRuleService()), config,
            new StubCommandRegistry(), new FakeViewService([savedView]), new StubRuleService(),
            new StubSmtpService());
        // OAuth only so ConnectAllAccountsAsync connects them without a stored password.
        foreach (var id in server.Folders.Keys.Select(k => k.Account).Distinct())
            vm.Accounts.Add(new AccountModel { Id = id, AccountName = id == Work ? "Work" : "Home", Username = $"{id:N}@example.com", AuthType = AuthType.OAuth2Microsoft });
        await vm.ConnectAllAccountsAsync();
        return new Fixture(vm, store, server);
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
    public async Task NothingNew_EveryCachedMessageStays(View view, bool answersWithTheLastMessage)
    {
        var f = await SyncedAsync(TwoInboxes(answersWithTheLastMessage));

        await OpenAsync(f, view);
        Assert.Equal(f.OnServer(AccountsIn(view)), f.Shown);

        await f.Vm.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(f.OnServer(AccountsIn(view)), f.Shown);
    }

    [Theory]
    [InlineData(View.AllMail)]
    [InlineData(View.AccountMail)]
    [InlineData(View.SavedView)]
    public async Task ADelayedMessageArrives_NewerMailStays(View view)
    {
        // Genuinely new mail with an old date: the reply is right, and still says nothing about the rest.
        var f = await SyncedAsync(TwoInboxes(answersWithTheLastMessage: false));
        f.Server.Folders[(Work, "INBOX")].Add(Msg(Work, "INBOX", "4", 15));

        await OpenAsync(f, view);

        Assert.Contains("INBOX 4", f.Shown);
        Assert.Equal(f.OnServer(AccountsIn(view)), f.Shown);
    }

    [Theory]
    [InlineData(View.AllMail, "1")]
    [InlineData(View.AllMail, "2")]
    [InlineData(View.AllMail, "3")]
    [InlineData(View.AccountMail, "1")]
    [InlineData(View.AccountMail, "3")]
    [InlineData(View.SavedView, "1")]
    [InlineData(View.SavedView, "3")]
    public async Task AMessageDeletedElsewhere_LeavesTheViewAndTheCacheOnRefresh(View view, string uid)
    {
        var f = await SyncedAsync(TwoInboxes(answersWithTheLastMessage: false));
        await OpenAsync(f, view);
        f.Server.Folders[(Work, "INBOX")].RemoveAll(m => m.MessageId == uid);

        await f.Vm.RefreshCommand.ExecuteAsync(null);

        await Until(() => !f.Vm.Messages.Any(m => m.AccountId == Work && m.MessageId == uid), "the deleted message to leave the view");
        Assert.Equal(f.OnServer(AccountsIn(view)), f.Shown);
        Assert.DoesNotContain(uid, await f.Store.GetAllMessageIdsAsync(Work, "INBOX"));
    }

    [Fact]
    public async Task AMessageArchivedElsewhere_StaysInAllMailAsItsOtherCopy()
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
    }

    [Fact]
    public async Task AFolderAnsweredWithAListing_StillDropsWhatItLeavesOut()
    {
        // Graph ids are not numbers, so there is no "newer than": each fetch lists the whole window, and
        // that reply does show a deletion.
        var server = new Server
        {
            Folders = { [(Work, "INBOX")] = [Msg(Work, "INBOX", "AAa", 1), Msg(Work, "INBOX", "AAb", 2), Msg(Work, "INBOX", "AAc", 3)] },
        };
        var f = await SyncedAsync(server);
        await OpenAsync(f, View.AllMail);
        Assert.Equal(3, f.Vm.Messages.Count);

        server.Folders[(Work, "INBOX")].RemoveAll(m => m.MessageId == "AAb");
        await f.Vm.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(["INBOX AAa", "INBOX AAc"], f.Shown);
    }
}

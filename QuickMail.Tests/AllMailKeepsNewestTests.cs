// All Mail, an account's own All Mail and a saved view keep a folder's newest message (#1385), and still
// lose what was deleted elsewhere.
//
// Those views ask an IMAP server only for mail newer than the cache holds, and took the answer for a listing:
// any shown message dated after the oldest one in it, and not in it, was taken for deleted. A folder's last
// message is often not its newest by date (one moved in, a delayed delivery), so the newest one left the view.
//
// These run the real LocalStoreService and SyncService behind MainViewModel, against a small in-memory server.

using System;
using System.Collections.Generic;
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

public sealed class AllMailKeepsNewestTests : IDisposable
{
    private static readonly Guid Work = Guid.NewGuid();
    private static readonly Guid Home = Guid.NewGuid();
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;
    private const string Shared = "<shared@example.com>";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"QuickMailNewest-{Guid.NewGuid():N}");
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
        MessageId = id, AccountId = account, FolderName = folder, From = "someone@example.com", To = "me@example.com",
        Subject = $"{folder} {id}", Date = Now.AddDays(-daysAgo),
        InternetMessageId = messageId ?? $"<{folder}.{id}@{account:N}>",
    };

    private sealed class Server : StubImapMailServiceBase, IMailService
    {
        public Dictionary<(Guid Account, string Folder), List<MailMessageSummary>> Folders { get; } = [];
        /// <summary>As Microsoft 365: no "newer than", so each fetch lists the newest messages again.</summary>
        public bool IsGraph { get; init; }
        /// <summary>False as for POP3, where a message missing from the server is still the user's.</summary>
        public bool Authoritative { get; init; } = true;
        /// <summary>What was asked to be moved, deleted or copied out: the call, folder and ids.</summary>
        public List<string> Asked { get; } = [];
        /// <summary>Runs while the first of those is waiting for its answer.</summary>
        public Func<Task>? Meanwhile { get; set; }

        private async Task AskedAsync(string call, string folder, IEnumerable<string> ids)
        {
            Asked.Add($"{call} {folder} {string.Join(",", ids)}");
            if (Meanwhile is not { } work) return;
            Meanwhile = null;
            await work();
        }

        private static List<MailMessageSummary> Copies(IEnumerable<MailMessageSummary> found) => found.Select(m =>
        {
            var copy = new MailMessageSummary();
            copy.CopyLoadedStateFrom(m);
            return copy;
        }).ToList();

        private static uint Uid(MailMessageSummary m) => uint.Parse(m.MessageId, CultureInfo.InvariantCulture);

        bool IMailService.ListingIsAuthoritativeForDeletions(Guid accountId) => Authoritative;

        public override Task<List<MailFolderModel>> GetFoldersAsync(Guid accountId, CancellationToken ct = default) =>
            Task.FromResult(Folders.Keys.Where(k => k.Account == accountId).Select(k => new MailFolderModel
            {
                AccountId = accountId, FullName = k.Folder, DisplayName = k.Folder,
                Kind = k.Folder switch
                {
                    "INBOX" => SpecialFolderKind.Inbox, "Archive" => SpecialFolderKind.Archive, _ => SpecialFolderKind.None,
                },
            }).ToList());

        public override Task<List<MailMessageSummary>> GetMessagesSinceAsync(
            Guid accountId, string folderName, string sinceMessageId, int initialCount, CancellationToken ct = default)
        {
            var all = Folders[(accountId, folderName)];
            if (IsGraph || sinceMessageId == "0" || all.Count == 0) return Task.FromResult(Copies(all));
            // A server answers "n+1:*" with the folder's last message when nothing is newer.
            var since = uint.Parse(sinceMessageId, CultureInfo.InvariantCulture);
            var newer = all.Where(m => Uid(m) > since).ToList();
            return Task.FromResult(Copies(newer.Count > 0 ? newer : [all.MaxBy(Uid)!]));
        }

        public override Task<List<MailMessageSummary>> GetMessagesSinceDateAsync(
            Guid accountId, string folderName, DateTime since, CancellationToken ct = default) =>
            Task.FromResult(Copies(Folders[(accountId, folderName)].Where(m => m.Date.UtcDateTime >= since)));

        public override Task<List<MailMessageSummary>> GetMessageSummariesAsync(
            Guid accountId, string folderName, int maxMessages, CancellationToken ct = default) =>
            Task.FromResult(Copies(Folders[(accountId, folderName)]));

        Task<IList<string>> IMailService.GetFolderMessageIdsAsync(Guid accountId, string folderName, CancellationToken ct) =>
            Task.FromResult<IList<string>>(Folders[(accountId, folderName)].Select(m => m.MessageId).ToList());

        public override Task<IReadOnlyList<(string Id, DateTimeOffset ReceivedUtc, bool IsRead)>> GetFolderMessageIdDatesAsync(
            Guid accountId, string folderName, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<(string, DateTimeOffset, bool)>>(
                Folders[(accountId, folderName)].Select(m => (m.MessageId, m.Date, m.IsRead)).ToList());

        public override Task MoveToTrashBatchAsync(Guid accountId, string folderName, IList<string> messageIds, CancellationToken ct = default) =>
            AskedAsync("trash", folderName, messageIds);

        public override Task MoveMessagesAsync(Guid accountId, string folderName, IList<string> messageIds, string destinationFolder, CancellationToken ct = default) =>
            AskedAsync("move", folderName, messageIds);

        bool IMailService.CanAppendMessages(Guid accountId) => true;

        async Task IMailService.CopyOriginalMessageToAsync(Guid accountId, string folderName, string messageId, Stream destination, CancellationToken ct)
        {
            await AskedAsync("copy", folderName, [messageId]);
            destination.WriteByte(1);
        }

        Task IMailService.AppendMessageAsync(Guid accountId, string folderName, Stream original, bool isRead, bool isFlagged,
            DateTimeOffset received, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed record Fixture(MainViewModel Vm, LocalStoreService Store, Server Server, SyncService Sync)
    {
        public List<string> Shown => Vm.Messages.Select(m => m.Subject).Order(StringComparer.Ordinal).ToList();

        /// <summary>What the periodic check does for each folder.</summary>
        public async Task CheckFoldersAsync()
        {
            foreach (var (account, folder) in Server.Folders.Keys)
                await Sync.SyncFolderFullAsync(Vm.Accounts.Single(a => a.Id == account),
                    new MailFolderModel { AccountId = account, FullName = folder, DisplayName = folder }, default);
            await Task.Yield();   // what it posted has its turn
        }
    }

    /// <summary>A profile that has already synced everything the server holds.</summary>
    private async Task<Fixture> SyncedAsync(Server server, bool onlineMode = false)
    {
        var store = new LocalStoreService(new ProfileContext(_dir));
        store.Initialize();
        if (!onlineMode) await store.UpsertSummariesAsync(server.Folders.Values.SelectMany(m => m).ToList());
        var config = new StubConfigService();
        var savedView = new SavedView
        {
            Name = "Everything",
            Folders = server.Folders.Keys
                .Select(k => new ViewFolder { AccountId = k.Account, FolderFullName = k.Folder, FolderDisplayName = k.Folder }).ToList(),
        };
        var sync = new SyncService(server, store, config, new StubRuleService(), _ui);
        var vm = new MainViewModel(
            server, new StubAccountService(), new StubCredentialService(), store, new StubOAuthService(), sync, config,
            new StubCommandRegistry(), new FakeViewService([savedView]), new StubRuleService(), new StubSmtpService(),
            onlineMode: onlineMode, uiDispatcher: _ui);
        // OAuth only so ConnectAllAccountsAsync connects them without a stored password.
        foreach (var id in server.Folders.Keys.Select(k => k.Account).Distinct())
            vm.Accounts.Add(new AccountModel
            {
                Id = id, AccountName = $"{id:N}", Username = $"{id:N}@example.com", AuthType = AuthType.OAuth2Microsoft,
                BackendKind = server.IsGraph ? BackendKind.MicrosoftGraph : BackendKind.ImapSmtp,
            });
        await vm.ConnectAllAccountsAsync();
        return new Fixture(vm, store, server, sync);
    }

    private static async Task OpenAsync(Fixture f, View view)
    {
        await (view switch
        {
            View.AllMail => f.Vm.SelectFolderCommand.ExecuteAsync(MainViewModel.AllMailFolder),
            View.AccountMail => f.Vm.SelectFolderCommand.ExecuteAsync(new MailFolderModel
            {
                FullName = $"{MainViewModel.AccountMailPrefix}{Work}", DisplayName = "Work",
            }),
            _ => f.Vm.SelectViewCommand.ExecuteAsync(f.Vm.SavedViews.Single().Id.ToString()),
        });
        for (var i = 0; i < 500 && f.Vm.IsBusy; i++) await Task.Delay(20, TestContext.Current.CancellationToken);
        Assert.False(f.Vm.IsBusy, "The view did not finish loading.");
    }

    private static Task RefreshAsync(Fixture f) => f.Vm.RefreshCommand.ExecuteAsync(null);

    /// <summary>Message 2 is the newest by date, message 3 the last to reach the Inbox. A second folder too,
    /// since a saved view of one folder opens the folder itself.</summary>
    private static Server Inbox(bool authoritative = true) => new()
    {
        Authoritative = authoritative,
        Folders =
        {
            [(Work, "INBOX")] = [Msg(Work, "INBOX", "1", 9), Msg(Work, "INBOX", "2", 1), Msg(Work, "INBOX", "3", 5)],
            [(Work, "Other")] = [Msg(Work, "Other", "1", 3)],
        },
    };

    [Theory]
    [InlineData(View.AllMail)]
    [InlineData(View.AccountMail)]
    [InlineData(View.SavedView)]
    public Task TheNewestMessageStays_WhenTheViewOpensAndOnF5(View view) => _ui.RunAsync(async () =>
    {
        var f = await SyncedAsync(Inbox());

        await OpenAsync(f, view);
        Assert.Equal(["INBOX 1", "INBOX 2", "INBOX 3", "Other 1"], f.Shown);
        await RefreshAsync(f);
        Assert.Equal(["INBOX 1", "INBOX 2", "INBOX 3", "Other 1"], f.Shown);

        // Mail that is new and has an old date says nothing about the rest either.
        f.Server.Folders[(Work, "INBOX")].Add(Msg(Work, "INBOX", "4", 15));
        await RefreshAsync(f);
        Assert.Equal(["INBOX 1", "INBOX 2", "INBOX 3", "INBOX 4", "Other 1"], f.Shown);
    });

    [Theory]
    [InlineData(View.AllMail, "2")]
    [InlineData(View.AllMail, "3")]
    [InlineData(View.AccountMail, "2")]
    [InlineData(View.SavedView, "2")]
    public Task OnImap_AMessageDeletedElsewhereLeaves_OnceItsFolderIsChecked(View view, string id) => _ui.RunAsync(async () =>
    {
        var f = await SyncedAsync(Inbox());
        await OpenAsync(f, view);
        f.Server.Folders[(Work, "INBOX")].RemoveAll(m => m.MessageId == id);

        await f.CheckFoldersAsync();

        Assert.DoesNotContain($"INBOX {id}", f.Shown);
        Assert.Equal(3, f.Vm.Messages.Count);
        await RefreshAsync(f);
        Assert.DoesNotContain($"INBOX {id}", f.Shown);
        Assert.DoesNotContain(id, await f.Store.GetAllMessageIdsAsync(Work, "INBOX"));
    });

    [Fact]
    public Task InGmail_AMessageDeletedElsewhereLeaves_AndAnArchivedOneStays() => _ui.RunAsync(async () =>
    {
        // One message under two labels: a copy in each folder, one row.
        var server = Inbox();
        server.Folders[(Work, "INBOX")].Add(Msg(Work, "INBOX", "4", 2, Shared));
        server.Folders[(Work, "Other")].Add(Msg(Work, "Other", "2", 2, Shared));
        var f = await SyncedAsync(server);
        await OpenAsync(f, View.AllMail);

        server.Folders[(Work, "INBOX")].RemoveAll(m => m.InternetMessageId == Shared);
        await f.CheckFoldersAsync();
        await RefreshAsync(f);
        Assert.Contains("Other 2", f.Shown);

        server.Folders[(Work, "Other")].RemoveAll(m => m.InternetMessageId == Shared);
        await f.CheckFoldersAsync();
        await RefreshAsync(f);
        Assert.Equal(["INBOX 1", "INBOX 2", "INBOX 3", "Other 1"], f.Shown);
    });

    [Theory]
    [InlineData(View.AllMail)]
    [InlineData(View.AccountMail)]
    [InlineData(View.SavedView)]
    public Task OnMicrosoft365_AMessageDeletedElsewhereLeavesOnF5(View view) => _ui.RunAsync(async () =>
    {
        var server = new Server
        {
            IsGraph = true,
            Folders =
            {
                [(Work, "INBOX")] = [Msg(Work, "INBOX", "AAa", 9), Msg(Work, "INBOX", "AAb", 1), Msg(Work, "INBOX", "AAc", 5)],
                [(Work, "Other")] = [Msg(Work, "Other", "AAd", 3)],
            },
        };
        var f = await SyncedAsync(server);
        await OpenAsync(f, view);
        Assert.Equal(4, f.Vm.Messages.Count);
        server.Folders[(Work, "INBOX")].RemoveAll(m => m.MessageId == "AAb");

        await RefreshAsync(f);
        Assert.Equal(["INBOX AAa", "INBOX AAc", "Other AAd"], f.Shown);

        await f.CheckFoldersAsync();
        Assert.DoesNotContain("AAb", await f.Store.GetAllMessageIdsAsync(Work, "INBOX"));
    });

    [Fact]
    public Task OnPop3_AMessageGoneFromTheServerStays_UntilItIsDeletedHere() => _ui.RunAsync(async () =>
    {
        var f = await SyncedAsync(Inbox(authoritative: false));
        await OpenAsync(f, View.AllMail);
        f.Server.Folders[(Work, "INBOX")].RemoveAll(m => m.MessageId == "2");

        await f.CheckFoldersAsync();
        await RefreshAsync(f);
        Assert.Contains("INBOX 2", f.Shown);

        await f.Vm.DeleteMessagesAsync([f.Vm.Messages.Single(m => m.Subject == "INBOX 2")]);
        await RefreshAsync(f);
        Assert.DoesNotContain("INBOX 2", f.Shown);
    });

    [Theory]
    [InlineData(View.AllMail)]
    [InlineData(View.AccountMail)]
    [InlineData(View.SavedView)]
    public Task InOnlineMode_AMessageDeletedElsewhereLeavesOnF5(View view) => _ui.RunAsync(async () =>
    {
        var f = await SyncedAsync(Inbox(), onlineMode: true);
        await OpenAsync(f, view);
        Assert.Equal(["INBOX 1", "INBOX 2", "INBOX 3", "Other 1"], f.Shown);
        f.Server.Folders[(Work, "INBOX")].RemoveAll(m => m.MessageId == "2");

        await RefreshAsync(f);

        Assert.Equal(["INBOX 1", "INBOX 3", "Other 1"], f.Shown);
    });

    // ── What the server is asked to take out ─────────────────────────────────────

    [Fact]
    public Task MovingToAnotherAccount_ARefreshMeanwhile_DoesNotChangeWhichMessageIsDeleted() => _ui.RunAsync(async () =>
    {
        // The row's copy leaves the Inbox during the move, and F5 reads the cache before the list is told: the
        // row becomes the other copy, whose id is an unrelated message's in the Inbox.
        var server = Inbox();
        server.Folders[(Work, "INBOX")].Add(Msg(Work, "INBOX", "10", 7));
        server.Folders[(Work, "INBOX")].Add(Msg(Work, "INBOX", "4", 2, Shared));
        server.Folders[(Work, "Other")].Add(Msg(Work, "Other", "10", 2, Shared));
        server.Folders[(Home, "INBOX")] = [Msg(Home, "INBOX", "1", 2)];
        var f = await SyncedAsync(server);
        await OpenAsync(f, View.AllMail);
        var row = f.Vm.Messages.Single(m => m.InternetMessageId == Shared);
        Assert.Equal("4", row.MessageId);
        server.Meanwhile = async () =>
        {
            server.Folders[(Work, "INBOX")].RemoveAll(m => m.MessageId == "4");
            await f.Store.DeleteSummariesAsync(Work, "INBOX", ["4"]);
            await RefreshAsync(f);
            Assert.Equal(("10", "Other"), (row.MessageId, row.FolderName));
        };

        await f.Vm.MoveSelectedMessagesToFolderAsync([row], new MailFolderModel { AccountId = Home, FullName = "INBOX", DisplayName = "INBOX" });

        Assert.Equal(["copy INBOX 4", "trash INBOX 4"], server.Asked);
        Assert.Contains("10", await f.Store.GetAllMessageIdsAsync(Work, "INBOX"));
    });

    [Theory]
    [InlineData("trash")]
    [InlineData("move")]
    [InlineData("archive")]
    public Task FromSeveralFolders_TheServerIsAskedForWhatWasChosen(string action) => _ui.RunAsync(async () =>
    {
        var server = Inbox();
        server.Folders[(Work, "Archive")] = [];
        var f = await SyncedAsync(server);
        await OpenAsync(f, View.AllMail);
        var second = f.Vm.Messages.Single(m => m.Subject == "Other 1");
        List<MailMessageSummary> chosen = [f.Vm.Messages.Single(m => m.Subject == "INBOX 3"), second];
        // The second folder's row comes to stand for another copy while the first folder's request is out.
        server.Meanwhile = () => { second.CopyLoadedStateFrom(Msg(Work, "INBOX", "9", 3)); return Task.CompletedTask; };

        await (action switch
        {
            "trash" => f.Vm.DeleteMessagesAsync(chosen),
            "archive" => f.Vm.ArchiveMessagesAsync(chosen),
            _ => f.Vm.MoveSelectedMessagesToFolderAsync(chosen, new MailFolderModel { AccountId = Work, FullName = "Archive", DisplayName = "Archive" }),
        });

        var call = action == "trash" ? "trash" : "move";
        Assert.Equal([$"{call} INBOX 3", $"{call} Other 1"], server.Asked);
    });
}

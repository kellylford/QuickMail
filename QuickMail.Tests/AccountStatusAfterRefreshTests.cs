// An account shown as disconnected comes back on a Refresh (F5) or Send and Receive (F9) that
// reaches its server, even when its folder list is the same as before (#1137).
//
// MainViewModel.RefreshAllFolderListsAsync once updated the account's status only when the folder
// tree's shape changed. A listing that succeeded with the same folders put the account back in the
// connected set but left its row in the Accounts list saying "disconnected", and never told the
// connectivity service the account had answered, so the app could go on saying "Offline".
//
// The other half: a POP3 account's folder list is read from the local store, so it must never be
// taken as word from the server. Treating it so would report a down POP3 server reachable on every
// F5 and put the app back "online" while every real server is down.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

public sealed class AccountStatusAfterRefreshTests
{
    /// <summary>
    /// A server that lists the same folders every time, as new models, and can be made to fail.
    /// With <see cref="InLocalStore"/> it answers like POP3: its folders come from the local store.
    /// </summary>
    private sealed class SameFolders : StubImapMailServiceBase, IMailService
    {
        private volatile bool _fail;
        public bool Fail { get => _fail; set => _fail = value; }
        public bool InLocalStore { get; init; }

        bool IMailService.FoldersLiveInLocalStore(Guid accountId) => InLocalStore;

        // As Pop3MailService answers: only a signed-in account's Inbox fetch, which collects.
        bool IMailService.CallReachesServer(Guid accountId, string? folderName) =>
            !InLocalStore || (folderName is not null && string.Equals(folderName, "INBOX", StringComparison.OrdinalIgnoreCase)
                              && IsConnected(accountId));

        public override Task<List<MailFolderModel>> GetFoldersAsync(Guid accountId, CancellationToken ct = default)
        {
            if (Fail) throw new System.Net.Sockets.SocketException(10060);
            return Task.FromResult(new List<MailFolderModel>
            {
                new() { AccountId = accountId, FullName = "INBOX", DisplayName = "Inbox", Kind = SpecialFolderKind.Inbox, UnreadCount = 2 },
                new() { AccountId = accountId, FullName = "Archive", DisplayName = "Archive" },
            });
        }
    }

    private sealed class Fixture
    {
        public SameFolders Server { get; }
        public StubConnectivityService Connectivity { get; } = new();
        public StubSyncService Sync { get; } = new();
        public AccountModel Account { get; } = new()
        {
            AccountName = "Work", Username = "work@example.com", AuthType = AuthType.OAuth2Microsoft,
        };
        public MainViewModel Vm { get; }

        public Fixture(bool pop3 = false)
        {
            Server = new SameFolders { InLocalStore = pop3 };
            Vm = new MainViewModel(
                Server, new StubAccountService(), new StubCredentialService(),
                new StubLocalStoreService(), new StubOAuthService(), Sync,
                new StubConfigService(), new StubCommandRegistry(), new StubViewService(),
                new StubRuleService(), new StubSmtpService(),
                connectivity: Connectivity);
            Vm.Accounts.Add(Account);
        }

        /// <summary>
        /// Connects, then has the connectivity service report the account unreachable: the account list
        /// shows it disconnected and it leaves the connected set, as after a dropped connection.
        /// </summary>
        public async Task<Fixture> ConnectedThenDroppedAsync()
        {
            await Vm.ConnectAllAccountsAsync();
            Assert.True(Account.IsConnected);
            Assert.NotNull(InboxNode);

            Connectivity.RaiseAccountOnlineChanged(Account.Id, false);
            Assert.False(Account.IsConnected);
            Assert.False(Vm.IsAccountReady(Account.Id));
            Connectivity.Notes.Clear();
            return this;
        }

        public FolderTreeNode? InboxNode => Flatten(Vm.FolderTree)
            .FirstOrDefault(n => n.Folder is { } mf && mf.AccountId == Account.Id && mf.FullName == "INBOX");

        public Task RunAsync(string command) => command switch
        {
            "Refresh"          => Vm.RefreshCommand.ExecuteAsync(null),
            "Send and Receive" => Vm.SendAndReceiveCommand.ExecuteAsync(null),
            _ => throw new ArgumentOutOfRangeException(nameof(command), command, null),
        };
    }

    private static IEnumerable<FolderTreeNode> Flatten(IEnumerable<FolderTreeNode> nodes) =>
        nodes.SelectMany(n => Flatten(n.Children).Prepend(n));

    [Fact]
    public async Task ARefreshThatReachesTheServerWithTheSameFoldersShowsTheAccountConnected()
    {
        // No help from anything else: the app is offline (its only account is down) until the
        // refresh's own result says otherwise. Refresh asks the server whether or not it is offline.
        var f = await new Fixture().ConnectedThenDroppedAsync();
        Assert.False(f.Connectivity.IsOnline);
        var inboxNode = f.InboxNode;

        await f.RunAsync("Refresh");

        Assert.True(f.Account.IsConnected, "The Accounts list still shows the account as disconnected.");
        Assert.True(f.Vm.IsAccountReady(f.Account.Id));
        Assert.Contains((f.Account.Id, "refresh-folder-lists", true), f.Connectivity.Notes);
        Assert.Equal(AccountConnectivity.Online, f.Connectivity.AccountState(f.Account.Id));
        Assert.True(f.Connectivity.IsOnline);
        Assert.Equal(2, f.Account.TotalUnread);
        Assert.Equal("1 account connected", f.Vm.ConnectionStatusText);
        // Nothing about the tree's shape changed, so it was not rebuilt: same node, focus undisturbed.
        Assert.Same(inboxNode, f.InboxNode);
    }

    [Fact]
    public async Task SendAndReceiveThatReachesTheServerWithTheSameFoldersShowsTheAccountConnected()
    {
        var f = await new Fixture().ConnectedThenDroppedAsync();
        // Send and Receive skips the server entirely while the app is known to be offline (the
        // next tests), so the app is online here: with more accounts, another one answering keeps it so.
        f.Connectivity.IsOnline = true;
        var inboxNode = f.InboxNode;

        await f.RunAsync("Send and Receive");

        Assert.True(f.Account.IsConnected, "The Accounts list still shows the account as disconnected.");
        Assert.True(f.Vm.IsAccountReady(f.Account.Id));
        Assert.Contains((f.Account.Id, "refresh-folder-lists", true), f.Connectivity.Notes);
        Assert.Equal(AccountConnectivity.Online, f.Connectivity.AccountState(f.Account.Id));
        Assert.Equal(2, f.Account.TotalUnread);
        Assert.Equal("1 account connected", f.Vm.ConnectionStatusText);
        Assert.Same(inboxNode, f.InboxNode);
    }

    [Fact]
    public async Task ARefreshOfAPop3AccountNeverReportsItsServerReachable()
    {
        // The folder list came from the local store. Whatever the store says, the server may be down.
        var f = await new Fixture(pop3: true).ConnectedThenDroppedAsync();

        await f.RunAsync("Refresh");

        Assert.False(f.Account.IsConnected);
        Assert.False(f.Vm.IsAccountReady(f.Account.Id));
        Assert.DoesNotContain(f.Connectivity.Notes, n => n.AccountId == f.Account.Id && n.Source == "refresh-folder-lists");
    }

    [Fact]
    public async Task SendAndReceiveReconnectsADroppedPop3AccountAndCollectsItsMail()
    {
        // As other mail programs' Send/Receive tries every account: the folder list cannot bring a
        // POP3 account back, so F9 connects it, then collects.
        var f = await new Fixture(pop3: true).ConnectedThenDroppedAsync();
        f.Connectivity.IsOnline = true;

        await f.RunAsync("Send and Receive");

        Assert.Contains(f.Sync.FolderSyncs, s => s.AccountId == f.Account.Id && s.Folder == "INBOX");
        Assert.True(f.Account.IsConnected);
        Assert.True(f.Vm.IsAccountReady(f.Account.Id));
        Assert.Contains((f.Account.Id, "send-receive-connect", true), f.Connectivity.Notes);
        Assert.Contains((f.Account.Id, "send-receive-collect", true), f.Connectivity.Notes);
        Assert.DoesNotContain(f.Connectivity.Notes, n => n.Source == "refresh-folder-lists");
        Assert.Equal(AccountConnectivity.Online, f.Connectivity.AccountState(f.Account.Id));
    }

    [Fact]
    public async Task SendAndReceiveWhileKnownOfflineLeavesTheAccountOffline()
    {
        // Offline (#637), F9 does not ask the server and says so; nothing it does may report the
        // account as having answered.
        var f = await new Fixture().ConnectedThenDroppedAsync();
        Assert.False(f.Connectivity.IsOnline);

        await f.RunAsync("Send and Receive");

        Assert.False(f.Account.IsConnected);
        Assert.False(f.Vm.IsAccountReady(f.Account.Id));
        Assert.DoesNotContain(f.Connectivity.Notes, n => n.AccountId == f.Account.Id && n.Reachable);
        Assert.Equal(AccountConnectivity.Offline, f.Connectivity.AccountState(f.Account.Id));
        Assert.Equal("Offline", f.Vm.ConnectionStatusText);
    }

    [Fact]
    public async Task ARefreshWhoseListingFailsLeavesTheAccountDisconnected()
    {
        var f = await new Fixture().ConnectedThenDroppedAsync();
        f.Server.Fail = true;

        await f.RunAsync("Refresh");

        // Only the folder listing is under test here: a message fetch for an open folder that does
        // answer reports its own outcome under its own source.
        Assert.False(f.Account.IsConnected);
        Assert.False(f.Vm.IsAccountReady(f.Account.Id));
        Assert.DoesNotContain(f.Connectivity.Notes, n => n.AccountId == f.Account.Id && n.Source == "refresh-folder-lists");
    }
}

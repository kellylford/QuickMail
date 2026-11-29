// An account shown as disconnected comes back on a Refresh (F5) or Send and Receive (F9) that
// reaches it, even when its folder list is the same as before (#1137).
//
// MainViewModel.RefreshAllFolderListsAsync once called ApplyAccountStatus only when the folder tree's
// shape changed. A listing that succeeded with the same folders put the account back in the connected
// set (SetCachedFolders) but left its row in the Accounts list saying "disconnected", and never told
// the connectivity service the account had answered, so the app could go on saying "Offline".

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
    /// <summary>A server that lists the same folders every time, as new models, and can be made to fail.</summary>
    private sealed class SameFolders : StubImapMailServiceBase
    {
        private volatile bool _fail;
        public bool Fail { get => _fail; set => _fail = value; }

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
        public SameFolders Server { get; } = new();
        public StubConnectivityService Connectivity { get; } = new();
        public AccountModel Account { get; } = new()
        {
            AccountName = "Work", Username = "work@example.com", AuthType = AuthType.OAuth2Microsoft,
        };
        public MainViewModel Vm { get; }

        public Fixture()
        {
            Vm = new MainViewModel(
                Server, new StubAccountService(), new StubCredentialService(),
                new StubLocalStoreService(), new StubOAuthService(), new StubSyncService(),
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

    [Theory]
    [InlineData("Refresh")]
    [InlineData("Send and Receive")]
    public async Task ASuccessfulListingWithTheSameFoldersShowsTheAccountConnectedAndSaysItIsReachable(string command)
    {
        var f = await new Fixture().ConnectedThenDroppedAsync();
        // The app as a whole is still online (the network is up; with more accounts, another one
        // answering keeps it so). Send and Receive skips the server entirely while known offline,
        // which the next test covers.
        f.Connectivity.IsOnline = true;
        var inboxNode = f.InboxNode;

        await f.RunAsync(command);

        Assert.True(f.Account.IsConnected, "The Accounts list still shows the account as disconnected.");
        Assert.True(f.Vm.IsAccountReady(f.Account.Id));
        Assert.Contains((f.Account.Id, "refresh-folder-lists", true), f.Connectivity.Notes);
        Assert.Equal(AccountConnectivity.Online, f.Connectivity.AccountState(f.Account.Id));
        Assert.Equal(2, f.Account.TotalUnread);
        Assert.Equal("1 account connected", f.Vm.ConnectionStatusText);
        // Nothing about the tree's shape changed, so it was not rebuilt: same node, focus undisturbed.
        Assert.Same(inboxNode, f.InboxNode);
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

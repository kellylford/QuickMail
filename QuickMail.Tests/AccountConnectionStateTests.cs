// An account's connection state has one owner (MainViewModel.AccountConnection.cs, #1137).
//
// "Connected" used to live in four places kept in step by hand at about ten call sites: the
// connected set, the row's IsConnected, the connectivity service's verdict for the account, and the
// connection truth probe. Each site updated a different subset, and five separate fixes each patched
// one of them. These drive every kind of outcome through the real paths that report it and check
// after each that all four places agree.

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

[Collection("ConnectionDiagnostics")]   // the truth probe only tracks accounts while the journal is on
public sealed class AccountConnectionStateTests : IDisposable
{
    public AccountConnectionStateTests()
    {
        ConnectionJournal.ResetForTests();
        ConnectionJournal.Enabled = true;
    }

    public void Dispose()
    {
        ConnectionJournal.ResetForTests();
        GC.SuppressFinalize(this);
    }

    /// <summary>A server that lists the same folders every time; can be made to fail, to answer like POP3, or to hold its answer.</summary>
    private sealed class Server : StubImapMailServiceBase, IMailService
    {
        private volatile bool _fail;
        private TaskCompletionSource? _hold;
        private int _connects;
        public bool Fail { get => _fail; set => _fail = value; }
        public bool InLocalStore { get; init; }
        /// <summary>As a Pop3MailService built for --online: nothing it does contacts the server.</summary>
        public bool Online { get; init; }
        /// <summary>Thrown by every connect while set.</summary>
        public Exception? ConnectFailure { get; set; }
        public int Connects => Volatile.Read(ref _connects);

        bool IMailService.FoldersLiveInLocalStore(Guid accountId) => InLocalStore;

        // As Pop3MailService answers when InLocalStore: only a signed-in account's Inbox fetch, which
        // collects, and nothing at all in --online.
        bool IMailService.CallReachesServer(Guid accountId, string? folderName) =>
            !InLocalStore || (!Online && folderName is not null
                              && string.Equals(folderName, "INBOX", StringComparison.OrdinalIgnoreCase)
                              && IsConnected(accountId));

        public override Task ConnectAsync(AccountModel account, string? password = null, CancellationToken ct = default)
        {
            Interlocked.Increment(ref _connects);
            return ConnectFailure is { } failure ? Task.FromException(failure) : base.ConnectAsync(account, password, ct);
        }

        /// <summary>Makes the next listings wait until <see cref="Release"/>; returns a task that completes when one has started waiting.</summary>
        public Task HoldListings()
        {
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Volatile.Write(ref _hold, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
            _holdStarted = started;
            return started.Task;
        }

        private TaskCompletionSource? _holdStarted;

        public void Release() => Volatile.Read(ref _hold)?.TrySetResult();

        public override async Task<List<MailFolderModel>> GetFoldersAsync(Guid accountId, CancellationToken ct = default)
        {
            if (Volatile.Read(ref _hold) is { } hold)
            {
                _holdStarted?.TrySetResult();
                await hold.Task.ConfigureAwait(false);
            }
            if (Fail) throw new System.Net.Sockets.SocketException(10060);
            return
            [
                new() { AccountId = accountId, FullName = "INBOX", DisplayName = "Inbox", Kind = SpecialFolderKind.Inbox, UnreadCount = 3 },
                new() { AccountId = accountId, FullName = "Archive", DisplayName = "Archive" },
            ];
        }
    }

    /// <summary>Loads fresh copies of the accounts on every call, as the real service parses accounts.json.</summary>
    private sealed class FreshAccounts : IAccountService
    {
        public List<AccountModel> Stored { get; } = [];
        public List<AccountModel> LoadAccounts() => Stored.Select(a => new AccountModel
        {
            Id = a.Id, AccountName = a.AccountName, Username = a.Username, AuthType = a.AuthType,
            BackendKind = a.BackendKind, ImapHost = a.ImapHost,
        }).ToList();
        public void SaveAccounts(List<AccountModel> accounts) { }
        public void SetDefaultAccount(Guid accountId) { }
    }

    private sealed class NotifierStub : IChangeNotifier
    {
        public event Action<Guid>? InboxNewMailDetected;
        public event Action<Guid, IReadOnlyList<string>>? InboxMessagesRemoved;
        public event Action<Guid, bool>? AccountReachabilityChanged;
        public void StartWatchers(IReadOnlyList<AccountModel> accounts, CancellationToken ct = default) { }
        public void StopWatchers() { }
        public void RaiseReachability(Guid accountId, bool reachable) => AccountReachabilityChanged?.Invoke(accountId, reachable);
        // Never raised here; declared because the interface requires them.
        public void Unused() { InboxNewMailDetected?.Invoke(Guid.Empty); InboxMessagesRemoved?.Invoke(Guid.Empty, []); }
    }

    private sealed class IdleProbe : IConnectionProbe
    {
        public Task<ProbeResult> ProbeAccountAsync(Guid accountId, CancellationToken ct = default)
            => Task.FromResult(new ProbeResult(ProbeOutcome.Unreachable, 1, "test"));
    }

    private sealed class Fixture : IDisposable
    {
        public Server Mail { get; }
        public StubConnectivityService Connectivity { get; } = new();
        public StubSyncService Sync { get; } = new();
        public NotifierStub Notifier { get; } = new();
        public FreshAccounts AccountStore { get; } = new();
        public ConnectionTruthProbe Probe { get; } = new(new IdleProbe(), _ => "Work", TimeSpan.FromHours(1));
        public Guid Id { get; } = Guid.NewGuid();
        public MainViewModel Vm { get; }

        public Fixture(bool pop3 = false, BackendKind backend = BackendKind.ImapSmtp,
                       bool onlineMode = false, AuthType auth = AuthType.OAuth2Microsoft)
        {
            Mail = new Server { InLocalStore = pop3, Online = onlineMode };
            AccountStore.Stored.Add(new AccountModel
            {
                Id = Id, AccountName = "Work", Username = "work@example.com",
                AuthType = auth, BackendKind = backend, ImapHost = "mail.example.com",
            });
            Vm = new MainViewModel(
                Mail, AccountStore, new StubCredentialService(), new StubLocalStoreService(),
                new StubOAuthService(), Sync, new StubConfigService(), new StubCommandRegistry(),
                new StubViewService(), new StubRuleService(), new StubSmtpService(),
                onlineMode: onlineMode,
                changeNotifier: Notifier, truthProbe: Probe, connectivity: Connectivity);
            Vm.LoadAccountList();
            Vm.ConfirmationRequested = (_, _) => true;
        }

        /// <summary>The row the account list shows now (Manage Accounts can replace the object).</summary>
        public AccountModel? Row => Vm.Accounts.FirstOrDefault(a => a.Id == Id);

        public async Task ConnectAsync()
        {
            await Vm.ConnectAllAccountsAsync();
            AssertConnected(this, AccountConnectivity.Online);
            Connectivity.Notes.Clear();
        }

        /// <summary>Drops the account as the connectivity service reports a lost connection.</summary>
        public void Drop()
        {
            Connectivity.RaiseAccountOnlineChanged(Id, false);
            AssertDisconnected(this, AccountConnectivity.Offline);
            Connectivity.Notes.Clear();
        }

        public void Dispose()
        {
            Vm.Dispose();
            Probe.Dispose();
        }

        /// <summary>Opens the account's Inbox and waits for the server half of the load to finish.</summary>
        public async Task OpenInboxAsync()
        {
            var inbox = Vm.CachedFolders[Id].Single(f => f.FullName == "INBOX");
            await Vm.SelectFolderCommand.ExecuteAsync(inbox);
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (Vm.IsBusy && DateTime.UtcNow < deadline)
                await Task.Delay(20, TestContext.Current.CancellationToken);
            Assert.False(Vm.IsBusy, "the folder load did not finish");
        }
    }

    // ── All four places agree ──────────────────────────────────────────────────

    private static void AssertConnected(Fixture f, AccountConnectivity service)
    {
        Assert.True(f.Vm.IsAccountReady(f.Id), "the account is not in the connected set");
        Assert.True(f.Row?.IsConnected, "the account list shows the account disconnected");
        Assert.False(f.Probe.IsMarkedDisconnected(f.Id), "the truth probe is still verifying a connected account");
        Assert.Equal(service, f.Connectivity.AccountState(f.Id));
    }

    private static void AssertDisconnected(Fixture f, AccountConnectivity service)
    {
        Assert.False(f.Vm.IsAccountReady(f.Id), "the account is still in the connected set");
        Assert.False(f.Row?.IsConnected ?? false, "the account list shows the account connected");
        Assert.True(f.Probe.IsMarkedDisconnected(f.Id), "the truth probe was not told the account shows disconnected");
        Assert.Equal(service, f.Connectivity.AccountState(f.Id));
    }

    // ── Transitions ────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(BackendKind.ImapSmtp)]
    [InlineData(BackendKind.MicrosoftGraph)]
    public async Task AServerListingWithTheSameFoldersConnectsTheAccount(BackendKind backend)
    {
        using var f = new Fixture(backend: backend);
        await f.ConnectAsync();
        f.Drop();

        await f.Vm.RefreshCommand.ExecuteAsync(null);

        AssertConnected(f, AccountConnectivity.Online);
        Assert.Contains((f.Id, "refresh-folder-lists", true), f.Connectivity.Notes);
    }

    [Fact]
    public async Task APop3ListingNeverMarksTheAccountConnectedOrItsServerReachable()
    {
        using var f = new Fixture(pop3: true);
        await f.ConnectAsync();
        f.Drop();

        await f.Vm.RefreshCommand.ExecuteAsync(null);

        AssertDisconnected(f, f.Connectivity.AccountState(f.Id));
        Assert.DoesNotContain(f.Connectivity.Notes, n => n.Source == "refresh-folder-lists");
    }

    [Fact]
    public async Task APop3ListingDoesNotPutANeverConnectedAccountInTheConnectedSet()
    {
        // The listing a POP3 account's refresh returns is the store's; before #1137 merely caching
        // it put the account in the connected set while its row still said disconnected.
        using var f = new Fixture(pop3: true);

        await f.Vm.RefreshCommand.ExecuteAsync(null);

        Assert.False(f.Vm.IsAccountReady(f.Id));
        Assert.False(f.Row!.IsConnected);
        Assert.Equal(AccountConnectivity.Unknown, f.Connectivity.AccountState(f.Id));
    }

    [Fact]
    public async Task APop3CollectionThatReachesTheServerConnectsTheAccount()
    {
        using var f = new Fixture(pop3: true);
        await f.ConnectAsync();
        f.Drop();
        f.Connectivity.IsOnline = true;   // Send and Receive skips the server while known offline

        await f.Vm.SendAndReceiveCommand.ExecuteAsync(null);

        AssertConnected(f, AccountConnectivity.Online);
        Assert.Contains((f.Id, "send-receive-collect", true), f.Connectivity.Notes);
    }

    [Fact]
    public async Task APop3CollectionThatCannotReachTheServerDisconnectsTheAccount()
    {
        using var f = new Fixture(pop3: true);
        await f.ConnectAsync();
        f.Sync.FullSyncArrivals = (_, _) => throw new System.Net.Sockets.SocketException(10060);

        await f.Vm.SendAndReceiveCommand.ExecuteAsync(null);

        AssertDisconnected(f, AccountConnectivity.Offline);
        Assert.Contains((f.Id, "send-receive-collect", false), f.Connectivity.Notes);
    }

    [Fact]
    public async Task TheNewMailWatcherLosingAndRegainingTheServerIsShownEverywhere()
    {
        using var f = new Fixture();
        await f.Vm.StartBackgroundSyncAsync();
        AssertConnected(f, AccountConnectivity.Online);

        f.Notifier.RaiseReachability(f.Id, false);
        AssertDisconnected(f, AccountConnectivity.Offline);

        f.Notifier.RaiseReachability(f.Id, true);
        AssertConnected(f, AccountConnectivity.Online);
    }

    [Fact]
    public async Task WhileTheAppIsOfflineSendAndReceiveLeavesADroppedAccountAsItWas()
    {
        // Offline is the connectivity verdict, not a mode (#637): F9 says so and asks no server.
        using var f = new Fixture();
        await f.ConnectAsync();
        f.Drop();
        Assert.False(f.Connectivity.IsOnline);

        await f.Vm.SendAndReceiveCommand.ExecuteAsync(null);

        AssertDisconnected(f, AccountConnectivity.Offline);
        Assert.Empty(f.Connectivity.Notes);
    }

    [Fact]
    public async Task AnAccountRemovedDuringARefreshIsNeitherShownNorReported()
    {
        using var f = new Fixture();
        await f.ConnectAsync();
        f.Drop();

        var listing = f.Mail.HoldListings();
        var refresh = f.Vm.RefreshCommand.ExecuteAsync(null);
        await listing;
        await f.Vm.DeleteAccountCommand.ExecuteAsync(f.Row);
        Assert.Null(f.Row);
        f.Mail.Release();
        await refresh;

        Assert.False(f.Vm.IsAccountReady(f.Id));
        Assert.False(f.Vm.CachedFolders.ContainsKey(f.Id));
        // No ghost: a reachable note would re-create the entry the removal made the service forget.
        Assert.Equal(AccountConnectivity.Unknown, f.Connectivity.AccountState(f.Id));
        Assert.DoesNotContain(f.Connectivity.Notes, n => n.Source == "refresh-folder-lists");
        Assert.False(f.Probe.IsMarkedDisconnected(f.Id));
    }

    [Fact]
    public async Task AnAccountListReloadedDuringARefreshShowsTheResultOnTheNewRow()
    {
        using var f = new Fixture();
        await f.ConnectAsync();
        f.Drop();
        var before = f.Row;

        var listing = f.Mail.HoldListings();
        var refresh = f.Vm.RefreshCommand.ExecuteAsync(null);
        await listing;
        f.Vm.LoadAccountList();   // what closing Manage Accounts does: every row a new object
        Assert.NotSame(before, f.Row);
        f.Mail.Release();
        await refresh;

        AssertConnected(f, AccountConnectivity.Online);
    }

    [Fact]
    public async Task AnAccountWhoseServerSettingsChangedIsResetForTheReconnectPass()
    {
        using var f = new Fixture();
        await f.ConnectAsync();

        f.AccountStore.Stored[0].ImapHost = "new.example.com";
        f.Vm.LoadAccountList();

        // The connections it has are for the old server: out of the connected set, so the reconnect
        // pass connects it again. The connectivity service keeps its verdict until that connect gives
        // it a new one.
        AssertDisconnected(f, AccountConnectivity.Online);
        Assert.True(f.Connectivity.IsOnline);
    }

    [Fact]
    public async Task FixingTheOnlyOfflineAccountsSettingsDoesNotSayBackOnline()
    {
        // Forgetting the account's verdict would leave the service with no account offline, and the
        // app would announce "Back online." with nothing connected.
        using var f = new Fixture();
        await f.ConnectAsync();
        f.Drop();
        Assert.False(f.Connectivity.IsOnline);

        f.AccountStore.Stored[0].ImapHost = "fixed.example.com";
        f.Vm.LoadAccountList();

        AssertDisconnected(f, AccountConnectivity.Offline);
        Assert.False(f.Connectivity.IsOnline);
    }

    [Fact]
    public async Task AConnectNeverAttemptedShowsDisconnectedAndSaysNothingAboutTheServer()
    {
        // A password account with no stored password: nothing reached the server.
        using var f = new Fixture(auth: AuthType.Password);

        await f.Vm.ConnectAllAccountsAsync();

        AssertDisconnected(f, AccountConnectivity.Unknown);
        Assert.Empty(f.Connectivity.Notes);
    }

    [Fact]
    public async Task ReloadingTheAccountListKeepsEachAccountsState()
    {
        using var f = new Fixture();
        await f.ConnectAsync();

        f.Vm.LoadAccountList();
        AssertConnected(f, AccountConnectivity.Online);

        f.Drop();
        f.Vm.LoadAccountList();
        AssertDisconnected(f, AccountConnectivity.Offline);
    }

    [Fact]
    public async Task AnAlreadyConnectedAccountStaysQuietOnARefresh()
    {
        // No new status text, and nothing the connectivity service would raise, when nothing changed.
        using var f = new Fixture();
        await f.ConnectAsync();
        var changes = new List<string>();
        f.Vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.ConnectionStatusText)) changes.Add(f.Vm.ConnectionStatusText);
        };
        var rowChanges = 0;
        f.Row!.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(AccountModel.IsConnected)) rowChanges++; };

        await f.Vm.RefreshCommand.ExecuteAsync(null);

        AssertConnected(f, AccountConnectivity.Online);
        Assert.Empty(changes);
        Assert.Equal(0, rowChanges);
    }

    // ── --online, Send and Receive and the periodic check (POP3) ─────────────────

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OpeningAPop3InboxReportsTheServerOnlyWhenTheFetchCollected(bool onlineMode)
    {
        // In --online a POP3 Inbox fetch returns without contacting the server, so it must not tell
        // the connectivity service anything: a "reachable" there could say "Back online." with every
        // server down. Without --online the same fetch collects, and its word counts (the control).
        using var f = new Fixture(pop3: true, onlineMode: onlineMode);
        await f.ConnectAsync();

        await f.OpenInboxAsync();

        if (onlineMode)
            Assert.DoesNotContain(f.Connectivity.Notes, n => n.Source == "folder-loaded");
        else
            Assert.Contains((f.Id, "folder-loaded", true), f.Connectivity.Notes);
    }

    [Fact]
    public async Task SendAndReceiveConnectsAPop3AccountThatNeverSignedIn()
    {
        using var f = new Fixture(pop3: true);
        Assert.False(f.Vm.IsAccountReady(f.Id));

        await f.Vm.SendAndReceiveCommand.ExecuteAsync(null);

        Assert.Equal(1, f.Mail.Connects);
        AssertConnected(f, AccountConnectivity.Online);
        Assert.Contains((f.Id, "send-receive-connect", true), f.Connectivity.Notes);
        Assert.Contains(f.Sync.FolderSyncs, s => s.AccountId == f.Id && s.Folder == "INBOX");
    }

    [Fact]
    public async Task SendAndReceiveThatCannotConnectAPop3AccountSaysSo()
    {
        using var f = new Fixture(pop3: true);
        await f.ConnectAsync();
        f.Drop();
        f.Connectivity.IsOnline = true;   // another account keeps the app online
        f.Mail.ConnectFailure = new System.Net.Sockets.SocketException(10060);

        await f.Vm.SendAndReceiveCommand.ExecuteAsync(null);

        AssertDisconnected(f, AccountConnectivity.Offline);
        Assert.Contains((f.Id, "send-receive-connect", false), f.Connectivity.Notes);
        Assert.Equal("Could not check Work for new mail.", f.Vm.StatusText);
    }

    [Fact]
    public async Task ThePeriodicCheckRetriesADroppedPop3Account()
    {
        using var f = new Fixture(pop3: true);
        await f.ConnectAsync();
        f.Drop();
        f.Connectivity.IsOnline = true;   // another account keeps the app online
        var connectsBefore = f.Mail.Connects;

        var connected = await f.Vm.RetryDisconnectedStoreAccountsAsync();

        Assert.Equal(1, connected);
        Assert.Equal(connectsBefore + 1, f.Mail.Connects);
        AssertConnected(f, AccountConnectivity.Online);
        Assert.Contains((f.Id, "periodic-check-connect", true), f.Connectivity.Notes);
    }

    [Fact]
    public async Task ThePeriodicCheckLeavesReconnectingToTheOfflineRetryLoopWhileOffline()
    {
        using var f = new Fixture(pop3: true);
        await f.ConnectAsync();
        f.Drop();
        Assert.False(f.Connectivity.IsOnline);
        var connectsBefore = f.Mail.Connects;

        var connected = await f.Vm.RetryDisconnectedStoreAccountsAsync();

        Assert.Equal(0, connected);
        Assert.Equal(connectsBefore, f.Mail.Connects);
        AssertDisconnected(f, AccountConnectivity.Offline);
    }

    [Fact]
    public async Task ThePeriodicCheckDoesNotRetryAServerAccount()
    {
        // A server account's folder list reaches its server, so Refresh and the reconnect passes
        // bring it back; the periodic check's retry is for POP3 accounts only.
        using var f = new Fixture();
        await f.ConnectAsync();
        f.Drop();
        f.Connectivity.IsOnline = true;
        var connectsBefore = f.Mail.Connects;

        Assert.Equal(0, await f.Vm.RetryDisconnectedStoreAccountsAsync());
        Assert.Equal(connectsBefore, f.Mail.Connects);
    }

    [Fact]
    public async Task ACollectionFailureReportedBackByTheServiceChangesTheRowOnce()
    {
        // The real feedback path: the owner tells the service, the service raises AccountOnlineChanged,
        // and the view model's handler comes back to the owner, which has nothing left to change.
        using var f = new Fixture(pop3: true);
        await f.ConnectAsync();
        f.Connectivity.RaiseOnNote = true;
        f.Sync.FullSyncArrivals = (_, _) => throw new System.Net.Sockets.SocketException(10060);
        var rowChanges = 0;
        f.Row!.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(AccountModel.IsConnected)) rowChanges++; };

        await f.Vm.SendAndReceiveCommand.ExecuteAsync(null);

        AssertDisconnected(f, AccountConnectivity.Offline);
        Assert.Equal(1, rowChanges);
    }
}

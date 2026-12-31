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

        private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, bool> _signedIn = new();
        private int _inConnect;
        private int _maxConcurrentConnects;
        private TaskCompletionSource? _connectGate;
        private TaskCompletionSource? _connectEntered;

        /// <summary>Thrown by the listing a sync uses to see what is new, as Pop3MailService throws when its UIDL session fails.</summary>
        public Exception? IdListingFailure { get; set; }
        /// <summary>How long each connect takes, so overlapping connects can be seen.</summary>
        public TimeSpan ConnectDuration { get; set; }
        public int MaxConcurrentConnects => Volatile.Read(ref _maxConcurrentConnects);
        public List<Guid> Disconnects { get; } = [];
        /// <summary>Connects to this host fail as unreachable; others succeed.</summary>
        public string? FailingHost { get; set; }
        /// <summary>The server the last successful connect signed in to.</summary>
        public string? LastConnectedHost { get; private set; }

        bool IMailService.FoldersLiveInLocalStore(Guid accountId) => InLocalStore;

        // As Pop3MailService: registered only by a connect that succeeded, dropped by a failed one
        // and by a disconnect. A server account always answers that it is connected, as before.
        bool IMailService.IsConnected(Guid accountId) => !InLocalStore || _signedIn.ContainsKey(accountId);

        // Pop3MailService's own rule when InLocalStore, not a copy of it.
        bool IMailService.CallReachesServer(Guid accountId, string? folderName) =>
            !InLocalStore || Pop3MailService.CallReachesServer(Online, folderName, _signedIn.ContainsKey(accountId));

        /// <summary>Makes connects wait until <see cref="ReleaseConnects"/>; returns a task that completes when one has started.</summary>
        public Task HoldConnects()
        {
            _connectEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Volatile.Write(ref _connectGate, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
            return _connectEntered.Task;
        }

        public void ReleaseConnects() => Volatile.Read(ref _connectGate)?.TrySetResult();

        public override async Task ConnectAsync(AccountModel account, string? password = null, CancellationToken ct = default)
        {
            Interlocked.Increment(ref _connects);
            var now = Interlocked.Increment(ref _inConnect);
            int seen;
            while (now > (seen = Volatile.Read(ref _maxConcurrentConnects)))
                Interlocked.CompareExchange(ref _maxConcurrentConnects, now, seen);
            try
            {
                _connectEntered?.TrySetResult();
                if (Volatile.Read(ref _connectGate) is { } gate) await gate.Task.ConfigureAwait(false);
                if (ConnectDuration > TimeSpan.Zero) await Task.Delay(ConnectDuration, CancellationToken.None).ConfigureAwait(false);
                var failure = ConnectFailure
                    ?? (FailingHost is { } host && string.Equals(account.IncomingHost, host, StringComparison.OrdinalIgnoreCase)
                        ? new System.Net.Sockets.SocketException(10061) : null);
                if (failure != null)
                {
                    _signedIn.TryRemove(account.Id, out _);
                    throw failure;
                }
                await base.ConnectAsync(account, password, ct).ConfigureAwait(false);
                _signedIn[account.Id] = true;
                LastConnectedHost = account.IncomingHost;
            }
            finally
            {
                Interlocked.Decrement(ref _inConnect);
            }
        }

        public override Task DisconnectAsync(Guid accountId, CancellationToken ct = default)
        {
            lock (Disconnects) Disconnects.Add(accountId);
            _signedIn.TryRemove(accountId, out _);
            return Task.CompletedTask;
        }

        Task<IReadOnlyList<(string Id, DateTimeOffset ReceivedUtc, bool IsRead)>> IMailService.GetFolderMessageIdDatesAsync(
            Guid accountId, string folderName, CancellationToken ct) =>
            IdListingFailure is { } failure
                ? Task.FromException<IReadOnlyList<(string, DateTimeOffset, bool)>>(failure)
                : Task.FromResult<IReadOnlyList<(string, DateTimeOffset, bool)>>([]);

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

    /// <summary>
    /// An Inbox holding mail collected from a server whose UIDLs are not numbers (Gmail's POP3 gives
    /// "GmailId…"), so the folder's numeric high-water mark is "0" and a sync lists ids to see what
    /// is new rather than fetching from a high-water mark.
    /// </summary>
    private sealed class NonNumericInboxStore : StubLocalStoreService
    {
        public override Task<string> GetMaxMessageKeyAsync(Guid accountId, string folderName) => Task.FromResult("0");

        public override Task<Dictionary<string, bool>> LoadFolderReadStatesAsync(Guid accountId, string folderName) =>
            Task.FromResult(string.Equals(folderName, "INBOX", StringComparison.OrdinalIgnoreCase)
                ? new Dictionary<string, bool> { ["GmailId17f3a2b9c0d1e2f3"] = false }
                : new Dictionary<string, bool>());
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
        public event Action<Guid, bool, Exception?>? AccountReachabilityChanged;
        public void StartWatchers(IReadOnlyList<AccountModel> accounts, CancellationToken ct = default) { }
        public void StopWatchers() { }
        public void RaiseReachability(Guid accountId, bool reachable, Exception? cause = null) => AccountReachabilityChanged?.Invoke(accountId, reachable, cause);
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

        /// <param name="realSync">Use the real <see cref="SyncService"/>, over a store whose Inbox holds
        /// messages with non-numeric ids (Gmail's POP3 UIDLs), so an Inbox sync takes the id-listing path.</param>
        public Fixture(bool pop3 = false, BackendKind backend = BackendKind.ImapSmtp,
                       bool onlineMode = false, AuthType auth = AuthType.OAuth2Microsoft, bool realSync = false)
        {
            Mail = new Server { InLocalStore = pop3, Online = onlineMode };
            AccountStore.Stored.Add(new AccountModel
            {
                Id = Id, AccountName = "Work", Username = "work@example.com",
                AuthType = auth, BackendKind = backend, ImapHost = "mail.example.com",
            });
            // Accounts on different servers connect at once, and each result comes back on its own thread.
            var ui = new OneAtATimeUiDispatcher();
            var store = realSync ? new NonNumericInboxStore() : new StubLocalStoreService();
            var config = new StubConfigService();
            ISyncService sync = realSync
                ? new SyncService(Mail, store, config, new StubRuleService(), ui, connectivity: Connectivity)
                : Sync;
            Vm = new MainViewModel(
                Mail, AccountStore, new StubCredentialService(), store,
                new StubOAuthService(), sync, config, new StubCommandRegistry(),
                new StubViewService(), new StubRuleService(), new StubSmtpService(),
                onlineMode: onlineMode, uiDispatcher: ui,
                changeNotifier: Notifier, truthProbe: Probe, connectivity: Connectivity);
            Vm.LoadAccountList();
            Vm.ConfirmationRequested = (_, _) => true;
        }

        /// <summary>Adds a second account on its own host (or on <paramref name="host"/>) and reloads the list.</summary>
        public Guid AddAccount(string name, string host)
        {
            var id = Guid.NewGuid();
            AccountStore.Stored.Add(new AccountModel
            {
                Id = id, AccountName = name, Username = $"{name.ToLowerInvariant()}@example.com",
                AuthType = AuthType.OAuth2Microsoft, BackendKind = BackendKind.ImapSmtp, ImapHost = host,
            });
            Vm.LoadAccountList();
            return id;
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
    public async Task TheNewMailWatchersFailureSaysWhyTheAccountIsUnreachable()   // #1503
    {
        using var f = new Fixture();
        await f.Vm.StartBackgroundSyncAsync();

        f.Notifier.RaiseReachability(f.Id, false, new RevocationNotCheckedException(new MailKit.Security.SslHandshakeException()));

        AssertDisconnected(f, AccountConnectivity.Offline);
        Assert.True(f.Connectivity.IsRevocationNotChecked(f.Id));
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

    // ── Final review (#1137) ───────────────────────────────────────────────────

    [Fact]
    public async Task APop3InboxWhoseUidlListingFailsIsNotCheckedAndShowsDisconnected()
    {
        // Gmail's POP3 UIDLs are not numbers, so the real sync lists ids to see what is new. When that
        // UIDL session fails, Pop3MailService throws (it used to hand back the cached ids, which read
        // as "nothing new": the sync "succeeded" with the server down, F9 said "No new messages." and
        // the account showed connected).
        using var f = new Fixture(pop3: true, realSync: true);
        await f.ConnectAsync();
        f.Mail.IdListingFailure = new System.Net.Sockets.SocketException(10061);

        await f.Vm.SendAndReceiveCommand.ExecuteAsync(null);

        AssertDisconnected(f, AccountConnectivity.Offline);
        Assert.Contains((f.Id, "send-receive-collect", false), f.Connectivity.Notes);
        Assert.Equal("Could not check Work for new mail.", f.Vm.StatusText);
    }

    [Fact]
    public async Task AReconfiguredPop3AccountDropsItsOldRegistration()
    {
        // The registration holds the old server and password: nothing may collect with them, and an
        // Inbox fetch may not count as this account's (new) server answering.
        using var f = new Fixture(pop3: true);
        await f.ConnectAsync();

        f.AccountStore.Stored[0].ImapHost = "new.example.com";
        f.Vm.LoadAccountList();

        Assert.Contains(f.Id, f.Mail.Disconnects);
        Assert.False(((IMailService)f.Mail).IsConnected(f.Id));
        Assert.False(((IMailService)f.Mail).CallReachesServer(f.Id, "INBOX"));
    }

    [Fact]
    public async Task ARemovedAccountIsDisconnectedFromItsBackend()
    {
        using var f = new Fixture(pop3: true);
        await f.ConnectAsync();

        await f.Vm.DeleteAccountCommand.ExecuteAsync(f.Row);

        Assert.Contains(f.Id, f.Mail.Disconnects);
    }

    [Fact]
    public async Task AFailedConnectDropsAnEarlierRegistration()
    {
        using var f = new Fixture(pop3: true);
        await f.ConnectAsync();
        f.Drop();
        f.Connectivity.IsOnline = true;
        f.Mail.ConnectFailure = new MailKit.Security.AuthenticationException("bad password");

        await f.Vm.SendAndReceiveCommand.ExecuteAsync(null);

        AssertDisconnected(f, AccountConnectivity.Online);   // the server answered, and refused
        Assert.False(((IMailService)f.Mail).CallReachesServer(f.Id, "INBOX"));
    }

    [Theory]
    [InlineData("pop.one.example.com", "pop.two.example.com", 2)]   // different servers: at once
    [InlineData("pop.example.com", "pop.example.com", 1)]           // one server: one at a time
    public async Task SendAndReceiveConnectsPop3AccountsOnDifferentServersAtOnce(string host1, string host2, int expected)
    {
        // One dead server costs one timeout, not one per account; one server still gets one login at
        // a time (per-IP limits, and RFC 1939's maildrop lock).
        using var f = new Fixture(pop3: true);
        f.AccountStore.Stored[0].ImapHost = host1;
        f.Vm.LoadAccountList();
        f.AddAccount("Home", host2);
        f.Mail.ConnectDuration = TimeSpan.FromMilliseconds(300);

        await f.Vm.SendAndReceiveCommand.ExecuteAsync(null);

        Assert.Equal(2, f.Mail.Connects);
        Assert.Equal(expected, f.Mail.MaxConcurrentConnects);
    }

    [Fact]
    public async Task ThePeriodicCheckStopsRetryingAServerThatRefusedThePassword()
    {
        // Retrying a refused password every few minutes is what gets an account locked by its provider
        // or banned by fail2ban. Send and Receive, Reconnect and new settings try again.
        using var f = new Fixture(pop3: true);
        await f.ConnectAsync();
        f.Drop();
        f.Connectivity.IsOnline = true;
        f.Mail.ConnectFailure = new MailKit.Security.AuthenticationException("bad password");

        await f.Vm.RetryDisconnectedStoreAccountsAsync();
        var afterRefusal = f.Mail.Connects;
        Assert.Equal(0, await f.Vm.RetryDisconnectedStoreAccountsAsync());
        Assert.Equal(afterRefusal, f.Mail.Connects);

        await f.Vm.SendAndReceiveCommand.ExecuteAsync(null);   // the user asked: try it
        Assert.Equal(afterRefusal + 1, f.Mail.Connects);

        f.Mail.ConnectFailure = null;
        f.AccountStore.Stored[0].ImapHost = "fixed.example.com";   // the user fixed the settings
        f.Vm.LoadAccountList();
        Assert.Equal(1, await f.Vm.RetryDisconnectedStoreAccountsAsync());
        AssertConnected(f, AccountConnectivity.Online);
    }

    [Fact]
    public async Task OnlyOneConnectRunsForAnAccountAtATime()
    {
        // F9 and Reconnect pressed while the periodic check is connecting must not open a second login
        // to the same maildrop ("-ERR [IN-USE]" would then read as the server refusing).
        using var f = new Fixture(pop3: true);
        await f.ConnectAsync();
        f.Drop();
        f.Connectivity.IsOnline = true;
        var connectsBefore = f.Mail.Connects;
        var entered = f.Mail.HoldConnects();

        var retry = Task.Run(() => f.Vm.RetryDisconnectedStoreAccountsAsync(), TestContext.Current.CancellationToken);
        await entered.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        await f.Vm.SendAndReceiveCommand.ExecuteAsync(null);
        await f.Vm.ReconnectAccountCommand.ExecuteAsync(f.Row);
        Assert.Equal("Already reconnecting Work…", f.Vm.StatusText);
        Assert.Equal(connectsBefore + 1, f.Mail.Connects);

        f.Mail.ReleaseConnects();
        Assert.Equal(1, await retry);
        Assert.Equal(connectsBefore + 1, f.Mail.Connects);
        AssertConnected(f, AccountConnectivity.Online);
    }

    [Fact]
    public async Task ThePeriodicCheckNoticesADownPop3ServerAndReconnectsItWhenItIsBack()
    {
        // StartFallbackSyncAsync end to end: its POP3 Inbox collection reports what it found, and its
        // retry brings the account back.
        using var f = new Fixture(pop3: true);
        f.Vm.FallbackSyncIntervalOverride = TimeSpan.FromMilliseconds(100);
        await f.Vm.StartBackgroundSyncAsync();
        AssertConnected(f, AccountConnectivity.Online);

        f.Sync.FullSyncArrivals = (_, _) => throw new System.Net.Sockets.SocketException(10060);
        await WaitUntil(() => !f.Vm.IsAccountReady(f.Id), "the periodic check to notice the server is down");
        AssertDisconnected(f, AccountConnectivity.Offline);

        f.Sync.FullSyncArrivals = null;
        f.Connectivity.IsOnline = true;   // another account keeps the app online
        await WaitUntil(() => f.Vm.IsAccountReady(f.Id), "the periodic check to reconnect the account");
        AssertConnected(f, AccountConnectivity.Online);
    }

    // ── Focused review (#1137) ─────────────────────────────────────────────────

    [Fact]
    public async Task ASettingsChangeDuringAConnectIsNotUndoneByThatConnect()
    {
        // The connect in flight signs in with the OLD settings. Its result must not be applied, what it
        // registered must not stay, and the account must then connect with the new settings.
        using var f = new Fixture(pop3: true);
        await f.ConnectAsync();
        f.Drop();
        f.Connectivity.IsOnline = true;   // another account keeps the app online
        var connectsBefore = f.Mail.Connects;
        var entered = f.Mail.HoldConnects();

        var retry = Task.Run(() => f.Vm.RetryDisconnectedStoreAccountsAsync(), TestContext.Current.CancellationToken);
        await entered.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        f.AccountStore.Stored[0].ImapHost = "new.example.com";   // Manage Accounts: new server
        f.Vm.LoadAccountList();
        f.Mail.ReleaseConnects();

        Assert.Equal(0, await retry);   // the old-settings result was not applied
        await WaitUntil(() => f.Vm.IsAccountReady(f.Id), "the account to connect with its new settings");
        AssertConnected(f, AccountConnectivity.Online);
        Assert.Equal(connectsBefore + 2, f.Mail.Connects);
        Assert.Equal("new.example.com", f.Mail.LastConnectedHost);
    }

    [Theory]
    [InlineData("Invalid login or password", true)]
    [InlineData("-ERR [AUTH] Authentication failed", true)]
    [InlineData("-ERR [IN-USE] Mailbox is locked by another session", false)]
    [InlineData("-ERR [SYS/TEMP] Try again later", false)]
    [InlineData("-ERR [LOGIN-DELAY] Wait before signing in again", false)]
    [InlineData("-ERR Unable to lock maildrop", false)]
    public void OnlyARealSignInRefusalCountsAsRefused(string serverReply, bool refused)
    {
        Assert.Equal(refused, MainViewModel.IsRefusedSignIn(new MailKit.Security.AuthenticationException(serverReply)));
        Assert.Equal(refused, MainViewModel.IsRefusedSignIn(
            new InvalidOperationException("connect failed", new MailKit.Security.AuthenticationException(serverReply))));
        Assert.False(MainViewModel.IsRefusedSignIn(new System.Net.Sockets.SocketException(10061)));
    }

    [Fact]
    public async Task AMailboxInUseIsRetriedAtTheNextCheck()
    {
        // [IN-USE] is transient (RFC 2449): another session holds the maildrop. Not a refused password.
        using var f = new Fixture(pop3: true);
        await f.ConnectAsync();
        f.Drop();
        f.Connectivity.IsOnline = true;
        f.Mail.ConnectFailure = new MailKit.Security.AuthenticationException("-ERR [IN-USE] Mailbox is locked");
        var connectsBefore = f.Mail.Connects;

        await f.Vm.RetryDisconnectedStoreAccountsAsync();
        await f.Vm.RetryDisconnectedStoreAccountsAsync();

        Assert.Equal(connectsBefore + 2, f.Mail.Connects);
        AssertDisconnected(f, AccountConnectivity.Online);
    }

    [Fact]
    public async Task APasswordRefusedMidSessionStopsThePeriodicRetry()
    {
        // The password was changed elsewhere: the collection is refused while the account shows connected.
        using var f = new Fixture(pop3: true);
        await f.ConnectAsync();
        f.Sync.FullSyncArrivals = (_, _) => throw new MailKit.Security.AuthenticationException("Invalid login");

        await f.Vm.SendAndReceiveCommand.ExecuteAsync(null);

        AssertDisconnected(f, AccountConnectivity.Online);   // the server answered, and refused
        f.Connectivity.IsOnline = true;
        var connectsBefore = f.Mail.Connects;
        Assert.Equal(0, await f.Vm.RetryDisconnectedStoreAccountsAsync());
        Assert.Equal(connectsBefore, f.Mail.Connects);
    }

    [Fact]
    public async Task SelectingAnAccountWhileItIsConnectingDoesNotConnectItTwice()
    {
        using var f = new Fixture(pop3: true);
        await f.ConnectAsync();
        f.Drop();
        f.Connectivity.IsOnline = true;
        var connectsBefore = f.Mail.Connects;
        var entered = f.Mail.HoldConnects();

        var retry = Task.Run(() => f.Vm.RetryDisconnectedStoreAccountsAsync(), TestContext.Current.CancellationToken);
        await entered.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await f.Vm.SelectAccountCommand.ExecuteAsync(f.Row);
        Assert.Equal("Already connecting Work…", f.Vm.StatusText);

        f.Mail.ReleaseConnects();
        Assert.Equal(1, await retry);
        Assert.Equal(connectsBefore + 1, f.Mail.Connects);
        AssertConnected(f, AccountConnectivity.Online);
    }

    [Fact]
    public async Task AConnectWhoseResultFailsToApplyStillReleasesTheAccount()
    {
        // A claim leaked by a throw would keep every other path off the account for the session.
        using var f = new Fixture(pop3: true);
        await f.ConnectAsync();
        f.Drop();
        f.Connectivity.IsOnline = true;
        var thrown = false;
        f.Row!.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AccountModel.IsConnected) && !thrown)
            {
                thrown = true;
                throw new InvalidOperationException("a handler failed while the result was applied");
            }
        };

        // Logged, not thrown: one account's failure must not take down the pass that connects the rest.
        await f.Vm.RetryDisconnectedStoreAccountsAsync();
        Assert.True(thrown);

        // Released: selecting the account connects it rather than saying it is already connecting.
        await f.Vm.SelectAccountCommand.ExecuteAsync(f.Row);
        Assert.NotEqual("Already connecting Work…", f.Vm.StatusText);
        Assert.StartsWith("Connected to Work", f.Vm.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OneAccountsFailedApplyDoesNotHoldBackTheNextAccountOnTheSameServer()
    {
        // Accounts on one server connect in turn. A throw for the first must neither stop the second
        // from connecting nor leave either one claimed.
        using var f = new Fixture(pop3: true);
        var home = f.AddAccount("Home", "mail.example.com");   // the same server as Work
        f.Connectivity.IsOnline = true;
        var thrown = false;
        f.Row!.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AccountModel.IsConnected) && !thrown)
            {
                thrown = true;
                throw new InvalidOperationException("a handler failed while the result was applied");
            }
        };

        await f.Vm.RetryDisconnectedStoreAccountsAsync();

        Assert.True(thrown);
        Assert.True(f.Vm.IsAccountReady(home), "the second account on the server did not connect");
        await f.Vm.SelectAccountCommand.ExecuteAsync(f.Row);
        Assert.StartsWith("Connected to Work", f.Vm.StatusText, StringComparison.Ordinal);
        await f.Vm.SelectAccountCommand.ExecuteAsync(f.Vm.Accounts.Single(a => a.Id == home));
        Assert.StartsWith("Connected to Home", f.Vm.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASelectThatFailsAfterASettingsChangeConnectsWithTheNewSettings()
    {
        // The account was selected with the old server, which is down; the user fixed the server
        // while that connect was running. Its failure must not be the last word.
        using var f = new Fixture(pop3: true);
        await f.ConnectAsync();
        f.Drop();
        f.Connectivity.IsOnline = true;
        f.Mail.FailingHost = "mail.example.com";
        var entered = f.Mail.HoldConnects();

        var select = f.Vm.SelectAccountCommand.ExecuteAsync(f.Row);
        await entered.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        f.AccountStore.Stored[0].ImapHost = "fixed.example.com";
        f.Vm.LoadAccountList();
        f.Mail.ReleaseConnects();
        await select;

        await WaitUntil(() => f.Vm.IsAccountReady(f.Id), "the account to connect with its new settings");
        AssertConnected(f, AccountConnectivity.Online);
        Assert.Equal("fixed.example.com", f.Mail.LastConnectedHost);
    }

    [Fact]
    public async Task AnAccountRemovedDuringItsConnectLeavesNoRegistration()
    {
        // The connect signs in after the removal dropped the account's registration; what it
        // registers then must not stay, with its password, for the rest of the session.
        using var f = new Fixture(pop3: true);
        await f.ConnectAsync();
        f.Drop();
        f.Connectivity.IsOnline = true;
        var entered = f.Mail.HoldConnects();

        var retry = Task.Run(() => f.Vm.RetryDisconnectedStoreAccountsAsync(), TestContext.Current.CancellationToken);
        await entered.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await f.Vm.DeleteAccountCommand.ExecuteAsync(f.Row);
        f.Mail.ReleaseConnects();

        Assert.Equal(0, await retry);
        Assert.False(((IMailService)f.Mail).IsConnected(f.Id));
        Assert.False(f.Vm.IsAccountReady(f.Id));
    }

    private static async Task WaitUntil(Func<bool> done, string what)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (!done() && DateTime.UtcNow < deadline)
            await Task.Delay(25, TestContext.Current.CancellationToken);
        Assert.True(done(), $"Gave up waiting for {what}.");
    }
}

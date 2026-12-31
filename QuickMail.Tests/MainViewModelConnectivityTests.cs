using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// How the main view model feeds and reacts to <see cref="IConnectivityService"/> (#637): every
/// connect outcome is reported, a launch with no network does not spend three minutes on timed
/// attempts, the network coming back reconnects without an F5, and an account that goes
/// unreachable leaves the connected set so sweeps and watchers stop being aimed at it.
/// </summary>
public class MainViewModelConnectivityTests
{
    private sealed class CountingMailService : StubImapMailServiceBase
    {
        public int Connects;
        /// <summary>Thrown by the first N connects; a sign-in requirement is not retried, so one is enough.</summary>
        public Exception? FailFirstWith { get; set; }
        public int FailCount { get; set; } = 1;
        public override Task ConnectAsync(AccountModel account, string? password = null, CancellationToken ct = default)
        {
            var n = Interlocked.Increment(ref Connects);
            if (FailFirstWith != null && n <= FailCount) throw FailFirstWith;
            return Task.CompletedTask;
        }

        /// <summary>Thrown by loading a folder or a message while set.</summary>
        public Exception? LoadFailure { get; set; }
        public override Task<System.Collections.Generic.List<MailFolderModel>> GetFoldersAsync(Guid accountId, CancellationToken ct = default) =>
            LoadFailure is { } ex ? Task.FromException<System.Collections.Generic.List<MailFolderModel>>(ex)
                : Task.FromResult<System.Collections.Generic.List<MailFolderModel>>([Inbox(accountId)]);
        public override Task<System.Collections.Generic.List<MailMessageSummary>> GetMessagesSinceDateAsync(Guid accountId, string folderName, DateTime since, CancellationToken ct = default) =>
            LoadFailure is { } ex ? Task.FromException<System.Collections.Generic.List<MailMessageSummary>>(ex) : base.GetMessagesSinceDateAsync(accountId, folderName, since, ct);
        public override Task<System.Collections.Generic.List<MailMessageSummary>> GetMessageSummariesAsync(Guid accountId, string folderName, int maxMessages, CancellationToken ct = default) =>
            LoadFailure is { } ex ? Task.FromException<System.Collections.Generic.List<MailMessageSummary>>(ex) : base.GetMessageSummariesAsync(accountId, folderName, maxMessages, ct);
        public override Task<MailMessageDetail> GetMessageDetailAsync(Guid accountId, string folderName, string messageId, CancellationToken ct = default) =>
            LoadFailure is { } ex ? Task.FromException<MailMessageDetail>(ex) : base.GetMessageDetailAsync(accountId, folderName, messageId, ct);
    }

    private static MailFolderModel Inbox(Guid accountId) =>
        new() { AccountId = accountId, FullName = "INBOX", DisplayName = "Inbox", Kind = SpecialFolderKind.Inbox };

    private sealed class Fixture
    {
        public StubConnectivityService Connectivity { get; } = new();
        public CountingMailService Mail { get; } = new();
        public AccountModel Account { get; } = new()
        {
            AccountName = "Work", Username = "work@example.com", AuthType = AuthType.OAuth2Microsoft,
        };
        public MainViewModel Vm { get; }

        public Fixture()
        {
            Vm = new MainViewModel(
                Mail, new StubAccountService(), new StubCredentialService(),
                new StubLocalStoreService(), new StubOAuthService(), new StubSyncService(),
                new StubConfigService(), new StubCommandRegistry(), new StubViewService(),
                new StubRuleService(), new StubSmtpService(),
                connectivity: Connectivity);
            Vm.Accounts.Add(Account);
        }

        public async Task WaitForConnectsAsync(int expected)
        {
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (Volatile.Read(ref Mail.Connects) < expected && DateTime.UtcNow < deadline)
                await Task.Delay(25);
        }
    }

    [Fact]
    public async Task NoNetwork_ConnectGivesUpAtOnceAndReportsIt()
    {
        var f = new Fixture();
        f.Connectivity.IsNetworkAvailable = false;
        var started = DateTime.UtcNow;

        await f.Vm.ConnectAllAccountsAsync();

        Assert.Equal(0, f.Mail.Connects);
        Assert.False(f.Account.IsConnected);
        Assert.False(f.Vm.IsAccountReady(f.Account.Id));
        Assert.Contains((f.Account.Id, "initial-connect", false), f.Connectivity.Notes);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task ASuccessfulConnectReportsTheAccountReachable()
    {
        var f = new Fixture();

        await f.Vm.ConnectAllAccountsAsync();

        Assert.Equal(1, f.Mail.Connects);
        Assert.True(f.Account.IsConnected);
        Assert.Contains((f.Account.Id, "initial-connect", true), f.Connectivity.Notes);
    }

    [Fact]
    public async Task TheNetworkReturningReconnectsWithoutAnF5()
    {
        var f = new Fixture();
        f.Connectivity.IsNetworkAvailable = false;
        await f.Vm.ConnectAllAccountsAsync();
        Assert.Equal(0, f.Mail.Connects);

        f.Connectivity.RaiseNetworkAvailabilityChanged(true);
        await f.WaitForConnectsAsync(1);

        Assert.Equal(1, f.Mail.Connects);
        // The reconnect reports its outcome under its own source tag.
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!f.Connectivity.Notes.Contains((f.Account.Id, "network-returned", true)) && DateTime.UtcNow < deadline)
            await Task.Delay(25);
        Assert.Contains((f.Account.Id, "network-returned", true), f.Connectivity.Notes);
    }

    [Fact]
    public async Task AnAccountGoingUnreachableLeavesTheConnectedSet()
    {
        var f = new Fixture();
        await f.Vm.ConnectAllAccountsAsync();
        Assert.True(f.Vm.IsAccountReady(f.Account.Id));

        f.Connectivity.RaiseAccountOnlineChanged(f.Account.Id, false);

        Assert.False(f.Vm.IsAccountReady(f.Account.Id));
        Assert.False(f.Account.IsConnected);
    }

    [Fact]
    public async Task AConnectThatNeverReachedTheServerSaysNothingAboutTheNetwork()
    {
        // An OAuth account whose token needs an interactive sign-in used to be reported unreachable,
        // so a credentials problem made the whole app say "Offline" and stop opening folders.
        var f = new Fixture();
        f.Mail.FailFirstWith = new InteractiveSignInRequiredException("sign in");

        await f.Vm.ConnectAllAccountsAsync();

        Assert.False(f.Account.IsConnected);
        Assert.DoesNotContain(f.Connectivity.Notes, n => n.AccountId == f.Account.Id && !n.Reachable);
        Assert.Equal(AccountConnectivity.Unknown, f.Connectivity.AccountState(f.Account.Id));
    }

    [Theory]
    [InlineData(typeof(System.Net.Sockets.SocketException), MainViewModel.ConnectFailureKind.Transport)]
    [InlineData(typeof(MailKit.Security.AuthenticationException), MainViewModel.ConnectFailureKind.ServerRefused)]
    [InlineData(typeof(TimeoutException), MainViewModel.ConnectFailureKind.Transport)]
    public void AFinalConnectFailureIsClassified(Type exceptionType, MainViewModel.ConnectFailureKind expected)
    {
        var ex = (Exception)Activator.CreateInstance(exceptionType)!;
        Assert.Equal(expected, MainViewModel.ClassifyConnectFailure(ex));
    }

    [Theory]
    [InlineData("localhost", true)]
    [InlineData("127.0.0.1", true)]
    [InlineData("::1", true)]
    [InlineData("imap.example.com", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void LoopbackHostsAreRecognised(string? host, bool expected)
    {
        Assert.Equal(expected, MainViewModel.IsLoopbackHost(host));
    }

    [Fact]
    public async Task AnAccountReportedReachableAgainRejoinsTheConnectedSet()
    {
        var f = new Fixture();
        await f.Vm.ConnectAllAccountsAsync();
        f.Connectivity.RaiseAccountOnlineChanged(f.Account.Id, false);
        Assert.False(f.Vm.IsAccountReady(f.Account.Id));

        f.Connectivity.RaiseAccountOnlineChanged(f.Account.Id, true);

        Assert.True(f.Vm.IsAccountReady(f.Account.Id));
        Assert.True(f.Account.IsConnected);
    }

    [Fact]
    public async Task ALaunchWithNothingAnsweringRetriesUntilSomethingDoes()
    {
        // The network is up but the first connect is refused with a sign-in requirement; the app is
        // then told it is offline. The retry loop must actually run — it used to check the verdict
        // before its first wait, inside the service's debounce, and exit at once while leaving a
        // token behind that stopped every later start.
        var f = new Fixture();
        f.Vm.OfflineRetryBaseDelay = TimeSpan.FromMilliseconds(50);
        f.Mail.FailFirstWith = new InteractiveSignInRequiredException("first time only");
        f.Connectivity.IsOnline = false;

        await f.Vm.StartBackgroundSyncAsync();
        Assert.Equal(1, f.Mail.Connects);

        await f.WaitForConnectsAsync(2);

        Assert.True(f.Mail.Connects >= 2);
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!f.Account.IsConnected && DateTime.UtcNow < deadline)
            await Task.Delay(25);
        Assert.True(f.Account.IsConnected);
        Assert.Contains((f.Account.Id, "offline-retry", true), f.Connectivity.Notes);
    }

    [Fact]
    public async Task RemovingAnAccountForgetsIt()
    {
        var f = new Fixture();
        f.Connectivity.SetAccount(f.Account.Id, false);
        f.Vm.ConfirmationRequested = (_, _) => true;

        await f.Vm.DeleteAccountCommand.ExecuteAsync(f.Account);

        Assert.Equal(AccountConnectivity.Unknown, f.Connectivity.AccountState(f.Account.Id));
    }

    [Fact]
    public void DisposeUnsubscribes()
    {
        var f = new Fixture();
        Assert.Equal(1, f.Connectivity.OnlineChangedSubscribers);

        f.Vm.Dispose();

        Assert.Equal(0, f.Connectivity.OnlineChangedSubscribers);
    }

    [Fact]
    public async Task ReconnectExplainsACertificateThatCouldNotBeChecked()
    {
        var f = new Fixture();
        f.Mail.FailFirstWith = new RevocationNotCheckedException(new MailKit.Security.SslHandshakeException());

        await f.Vm.ReconnectAccountCommand.ExecuteAsync(f.Account);

        Assert.Equal($"Could not reconnect Work. {CertificateRevocation.Explanation}", f.Vm.StatusText);
        Assert.Contains((f.Account.Id, "reconnect-command", false), f.Connectivity.Notes);   // still counts as unreachable
    }

    [Fact]
    public async Task ActivatingAnAccountExplainsACertificateThatCouldNotBeChecked()
    {
        var f = new Fixture();
        f.Mail.FailFirstWith = new RevocationNotCheckedException(new MailKit.Security.SslHandshakeException());

        await f.Vm.SelectAccountCommand.ExecuteAsync(f.Account);

        Assert.Equal($"Connection failed: {CertificateRevocation.Explanation}", f.Vm.StatusText);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GoingOfflineSaysWhyWhenItIsTheCertificate(bool notChecked)
    {
        var f = new Fixture();
        var said = new System.Collections.Generic.List<string>();
        f.Vm.AnnouncementRequested += (_, a) => said.Add(a.Text);
        if (notChecked) f.Connectivity.RevocationNotChecked.Add(f.Account.Id);

        f.Connectivity.RaiseOnlineChanged(false);

        Assert.Contains(notChecked ? $"Offline. Showing cached messages. {CertificateRevocation.Explanation}"
                                   : "Offline. Showing cached messages.", said);
        f.Vm.Dispose();
    }

    [Fact]
    public async Task OfflineDoesNotRepeatWhatReconnectHasJustExplained()
    {
        var f = new Fixture();
        var said = new System.Collections.Generic.List<string>();
        f.Vm.AnnouncementRequested += (_, a) => said.Add(a.Text);
        f.Mail.FailCount = int.MaxValue;
        f.Mail.FailFirstWith = new RevocationNotCheckedException(new MailKit.Security.SslHandshakeException());
        await f.Vm.ReconnectAccountCommand.ExecuteAsync(f.Account);
        Assert.EndsWith(CertificateRevocation.Explanation, f.Vm.StatusText, StringComparison.Ordinal);

        f.Connectivity.RaiseOnlineChanged(false);
        Assert.Equal("Offline. Showing cached messages.", Assert.Single(said, s => s.StartsWith("Offline", StringComparison.Ordinal)));

        // The next outage is explained again, once.
        f.Connectivity.RaiseOnlineChanged(true);
        said.Clear();
        f.Connectivity.RaiseOnlineChanged(false);
        Assert.Equal($"Offline. Showing cached messages. {CertificateRevocation.Explanation}",
            Assert.Single(said, s => s.StartsWith("Offline", StringComparison.Ordinal)));
        f.Vm.Dispose();
    }

    private sealed class QuietNetwork : INetworkAvailabilitySource
    {
        public bool IsAvailable => true;
        public event Action<bool>? AvailabilityChanged { add { } remove { } }
        public void Dispose() { }
    }

    [Fact]
    public async Task ATimeoutReplacesTheCertificateAsTheReason()
    {
        // The real connectivity service: what it remembers between two connects is what is tested.
        using var connectivity = new ConnectivityService(new QuietNetwork());
        var mail = new CountingMailService { FailCount = 2 };
        var account = new AccountModel { AccountName = "Work", Username = "work@example.com", AuthType = AuthType.OAuth2Microsoft };
        using var vm = new MainViewModel(
            mail, new StubAccountService(), new StubCredentialService(),
            new StubLocalStoreService(), new StubOAuthService(), new StubSyncService(),
            new StubConfigService(), new StubCommandRegistry(), new StubViewService(),
            new StubRuleService(), new StubSmtpService(),
            connectivity: connectivity);
        vm.Accounts.Add(account);

        mail.FailFirstWith = new RevocationNotCheckedException(new MailKit.Security.SslHandshakeException());
        await vm.ReconnectAccountCommand.ExecuteAsync(account);
        Assert.Equal($"Could not reconnect Work. {CertificateRevocation.Explanation}", vm.StatusText);

        mail.FailFirstWith = new OperationCanceledException();
        await vm.ReconnectAccountCommand.ExecuteAsync(account);
        Assert.Equal("Could not reconnect Work. The server could not be reached.", vm.StatusText);
    }

    private const string NoCachedInbox = "Offline — no cached messages in Inbox.";
    private const string NoMessage = "This message is not available offline.";

    private static async Task LoadedAsync(MainViewModel vm)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (vm.IsBusy && DateTime.UtcNow < deadline) await Task.Delay(20, TestContext.Current.CancellationToken);
        Assert.False(vm.IsBusy, "the load did not finish");
    }

    [Fact]
    public async Task OpeningAFolderOrMessageExplainsTheCertificateOncePerAccountAndAgainAfterAReconnect()
    {
        // The real connectivity service, with a third account that stays connected: the app is never
        // offline, so the "Offline" announcement never gives the explanation.
        using var connectivity = new ConnectivityService(new QuietNetwork(), TimeSpan.FromMilliseconds(20));
        var mail = new CountingMailService();
        using var vm = new MainViewModel(
            mail, new StubAccountService(), new StubCredentialService(),
            new StubLocalStoreService(), new StubOAuthService(), new StubSyncService(),
            new StubConfigService(), new StubCommandRegistry(), new StubViewService(),
            new StubRuleService(), new StubSmtpService(),
            connectivity: connectivity);
        AccountModel Add(string name)
        {
            var a = new AccountModel { AccountName = name, Username = $"{name}@example.com", AuthType = AuthType.OAuth2Microsoft };
            vm.Accounts.Add(a);
            return a;
        }
        var work = Add("Work");
        var home = Add("Home");
        Add("Club");
        await vm.ConnectAllAccountsAsync();
        var said = new System.Collections.Generic.List<string>();
        vm.AnnouncementRequested += (_, a) => said.Add(a.Text);
        async Task<string> OpenInboxAsync(AccountModel account)
        {
            await vm.SelectFolderCommand.ExecuteAsync(Inbox(account.Id));
            await LoadedAsync(vm);
            return vm.StatusText;
        }
        async Task<string> OpenMessageAsync(AccountModel account)
        {
            await vm.SelectMessageCommand.ExecuteAsync(new MailMessageSummary { AccountId = account.Id, FolderName = "INBOX", MessageId = "1" });
            await LoadedAsync(vm);
            return vm.StatusText;
        }

        mail.LoadFailure = new RevocationNotCheckedException(new MailKit.Security.SslHandshakeException());
        Assert.Equal($"{NoCachedInbox} {CertificateRevocation.Explanation}", await OpenInboxAsync(work));
        Assert.Equal($"{NoCachedInbox} {CertificateRevocation.ShortSentence}", await OpenInboxAsync(work));
        Assert.Equal($"{NoMessage} {CertificateRevocation.ShortSentence}", await OpenMessageAsync(work));
        Assert.Equal($"{NoMessage} {CertificateRevocation.Explanation}", await OpenMessageAsync(home));
        Assert.Equal($"{NoMessage} {CertificateRevocation.ShortSentence}", await OpenMessageAsync(home));
        Assert.True(connectivity.IsOnline);

        mail.LoadFailure = null;
        await vm.ReconnectAccountCommand.ExecuteAsync(work);
        mail.LoadFailure = new RevocationNotCheckedException(new MailKit.Security.SslHandshakeException());
        Assert.Equal($"{NoCachedInbox} {CertificateRevocation.Explanation}", await OpenInboxAsync(work));

        Assert.DoesNotContain(said, s => s.Contains(CertificateRevocation.Explanation, StringComparison.Ordinal));
    }

    [Fact]
    public async Task AReasonKnownOnlyAfterOfflineIsGivenByTheNextFolderOpenedAndNotByAReload()
    {
        var f = new Fixture();
        await f.Vm.ConnectAllAccountsAsync();
        await f.Vm.SelectFolderCommand.ExecuteAsync(Inbox(f.Account.Id));
        await LoadedAsync(f.Vm);
        var said = new System.Collections.Generic.List<string>();
        f.Vm.AnnouncementRequested += (_, a) => said.Add(a.Text);
        f.Mail.LoadFailure = new RevocationNotCheckedException(new MailKit.Security.SslHandshakeException());
        f.Connectivity.IsOnline = false;
        f.Connectivity.RaiseOnlineChanged(false);
        f.Connectivity.RevocationNotChecked.Add(f.Account.Id);

        // Nobody asked for this one, so it neither gives the explanation nor uses it up.
        await f.Vm.ReloadAsync(asked: false);
        await LoadedAsync(f.Vm);
        Assert.Equal($"{NoCachedInbox} {CertificateRevocation.ShortSentence}", f.Vm.StatusText);

        await f.Vm.SelectFolderCommand.ExecuteAsync(Inbox(f.Account.Id));
        Assert.Equal($"{NoCachedInbox} {CertificateRevocation.Explanation}", f.Vm.StatusText);
        await f.Vm.SelectFolderCommand.ExecuteAsync(Inbox(f.Account.Id));
        Assert.Equal($"{NoCachedInbox} {CertificateRevocation.ShortSentence}", f.Vm.StatusText);
        Assert.Equal("Offline. Showing cached messages.", Assert.Single(said, s => s.StartsWith("Offline", StringComparison.Ordinal)));
        f.Vm.Dispose();
    }
}

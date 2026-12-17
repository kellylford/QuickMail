// The folder tree and the folder cache share one set of models (MainViewModel.SetCachedFolders).
//
// Four times a folder's unread count froze in the tree (#227, #491, #794, and counts frozen after
// Send and Receive or Refresh), each fixed at the one writer of the cache that had caused it. The
// last was a writer that put a fresh list of models in the cache without rebuilding the tree: every
// later count refresh changed models the tree no longer held. SetCachedFolders now merges every
// listing into the models already cached, so no writer can cut the two apart, and says when the
// tree's shape changed so callers rebuild only then.
//
// These read counts from the tree's nodes, as a screen reader does. The cache's own models were
// right in every one of those bugs.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

public sealed class FolderCacheIdentityTests
{
    private static readonly Guid Account = Guid.Parse("33333333-3333-3333-3333-333333333333");

    /// <summary>The parent id Microsoft 365 gives top-level folders; never itself listed.</summary>
    private const string Root = "msgfolderroot";

    /// <summary>
    /// A server whose every listing is a new set of models, as a real backend's is, shaped like
    /// Microsoft 365: folders keep their id through a rename or a move. With
    /// <see cref="InLocalStore"/> it answers like POP3 (folders live in the local store).
    /// </summary>
    private sealed class ServerFolders : StubImapMailServiceBase, IMailService
    {
        private readonly object _gate = new();
        private readonly List<string> _created = [];
        private readonly List<TimeSpan> _listedAt = [];
        private int _inboxUnread = 3;
        private string _inboxName = "Inbox";
        private string _projectsParent = Root;

        public bool InLocalStore { get; init; }
        public Stopwatch Clock { get; } = Stopwatch.StartNew();

        public int InboxUnread { get { lock (_gate) return _inboxUnread; } set { lock (_gate) _inboxUnread = value; } }
        public string InboxName { get { lock (_gate) return _inboxName; } set { lock (_gate) _inboxName = value; } }
        public string ProjectsParent { get { lock (_gate) return _projectsParent; } set { lock (_gate) _projectsParent = value; } }

        /// <summary>When each folder listing was asked for, on <see cref="Clock"/>.</summary>
        public List<TimeSpan> ListedAt { get { lock (_gate) return [.. _listedAt]; } }

        bool IMailService.FoldersLiveInLocalStore(Guid accountId) => InLocalStore;

        public override Task<List<MailFolderModel>> GetFoldersAsync(Guid accountId, CancellationToken ct = default)
        {
            lock (_gate)
            {
                _listedAt.Add(Clock.Elapsed);
                List<MailFolderModel> list =
                [
                    new() { AccountId = accountId, FullName = "inbox-id", DisplayName = _inboxName, ParentId = Root,
                            Kind = SpecialFolderKind.Inbox, UnreadCount = _inboxUnread },
                    new() { AccountId = accountId, FullName = "archive-id", DisplayName = "Archive", ParentId = Root },
                    new() { AccountId = accountId, FullName = "projects-id", DisplayName = "Projects", ParentId = _projectsParent },
                ];
                list.AddRange(_created.Select(n => new MailFolderModel
                    { AccountId = accountId, FullName = n + "-id", DisplayName = n, ParentId = Root }));
                return Task.FromResult(list);
            }
        }

        Task IMailService.CreateFolderAsync(Guid accountId, string? parentFolderName, string name, CancellationToken ct)
        {
            lock (_gate) _created.Add(name);
            return Task.CompletedTask;
        }
    }

    private sealed class Fixture
    {
        public ServerFolders Server { get; }
        public AccountModel AccountModel { get; } = new()
        {
            Id = Account, AccountName = "Work", Username = "work@example.com", AuthType = AuthType.OAuth2Microsoft,
        };
        public MainViewModel Vm { get; }

        public Fixture(bool inLocalStore = false)
        {
            Server = new ServerFolders { InLocalStore = inLocalStore };
            Vm = new MainViewModel(
                Server, new StubAccountService(), new StubCredentialService(), new StubLocalStoreService(),
                new StubOAuthService(), new StubSyncService(), new StubConfigService(),
                new StubCommandRegistry(), new StubViewService(), new StubRuleService(), new StubSmtpService());
            Vm.Accounts.Add(AccountModel);
        }

        public async Task<Fixture> ConnectedAsync()
        {
            await Vm.ConnectAllAccountsAsync();
            Assert.NotNull(Node("inbox-id"));
            return this;
        }

        public FolderTreeNode? Node(string fullName) => Flatten(Vm.FolderTree)
            .FirstOrDefault(n => n.Folder is { } mf && mf.AccountId == Account && mf.FullName == fullName);

        public FolderTreeNode Inbox => Node("inbox-id") ?? throw new InvalidOperationException("The tree has no Inbox node.");

        public MailFolderModel CachedInbox => Vm.CachedFolders[Account].Single(f => f.FullName == "inbox-id");

        /// <summary>Counts AutomationName changes on the Inbox node: what makes a screen reader read the new count.</summary>
        public Func<int> CountInboxNameChanges()
        {
            var count = 0;
            Inbox.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(FolderTreeNode.AutomationName)) Interlocked.Increment(ref count);
            };
            return () => Volatile.Read(ref count);
        }

        /// <summary>Marks a message in the Inbox read, which asks for a count refresh.</summary>
        public Task ReadOneAsync(string id) => Vm.MarkMessagesReadAsync(
        [
            new MailMessageSummary { AccountId = Account, FolderName = "inbox-id", MessageId = id, Subject = id, IsRead = false },
        ]);

        public string TreeState() =>
            $"the tree says \"{Node("inbox-id")?.AutomationName}\", the cache {CachedInbox.UnreadCount}";
    }

    private static IEnumerable<FolderTreeNode> Flatten(IEnumerable<FolderTreeNode> nodes) =>
        nodes.SelectMany(n => Flatten(n.Children).Prepend(n));

    private static async Task Until(Func<bool> done, string waitingFor, int timeoutMs = 15000, Func<string>? state = null)
    {
        var sw = Stopwatch.StartNew();
        while (!done() && sw.ElapsedMilliseconds < timeoutMs)
            await Task.Delay(20, TestContext.Current.CancellationToken);
        Assert.True(done(), $"Gave up after {timeoutMs} ms waiting for {waitingFor}" + (state is null ? "." : $"; {state()}."));
    }

    // ── Every writer of the cache ────────────────────────────────────────────

    [Theory]
    [InlineData("Refresh")]
    [InlineData("Send and Receive")]
    [InlineData("RefreshFolderListAsync")]
    [InlineData("CreateFolderAndRefreshAsync")]
    [InlineData("CreateFolderReturningFoldersAsync")]
    [InlineData("Select account")]
    [InlineData("ConnectAllAccountsAsync")]
    public async Task AfterTheCacheIsWrittenThroughAnyPath_ANewCountReachesTheTree(string path)
    {
        // CreateFolderReturningFoldersAsync is the folder picker's: the tree's rebuild waits for the
        // picker to close, and it is not committed here, so until then the tree is the old one.
        var f = await new Fixture().ConnectedAsync();
        switch (path)
        {
            case "Refresh":                           await f.Vm.RefreshCommand.ExecuteAsync(null); break;
            case "Send and Receive":                  await f.Vm.SendAndReceiveCommand.ExecuteAsync(null); break;
            case "RefreshFolderListAsync":            await f.Vm.RefreshFolderListAsync(Account); break;
            case "CreateFolderAndRefreshAsync":       await f.Vm.CreateFolderAndRefreshAsync(Account, null, "Lists"); break;
            case "CreateFolderReturningFoldersAsync": await f.Vm.CreateFolderReturningFoldersAsync(Account, null, "Lists"); break;
            case "Select account":                    await f.Vm.SelectAccountCommand.ExecuteAsync(f.AccountModel); break;
            case "ConnectAllAccountsAsync":           await f.Vm.ConnectAllAccountsAsync(); break;
            default: throw new ArgumentOutOfRangeException(nameof(path), path, null);
        }
        Assert.Same(f.Inbox.Folder, f.CachedInbox);

        var nameChanges = f.CountInboxNameChanges();
        f.Server.InboxUnread = 7;
        await f.ReadOneAsync("m1");

        await Until(() => f.Inbox.AutomationName == "Inbox, 7 unread",
            "the tree's Inbox to say 7 unread", state: f.TreeState);
        Assert.True(nameChanges() > 0, "The Inbox node never raised AutomationName, so a screen reader would read the old count.");
    }

    [Fact]
    public async Task ACountOnlyRefresh_KeepsTheModelsAndRaisesTheNewCount()
    {
        var f = await new Fixture().ConnectedAsync();
        var inboxNode = f.Inbox;
        var inboxModel = inboxNode.Folder;
        var nameChanges = f.CountInboxNameChanges();
        f.Server.InboxUnread = 5;

        await f.Vm.RefreshCommand.ExecuteAsync(null);

        Assert.Same(inboxNode, f.Inbox);
        Assert.Same(inboxModel, f.Inbox.Folder);
        Assert.Same(inboxModel, f.CachedInbox);
        Assert.Equal("Inbox, 5 unread", f.Inbox.AutomationName);
        Assert.True(nameChanges() > 0);
        Assert.Equal(5, f.AccountModel.TotalUnread);
    }

    // ── A rename or move that keeps the folder's id ──────────────────────────

    [Fact]
    public async Task AFolderRenamedOnTheServer_UnderTheSameId_IsRenamedInTheTree()
    {
        var f = await new Fixture().ConnectedAsync();
        var inboxModel = f.CachedInbox;
        var nameChanges = f.CountInboxNameChanges();

        f.Server.InboxName = "Mail";
        await f.Vm.RefreshCommand.ExecuteAsync(null);

        Assert.Equal("Mail", f.Inbox.Label);
        Assert.Equal("Mail, 3 unread", f.Inbox.AutomationName);
        Assert.True(nameChanges() > 0);
        Assert.Same(inboxModel, f.CachedInbox);
        Assert.Same(inboxModel, f.Inbox.Folder);
    }

    [Fact]
    public async Task TheOpenFolderRenamedOnTheServer_UnderTheSameId_RetitlesTheWindow()
    {
        // The open folder keeps its model through the merge, so the rebuild has to raise what assigning
        // SelectedFolder would have: the title and the "Current folder" heading follow those.
        var f = await new Fixture().ConnectedAsync();
        var open = f.CachedInbox;
        f.Vm.SelectedFolder = open;
        var raised = new List<string?>();
        f.Vm.PropertyChanged += (_, e) => { lock (raised) raised.Add(e.PropertyName); };

        f.Server.InboxName = "Mail";
        await f.Vm.RefreshCommand.ExecuteAsync(null);

        Assert.Same(open, f.Vm.SelectedFolder);
        Assert.StartsWith("Mail - ", f.Vm.WindowTitle, StringComparison.Ordinal);
        lock (raised)
        {
            Assert.Contains(nameof(MainViewModel.SelectedFolder), raised);
            Assert.Contains(nameof(MainViewModel.WindowTitle), raised);
        }
    }

    [Fact]
    public async Task AFolderMovedOnTheServer_UnderTheSameId_MovesInTheTree()
    {
        var f = await new Fixture().ConnectedAsync();
        Assert.DoesNotContain(f.Node("archive-id")!.Children, n => n.Folder?.FullName == "projects-id");

        f.Server.ProjectsParent = "archive-id";
        await f.Vm.RefreshCommand.ExecuteAsync(null);

        Assert.Contains(f.Node("archive-id")!.Children, n => n.Folder?.FullName == "projects-id");
    }

    // ── The count refresh's spacing ──────────────────────────────────────────

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TwoCountRefreshesTwoSecondsApart_WaitForTheSixSecondGap_OnlyOnAServer(bool inLocalStore)
    {
        // The gap spares a server STATUS sweeps. A POP3 account is counted by one local query, so
        // its second refresh lands about a second after it was asked for; a server account's waits
        // until six seconds after the first.
        var f = await new Fixture(inLocalStore).ConnectedAsync();
        var before = f.Server.ListedAt.Count;

        await f.ReadOneAsync("m1");
        await Until(() => f.Server.ListedAt.Count == before + 1, "the first count refresh");
        var first = f.Server.ListedAt[^1];

        await Task.Delay(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
        var askedAgain = f.Server.Clock.Elapsed;
        await f.ReadOneAsync("m2");
        await Until(() => f.Server.ListedAt.Count == before + 2, "the second count refresh");
        var second = f.Server.ListedAt[^1];

        var gap = second - first;
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"InLocalStore={inLocalStore}: second refresh {gap.TotalSeconds:F2} s after the first, " +
            $"{(second - askedAgain).TotalSeconds:F2} s after it was asked for");
        if (inLocalStore)
            Assert.True(gap < TimeSpan.FromSeconds(5.5), $"A POP3 account's second count refresh waited {gap.TotalSeconds:F2} s after the first.");
        else
            Assert.True(gap >= TimeSpan.FromSeconds(5.5), $"A server account's second count refresh came {gap.TotalSeconds:F2} s after the first.");
    }

    // ── The merge itself ─────────────────────────────────────────────────────

    private static MailFolderModel Folder(string name, int unread = 0, string? parent = null) =>
        new() { AccountId = Account, FullName = name, DisplayName = name, UnreadCount = unread, ParentId = parent };

    [Fact]
    public void Merge_TheSameFolders_KeepsTheCachedObjects_TakesTheirData_AndIsNotStructural()
    {
        var inbox = Folder("Inbox", 1);
        var sent = Folder("Sent");
        List<MailFolderModel> live = [inbox, sent];

        var (merged, structural) = MainViewModel.MergeFolderList(live, [Folder("Inbox", 9), Folder("Sent")]);

        Assert.False(structural);
        Assert.Same(inbox, merged[0]);
        Assert.Same(sent, merged[1]);
        Assert.Equal(9, inbox.UnreadCount);
    }

    [Fact]
    public void MergeTakesWhetherTheFolderIsTheAccountsOwn()
    {
        // #1281: a list cached before the mark (null), or one the server has since changed, must not
        // outlive the fresh list that Delete Folder and Rename refuse by.
        var archive = Folder("Archive");
        archive.Kind = SpecialFolderKind.Archive;
        var fresh = Folder("Archive");
        fresh.Kind = SpecialFolderKind.Archive;
        fresh.IsOwnStandard = false;

        var (merged, _) = MainViewModel.MergeFolderList([archive], [fresh]);

        Assert.Same(archive, merged[0]);
        Assert.False(archive.IsOwnStandard);
    }

    [Fact]
    public void Merge_ARenameMoveOrNewKind_UnderTheSameName_IsStructural()
    {
        Assert.True(MainViewModel.MergeFolderList([Folder("a")], [new MailFolderModel { AccountId = Account, FullName = "a", DisplayName = "b" }]).Structural);
        Assert.True(MainViewModel.MergeFolderList([Folder("a")], [Folder("a", parent: "p")]).Structural);
        Assert.True(MainViewModel.MergeFolderList([Folder("a")], [new MailFolderModel { AccountId = Account, FullName = "a", DisplayName = "a", Kind = SpecialFolderKind.Trash }]).Structural);
    }

    [Fact]
    public void Merge_AddedRemovedOrReordered_IsStructural_AndFollowsTheListing()
    {
        var a = Folder("a");
        var b = Folder("b");

        var (added, addedStructural) = MainViewModel.MergeFolderList([a], [Folder("a"), Folder("c")]);
        Assert.True(addedStructural);
        Assert.Same(a, added[0]);
        Assert.Equal("c", added[1].FullName);

        var (removed, removedStructural) = MainViewModel.MergeFolderList([a, b], [Folder("b")]);
        Assert.True(removedStructural);
        Assert.Same(b, Assert.Single(removed));

        var (reordered, reorderedStructural) = MainViewModel.MergeFolderList([a, b], [Folder("b"), Folder("a")]);
        Assert.True(reorderedStructural);
        Assert.Equal(new[] { b, a }, reordered);
    }

    [Fact]
    public void Merge_WithNothingCached_TakesTheListing()
    {
        List<MailFolderModel> fresh = [Folder("a")];
        var (merged, structural) = MainViewModel.MergeFolderList(null, fresh);
        Assert.True(structural);
        Assert.Same(fresh, merged);
    }
}

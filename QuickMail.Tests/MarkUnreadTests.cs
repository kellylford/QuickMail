using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>Mark as Unread, Ctrl+U (#1416): the view model, and which command owns the key in each window.</summary>
public class MarkUnreadTests
{
    private static readonly Guid Work = Guid.Parse("11111111-1111-1111-1111-111111111111");

    [Fact]
    public async Task MarksTheMessagesUnreadHereInTheStoreAndOnTheServer()
    {
        var f = await Fixture.CreateAsync();
        var targets = new[] { f.Row("a"), f.Row("b"), f.Row("unread") };

        await f.Vm.MarkMessagesUnreadAsync(targets);

        Assert.All(targets, m => Assert.False(m.IsRead));
        Assert.Equal(["unread INBOX a,b"], f.Server.Marks);   // the one already unread is not sent
        Assert.Equal([("a", false), ("b", false)], f.Store.Updates);
        Assert.Equal("Marked 2 messages as unread.", f.Vm.StatusText);
    }

    [Fact]
    public async Task EachFolderIsSentToItsOwn()
    {
        var f = await Fixture.CreateAsync();
        var elsewhere = Msg("x", 9, read: true);
        elsewhere.FolderName = "Projects";

        await f.Vm.MarkMessagesUnreadAsync([f.Row("a"), elsewhere]);

        Assert.Equal(["unread INBOX a", "unread Projects x"], f.Server.Marks);
    }

    [Fact]
    public async Task WhenThereIsNothingToDoItSaysWhy()
    {
        var f = await Fixture.CreateAsync();
        var outbox = Msg("queued", 0, read: true);
        outbox.FolderName = MainViewModel.OutboxFolder.FullName;

        await f.Vm.MarkMessagesUnreadAsync([f.Row("unread")]);
        await f.Vm.MarkMessagesReadAsync([f.Row("a")]);
        await f.Vm.MarkMessagesReadAsync([f.Row("a"), f.Row("b")]);
        await f.Vm.MarkMessagesUnreadAsync([]);
        await f.Vm.MarkMessagesUnreadAsync([outbox]);

        Assert.Equal(
            ["The message is already unread.", "The message is already read.", "The messages are already read.",
             "No message is selected.", "Messages in the Outbox cannot be marked as unread."], f.Said.Select(s => s.Text));
        Assert.All(f.Said, s => Assert.Equal(AnnouncementCategory.Result, s.Category));
        Assert.Empty(f.Server.Marks);
    }

    [Fact]
    public async Task EveryPressIsSaidOnceAsAResult()
    {
        // The second outcome has the same words, which setting the status bar text alone never said again.
        var f = await Fixture.CreateAsync();
        var statusSpoken = 0;
        f.Vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.StatusText)
                && f.Vm.StatusAnnouncementCategory != AnnouncementCategory.Silent) statusSpoken++;
        };

        await f.Vm.MarkMessagesUnreadAsync([f.Row("a")]);
        await f.Vm.MarkMessagesUnreadAsync([f.Row("b")]);
        await f.Vm.MarkMessagesReadAsync([f.Row("a")]);
        await f.Vm.MarkMessagesReadAsync([f.Row("b")]);

        Assert.Equal(
            [("Marked message as unread.", AnnouncementCategory.Result), ("Marked message as unread.", AnnouncementCategory.Result),
             ("Marked message as read.", AnnouncementCategory.Result), ("Marked message as read.", AnnouncementCategory.Result)], f.Said);
        Assert.Equal(0, statusSpoken);
    }

    [Fact]
    public async Task FolderCountsAreAskedForOnceTheServerHasTheMark()
    {
        var f = await Fixture.CreateAsync();
        var landed = f.Server.Hold = new TaskCompletionSource();
        var before = f.Server.FolderRequests;

        await f.Vm.MarkMessagesUnreadAsync([f.Row("a")]);
        await Task.Delay(1500, TestContext.Current.CancellationToken);   // past the refresh's own one-second delay
        Assert.Equal(before, f.Server.FolderRequests);

        landed.SetResult();
        for (var i = 0; i < 1000 && f.Server.FolderRequests == before; i++)
            await Task.Delay(10, TestContext.Current.CancellationToken);
        Assert.True(f.Server.FolderRequests > before, "the folder counts were never refreshed");
    }

    // ── Message tabs ─────────────────────────────────────────────────────────

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ComingBackToATabLeavesTheMessageUnread(bool onlineMode)
    {
        var f = await Fixture.CreateAsync(onlineMode);
        MailMessageSummary a = f.Row("unread"), b = f.Row("b");
        f.Vm.OpenMessageTab(a);
        await f.Vm.SelectMessageCommand.ExecuteAsync(a);   // what the window does as a tab becomes active
        Assert.True(a.IsRead);                             // its first load is opening it
        await f.Vm.MarkMessagesUnreadAsync([a]);
        f.Server.Marks.Clear();

        f.Vm.OpenMessageTab(b);
        await f.Vm.SelectMessageCommand.ExecuteAsync(b);
        f.Vm.OpenMessageTab(a);
        await f.Vm.SelectMessageCommand.ExecuteAsync(a);

        Assert.False(a.IsRead);
        Assert.NotNull(f.Vm.MessageDetail);
        Assert.Empty(f.Server.Marks);
        Assert.Equal(1, f.Server.BodiesFetched.Count(id => id == "unread"));   // fetching a body marks it read on IMAP
    }

    // ── What the command acts on ─────────────────────────────────────────────

    [Fact]
    public void InAMessageItIsThatMessageWhateverIsSelectedBehindIt()
    {
        MailMessageSummary open = Msg("open", 0, true), x = Msg("x", 1, true), y = Msg("y", 2, true);

        Assert.Equal([open], ReadStateTarget.Choose(open, selectedGroup: [x, y], () => [x, y], folderTreeFocused: false).Messages);
        Assert.Equal([open], ReadStateTarget.Choose(open, selectedGroup: null, () => [x, y], folderTreeFocused: false).Messages);
    }

    [Fact]
    public void InTheListItIsTheGroupElseEverySelectedMessage()
    {
        MailMessageSummary x = Msg("x", 1, true), y = Msg("y", 2, true);

        Assert.Equal([x, y], ReadStateTarget.Choose(null, selectedGroup: [x, y], () => [x], folderTreeFocused: false).Messages);
        Assert.Equal([x, y], ReadStateTarget.Choose(null, selectedGroup: null, () => [x, y], folderTreeFocused: false).Messages);
    }

    [Fact]
    public void OnlyFromTheFolderTreeWithNothingSelectedIsItTheWholeFolder()
    {
        MailMessageSummary x = Msg("x", 1, true), y = Msg("y", 2, true);
        IReadOnlyList<MailMessageSummary> folder = [x, y];

        Assert.Equal(folder, ReadStateTarget.Choose(null, null, () => [], folderTreeFocused: true).ForMarkAsRead(folder));
        Assert.Equal([x], ReadStateTarget.Choose(null, null, () => [x], folderTreeFocused: true).ForMarkAsRead(folder));
        Assert.Empty(ReadStateTarget.Choose(null, null, () => [], folderTreeFocused: false).ForMarkAsRead(folder));
        Assert.Empty(ReadStateTarget.Choose(null, null, () => [], folderTreeFocused: true).Messages);   // Mark as Unread
    }

    [Theory]
    [InlineData("private void RunFromMenu(", "_targetAtMenuEntry", "?.Execute()")]        // set, then run
    [InlineData("private void OpenCommandPalette()", "_targetBeforeOpening = ", "SafeModal.ShowDialog(palette)")]
    [InlineData("private void OpenCommandPalette()", "_targetBeforeOpening = ", "palette.ShowModeless()")]
    [InlineData("private void CaptureTargetOnMenuEntry(", "Keyboard.FocusedElement", "CurrentReadStateTarget()")]
    public void TheTargetIsTakenBeforeTheMenuOrPaletteTakesFocus(string method, string first, string then)
    {
        // The windows can't be opened here; the VM pass covers the behavior.
        var source = File.ReadAllText(Path.Combine(RepoRoot(), "QuickMail", "Views", "MainWindow.xaml.cs"));
        var body = source[source.IndexOf(method, StringComparison.Ordinal)..];
        Assert.InRange(body.IndexOf(first, StringComparison.Ordinal), 0, body.IndexOf(then, StringComparison.Ordinal) - 1);
        Assert.Contains("PreviewGotKeyboardFocus += CaptureTargetOnMenuEntry;", source);
    }

    [Fact]
    public void EveryPartOfTheAppSharesOneLedger()
    {
        var app = File.ReadAllText(Path.Combine(RepoRoot(), "QuickMail", "App.xaml.cs"));
        Assert.Single(Regex.Matches(app, @"new ReadStateLedger\(\)"));
        Assert.Matches(@"new LocalStoreService\(profile, readStates\)", app);
        Assert.Matches(@"new MailServiceRouter\(.*readStates\);", app);
        Assert.Matches(@"new SyncService\(.*readStates: readStates\);", app);
        Assert.Matches(@"(?s)new MainViewModel\(.*?readStates: readStates,", app);
    }

    [Fact]
    public async Task AnOpenedEmailFileIsLeftAlone()
    {
        // It is in no mailbox: there is nothing to mark, and its backend refuses.
        var f = await Fixture.CreateAsync();
        var opened = Msg("file", 0, read: true);
        opened.AccountId = OpenedMessageService.AccountId;

        await f.Vm.MarkMessagesUnreadAsync([opened]);

        Assert.True(opened.IsRead);
        Assert.Empty(f.Server.Marks);
    }

    [Fact]
    public async Task AServerFailureIsNotThrownAtTheUser()
    {
        // As for Mark as Read: logged, and the next sync shows what the server has.
        var f = await Fixture.CreateAsync();
        f.Server.Fails = true;

        await f.Vm.MarkMessagesUnreadAsync([f.Row("a")]);

        Assert.False(f.Row("a").IsRead);
        Assert.Equal("Marked message as unread.", f.Vm.StatusText);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnOpenMessageStaysUnreadUntilItIsOpenedAgain(bool onlineMode)
    {
        var f = await Fixture.CreateAsync(onlineMode);
        var row = f.Row("unread");
        await f.Vm.SelectMessageCommand.ExecuteAsync(row);
        Assert.True(row.IsRead);

        await f.Vm.MarkMessagesUnreadAsync([row]);
        Assert.False(row.IsRead);
        Assert.NotNull(f.Vm.MessageDetail);   // still open

        f.Server.Mail.Single(m => m.MessageId == "unread").IsRead = false;   // what the server now says
        await f.Vm.RefreshCommand.ExecuteAsync(null);
        await f.SettleAsync();
        Assert.False(f.Row("unread").IsRead);

        await f.Vm.SelectMessageCommand.ExecuteAsync(f.Row("unread"));
        Assert.True(f.Row("unread").IsRead);
    }

    [Fact]
    public async Task AWindowsOwnCopyUpdatesTheRowInTheList()
    {
        // A message window keeps the message object it was opened with; the list may have been reloaded since.
        var f = await Fixture.CreateAsync();

        await f.Vm.MarkMessagesUnreadAsync([Msg("a", 0, read: true)]);

        Assert.False(f.Row("a").IsRead);
        Assert.Equal(["unread INBOX a"], f.Server.Marks);   // once, not once per copy
    }

    [Fact]
    public async Task AWindowsOwnCopyMarkedUnreadThenReadLeavesTheRowRead()
    {
        var f = await Fixture.CreateAsync();
        var copy = Msg("a", 0, read: true);

        await f.Vm.MarkMessagesUnreadAsync([copy]);
        await f.Vm.MarkMessagesReadAsync([copy]);

        Assert.True(copy.IsRead);
        Assert.True(f.Row("a").IsRead);
        Assert.Equal(["unread INBOX a", "read INBOX a"], f.Server.Marks);
    }

    [Fact]
    public async Task TheRowDecidesWhetherThereIsAnythingToMark()
    {
        // Read here since the window's copy was made: the copy still says unread.
        var f = await Fixture.CreateAsync();
        MailMessageSummary stale = Msg("a", 0, read: false), staleRead = Msg("unread", 2, read: true);

        await f.Vm.MarkMessagesUnreadAsync([stale]);
        await f.Vm.MarkMessagesReadAsync([staleRead]);

        Assert.False(f.Row("a").IsRead);
        Assert.True(f.Row("unread").IsRead);
        Assert.Equal(["unread INBOX a", "read INBOX unread"], f.Server.Marks);
    }

    [Fact]
    public async Task InTheUnreadFilterTheMessageComesBack()
    {
        var f = await Fixture.CreateAsync();
        var row = f.Row("a");
        f.Vm.SetFilterCommand.Execute("unread");
        await f.SettleAsync();
        Assert.Equal(["unread"], f.Vm.Messages.Select(m => m.MessageId));

        await f.Vm.MarkMessagesUnreadAsync([row]);

        Assert.Equal(["a", "unread"], f.Vm.Messages.Select(m => m.MessageId));
    }

    [Fact]
    public void AGroupCountsTheMessageAsUnreadAgain()
    {
        var message = Msg("a", 0, read: true);
        var group = new ConversationGroup { NormalizedSubject = "a", Messages = [message] };
        var raised = new List<string?>();
        group.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        Assert.False(group.HasUnread);

        message.IsRead = false;

        Assert.Equal(1, group.UnreadCount);
        Assert.Contains(nameof(ConversationGroup.HasUnread), raised);   // so the group's row says so
    }

    [Fact]
    public async Task AMessageWindowSaysTheOutcomeItself()
    {
        var f = await Fixture.CreateAsync();
        var said = new List<string>();
        var categories = new List<AnnouncementCategory>();
        f.Vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.StatusText)) categories.Add(f.Vm.StatusAnnouncementCategory);
        };

        await f.Vm.MarkMessagesUnreadAsync([f.Row("a")], said.Add);

        Assert.Equal(["Marked message as unread."], said);
        Assert.Equal([AnnouncementCategory.Silent], categories);   // not said a second time by the main window
    }

    // ── The key ──────────────────────────────────────────────────────────────

    [Fact]
    public void AMessageWindowUsesTheKeyChosenInSettings()
    {
        Assert.Equal("mail.markUnread", MessageWindow.MainCommandIds["message.markUnread"]);

        var local = Assert.Single(MessageWindow.TranslateMainOverrides(
            [new HotkeyBinding { CommandId = "mail.markUnread", Gesture = "Ctrl+Alt+U" }]));

        Assert.Equal(("message.markUnread", "Ctrl+Alt+U"), (local.CommandId, local.Gesture));
    }

    [Fact]
    public void AKeyTheUserAlreadyGaveToSomethingElseStaysTheirs()
    {
        var registry = new CommandRegistry();
        registry.Register(new CommandDefinition("mail.markUnread", "Mail", "Mark as Unread", () => { }, Key.U, ModifierKeys.Control));
        registry.Register(new CommandDefinition("mail.moveToFolder", "Mail", "Move to Folder", () => { }));
        Assert.Equal("mail.markUnread", registry.FindByGesture(Key.U, ModifierKeys.Control)?.Id);

        registry.ApplyUserOverrides([new HotkeyBinding { CommandId = "mail.moveToFolder", Gesture = "Ctrl+U" }]);

        Assert.Equal("mail.moveToFolder", registry.FindByGesture(Key.U, ModifierKeys.Control)?.Id);
    }

    [Theory]
    [InlineData("MainWindow.xaml.cs", "mail.markUnread")]
    [InlineData("MessageWindow.xaml.cs", "message.markUnread")]
    [InlineData("ComposeWindow.xaml.cs", "compose.toggleUnderline")]
    public void CtrlUIsOneCommandInEachWindow(string file, string expected)
    {
        var owners = CtrlUCommands(Path.Combine("Views", file));

        Assert.Equal([expected], owners);
    }

    [Fact]
    public void NoCommandOfTheMainViewModelUsesCtrlU() =>
        Assert.Empty(CtrlUCommands(Path.Combine("ViewModels", "MainViewModel.cs")));

    private static List<string> CtrlUCommands(string file) =>
        Regex.Matches(File.ReadAllText(Path.Combine(RepoRoot(), "QuickMail", file)),
                      @"new CommandDefinition\((.*?)\)\);", RegexOptions.Singleline)
            .Select(m => m.Groups[1].Value)
            .Where(args => Regex.IsMatch(args, @"defaultKey:\s*Key\.U,\s*defaultModifiers:\s*ModifierKeys\.Control\s*(,|$)"))
            .Select(args => Regex.Match(args, @"id:\s*""([^""]+)""").Groups[1].Value)
            .ToList();

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (Directory.Exists(Path.Combine(dir.FullName, "QuickMail", "Views")))
                return dir.FullName;
        throw new InvalidOperationException("Repo source tree not found from " + AppContext.BaseDirectory + ".");
    }

    private static MailMessageSummary Msg(string id, int hoursAgo, bool read) => new()
    {
        MessageId = id, AccountId = Work, FolderName = "INBOX", From = "someone@example.com",
        Subject = $"Subject {id}", IsRead = read,
        Date = new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero).AddHours(-hoursAgo),
    };

    /// <summary>A view model on an Inbox holding a and b, both read, and one unread message.</summary>
    private sealed class Fixture
    {
        public required MainViewModel Vm { get; init; }
        public required RecordingServer Server { get; init; }
        public required RecordingStore Store { get; init; }
        public List<(string Text, AnnouncementCategory Category)> Said { get; } = [];

        public MailMessageSummary Row(string id) => Vm.Messages.Single(m => m.MessageId == id);

        public static async Task<Fixture> CreateAsync(bool onlineMode = false)
        {
            var server = new RecordingServer { Mail = [Msg("a", 0, true), Msg("b", 1, true), Msg("unread", 2, false)] };
            var store = new RecordingStore();
            var vm = new MainViewModel(
                server, new StubAccountService(), new StubCredentialService(), store, new StubOAuthService(),
                new StubSyncService(), new StubConfigService(), new StubCommandRegistry(), new StubViewService(),
                new StubRuleService(), new StubSmtpService(), onlineMode: onlineMode);
            vm.Accounts.Add(new AccountModel { Id = Work, AccountName = "Work", Username = "work@example.com" });
            await vm.ConnectAllAccountsAsync();
            await vm.SelectFolderCommand.ExecuteAsync(RecordingServer.Inbox());
            var f = new Fixture { Vm = vm, Server = server, Store = store };
            await f.SettleAsync();
            Assert.Equal(3, vm.Messages.Count);
            vm.AnnouncementRequested += (_, said) => f.Said.Add(said);
            return f;
        }

        public async Task SettleAsync()
        {
            for (var i = 0; i < 200 && (Vm.IsBusy || Vm.Messages.Count == 0); i++)
                await Task.Delay(10, TestContext.Current.CancellationToken);
            Assert.False(Vm.IsBusy, "the load never finished");
        }
    }

    private sealed class RecordingStore : StubLocalStoreService
    {
        public List<(string Id, bool IsRead)> Updates { get; } = [];

        public override Task UpdateIsReadBatchAsync(IEnumerable<(Guid AccountId, string FolderName, string MessageId)> items, bool isRead)
        {
            Updates.AddRange(items.Select(i => (i.MessageId, isRead)));
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingServer : StubImapMailServiceBase
    {
        public required List<MailMessageSummary> Mail { get; init; }
        public List<string> Marks { get; } = [];
        public List<string> BodiesFetched { get; } = [];
        public int FolderRequests { get; private set; }
        public TaskCompletionSource? Hold { get; set; }
        public bool Fails { get; set; }

        public override Task MarkReadAsync(Guid accountId, string folderName, string messageId, CancellationToken ct = default) =>
            MarkReadBatchAsync(accountId, folderName, [messageId], ct);

        public override Task MarkReadBatchAsync(Guid accountId, string folderName, IList<string> messageIds, CancellationToken ct = default)
        {
            Marks.Add($"read {folderName} {string.Join(',', messageIds)}");
            return Task.CompletedTask;
        }

        public override Task<MailMessageDetail> GetMessageDetailAsync(Guid accountId, string folderName, string messageId, CancellationToken ct = default)
        {
            BodiesFetched.Add(messageId);
            return Task.FromResult(new MailMessageDetail { AccountId = accountId, FolderName = folderName, MessageId = messageId });
        }

        public static MailFolderModel Inbox(int unread = 0) => new()
        {
            AccountId = Work, FullName = "INBOX", DisplayName = "Inbox", Kind = SpecialFolderKind.Inbox, UnreadCount = unread,
        };

        public override Task MarkUnreadBatchAsync(Guid accountId, string folderName, IList<string> messageIds, CancellationToken ct = default)
        {
            Marks.Add($"unread {folderName} {string.Join(',', messageIds)}");
            return Fails ? Task.FromException(new IOException("the connection was lost")) : Hold?.Task ?? Task.CompletedTask;
        }

        public override Task<List<MailFolderModel>> GetFoldersAsync(Guid accountId, CancellationToken ct = default) =>
            Task.FromResult<List<MailFolderModel>>([Inbox(++FolderRequests)]);

        public override Task<List<MailMessageSummary>> GetMessageSummariesAsync(Guid accountId, string folderName, int maxMessages, CancellationToken ct = default) =>
            Task.FromResult(Copies());

        public override Task<List<MailMessageSummary>> GetMessagesSinceDateAsync(Guid accountId, string folderName, DateTime since, CancellationToken ct = default) =>
            Task.FromResult(Copies());

        private List<MailMessageSummary> Copies() => Mail.Select(m => new MailMessageSummary
        {
            MessageId = m.MessageId, AccountId = m.AccountId, FolderName = m.FolderName,
            From = m.From, Subject = m.Subject, Date = m.Date, IsRead = m.IsRead,
        }).ToList();
    }
}

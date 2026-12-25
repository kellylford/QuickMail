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

/// <summary>
/// What the Message menu shows as unavailable (#1478) against what the command does: unavailable only when
/// choosing the item would do nothing. Windowless; the menu itself is opened in <see cref="MouseClickInputTests"/>.
/// </summary>
public class MessageMenuStateTests
{
    private static readonly Guid Work = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Shared = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private static readonly string[] NeedAMessage =
        ["Reply", "ReplyAll", "Forward", "EditAsNew", "OpenInWindow", "OpenInTab", "Delete", "Archive", "MarkRead",
         "MarkUnread", "Watch", "FileInFolder", "CopyOrCut", "GrabAddresses", "CreateRule"];

    [Fact]
    public async Task WithNothingSelectedEveryItemThatNeedsAMessageIsUnavailable()
    {
        var f = await Fixture.CreateAsync();

        // Paste too: nothing has been copied. Empty Trash, Send and Receive and Send Outbox Now need no message.
        Assert.Equal(NeedAMessage.Append("Paste").Order(), f.Unavailable());
    }

    [Fact]
    public async Task WithAnUnreadMessageSelectedOnlyWhatCannotApplyIsUnavailable()
    {
        var f = await Fixture.CreateAsync();
        f.Vm.SelectedMessage = f.Row("unread");

        // It is unread already, nothing is open, and nothing has been copied.
        Assert.Equal(["GrabAddresses", "MarkUnread", "Paste"], f.Unavailable());
    }

    [Fact]
    public async Task WithSeveralSelectedAMarkIsAvailableIfAnyOfThemWouldChange()
    {
        var f = await Fixture.CreateAsync();
        f.Select(f.Row("read"), f.Row("unread"));

        Assert.Equal(["GrabAddresses", "Paste"], f.Unavailable());
    }

    [Fact]
    public async Task TheMenuGoesByTheMessageBeingReadNotByTheSelection()
    {
        var f = await Fixture.CreateAsync();
        await f.Vm.SelectMessageCommand.ExecuteAsync(f.Row("read"));
        f.Vm.SelectedMessage = null;
        f.Reading = true;

        Assert.Equal(["MarkRead", "Paste"], f.Unavailable());

        // Back in the list, with nothing selected there: the open message is not what the commands act on.
        f.Reading = false;
        Assert.Equal(NeedAMessage.Except(["GrabAddresses"]).Append("Paste").Order(), f.Unavailable());
    }

    [Fact]
    public async Task InTheCalendarASelectionThatCannotBeSeenIsNotSomethingToActOn()
    {
        var f = await Fixture.CreateAsync();
        f.Hidden = true;
        f.Vm.SelectedMessage = f.Row("read");

        Assert.Equal(NeedAMessage.Append("Paste").Order(), f.Unavailable());
    }

    [Fact]
    public async Task AnOutboxMessageCanBeOpenedAndDeletedButNotAnswered()
    {
        var f = await Fixture.CreateAsync();
        var queued = Msg("queued", read: true);
        queued.FolderName = MainViewModel.OutboxFolder.FullName;
        f.Select(queued);

        var unavailable = f.Unavailable();

        Assert.Subset(unavailable.ToHashSet(), new HashSet<string> { "Reply", "ReplyAll", "Forward", "EditAsNew", "Archive", "MarkRead", "MarkUnread" });
        Assert.DoesNotContain("OpenInWindow", unavailable);
        Assert.DoesNotContain("Delete", unavailable);
    }

    [Fact]
    public async Task ArchiveNeedsAnArchiveFolderTheMessageIsNotAlreadyIn()
    {
        var f = await Fixture.CreateAsync();
        var archived = Msg("archived", read: true);
        archived.FolderName = "Archive";

        f.Select(archived);
        Assert.Contains("Archive", f.Unavailable());
        f.Select(archived, f.Row("read"));
        Assert.DoesNotContain("Archive", f.Unavailable());

        var noArchive = await Fixture.CreateAsync(archive: false);
        noArchive.Select(noArchive.Row("read"));
        Assert.Contains("Archive", noArchive.Unavailable());
    }

    [Fact]
    public async Task PasteNeedsACopyAndAFolderItCanGoInto()
    {
        var f = await Fixture.CreateAsync();
        await f.Vm.CopyMessagesToClipboardAsync([f.Row("read")]);

        Assert.DoesNotContain("Paste", f.Unavailable(f.Archive));
        Assert.Contains("Paste", f.Unavailable(f.Vm.SelectedFolder));        // already there
        Assert.Contains("Paste", f.Unavailable(MainViewModel.AllInboxesFolder));
        Assert.Contains("Paste", f.Unavailable(null));

        f.Clipboard.Marker = null;   // something else was copied in another program
        Assert.Contains("Paste", f.Unavailable(f.Archive));
        Assert.False(f.Vm.MessageClipboard.IsEmpty);   // opening the menu only looks
    }

    /// <summary>Reading the clipboard waits for a program that is using it, on the thread the menu opens on.</summary>
    [Fact]
    public async Task WorkingOutPasteNeverReadsTheClipboard()
    {
        var f = await Fixture.CreateAsync();
        await f.Vm.CopyMessagesToClipboardAsync([f.Row("read")]);
        f.Clipboard.Reads = 0;
        f.Clipboard.InUse = true;

        Assert.DoesNotContain("Paste", f.Unavailable(f.Archive));
        Assert.Equal(0, f.Clipboard.Reads);
    }

    [Fact]
    public async Task WhileTheMenuIsOpenItIsToldWhenACommandFinishes()
    {
        var f = await Fixture.CreateAsync();
        f.Vm.SelectedMessage = f.Row("read");
        f.Server.HoldBody = new TaskCompletionSource();
        var replying = f.Vm.ReplyCommand.ExecuteAsync(null);
        Assert.Contains("Reply", f.Unavailable());
        var changes = 0;
        f.Vm.WatchMessageMenu(() => changes++);

        f.Server.HoldBody.SetResult();
        await replying;
        Assert.True(changes > 0, "the menu was not told that the reply opened");
        Assert.DoesNotContain("Reply", f.Unavailable());

        f.Vm.StopWatchingMessageMenu();
        changes = 0;
        f.Vm.SelectedMessage = f.Row("unread");
        await f.Vm.ReplyCommand.ExecuteAsync(null);
        Assert.Equal(0, changes);
    }

    [Fact]
    public async Task WhileTheMenuIsOpenItIsToldWhenTheMessageArrivesAndWhenItCloses()
    {
        var f = await Fixture.CreateAsync();
        f.Server.HoldBody = new TaskCompletionSource();
        var opening = f.Vm.SelectMessageCommand.ExecuteAsync(f.Row("read"));
        f.Reading = true;
        Assert.Contains("GrabAddresses", f.Unavailable());
        var changes = 0;
        f.Vm.WatchMessageMenu(() => changes++);

        f.Server.HoldBody.SetResult();
        await opening;
        Assert.True(changes > 0, "the menu was not told that the message arrived");
        Assert.DoesNotContain("GrabAddresses", f.Unavailable());

        changes = 0;
        f.Vm.IsMessageOpen = false;
        Assert.True(changes > 0, "the menu was not told that the message closed");
        Assert.Contains("GrabAddresses", f.Unavailable());
        f.Vm.StopWatchingMessageMenu();
    }

    [Fact]
    public async Task WhileTheMenuIsOpenItIsToldWhenSendAndReceiveFinishes()
    {
        var f = await Fixture.CreateAsync();
        f.Server.HoldFolders = new TaskCompletionSource();
        var running = f.Vm.SendAndReceiveCommand.ExecuteAsync(null);
        Assert.Contains("SendReceive", f.Unavailable());
        var changes = 0;
        f.Vm.WatchMessageMenu(() => changes++);

        f.Server.HoldFolders.SetResult();
        await running;
        Assert.True(changes > 0, "the menu was not told that Send and Receive finished");
        Assert.DoesNotContain("SendReceive", f.Unavailable());
        f.Vm.StopWatchingMessageMenu();
    }

    [Fact]
    public async Task WhileTheMenuIsOpenItIsToldWhenTheFoldersArrive()
    {
        var f = await Fixture.CreateAsync(archive: false);
        f.Vm.SelectedMessage = f.Row("read");
        Assert.Contains("Archive", f.Unavailable());
        var archiveWhenTold = new List<bool>();
        f.Vm.WatchMessageMenu(() => archiveWhenTold.Add(f.Unavailable(f.Archive).Contains("Archive")));

        f.Server.Folders.Add(f.Archive);
        await f.Vm.ConnectAllAccountsAsync();
        f.Vm.StopWatchingMessageMenu();

        Assert.Contains(false, archiveWhenTold);
    }

    [Fact]
    public async Task WhileTheMenuIsOpenItIsToldWhenTheStoredFoldersLoadAtStartup()
    {
        var f = await Fixture.CreateAsync(archive: false);
        f.Select(f.Row("read"));
        Assert.Contains("Archive", f.Unavailable());
        var archiveWhenTold = new List<bool>();
        f.Vm.WatchMessageMenu(() => archiveWhenTold.Add(f.Unavailable(f.Archive).Contains("Archive")));

        // Only in the store: the server is not asked.
        f.Store.SeededFolders[f.Archive.AccountId].Add(f.Archive);
        await f.Vm.InitialLoadAsync();
        f.Vm.StopWatchingMessageMenu();

        Assert.Contains(false, archiveWhenTold);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AGroupHeaderStandsForItsMessagesButOnlyAConversationCanBeWatched(bool conversation)
    {
        var f = await Fixture.CreateAsync();
        IReadOnlyList<MailMessageSummary> messages = [f.Row("unread"), f.Row("read")];
        f.Group = conversation
            ? (new ConversationGroup { NormalizedSubject = "subject", Messages = messages }, messages)
            : (new SenderGroup { SenderKey = "jane", Messages = messages }, messages);

        string[] expected = conversation ? ["GrabAddresses", "Paste"] : ["GrabAddresses", "Paste", "Watch"];
        Assert.Equal(expected, f.Unavailable());
    }

    [Fact]
    public async Task FromTheFolderTreeMarkAsReadGoesByTheWholeFolder()
    {
        var f = await Fixture.CreateAsync();
        f.InTree = true;
        Assert.DoesNotContain("MarkRead", f.Unavailable());
        Assert.Contains("MarkUnread", f.Unavailable());

        f.Row("unread").IsRead = true;
        Assert.Contains("MarkRead", f.Unavailable());
    }

    [Fact]
    public async Task EmptyTrashIsUnavailableWhereItWouldRefuse()
    {
        var f = await Fixture.CreateAsync();
        Assert.DoesNotContain("EmptyTrash", f.Unavailable());

        // On a heading in the folder tree there is no telling whose Trash is meant.
        f.Vm.FolderTreePlaceRequested = () => (true, null);
        Assert.Contains("EmptyTrash", f.Unavailable());
    }

    [Fact]
    public async Task AReplyStillLoadingItsMessageCannotBeAskedForAgain()
    {
        var f = await Fixture.CreateAsync();
        f.Vm.SelectedMessage = f.Row("read");
        f.Server.HoldBody = new TaskCompletionSource();
        var replying = f.Vm.ReplyCommand.ExecuteAsync(null);

        var unavailable = f.Unavailable();
        Assert.Contains("Reply", unavailable);
        Assert.DoesNotContain("Forward", unavailable);

        f.Server.HoldBody.SetResult();
        await replying;
        Assert.DoesNotContain("Reply", f.Unavailable());
    }

    [Fact]
    public async Task ARuleCannotBeMadeFromASharedMailboxsMessage()
    {
        var f = await Fixture.CreateAsync();
        f.Vm.Accounts.Add(new AccountModel { Id = Shared, AccountName = "Support", IsShared = true, ParentAccountId = Work });
        var message = Msg("shared", read: true);
        message.AccountId = Shared;
        f.Select(message);

        var unavailable = f.Unavailable();
        Assert.Contains("CreateRule", unavailable);
        Assert.DoesNotContain("Reply", unavailable);
    }

    [Fact]
    public async Task WatchNeedsASubject()
    {
        var f = await Fixture.CreateAsync();
        var blank = Msg("blank", read: true);
        blank.Subject = "Re: ";
        f.Select(blank);

        Assert.Contains("Watch", f.Unavailable());
    }

    [Fact]
    public async Task OpenInNewTabIsUnavailableOnlyInTheTabTheMessageIsIn()
    {
        var f = await Fixture.CreateAsync();
        f.Vm.PropertyChanged += (_, e) =>
        {
            // What the window loads as a tab becomes active.
            if (e.PropertyName == nameof(MainViewModel.ActiveTab) && f.Vm.ActiveTab is MessageTabViewModel tab)
                Assert.True(f.Vm.ShowTabMessageAsync(tab).IsCompletedSuccessfully);
        };
        await f.Vm.SelectMessageCommand.ExecuteAsync(f.Row("read"));
        f.Reading = true;
        Assert.DoesNotContain("OpenInTab", f.Unavailable());   // from the reading pane it moves to a tab

        f.Vm.OpenMessageTab(f.Row("read"), f.Vm.MessageDetail);
        Assert.Contains("OpenInTab", f.Unavailable());
        Assert.DoesNotContain("OpenInWindow", f.Unavailable());
    }

    private static MailMessageSummary Msg(string id, bool read) => new()
    {
        MessageId = id, AccountId = Work, FolderName = "INBOX", From = "Jane Smith <jane@example.com>",
        Subject = "Subject " + id, Date = new DateTimeOffset(2026, 9, 17, 14, 32, 0, TimeSpan.Zero), IsRead = read,
    };

    private sealed class Fixture
    {
        public required MainViewModel Vm { get; init; }
        public required Server Server { get; init; }
        public required StubLocalStoreService Store { get; init; }
        public required Clipboard Clipboard { get; init; }
        public required MailFolderModel Archive { get; init; }
        public bool Reading { get; set; }
        public bool Hidden { get; set; }
        public bool InTree { get; set; }
        public (object Header, IReadOnlyList<MailMessageSummary> Messages)? Group { get; set; }
        private IReadOnlyList<MailMessageSummary>? _selected;

        public MailMessageSummary Row(string id) => Vm.Messages.Single(m => m.MessageId == id);
        public void Select(params MailMessageSummary[] messages) => _selected = messages;

        public List<string> Unavailable(MailFolderModel? pasteInto = null)
        {
            Vm.RefreshMessageMenu(pasteInto);
            return typeof(MessageMenuState).GetProperties()
                .Where(p => p.PropertyType == typeof(bool) && (bool)p.GetValue(Vm.MessageMenu)!)
                .Select(p => p.Name).Order().ToList();
        }

        public static async Task<Fixture> CreateAsync(bool archive = true)
        {
            var filed = new MailFolderModel { AccountId = Work, FullName = "Archive", DisplayName = "Archive", Kind = SpecialFolderKind.Archive };
            var inbox = new MailFolderModel { AccountId = Work, FullName = "INBOX", DisplayName = "Inbox", Kind = SpecialFolderKind.Inbox };
            var server = new Server { Mail = [Msg("read", true), Msg("unread", false)], Folders = archive ? [inbox, filed] : [inbox] };
            var clipboard = new Clipboard();
            var store = new StubLocalStoreService();
            var vm = new MainViewModel(
                server, new StubAccountService(), new StubCredentialService(), store, new StubOAuthService(),
                new StubSyncService(), new StubConfigService(), new StubCommandRegistry(), new StubViewService(),
                new StubRuleService(), new StubSmtpService(), watchService: new StubWatchService(),
                outboxService: new StubOutboxService(), clipboard: clipboard);
            vm.Accounts.Add(new AccountModel { Id = Work, AccountName = "Work", Username = "work@example.com", AuthType = AuthType.OAuth2Microsoft });
            await vm.ConnectAllAccountsAsync();
            await vm.SelectFolderCommand.ExecuteAsync(inbox);
            for (var i = 0; i < 200 && (vm.IsBusy || vm.Messages.Count == 0); i++)
                await Task.Delay(10, TestContext.Current.CancellationToken);
            Assert.Equal(2, vm.Messages.Count);
            vm.SelectedMessage = null;
            var f = new Fixture { Vm = vm, Server = server, Store = store, Clipboard = clipboard, Archive = filed };
            vm.MessageTargetResolver = () => f.Hidden
                ? new MessageTarget([], FolderTreeFocused: false) { HiddenByCalendar = true }
                : vm.MessageTargetFor(f.Reading, f.Group, () => f._selected ?? (vm.SelectedMessage is { } m ? [m] : []), f.InTree);
            return f;
        }
    }

    private sealed class Clipboard : IClipboardService
    {
        public string? Marker { get; set; }
        public bool SetText(string text) { Marker = null; return true; }
        public string GetText() => string.Empty;
        public bool SetFiles(IReadOnlyList<string> paths, string marker) { Marker = marker; return true; }
        public bool SetMarker(string marker) { Marker = marker; return true; }
        public int Reads { get; set; }
        /// <summary>Another program has it open: it can't be read, but Windows still says what is on it.</summary>
        public bool InUse { get; set; }
        public string? GetMarker() { Reads++; return InUse ? null : Marker; }
        public bool HasMarker() => Marker != null;
    }

    private sealed class Server : StubImapMailServiceBase
    {
        public required List<MailMessageSummary> Mail { get; init; }
        public required List<MailFolderModel> Folders { get; init; }
        public TaskCompletionSource? HoldBody { get; set; }
        public TaskCompletionSource? HoldFolders { get; set; }

        public override async Task<MailMessageDetail> GetMessageDetailAsync(Guid accountId, string folderName, string messageId, CancellationToken ct = default)
        {
            if (HoldBody is { } hold) await hold.Task;
            return new MailMessageDetail { AccountId = accountId, FolderName = folderName, MessageId = messageId, From = "Jane Smith <jane@example.com>" };
        }

        public override async Task<List<MailFolderModel>> GetFoldersAsync(Guid accountId, CancellationToken ct = default)
        {
            if (HoldFolders is { } hold) await hold.Task;
            return Folders.ToList();
        }

        public override Task<List<MailMessageSummary>> GetMessageSummariesAsync(Guid accountId, string folderName, int maxMessages, CancellationToken ct = default) =>
            Task.FromResult(Mail.ToList());

        public override Task<List<MailMessageSummary>> GetMessagesSinceDateAsync(Guid accountId, string folderName, DateTime since, CancellationToken ct = default) =>
            Task.FromResult(Mail.ToList());
    }
}

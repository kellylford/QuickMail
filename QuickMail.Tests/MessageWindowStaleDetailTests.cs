using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using QuickMail.Models;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Issue #1016: in Window mode, after replying from a message window, Enter on any message in the list
/// opened a window showing the message that had been replied to, until QuickMail was restarted.
/// <para>
/// The window's Reply wrote its message into <see cref="MainViewModel.MessageDetail"/>, and in Window mode
/// nothing replaces it as the user moves on. Opening the next window then pre-filled its detail from
/// <c>MessageDetail</c> whenever <see cref="MainViewModel.SelectedMessage"/> was the message being opened,
/// which it always is, so every window showed the old detail. The window's actions now pass their own
/// message instead of writing it there, and the pre-fill checks the detail itself.
/// </para>
/// </summary>
public class MessageWindowStaleDetailTests
{
    private static readonly Guid Account = Guid.NewGuid();

    private static MainViewModel CreateVm(StubLocalStoreService? store = null)
    {
        var vm = new MainViewModel(new StubImapMailService(), new StubAccountService(), new StubCredentialService(),
            store ?? new StubLocalStoreService(), new StubOAuthService(), new StubSyncService(),
            new StubConfigService(), new StubCommandRegistry(), new StubViewService(),
            new StubRuleService(), new StubSmtpService());
        // The account the test messages are in, so a detail can be fetched for one.
        vm.LoadAccountList(new List<AccountModel>
        {
            new() { Id = Account, AccountName = "Test", Username = "test@example.com", ImapHost = "h" },
        });
        return vm;
    }

    private static MailMessageSummary Summary(string id, string subject, string folder = "INBOX", Guid? account = null) =>
        new() { AccountId = account ?? Account, FolderName = folder, MessageId = id, Subject = subject };

    private static MailMessageDetail Detail(string id, string subject, string folder = "INBOX", Guid? account = null) =>
        new()
        {
            AccountId = account ?? Account, FolderName = folder, MessageId = id, Subject = subject,
            InternetMessageId = $"<{id}@example.com>",
        };

    // ── LoadedDetailFor: the pre-fill guard ─────────────────────────────────

    [Fact]
    public void ADetailLeftFromAnotherMessage_IsNotGivenToTheMessageBeingOpened()
    {
        // What a window's Reply used to leave behind: its own message in MessageDetail. The old check
        // compared SelectedMessage with the message being opened, which always matched.
        var vm = CreateVm();
        vm.MessageDetail = Detail("1", "Testing");

        Assert.Null(vm.LoadedDetailFor(Summary("2", "Bug Report")));
    }

    [Fact]
    public void TheOpenMessagesOwnDetail_IsStillReused()
    {
        // Issue 48: a message already open in the reading pane opens in its window without a second load.
        var vm = CreateVm();
        var detail = Detail("1", "Testing");
        vm.MessageDetail = detail;

        Assert.Same(detail, vm.LoadedDetailFor(Summary("1", "Testing")));
    }

    [Fact]
    public void TheSameIdInAnotherFolder_IsADifferentMessage()
    {
        var vm = CreateVm();
        vm.MessageDetail = Detail("1", "Testing", folder: "Sent");

        Assert.Null(vm.LoadedDetailFor(Summary("1", "Testing", folder: "INBOX")));
    }

    [Fact]
    public void TheSameIdInAnotherAccount_IsADifferentMessage()
    {
        var vm = CreateVm();
        vm.MessageDetail = Detail("1", "Testing", account: Guid.NewGuid());

        Assert.Null(vm.LoadedDetailFor(Summary("1", "Testing")));
    }

    [Fact]
    public void NothingLoaded_GivesNothing()
    {
        var vm = CreateVm();
        Assert.Null(vm.LoadedDetailFor(Summary("1", "Testing")));
    }

    // ── Replying from a window ──────────────────────────────────────────────

    [Fact]
    public async Task ReplyingFromAWindow_LeavesTheMainSelectionAndDetailAlone()
    {
        var vm = CreateVm();
        var listSelection = Summary("2", "Bug Report");
        vm.SelectedMessage = listSelection;
        ComposeModel? composed = null;
        vm.ComposeRequested += m => composed = m;

        await vm.ReplyFromWindowAsync(Summary("1", "Testing"), Detail("1", "Testing"), all: false);

        Assert.NotNull(composed);
        Assert.Equal("<1@example.com>", composed.InReplyToMessageId);
        Assert.Null(vm.MessageDetail);
        Assert.Same(listSelection, vm.SelectedMessage);
    }

    [Fact]
    public async Task ReplyingFromAWindow_GoesToTheWindowsMessage_NotTheSelectedConversationsNewest()
    {
        // A conversation header selected in the list points Reply at the conversation's newest message
        // (MessageToAnswer). The window went through that command, so after Previous in the window
        // a reply went to the newest message instead of the one being read.
        var vm = CreateVm();
        var newest = Summary("3", "Re: Testing");
        var older  = Summary("1", "Testing");
        vm.SelectGroup([newest, older]);
        vm.MessageDetail = Detail("3", "Re: Testing");
        ComposeModel? composed = null;
        vm.ComposeRequested += m => composed = m;

        await vm.ReplyFromWindowAsync(older, Detail("1", "Testing"), all: false);

        Assert.NotNull(composed);
        Assert.Equal("<1@example.com>", composed.InReplyToMessageId);
    }

    [Fact]
    public async Task AReplyGivenAnotherMessagesDetailGoesToTheMessageItIsFor()
    {
        // The window passes the message on show and its detail together. A detail that is another message's is never
        // the one replied to.
        var store = new StubLocalStoreService { SeededDetail = Detail("2", "Bug Report") };
        var vm = CreateVm(store);
        ComposeModel? composed = null;
        vm.ComposeRequested += m => composed = m;

        await vm.ReplyFromWindowAsync(Summary("2", "Bug Report"), Detail("1", "Testing"), all: false);

        Assert.NotNull(composed);
        Assert.Equal("<2@example.com>", composed.InReplyToMessageId);
    }

    [Fact]
    public async Task AReplyGivenNoDetailFetchesIt()
    {
        var store = new StubLocalStoreService { SeededDetail = Detail("2", "Bug Report") };
        var vm = CreateVm(store);
        ComposeModel? composed = null;
        vm.ComposeRequested += m => composed = m;

        await vm.ReplyFromWindowAsync(Summary("2", "Bug Report"), detail: null, all: true);

        Assert.NotNull(composed);
        Assert.Equal("<2@example.com>", composed.InReplyToMessageId);
        Assert.Null(vm.MessageDetail);
    }

    // ── Which message a window's commands act on ────────────────────────────

    /// <summary>
    /// Next and Previous choose a message, and the window shows the last one until the new one has loaded. Its commands act
    /// on the one on show, and on none, saying why, while there is none (#1555).
    /// </summary>
    [Fact]
    public void AWindowsCommandsActOnTheMessageOnShow()
    {
        var first = Summary("1", "Testing");
        var second = Summary("2", "Bug Report");
        var window = new MessageWindowViewModel { SelectedMessage = first, IsLoading = true };
        window.MessageList.Add(first);
        window.MessageList.Add(second);
        Assert.Null(window.ShownMessage);
        Assert.Equal("The message is still loading.", window.WhyNoMessage);

        window.MessageDetail = Detail("1", "Testing");
        window.MessageIsOnShow();
        window.NextMessageCommand.Execute(null);
        Assert.Same(second, window.SelectedMessage);
        Assert.Same(first, window.ShownMessage);
        Assert.Null(window.WhyNoMessage);

        window.MessageDetail = Detail("2", "Bug Report");   // loaded, and the page of the first is still there
        Assert.Null(window.ShownMessage);
        window.IsLoading = false;
        Assert.Equal("The message is still loading.", window.WhyNoMessage);

        window.PreviousMessageCommand.Execute(null);   // another is chosen before it comes
        window.MessageIsOnShow();
        Assert.Same(second, window.ShownMessage);
        Assert.Null(window.WhyNoMessage);

        window.MessageDetail = null;   // the next one did not load
        Assert.Null(window.ShownMessage);
        Assert.Equal("No message is open.", window.WhyNoMessage);
    }

    /// <summary>The status bar names the message the title and the page are of, and tells the window when that changes.</summary>
    [Fact]
    public void AWindowsPositionIsThatOfTheMessageOnShow()
    {
        var first = Summary("1", "Testing");
        var second = Summary("2", "Bug Report");
        var window = new MessageWindowViewModel { SelectedMessage = first };
        window.MessageList.Add(first);
        window.MessageList.Add(second);
        var shown = "";
        window.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(window.PositionText)) shown = window.PositionText;
        };
        Assert.Equal("Message 1 of 2", window.PositionText);   // on its way, with none before it
        window.MessageDetail = Detail("1", "Testing");
        window.MessageIsOnShow();

        window.NextMessageCommand.Execute(null);
        Assert.Equal("Message 1 of 2", shown);

        window.MessageDetail = Detail("2", "Bug Report");
        Assert.Equal("Message 2 of 2", shown);
        window.MessageIsOnShow();
        Assert.Equal("Message 2 of 2", shown);
    }

    [Fact]
    public void EveryCommandOnAWindowsMessageSaysWhyThereIsNone()
    {
        var ran = 0;
        var said = new List<string>();
        Task Run() { ran++; return Task.CompletedTask; }
        var window = new MessageWindowViewModel
        {
            SelectedMessage = Summary("1", "Testing"), IsLoading = true, SayAction = said.Add,
            ReplyAction = () => ran++, ReplyAllAction = () => ran++, ForwardAction = Run, EditAsNewAction = Run,
            DeleteAction = () => ran++, ArchiveAction = () => ran++, MarkReadAction = () => ran++, MarkUnreadAction = () => ran++,
            GrabAddressesAction = () => ran++, CreateRuleAction = () => ran++, SaveAction = Run, SaveAsAction = Run, PrintAction = Run,
            OpenAttachmentAction = _ => Run(), SaveAttachmentAction = _ => Run(), SaveAllAttachmentsAction = Run,
            CopyAttachmentAction = _ => Run(), CopyAllAttachmentsAction = Run,
        };
        window.RequestMoveToMainWindow += _ => ran++;
        System.Windows.Input.ICommand[] commands =
        [
            window.ReplyCommand, window.ReplyAllCommand, window.ForwardCommand, window.EditAsNewMessageCommand,
            window.DeleteMessageCommand, window.ArchiveMessageCommand, window.MarkReadCommand, window.MarkUnreadCommand,
            window.GrabAddressesCommand, window.CreateRuleFromMessageCommand, window.SaveMessageCommand,
            window.SaveMessageAsCommand, window.PrintMessageCommand, window.MoveToMainWindowCommand,
            window.OpenAttachmentCommand, window.SaveAttachmentCommand, window.SaveAllAttachmentsCommand,
            window.CopyAttachmentCommand, window.CopyAllAttachmentsCommand,
        ];

        foreach (var command in commands) command.Execute(null);
        Assert.Equal(0, ran);
        Assert.Equal(commands.Length, said.Count);
        Assert.All(said, why => Assert.Equal("The message is still loading.", why));

        // Loaded, and the page before it can still be on show.
        window.MessageDetail = Detail("1", "Testing");
        window.IsLoading = false;
        foreach (var command in commands) command.Execute(null);
        Assert.Equal(0, ran);
        Assert.Equal(commands.Length * 2, said.Count);
        Assert.All(said, why => Assert.Equal("The message is still loading.", why));

        window.MessageIsOnShow();
        foreach (var command in commands) command.Execute(null);
        Assert.Equal(commands.Length, ran);
        Assert.Equal(commands.Length * 2, said.Count);
    }

    [Fact]
    public async Task SavingAllAttachmentsFromAWindow_KeepsWhatTheWindowDownloaded()
    {
        // Save All dropped the bytes of any message that was not MainViewModel.MessageDetail, which a
        // window's message no longer is: the window's attachment list would have to download them again,
        // and offline could not.
        var vm = CreateVm();
        var folder = Path.Combine(Path.GetTempPath(), "QuickMailTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            vm.SaveFolderPathRequested = _ => folder;
            var content = new byte[] { 1, 2, 3 };
            var detail = Detail("1", "Testing");
            detail.Attachments = [new AttachmentModel { FileName = "a.txt", PartSpecifier = "2", Content = content }];

            await vm.SaveAllAttachmentsOfAsync(detail);

            Assert.Same(content, detail.Attachments[0].Content);
            Assert.True(File.Exists(Path.Combine(folder, "a.txt")));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task ForwardingFromAWindow_LeavesTheMainDetailAlone()
    {
        var vm = CreateVm();
        ComposeModel? composed = null;
        vm.ComposeRequested += m => composed = m;

        await vm.ForwardFromWindowAsync(Summary("1", "Testing"), Detail("1", "Testing"));

        Assert.NotNull(composed);
        Assert.Null(vm.MessageDetail);
    }

    // ── The View half, read from source (it needs a real window and WebView2) ──

    [Fact]
    public void OpeningAMessageWindow_PrefillsOnlyTheShowingMessagesDetail()
    {
        var body = OpenMessageInNewWindowSource();

        Assert.Contains("_vm.IsMessageOpen && _vm.LoadedDetailFor(summary)", body, StringComparison.Ordinal);
        Assert.DoesNotContain("winVm.MessageDetail = _vm.MessageDetail", body, StringComparison.Ordinal);
    }

    [Fact]
    public void AMessageWindowsActions_NeverWriteTheMainDetailOrSelection()
    {
        var body = OpenMessageInNewWindowSource();

        Assert.DoesNotContain("_vm.MessageDetail =", body, StringComparison.Ordinal);
        Assert.DoesNotContain("_vm.ReplyCommand", body, StringComparison.Ordinal);
        Assert.DoesNotContain("_vm.ReplyAllCommand", body, StringComparison.Ordinal);
        Assert.DoesNotContain("_vm.ForwardCommand", body, StringComparison.Ordinal);
        Assert.DoesNotContain("AttachmentCommand", body, StringComparison.Ordinal);
        Assert.DoesNotContain("AttachmentsCommand", body, StringComparison.Ordinal);
    }

    private static string OpenMessageInNewWindowSource()
    {
        var code = File.ReadAllText(Path.Combine(RepoRoot(), "QuickMail", "Views", "MainWindow.xaml.cs"));
        var start = code.IndexOf("private void OpenMessageInNewWindow(", StringComparison.Ordinal);
        Assert.True(start >= 0, "OpenMessageInNewWindow is gone.");
        return code[start..code.IndexOf("\n    }", start, StringComparison.Ordinal)];
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "QuickMail", "Views")))
                return dir.FullName;
        }
        throw new InvalidOperationException($"Repo source tree not found from {AppContext.BaseDirectory}.");
    }
}

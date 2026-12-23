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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AMarkTheServerNeverGotIsSentAgainWhenAskedAgain(bool onlySome)
    {
        var f = await Fixture.CreateAsync();
        MailMessageSummary a = f.Row("a"), b = f.Row("b");
        f.Server.Failure = onlySome ? new MarksNotSentException(["b"], new IOException()) : new IOException("the connection was lost");
        await f.Vm.MarkMessagesUnreadAsync([a, b]);
        f.Server.Marks.Clear();
        f.Said.Clear();

        f.Server.Failure = null;
        await f.Vm.MarkMessagesUnreadAsync([a, b]);
        await f.Vm.MarkMessagesUnreadAsync([a, b]);   // it has them all now

        Assert.Equal([onlySome ? "unread INBOX b" : "unread INBOX a,b"], f.Server.Marks);
        Assert.Equal([onlySome ? "Marked message as unread." : "Marked 2 messages as unread.", "The messages are already unread."],
                     f.Said.Select(s => s.Text));
    }

    // ── Opening a message, and only showing it again ─────────────────────────

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SwitchingBackToATabLeavesTheMessageUnread(bool onlineMode)
    {
        var f = await Fixture.CreateAsync(onlineMode);
        f.UseTabs();
        var a = f.Row("unread");
        f.Vm.OpenMessageTab(a);
        var tab = f.Vm.ActiveTab;
        Assert.True(a.IsRead);   // its first load is opening it
        await f.Vm.MarkMessagesUnreadAsync([a]);
        f.Vm.OpenMessageTab(f.Row("b"));
        f.Server.Marks.Clear();

        f.Vm.ActiveTab = tab;
        Assert.Equal("unread", f.Vm.MessageDetail?.MessageId);
        f.Vm.ActivateMessageListTab();
        f.Vm.ActiveTab = tab;

        Assert.Equal("unread", f.Vm.MessageDetail?.MessageId);
        Assert.False(a.IsRead);
        Assert.Empty(f.Server.Marks);
        Assert.Equal(1, f.Server.BodiesFetched.Count(id => id == "unread"));   // fetching a body marks it read on IMAP
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OpeningAMessageThatHasATabAlreadyMarksItRead(bool listReloaded)
    {
        var f = await Fixture.CreateAsync();
        f.UseTabs();
        f.Vm.OpenMessageTab(f.Row("a"));
        f.Vm.ActivateMessageListTab();
        // After a reload the tab holds an older copy of the message, which may still say read.
        if (listReloaded) await f.ReloadAsync();
        await f.Vm.MarkMessagesUnreadAsync([f.Row("a")]);
        f.Server.Marks.Clear();

        f.Vm.OpenMessageTab(f.Row("a"));

        Assert.Single(f.Vm.OpenTabs.OfType<MessageTabViewModel>());
        Assert.True(f.Row("a").IsRead);
        Assert.Equal(["read INBOX a"], f.Server.Marks);
    }

    [Fact]
    public async Task OpeningTheActiveTabsMessageFromTheListMarksItRead()
    {
        // In Reading Pane mode the list stays beside a tab, so its message can be opened again from there.
        var f = await Fixture.CreateAsync();
        f.ActAsWindow();
        var a = f.Row("a");
        f.Vm.OpenMessageTab(a);
        await f.Vm.MarkMessagesUnreadAsync([a]);
        f.Vm.OpenMessageTab(a);
        Assert.True(a.IsRead);

        await f.Vm.MarkMessagesUnreadAsync([a]);
        await f.Vm.SelectMessageCommand.ExecuteAsync(a);
        Assert.True(a.IsRead);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MovingAMessageToATabIsNotOpeningIt(bool hasATab)
    {
        // From the reading pane or a window: it is already on show.
        var f = await Fixture.CreateAsync();
        f.ActAsWindow();
        var a = f.Row("a");
        if (hasATab)
        {
            f.Vm.OpenMessageTab(a);
            f.Vm.OpenMessageTab(f.Row("b"));
        }
        await f.Vm.SelectMessageCommand.ExecuteAsync(a);
        await f.Vm.MarkMessagesUnreadAsync([a]);
        f.Server.Marks.Clear();

        f.Vm.OpenMessageTab(a, f.Vm.MessageDetail);

        Assert.Equal("a", f.Vm.MessageDetail?.MessageId);
        Assert.Same(a, Assert.IsType<MessageTabViewModel>(f.Vm.ActiveTab).Summary);
        Assert.False(a.IsRead);
        Assert.Empty(f.Server.Marks);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MovingAMessageBackToTheActiveTabShowsItThere(bool anotherInTheReadingPane)
    {
        var f = await Fixture.CreateAsync();
        f.ActAsWindow();
        MailMessageSummary a = f.Row("a"), b = f.Row("b");
        f.Vm.OpenMessageTab(a);
        var onShow = f.Vm.MessageDetail;
        f.Vm.IsMessageOpen = false;   // Open in New Window: the tab stays, and the pane hides
        if (anotherInTheReadingPane) await f.Vm.SelectMessageCommand.ExecuteAsync(b);
        await f.Vm.MarkMessagesUnreadAsync([a]);
        f.Server.Marks.Clear();

        f.Vm.OpenMessageTab(a, onShow);   // Move to Main Window

        Assert.True(f.Vm.IsMessageOpen);
        Assert.Same(a, f.Vm.OpenMessage);
        Assert.Equal("a", f.Vm.MessageDetail?.MessageId);
        Assert.False(a.IsRead);
        Assert.Empty(f.Server.Marks);
    }

    [Fact]
    public async Task MovingTheMessageAlreadyOnShowInTheActiveTabDoesNotReloadIt()
    {
        var f = await Fixture.CreateAsync();
        f.ActAsWindow();
        f.Vm.OpenMessageTab(f.Row("a"));
        var changes = 0;
        f.Vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MainViewModel.ActiveTab)) changes++; };

        Assert.True(f.Vm.OpenMessageTab(f.Row("a"), f.Vm.MessageDetail));   // so the window gives it focus

        Assert.Equal(0, changes);
        f.Vm.IsMessageOpen = false;
        Assert.False(f.Vm.OpenMessageTab(f.Row("a"), f.Vm.MessageDetail));   // loading it gives it focus
    }

    [Fact]
    public async Task MovingAMessageToATabWhoseFirstLoadWasOvertakenIsNotOpeningIt()
    {
        var f = await Fixture.CreateAsync();
        MailMessageSummary unread = f.Row("unread"), b = f.Row("b");
        f.Vm.OpenMessageTab(unread);
        var tab = Assert.IsType<MessageTabViewModel>(f.Vm.ActiveTab);
        var body = f.Server.HoldBody = new TaskCompletionSource();
        var first = f.Vm.ShowTabMessageAsync(tab);
        f.Server.HoldBody = null;
        f.Vm.OpenMessageTab(b);
        await f.Vm.ShowTabMessageAsync(Assert.IsType<MessageTabViewModel>(f.Vm.ActiveTab));
        body.SetResult();
        await first;
        Assert.True(tab.IsOpening);
        Assert.False(unread.IsRead);
        f.Server.Marks.Clear();

        var onShow = new MailMessageDetail { AccountId = Work, FolderName = "INBOX", MessageId = "unread" };
        f.Vm.OpenMessageTab(unread, onShow);
        await f.Vm.ShowTabMessageAsync(tab);

        Assert.Same(onShow, f.Vm.MessageDetail);
        Assert.False(unread.IsRead);
        Assert.Empty(f.Server.Marks);
    }

    [Fact]
    public void AMovedMessageGetsFocusAndAHiddenListNeverDoes()
    {
        // The windows can't be opened here; the VM pass covers the behavior.
        var source = File.ReadAllText(Path.Combine(RepoRoot(), "QuickMail", "Views", "MainWindow.xaml.cs"));
        Assert.Contains("_focusGoesToMovedMessage = _vm.OpenMessageTab(showing, vm.MessageDetail);", source);
        foreach (var method in new[] { "FocusActiveMessagePanel", "ReturnFocusToMessageList" })
            Assert.Matches($@"private void {method}\(\)\s*\{{\s*LogService\.Debug\([^\n]*\n\s*if \(FocusMessageIfListIsHidden\(\)\) return;", source);
        Assert.Matches(@"if \(_vm\.IsMessageListAreaVisible\) return false;\s*if \(_webViewReady\) ReturnFocusToMessageBody\(\);\s*else FocusLastHeaderField\(\);", source);
        // The view model's request can come late, so it does nothing while the list is hidden.
        Assert.Contains("vm.MessageListFocusRequested += () => { if (_vm.IsMessageListAreaVisible) ReturnFocusToMessageList(); };", source);
        Assert.Single(Regex.Matches(source, @"MessageListFocusRequested \+="));
    }

    [Fact]
    public async Task TheListIsHiddenOnlyWhileATabShowsAMessageInTabMode()
    {
        var f = await Fixture.CreateAsync();
        f.UseTabs();
        Assert.True(f.Vm.IsMessageListAreaVisible);

        f.Vm.OpenMessageTab(f.Row("a"));
        Assert.False(f.Vm.IsMessageListAreaVisible);

        f.Vm.ActivateMessageListTab();
        Assert.True(f.Vm.IsMessageListAreaVisible);
    }

    [Fact]
    public async Task AWindowMovedBeforeItsMessageLoadedHasNotOpenedIt()
    {
        var f = await Fixture.CreateAsync();
        f.ActAsWindow();
        await f.Vm.SelectMessageCommand.ExecuteAsync(f.Row("a"));

        f.Vm.OpenMessageTab(f.Row("unread"), f.Vm.MessageDetail);   // still showing the message before it

        Assert.Equal("unread", f.Vm.MessageDetail?.MessageId);
        Assert.True(f.Row("unread").IsRead);
    }

    [Fact]
    public async Task AnotherFoldersMessageWithTheSameIdHasItsOwnTab()
    {
        var f = await Fixture.CreateAsync();
        f.UseTabs();
        var elsewhere = Msg("a", 9, read: false);
        elsewhere.FolderName = "Projects";

        f.Vm.OpenMessageTab(f.Row("a"));
        f.Vm.OpenMessageTab(elsewhere);

        Assert.Equal(2, f.Vm.OpenTabs.OfType<MessageTabViewModel>().Count());
        Assert.Equal(["read Projects a"], f.Server.Marks);
    }

    [Fact]
    public void TheWindowMovesWhatIsOnShowAndOpensTheRest()
    {
        // The windows can't be opened here. What each move hands over decides whether it is opening.
        var source = File.ReadAllText(Path.Combine(RepoRoot(), "QuickMail", "Views", "MainWindow.xaml.cs"));
        Assert.Contains("OpenMessageInNewWindow(tab.Summary, onShow: tab.IsOpening ? null : tab.Detail);", source);
        Assert.Contains("await _vm.ShowTabMessageAsync(msgTab);", source);
        Assert.Contains("_vm.OpenMessageTab(msg, target.OnShow);", source);
        Assert.Contains("OpenMessageInNewWindow(msg, onShow: target.OnShow);", source);
        Assert.Contains("winVm.MarkReadOnOpenAction = _vm.MarkOpened;", source);
        // A body that is not the message's own is neither handed to a window nor kept on a tab.
        Assert.Matches(@"if \(onShow != null && MainViewModel\.IsDetailOf\(onShow, summary\)\)\s*\{\s*winVm\.MessageDetail = onShow;", source);
        Assert.Matches(@"if \(MainViewModel\.IsDetailOf\(_vm\.MessageDetail, msgTab\.Summary\)\)\s*\{\s*msgTab\.Detail   = _vm\.MessageDetail;", source);
    }

    // ── What the command acts on ─────────────────────────────────────────────

    [Fact]
    public async Task WhileReadingItIsTheOpenMessageWhateverIsSelectedInTheList()
    {
        var f = await Fixture.CreateAsync();
        MailMessageSummary a = f.Row("a"), b = f.Row("b");
        await f.Vm.SelectMessageCommand.ExecuteAsync(a);
        f.Vm.SelectedMessage = b;   // F6 to the list, an arrow key, and F6 back

        Assert.Equal([a], f.Target(focusInMessage: true).Messages);
        Assert.Equal([a], f.Target(focusInMessage: true, group: [b, f.Row("unread")]).Messages);
        Assert.Equal([b], f.Target(focusInMessage: false).Messages);
        Assert.Equal([b], f.Target(focusInMessage: true, listOnly: true).Messages);
    }

    [Fact]
    public async Task WhileReadingTheMarkItemsAreAvailableWithNothingSelected()
    {
        var f = await Fixture.CreateAsync();
        f.Vm.SelectedMessage = null;
        f.Vm.RefreshReadStateTargets(f.Target(focusInMessage: false));
        Assert.False(f.Vm.HasMarkReadTarget);
        Assert.False(f.Vm.HasMarkUnreadTarget);

        await f.Vm.SelectMessageCommand.ExecuteAsync(f.Row("a"));
        f.Vm.SelectedMessage = null;   // a refresh or a filter took its row away
        f.Vm.RefreshMessageTarget();
        f.Vm.RefreshReadStateTargets(f.Target(focusInMessage: true));

        Assert.True(f.Vm.HasMarkReadTarget);
        Assert.True(f.Vm.HasMarkUnreadTarget);
        Assert.False(f.Vm.HasMessageTarget);   // Move to Folder and the rest act on the selection
    }

    [Fact]
    public async Task FromTheFolderTreeOnlyMarkAsReadIsAvailable()
    {
        var f = await Fixture.CreateAsync();

        f.Vm.RefreshReadStateTargets(f.Vm.ReadStateTargetFor(false, null, () => [], folderTreeFocused: true));

        Assert.True(f.Vm.HasMarkReadTarget);   // it marks the whole folder
        Assert.False(f.Vm.HasMarkUnreadTarget);
    }

    [Fact]
    public void WhatIsAvailableIsJudgedOnWhatTheCommandActsOn()
    {
        var views = Path.Combine(RepoRoot(), "QuickMail", "Views");
        var xaml = File.ReadAllText(Path.Combine(views, "MainWindow.xaml"));
        foreach (var (click, flag) in new[] { ("MenuMarkRead_Click", "HasMarkReadTarget"), ("MenuMarkUnread_Click", "HasMarkUnreadTarget") })
            Assert.Matches($@"Click=""{click}""\s+sc:CommandShortcut\.Id=""[\w.]+"">\s*<MenuItem\.Style>\s*<Style [^>]*>\s*<Style\.Triggers>\s*<DataTrigger Binding=""\{{Binding {flag}\}}""", xaml);
        var source = File.ReadAllText(Path.Combine(views, "MainWindow.xaml.cs"));
        Assert.Contains("_vm.RefreshReadStateTargets(TargetBehindMenu());", source);
        Assert.Matches(@"id: ""mail\.openInNewTab""[^;]*;[^;]*isAvailable: \(\) => !CalendarHasFocus && CurrentReadStateTarget\(\)\.Messages\.Count > 0", source);
    }

    [Fact]
    public async Task WhileReadingItIsTheOpenMessageAfterItsRowHasGone()
    {
        // Opened in the Unread filter, it is read, so a refresh takes its row out and selects nothing.
        var f = await Fixture.CreateAsync();
        f.Vm.SetFilterCommand.Execute("unread");
        await f.SettleAsync();
        var open = f.Row("unread");
        await f.Vm.SelectMessageCommand.ExecuteAsync(open);
        f.Server.Mail.Single(m => m.MessageId == "unread").IsRead = true;
        f.Server.Mail.Single(m => m.MessageId == "b").IsRead = false;
        await f.Vm.RefreshCommand.ExecuteAsync(null);
        await f.SettleAsync();
        Assert.DoesNotContain(f.Vm.Messages, m => m.MessageId == "unread");
        Assert.Null(f.Vm.SelectedMessage);
        Assert.True(f.Vm.IsMessageOpen);

        var target = f.Target(focusInMessage: true, group: [f.Row("b")]);
        Assert.Equal(["unread"], target.Messages.Select(m => m.MessageId));
        await f.Vm.MarkMessagesUnreadAsync(target.Messages);

        Assert.False(f.Row("unread").IsRead);   // and it is back
    }

    [Fact]
    public async Task WhileReadingItIsTheOpenMessageAfterTheListIsReloaded()
    {
        var f = await Fixture.CreateAsync();
        await f.Vm.SelectMessageCommand.ExecuteAsync(f.Row("a"));
        var detail = f.Vm.MessageDetail;
        var before = f.Vm.Messages;
        for (var i = 0; i < 200; i++) f.Server.Mail.Add(Msg($"new{i}", 3 + i, read: true));
        await f.Vm.RefreshCommand.ExecuteAsync(null);
        await f.SettleAsync();
        Assert.NotSame(before, f.Vm.Messages);   // too many changes to make in place
        f.Vm.SelectedMessage = f.Row("b");
        Assert.Same(detail, f.Vm.MessageDetail);

        await f.Vm.MarkMessagesUnreadAsync(f.Target(focusInMessage: true).Messages);

        Assert.False(f.Row("a").IsRead);
        Assert.Equal(["unread INBOX a"], f.Server.Marks);
    }

    [Fact]
    public async Task InATabItIsTheTabsMessageWithoutFocusInTheBody()
    {
        var f = await Fixture.CreateAsync();
        f.UseTabs();
        MailMessageSummary a = f.Row("a"), b = f.Row("b");
        f.Vm.OpenMessageTab(a);
        var tab = f.Vm.ActiveTab;
        f.Vm.OpenMessageTab(b);
        f.Vm.SelectedMessage = null;
        Assert.Equal([b], f.Target(focusInMessage: false).Messages);

        f.Vm.ActiveTab = tab;
        f.Vm.SelectedMessage = b;
        Assert.Equal([a], f.Target(focusInMessage: false).Messages);

        f.Vm.ActivateMessageListTab();
        f.Vm.SelectedMessage = b;
        Assert.Equal([b], f.Target(focusInMessage: false).Messages);
    }

    [Fact]
    public async Task ClosingTheMessageForgetsIt()
    {
        var f = await Fixture.CreateAsync();
        await f.Vm.SelectMessageCommand.ExecuteAsync(f.Row("a"));
        Assert.Same(f.Row("a"), f.Vm.OpenMessage);

        f.Vm.IsMessageOpen = false;
        f.Vm.MessageDetail = null;

        Assert.Null(f.Vm.OpenMessage);
    }

    [Fact]
    public async Task InTheListItIsTheGroupElseEverySelectedMessage()
    {
        var f = await Fixture.CreateAsync();
        MailMessageSummary x = Msg("x", 1, true), y = Msg("y", 2, true);

        Assert.Equal([x, y], f.Vm.ReadStateTargetFor(false, [x, y], () => [x], folderTreeFocused: false).Messages);
        Assert.Equal([x, y], f.Vm.ReadStateTargetFor(false, null, () => [x, y], folderTreeFocused: false).Messages);
    }

    [Fact]
    public void OnlyFromTheFolderTreeWithNothingSelectedIsItTheWholeFolder()
    {
        MailMessageSummary x = Msg("x", 1, true), y = Msg("y", 2, true);
        IReadOnlyList<MailMessageSummary> folder = [x, y];

        Assert.Equal(folder, new ReadStateTarget([], FolderTreeFocused: true).ForMarkAsRead(folder));
        Assert.Equal([x], new ReadStateTarget([x], FolderTreeFocused: true).ForMarkAsRead(folder));
        Assert.Empty(new ReadStateTarget([], FolderTreeFocused: false).ForMarkAsRead(folder));
        Assert.Empty(new ReadStateTarget([], FolderTreeFocused: true).Messages);   // Mark as Unread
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
        f.Server.Failure = new IOException("the connection was lost");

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

        /// <summary>Loads what the window loads as a tab becomes active, which here finishes at once.</summary>
        public void ActAsWindow() => Vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(MainViewModel.ActiveTab)) return;
            if (Vm.ActiveTab is MessageTabViewModel tab)
            {
                Assert.True(Vm.ShowTabMessageAsync(tab).IsCompletedSuccessfully);
                Vm.IsMessageOpen = true;
            }
            else
            {
                Vm.IsMessageOpen = false;
                Vm.MessageDetail = null;
            }
        };

        public void UseTabs()
        {
            Vm.ApplySettings(new ConfigModel { Windowing = new WindowingPreferences { MessageOpenMode = MessageOpenMode.Tab } });
            ActAsWindow();
        }

        /// <summary>New row objects for the same messages.</summary>
        public async Task ReloadAsync()
        {
            var before = Row("a");
            await Vm.SelectFolderCommand.ExecuteAsync(RecordingServer.Inbox());
            await SettleAsync();
            Assert.NotSame(before, Row("a"));
        }

        /// <summary>What the command acts on, with the list's selection being the selected message.</summary>
        public ReadStateTarget Target(bool focusInMessage, IReadOnlyList<MailMessageSummary>? group = null, bool listOnly = false) =>
            Vm.ReadStateTargetFor(focusInMessage, group, () => Vm.SelectedMessage is { } m ? [m] : [], folderTreeFocused: false, listOnly);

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
        public Exception? Failure { get; set; }
        public TaskCompletionSource? HoldBody { get; set; }

        public override Task MarkReadAsync(Guid accountId, string folderName, string messageId, CancellationToken ct = default) =>
            MarkReadBatchAsync(accountId, folderName, [messageId], ct);

        public override Task MarkReadBatchAsync(Guid accountId, string folderName, IList<string> messageIds, CancellationToken ct = default)
        {
            Marks.Add($"read {folderName} {string.Join(',', messageIds)}");
            return Task.CompletedTask;
        }

        public override async Task<MailMessageDetail> GetMessageDetailAsync(Guid accountId, string folderName, string messageId, CancellationToken ct = default)
        {
            BodiesFetched.Add(messageId);
            if (HoldBody is { } hold) await hold.Task;
            return new MailMessageDetail { AccountId = accountId, FolderName = folderName, MessageId = messageId };
        }

        public static MailFolderModel Inbox(int unread = 0) => new()
        {
            AccountId = Work, FullName = "INBOX", DisplayName = "Inbox", Kind = SpecialFolderKind.Inbox, UnreadCount = unread,
        };

        public override Task MarkUnreadBatchAsync(Guid accountId, string folderName, IList<string> messageIds, CancellationToken ct = default)
        {
            Marks.Add($"unread {folderName} {string.Join(',', messageIds)}");
            return Failure is { } failure ? Task.FromException(failure) : Hold?.Task ?? Task.CompletedTask;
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

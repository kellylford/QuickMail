using System;
using System.Linq;
using QuickMail.Models;
using QuickMail.Views;
using Xunit;
using static QuickMail.Tests.MainWindowPaneKeyInputTests;

namespace QuickMail.Tests;

/// <summary>
/// Opening a message in the main window, with real keys (#1555). Focus is asked for when the key is pressed, so what
/// the user does while the message loads has the last word. The loads here wait until the test lets them go.
/// </summary>
[Collection("WpfTests")]
public class MessageOpenInputTests
{
    private const string TheFolderTree = "the folder tree";
    private const string MessageLoaded = "Status: Message loaded.";

    // ── While it loads ──────────────────────────────────────────────────────

    /// <summary>
    /// The menu holds the message back, and it is gone into and read when the menu closes. Said as well when it arrived,
    /// it was heard twice.
    /// </summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.ReadingPane, "Alt")]
    [InlineData(MessageOpenMode.Tab, "Alt")]
    [InlineData(MessageOpenMode.ReadingPane, "Alt+M")]
    [InlineData(MessageOpenMode.Tab, "Alt+M")]
    public void AMessageThatArrivesWhileAMenuIsOpenIsNotAnnouncedAsWellAsRead(MessageOpenMode mode, string way) => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], mode);
        var loading = StartASlowOpen(app, app.Messages[1]);
        OpenAMenu(app, way);
        using var speech = Listen(app);

        LetItOpen(app, loading);
        Assert.True(way == "Alt" ? app.IsMenuBarFocused : app.IsAMenuOpen, "the message took focus out of the menu; it is on " + app.FocusedDescription);
        CheckNothingSaid(speech, "the message arriving");

        LeaveTheMenus(app);
        app.WaitUntil(() => app.BodyHasFocus && !app.IsOpeningMessageBody, () => "focus is not in the message; it is on " + app.FocusedDescription);
        app.Settle();
        CheckInTheMessage(app);
    });

    /// <summary>A slow load says that it is loading. Nothing is said when it arrives, as focus going in is read.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.ReadingPane, true)]
    [InlineData(MessageOpenMode.Tab, true)]
    [InlineData(MessageOpenMode.ReadingPane, false)]
    public void ASlowMessageTakesFocusWhenItArrives(MessageOpenMode mode, bool statusIsSpoken) => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], mode);
        using var speech = Listen(app);
        try
        {
            AccessibilityHelper.Configure(new ConfigModel { AnnounceStatus = statusIsSpoken });

            var loading = StartASlowOpen(app, app.Messages[1]);
            var said = speech.TakeOnceQuiet();
            if (statusIsSpoken) Assert.Equal("Status: Loading message…", Assert.Single(said).ToString());
            else Assert.Empty(said);

            LetItOpen(app, loading);

            CheckInTheMessage(app);
            CheckNothingSaid(speech, "the message arriving");
        }
        finally
        {
            AccessibilityHelper.Configure(new ConfigModel());
        }
    });

    /// <summary>The menu keeps focus, and gives it to the message and not to the row it was opened from.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.ReadingPane)]
    [InlineData(MessageOpenMode.Tab)]
    public void AMenuOpenedDuringTheLoadKeepsFocusUntilItCloses(MessageOpenMode mode) => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], mode);
        var loading = StartASlowOpen(app, app.Messages[1]);
        OpenAMenu(app, "Alt");

        LetItOpen(app, loading);
        Assert.True(app.IsMenuBarFocused, "the message took focus out of the menu bar; it is on " + app.FocusedDescription);

        LeaveTheMenus(app);
        app.WaitUntil(() => app.BodyHasFocus && !app.IsOpeningMessageBody, () => "leaving the menu went to " + app.FocusedDescription);
        app.Settle();
        CheckInTheMessage(app);
    });

    /// <summary>
    /// Anywhere the user goes in the meantime is where they stay. The message shows and does not take focus, and that it
    /// has loaded is said, as nothing else tells them.
    /// </summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("F6")]
    [InlineData("Ctrl+2")]
    [InlineData("Ctrl+3")]
    public void AKeyPressedDuringTheLoadHasTheLastWord(string key) => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], MessageOpenMode.ReadingPane);
        var loading = StartASlowOpen(app, app.Messages[1]);
        Func<bool> there = key switch
        {
            "F6" => () => app.IsStatusBarFocused,
            "Ctrl+2" => () => app.IsIn(TheFolderTree),
            _ => () => app.FocusedMessage is not null,
        };

        if (key == "F6") OsInput.PressKey(OsInput.VK_F6);
        else OsInput.PressCtrlKey(key[^1]);
        app.WaitUntil(there, () => key + " went to " + app.FocusedDescription);
        using var speech = Listen(app);
        LetItOpen(app, loading);

        Assert.True(there(), "the message took focus; it is on " + app.FocusedDescription);
        Assert.Equal(MessageLoaded, Assert.Single(speech.TakeOnceQuiet()).ToString());
        if (key == "Ctrl+3") CheckDownMoves(app);
    });

    /// <summary>
    /// The user stays on the row they went to, and a command there acts on that row and not on the message that has opened.
    /// It used to be dropped without a word.
    /// </summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void AnArrowKeyDuringTheLoadLeavesFocusOnTheNewRow() => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], MessageOpenMode.ReadingPane);
        var loading = StartASlowOpen(app, app.Messages[1]);
        CheckDownMoves(app);
        var row = app.FocusedMessage!;
        using var speech = Listen(app);

        LetItOpen(app, loading);

        Assert.Equal(row, app.FocusedMessage);
        Assert.Equal(app.Messages[1], app.OpenMessage);
        Assert.Equal(MessageLoaded, Assert.Single(speech.TakeOnceQuiet()).ToString());
        OsInput.PressKey(OsInput.VK_DELETE);
        app.WaitUntil(() => !app.Mail.Trashed.IsEmpty, () => "Delete deleted nothing; focus is on " + app.FocusedDescription);
        app.Settle();
        Assert.Equal(row.MessageId, Assert.Single(app.Mail.Trashed));
        Assert.True(app.FocusedMessage is not null, "after Delete, focus is on " + app.FocusedDescription);
    });

    /// <summary>In a tab the message covers the row, and focus can't be left there. It is read, and a command acts on it.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void InATabAMessageThatCoversTheNewRowTakesFocus() => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], MessageOpenMode.Tab);
        var loading = StartASlowOpen(app, app.Messages[1]);
        CheckDownMoves(app);
        var row = app.FocusedMessage!;
        using var speech = Listen(app);

        LetItOpen(app, loading);

        app.WaitUntil(() => app.BodyHasFocus && !app.IsOpeningMessageBody, () => "focus was left on " + app.FocusedDescription);
        app.Settle();
        CheckInTheMessage(app);
        CheckNothingSaid(speech, "the message arriving");
        Assert.Equal(app.Messages[1], app.OpenMessage);
        Assert.True(app.SelectedMessageIs(row), "the list's selection moved.");
        // From a header field: a command relayed out of the page looks through the Application's windows, which belong to
        // another thread here.
        app.FocusAHeaderField();
        app.Settle();
        OsInput.PressKey(OsInput.VK_DELETE);
        app.WaitUntil(() => !app.Mail.Trashed.IsEmpty, () => "Delete deleted nothing; focus is on " + app.FocusedDescription);
        app.Settle();
        Assert.Equal(app.Messages[1].MessageId, Assert.Single(app.Mail.Trashed));
    });

    /// <summary>
    /// The message has covered the list, and its page has not come. The row is the last thing the user heard, so Delete
    /// deletes that, not a message nothing has told them of. That one stays, and is gone into when its page comes.
    /// </summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void DeleteBeforeTheTabsPageHasComeDeletesTheRowTheUserWentTo() => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], MessageOpenMode.Tab);
        var loading = StartASlowOpen(app, app.Messages[1]);
        CheckDownMoves(app);
        var row = app.FocusedMessage!;
        var pages = app.PagesStarted;
        var page = app.HoldThePage();
        app.LetGo(loading);
        app.WaitUntil(() => app.IsMessageOpen && app.PagesStarted > pages, "setup: the message did not load");
        app.Settle();

        OsInput.PressKey(OsInput.VK_DELETE);
        app.WaitUntil(() => !app.Mail.Trashed.IsEmpty, () => "Delete deleted nothing; focus is on " + app.FocusedDescription);
        // The row has gone, and nothing has said where the list is now.
        app.Settle();
        using (var speech = app.RecordSpeech())
        {
            speech.TakeOnceQuiet();
            OsInput.PressKey(OsInput.VK_DELETE);
            Assert.Equal("Result: The message is still loading.", Assert.Single(speech.TakeOnceQuiet()).ToString());
        }
        LetThePageShow(app, page);
        app.WaitUntil(() => app.BodyHasFocus && !app.IsOpeningMessageBody, () => "after Delete, focus is on " + app.FocusedDescription);
        app.Settle();

        Assert.Equal(row.MessageId, Assert.Single(app.Mail.Trashed));
        Assert.True(app.HasTabOf(app.Messages[1]), "the message's tab closed: " + app.Tabs);
        CheckInTheMessage(app);
    });

    /// <summary>The first message is given up, and is not shown or said later.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.ReadingPane)]
    [InlineData(MessageOpenMode.Tab)]
    public void EnterOnAnotherRowDuringTheLoadOpensThatOne(MessageOpenMode mode) => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], mode);
        var pages = app.PagesStarted;
        var loading = StartASlowOpen(app, app.Messages[1]);
        CheckDownMoves(app);
        var row = app.FocusedMessage!;
        OsInput.PressKey(OsInput.VK_RETURN);
        app.Settle();
        using var speech = Listen(app);

        LetItOpen(app, loading);
        app.WaitUntil(() => app.BodyHasFocus && !app.IsOpeningMessageBody, () => "focus did not go to the message; it is on " + app.FocusedDescription);
        app.Settle();

        Assert.Equal(row, app.OpenMessage);
        Assert.Equal(pages + 1, app.PagesStarted);
        CheckInTheMessage(app);
        CheckNothingSaid(speech, "the message arriving");
    });

    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.ReadingPane)]
    [InlineData(MessageOpenMode.Tab)]
    public void EscapeAfterAnArrowKeyDuringTheLoadStillDropsTheMessage(MessageOpenMode mode) => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], mode);
        var pages = app.PagesStarted;
        var loading = StartASlowOpen(app, app.Messages[1]);
        CheckDownMoves(app);
        var row = app.FocusedMessage!;
        using var speech = Listen(app);

        OsInput.PressKey(OsInput.VK_ESCAPE);
        app.WaitUntil(() => !app.IsBusy, "the message is still loading");
        app.LetGo(loading);
        app.Settle();

        CheckNothingSaid(speech, "Escape");
        Assert.False(app.IsMessageOpen, "the message opened.");
        Assert.Equal(pages, app.PagesStarted);
        Assert.Equal(row, app.FocusedMessage);
        CheckDownMoves(app);
    });

    /// <summary>The message does not open, and nothing is said of it later.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(true)]
    [InlineData(false)]
    public void EscapeDuringTheLoadDropsTheMessage(bool fromTheRow) => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], MessageOpenMode.ReadingPane);
        var pages = app.PagesStarted;
        var loading = StartASlowOpen(app, app.Messages[1]);
        if (!fromTheRow) app.PutFocusNowhere();
        using var speech = Listen(app);

        OsInput.PressKey(OsInput.VK_ESCAPE);
        app.WaitUntil(() => app.FocusedMessage == app.Messages[1], () => "Escape went to " + app.FocusedDescription);
        Assert.False(app.IsBusy, "the message is still loading.");
        app.LetGo(loading);
        app.Settle();

        CheckNothingSaid(speech, "Escape");
        Assert.False(app.IsMessageOpen, "the message opened.");
        Assert.Equal(pages, app.PagesStarted);
        CheckDownMoves(app);

        // The next one opens as ever.
        var rendered = app.BodiesRendered;
        OsInput.PressKey(OsInput.VK_RETURN);
        app.WaitForABody(rendered);
        CheckInTheMessage(app);
    });

    /// <summary>It used to be rendered for each press, and read again from its top.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void EnterPressedTwiceOnASlowMessageShowsItOnce() => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], MessageOpenMode.ReadingPane);
        var pages = app.PagesStarted;
        var loading = StartASlowOpen(app, app.Messages[1]);
        OsInput.PressKey(OsInput.VK_RETURN);
        app.Settle();

        LetItOpen(app, loading);
        app.Settle();

        Assert.Equal(pages + 1, app.PagesStarted);
        CheckInTheMessage(app);
    });

    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.ReadingPane)]
    [InlineData(MessageOpenMode.Tab)]
    public void LeavingQuickMailDuringTheLoadIsNotFollowedByTheMessageTakingFocus(MessageOpenMode mode) => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], mode);
        var loading = StartASlowOpen(app, app.Messages[1]);

        app.LeaveForAnotherProgramAndBack();
        using var speech = Listen(app);
        LetItOpen(app, loading);

        // In a tab the message covers the row, and focus can't be left there.
        if (mode == MessageOpenMode.Tab)
        {
            app.WaitUntil(() => app.BodyHasFocus && !app.IsOpeningMessageBody, () => "focus was left on " + app.FocusedDescription);
            app.Settle();
            CheckInTheMessage(app);
            CheckNothingSaid(speech, "the message arriving");
            return;
        }
        Assert.True(app.FocusedMessage is not null, "focus went to " + app.FocusedDescription);
        Assert.Equal(MessageLoaded, Assert.Single(speech.TakeOnceQuiet()).ToString());
        CheckDownMoves(app);
    });

    /// <summary>It used to say that no message was open.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.ReadingPane)]
    [InlineData(MessageOpenMode.Tab)]
    public void CtrlFourDuringTheLoadGoesToTheMessageWhenItArrives(MessageOpenMode mode) => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], mode);
        var loading = StartASlowOpen(app, app.Messages[1]);
        PressCtrlTo(app, '2', TheFolderTree, () => app.IsIn(TheFolderTree));
        using var speech = Listen(app);

        OsInput.PressCtrlKey('4');
        app.Settle();
        Assert.True(app.IsIn(TheFolderTree), "Ctrl+4 went to " + app.FocusedDescription + " before there was a message.");
        LetItOpen(app, loading);

        app.WaitUntil(() => app.BodyHasFocus && !app.IsOpeningMessageBody, () => "focus did not go to the message; it is on " + app.FocusedDescription);
        CheckInTheMessage(app);
        CheckNothingSaid(speech, "Ctrl+4");
    });

    /// <summary>
    /// The message has loaded, and its page has not come yet: the one on show is still the message before it. Going there
    /// then used to count as done, and the new page came with focus on nothing in it.
    /// </summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.ReadingPane)]
    [InlineData(MessageOpenMode.Tab)]
    public void CtrlFourBeforeThePageHasComeWaitsForIt(MessageOpenMode mode) => MouseClickInputTests.Run(app =>
    {
        var page = OpenAnotherWithoutItsPage(app, mode);
        PressCtrlTo(app, '2', TheFolderTree, () => app.IsIn(TheFolderTree));
        using var speech = Listen(app);
        var entries = app.BodyEntries;

        OsInput.PressCtrlKey('4');
        app.Settle();
        Assert.True(app.IsIn(TheFolderTree), "Ctrl+4 went to " + app.FocusedDescription + " before there was a page.");
        LetThePageShow(app, page);

        app.WaitUntil(() => app.BodyHasFocus && !app.IsOpeningMessageBody, () => "focus did not go to the message; it is on " + app.FocusedDescription);
        app.Settle();
        CheckInTheMessage(app);
        Assert.Equal(entries + 1, app.BodyEntries);
        CheckNothingSaid(speech, "Ctrl+4");
    });

    /// <summary>F6 goes past a message with no page yet, in both directions, and comes to it once it is there.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void F6GoesPastAMessageWhosePageHasNotCome() => MouseClickInputTests.Run(app =>
    {
        var page = OpenAnotherWithoutItsPage(app, MessageOpenMode.ReadingPane);

        app.PressF6To("the header fields", () => app.FocusedField == "SubjectField");
        app.PressF6To("the status bar", () => app.IsStatusBarFocused);
        app.PressF6To("the header fields", () => app.FocusedField == "SubjectField", back: true);
        using var speech = Listen(app);
        LetThePageShow(app, page);

        Assert.Equal("SubjectField", app.FocusedField);
        Assert.Equal(MessageLoaded, Assert.Single(speech.TakeOnceQuiet()).ToString());
        app.PressF6To("the message", () => app.BodyHasFocus && !app.IsOpeningMessageBody);
        CheckInTheMessage(app);
    });

    /// <summary>A page that comes later than anything waits for it is still the one that is read.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void AVerySlowPageTakesFocusWhenItComes() => MouseClickInputTests.Run(app =>
    {
        OpenOne(app, MessageOpenMode.ReadingPane);
        PressCtrlTo(app, '3', "the list", () => app.FocusedMessage is not null);
        app.SelectInTheList(app.Messages[2]);
        app.FocusMessageRow(app.Messages[2]);
        app.Settle();
        var rendered = app.BodiesRendered;
        app.KeepThePageBusyFor(TimeSpan.FromSeconds(6));

        OsInput.PressKey(OsInput.VK_RETURN);

        app.WaitUntil(() => app.IsMessageOpen && app.BodiesRendered > rendered && app.BodyHasFocus && !app.IsOpeningMessageBody,
                      () => "the message was not read; focus is on " + app.FocusedDescription, seconds: 30);
        app.Settle();
        CheckInTheMessage(app);
        PressCtrlTo(app, '3', "the list", () => app.FocusedMessage is not null);
    });

    /// <summary>The menu closes, as it does for a key that goes to any other pane, and the message is gone to when it comes.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("Alt")]
    [InlineData("Alt+M")]
    public void CtrlFourInAMenuDuringTheLoadClosesTheMenu(string way) => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], MessageOpenMode.ReadingPane);
        var loading = StartASlowOpen(app, app.Messages[1]);
        OpenAMenu(app, way);
        using var speech = Listen(app);

        OsInput.PressCtrlKey('4');
        app.WaitUntil(() => !app.IsAMenuReportedOpen && !app.IsAMenuOpen && !app.IsMenuBarFocused, () => "the menu is still open; focus is on " + app.FocusedDescription);
        app.Settle();
        Assert.Equal(app.Messages[1], app.FocusedMessage);
        LetItOpen(app, loading);

        app.WaitUntil(() => app.BodyHasFocus && !app.IsOpeningMessageBody, () => "focus did not go to the message; it is on " + app.FocusedDescription);
        app.Settle();
        CheckInTheMessage(app);
        CheckNothingSaid(speech, "Ctrl+4");
    });

    // ── Other ways to open one ──────────────────────────────────────────────

    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.ReadingPane)]
    [InlineData(MessageOpenMode.Tab)]
    public void AMessageOpenedFromAConversationTakesFocus(MessageOpenMode mode) => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], mode);
        app.ShowConversations();
        app.Settle();
        app.FocusConversation(1);
        app.Settle();
        PressEnterAndCheck(app);
    });

    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.ReadingPane)]
    [InlineData(MessageOpenMode.Tab)]
    public void AMessageOpenedFromTheSearchResultsTakesFocus(MessageOpenMode mode) => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], mode);
        app.SearchFor("message", inTheCalendar: false);
        OsInput.PressKey(OsInput.VK_DOWN);
        app.WaitUntil(() => app.FocusedMessage is not null, () => "Down did not go to the results; focus is on " + app.FocusedDescription);
        app.Settle();
        PressEnterAndCheck(app);
    });

    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.ReadingPane)]
    [InlineData(MessageOpenMode.Tab)]
    public void AMessageOpenedFromItsNotificationTakesFocus(MessageOpenMode mode) => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], mode);
        app.FocusFolder(app.Inbox);
        app.Settle();
        var rendered = app.BodiesRendered;

        app.ClickTheNotificationFor(app.Messages[1]);
        app.WaitForABody(rendered);

        CheckInTheMessage(app);
    });

    /// <summary>It used to load behind the calendar and never be shown, whatever the setting for opening messages.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.ReadingPane)]
    [InlineData(MessageOpenMode.Tab)]
    [InlineData(MessageOpenMode.Window)]
    public void TheInvitationBehindAnAppointmentOpensAsMessagesDo(MessageOpenMode mode) => MouseClickInputTests.Run(app =>
    {
        GoToTheAppointment(app, mode);
        if (mode != MessageOpenMode.Window)
        {
            PressEnterAndCheck(app);
            OsInput.PressKey(OsInput.VK_ESCAPE);
            app.WaitUntil(() => app.IsCalendarListFocused, () => "Escape went to " + app.FocusedDescription);
            return;
        }
        OsInput.PressKey(OsInput.VK_RETURN);
        app.WaitUntil(() => app.IsAMessageWindowsBodyOpen, () => "no message window opened; focus is on " + app.FocusedDescription, seconds: 30);
    }, withCalendar: true);

    /// <summary>Escape drops the invitation, and does not leave the calendar for the folder tree meanwhile.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void EscapeWhileAnInvitationLoadsStaysInTheCalendar() => MouseClickInputTests.Run(app =>
    {
        GoToTheAppointment(app, MessageOpenMode.ReadingPane);
        var loading = app.HoldEveryLoad();
        OsInput.PressKey(OsInput.VK_RETURN);
        app.WaitUntil(() => app.IsBusy, () => "setup: Enter did not start to load the message; focus is on " + app.FocusedDescription);
        app.Settle();

        OsInput.PressKey(OsInput.VK_ESCAPE);
        app.WaitUntil(() => !app.IsBusy, "the message is still loading");
        app.LetGo(loading);
        app.Settle();

        Assert.True(app.IsCalendarListFocused, "Escape went to " + app.FocusedDescription);
        Assert.False(app.IsMessageOpen, "the message opened.");
    }, withCalendar: true);

    /// <summary>Focus is somewhere the keys work once Settings closes, and the next message opens in the new way.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.ReadingPane, "tab")]
    [InlineData(MessageOpenMode.Tab, "readingPane")]
    public void ChangingHowMessagesOpenWithOneOpenLeavesFocusWorking(MessageOpenMode mode, string to) => MouseClickInputTests.Run(app =>
    {
        OpenOne(app, mode);

        app.ChooseInSettingsHowMessagesOpen(to);
        app.WaitUntil(() => app.IsMainWindowActive && app.FocusedPane != "Nowhere", () => "focus was lost; it is on " + app.FocusedDescription);
        app.Settle();

        PressCtrlTo(app, '3', "the list", () => app.FocusedMessage is not null);
        app.SelectInTheList(app.Messages[2]);
        app.FocusMessageRow(app.Messages[2]);
        app.Settle();
        PressEnterAndCheck(app);
        Assert.Equal(to == "tab",app.HasTabOf(app.Messages[2]));
    });

    /// <summary>
    /// The tab list, closed over a message that arrived behind it, has put focus back in the page already, so it is sent in
    /// fewer times than by a key that comes from another pane (#1515).
    /// </summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ClosingTheTabListDoesNotSendFocusIntoTheMessageAgain() => MouseClickInputTests.Run(app =>
    {
        app.OpenInTabs(MessageOpenMode.Tab, app.Messages[0], app.Messages[2]);
        app.GoToTab(app.Messages[0]);
        var loading = app.HoldTheLoadOf(app.Messages[2]);
        app.ClickInTheMessageBody();
        OsInput.PressCtrlKey('W');
        app.WaitUntil(() => app.Tabs.Contains("*" + app.Messages[2].Subject, StringComparison.Ordinal), () => "setup: the tabs are " + app.Tabs);
        app.Settle();
        OsInput.PressKeyWith(OsInput.VK_OEM_3, ctrl: true, shift: true);
        app.WaitUntil(() => app.IsTabListFocused, () => "setup: the tab list did not open; focus is on " + app.FocusedDescription);
        app.Settle();
        LetItOpen(app, loading);

        var entries = app.BodyEntries;
        var sent = app.TimesSentIntoTheMessage;
        OsInput.PressKey(OsInput.VK_ESCAPE);
        app.WaitUntil(() => app.BodyEntries > entries, () => "the message was not opened; focus is on " + app.FocusedDescription);
        app.Settle();
        var byTheTabList = app.TimesSentIntoTheMessage - sent;
        CheckInTheMessage(app);

        app.PressF6To("the status bar", () => app.IsStatusBarFocused);
        entries = app.BodyEntries;
        sent = app.TimesSentIntoTheMessage;
        OsInput.PressCtrlKey('4');
        app.WaitUntil(() => app.BodyEntries > entries, () => "Ctrl+4 went to " + app.FocusedDescription);
        app.Settle();
        var byAKey = app.TimesSentIntoTheMessage - sent;

        Assert.True(byTheTabList < byAKey, $"focus was sent in {byTheTabList} times by the tab list and {byAKey} by Ctrl+4.");
    });

    // ── A load that fails ───────────────────────────────────────────────────

    /// <summary>It is a Result: turning off status messages does not hide that the message can't be read.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void ALoadThatFailsSaysSoAndLeavesFocusOnTheRow(bool ctrlFour, bool resultsAreSpoken) => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], MessageOpenMode.ReadingPane);
        var loading = StartASlowOpen(app, app.Messages[1]);
        app.Mail.NoBodies = true;
        using var speech = Listen(app);
        try
        {
            AccessibilityHelper.Configure(new ConfigModel { AnnounceStatus = false, AnnounceResults = resultsAreSpoken });
            if (ctrlFour) OsInput.PressCtrlKey('4');
            app.Settle();

            app.LetGo(loading);
            app.WaitUntil(() => !app.IsBusy, "the load did not end");
            app.Settle();

            var said = speech.TakeOnceQuiet();
            if (resultsAreSpoken)
            {
                var failure = Assert.Single(said);
                Assert.Equal(AnnouncementCategory.Result, failure.Category);
                Assert.Contains("load message", failure.Text);
            }
            else Assert.Empty(said);
        }
        finally
        {
            AccessibilityHelper.Configure(new ConfigModel());
        }
        Assert.False(app.IsMessageOpen, "a message is on show.");
        Assert.Equal(app.Messages[1], app.FocusedMessage);
        CheckDownMoves(app);
    });

    // ── Escape, and a page rendered again ───────────────────────────────────

    /// <summary>As soon as the page starts to take focus, or just after. Nothing of it comes back later.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.ReadingPane)]
    [InlineData(MessageOpenMode.Tab)]
    public void EscapeAsTheMessageArrivesGoesBackToTheList(MessageOpenMode mode) => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], mode);
        app.SelectInTheList(app.Messages[1]);   // Enter opens the selected row
        app.FocusMessageRow(app.Messages[1]);
        app.Settle();
        OsInput.PressKey(OsInput.VK_RETURN);
        app.WaitUntil(() => app.IsMessageOpen && (app.IsOpeningMessageBody || app.BodyHasFocus),
                      () => "setup: the message did not open; focus is on " + app.FocusedDescription, seconds: 15);

        OsInput.PressKey(OsInput.VK_ESCAPE);

        app.WaitUntil(() => !app.IsMessageOpen && app.FocusedMessage == app.Messages[1], () => "Escape went to " + app.FocusedDescription);
        app.Settle();
        Assert.Equal(app.Messages[1], app.FocusedMessage);
        CheckDownMoves(app);
    });

    /// <summary>
    /// The page goes and comes back, for a change of view or theme or for its pictures. Focus is where it was, in the
    /// message or out of it, and that the message has loaded is not said again.
    /// </summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("view", true)]
    [InlineData("view", false)]
    [InlineData("theme", true)]
    [InlineData("theme", false)]
    [InlineData("pictures", true)]
    [InlineData("pictures", false)]
    public void RenderingTheMessageAgainLeavesFocusWhereItWas(string change, bool inTheMessage) => MouseClickInputTests.Run(app =>
    {
        app.PutAPictureInEveryMessage();
        OpenOne(app, MessageOpenMode.ReadingPane);
        if (!inTheMessage) PressCtrlTo(app, '2', TheFolderTree, () => app.IsIn(TheFolderTree));
        using var speech = Listen(app);
        var rendered = app.BodiesRendered;

        switch (change)
        {
            case "view": app.RunCommand("view.togglePlainText"); break;
            case "theme": app.ChangeTheThemeTo("dark"); break;
            default: app.RunCommand("view.loadPictures"); break;
        }
        app.WaitForABody(rendered);

        var expected = change switch
        {
            "view" => "Plain text view on.",
            "theme" => "Theme changed to Parchment.",
            _ => "Loading pictures.",
        };
        Assert.Equal(expected, Assert.Single(speech.TakeOnceQuiet()).Text);
        if (inTheMessage) CheckInTheMessage(app);
        else Assert.True(app.IsIn(TheFolderTree), "focus went to " + app.FocusedDescription);
    }, withThemes: true);

    /// <summary>Nothing is on show to render again, and the message asked for still takes focus.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void AChangeOfViewDuringTheLoadDoesNotLoseTheMessagesFocus() => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], MessageOpenMode.ReadingPane);
        var loading = StartASlowOpen(app, app.Messages[1]);

        app.RunCommand("view.togglePlainText");
        app.Settle();
        LetItOpen(app, loading);

        app.WaitUntil(() => app.BodyHasFocus, () => "focus did not go to the message; it is on " + app.FocusedDescription);
        CheckInTheMessage(app);
    });

    private static void LetItOpen(MouseClickInputTests.AppUnderMouse app, System.Threading.Tasks.TaskCompletionSource loading)
    {
        var rendered = app.BodiesRendered;
        app.LetGo(loading);
        app.WaitForABody(rendered);
    }

    /// <summary>Opens the second message, then the third as far as its page, which waits. Focus is on the third's row.</summary>
    private static System.Threading.Tasks.TaskCompletionSource OpenAnotherWithoutItsPage(MouseClickInputTests.AppUnderMouse app, MessageOpenMode mode)
    {
        OpenOne(app, mode);
        PressCtrlTo(app, '3', "the list", () => app.FocusedMessage is not null);
        app.SelectInTheList(app.Messages[2]);
        app.FocusMessageRow(app.Messages[2]);
        app.Settle();
        var pages = app.PagesStarted;
        var page = app.HoldThePage();
        OsInput.PressKey(OsInput.VK_RETURN);
        app.WaitUntil(() => app.IsMessageOpen && app.PagesStarted > pages, () => "setup: the message did not load; focus is on " + app.FocusedDescription);
        app.Settle();
        return page;
    }

    private static void LetThePageShow(MouseClickInputTests.AppUnderMouse app, System.Threading.Tasks.TaskCompletionSource page)
    {
        var rendered = app.BodiesRendered;
        app.LetThePageShow(page);
        app.WaitForABody(rendered);
    }

    private static void GoToTheAppointment(MouseClickInputTests.AppUnderMouse app, MessageOpenMode mode)
    {
        app.ReadInTabs([], mode);
        app.PutAnInvitationInTheCalendar(app.Messages[1]);
        app.OpenTheCalendar();
        app.FocusFolder(app.Inbox);
        app.Settle();
        PressCtrlTo(app, '3', "the calendar", () => app.IsCalendarListFocused);
    }

    private static void PressEnterAndCheck(MouseClickInputTests.AppUnderMouse app)
    {
        var rendered = app.BodiesRendered;
        OsInput.PressKey(OsInput.VK_RETURN);
        app.WaitForABody(rendered);
        CheckInTheMessage(app);
    }

    private static void CheckInTheMessage(MouseClickInputTests.AppUnderMouse app)
    {
        Assert.True(app.BodyHasFocus, "focus is not in the message; it is on " + app.FocusedDescription);
        CheckEndReachesThePage(app);
    }
}

using System;
using System.Linq;
using QuickMail.Models;
using Xunit;
using static QuickMail.Tests.MainWindowPaneKeyInputTests;
using static QuickMail.Tests.MessageReturnInputTests;
using AppUnderMouse = QuickMail.Tests.MouseClickInputTests.AppUnderMouse;

namespace QuickMail.Tests;

/// <summary>
/// Coming back to the main window with real keys and clicks (#1555): from another program, another window of
/// QuickMail's, a menu, a dialog, the palette, a closed message window and the notification area. Focus goes back to
/// where the user was, once, and what the user does on the way back wins. Each is proved by what the next key does.
/// </summary>
[Collection("WpfTests")]
public class ComingBackInputTests
{
    private const string TheFolderTree = "the folder tree";

    /// <summary>The panes F6 goes round, from the message. A tab's message covers the list.</summary>
    private static string[] Round(MessageOpenMode mode) =>
        ["Body", "StatusBar", "Toolbar", "Accounts", "Folders", mode == MessageOpenMode.Tab ? "TabStrip" : "List", "Header"];

    // ── Another program ─────────────────────────────────────────────────────

    /// <summary>Focus goes back to the same place, nothing is said, and F6 goes on from there.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.ReadingPane, "StatusBar")]
    [InlineData(MessageOpenMode.ReadingPane, "Toolbar")]
    [InlineData(MessageOpenMode.ReadingPane, "Accounts")]
    [InlineData(MessageOpenMode.ReadingPane, "Folders")]
    [InlineData(MessageOpenMode.ReadingPane, "List")]
    [InlineData(MessageOpenMode.ReadingPane, "Header")]
    [InlineData(MessageOpenMode.ReadingPane, "Body")]
    [InlineData(MessageOpenMode.Tab, "TabStrip")]
    [InlineData(MessageOpenMode.Tab, "Header")]
    [InlineData(MessageOpenMode.Tab, "Body")]
    public void AltTabAndBackGoesBackToThePane(MessageOpenMode mode, string pane) => MouseClickInputTests.Run(app =>
    {
        Read(app, mode);
        var round = Round(mode);
        for (var i = 1; i <= Array.IndexOf(round, pane); i++) app.PressF6To(round[i], () => app.FocusedPane == round[i]);
        using var speech = Listen(app);
        var place = app.FocusedDescription;
        var entries = app.BodyEntries;

        app.LeaveForAnotherProgramAndBack();

        if (pane == "Body")
        {
            CheckBackInTheMessage(app);
            Assert.Equal(entries + 1, app.BodyEntries);
            CheckNothingSaid(speech, "coming back");
            CheckEndReachesThePage(app);
            return;
        }
        Assert.Equal((pane, place), (app.FocusedPane, app.FocusedDescription));
        Assert.Equal(entries, app.BodyEntries);
        // The tab strip says its keys whenever focus comes to it.
        if (pane != "TabStrip") CheckNothingSaid(speech, "coming back");
        var next = round[(Array.IndexOf(round, pane) + 1) % round.Length];
        app.PressF6To(next, () => app.FocusedPane == next);
    });

    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void AltTabAndBackGoesBackToTheSearchBox() => MouseClickInputTests.Run(app =>
    {
        app.SearchFor("mes", inTheCalendar: false);

        app.LeaveForAnotherProgramAndBack();

        Assert.Equal("SearchBox", app.FocusedField);
        MouseClickInputTests.Type("s");
        app.WaitUntil(() => app.SearchTextIn(false) == "mess", () => "typing did not go on in the search box: " + app.SearchTextIn(false));
    });

    /// <summary>The message was closed meanwhile, as when a sync finds it gone.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void WhenTheMessageHasClosedMeanwhileFocusGoesToTheList() => MouseClickInputTests.Run(app =>
    {
        Read(app);

        app.LeaveForAnotherProgramAndBack(app.CloseTheMessage);

        // The Return was for the message, and the list stands in for it.
        app.WaitUntil(() => app.FocusedMessage == app.Messages[1], () => "focus is not on the message's row; it is on " + app.FocusedDescription);
        CheckDownMoves(app);
    });

    /// <summary>WPF gives focus back to the row that had it, and another is selected by now.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void WhenTheSelectionHasMovedMeanwhileFocusGoesToTheSelectedRow() => MouseClickInputTests.Run(app =>
    {
        app.ListInbox();
        app.SelectInTheList(app.Messages[1]);
        app.FocusMessageRow(app.Messages[1]);
        app.Settle();

        app.ComeBackFromAnotherWindowBy(() =>
        {
            app.SelectInTheList(app.Messages[3]);
            app.ActivateTheMainWindow();
        });

        app.WaitUntil(() => app.FocusedMessage == app.Messages[3], () => "focus is not on the selected row; it is on " + app.FocusedDescription);
        CheckDownMoves(app);
    });

    // ── A click that brings the window back ─────────────────────────────────

    [StaFact(Skip = InputTests.MouseSkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ComingBackByAClickOnARowLeavesFocusOnTheRow() => MouseClickInputTests.Run(app =>
    {
        Read(app);
        var entries = app.BodyEntries;

        // With Ctrl, which selects the row and does not open its message.
        app.ComeBackFromAnotherWindowBy(() => app.ClickMessageRow(app.Messages[3], withControl: true));

        Assert.True(app.FocusedMessage == app.Messages[3], "the click's row lost focus to " + app.FocusedDescription);
        Assert.Equal(entries, app.BodyEntries);
        CheckDownMoves(app);
    });

    [StaFact(Skip = InputTests.MouseSkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ComingBackByAClickThatOpensAMessageGoesIntoItOnce() => MouseClickInputTests.Run(app =>
    {
        Read(app);
        var entries = app.BodyEntries;
        var before = app.OpenDetail;

        app.ComeBackFromAnotherWindowBy(() => app.OpenMessageWithItsBody(app.Messages[3]));

        Assert.NotSame(before, app.OpenDetail);
        Assert.True(app.BodyHasFocus, "focus is not in the message; it is on " + app.FocusedDescription);
        Assert.Equal(entries + 1, app.BodyEntries);
        CheckEndReachesThePage(app);
    });

    /// <summary>The click puts focus where it lands in the page. Going back to where the user was would undo that.</summary>
    [StaTheory(Skip = InputTests.MouseSkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("Body")]
    [InlineData("List")]
    public void ComingBackByAClickInTheMessageStaysWhereItLanded(string from) => MouseClickInputTests.Run(app =>
    {
        Read(app);
        if (from == "List") PressCtrlTo(app, '3', "the list", () => app.FocusedMessage is not null);
        var entries = app.BodyEntries;

        app.ComeBackFromAnotherWindowBy(app.ClickInTheMessageBody);

        Assert.True(app.BodyHasFocus, "focus is not in the message; it is on " + app.FocusedDescription);
        Assert.Equal(entries, app.BodyEntries);
        CheckEndReachesThePage(app);
    });

    /// <summary>The title bar says nothing about where in the window the user wants to be.</summary>
    [StaFact(Skip = InputTests.MouseSkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ComingBackByAClickOnTheTitleBarGoesBackToTheMessage() => MouseClickInputTests.Run(app =>
    {
        Read(app);
        var entries = app.BodyEntries;

        app.ComeBackFromAnotherWindowBy(app.ClickTheTitleBar);

        CheckBackInTheMessage(app);
        Assert.Equal(entries + 1, app.BodyEntries);
        CheckEndReachesThePage(app);
    });

    /// <summary>A folder that opens takes focus to its list. Coming back by the click changes nothing about that.</summary>
    [StaTheory(Skip = InputTests.MouseSkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(true)]
    [InlineData(false)]
    public void AClickOnAFolderEndsInItsListWhetherOrNotItBringsTheWindowBack(bool comesBack) => MouseClickInputTests.Run(app =>
    {
        Read(app);
        var entries = app.BodyEntries;

        if (comesBack) app.ComeBackFromAnotherWindowBy(() => app.ClickFolderLabel(app.Subfolder));
        else app.ClickFolderLabel(app.Subfolder);

        app.WaitUntil(() => app.SelectedFolderIs(app.Subfolder), "the click did not open the folder");
        app.WaitUntil(() => app.FocusedPane == "List", () => "focus is in " + app.FocusedPane + ", on " + app.FocusedDescription);
        app.Settle();
        Assert.Equal("List", app.FocusedPane);
        Assert.Equal(entries, app.BodyEntries);
    });

    /// <summary>The arrow opens and closes the folder's branch, and nothing after the click moves focus.</summary>
    [StaTheory(Skip = InputTests.MouseSkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(true)]
    [InlineData(false)]
    public void AClickOnAFoldersArrowLeavesFocusTheSameWhetherOrNotItBringsTheWindowBack(bool comesBack) => MouseClickInputTests.Run(app =>
    {
        Read(app);
        var entries = app.BodyEntries;

        if (comesBack) app.ComeBackFromAnotherWindowBy(() => app.ClickFolderChevron(app.Inbox));
        else app.ClickFolderChevron(app.Inbox);

        app.WaitUntil(() => app.IsCollapsed(app.Inbox), "the click did not close the branch");
        app.Settle();
        Assert.True(app.IsIn(TheFolderTree), "focus is not in the folder tree; it is on " + app.FocusedDescription);
        Assert.Equal(entries, app.BodyEntries);
    });

    [StaFact(Skip = InputTests.MouseSkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ComingBackByAClickOnNothingLeavesFocusSomewhere() => MouseClickInputTests.Run(app =>
    {
        Read(app);

        app.ComeBackFromAnotherWindowBy(app.ClickBelowTheFolderRows);

        Assert.True(app.FocusedPane == "Body", "focus is in " + app.FocusedPane + ", on " + app.FocusedDescription);
        CheckEndReachesThePage(app);
    });

    // ── Another window of QuickMail's during a load ─────────────────────────

    /// <summary>Going to one is not leaving QuickMail. The message does not take the user out of it, and is there after it.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.ReadingPane, true)]
    [InlineData(MessageOpenMode.ReadingPane, false)]
    [InlineData(MessageOpenMode.Tab, true)]
    [InlineData(MessageOpenMode.Tab, false)]
    public void AnotherWindowDuringTheLoadIsFollowedByTheMessage(MessageOpenMode mode, bool closesFirst) => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], mode);
        var loading = StartASlowOpen(app, app.Messages[1]);
        var entries = app.BodyEntries;
        app.TypeInAnotherWindow();
        var rendered = app.BodiesRendered;

        if (closesFirst)
        {
            app.CloseTheOtherWindow();
            app.Settle();
            app.LetGo(loading);
            app.WaitForABody(rendered);
        }
        else
        {
            app.LetGo(loading);
            app.WaitForABody(rendered);
            Assert.True(app.IsOtherWindowsTextFocused, "the message took focus from the other window.");
            Assert.Equal(entries, app.BodyEntries);
            app.CloseTheOtherWindow();
        }

        app.WaitUntil(() => app.IsMainWindowActive && app.BodyHasFocus && app.BodyEntries > entries,
                      () => "focus did not go to the message; it is on " + app.FocusedDescription);
        app.Settle();
        Assert.Equal(entries + 1, app.BodyEntries);
        CheckEndReachesThePage(app);
    });

    // ── Menus ───────────────────────────────────────────────────────────────

    /// <summary>The menu closes first, so what is counted is the return once the window it opened has closed.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData('M', "mail.createRuleFromMessage")]
    [InlineData('T', "mail.watchManager")]
    [InlineData('V', "view.rowFields")]
    public void AWindowOpenedFromAMenuGoesBackToTheMessageOnce(char menu, string command) => MouseClickInputTests.Run(app =>
    {
        Read(app);
        OsInput.ParkPointer();
        OsInput.PressAltKey(menu);
        app.WaitUntil(() => app.IsAMenuOpen, () => $"Alt+{menu} opened no menu; focus is on " + app.FocusedDescription);
        app.Settle();
        app.ChooseOpenMenuItem(command);
        app.WaitUntil(() => !app.IsMainWindowActive, command + " opened no window");
        app.Settle();
        using var speech = Listen(app);
        app.InThePage("window.seen=[];");
        var entries = app.BodyEntries;

        EscapeToTheMainWindow(app);

        CheckBackInTheMessage(app);
        Assert.Equal(entries + 1, app.BodyEntries);
        CheckNothingSaid(speech, "coming back");
        CheckEndReachesThePage(app);
    }, withManagers: true);

    /// <summary>Focus waits on the Date field while a dialog is over the message, and the page is entered once after it.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ADialogOverTheMessageGoesBackToItOnce() => MouseClickInputTests.Run(app =>
    {
        Read(app);
        var entries = app.BodyEntries;
        app.OpenADialogOverTheWindow();
        app.InThePage("window.seen=[];");

        EscapeToTheMainWindow(app);

        CheckBackInTheMessage(app);
        Assert.Equal(entries + 1, app.BodyEntries);
        CheckEndReachesThePage(app);
    });

    [StaTheory(Skip = InputTests.MouseSkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("the message")]
    [InlineData("nothing")]
    public void AClickThatClosesAMenuNeverLeavesFocusNowhere(string on) => MouseClickInputTests.Run(app =>
    {
        Read(app);
        OpenAMenu(app, "Alt+M");
        var entries = app.BodyEntries;

        if (on == "the message") app.ClickInTheMessageBody();
        else app.ClickBelowTheFolderRows();

        app.WaitUntil(() => !app.IsAMenuReportedOpen, () => "the menu was not reported closed; focus is on " + app.FocusedDescription);
        app.WaitUntil(() => app.FocusedPane == "Body", () => "focus is in " + app.FocusedPane + ", on " + app.FocusedDescription);
        app.Settle();
        Assert.True(app.BodyEntries <= entries + 1, $"the message was entered {app.BodyEntries - entries} times.");
        CheckEndReachesThePage(app);
    });

    // ── The palette ─────────────────────────────────────────────────────────

    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(false)]
    [InlineData(true)]
    public void EscapeInThePaletteGoesBackToTheMessageOnce(bool fromAMenu) => MouseClickInputTests.Run(app =>
    {
        Read(app);
        using var speech = Listen(app);
        OpenThePalette(app, fromAMenu);
        app.InThePage("window.seen=[];");
        var entries = app.BodyEntries;

        EscapeToTheMainWindow(app);

        CheckBackInTheMessage(app);
        Assert.Equal(entries + 1, app.BodyEntries);
        CheckNothingSaid(speech, "leaving the palette");
        CheckEndReachesThePage(app);
    });

    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(false)]
    [InlineData(true)]
    public void APaletteCommandThatMovesFocusWins(bool fromAMenu) => MouseClickInputTests.Run(app =>
    {
        Read(app);
        OpenThePalette(app, fromAMenu);
        var entries = app.BodyEntries;

        MouseClickInputTests.Type(app.TitleOf("view.focusFolders"));
        app.Settle();
        OsInput.PressKey(OsInput.VK_RETURN);

        app.WaitUntil(() => app.IsMainWindowActive && app.IsIn(TheFolderTree), () => "the command went to " + app.FocusedDescription);
        app.Settle();
        Assert.True(app.IsIn(TheFolderTree), "focus left the folder tree for " + app.FocusedDescription);
        Assert.Equal(entries, app.BodyEntries);
        app.PressF6To("the message list", () => app.FocusedMessage is not null);
        CheckDownMoves(app);
    });

    /// <summary>The palette is still being left when the window opens, so its return waits for that one too.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void AWindowOpenedFromThePaletteGoesBackToTheMessageOnce() => MouseClickInputTests.Run(app =>
    {
        Read(app);
        MouseClickInputTests.ChooseFromThePalette(app, "mail.createRuleFromMessage");
        app.WaitUntil(() => !app.HasOwnedWindow && !app.IsMainWindowActive, "the command opened no window");
        app.Settle();
        app.InThePage("window.seen=[];");
        var entries = app.BodyEntries;

        EscapeToTheMainWindow(app);

        CheckBackInTheMessage(app);
        Assert.Equal(entries + 1, app.BodyEntries);
        CheckEndReachesThePage(app);
    }, withManagers: true);

    // ── A message window ────────────────────────────────────────────────────

    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ClosingAMessageWindowGoesBackToTheRowItWasOpenedFrom() => MouseClickInputTests.Run(app =>
    {
        OpenAMessageWindow(app);
        using var speech = Listen(app);

        OsInput.PressKey(OsInput.VK_ESCAPE);

        app.WaitUntil(() => app.IsMainWindowActive && app.FocusedMessage == app.Messages[1],
                      () => "focus is not on the row; it is on " + app.FocusedDescription);
        app.Settle();
        Assert.Equal(app.Messages[1], app.FocusedMessage);
        CheckNothingSaid(speech, "closing the window");
        CheckDownMoves(app);
    });

    /// <summary>The user has gone back to the main window, and the message window closes behind it.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void AMessageWindowThatClosesBehindTheMainOneTakesNoFocus() => MouseClickInputTests.Run(app =>
    {
        OpenAMessageWindow(app);
        app.ActivateTheMainWindow();
        app.WaitUntil(() => app.IsMainWindowActive, "setup: the main window did not get activation back");
        app.Settle();
        PressCtrlTo(app, '2', TheFolderTree, () => app.IsIn(TheFolderTree));

        app.CloseTheMessageWindows();
        app.Settle();

        Assert.True(app.IsIn(TheFolderTree), "focus left the folder tree for " + app.FocusedDescription);
    });

    // ── The notification area ───────────────────────────────────────────────

    /// <summary>The same return as for Alt+Tab.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("Body")]
    [InlineData("List")]
    public void RestoringFromTheNotificationAreaGoesBackToWhereTheUserWas(string pane) => MouseClickInputTests.Run(app =>
    {
        Read(app);
        if (pane == "List") PressCtrlTo(app, '3', "the list", () => app.FocusedMessage is not null);
        var entries = app.BodyEntries;

        app.HideInTheNotificationAreaAndRestore();

        if (pane == "List")
        {
            app.WaitUntil(() => app.FocusedMessage == app.Messages[1], () => "focus is not on the row; it is on " + app.FocusedDescription);
            Assert.Equal(entries, app.BodyEntries);
            CheckDownMoves(app);
            return;
        }
        CheckBackInTheMessage(app);
        Assert.Equal(entries + 1, app.BodyEntries);
        CheckEndReachesThePage(app);
    });

    // ── Steps shared by the tests ───────────────────────────────────────────

    /// <summary>Opens the second message, with focus in its text, and starts noting what takes focus in the page.</summary>
    private static void Read(AppUnderMouse app, MessageOpenMode mode = MessageOpenMode.ReadingPane)
    {
        OpenOne(app, mode);
        app.InThePage(Prepare);
        app.WaitUntil(() => app.BodyHasFocus, () => "setup: focus is not in the message; it is on " + app.FocusedDescription);
        app.Settle();
    }

    private static void EscapeToTheMainWindow(AppUnderMouse app)
    {
        // The rules window has its editor over it. Escape in the main window would close the message.
        for (var i = 0; i < 4 && !app.IsMainWindowActive; i++)
        {
            OsInput.PressKey(OsInput.VK_ESCAPE);
            app.Settle();
        }
        app.WaitUntil(() => app.IsMainWindowActive, "Escape did not go back to the main window");
    }

    private static void OpenThePalette(AppUnderMouse app, bool fromAMenu)
    {
        if (fromAMenu)
        {
            OsInput.ParkPointer();
            OsInput.PressAltKey(OsInput.VK_T);
            app.WaitUntil(() => app.IsAMenuOpen, () => "setup: Alt+T opened no menu; focus is on " + app.FocusedDescription);
            app.Settle();
            OsInput.PressKey(OsInput.VK_P);
        }
        else OsInput.PressKeyWith(OsInput.VK_P, ctrl: true, shift: true);
        app.WaitUntil(() => app.HasOwnedWindow, () => "the command palette did not open; focus is on " + app.FocusedDescription);
        app.Settle();
    }

    private static void OpenAMessageWindow(AppUnderMouse app)
    {
        app.ReadInTabs([], MessageOpenMode.Window);
        app.SelectInTheList(app.Messages[1]);
        app.FocusMessageRow(app.Messages[1]);
        app.Settle();
        OsInput.PressKey(OsInput.VK_RETURN);
        app.WaitUntil(() => app.IsAMessageWindowsBodyOpen, () => "setup: Enter did not open a message window; focus is on " + app.FocusedDescription, seconds: 20);
        app.Settle();
    }
}

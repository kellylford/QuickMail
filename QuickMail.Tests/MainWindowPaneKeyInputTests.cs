using System;
using System.Linq;
using QuickMail.Models;
using QuickMail.Views;
using Xunit;
using AppUnderMouse = QuickMail.Tests.MouseClickInputTests.AppUnderMouse;

namespace QuickMail.Tests;

/// <summary>
/// The main window's F6, Shift+F6 and Ctrl+number keys, and Escape, with real keys (#1555, rules 7 to 10). Each arrival
/// is proved by what the next key does there as well as by where focus is.
/// </summary>
[Collection("WpfTests")]
public class MainWindowPaneKeyInputTests
{
    private const string TheFolderTree = "the folder tree";
    private const string TheTabStrip = "the tab strip";
    private const string TheStripsHint = "Hint: Ctrl+Tab for next tab, Ctrl+Shift+Tab for previous, Ctrl+W to close.";

    // ── F6 ──────────────────────────────────────────────────────────────────

    /// <summary>All the way round and all the way back, from the message. Each F6 goes on from where the last one arrived.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.ReadingPane)]
    [InlineData(MessageOpenMode.Tab)]
    public void F6GoesAllTheWayRoundAndShiftF6AllTheWayBack(MessageOpenMode mode) => MouseClickInputTests.Run(app =>
    {
        OpenOne(app, mode);
        using var speech = Listen(app);

        (string Name, Func<bool> Arrived)[] stops =
        [
            ("the status bar", () => app.IsStatusBarFocused),
            ("the toolbar", () => app.IsToolbarFocused),
            ("the accounts", () => app.FocusedAccount is not null),
            ("the folder tree", () => app.IsIn(TheFolderTree)),
            mode == MessageOpenMode.Tab
                ? ("the tab strip", () => app.IsIn(TheTabStrip))
                : ("the message list", () => app.FocusedMessage == app.Messages[1]),
            ("the header fields", () => app.FocusedField == "SubjectField"),
        ];

        GoRound(back: false);
        GoRound(back: true);

        void GoRound(bool back)
        {
            foreach (var stop in back ? stops.Reverse() : stops)
            {
                app.PressF6To(stop.Name, stop.Arrived, back);
                if (stop.Name == TheTabStrip) Assert.Equal(TheStripsHint, Assert.Single(speech.TakeOnceQuiet()).ToString());
                else CheckNothingSaid(speech, (back ? "Shift+F6 to " : "F6 to ") + stop.Name);
            }
            app.PressF6To("the message", () => app.BodyHasFocus && !app.IsOpeningMessageBody, back);
            CheckNothingSaid(speech, (back ? "Shift+F6" : "F6") + " to the message");
            CheckEndReachesThePage(app);
        }
    });

    /// <summary>The header fields and the attachments are one stop, whichever of them has focus.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("Date")]
    [InlineData("an attachment")]
    public void F6FromAFieldOfTheMessageGoesOnToTheTextAndBackToTheList(string from) => MouseClickInputTests.Run(app =>
    {
        app.AttachAFileToEveryMessage();
        OpenOne(app, MessageOpenMode.ReadingPane);
        using var speech = Listen(app);

        GoToTheField();
        app.PressF6To("the message", () => app.BodyHasFocus && !app.IsOpeningMessageBody);
        CheckEndReachesThePage(app);
        CheckNothingSaid(speech, "F6 from " + from);

        GoToTheField();
        app.PressF6To("the message list", () => app.FocusedMessage == app.Messages[1], back: true);
        CheckNothingSaid(speech, "Shift+F6 from " + from);
        CheckDownMoves(app);

        void GoToTheField()
        {
            if (from == "Date") app.FocusField("DateField");
            else app.FocusTheAttachment();
            app.Settle();
            speech.TakeOnceQuiet();
        }
    });

    /// <summary>The Clear search button belongs to the search bar, so F6 goes on to the list and not back to the box.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void F6FromClearSearchGoesOnFromTheSearchBar() => MouseClickInputTests.Run(app =>
    {
        app.SearchFor("message", inTheCalendar: false);
        using var speech = Listen(app);

        GoToClearSearch(app);
        app.PressF6To("the message list", () => app.FocusedMessage is not null);
        CheckNothingSaid(speech, "F6 from Clear search");
        CheckDownMoves(app);

        app.PressF6To("the search box", () => app.FocusedField == "SearchBox", back: true);
        CheckNothingSaid(speech, "Shift+F6 to the search box");
        GoToClearSearch(app);
        app.PressF6To("the folder tree", () => app.IsIn(TheFolderTree), back: true);
        CheckNothingSaid(speech, "Shift+F6 from Clear search");
        app.PressF6To("the search box", () => app.FocusedField == "SearchBox");
        CheckNothingSaid(speech, "F6 to the search box");
        Assert.Equal("message", app.SearchTextIn(theCalendar: false));

        OsInput.PressKey(OsInput.VK_DOWN);
        app.WaitUntil(() => app.FocusedMessage is not null, () => "Down from the search box went to " + app.FocusedDescription);
        CheckNothingSaid(speech, "Down from the search box");
    });

    /// <summary>F6 stopped at a toolbar that could not take focus, and never went past it.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void F6PassesAToolbarWithNoButtonThatCanTakeFocus() => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], MessageOpenMode.ReadingPane);
        app.FocusMessageRow(app.Messages[1]);
        app.Settle();
        app.TurnOffEveryToolbarButton();

        app.PressF6To("the status bar", () => app.IsStatusBarFocused);
        app.PressF6To("the accounts", () => app.FocusedAccount is not null);
        app.PressF6To("the status bar", () => app.IsStatusBarFocused, back: true);
    });

    // ── Tab into the message ────────────────────────────────────────────────

    /// <summary>
    /// Tab from the last field before the message: the page reports its focus, which a screen reader needs to read from
    /// there (#1571). It used to have focus and report nothing.
    /// </summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.ReadingPane, false)]
    [InlineData(MessageOpenMode.ReadingPane, true)]
    [InlineData(MessageOpenMode.Tab, false)]
    [InlineData(MessageOpenMode.Tab, true)]
    public void TabFromTheLastFieldGoesIntoTheMessage(MessageOpenMode mode, bool fromAttachments) => MouseClickInputTests.Run(app =>
    {
        if (fromAttachments) app.AttachAFileToEveryMessage();
        OpenOne(app, mode);
        app.InThePage(MessageReturnInputTests.Prepare);
        using var speech = Listen(app);

        TabIntoTheMessage(app, fromAttachments);

        MessageReturnInputTests.CheckBackInTheMessage(app);
        CheckNothingSaid(speech, "Tab into the message");
        CheckEndReachesThePage(app);
        // Tab goes on to the first link, and Shift+Tab from there back out to the field.
        OsInput.PressKey(OsInput.VK_TAB);
        app.WaitUntil(() => app.InThePage("document.activeElement.textContent") == "\"One\"",
                      () => "Tab in the message went to " + app.InThePage("document.activeElement.tagName"));
        OsInput.PressKey(OsInput.VK_TAB, shift: true);
        app.WaitUntil(() => app.FocusedPane == "Header", () => "Shift+Tab went to " + app.FocusedDescription);
    });

    /// <summary>The control that takes the place of one whose browser stopped does the same.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void AfterACrashTabStillGoesIntoTheMessage() => MouseClickInputTests.Run(app =>
    {
        OpenOne(app, MessageOpenMode.ReadingPane);
        app.CrashTheBrowser();
        var rendered = app.BodiesRendered;
        OsInput.PressCtrlKey('4');
        app.WaitForABody(rendered);
        app.WaitUntil(() => app.BodyHasFocus && !app.IsOpeningMessageBody, () => "setup: Ctrl+4 went to " + app.FocusedDescription);
        app.InThePage(MessageReturnInputTests.Prepare);

        TabIntoTheMessage(app, fromAttachments: false);

        MessageReturnInputTests.CheckBackInTheMessage(app);
        CheckEndReachesThePage(app);
    });

    /// <summary>
    /// The next message is on its way. Tab is not swallowed: it goes on into the page, and the message is gone into when it
    /// comes.
    /// </summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void TabWhileAMessageLoadsGoesOnIntoIt() => MouseClickInputTests.Run(app =>
    {
        OpenOne(app, MessageOpenMode.ReadingPane);
        PressCtrlTo(app, '3', "the message list", () => app.FocusedMessage is not null);
        var page = app.HoldThePage();
        CheckDownMoves(app);
        var message = app.FocusedMessage;
        OsInput.PressKey(OsInput.VK_RETURN);
        app.WaitUntil(() => app.IsMessageOpen && app.OpenMessage == message, "setup: the next message did not load");
        app.Settle();
        app.FocusField("DateField");
        app.Settle();
        var rendered = app.BodiesRendered;

        OsInput.PressKey(OsInput.VK_TAB);
        app.WaitUntil(() => app.FocusedPane == "Body", () => "Tab went to " + app.FocusedDescription);
        app.LetThePageShow(page);
        app.WaitForABody(rendered);

        app.WaitUntil(() => app.BodyHasFocus && !app.IsOpeningMessageBody, () => "focus is on " + app.FocusedDescription);
        CheckEndReachesThePage(app);
    });

    /// <summary>A link that had focus has it again, and Tab goes on from there.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void TabBackIntoTheMessageKeepsTheLinkThatHadFocus() => MouseClickInputTests.Run(app =>
    {
        OpenOne(app, MessageOpenMode.ReadingPane);
        app.InThePage(MessageReturnInputTests.Prepare + "document.querySelector('a').focus();");

        TabIntoTheMessage(app, fromAttachments: false);

        app.Settle();
        Assert.Equal("\"One\"", app.InThePage("document.activeElement.textContent"));
        OsInput.PressKey(OsInput.VK_TAB);
        app.WaitUntil(() => app.InThePage("document.activeElement.textContent") == "\"Two\"",
                      () => "Tab went to " + app.InThePage("document.activeElement.textContent"));
    });

    /// <summary>With no text to go to, as in a message that is one picture, the page still reports its focus.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void TabIntoAMessageWithNoTextIsReported() => MouseClickInputTests.Run(app =>
    {
        OpenOne(app, MessageOpenMode.ReadingPane);
        app.InThePage(MessageReturnInputTests.Prepare + "document.body.innerHTML=\"<img alt='Map' width='20' height='20'>\";document.body.focus();");

        TabIntoTheMessage(app, fromAttachments: false);

        app.WaitUntil(() => app.InThePage("seen.length>0&&document.activeElement===document.body") == "true",
                      () => "the page reported " + app.InThePage("seen.join()"));
        CheckEndReachesThePage(app);
    });

    private static void TabIntoTheMessage(AppUnderMouse app, bool fromAttachments)
    {
        OsInput.PressKey(OsInput.VK_TAB, shift: true);   // out of the page as a user goes
        app.WaitUntil(() => app.FocusedPane == "Header", () => "setup: Shift+Tab went to " + app.FocusedDescription);
        app.Settle();
        Assert.Equal(fromAttachments, app.FocusedAttachment is not null);
        app.InThePage("window.seen=[];");

        OsInput.PressKey(OsInput.VK_TAB);
        app.WaitUntil(() => app.BodyHasFocus && !app.IsOpeningMessageBody, () => "Tab went to " + app.FocusedDescription);
    }

    /// <summary>
    /// Ctrl+4 in the message keeps the user's place, and the page reports its focus again. A link that has focus keeps it.
    /// </summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(false)]
    [InlineData(true)]
    public void CtrlFourInTheMessageStaysAtThePlaceThere(bool onALink) => MouseClickInputTests.Run(app =>
    {
        OpenOne(app, MessageOpenMode.ReadingPane);
        app.InThePage(MessageReturnInputTests.Prepare);
        if (onALink) app.InThePage("document.querySelectorAll('a')[1].focus();");
        app.InThePage("window.seen=[];");
        using var speech = Listen(app);

        OsInput.PressCtrlKey('4');

        if (onALink)
        {
            app.Settle();
            Assert.Equal("\"Two\"", app.InThePage("document.activeElement.textContent"));
        }
        else MessageReturnInputTests.CheckBackInTheMessage(app);
        CheckNothingSaid(speech, "Ctrl+4 in the message");
        CheckEndReachesThePage(app);
    });

    // ── The number keys ─────────────────────────────────────────────────────

    /// <summary>
    /// The same pane with the tab strip showing as without it. The keys used to choose tabs then. Ctrl+5 to Ctrl+8 do
    /// nothing now.
    /// </summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.ReadingPane)]
    [InlineData(MessageOpenMode.Tab)]
    public void WithTabsOpenTheNumberKeysStillGoToThePanes(MessageOpenMode mode) => MouseClickInputTests.Run(app =>
    {
        app.OpenInTabs(mode, app.Messages[1], app.Messages[2]);
        Assert.True(app.IsTabStripShown, "setup: the tab strip is not showing.");
        var tabs = app.Tabs;
        var rendered = app.BodiesRendered;
        using var speech = Listen(app);

        PressCtrlTo(app, '1', "the accounts", () => app.FocusedAccount is not null);
        CheckNothingSaid(speech, "Ctrl+1");
        foreach (var key in "5678")
        {
            OsInput.PressCtrlKey(key);
            app.Settle();
            Assert.True(app.FocusedAccount is not null, $"Ctrl+{key} moved focus to " + app.FocusedDescription);
            CheckNothingSaid(speech, "Ctrl+" + key);
        }

        PressCtrlTo(app, '2', "the folder tree", () => app.IsIn(TheFolderTree));
        CheckNothingSaid(speech, "Ctrl+2");
        PressCtrlTo(app, '9', "the status bar", () => app.IsStatusBarFocused);
        CheckNothingSaid(speech, "Ctrl+9");
        PressCtrlTo(app, '4', "the message", () => app.BodyHasFocus && !app.IsOpeningMessageBody);
        CheckEndReachesThePage(app);
        CheckNothingSaid(speech, "Ctrl+4");
        Assert.Equal(tabs, app.Tabs);
        Assert.Equal(rendered, app.BodiesRendered);   // the same message, not opened again

        // From the message, where a tab that fills the window covers the list.
        PressCtrlTo(app, '3', "the message list", () => app.FocusedMessage is not null);
        CheckNothingSaid(speech, "Ctrl+3");
        CheckDownMoves(app);
        Assert.True(app.HasTabOf(app.Messages[1]) && app.HasTabOf(app.Messages[2]), "Ctrl+3 closed a tab: " + app.Tabs);
        Assert.Equal(mode == MessageOpenMode.ReadingPane, app.IsMessageOpen);
    });

    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void InTheCalendarTheNumberKeysAndF6GoToThePanes() => MouseClickInputTests.Run(app =>
    {
        app.OpenTheCalendar();
        app.FocusFolder(app.Inbox);
        app.Settle();
        using var speech = Listen(app);

        PressCtrlTo(app, '3', "the calendar", () => app.IsCalendarListFocused);
        CheckNothingSaid(speech, "Ctrl+3");
        PressCtrlTo(app, '1', "the accounts", () => app.FocusedAccount is not null);
        CheckNothingSaid(speech, "Ctrl+1");
        PressCtrlTo(app, '3', "the calendar", () => app.IsCalendarListFocused);
        PressCtrlTo(app, '2', "the folder tree", () => app.IsIn(TheFolderTree));
        CheckNothingSaid(speech, "Ctrl+2");
        app.PressF6To("the calendar", () => app.IsCalendarListFocused);
        app.PressF6To("the status bar", () => app.IsStatusBarFocused);
        app.PressF6To("the calendar", () => app.IsCalendarListFocused, back: true);
        PressCtrlTo(app, '9', "the status bar", () => app.IsStatusBarFocused);
        CheckNothingSaid(speech, "F6, Shift+F6 and Ctrl+9");
        PressCtrlTo(app, '3', "the calendar", () => app.IsCalendarListFocused);

        OsInput.PressCtrlKey('4');
        app.Settle();
        Assert.Equal("Result: No message is open.", Assert.Single(speech.TakeOnceQuiet()).ToString());
        Assert.True(app.IsCalendarListFocused, "Ctrl+4 moved focus to " + app.FocusedDescription);
    }, withCalendar: true);

    /// <summary>With no message open Ctrl+4 says so, once, as a Result, and leaves focus alone.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(true)]
    [InlineData(false)]
    public void WithNoMessageOpenCtrlFourSaysSo(bool resultsAreSpoken) => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], MessageOpenMode.ReadingPane);
        app.FocusMessageRow(app.Messages[1]);
        using var speech = Listen(app);
        try
        {
            AccessibilityHelper.Configure(new ConfigModel { AnnounceResults = resultsAreSpoken });

            OsInput.PressCtrlKey('4');
            app.Settle();

            var said = speech.TakeOnceQuiet();
            if (resultsAreSpoken) Assert.Equal("Result: No message is open.", Assert.Single(said).ToString());
            else Assert.Empty(said);
        }
        finally
        {
            AccessibilityHelper.Configure(new ConfigModel());
        }
        Assert.Equal(app.Messages[1], app.FocusedMessage);
        CheckDownMoves(app);
    });

    /// <summary>The user keeps their place: a link with focus still has it.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void InsideTheMessageCtrlFourDoesNothing() => MouseClickInputTests.Run(app =>
    {
        OpenOne(app, MessageOpenMode.ReadingPane);
        PutFocusOnALink(app);
        using var speech = Listen(app);

        OsInput.PressCtrlKey('4');
        app.Settle();

        CheckNothingSaid(speech, "Ctrl+4 in the message");
        Assert.True(app.BodyHasFocus, "focus left the message for " + app.FocusedDescription);
        Assert.Equal("\"A\"", app.InThePage("document.activeElement.tagName"));
    });

    /// <summary>The list itself has focus while it has no rows, so the key is not lost and F6 goes on from there.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void CtrlThreeWhileTheListHasNoRowsGoesToTheListAndF6GoesOn() => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], MessageOpenMode.ReadingPane);
        PressCtrlTo(app, '2', "the folder tree", () => app.IsIn(TheFolderTree));
        app.StopMakingRows();

        PressCtrlTo(app, '3', "the message list", () => app.IsMessageListItselfFocused);

        app.PressF6To("the status bar", () => app.IsStatusBarFocused);
        app.MakeRowsAgain();
        app.Settle();
        Assert.True(app.IsStatusBarFocused, "the rows took focus from the status bar; it is on " + app.FocusedDescription);
    });

    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void CtrlThreeWhileTheListHasNoRowsEndsOnTheRowWhenItIsMade() => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], MessageOpenMode.ReadingPane);
        PressCtrlTo(app, '2', "the folder tree", () => app.IsIn(TheFolderTree));
        app.StopMakingRows();

        OsInput.PressCtrlKey('3');
        app.WaitUntil(() => app.IsMessageListItselfFocused, () => "Ctrl+3 did not go to the list; focus is on " + app.FocusedDescription);
        app.MakeRowsAgain();

        app.WaitUntil(() => app.FocusedMessage is not null, () => "the row did not take focus; it is on " + app.FocusedDescription);
        app.Settle();
        CheckDownMoves(app);
    });

    /// <summary>A click in the page counts as the user moving on, though Windows gives it to the page alone.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void AClickInTheMessageWhileTheListHasNoRowsKeepsFocusThere() => MouseClickInputTests.Run(app =>
    {
        OpenOne(app, MessageOpenMode.ReadingPane);
        PressCtrlTo(app, '2', "the folder tree", () => app.IsIn(TheFolderTree));
        app.StopMakingRows();
        OsInput.PressCtrlKey('3');

        app.ClickInTheMessageBody();
        app.MakeRowsAgain();
        app.Settle();

        Assert.True(app.BodyHasFocus, "the rows took focus from the message; it is on " + app.FocusedDescription);
        CheckEndReachesThePage(app);
    });

    /// <summary>The page has the key, so the user is in the message, whatever WPF names.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("escape")]
    [InlineData("f6")]
    [InlineData("shift-f6")]
    public void AKeyRelayedFromThePageCountsAsPressedInTheMessage(string key) => MouseClickInputTests.Run(app =>
    {
        OpenOne(app, MessageOpenMode.ReadingPane);

        app.RelayFromThePage(key);

        app.WaitUntil(() => key switch
        {
            "escape" => !app.IsMessageOpen && app.FocusedMessage == app.Messages[1],
            "f6" => app.IsStatusBarFocused,
            _ => app.FocusedField == "SubjectField",
        }, () => key + " from the page went to " + app.FocusedDescription + (app.IsMessageOpen ? ", with the message open" : ""));
    });

    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void AfterAnotherWindowF6GoesOnFromTheMessage() => MouseClickInputTests.Run(app =>
    {
        OpenOne(app, MessageOpenMode.ReadingPane);

        app.SwitchToAnotherWindowAndBack();
        app.PressF6To("the status bar", () => app.IsStatusBarFocused);

        app.SwitchToAnotherWindowAndBack();
        app.PressF6To("the message", () => app.BodyHasFocus && !app.IsOpeningMessageBody, back: true);
        CheckEndReachesThePage(app);
    });

    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(ViewMode.Conversations)]
    [InlineData(ViewMode.From)]
    [InlineData(ViewMode.To)]
    public void InAGroupedViewCtrlThreeAndF6GoToItsRows(ViewMode view) => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], MessageOpenMode.ReadingPane);
        app.ShowGroups(view);
        PressCtrlTo(app, '2', "the folder tree", () => app.IsIn(TheFolderTree));

        PressCtrlTo(app, '3', "the grouped view", () => app.IsAGroupFocused(view));
        app.PressF6To("the status bar", () => app.IsStatusBarFocused);
        app.PressF6To("the grouped view", () => app.IsAGroupFocused(view), back: true);
        app.PressF6To("the folder tree", () => app.IsIn(TheFolderTree), back: true);
        app.PressF6To("the grouped view", () => app.IsAGroupFocused(view));
        OsInput.PressKey(OsInput.VK_DOWN);
        app.Settle();
        Assert.True(app.IsAGroupFocused(view), "Down went to " + app.FocusedDescription);
    });

    /// <summary>With messages in windows of their own, the main window has no message to go to.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void InWindowModeTheKeysGoToTheMainWindowsPanes() => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], MessageOpenMode.Window);
        app.FocusMessageRow(app.Messages[1]);
        app.SelectInTheList(app.Messages[1]);   // Ctrl+3 goes to the selected row
        app.Settle();
        using var speech = Listen(app);

        app.PressF6To("the status bar", () => app.IsStatusBarFocused);
        app.PressF6To("the toolbar", () => app.IsToolbarFocused);
        PressCtrlTo(app, '1', "the accounts", () => app.FocusedAccount is not null);
        PressCtrlTo(app, '3', "the message list", () => app.FocusedMessage == app.Messages[1]);
        CheckNothingSaid(speech, "F6, Ctrl+1 and Ctrl+3");
        OsInput.PressCtrlKey('4');
        app.Settle();
        Assert.Equal("Result: No message is open.", Assert.Single(speech.TakeOnceQuiet()).ToString());
        OsInput.PressKey(OsInput.VK_ESCAPE);
        app.Settle();
        Assert.Equal(app.Messages[1], app.FocusedMessage);
        CheckDownMoves(app);
    });

    // ── The attachments ─────────────────────────────────────────────────────

    /// <summary>
    /// Alt+A, from the message and from outside it, and Shift+Tab from the top of the message go to the first attachment.
    /// The list hands focus on to it at once, which was taken for a failure, and Subject got focus instead.
    /// </summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.ReadingPane, "the text")]
    [InlineData(MessageOpenMode.ReadingPane, "the list")]
    [InlineData(MessageOpenMode.ReadingPane, "Date")]
    [InlineData(MessageOpenMode.ReadingPane, "Shift+Tab")]
    [InlineData(MessageOpenMode.Tab, "the text")]
    [InlineData(MessageOpenMode.Tab, "Date")]
    [InlineData(MessageOpenMode.Tab, "Shift+Tab")]
    public void AltAAndShiftTabGoToTheFirstAttachment(MessageOpenMode mode, string from) => MouseClickInputTests.Run(app =>
    {
        app.AttachAFileToEveryMessage();
        OpenOne(app, mode);
        if (from == "Date") app.FocusField("DateField");
        else if (from == "the list") PressCtrlTo(app, '3', "the message list", () => app.FocusedMessage == app.Messages[1]);
        app.Settle();
        using var speech = Listen(app);

        if (from == "Shift+Tab") OsInput.PressKey(OsInput.VK_TAB, shift: true);
        else OsInput.PressAltKey(OsInput.VK_A);

        app.WaitUntil(() => app.FocusedAttachment == "notes.txt", () => $"from {from}, focus went to " + app.FocusedDescription);
        app.Settle();
        Assert.True(app.FocusedAttachment == "notes.txt", "focus did not stay on the attachment; it is on " + app.FocusedDescription);
        CheckNothingSaid(speech, "going to the attachments from " + from);

        // Again, from the second attachment, which it stays on.
        OsInput.PressKey(OsInput.VK_DOWN);
        app.WaitUntil(() => app.FocusedAttachment == "plan.txt", () => "Down went to " + app.FocusedDescription);
        OsInput.PressAltKey(OsInput.VK_A);
        app.Settle();
        Assert.True(app.FocusedAttachment == "plan.txt", "a second Alt+A went to " + app.FocusedDescription);
        CheckNothingSaid(speech, "a second Alt+A");

        app.PressF6To("the message", () => app.BodyHasFocus && !app.IsOpeningMessageBody);
        CheckEndReachesThePage(app);

        OsInput.PressAltKey(OsInput.VK_A);
        app.WaitUntil(() => app.FocusedAttachment == "plan.txt", () => "Alt+A did not go back to the second attachment; focus is on " + app.FocusedDescription);
    });

    /// <summary>
    /// An Alt pressed in the message and let go in the attachments opened the system menu, which took the next key (#1577).
    /// Alt pressed there still goes to the menu bar.
    /// </summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.ReadingPane)]
    [InlineData(MessageOpenMode.Tab)]
    public void AnAltLeftOverFromTheMessageDoesNotTakeTheNextKey(MessageOpenMode mode) => MouseClickInputTests.Run(app =>
    {
        app.AttachAFileToEveryMessage();
        OpenOne(app, mode);
        OsInput.PressAltKey(OsInput.VK_A);
        app.WaitUntil(() => app.FocusedAttachment == "notes.txt", () => "Alt+A went to " + app.FocusedDescription);
        app.Settle();

        app.PostStrayAlt();
        app.Settle();
        OsInput.PressKey(OsInput.VK_DOWN);
        app.WaitUntil(() => app.FocusedAttachment == "plan.txt", () => "Down did not reach the attachments; focus is on " + app.FocusedDescription);

        OsInput.PressKey(OsInput.VK_MENU);
        app.WaitUntil(() => app.IsMenuBarFocused, () => "Alt did not go to the menu bar; focus is on " + app.FocusedDescription);
    });

    /// <summary>The Alt of an Alt+M pressed in the message, let go once the menu is open, does not take the menu's next key.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void AnAltLeftOverFromOpeningAMenuDoesNotTakeTheNextKey() => MouseClickInputTests.Run(app =>
    {
        OpenOne(app, MessageOpenMode.ReadingPane);
        OsInput.ParkPointer();
        OsInput.PressAltKey(OsInput.VK_M);
        app.WaitUntil(() => app.IsAMenuOpen, () => "Alt+M opened no menu; focus is on " + app.FocusedDescription);
        app.Settle();

        app.PostStrayAlt();
        app.Settle();
        Assert.True(app.IsAMenuOpen, "the leftover Alt closed the menu; focus is on " + app.FocusedDescription);
        Assert.Equal("mail.reply", app.FocusedMenuItem?.Id);
        OsInput.PressKey(OsInput.VK_DOWN);
        app.WaitUntil(() => app.FocusedMenuItem?.Id == "mail.replyAll", () => $"Down did not move in the menu; it is on {app.FocusedMenuItem?.Id}, {app.FocusedDescription}");
    });

    // ── Escape ──────────────────────────────────────────────────────────────

    /// <summary>From the message, its fields and its attachments Escape goes back to the list, and a second one does nothing more.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.ReadingPane, "the text")]
    [InlineData(MessageOpenMode.ReadingPane, "Date")]
    [InlineData(MessageOpenMode.ReadingPane, "an attachment")]
    [InlineData(MessageOpenMode.Tab, "the text")]
    [InlineData(MessageOpenMode.Tab, "Date")]
    [InlineData(MessageOpenMode.Tab, "an attachment")]
    public void EscapeInTheMessageGoesBackToTheList(MessageOpenMode mode, string from) => MouseClickInputTests.Run(app =>
    {
        app.AttachAFileToEveryMessage();
        OpenOne(app, mode);
        if (from == "Date") app.FocusField("DateField");
        else if (from == "an attachment") app.FocusTheAttachment();
        app.Settle();
        using var speech = Listen(app);

        OsInput.PressKey(OsInput.VK_ESCAPE);

        app.WaitUntil(() => app.FocusedMessage == app.Messages[1], () => "Escape did not go to the message's row; focus is on " + app.FocusedDescription);
        app.Settle();
        Assert.False(app.IsMessageOpen, "the message is still on show.");
        if (mode == MessageOpenMode.Tab) Assert.Equal("*Messages, Message 2", app.Tabs);
        CheckNothingSaid(speech, "Escape");

        OsInput.PressKey(OsInput.VK_ESCAPE);
        app.Settle();
        Assert.Equal(app.Messages[1], app.FocusedMessage);
        if (mode == MessageOpenMode.Tab) Assert.Equal("*Messages, Message 2", app.Tabs);
        CheckNothingSaid(speech, "a second Escape");
        CheckDownMoves(app);
    });

    /// <summary>Anywhere else the message stays as it is, and so does focus.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.ReadingPane)]
    [InlineData(MessageOpenMode.Tab)]
    public void EscapeOutsideTheMessageLeavesItOpen(MessageOpenMode mode) => MouseClickInputTests.Run(app =>
    {
        app.OpenInTabs(mode, app.Messages[1]);
        var tabs = app.Tabs;
        using var speech = Listen(app);

        PressCtrlTo(app, '1', "the accounts", () => app.FocusedAccount is not null);
        CheckEscapeDoesNothing("the accounts", () => app.FocusedAccount is not null);
        PressCtrlTo(app, '2', "the folder tree", () => app.IsIn(TheFolderTree));
        CheckEscapeDoesNothing("the folder tree", () => app.IsIn(TheFolderTree));
        PressCtrlTo(app, '9', "the status bar", () => app.IsStatusBarFocused);
        CheckEscapeDoesNothing("the status bar", () => app.IsStatusBarFocused);
        // A Windows toolbar gives focus back on Escape to where it came from, here the status bar.
        PressCtrlTo(app, '0', "the toolbar", () => app.IsToolbarFocused);
        CheckEscape("the toolbar", () => app.IsToolbarFocused, () => app.IsStatusBarFocused);
        if (mode == MessageOpenMode.ReadingPane)
        {
            PressCtrlTo(app, '3', "the message list", () => app.FocusedMessage is not null);
            CheckEscapeDoesNothing("the message list", () => app.FocusedMessage is not null);
        }
        else PressCtrlTo(app, '2', "the folder tree", () => app.IsIn(TheFolderTree));
        app.PressF6To(TheTabStrip, () => app.IsIn(TheTabStrip));
        speech.TakeOnceQuiet();   // the strip's hint
        CheckEscapeDoesNothing("the tab strip", () => app.IsIn(TheTabStrip));

        void CheckEscapeDoesNothing(string where, Func<bool> there) => CheckEscape(where, there, there);

        void CheckEscape(string where, Func<bool> there, Func<bool> thereAfter)
        {
            var before = $"{app.FocusedPane}, on {app.FocusedDescription}, tabs {app.Tabs}";
            Assert.True(app.IsMessageOpen && there(), $"going to {where} did not leave the message open and focus there: " + before);
            OsInput.PressKey(OsInput.VK_ESCAPE);
            app.Settle();
            Assert.True(app.IsMessageOpen, $"Escape in {where} closed the message. Before it, focus was in {before}; " +
                $"now it is in {app.FocusedPane}, on {app.FocusedDescription}, tabs {app.Tabs}.");
            Assert.True(app.Tabs == tabs, "Escape in " + where + " changed the tabs to " + app.Tabs);
            Assert.True(thereAfter(), "Escape in" + where + " moved focus to " + app.FocusedDescription);
            CheckNothingSaid(speech, "Escape in " + where);
        }
    });

    /// <summary>The list shows until the message has loaded, with focus on the row. Escape there drops the load, and the
    /// message does not open and take focus later.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void EscapeWhileATabsMessageLoadsKeepsTheUserInTheList() => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], MessageOpenMode.Tab);
        var loading = StartASlowOpen(app, app.Messages[1]);

        OsInput.PressKey(OsInput.VK_ESCAPE);
        app.Settle();
        app.LetGo(loading);
        app.Settle();

        Assert.False(app.IsMessageOpen, "the message opened after Escape.");
        Assert.True(app.FocusedMessage == app.Messages[1], "focus went to " + app.FocusedDescription);
        Assert.Equal("*Messages, Message 2", app.Tabs);
        CheckDownMoves(app);
    });

    /// <summary>WPF's type-ahead took Escape for the start of every name, and went to the first account.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void EscapeInTheAccountsStaysOnTheAccount() => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], MessageOpenMode.ReadingPane);
        app.AddAnotherAccountsFolder("Nested", "Clients");
        PressCtrlTo(app, '1', "the accounts", () => app.FocusedAccount == app.TheAccount);
        OsInput.PressKey(OsInput.VK_DOWN);
        app.WaitUntil(() => app.FocusedAccount is { AccountName: "Nested" }, () => "setup: Down went to " + app.FocusedDescription);
        app.Settle();

        OsInput.PressKey(OsInput.VK_ESCAPE);
        app.Settle();

        Assert.Equal("Nested", app.FocusedAccount?.AccountName);
        OsInput.PressKey(OsInput.VK_UP);
        app.WaitUntil(() => app.FocusedAccount == app.TheAccount, () => "Up went to " + app.FocusedDescription);
    });

    /// <summary>An open menu takes its own Escape, and then focus is back in the field it came from.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.ReadingPane)]
    [InlineData(MessageOpenMode.Tab)]
    public void EscapeInAMenuClosesTheMenuAndNotTheMessage(MessageOpenMode mode) => MouseClickInputTests.Run(app =>
    {
        OpenOne(app, mode);
        app.FocusField("DateField");
        app.Settle();
        OsInput.PressAltKey(OsInput.VK_M);
        app.WaitUntil(() => app.IsAMenuOpen, () => "setup: Alt+M opened no menu; focus is on " + app.FocusedDescription);
        app.Settle();

        for (var i = 0; i < 3 && app.FocusedField != "DateField"; i++)
        {
            OsInput.PressKey(OsInput.VK_ESCAPE);
            app.Settle();
            Assert.True(app.IsMessageOpen, "Escape in the menu closed the message.");
        }
        Assert.True(app.FocusedField == "DateField", "leaving the menu went to " + app.FocusedDescription);

        OsInput.PressKey(OsInput.VK_ESCAPE);
        app.WaitUntil(() => !app.IsMessageOpen && app.FocusedMessage == app.Messages[1],
                      () => "Escape after the menu did not go to the list; focus is on " + app.FocusedDescription);
    });

    /// <summary>So does a link's menu. That it was open shows in the first Escape, which would close the message otherwise.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.ReadingPane)]
    [InlineData(MessageOpenMode.Tab)]
    public void EscapeInALinksMenuClosesTheMenuAndNotTheMessage(MessageOpenMode mode) => MouseClickInputTests.Run(app =>
    {
        OpenOne(app, mode);
        PutFocusOnALink(app);
        // A menu that opens under the pointer focuses the item there.
        OsInput.ParkPointer();
        OsInput.PressKey(OsInput.VK_F10, shift: true);
        app.Settle();

        OsInput.PressKey(OsInput.VK_ESCAPE);
        app.Settle();
        Assert.True(app.IsMessageOpen, "Escape in the link's menu closed the message.");
        Assert.True(app.BodyHasFocus, "leaving the link's menu went to " + app.FocusedDescription);

        OsInput.PressKey(OsInput.VK_ESCAPE);
        app.WaitUntil(() => !app.IsMessageOpen && app.FocusedMessage == app.Messages[1],
                      () => "Escape after the link's menu did not go to the list; focus is on " + app.FocusedDescription);
    });

    /// <summary>With a message open Escape in the search closed the message and left the search as it was.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("the box")]
    [InlineData("Clear search")]
    public void EscapeInTheSearchClearsItWithAMessageOpen(string from) => MouseClickInputTests.Run(app =>
    {
        OpenOne(app, MessageOpenMode.ReadingPane);
        OsInput.PressKeyWith(OsInput.VK_S, ctrl: true, shift: true);
        app.WaitUntil(() => app.FocusedField == "SearchBox", () => "setup: Ctrl+Shift+S went to " + app.FocusedDescription);
        app.Settle();
        MouseClickInputTests.Type("message");
        app.Settle();
        Assert.Equal("message", app.SearchTextIn(theCalendar: false));
        if (from == "Clear search") GoToClearSearch(app);
        using var speech = Listen(app);
        Assert.True(app.IsMessageOpen, "setup: searching closed the message.");

        OsInput.PressKey(OsInput.VK_ESCAPE);

        app.WaitUntil(() => app.FocusedMessage is not null, () => "Escape did not go to the list; focus is on " + app.FocusedDescription);
        app.Settle();
        Assert.Equal("", app.SearchTextIn(theCalendar: false));
        Assert.True(app.IsMessageOpen, "Escape in the search closed the message.");
        Assert.Equal("Result: Search cleared. 5 messages.", Assert.Single(speech.TakeOnceQuiet()).ToString());

        OsInput.PressKey(OsInput.VK_ESCAPE);
        app.Settle();
        Assert.True(app.IsMessageOpen, "a second Escape, in the list, closed the message.");
        CheckNothingSaid(speech, "a second Escape");
        CheckDownMoves(app);
    });

    /// <summary>One step at a time: the message, then the contact's mail it was opened from.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(false)]
    [InlineData(true)]
    public void EscapeInTheListClosesAContactsMailWithAMessageOpen(bool fromTheMessage) => MouseClickInputTests.Run(app =>
    {
        app.ClickFolderLabel(app.Inbox);
        app.WaitUntil(() => app.SelectedFolderIs(app.Inbox), "setup: the click did not open Inbox");
        app.Settle();
        app.OpenAContactsMail();
        app.Settle();
        app.ListTheMessages();
        app.Settle();
        app.OpenMessageWithItsBody(app.Messages[1]);
        Assert.True(app.IsShowingAContactsMail, "setup: no contact's mail is showing.");

        if (fromTheMessage)
        {
            app.FocusAHeaderField();
            app.Settle();
            OsInput.PressKey(OsInput.VK_ESCAPE);
            app.WaitUntil(() => !app.IsMessageOpen && app.FocusedMessage == app.Messages[1],
                          () => "Escape did not close the message; focus is on " + app.FocusedDescription);
            app.Settle();
            Assert.True(app.IsShowingAContactsMail, "Escape in the message closed the contact's mail too.");
        }
        else
        {
            PressCtrlTo(app, '3', "the message list", () => app.FocusedMessage is not null);
            Assert.True(app.IsMessageOpen, "setup: the message closed.");
        }

        OsInput.PressKey(OsInput.VK_ESCAPE);
        app.WaitUntil(() => !app.IsShowingAContactsMail, () => "Escape in the list did not close the contact's mail; focus is on " + app.FocusedDescription);
    });

    /// <summary>
    /// Escape in the toolbar goes back to where the user was, and the results stay. The next Escape, in the list, is the one
    /// that closes them.
    /// </summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void EscapeInTheToolbarLeavesResultsOpen(bool searchResults, bool fromTheMessage) => MouseClickInputTests.Run(app =>
    {
        app.ClickFolderLabel(app.Inbox);
        app.WaitUntil(() => app.SelectedFolderIs(app.Inbox), "setup: the click did not open Inbox");
        app.Settle();
        if (searchResults) app.OpenSearchResults();
        else app.OpenAContactsMail();
        app.Settle();
        app.ListTheMessages();
        app.Settle();
        app.OpenMessageWithItsBody(app.Messages[1]);
        if (!fromTheMessage) PressCtrlTo(app, '3', "the message list", () => app.FocusedMessage is not null);
        Assert.True(AreResultsShowing(), "setup: no results are showing.");
        var row = app.FocusedMessage;
        using var speech = Listen(app);

        PressCtrlTo(app, '0', "the toolbar", () => app.IsToolbarFocused);
        OsInput.PressKey(OsInput.VK_ESCAPE);

        app.WaitUntil(() => fromTheMessage ? app.BodyHasFocus : app.FocusedMessage == row && row is not null,
                      () => "Escape in the toolbar did not go back to where the user was; focus is on " + app.FocusedDescription);
        app.Settle();
        Assert.True(AreResultsShowing(), "Escape in the toolbar closed the results.");
        Assert.True(app.IsMessageOpen, "Escape in the toolbar closed the message.");
        CheckNothingSaid(speech, "Escape in the toolbar");
        if (fromTheMessage) return;

        OsInput.PressKey(OsInput.VK_ESCAPE);
        app.WaitUntil(() => !AreResultsShowing(), () => "Escape in the list did not close the results; focus is on " + app.FocusedDescription);

        bool AreResultsShowing() => searchResults ? app.IsShowingSearchResults : app.IsShowingAContactsMail;
    });

    // ── Menus and the toolbar (rule 4) ──────────────────────────────────────

    /// <summary>Twice, as WPF's own record of focus differs the second time. The first Escape in the page would close the
    /// message, so the message still being open shows the menu had it.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("Alt", MessageOpenMode.ReadingPane)]
    [InlineData("F10", MessageOpenMode.ReadingPane)]
    [InlineData("Alt+M", MessageOpenMode.ReadingPane)]
    [InlineData("Alt", MessageOpenMode.Tab)]
    [InlineData("F10", MessageOpenMode.Tab)]
    [InlineData("Alt+M", MessageOpenMode.Tab)]
    public void EscapeFromAMenuOpenedInTheMessageGoesBackToIt(string way, MessageOpenMode mode) => MouseClickInputTests.Run(app =>
    {
        OpenOne(app, mode);
        for (var time = 1; time <= 2; time++)
        {
            OpenAMenu(app, way);
            LeaveTheMenus(app);
            app.WaitUntil(() => app.BodyHasFocus, () => $"time {time}: leaving the menu went to " + app.FocusedDescription);
            app.Settle();
            Assert.True(app.IsMessageOpen, $"time {time}: Escape in the menu closed the message.");
            CheckEndReachesThePage(app);
        }
    });

    /// <summary>Not waiting for the message to have focus again: the key goes on from it all the same.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("Alt")]
    [InlineData("F10")]
    public void F6RightAfterClosingAMenuGoesOnFromTheMessage(string way) => MouseClickInputTests.Run(app =>
    {
        OpenOne(app, MessageOpenMode.ReadingPane);
        OpenAMenu(app, way);

        OsInput.PressKey(OsInput.VK_ESCAPE);
        app.PressF6To("the status bar", () => app.IsStatusBarFocused);

        Assert.True(app.IsStatusBarFocused, "focus left the status bar for " + app.FocusedDescription);
        Assert.True(app.IsMessageOpen, "Escape in the menu closed the message.");
        app.PressF6To("the message", () => app.BodyHasFocus && !app.IsOpeningMessageBody, back: true);
        CheckEndReachesThePage(app);
    });

    /// <summary>
    /// A pane key pressed in an open menu closes it and goes there now. Held until the menu closed, it seemed dead, and
    /// then took the user away from the message. F6 goes on from where the menu was opened.
    /// </summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("Alt", "Ctrl+2", MessageOpenMode.ReadingPane)]
    [InlineData("Alt+M", "Ctrl+2", MessageOpenMode.ReadingPane)]
    [InlineData("Alt+M", "Ctrl+1", MessageOpenMode.ReadingPane)]
    [InlineData("Alt+M", "Ctrl+9", MessageOpenMode.ReadingPane)]
    [InlineData("Alt+M", "Ctrl+3", MessageOpenMode.Tab)]
    [InlineData("Alt", "F6", MessageOpenMode.ReadingPane)]
    [InlineData("Alt+M", "F6", MessageOpenMode.ReadingPane)]
    [InlineData("Alt+M", "Shift+F6", MessageOpenMode.ReadingPane)]
    public void APaneKeyInAnOpenMenuClosesItAndGoesThere(string way, string key, MessageOpenMode mode) => MouseClickInputTests.Run(app =>
    {
        OpenOne(app, mode);
        OpenAMenu(app, way);
        Func<bool> arrived = key switch
        {
            "Ctrl+1" => () => app.FocusedAccount is not null,
            "Ctrl+2" => () => app.IsIn(TheFolderTree),
            "Ctrl+3" => () => app.FocusedMessage is not null,
            "Shift+F6" => () => app.FocusedField == "SubjectField",
            _ => () => app.IsStatusBarFocused,
        };

        if (key.StartsWith("Ctrl+", StringComparison.Ordinal)) OsInput.PressCtrlKey(key[^1]);
        else OsInput.PressKey(OsInput.VK_F6, shift: key == "Shift+F6");

        app.WaitUntil(arrived, () => key + " in the menu went to " + app.FocusedDescription);
        app.Settle();
        Assert.True(arrived(), "focus did not stay; it is on " + app.FocusedDescription);
        Assert.False(app.IsAMenuOpen || app.IsMenuBarFocused || app.IsAMenuReportedOpen, "the menu is still open.");
        // The next F6 is the pane's own, and nothing held behind the menu runs later.
        if (key != "Ctrl+3")
        {
            app.PressF6To("the pane before", () => !arrived(), back: true);
            app.PressF6To("the same pane", arrived);
        }
        else CheckDownMoves(app);
    });

    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void CtrlFourInAnOpenMenuGoesToTheMessage() => MouseClickInputTests.Run(app =>
    {
        OpenOne(app, MessageOpenMode.ReadingPane);
        PressCtrlTo(app, '2', "the folder tree", () => app.IsIn(TheFolderTree));
        OpenAMenu(app, "Alt+M");

        PressCtrlTo(app, '4', "the message", () => app.BodyHasFocus && !app.IsOpeningMessageBody);

        Assert.False(app.IsAMenuOpen || app.IsAMenuReportedOpen, "the menu is still open.");
        CheckEndReachesThePage(app);
    });

    /// <summary>The command runs with focus back in the message. The next key still has the last word.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void CtrlTwoAfterAMenuCommandGoesToTheFolderTree() => MouseClickInputTests.Run(app =>
    {
        OpenOne(app, MessageOpenMode.ReadingPane);
        OpenAMenu(app, "Alt+M");
        app.ChooseOpenMenuItem("mail.markUnread");

        PressCtrlTo(app, '2', "the folder tree", () => app.IsIn(TheFolderTree));

        Assert.False(app.IsAMenuReportedOpen, "the menu was not reported closed.");
        Assert.True(app.IsMessageOpen, "the message closed.");
        var from = app.FocusedTreeItemLabel;
        OsInput.PressKey(OsInput.VK_DOWN);
        app.WaitUntil(() => app.FocusedTreeItemLabel != from && app.IsIn(TheFolderTree), () => "Down did not move in the folder tree from " + from);
    });

    /// <summary>A letter no menu has opens nothing, and holds nothing up.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void AltWithALetterNoMenuHasLeavesTheNextKeyWorking() => MouseClickInputTests.Run(app =>
    {
        OpenOne(app, MessageOpenMode.ReadingPane);

        OsInput.PressAltKey(OsInput.VK_J);
        app.Settle();
        Assert.False(app.IsAMenuOpen || app.IsAMenuReportedOpen, "setup: Alt+J opened a menu.");

        PressCtrlTo(app, '2', "the folder tree", () => app.IsIn(TheFolderTree));
        PressCtrlTo(app, '4', "the message", () => app.BodyHasFocus && !app.IsOpeningMessageBody);
        CheckEndReachesThePage(app);
    });

    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("Alt")]
    [InlineData("F10")]
    [InlineData("Alt+M")]
    [InlineData("Shift+F10")]
    public void AMenuOpenedFromTheFolderTreeGoesBackToItsRow(string way) => MouseClickInputTests.Run(app =>
    {
        app.ClickFolderLabel(app.Inbox);
        app.WaitUntil(() => app.SelectedFolderIs(app.Inbox), "setup: the click did not open Inbox");
        app.Settle();
        app.FocusFolder(app.Inbox);
        app.Settle();
        // A row that is not the open folder's, so going to the tree in any other way would show.
        OsInput.PressKey(OsInput.VK_DOWN);
        app.WaitUntil(() => app.FocusedTreeItemLabel == "Projects", () => "setup: Down went to " + app.FocusedTreeItemLabel);
        app.Settle();

        OpenAMenu(app, way);
        LeaveTheMenus(app);
        app.Settle();

        Assert.Equal("Projects", app.FocusedTreeItemLabel);
        OsInput.PressKey(OsInput.VK_UP);
        app.WaitUntil(() => app.FocusedTreeItemLabel == "Inbox", () => "Up went to " + app.FocusedTreeItemLabel);
    });

    /// <summary>The menu is an overlay of its own and the toolbar is not, so F6 goes on from the message after it.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("SyncRangeButton")]
    [InlineData("ViewModeButton")]
    public void AToolbarButtonsMenuGoesBackToWhereTheUserWasBeforeTheToolbar(string button) => MouseClickInputTests.Run(app =>
    {
        OpenOne(app, MessageOpenMode.ReadingPane);
        PressCtrlTo(app, '0', "the toolbar", () => app.IsToolbarFocused);
        Assert.False(app.IsAMenuReportedOpen, "the toolbar was reported as a menu.");
        app.FocusToolbarButton(button);
        app.Settle();
        OsInput.PressKey(OsInput.VK_SPACE);
        app.WaitUntil(() => app.IsButtonsMenuFocused(button), () => "the button's menu did not open; focus is on " + app.FocusedDescription);
        app.Settle();
        Assert.True(app.IsAMenuReportedOpen, "the button's menu was not reported open.");

        LeaveTheMenus(app);
        app.WaitUntil(() => app.BodyHasFocus, () => "leaving the button's menu went to " + app.FocusedDescription);
        app.Settle();
        CheckEndReachesThePage(app);

        app.PressF6To("the status bar", () => app.IsStatusBarFocused);
        app.PressF6To("the toolbar", () => app.IsToolbarFocused);
        app.PressF6To("the accounts", () => app.FocusedAccount is not null);
        Assert.True(app.IsMessageOpen, "the message closed.");
    });

    /// <summary>A pane chosen in the palette is gone to once the palette has closed, and not the message.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void APaneChosenInThePaletteWhileReadingHasFocusAfterIt() => MouseClickInputTests.Run(app =>
    {
        OpenOne(app, MessageOpenMode.ReadingPane);

        MouseClickInputTests.ChooseFromThePalette(app, "view.focusFolders");

        app.WaitUntil(() => app.IsMainWindowActive && app.IsIn(TheFolderTree), () => "the command went to " + app.FocusedDescription);
        app.Settle();
        Assert.True(app.IsIn(TheFolderTree), "focus left the folder tree for " + app.FocusedDescription);
        Assert.True(app.IsMessageOpen, "the message closed.");
        app.PressF6To("the message list", () => app.FocusedMessage is not null);
        CheckDownMoves(app);
    });

    // ── Steps shared by the tests ───────────────────────────────────────────

    internal static void OpenAMenu(AppUnderMouse app, string way)
    {
        // A menu that opens under the pointer focuses the item there (#864).
        OsInput.ParkPointer();
        switch (way)
        {
            case "Alt": OsInput.PressKey(OsInput.VK_MENU); break;
            case "F10": OsInput.PressKey(OsInput.VK_F10); break;
            case "Shift+F10": OsInput.PressKey(OsInput.VK_F10, shift: true); break;
            default: OsInput.PressAltKey(OsInput.VK_M); break;
        }
        app.WaitUntil(() => way switch
        {
            "Alt+M" => app.IsAMenuOpen,
            "Shift+F10" => app.IsFolderMenuOpen,
            _ => app.IsMenuBarFocused,
        }, () => way + " opened no menu; focus is on " + app.FocusedDescription);
        app.Settle();
        Assert.True(app.IsAMenuReportedOpen, way + " opened a menu that was not reported.");
        Assert.Equal("Nowhere", app.FocusedPane);
    }

    /// <summary>Escape until focus is out of the menus. An open menu gives it to the menu bar first.</summary>
    internal static void LeaveTheMenus(AppUnderMouse app)
    {
        for (var i = 0; i < 3 && app.IsAMenuReportedOpen; i++)
        {
            OsInput.PressKey(OsInput.VK_ESCAPE);
            app.Settle();
        }
        Assert.False(app.IsAMenuReportedOpen, "the menu was not reported closed; focus is on " + app.FocusedDescription);
    }

    /// <summary>Enter on a message whose load waits for <see cref="AppUnderMouse.LetGo"/>.</summary>
    internal static System.Threading.Tasks.TaskCompletionSource StartASlowOpen(AppUnderMouse app, MailMessageSummary message)
    {
        app.SelectInTheList(message);   // Enter opens the selected row
        app.FocusMessageRow(message);
        app.Settle();
        var loading = app.HoldEveryLoad();
        OsInput.PressKey(OsInput.VK_RETURN);
        app.WaitUntil(() => app.IsBusy, () => "setup: Enter did not start to load the message; focus is on " + app.FocusedDescription);
        app.Settle();
        Assert.False(app.IsMessageOpen, "setup: the message did not wait.");
        return loading;
    }

    /// <summary>Opens the second message in either mode, with focus in its text.</summary>
    internal static void OpenOne(AppUnderMouse app, MessageOpenMode mode)
    {
        app.ReadInTabs([], mode);
        app.OpenMessageWithItsBody(app.Messages[1]);
        app.WaitUntil(() => app.BodyHasFocus, () => "setup: focus is not in the message; it is on " + app.FocusedDescription);
        app.Settle();
    }

    internal static SpeechRecorder Listen(AppUnderMouse app)
    {
        var speech = app.RecordSpeech();
        app.Settle();
        speech.TakeOnceQuiet();   // what setting up said
        return speech;
    }

    internal static void CheckNothingSaid(SpeechRecorder speech, string move)
    {
        var said = speech.TakeOnceQuiet();
        Assert.True(said.Count == 0, move + " said: " + string.Join(" | ", said));
    }

    internal static void PressCtrlTo(AppUnderMouse app, char key, string where, Func<bool> arrived)
    {
        OsInput.PressCtrlKey(key);
        app.WaitUntil(arrived, () => $"Ctrl+{key} did not go to {where}; focus is on " + app.FocusedDescription);
        app.Settle();
        Assert.True(arrived(), $"focus left {where} after Ctrl+{key}, for " + app.FocusedDescription);
    }

    private static void GoToClearSearch(AppUnderMouse app)
    {
        OsInput.PressKey(OsInput.VK_TAB, shift: true);
        app.WaitUntil(() => app.IsClearSearchFocused, () => "setup: Shift+Tab did not go to Clear search; focus is on " + app.FocusedDescription);
        app.Settle();
    }

    private static void PutFocusOnALink(AppUnderMouse app)
    {
        app.InThePage("document.body.innerHTML=\"<p><a id='l' href='https://example.com/'>Example</a></p>\";document.getElementById('l').focus();");
        app.WaitUntil(() => app.InThePage("document.activeElement.tagName") == "\"A\"", "setup: the link did not take focus");
        app.Settle();
    }

    internal static void CheckDownMoves(AppUnderMouse app)
    {
        var from = app.FocusedMessage;
        // The first message found can be the last row.
        OsInput.PressKey(from == app.ListedMessage(app.ListedCount - 1) ? OsInput.VK_UP : OsInput.VK_DOWN);
        app.WaitUntil(() => app.FocusedMessage is { } now && now != from, () => "the arrow key did nothing; focus is on " + app.FocusedDescription);
        app.Settle();
    }

    internal static void CheckEndReachesThePage(AppUnderMouse app)
    {
        var before = app.EndKeysInThePage();
        OsInput.PressKey(OsInput.VK_END);
        app.WaitUntil(() => app.EndKeysInThePage() == before + 1, () => "End did not reach the message; focus is on " + app.FocusedDescription);
    }
}

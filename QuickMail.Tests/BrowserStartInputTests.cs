using System;
using System.Linq;
using System.Threading.Tasks;
using QuickMail.Models;
using QuickMail.Views;
using Xunit;
using static QuickMail.Tests.MainWindowPaneKeyInputTests;
using AppUnderMouse = QuickMail.Tests.MouseClickInputTests.AppUnderMouse;

namespace QuickMail.Tests;

/// <summary>
/// The reading pane's browser starts when a message first needs it (#1554, #1556). QuickMail starts here with messages
/// opening in windows of their own, so the main window has none.
/// </summary>
[Collection("WpfTests")]
public class BrowserStartInputTests
{
    private const string TheFolderTree = "the folder tree";
    private const string CouldNotStart = "The message can't be shown. QuickMail could not start its browser.";
    private const string Stopped = "The message view stopped working. Press Ctrl+4 to show the message again.";

    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("readingPane")]
    [InlineData("tab")]
    public void ChangingHowMessagesOpenNeedsNoRestart(string mode) => RunInWindowMode(app =>
    {
        app.ReadInTabs([], MessageOpenMode.Window);
        app.ChooseInSettingsHowMessagesOpen(mode);
        app.Settle();
        Assert.Equal(0, app.BrowserStarts);

        var rendered = app.BodiesRendered;
        PressEnterOn(app, app.Messages[1]);
        app.WaitForABody(rendered);

        CheckInTheMessage(app);
        Assert.Equal(mode == "tab", app.HasTabOf(app.Messages[1]));
        OsInput.PressKey(OsInput.VK_ESCAPE);
        app.WaitUntil(() => app.FocusedMessage == app.Messages[1], () => "Escape went to " + app.FocusedDescription);
        rendered = app.BodiesRendered;
        PressEnterOn(app, app.Messages[2]);
        app.WaitForABody(rendered);
        CheckInTheMessage(app);
        Assert.Equal(1, app.BrowserStarts);
    });

    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void MoveToMainWindowShowsTheMessage() => RunInWindowMode(app =>
    {
        app.ReadInTabs([], MessageOpenMode.Window);
        PressEnterOn(app, app.Messages[1]);
        app.WaitUntil(() => app.IsAMessageWindowsBodyOpen, () => "setup: the message window did not open its message", seconds: 30);
        app.Settle();
        var rendered = app.BodiesRendered;

        app.MoveTheMessageToTheMainWindow();
        app.WaitForABody(rendered);

        app.WaitUntil(() => app.IsMainWindowActive && app.BodyHasFocus && !app.IsOpeningMessageBody, () => "focus is on " + app.FocusedDescription);
        CheckInTheMessage(app);
        Assert.True(app.HasTabOf(app.Messages[1]), "the message has no tab: " + app.Tabs);
        app.PressF6To("the status bar", () => app.IsStatusBarFocused);
        app.PressF6To("the message", () => app.BodyHasFocus && !app.IsOpeningMessageBody, back: true);
    });

    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void TwoMessagesOpenedAtOnceStartOneBrowser() => RunInWindowMode(app =>
    {
        app.ReadInTabs([], MessageOpenMode.ReadingPane);
        var start = app.HoldTheBrowserStart();
        PressEnterOn(app, app.Messages[1]);
        app.WaitUntil(() => app.IsMessageOpen, "setup: the first message did not load");
        PressEnterOn(app, app.Messages[2]);
        app.WaitUntil(() => app.IsMessageOpen && app.SelectedMessageIs(app.Messages[2]), "setup: the second message did not load");
        app.Settle();

        var rendered = app.BodiesRendered;
        start.SetResult();
        app.WaitForABody(rendered);

        CheckInTheMessage(app);
        Assert.Equal(1, app.BrowserStarts);
        Assert.Equal(rendered + 1, app.BodiesRendered);   // the second message alone
    });

    /// <summary>The message is open, and its text can't have focus yet. Ctrl+4 waits for it.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void CtrlFourWaitsForTheBrowser() => RunInWindowMode(app =>
    {
        var start = OpenOneBeforeTheBrowserStarts(app);
        PressCtrlTo(app, '2', TheFolderTree, () => app.IsIn(TheFolderTree));
        using var speech = Listen(app);

        OsInput.PressCtrlKey('4');
        app.Settle();
        Assert.True(app.IsIn(TheFolderTree), "Ctrl+4 went to " + app.FocusedDescription + " before there was a page.");
        var rendered = app.BodiesRendered;
        start.SetResult();
        app.WaitForABody(rendered);

        CheckInTheMessage(app);
        CheckNothingSaid(speech, "Ctrl+4");
    });

    /// <summary>
    /// F6 goes on round the window in both directions meanwhile. It used to wait, and every press after it came to the
    /// message again, so nothing past it could be reached.
    /// </summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void F6GoesPastAMessageThatWaitsForTheBrowser() => RunInWindowMode(app =>
    {
        var start = OpenOneBeforeTheBrowserStarts(app);

        app.PressF6To("the header fields", () => app.FocusedField == "SubjectField");
        app.PressF6To("the status bar", () => app.IsStatusBarFocused);
        app.PressF6To("the header fields", () => app.FocusedField == "SubjectField", back: true);
        app.PressF6To("the list", () => app.FocusedMessage is not null, back: true);
        using var speech = Listen(app);
        var rendered = app.BodiesRendered;
        start.SetResult();
        app.WaitForABody(rendered);

        Assert.Equal(app.Messages[1], app.FocusedMessage);
        Assert.Equal("Status: Message loaded.", Assert.Single(speech.TakeOnceQuiet()).ToString());
        app.PressF6To("the header fields", () => app.FocusedField == "SubjectField");
        app.PressF6To("the message", () => app.BodyHasFocus && !app.IsOpeningMessageBody);
        CheckInTheMessage(app);
    });

    /// <summary>It is a failure like any other, said once. When it does start after all, the message can be gone to.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ABrowserThatNeverStartsIsReported() => RunInWindowMode(app =>
    {
        app.ReadInTabs([], MessageOpenMode.ReadingPane);
        app.LimitTheBrowserStartTo(TimeSpan.FromMilliseconds(500));
        var start = app.HoldTheBrowserStart();
        using var speech = Listen(app);

        PressEnterOn(app, app.Messages[1]);
        app.WaitUntil(() => speech.Heard.Any(s => s.Category == AnnouncementCategory.Result), "nothing was said of it");
        Assert.Equal("Result: " + CouldNotStart, Assert.Single(speech.TakeOnceQuiet()).ToString());
        Assert.Equal(app.Messages[1], app.FocusedMessage);
        CheckDownMoves(app);

        app.LimitTheBrowserStartTo(TimeSpan.FromMinutes(1));
        start.SetResult();
        app.Settle();
        CheckNothingSaid(speech, "the late start");
        var rendered = app.BodiesRendered;
        OsInput.PressCtrlKey('4');
        app.WaitForABody(rendered);
        CheckInTheMessage(app);
        Assert.Equal(1, app.BrowserStarts);
    });

    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ClosingTheWindowWhileTheBrowserStartsEndsQuietly() => RunInWindowMode(app =>
    {
        var start = OpenOneBeforeTheBrowserStarts(app);
        using var speech = Listen(app);
        var rendered = app.BodiesRendered;

        app.CloseTheMainWindow();
        start.SetResult();
        app.Settle();   // fails if the window's thread has ended

        CheckNothingSaid(speech, "closing the window");
        Assert.Equal(rendered, app.BodiesRendered);
    });

    /// <summary>
    /// The browser the message was in goes as the message moves, so the main window can't start one in it. It has stopped,
    /// and Ctrl+4 shows the message, so that is what is said (#1573).
    /// </summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void MoveToMainWindowThatLosesTheBrowserSaysHowToShowTheMessage() => RunInWindowMode(app =>
    {
        app.ReadInTabs([], MessageOpenMode.Window);
        PressEnterOn(app, app.Messages[1]);
        app.WaitUntil(() => app.IsAMessageWindowsBodyOpen, () => "setup: the message window did not open its message", seconds: 30);
        app.Settle();
        app.HoldTheBrowserStart().SetException(new InvalidOperationException("the browser has gone"));
        using var speech = Listen(app);

        app.MoveTheMessageToTheMainWindow();

        app.WaitUntil(() => speech.Heard.Any(s => s.Category == AnnouncementCategory.Result), () => "nothing was said of it", seconds: 15);
        Assert.Equal("Result: " + Stopped, Assert.Single(speech.TakeOnceQuiet()).ToString());
        // Trying again fails to start one, which is no longer the same thing.
        OsInput.PressCtrlKey('4');
        app.Settle();
        Assert.Equal("Result: " + CouldNotStart, Assert.Single(speech.TakeOnceQuiet()).ToString());
        app.LetTheBrowserStart();
        var rendered = app.BodiesRendered;
        OsInput.PressCtrlKey('4');
        app.WaitForABody(rendered);
        CheckInTheMessage(app);
    });

    // ── A browser that crashes ──────────────────────────────────────────────

    /// <summary>
    /// The message has lost its page, with the browser or by itself. That is said once, focus is in the message's header
    /// fields, and the message can be shown again. A theme changed at that moment reads the browser that has gone.
    /// </summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.ReadingPane, "browser")]
    [InlineData(MessageOpenMode.Tab, "browser")]
    [InlineData(MessageOpenMode.ReadingPane, "browser, as the theme changes")]
    [InlineData(MessageOpenMode.ReadingPane, "page")]
    [InlineData(MessageOpenMode.Tab, "page")]
    public void AfterACrashWhileReadingTheMessageCanBeShownAgain(MessageOpenMode mode, string what) => MouseClickInputTests.Run(app =>
    {
        OpenOne(app, mode);
        using var speech = Listen(app);

        if (what == "page") app.CrashThePage();
        else app.CrashTheBrowser(what == "browser" ? null : () => app.ChangeTheThemeTo("dark"));

        var said = speech.TakeOnceQuiet().Where(s => !s.Text.StartsWith("Theme changed", StringComparison.Ordinal));
        Assert.Equal("Result: " + Stopped, Assert.Single(said).ToString());
        Assert.True(app.FocusedPane == "Header", "focus is on " + app.FocusedDescription);
        app.PressF6To("the status bar", () => app.FocusedPane == "StatusBar");

        var rendered = app.BodiesRendered;
        OsInput.PressCtrlKey('4');
        app.WaitForABody(rendered);
        CheckInTheMessage(app);
        OsInput.PressKey(OsInput.VK_ESCAPE);
        app.WaitUntil(() => app.FocusedMessage == app.Messages[1], () => "Escape went to " + app.FocusedDescription);
        Assert.Equal(2, app.BrowserStarts);
    }, withThemes: true);

    /// <summary>
    /// The list's selected row is another message, and Delete there deletes that one. In the header fields it deletes the
    /// message the user was reading.
    /// </summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void AfterACrashAKeyStillActsOnTheMessageBeingRead() => MouseClickInputTests.Run(app =>
    {
        OpenOne(app, MessageOpenMode.ReadingPane);
        PressCtrlTo(app, '3', "the list", () => app.FocusedMessage is not null);
        CheckDownMoves(app);
        PressCtrlTo(app, '4', "the message", () => app.BodyHasFocus && !app.IsOpeningMessageBody);

        app.CrashTheBrowser();

        Assert.True(app.FocusedPane == "Header", "focus is on " + app.FocusedDescription);
        OsInput.PressKey(OsInput.VK_DELETE);
        app.WaitUntil(() => !app.Mail.Trashed.IsEmpty, () => "Delete deleted nothing; focus is on " + app.FocusedDescription);
        app.Settle();
        Assert.Equal(app.Messages[1].MessageId, Assert.Single(app.Mail.Trashed));
    });

    /// <summary>Said from the background, it could be missed. It is said when the user is back, and once.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ACrashBehindAnotherProgramIsSaidWhenTheUserComesBack() => MouseClickInputTests.Run(app =>
    {
        OpenOne(app, MessageOpenMode.ReadingPane);
        using var speech = Listen(app);

        app.LeaveForAnotherProgramAndBack(() =>
        {
            app.CrashTheBrowser();
            CheckNothingSaid(speech, "the crash, behind another program,");
        });

        Assert.Equal("Result: " + Stopped, Assert.Single(speech.TakeOnceQuiet()).ToString());
        Assert.True(app.FocusedPane == "Header", "focus is on " + app.FocusedDescription);
        app.LeaveForAnotherProgramAndBack();
        CheckNothingSaid(speech, "coming back again");
        var rendered = app.BodiesRendered;
        OsInput.PressCtrlKey('4');
        app.WaitForABody(rendered);
        CheckInTheMessage(app);
    });

    /// <summary>
    /// The browser ends before the window has finished setting it up, before or after it begins to watch for that. No
    /// message could be shown again until QuickMail was restarted.
    /// </summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(false)]
    [InlineData(true)]
    public void ABrowserThatEndsAsItStartsIsReplaced(bool watched) => RunInWindowMode(app =>
    {
        app.ReadInTabs([], MessageOpenMode.ReadingPane);
        var connecting = app.HoldTheBrowserAsItConnects(watched);
        PressEnterOn(app, app.Messages[1]);
        app.WaitUntil(() => app.IsMessageOpen && app.IsBrowserConnecting, () => "setup: the browser did not start", seconds: 30);
        using var speech = Listen(app);

        app.EndTheBrowser();
        app.Settle();
        connecting.SetResult();
        app.WaitUntil(() => speech.Heard.Any(s => s.Category == AnnouncementCategory.Result), () => "nothing was said of it", seconds: 15);
        Assert.Equal("Result: " + CouldNotStart, Assert.Single(speech.TakeOnceQuiet()).ToString());
        Assert.Equal(app.Messages[1], app.FocusedMessage);

        var rendered = app.BodiesRendered;
        PressEnterOn(app, app.Messages[2]);
        app.WaitForABody(rendered);
        CheckInTheMessage(app);
        Assert.Equal(2, app.BrowserStarts);
    });

    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ACrashWithFocusElsewhereLeavesItThere() => MouseClickInputTests.Run(app =>
    {
        OpenOne(app, MessageOpenMode.ReadingPane);
        PressCtrlTo(app, '2', TheFolderTree, () => app.IsIn(TheFolderTree));
        using var speech = Listen(app);

        app.CrashTheBrowser();

        Assert.Equal("Result: " + Stopped, Assert.Single(speech.TakeOnceQuiet()).ToString());
        Assert.True(app.IsIn(TheFolderTree), "focus went to " + app.FocusedDescription);
        var rendered = app.BodiesRendered;
        PressEnterOn(app, app.Messages[2]);
        app.WaitForABody(rendered);
        CheckInTheMessage(app);
    });

    /// <summary>Nothing on show is lost, so nothing is said, and the message that was loading opens in a new browser.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ACrashWhileAMessageLoadsDoesNotStopItOpening() => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], MessageOpenMode.ReadingPane);
        var loading = StartASlowOpen(app, app.Messages[1]);
        using var speech = Listen(app);

        app.CrashTheBrowser();
        CheckNothingSaid(speech, "the crash");
        var rendered = app.BodiesRendered;
        app.LetGo(loading);
        app.WaitForABody(rendered);

        CheckInTheMessage(app);
        CheckNothingSaid(speech, "the message arriving");
        Assert.Equal(2, app.BrowserStarts);
    });

    /// <summary>It is said once, focus is somewhere the keys work, and Ctrl+4 tries again.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.ReadingPane)]
    [InlineData(MessageOpenMode.Tab)]
    public void ABrowserThatCannotStartIsReportedAndFocusIsNotLost(MessageOpenMode mode) => RunInWindowMode(app =>
    {
        app.ReadInTabs([], mode);
        app.HoldTheBrowserStart().SetException(new InvalidOperationException("no browser"));
        using var speech = Listen(app);

        PressEnterOn(app, app.Messages[1]);
        app.WaitUntil(() => app.IsMessageOpen, "the message did not load");
        app.Settle();

        Assert.Equal("Result: " + CouldNotStart, Assert.Single(speech.TakeOnceQuiet()).ToString());
        if (mode == MessageOpenMode.ReadingPane) Assert.Equal(app.Messages[1], app.FocusedMessage);
        else Assert.True(app.FocusedPane == "Header", "focus is on " + app.FocusedDescription);
        app.PressF6To("the next pane", () => app.FocusedPane == (mode == MessageOpenMode.ReadingPane ? "Header" : "StatusBar"));

        OsInput.PressCtrlKey('4');
        app.Settle();
        Assert.Equal("Result: " + CouldNotStart, Assert.Single(speech.TakeOnceQuiet()).ToString());

        app.LetTheBrowserStart();
        var rendered = app.BodiesRendered;
        OsInput.PressCtrlKey('4');
        app.WaitForABody(rendered);
        CheckInTheMessage(app);
    });

    private static void RunInWindowMode(Action<AppUnderMouse> test) =>
        MouseClickInputTests.Run(test, startsIn: MessageOpenMode.Window);

    /// <summary>Opens the second message, whose page waits until the browser may start. Focus is on its row.</summary>
    private static TaskCompletionSource OpenOneBeforeTheBrowserStarts(AppUnderMouse app)
    {
        app.ReadInTabs([], MessageOpenMode.ReadingPane);
        var start = app.HoldTheBrowserStart();
        PressEnterOn(app, app.Messages[1]);
        app.WaitUntil(() => app.IsMessageOpen, "setup: the message did not load");
        app.Settle();
        return start;
    }

    private static void PressEnterOn(AppUnderMouse app, MailMessageSummary message)
    {
        app.SelectInTheList(message);   // Enter opens the selected row
        app.FocusMessageRow(message);
        app.Settle();
        OsInput.PressKey(OsInput.VK_RETURN);
    }

    private static void CheckInTheMessage(AppUnderMouse app)
    {
        Assert.True(app.BodyHasFocus, "focus is not in the message; it is on " + app.FocusedDescription);
        CheckEndReachesThePage(app);
    }
}

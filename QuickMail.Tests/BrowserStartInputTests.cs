using System;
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

    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("ReadingPane")]
    [InlineData("Tab")]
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

    /// <summary>The message is open, and its text can't have focus yet. The keys wait for it.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("F6")]
    [InlineData("Ctrl+4")]
    public void AKeyThatGoesToTheMessageWaitsForTheBrowser(string key) => RunInWindowMode(app =>
    {
        app.ReadInTabs([], MessageOpenMode.ReadingPane);
        var start = app.HoldTheBrowserStart();
        PressEnterOn(app, app.Messages[1]);
        app.WaitUntil(() => app.IsMessageOpen, "setup: the message did not load");
        if (key == "F6") app.PressF6To("the header fields", () => app.FocusedField == "SubjectField");
        else PressCtrlTo(app, '2', TheFolderTree, () => app.IsIn(TheFolderTree));
        using var speech = Listen(app);

        if (key == "F6") OsInput.PressKey(OsInput.VK_F6);
        else OsInput.PressCtrlKey('4');
        app.Settle();
        var rendered = app.BodiesRendered;
        start.SetResult();
        app.WaitForABody(rendered);

        CheckInTheMessage(app);
        CheckNothingSaid(speech, key);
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

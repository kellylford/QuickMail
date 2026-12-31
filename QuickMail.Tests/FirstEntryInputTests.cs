using System;
using System.Diagnostics;
using QuickMail.Models;
using QuickMail.Views;
using Xunit;
using static QuickMail.Tests.MainWindowPaneKeyInputTests;
using AppUnderMouse = QuickMail.Tests.MouseClickInputTests.AppUnderMouse;

namespace QuickMail.Tests;

/// <summary>
/// The first message in each browser process is gone into in two parts (#1481), with real keys: the page has the keyboard,
/// the browser answers, and then focus goes to the first text. Message windows are in
/// <see cref="MessageWindowFocusInputTests"/>.
/// </summary>
[Collection("WpfTests")]
public class FirstEntryInputTests
{
    /// <summary>The page's own part of the entry has run: it makes the first text focusable to go to it.</summary>
    internal const string HasGoneToTheText = "document.querySelector('[tabindex=\"-1\"]')!==null";

    /// <summary>Only the first message waits, until there is another browser.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.ReadingPane)]
    [InlineData(MessageOpenMode.Tab)]
    public void OnlyTheFirstMessageInABrowserWaitsForIt(MessageOpenMode mode) => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], mode);
        using var speech = Listen(app);
        var answer = app.HoldTheFirstEntry();
        PressEnterOn(app, app.Messages[1]);
        WaitForTheFirstEntry(app, 1);

        Assert.True(app.BodyHasFocus, "the page does not have the keyboard; focus is on " + app.FocusedDescription);
        Assert.True(app.IsOpeningMessageBody, "the entry did not wait.");
        Assert.Equal("false", app.InThePage(HasGoneToTheText));

        answer.SetResult();
        CheckInTheMessage(app);
        Assert.Equal("true", app.InThePage(HasGoneToTheText));
        CheckNothingSaid(speech, "opening the message");

        OsInput.PressKey(OsInput.VK_ESCAPE);
        app.WaitUntil(() => app.FocusedMessage == app.Messages[1], () => "Escape went to " + app.FocusedDescription);
        var rendered = app.BodiesRendered;
        PressEnterOn(app, app.Messages[2]);
        app.WaitForABody(rendered);
        CheckInTheMessage(app);
        Assert.Equal(1, app.FirstEntries);

        app.CrashTheBrowser();
        rendered = app.BodiesRendered;
        OsInput.PressCtrlKey('4');
        app.WaitForABody(rendered);
        CheckInTheMessage(app);
        Assert.Equal(2, app.FirstEntries);
    });

    /// <summary>
    /// The user goes somewhere else before the browser has answered, and stays there. The message is gone into as any other
    /// is after that.
    /// </summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("Ctrl+2")]
    [InlineData("F6")]
    [InlineData("Escape")]
    [InlineData("a click")]
    public void GoingSomewhereElseBeforeTheBrowserAnswersHasTheLastWord(string way) => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], MessageOpenMode.ReadingPane);
        var answer = app.HoldTheFirstEntry();
        PressEnterOn(app, app.Messages[1]);
        WaitForTheFirstEntry(app, 1);
        Assert.True(app.BodyHasFocus, "setup: focus is on " + app.FocusedDescription);

        Func<bool> there;
        switch (way)
        {
            case "Ctrl+2":
                OsInput.PressCtrlKey('2');
                there = () => app.IsIn("the folder tree");
                break;
            case "F6":
                OsInput.PressKey(OsInput.VK_F6);
                there = () => app.IsStatusBarFocused;
                break;
            case "Escape":
                OsInput.PressKey(OsInput.VK_ESCAPE);
                there = () => !app.IsMessageOpen && app.FocusedMessage == app.Messages[1];
                break;
            default:
                app.ClickFolderLabel(app.Inbox);
                there = () => !app.BodyHasFocus && app.FocusedPane is "List" or "Folders";
                break;
        }
        app.WaitUntil(there, () => way + " went to " + app.FocusedDescription);
        app.Settle();
        answer.SetResult();
        app.Settle();

        Assert.True(there(), "the message took focus back; it is on " + app.FocusedDescription);
        if (way is not ("Ctrl+2" or "F6")) return;
        Assert.Equal("false", app.InThePage(HasGoneToTheText));
        PressCtrlTo(app, '4', "the message", () => app.BodyHasFocus && !app.IsOpeningMessageBody);
        CheckInTheMessage(app);
        Assert.Equal(1, app.FirstEntries);
    });

    /// <summary>The browser never says that the page has drawn. The message is gone into all the same.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ABrowserThatNeverAnswersIsNotWaitedForForever() => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], MessageOpenMode.ReadingPane);
        app.HoldTheFirstEntry().SetResult();
        var loading = StartASlowOpen(app, app.Messages[1]);
        PressCtrlTo(app, '2', "the folder tree", () => app.IsIn("the folder tree"));
        var rendered = app.BodiesRendered;
        app.LetGo(loading);
        app.WaitForABody(rendered);
        Assert.Equal(0, app.FirstEntries);
        app.InThePage("window.requestIdleCallback=()=>0");

        var clock = Stopwatch.StartNew();
        OsInput.PressCtrlKey('4');
        app.WaitUntil(() => app.FirstEntries == 1, "the wait did not end");
        Assert.True(clock.Elapsed >= FirstEntry.Limit, $"setup: the browser answered, after {clock.ElapsedMilliseconds} ms.");
        CheckInTheMessage(app);
    });

    // ── Helpers ─────────────────────────────────────────────────────────────

    private static void WaitForTheFirstEntry(AppUnderMouse app, int count)
    {
        app.WaitUntil(() => app.FirstEntries == count, () => "the first message did not wait for the browser; focus is on " + app.FocusedDescription, seconds: 30);
        app.Settle();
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
        app.WaitUntil(() => app.BodyHasFocus && !app.IsOpeningMessageBody, () => "focus is not in the message; it is on " + app.FocusedDescription);
        app.Settle();
        CheckEndReachesThePage(app);
    }
}

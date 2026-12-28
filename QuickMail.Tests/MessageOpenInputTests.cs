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

    // ── While it loads ──────────────────────────────────────────────────────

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

    /// <summary>Anywhere the user goes in the meantime is where they stay. The message shows, and does not take focus.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("F6")]
    [InlineData("Ctrl+2")]
    [InlineData("Ctrl+3")]
    [InlineData("Escape")]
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

        if (key.StartsWith("Ctrl+", StringComparison.Ordinal)) OsInput.PressCtrlKey(key[^1]);
        else OsInput.PressKey(key == "F6" ? OsInput.VK_F6 : OsInput.VK_ESCAPE);
        app.WaitUntil(there, () => key + " went to " + app.FocusedDescription);
        app.Settle();
        LetItOpen(app, loading);

        Assert.True(there(), "the message took focus; it is on " + app.FocusedDescription);
        if (key is "Ctrl+3" or "Escape") CheckDownMoves(app);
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
        LetItOpen(app, loading);

        // In a tab the message covers the row, and focus can't be left there.
        if (mode == MessageOpenMode.Tab)
        {
            app.WaitUntil(() => app.BodyHasFocus && !app.IsOpeningMessageBody, () => "focus was left on " + app.FocusedDescription);
            app.Settle();
            CheckInTheMessage(app);
            return;
        }
        Assert.True(app.FocusedMessage is not null, "focus went to " + app.FocusedDescription);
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

    /// <summary>The page goes and comes back, for a change of view or theme. Focus is where it was, in the message or out of it.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(true)]
    [InlineData(false)]
    public void RenderingTheMessageAgainLeavesFocusWhereItWas(bool inTheMessage) => MouseClickInputTests.Run(app =>
    {
        OpenOne(app, MessageOpenMode.ReadingPane);
        if (!inTheMessage) PressCtrlTo(app, '2', TheFolderTree, () => app.IsIn(TheFolderTree));
        using var speech = Listen(app);
        var rendered = app.BodiesRendered;

        app.RunCommand("view.togglePlainText");
        app.WaitForABody(rendered);

        Assert.Equal("Plain text view on.", Assert.Single(speech.TakeOnceQuiet()).Text);
        if (inTheMessage) CheckInTheMessage(app);
        else Assert.True(app.IsIn(TheFolderTree), "focus went to " + app.FocusedDescription);
    });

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

    private static void CheckInTheMessage(MouseClickInputTests.AppUnderMouse app)
    {
        Assert.True(app.BodyHasFocus, "focus is not in the message; it is on " + app.FocusedDescription);
        CheckEndReachesThePage(app);
    }
}

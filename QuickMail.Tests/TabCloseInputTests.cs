using System.Linq;
using QuickMail.Models;
using Xunit;
using AppUnderMouse = QuickMail.Tests.MouseClickInputTests.AppUnderMouse;

namespace QuickMail.Tests;

/// <summary>
/// Where focus is after a message tab closes, by each way of closing one, and Ctrl+Alt+3 with a tab open (#1489,
/// #1515, #1517). Real keys at a real window, and each test ends with a key doing its work from where focus is.
/// Keys that close a tab are pressed in a header field, not the page: a command relayed out of the page looks
/// through the Application's windows, which belong to another thread in this harness.
/// </summary>
[Collection("WpfTests")]
public class TabCloseInputTests
{
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.Tab, 0, 1)]
    [InlineData(MessageOpenMode.Tab, 1, 2)]
    [InlineData(MessageOpenMode.Tab, 2, 1)]
    [InlineData(MessageOpenMode.ReadingPane, 0, 1)]
    [InlineData(MessageOpenMode.ReadingPane, 1, 2)]
    [InlineData(MessageOpenMode.ReadingPane, 2, 1)]
    public void CtrlWGoesToTheMessageNowShowing(MessageOpenMode mode, int closed, int shown)
    {
        MouseClickInputTests.Run(app =>
        {
            var open = OpenThree(app, mode, closed);
            var rendered = app.BodiesRendered;

            OsInput.PressCtrlKey(OsInput.VK_W);

            app.WaitForABody(rendered);
            CheckReading(app, open[shown]);
        });
    }

    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.Tab, 0, 1)]
    [InlineData(MessageOpenMode.Tab, 1, 2)]
    [InlineData(MessageOpenMode.Tab, 2, 1)]
    [InlineData(MessageOpenMode.ReadingPane, 1, 2)]
    public void DeleteInTheTabListThenEscapeGoesToTheMessageNowShowing(MessageOpenMode mode, int closed, int shown)
    {
        MouseClickInputTests.Run(app =>
        {
            var open = OpenThree(app, mode, closed);

            CloseTheActiveTabFromTheTabList(app);
            Assert.True(app.IsTabListFocused, "closing a tab took focus out of the tab list.");
            var rendered = app.BodiesRendered;
            OsInput.PressKey(OsInput.VK_ESCAPE);

            app.WaitUntil(() => app.BodyHasFocus, () => "focus is not in the message; it is on " + app.FocusedDescription);
            app.Settle();
            Assert.Equal(rendered, app.BodiesRendered);   // it was shown behind the tab list, and is not loaded again
            CheckReading(app, open[shown]);
        });
    }

    /// <summary>In reading-pane mode another row can be selected while the tab is open: focus goes to the closed
    /// message's row, not that one.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.Tab, false)]
    [InlineData(MessageOpenMode.Tab, true)]
    [InlineData(MessageOpenMode.ReadingPane, false)]
    [InlineData(MessageOpenMode.ReadingPane, true)]
    public void ClosingTheOnlyTabGoesToItsRow(MessageOpenMode mode, bool fromTheTabList)
    {
        MouseClickInputTests.Run(app =>
        {
            app.OpenInTabs(mode, app.Messages[1]);
            if (mode == MessageOpenMode.ReadingPane) app.SelectInTheList(app.Messages[3]);
            app.FocusAHeaderField();
            app.Settle();

            CloseTheOnlyTab(app, mode, fromTheTabList);

            app.WaitUntil(() => app.FocusedMessage == app.Messages[1],
                          () => "focus is not on the closed message's row; it is on " + app.FocusedDescription);
            app.Settle();
            CheckDownMoves(app);
        });
    }

    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.Tab, false)]
    [InlineData(MessageOpenMode.Tab, true)]
    [InlineData(MessageOpenMode.ReadingPane, false)]
    [InlineData(MessageOpenMode.ReadingPane, true)]
    public void ClosingTheOnlyTabOverAnEmptyListLeavesTheKeysWorking(MessageOpenMode mode, bool fromTheTabList)
    {
        MouseClickInputTests.Run(app =>
        {
            app.OpenInTabs(mode, app.Messages[0]);
            app.EmptyTheList();
            app.FocusAHeaderField();
            app.Settle();

            CloseTheOnlyTab(app, mode, fromTheTabList);

            app.WaitUntil(() => app.IsMessageListItselfFocused, () => "focus is not on the empty list; it is on " + app.FocusedDescription);
            app.Settle();
            OsInput.PressKey(OsInput.VK_F6);
            app.WaitUntil(() => app.IsAControlFocused && !app.IsMessageListItselfFocused,
                          () => "F6 did nothing; focus is on " + app.FocusedDescription);
        });
    }

    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ClosingTheOnlyTabInConversationsGoesToTheTree()
    {
        MouseClickInputTests.Run(app =>
        {
            app.OpenInTabs(MessageOpenMode.Tab, app.Messages[1]);
            app.ShowConversations();
            app.Settle();   // the change of view puts focus back in the page
            app.FocusAHeaderField();
            app.Settle();

            OsInput.PressCtrlKey(OsInput.VK_W);

            app.WaitUntil(() => app.FocusedConversationIndex >= 0, () => "focus is not in the tree; it is on " + app.FocusedDescription);
            app.Settle();
            var from = app.FocusedConversationIndex;
            OsInput.PressKey(OsInput.VK_DOWN);
            app.WaitUntil(() => app.FocusedConversationIndex >= 0 && app.FocusedConversationIndex != from,
                          () => "Down did nothing; focus is on " + app.FocusedDescription);
        });
    }

    /// <summary>A grouped view keeps its own selection, which is on the last message opened, not the one that closes.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ClosingTheOnlyTabInConversationsGoesToItsConversation()
    {
        MouseClickInputTests.Run(app =>
        {
            app.OpenInTabs(MessageOpenMode.Tab, app.Messages[2]);
            app.ShowConversations();
            app.Settle();
            app.FocusAHeaderField();
            app.Settle();
            Assert.NotEqual(app.ConversationIndexOf(app.Messages[2]), app.SelectedConversationIndex);

            OsInput.PressCtrlKey(OsInput.VK_W);

            app.WaitUntil(() => app.FocusedConversationIndex == app.ConversationIndexOf(app.Messages[2]),
                          () => "focus is not on the closed message's conversation; it is on " + app.FocusedDescription);
        });
    }

    /// <summary>Someone who goes to another pane while the next message loads stays there.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("the folder tree")]
    [InlineData("the tab strip")]
    [InlineData("another window")]
    public void FocusIsNotTakenFromSomeoneWhoHasMovedOn(string to)
    {
        MouseClickInputTests.Run(app =>
        {
            var open = OpenThree(app, MessageOpenMode.Tab, 1);
            var rendered = app.BodiesRendered;

            app.CloseActiveTabAndGoTo(to);

            app.WaitUntil(() => app.BodiesRendered > rendered, "the next message was not shown");
            app.Settle();
            Assert.Contains("*" + open[2].Subject, app.Tabs);
            Assert.True(app.IsIn(to), "focus was taken from " + to + "; it is on " + app.FocusedDescription);
        });
    }

    /// <summary>The same when the change of tab came from the tab list, where focus says nothing about where the user
    /// is until the list has closed.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ASlowMessageChosenInTheTabListDoesNotTakeFocusFromTheFolderTree()
    {
        MouseClickInputTests.Run(app =>
        {
            var open = OpenThree(app, MessageOpenMode.Tab, 1);
            var loading = app.HoldTheLoadOf(open[2]);
            OsInput.PressKeyWith(OsInput.VK_OEM_3, ctrl: true, shift: true);
            app.WaitUntil(() => app.IsTabListFocused, () => "setup: the tab list did not open; focus is on " + app.FocusedDescription);
            app.Settle();
            OsInput.PressKey(OsInput.VK_DOWN);
            app.Settle();
            OsInput.PressKey(OsInput.VK_RETURN);
            app.WaitUntil(() => app.Tabs.Contains("*" + open[2].Subject, System.StringComparison.Ordinal), () => "setup: the tabs are " + app.Tabs);
            app.Settle();
            Assert.False(app.IsMessageOpen, "setup: the message did not wait.");
            app.FocusFolder(app.Inbox);
            app.Settle();

            var rendered = app.BodiesRendered;
            loading.SetResult();

            app.WaitUntil(() => app.BodiesRendered > rendered, "the message was not shown");
            app.Settle();
            Assert.True(app.IsIn("the folder tree"), "focus was taken from the folder tree; it is on " + app.FocusedDescription);
        });
    }

    /// <summary>A menu open when the message arrives keeps focus, and gives it back to a list row the message now covers.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ClosingAMenuOpenedWhileAMessageLoadedGoesToTheMessage()
    {
        MouseClickInputTests.Run(app =>
        {
            app.OpenInTabs(MessageOpenMode.Tab, app.Messages[1]);
            OsInput.PressCtrlAltKey(OsInput.VK_3);
            app.WaitUntil(() => app.FocusedMessage == app.Messages[1], () => "setup: focus is on " + app.FocusedDescription);
            app.Settle();
            var loading = app.HoldTheLoadOf(app.Messages[1]);
            OsInput.PressCtrlKey(OsInput.VK_2);
            app.Settle();
            OsInput.PressAltKey(OsInput.VK_M);
            app.WaitUntil(() => app.IsAMenuOpen, () => "setup: Alt+M opened no menu; focus is on " + app.FocusedDescription);
            app.Settle();

            var rendered = app.BodiesRendered;
            loading.SetResult();
            app.WaitUntil(() => app.BodiesRendered > rendered, "the message was not shown");
            app.Settle();
            Assert.True(app.IsAMenuOpen, "the message took focus out of the menu; it is on " + app.FocusedDescription);
            OsInput.PressKey(OsInput.VK_ESCAPE);
            app.Settle();
            OsInput.PressKey(OsInput.VK_ESCAPE);

            app.WaitUntil(() => app.BodyHasFocus, () => "focus is not in the message; it is on " + app.FocusedDescription);
            CheckReading(app, app.Messages[1]);
        });
    }

    /// <summary>The close button takes focus when it is clicked and goes with its tab, active or not.</summary>
    [StaTheory(Skip = InputTests.MouseSkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.Tab, true)]
    [InlineData(MessageOpenMode.Tab, false)]
    [InlineData(MessageOpenMode.ReadingPane, true)]
    [InlineData(MessageOpenMode.ReadingPane, false)]
    public void TheCloseButtonGoesToTheMessageNowShowing(MessageOpenMode mode, bool activeTab)
    {
        MouseClickInputTests.Run(app =>
        {
            var open = OpenThree(app, mode, 2);
            var rendered = app.BodiesRendered;

            app.ClickCloseOnTab(open[activeTab ? 2 : 0]);

            if (activeTab) app.WaitForABody(rendered);
            app.Settle();
            CheckReading(app, open[activeTab ? 1 : 2]);
        });
    }

    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(false)]
    [InlineData(true)]
    public void CtrlAltThreeGoesToTheListAndLeavesTheTabOpen(bool emptyList)
    {
        MouseClickInputTests.Run(app =>
        {
            app.OpenInTabs(MessageOpenMode.Tab, app.Messages[1]);
            if (emptyList) app.EmptyTheList();
            app.Settle();
            Assert.True(app.BodyHasFocus, "setup: focus is not in the message; it is on " + app.FocusedDescription);

            OsInput.PressCtrlAltKey(OsInput.VK_3);

            app.WaitUntil(() => emptyList ? app.IsMessageListItselfFocused : app.FocusedMessage == app.Messages[1],
                          () => "Ctrl+Alt+3 did not go to the list; focus is on " + app.FocusedDescription);
            app.Settle();
            Assert.Equal("*Messages, " + app.Messages[1].Subject, app.Tabs);
            if (!emptyList) CheckDownMoves(app);

            var rendered = app.BodiesRendered;
            OsInput.PressCtrlKey(OsInput.VK_2);
            app.WaitForABody(rendered);
            CheckReading(app, app.Messages[1]);
        });
    }

    /// <summary>Opens three messages in tabs, goes to one of them, and puts focus in its header.</summary>
    private static MailMessageSummary[] OpenThree(AppUnderMouse app, MessageOpenMode mode, int active)
    {
        MailMessageSummary[] open = [app.Messages[0], app.Messages[2], app.Messages[3]];
        app.OpenInTabs(mode, open);
        app.GoToTab(open[active]);
        app.FocusAHeaderField();
        app.Settle();
        return open;
    }

    private static void CloseTheActiveTabFromTheTabList(AppUnderMouse app)
    {
        var tabs = app.Tabs;
        OsInput.PressKeyWith(OsInput.VK_OEM_3, ctrl: true, shift: true);
        app.WaitUntil(() => app.IsTabListFocused, () => "setup: the tab list did not open; focus is on " + app.FocusedDescription);
        app.Settle();
        OsInput.PressKey(OsInput.VK_DELETE);
        app.WaitUntil(() => app.Tabs != tabs, "Delete in the tab list closed nothing");
        app.Settle();
    }

    private static void CloseTheOnlyTab(AppUnderMouse app, MessageOpenMode mode, bool fromTheTabList)
    {
        if (!fromTheTabList)
        {
            OsInput.PressCtrlKey(OsInput.VK_W);
            return;
        }
        CloseTheActiveTabFromTheTabList(app);
        // With no tab left, in reading-pane mode, the tab list closes by itself.
        Assert.Equal(mode == MessageOpenMode.Tab, app.IsTabListFocused);
        if (mode == MessageOpenMode.Tab) OsInput.PressKey(OsInput.VK_ESCAPE);
    }

    /// <summary>The message is on show with focus in its page, and F6 goes on from the page to the status bar.</summary>
    private static void CheckReading(AppUnderMouse app, MailMessageSummary message)
    {
        Assert.True(app.IsMessageOpen, "no message is open.");
        Assert.Contains("*" + message.Subject, app.Tabs);
        Assert.True(app.BodyHasFocus, "focus is not in the message; it is on " + app.FocusedDescription);
        OsInput.PressKey(OsInput.VK_F6);
        app.WaitUntil(() => app.IsStatusBarFocused, () => "F6 did not go to the status bar; focus is on " + app.FocusedDescription);
    }

    private static void CheckDownMoves(AppUnderMouse app)
    {
        var from = app.FocusedMessage;
        OsInput.PressKey(OsInput.VK_DOWN);
        app.WaitUntil(() => app.FocusedMessage is { } now && now != from, () => "Down did nothing; focus is on " + app.FocusedDescription);
    }
}

using System.Linq;
using QuickMail.Models;
using QuickMail.Views;
using Xunit;
using AppUnderMouse = QuickMail.Tests.MouseClickInputTests.AppUnderMouse;

namespace QuickMail.Tests;

/// <summary>
/// Where focus is after a message tab closes, by each way of closing one, and Ctrl+Alt+3 with a tab open (#1489,
/// #1515, #1517). Real keys at a real window, and each test ends with a key doing its work from where focus is.
/// Most press their keys in a header field. <see cref="CtrlWClosesTheMessageBeingReadAndLeavesTheTabBehindIt"/> and
/// <see cref="ClosingTheTabBehindTheMessageBeingReadLeavesThatMessage"/> press them in the page, where a reader is.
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

    /// <summary>Ctrl+F4 closes what Ctrl+W does: the tab being read, or the message in the reading pane.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.Tab)]
    [InlineData(MessageOpenMode.ReadingPane)]
    public void CtrlF4ClosesTheTabBeingRead(MessageOpenMode mode)
    {
        MouseClickInputTests.Run(app =>
        {
            var open = OpenThree(app, mode, 1);
            var rendered = app.BodiesRendered;

            OsInput.PressCtrlKey(OsInput.VK_F4);

            app.WaitForABody(rendered);
            CheckReading(app, open[2]);
            Assert.False(app.HasTabOf(open[1]), "Ctrl+F4 left the tab open.");
            Assert.True(app.HasTabOf(open[0]), "Ctrl+F4 closed another tab.");
        });
    }

    /// <summary>A command the user gives Ctrl+F4 comes first, in the page as well.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ACommandGivenCtrlF4RunsInsteadOfClosingTheTab()
    {
        MouseClickInputTests.Run(app =>
        {
            var open = OpenThree(app, MessageOpenMode.Tab, 1);
            app.GiveACommandTheKey(System.Windows.Input.Key.F4, System.Windows.Input.ModifierKeys.Control);

            OsInput.PressCtrlKey(OsInput.VK_F4);

            app.WaitUntil(() => app.TimesTheCommandRan > 0, "Ctrl+F4 did not run the command it was given");
            app.Settle();
            Assert.Equal(1, app.TimesTheCommandRan);
            Assert.True(app.HasTabOf(open[1]), "Ctrl+F4 closed the tab as well.");
        });
    }

    /// <summary>In the reading pane it closes the message, and from the list too, where the page has no part in it.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(true)]
    [InlineData(false)]
    public void CtrlF4ClosesTheMessageBeingReadAndLeavesTheTabBehindIt(bool fromThePage)
    {
        MouseClickInputTests.Run(app =>
        {
            app.OpenInTabs(MessageOpenMode.ReadingPane, app.Messages[1]);
            app.OpenMessageWithItsBody(app.Messages[3]);
            if (fromThePage) app.ClickInTheMessageBody();
            else OsInput.PressCtrlKey(OsInput.VK_3);
            app.Settle();
            Assert.Equal(fromThePage, app.BodyHasFocus);

            OsInput.PressCtrlKey(OsInput.VK_F4);

            app.WaitUntil(() => !app.IsMessageOpen, "Ctrl+F4 did not close the message");
            app.WaitUntil(() => app.FocusedMessage == app.Messages[3],
                          () => "focus is not on the closed message's row; it is on " + app.FocusedDescription);
            Assert.True(app.HasTabOf(app.Messages[1]), "the tab behind the message closed.");
            CheckDownMoves(app);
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

            var before = app.BodiesRendered;
            CloseTheActiveTabFromTheTabList(app);
            Assert.True(app.IsTabListFocused, "closing a tab took focus out of the tab list.");
            app.WaitUntil(() => app.BodiesRendered > before, "the next message was not shown behind the tab list");
            app.Settle();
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

    /// <summary>In reading-pane mode a message opened from the list shows in place of the tab's. Ctrl+W closes the
    /// one being read, and the tab only once it is the one on show or nothing is.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void CtrlWClosesTheMessageBeingReadAndLeavesTheTabBehindIt()
    {
        MouseClickInputTests.Run(app =>
        {
            app.OpenInTabs(MessageOpenMode.ReadingPane, app.Messages[1]);
            app.OpenMessageWithItsBody(app.Messages[3]);
            app.ClickInTheMessageBody();
            app.Settle();

            OsInput.PressCtrlKey(OsInput.VK_W);

            app.WaitUntil(() => app.FocusedMessage == app.Messages[3],
                          () => "focus is not on the closed message's row; it is on " + app.FocusedDescription);
            app.Settle();
            Assert.False(app.IsMessageOpen);
            Assert.True(app.HasTabOf(app.Messages[1]), "the tab behind the message closed.");
            CheckDownMoves(app);

            // The tab can be gone to, and closed, as before.
            var rendered = app.BodiesRendered;
            ShowTheOnlyTabFromTheStrip(app);
            app.WaitUntil(() => app.BodiesRendered > rendered && app.BodyHasFocus,
                          () => "Enter in the strip did not go to the tab's message; focus is on " + app.FocusedDescription);
            app.Settle();
            OsInput.PressCtrlKey(OsInput.VK_W);
            app.WaitUntil(() => !app.HasTabOf(app.Messages[1]), "Ctrl+W in the tab's message did not close the tab");
        });
    }

    /// <summary>A tab closed from the tab list behind a message opened from the list leaves that message on show,
    /// with another tab to go to or none.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(false)]
    [InlineData(true)]
    public void ClosingTheTabBehindTheMessageBeingReadLeavesThatMessage(bool anotherTab)
    {
        MouseClickInputTests.Run(app =>
        {
            if (anotherTab) app.OpenInTabs(MessageOpenMode.ReadingPane, app.Messages[0], app.Messages[1]);
            else app.OpenInTabs(MessageOpenMode.ReadingPane, app.Messages[1]);
            app.OpenMessageWithItsBody(app.Messages[3]);
            app.ClickInTheMessageBody();
            app.Settle();
            var rendered = app.BodiesRendered;

            OsInput.PressKeyWith(OsInput.VK_OEM_3, ctrl: true, shift: true);
            app.WaitUntil(() => app.IsTabListFocused, () => "setup: the tab list did not open; focus is on " + app.FocusedDescription);
            app.Settle();
            if (anotherTab) OsInput.PressKey(OsInput.VK_END);
            app.Settle();
            OsInput.PressKey(OsInput.VK_DELETE);
            app.WaitUntil(() => !app.HasTabOf(app.Messages[1]), () => "Delete did not close the tab: " + app.Tabs);
            app.Settle();
            if (app.IsTabListFocused) OsInput.PressKey(OsInput.VK_ESCAPE);

            app.WaitUntil(() => app.BodyHasFocus, () => "focus is not in the message; it is on " + app.FocusedDescription);
            app.Settle();
            Assert.True(app.IsMessageOpen, "the message being read closed with the tab.");
            Assert.Equal(rendered, app.BodiesRendered);
            Assert.False(app.HasTabOf(app.Messages[1]));

            OsInput.PressCtrlKey(OsInput.VK_W);
            app.WaitUntil(() => app.FocusedMessage == app.Messages[3],
                          () => "Ctrl+W did not close the message being read; focus is on " + app.FocusedDescription);
            Assert.Equal(anotherTab, app.HasTabOf(app.Messages[0]));
        });
    }

    /// <summary>With a message from the list on show no tab is active. The strip still works: Enter shows the tab the
    /// user is on, and so does Enter in the tab list.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(false)]
    [InlineData(true)]
    public void ATabBehindTheMessageBeingReadCanBeGoneTo(bool fromTheTabList)
    {
        MouseClickInputTests.Run(app =>
        {
            app.OpenInTabs(MessageOpenMode.ReadingPane, app.Messages[1]);
            app.OpenMessageWithItsBody(app.Messages[3]);
            app.FocusAHeaderField();
            app.Settle();
            var rendered = app.BodiesRendered;

            if (fromTheTabList)
            {
                OsInput.PressKeyWith(OsInput.VK_OEM_3, ctrl: true, shift: true);
                app.WaitUntil(() => app.IsTabListFocused, () => "setup: the tab list did not open; focus is on " + app.FocusedDescription);
            }
            else
            {
                app.RunCommand("view.focusTabs");
            }
            app.Settle();
            OsInput.PressKey(OsInput.VK_RETURN);

            app.WaitUntil(() => app.BodiesRendered > rendered && app.BodyHasFocus,
                          () => "Enter did not go to the tab's message; focus is on " + app.FocusedDescription);
            app.Settle();
            CheckReading(app, app.Messages[1]);
        });
    }

    /// <summary>In Tab mode, from the Messages tab reached with the arrow keys, the message list can be gone to and
    /// stays on show.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void CtrlAltThreeFromTheMessagesTabInTheStripGoesToTheList()
    {
        MouseClickInputTests.Run(app =>
        {
            app.OpenInTabs(MessageOpenMode.Tab, app.Messages[1]);
            app.FocusTheActiveTab();
            app.Settle();
            OsInput.PressKey(OsInput.VK_LEFT);
            app.WaitUntil(() => app.FocusedTab == "Messages", () => "setup: Left did not go to the Messages tab; focus is on " + app.FocusedDescription);
            app.Settle();
            Assert.True(app.IsMessageOpen, "arrowing along the strip took the message away.");

            OsInput.PressCtrlAltKey(OsInput.VK_3);

            app.WaitUntil(() => app.FocusedMessage == app.Messages[1], () => "focus is not in the list; it is on " + app.FocusedDescription);
            app.Settle();
            Assert.Contains("*Messages", app.Tabs);
            Assert.False(app.IsMessageOpen);
            CheckDownMoves(app);
        });
    }

    /// <summary>Move Tab Left acts each time on the tab the user went to in the strip, and stays on it.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void MoveTabLeftTwiceMovesTheTabTheArrowKeysWentTo()
    {
        MouseClickInputTests.Run(app =>
        {
            var open = OpenThree(app, MessageOpenMode.ReadingPane, 0);
            app.FocusTheActiveTab();
            app.Settle();
            for (var i = 0; i < 6 && app.FocusedTab != open[2].Subject; i++) { OsInput.PressKey(OsInput.VK_RIGHT); app.Settle(); }
            Assert.Equal(open[2].Subject, app.FocusedTab);

            app.RunCommand("tabs.moveLeft");
            app.Settle();
            Assert.Equal(open[2].Subject, app.FocusedTab);
            app.RunCommand("tabs.moveLeft");
            app.Settle();

            Assert.Equal(open[2].Subject, app.FocusedTab);
            Assert.StartsWith(open[2].Subject + ", ", app.Tabs);
            Assert.True(app.IsMessageOpen);
        });
    }

    /// <summary>Closing the only tab from the strip, behind a message opened from the list, goes back to the message.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void CtrlWOnTheStripWithNoTabActiveGoesBackToTheMessage()
    {
        MouseClickInputTests.Run(app =>
        {
            app.OpenInTabs(MessageOpenMode.ReadingPane, app.Messages[1]);
            app.OpenMessageWithItsBody(app.Messages[3]);
            app.ClickInTheMessageBody();
            app.Settle();
            app.RunCommand("view.focusTabs");
            app.Settle();

            OsInput.PressCtrlKey(OsInput.VK_W);

            app.WaitUntil(() => !app.HasTabOf(app.Messages[1]), "Ctrl+W did not close the tab");
            app.WaitUntil(() => app.BodyHasFocus, () => "focus is not in the message; it is on " + app.FocusedDescription);
            app.Settle();
            Assert.True(app.IsMessageOpen, "the message being read closed with the tab.");
            app.FocusAHeaderField();
            app.Settle();
            OsInput.PressCtrlKey(OsInput.VK_W);
            app.WaitUntil(() => app.FocusedMessage == app.Messages[3], () => "focus is not on the message's row; it is on " + app.FocusedDescription);
            CheckDownMoves(app);
        });
    }

    /// <summary>After arrowing along the strip and leaving it without choosing a tab, Ctrl+W closes the message being
    /// read, not the tab the arrow keys went to (#1523).</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.Tab)]
    [InlineData(MessageOpenMode.ReadingPane)]
    public void LeavingTheStripWithoutChoosingATabKeepsTheOneOnShow(MessageOpenMode mode)
    {
        MouseClickInputTests.Run(app =>
        {
            var open = OpenThree(app, mode, 2);
            app.FocusTheActiveTab();
            app.Settle();
            OsInput.PressKey(OsInput.VK_LEFT);
            app.WaitUntil(() => app.FocusedTab == open[1].Subject, () => "setup: Left did not go to the tab before; focus is on " + app.FocusedDescription);
            app.Settle();

            app.ClickInTheMessageBody();
            app.WaitUntil(() => app.Tabs.Contains("*" + open[2].Subject, System.StringComparison.Ordinal),
                          () => "the tab on show is not the active one: " + app.Tabs);
            app.FocusAHeaderField();
            app.Settle();
            OsInput.PressCtrlKey(OsInput.VK_W);

            app.WaitUntil(() => !app.HasTabOf(open[2]), () => "Ctrl+W did not close the tab being read: " + app.Tabs);
            Assert.True(app.HasTabOf(open[1]));
        });
    }

    /// <summary>After Escape in reading-pane mode the tab stays open, and the strip goes back to it.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ATabWhoseMessageWasClosedWithEscapeCanBeGoneBackTo()
    {
        MouseClickInputTests.Run(app =>
        {
            app.OpenInTabs(MessageOpenMode.ReadingPane, app.Messages[1]);
            app.FocusAHeaderField();
            app.Settle();
            OsInput.PressKey(OsInput.VK_ESCAPE);
            app.WaitUntil(() => app.FocusedMessage == app.Messages[1], () => "Escape did not go to the list; focus is on " + app.FocusedDescription);
            app.Settle();
            var rendered = app.BodiesRendered;

            ShowTheOnlyTabFromTheStrip(app);

            app.WaitUntil(() => app.BodiesRendered > rendered && app.BodyHasFocus, () => "Enter in the strip did not show the tab's message; focus is on " + app.FocusedDescription);
            app.Settle();
            CheckReading(app, app.Messages[1]);
        });
    }

    /// <summary>The arrow keys go along the strip without showing a tab's message. Ctrl+W there closes the tab
    /// the user is on, not the message still on show.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.Tab)]
    [InlineData(MessageOpenMode.ReadingPane)]
    public void CtrlWOnTheStripClosesTheTabTheArrowKeysWentTo(MessageOpenMode mode)
    {
        MouseClickInputTests.Run(app =>
        {
            var open = OpenThree(app, mode, 2);
            app.FocusTheActiveTab();
            app.Settle();
            OsInput.PressKey(OsInput.VK_LEFT);
            app.WaitUntil(() => app.FocusedTab == open[1].Subject, () => "setup: Left did not go to the tab before; focus is on " + app.FocusedDescription);
            app.Settle();

            OsInput.PressCtrlKey(OsInput.VK_W);

            app.WaitUntil(() => !app.HasTabOf(open[1]), () => "Ctrl+W did not close the tab: " + app.Tabs);
            app.WaitUntil(() => app.BodyHasFocus, () => "focus is not in the message; it is on " + app.FocusedDescription);
            app.Settle();
            Assert.True(app.HasTabOf(open[2]));
            CheckReading(app, open[2]);
        });
    }

    /// <summary>The strip's keys are said on arrival, and not again at each arrow key.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void TheStripsKeysAreSaidOnArrivalOnly()
    {
        MouseClickInputTests.Run(app =>
        {
            var open = OpenThree(app, MessageOpenMode.Tab, 2);
            var hints = 0;
            app.On(() => AccessibilityHelper.AnnouncementObserver = (text, _) =>
            {
                if (text.StartsWith("Ctrl+Tab for next tab", StringComparison.Ordinal)) hints++;
            });
            try
            {
                app.FocusTheActiveTab();
                app.Settle();
                Assert.Equal(1, app.On(() => hints));

                // Each tab's close button is a stop too, so three presses are at least two tabs' stops.
                for (var i = 0; i < 3; i++)
                {
                    OsInput.PressKey(OsInput.VK_LEFT);
                    app.Settle();
                }
                Assert.True(app.IsIn("the tab strip"), "setup: the arrow keys left the strip; focus is on " + app.FocusedDescription);
                Assert.NotEqual(open[2].Subject, app.FocusedTab);
                Assert.Equal(1, app.On(() => hints));

                app.FocusAHeaderField();
                app.FocusTheActiveTab();
                app.Settle();
                Assert.Equal(2, app.On(() => hints));

                // The tab on show closes, and the strip has focus for a moment on the way to the next message.
                OsInput.PressCtrlKey('W');
                app.WaitUntil(() => !app.Tabs.Contains(open[2].Subject, StringComparison.Ordinal), () => "Ctrl+W did not close the tab: " + app.Tabs);
                app.Settle();
                Assert.Equal(2, app.On(() => hints));
            }
            finally
            {
                app.On(() => AccessibilityHelper.AnnouncementObserver = null);
            }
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
            var loading = app.HoldTheLoadOf(open[2]);
            app.ClickInTheMessageBody();
            OsInput.PressCtrlKey('W');
            app.WaitUntil(() => app.Tabs.Contains("*" + open[2].Subject, StringComparison.Ordinal), () => "the tab did not close; the tabs are " + app.Tabs);
            app.Settle();
            if (to == "another window") app.TypeInAnotherWindow();
            else if (to == "the tab strip") app.StartCommand("view.focusTabs");   // with a message selected, its key is Create Rule's
            else OsInput.PressCtrlKey('2');
            app.WaitUntil(() => app.IsIn(to), () => "setup: focus is on " + app.FocusedDescription);
            app.Settle();

            var rendered = app.BodiesRendered;
            loading.SetResult();
            app.WaitUntil(() => app.BodiesRendered > rendered, "the next message was not shown");
            app.Settle();
            Assert.True(app.IsIn(to), "focus was taken from " + to + "; it is on " + app.FocusedDescription);
        });
    }

    /// <summary>
    /// The same after a return to the message was asked for, as the tab list asks for one when it closes. The message
    /// arriving is no reason to go through with that either.
    /// </summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void AMessageThatArrivesAfterTheUserHasMovedOnBringsBackNoOlderReturn()
    {
        MouseClickInputTests.Run(app =>
        {
            var open = OpenThree(app, MessageOpenMode.Tab, 1);
            var loading = app.HoldTheLoadOf(open[2]);
            app.ClickInTheMessageBody();
            OsInput.PressKeyWith(OsInput.VK_OEM_3, ctrl: true, shift: true);
            app.WaitUntil(() => app.IsTabListFocused, () => "setup: the tab list did not open; focus is on " + app.FocusedDescription);
            app.Settle();
            OsInput.PressKey(OsInput.VK_DELETE);
            app.WaitUntil(() => app.Tabs.Contains("*" + open[2].Subject, StringComparison.Ordinal), () => "setup: the tabs are " + app.Tabs);
            OsInput.PressKey(OsInput.VK_ESCAPE);
            app.WaitUntil(() => app.IsMainWindowActive, () => "setup: the tab list did not close");
            app.Settle();
            OsInput.PressCtrlKey('2');
            app.WaitUntil(() => app.IsIn("the folder tree"), () => "setup: focus is on " + app.FocusedDescription);
            app.Settle();

            var before = app.BodyEntries;
            var rendered = app.BodiesRendered;
            loading.SetResult();
            app.WaitUntil(() => app.BodiesRendered > rendered, "the message was not shown");
            app.Settle();
            Assert.True(app.IsIn("the folder tree"), "focus was taken from the folder tree; it is on " + app.FocusedDescription);
            Assert.Equal(before, app.BodyEntries);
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
            OsInput.PressKey(OsInput.VK_END);
            app.Settle();
            OsInput.PressKey(OsInput.VK_RETURN);
            app.WaitUntil(() => app.Tabs.Contains("*" + open[2].Subject, System.StringComparison.Ordinal), () => "setup: the tabs are " + app.Tabs);
            app.Settle();
            Assert.False(app.IsMessageOpen, "setup: the message did not wait.");
            OsInput.PressCtrlKey('2');
            app.WaitUntil(() => app.IsIn("the folder tree"), () => "setup: focus is on " + app.FocusedDescription);
            app.Settle();

            var rendered = app.BodiesRendered;
            loading.SetResult();

            app.WaitUntil(() => app.BodiesRendered > rendered, "the message was not shown");
            app.Settle();
            Assert.True(app.IsIn("the folder tree"), "focus was taken from the folder tree; it is on " + app.FocusedDescription);
        });
    }

    /// <summary>A message that arrives while the tab list is open can't take focus. Closing the list opens it, once,
    /// with nothing changed in the list. Left to Windows, the page had the keyboard but had never been opened, and
    /// JAWS stayed at its last line.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(false)]
    [InlineData(true)]
    public void AMessageThatArrivesBehindTheTabListIsOpenedWhenTheListCloses(bool goneToTheFolderTree)
    {
        MouseClickInputTests.Run(app =>
        {
            var open = OpenThree(app, MessageOpenMode.Tab, 1);
            var loading = app.HoldTheLoadOf(open[2]);
            app.ClickInTheMessageBody();
            OsInput.PressCtrlKey('W');
            app.WaitUntil(() => app.Tabs.Contains("*" + open[2].Subject, StringComparison.Ordinal), () => "the tab did not close; the tabs are " + app.Tabs);
            app.Settle();
            Assert.False(app.IsMessageOpen, "setup: the message did not wait.");
            if (goneToTheFolderTree)
            {
                OsInput.PressCtrlKey('2');
                app.WaitUntil(() => app.IsIn("the folder tree"), () => "setup: focus is on " + app.FocusedDescription);
                app.Settle();
            }
            OsInput.PressKeyWith(OsInput.VK_OEM_3, ctrl: true, shift: true);
            app.WaitUntil(() => app.IsTabListFocused, () => "setup: the tab list did not open; focus is on " + app.FocusedDescription);
            app.Settle();

            var before = app.BodyEntries;
            var rendered = app.BodiesRendered;
            loading.SetResult();
            app.WaitUntil(() => app.BodiesRendered > rendered, "the message was not shown");
            app.Settle();
            Assert.True(app.IsTabListFocused, "the message took focus out of the tab list; it is on " + app.FocusedDescription);
            Assert.Equal(before, app.BodyEntries);
            OsInput.PressKey(OsInput.VK_ESCAPE);

            if (!goneToTheFolderTree)
                app.WaitUntil(() => app.BodyEntries > before, () => "the message was not opened; focus is on " + app.FocusedDescription);
            app.Settle();
            Assert.Equal(before + (goneToTheFolderTree ? 0 : 1), app.BodyEntries);
            if (goneToTheFolderTree)
                Assert.True(app.IsIn("the folder tree"), "focus was taken from the folder tree; it is on " + app.FocusedDescription);
            else
                CheckReading(app, open[2]);
        });
    }

    /// <summary>The list closed before the message arrived: it opens when it does, once.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void AMessageThatArrivesAfterTheTabListClosesIsOpened()
    {
        MouseClickInputTests.Run(app =>
        {
            var open = OpenThree(app, MessageOpenMode.Tab, 1);
            var loading = app.HoldTheLoadOf(open[2]);
            app.ClickInTheMessageBody();
            OsInput.PressCtrlKey('W');
            app.WaitUntil(() => app.Tabs.Contains("*" + open[2].Subject, StringComparison.Ordinal), () => "the tab did not close; the tabs are " + app.Tabs);
            app.Settle();
            OsInput.PressKeyWith(OsInput.VK_OEM_3, ctrl: true, shift: true);
            app.WaitUntil(() => app.IsTabListFocused, () => "setup: the tab list did not open; focus is on " + app.FocusedDescription);
            app.Settle();
            OsInput.PressKey(OsInput.VK_ESCAPE);
            app.WaitUntil(() => !app.HasOwnedWindow, "the tab list did not close");
            app.Settle();
            Assert.False(app.IsMessageOpen, "setup: the message did not wait.");

            var before = app.BodyEntries;
            loading.SetResult();
            app.WaitUntil(() => app.BodyEntries > before, () => "the message was not opened; focus is on " + app.FocusedDescription, seconds: 15);
            app.Settle();
            Assert.Equal(before + 1, app.BodyEntries);
            CheckReading(app, open[2]);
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
            OsInput.PressCtrlKey(OsInput.VK_TAB);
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
            OsInput.PressCtrlKey(OsInput.VK_TAB);
            app.WaitForABody(rendered);
            CheckReading(app, app.Messages[1]);
        });
    }

    /// <summary>The arrow keys reach a tab's close button, and Enter and Space press it.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.Tab, OsInput.VK_RETURN)]
    [InlineData(MessageOpenMode.Tab, OsInput.VK_SPACE)]
    [InlineData(MessageOpenMode.ReadingPane, OsInput.VK_RETURN)]
    [InlineData(MessageOpenMode.ReadingPane, OsInput.VK_SPACE)]
    public void EnterAndSpaceOnTheCloseButtonCloseTheTab(MessageOpenMode mode, ushort key)
    {
        MouseClickInputTests.Run(app =>
        {
            var open = OpenThree(app, mode, 1);
            app.FocusTheActiveTab();
            app.Settle();
            OsInput.PressKey(OsInput.VK_RIGHT);
            app.WaitUntil(() => app.IsACloseButtonFocused, () => "setup: Right did not go to the close button; focus is on " + app.FocusedDescription);
            app.Settle();
            var rendered = app.BodiesRendered;

            OsInput.PressKey(key);

            app.WaitUntil(() => !app.Tabs.Contains(open[1].Subject, System.StringComparison.Ordinal), () => "the tab is still open; the tabs are " + app.Tabs);
            app.WaitForABody(rendered);
            CheckReading(app, open[2]);
        });
    }

    /// <summary>On a tab's name, Enter shows it and closes nothing.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void EnterOnATabShowsItsMessage()
    {
        MouseClickInputTests.Run(app =>
        {
            var open = OpenThree(app, MessageOpenMode.Tab, 1);
            app.FocusTheActiveTab();
            app.Settle();
            OsInput.PressKey(OsInput.VK_RIGHT);
            app.Settle();
            OsInput.PressKey(OsInput.VK_RIGHT);
            app.WaitUntil(() => app.FocusedTab == open[2].Subject && !app.IsACloseButtonFocused, () => "setup: Right did not go to the next tab; focus is on " + app.FocusedDescription);
            app.Settle();
            var rendered = app.BodiesRendered;

            OsInput.PressKey(OsInput.VK_RETURN);

            app.WaitForABody(rendered);
            Assert.Equal($"Messages, {open[0].Subject}, {open[1].Subject}, *{open[2].Subject}", app.Tabs);
            CheckReading(app, open[2]);
        });
    }

    /// <summary>A message still loading when the list takes its tab's place is dropped, not shown over the list.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.Tab, "Ctrl+W")]
    [InlineData(MessageOpenMode.ReadingPane, "Ctrl+W")]
    [InlineData(MessageOpenMode.Tab, "Escape")]
    [InlineData(MessageOpenMode.Tab, "Ctrl+Alt+3")]
    public void AMessageStillLoadingDoesNotComeBackOverTheList(MessageOpenMode mode, string way)
    {
        MouseClickInputTests.Run(app =>
        {
            var message = app.Messages[1];
            app.OpenInTabs(mode, message);
            var loading = app.HoldTheLoadOf(message);
            // The header fields go while it loads, so this leaves focus nowhere.
            if (way == "Escape") app.FocusAHeaderField();
            app.ShowTheActiveTabAgain();
            app.Settle();
            Assert.False(app.IsMessageOpen, "setup: the message did not wait.");
            Assert.True(app.IsBusy, "setup: nothing is loading.");
            // Escape in the strip does nothing.
            if (way == "Escape") Assert.False(app.IsAControlFocused, "setup: focus is on " + app.FocusedDescription);
            else app.FocusTheActiveTab();
            app.Settle();

            switch (way)
            {
                case "Ctrl+W": OsInput.PressCtrlKey(OsInput.VK_W); break;
                case "Escape": OsInput.PressKey(OsInput.VK_ESCAPE); break;
                default: OsInput.PressCtrlAltKey(OsInput.VK_3); break;
            }

            app.WaitUntil(() => app.FocusedMessage == message, () => "focus is not on the message's row; it is on " + app.FocusedDescription);
            Assert.False(app.IsBusy, "the message is still said to be loading.");
            var rendered = app.BodiesRendered;
            loading.SetResult();
            app.Settle();
            Assert.False(app.IsMessageOpen, "the message opened over the list.");
            Assert.Equal(rendered, app.BodiesRendered);
            Assert.True(app.FocusedMessage == message, "focus left the row; it is on " + app.FocusedDescription);
            CheckDownMoves(app);
        });
    }

    /// <summary>The palette gives focus back as it closes, when the next message may still be on its way.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.Tab)]
    [InlineData(MessageOpenMode.ReadingPane)]
    public void CloseTabFromThePaletteGoesToANextMessageThatIsSlow(MessageOpenMode mode)
    {
        MouseClickInputTests.Run(app =>
        {
            var open = OpenThree(app, mode, 1);
            var loading = app.HoldTheLoadOf(open[2]);
            app.ClickInTheMessageBody();

            MouseClickInputTests.ChooseFromThePalette(app, "tabs.close");
            app.WaitUntil(() => app.Tabs.Contains("*" + open[2].Subject, System.StringComparison.Ordinal), () => "the tab did not close; the tabs are " + app.Tabs);
            app.WaitUntil(() => !app.HasOwnedWindow, "the palette did not close");
            app.Settle();
            Assert.False(app.IsMessageOpen, "setup: the message did not wait.");
            var rendered = app.BodiesRendered;
            loading.SetResult();

            app.WaitForABody(rendered);
            CheckReading(app, open[2]);
        });
    }

    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.Tab)]
    [InlineData(MessageOpenMode.ReadingPane)]
    public void CloseOtherTabsLeavesYouInTheMessage(MessageOpenMode mode)
    {
        MouseClickInputTests.Run(app =>
        {
            var open = OpenThree(app, mode, 1);
            app.ClickInTheMessageBody();
            var rendered = app.BodiesRendered;

            app.RunCommand("tabs.closeOthers");

            app.WaitUntil(() => !app.Tabs.Contains(open[0].Subject, System.StringComparison.Ordinal), () => "the other tabs are still open: " + app.Tabs);
            app.Settle();
            Assert.Equal((mode == MessageOpenMode.Tab ? "Messages, *" : "*") + open[1].Subject, app.Tabs);
            Assert.Equal(rendered, app.BodiesRendered);
            CheckReading(app, open[1]);
        });
    }

    /// <summary>The window takes focus, and closing it goes to the message's row, not to the tab left open.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.Tab)]
    [InlineData(MessageOpenMode.ReadingPane)]
    public void MoveTabToNewWindowGoesToTheWindowAndBackToTheList(MessageOpenMode mode)
    {
        MouseClickInputTests.Run(app =>
        {
            app.OpenInTabs(mode, app.Messages[1], app.Messages[2]);
            app.ClickInTheMessageBody();

            app.RunCommand("tabs.promote");

            app.WaitUntil(() => app.IsAMessageWindowActive, () => "the message window did not take focus; it is on " + app.FocusedDescription);
            app.Settle();
            Assert.False(app.IsMessageOpen, "a message is on show behind the window.");
            OsInput.PressKey(OsInput.VK_ESCAPE);

            app.WaitUntil(() => app.IsMainWindowActive && app.FocusedMessage == app.Messages[2],
                          () => "closing the window did not go to the message's row; focus is on " + app.FocusedDescription);
            app.Settle();
            Assert.Equal((mode == MessageOpenMode.Tab ? "*Messages, " : "") + app.Messages[1].Subject, app.Tabs);
            CheckDownMoves(app);
        });
    }

    /// <summary>Every tab goes when Settings stops opening messages in tabs, the one being read with them.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("readingPane")]
    [InlineData("window")]
    public void LeavingTabModeInSettingsWhileReadingGoesToTheList(string mode)
    {
        MouseClickInputTests.Run(app =>
        {
            app.OpenInTabs(MessageOpenMode.Tab, app.Messages[1]);
            app.ClickInTheMessageBody();

            app.ChooseInSettingsHowMessagesOpen(mode);

            app.WaitUntil(() => app.FocusedMessage == app.Messages[1], () => "focus is not in the list; it is on " + app.FocusedDescription);
            app.Settle();
            Assert.Equal("", app.Tabs);
            CheckDownMoves(app);
        });
    }

    /// <summary>With no message to show, focus goes to the list rather than staying in the page that closed.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(MessageOpenMode.Tab)]
    [InlineData(MessageOpenMode.ReadingPane)]
    public void ANextMessageThatCannotBeLoadedLeavesYouInTheList(MessageOpenMode mode)
    {
        MouseClickInputTests.Run(app =>
        {
            var open = OpenThree(app, mode, 1);
            app.LoseTheBodyOf(open[2]);

            OsInput.PressCtrlKey(OsInput.VK_W);

            app.WaitUntil(() => app.FocusedMessage == open[2], () => "focus is not in the list; it is on " + app.FocusedDescription);
            app.Settle();
            Assert.False(app.IsMessageOpen, "a message is open.");
            CheckDownMoves(app);
        });
    }

    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void CtrlAltThreeGoesToTheTreeInConversations()
    {
        MouseClickInputTests.Run(app =>
        {
            app.OpenInTabs(MessageOpenMode.Tab, app.Messages[1]);
            app.ShowConversations();
            app.Settle();
            Assert.True(app.BodyHasFocus, "setup: focus is not in the message; it is on " + app.FocusedDescription);

            OsInput.PressCtrlAltKey(OsInput.VK_3);

            app.WaitUntil(() => app.FocusedConversationIndex >= 0, () => "focus is not in the tree; it is on " + app.FocusedDescription);
            app.Settle();
            Assert.Equal("*Messages, " + app.Messages[1].Subject, app.Tabs);
            CheckAnArrowKeyMovesInTheTree(app);
        });
    }

    private static void CheckAnArrowKeyMovesInTheTree(AppUnderMouse app)
    {
        var from = app.FocusedConversationIndex;
        OsInput.PressKey(from == 0 ? OsInput.VK_DOWN : OsInput.VK_UP);
        app.WaitUntil(() => app.FocusedConversationIndex >= 0 && app.FocusedConversationIndex != from,
                      () => "the arrow key did nothing; focus is on " + app.FocusedDescription);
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

    /// <summary>
    /// Goes on from the list to the strip with F6 and shows its tab with Enter. Ctrl+Tab needs a second tab to go to,
    /// and with a message selected Ctrl+Shift+T is Create Rule from Message.
    /// </summary>
    private static void ShowTheOnlyTabFromTheStrip(AppUnderMouse app)
    {
        app.PressF6To("the tab", () => app.FocusedTab is not null);
        OsInput.PressKey(OsInput.VK_RETURN);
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

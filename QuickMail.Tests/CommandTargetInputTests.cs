using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using QuickMail.Models;
using QuickMail.Views;
using Xunit;
using static QuickMail.Tests.MainWindowPaneKeyInputTests;
using AppUnderMouse = QuickMail.Tests.MouseClickInputTests.AppUnderMouse;

namespace QuickMail.Tests;

/// <summary>
/// A message command acts on what the user was on when they pressed the key or opened the menu (#1555), with real keys, in
/// the moments when what is selected in the list is something else: a tab's message still loading, a group's menu open
/// while the groups are made again, and no selection between the old groups and the new.
/// </summary>
[Collection("WpfTests")]
public class CommandTargetInputTests
{
    private const string TheTabStrip = "Enter in the tab strip";
    private const string CtrlTab = "Ctrl+Tab";
    private const string TheTabList = "the tab list";
    private const string AnotherProgramAndBack = "another program and back";
    private const string AMenuAndEscape = "a menu and Escape";

    /// <summary>
    /// The user goes to a message's tab, by each way there is, and presses Delete while it loads. Focus is still on a row of
    /// the list, or in the strip. The tab is where they have gone, so its message goes and the row stays.
    /// </summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(TheTabStrip, false)]
    [InlineData(TheTabStrip, true)]
    [InlineData(CtrlTab, false)]
    [InlineData(CtrlTab, true)]
    [InlineData(TheTabList, false)]
    [InlineData(TheTabList, true)]
    public void DeleteWhileATabLoadsTakesTheTabsMessage(string way, bool conversations) => MouseClickInputTests.Run(app =>
    {
        // In the flat list, one from another folder: no row of its own is there to be taken instead.
        StartOnARowBesideATab(app, conversations, fromAnotherFolder: !conversations);
        var loading = app.HoldTheLoadOf(app.Messages[1]);
        GoToTheTab(app, way);

        OsInput.PressKey(OsInput.VK_DELETE);
        app.WaitUntil(() => !app.Mail.Trashed.IsEmpty, () => "Delete deleted nothing; focus is on " + app.FocusedDescription);
        app.LetGo(loading);
        app.Settle();

        Assert.Equal(app.Messages[1].MessageId, Assert.Single(app.Mail.Trashed));
        Assert.False(app.HasTabOf(app.Messages[1]), "the tab is still there: " + app.Tabs);
    });

    /// <summary>The user has gone on to a row while the tab loads, so that is what they are on.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(CtrlTab)]
    [InlineData(TheTabList)]
    public void DeleteAfterGoingOnToARowWhileATabLoadsTakesThatRow(string way) => MouseClickInputTests.Run(app =>
    {
        StartOnARowBesideATab(app, conversations: false);
        var loading = app.HoldTheLoadOf(app.Messages[1]);
        GoToTheTab(app, way);
        Assert.Equal(app.Messages[3], app.FocusedMessage);
        CheckDownMoves(app);
        var row = app.FocusedMessage!;

        OsInput.PressKey(OsInput.VK_DELETE);
        app.WaitUntil(() => !app.Mail.Trashed.IsEmpty, () => "Delete deleted nothing; focus is on " + app.FocusedDescription);
        app.LetGo(loading);
        app.Settle();

        Assert.Equal(row.MessageId, Assert.Single(app.Mail.Trashed));
        Assert.True(app.HasTabOf(app.Messages[1]), "the message's tab closed: " + app.Tabs);
    });

    /// <summary>The tab's message could not be shown. The user has still not gone anywhere since they went to its tab.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void DeleteAfterATabsMessageFailsToLoadTakesThatMessage() => MouseClickInputTests.Run(app =>
    {
        StartOnARowBesideATab(app, conversations: true);
        app.LoseTheBodyOf(app.Messages[1]);
        OsInput.PressCtrlKey(OsInput.VK_TAB);
        app.WaitUntil(() => app.Tabs.Contains("*" + app.Messages[1].Subject, StringComparison.Ordinal) && !app.IsBusy,
                      () => "setup: the tabs are " + app.Tabs);
        app.Settle();
        Assert.False(app.IsMessageOpen, "setup: the message was shown.");
        Assert.Equal(app.ConversationIndexOf(app.Messages[3]), app.FocusedConversationIndex);

        OsInput.PressKey(OsInput.VK_DELETE);
        app.WaitUntil(() => !app.Mail.Trashed.IsEmpty, () => "Delete deleted nothing; focus is on " + app.FocusedDescription);
        app.Settle();

        Assert.Equal(app.Messages[1].MessageId, Assert.Single(app.Mail.Trashed));
    });

    /// <summary>
    /// The tab's message could not be shown, and then focus comes back to the row, which is read. That is what the user is on
    /// now. In the flat list the tab's message is the selected one by then.
    /// </summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(AnotherProgramAndBack, true)]
    [InlineData(AnotherProgramAndBack, false)]
    [InlineData(AMenuAndEscape, true)]
    [InlineData(AMenuAndEscape, false)]
    public void DeleteOnceFocusIsBackOnARowAfterATabsMessageFailsToLoadTakesThatRow(string way, bool conversations) => MouseClickInputTests.Run(app =>
    {
        StartOnARowBesideATab(app, conversations);
        app.LoseTheBodyOf(app.Messages[1]);
        OsInput.PressCtrlKey(OsInput.VK_TAB);
        app.WaitUntil(() => app.Tabs.Contains("*" + app.Messages[1].Subject, StringComparison.Ordinal) && !app.IsBusy,
                      () => "setup: the tabs are " + app.Tabs);
        app.Settle();
        Assert.False(app.IsMessageOpen, "setup: the message was shown.");

        if (way == AnotherProgramAndBack) app.LeaveForAnotherProgramAndBack();
        else
        {
            OpenAMenu(app, "Alt+M");
            LeaveTheMenus(app);
        }
        if (conversations) Assert.Equal(app.ConversationIndexOf(app.Messages[3]), app.FocusedConversationIndex);
        else Assert.Equal(app.Messages[3], app.FocusedMessage);

        OsInput.PressKey(OsInput.VK_DELETE);
        app.WaitUntil(() => !app.Mail.Trashed.IsEmpty, () => "Delete deleted nothing; focus is on " + app.FocusedDescription);
        app.Settle();

        Assert.Equal(app.Messages[3].MessageId, Assert.Single(app.Mail.Trashed));
        Assert.True(app.HasTabOf(app.Messages[1]), "the message's tab closed: " + app.Tabs);
    });

    /// <summary>
    /// The user backs out of a conversation's menu, goes down and presses Delete or Archive, all before the window has dealt
    /// with any of it. The key takes the conversation they went to, not the one the menu was about.
    /// </summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(false)]
    [InlineData(true)]
    public void AKeyQueuedBehindAMenuClosingTakesTheConversationTheUserWentTo(bool archive) => MouseClickInputTests.Run(app =>
    {
        StartOnAConversation(app);
        if (archive) app.HaveAnArchiveFolder();
        var next = app.Messages.Single(m => app.ConversationIndexOf(m) == app.FocusedConversationIndex + 1);
        var taken = archive ? app.Mail.Moved : app.Mail.Trashed;
        OpenTheRowsMenu(app);

        app.WhileTheWindowIsBusy(() =>
        {
            OsInput.PressKey(OsInput.VK_ESCAPE);
            OsInput.PressKey(OsInput.VK_DOWN);
            if (archive) OsInput.PressKeyWith(OsInput.VK_M, ctrl: true, shift: true);
            else OsInput.PressKey(OsInput.VK_DELETE);
        });
        app.WaitUntil(() => !taken.IsEmpty, () => "the key took nothing; focus is on " + app.FocusedDescription);
        app.Settle();

        Assert.Equal(next.MessageId, Assert.Single(taken));
    });

    /// <summary>As above with several messages selected, and one more after the menu has closed.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void DeleteQueuedBehindAMenuClosingTakesEveryMessageSelectedByThen() => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], MessageOpenMode.ReadingPane);
        var rows = Enumerable.Range(0, app.ListedCount).Select(app.ListedMessage).ToList();
        app.SelectInTheList(rows[0]);
        app.FocusMessageRow(rows[0]);
        app.Settle();
        app.AlsoSelect(rows[1]);
        app.WaitUntil(() => app.SelectedMessageCount == 2, () => "setup: selected " + app.SelectedMessageCount);
        OpenTheRowsMenu(app);
        Assert.Equal(2, app.SelectedMessageCount);

        app.WhileTheWindowIsBusy(() =>
        {
            OsInput.PressKey(OsInput.VK_ESCAPE);
            // Not Shift+Down, which drops the selection when it is this quick (#1492).
            OsInput.PressCtrlKey(OsInput.VK_DOWN);
            OsInput.PressCtrlKey(OsInput.VK_DOWN);
            OsInput.PressCtrlKey(OsInput.VK_SPACE);
            OsInput.PressKey(OsInput.VK_DELETE);
        });
        app.WaitUntil(() => !app.Mail.Trashed.IsEmpty, () => "Delete deleted nothing; focus is on " + app.FocusedDescription);
        app.Settle();

        Assert.Equal(rows.Take(3).Select(m => m.MessageId).Order(), app.Mail.Trashed.Order());
    });

    /// <summary>The command chosen from the menu still takes what the menu was about, with a key waiting behind it.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ACommandChosenFromAMenuWithAKeyQueuedBehindItTakesWhatTheMenuWasAbout() => MouseClickInputTests.Run(app =>
    {
        StartOnAConversation(app);
        OpenTheRowsMenu(app);
        app.GoToOpenMenuItemNamed("Delete Conversation");

        app.WhileTheWindowIsBusy(() =>
        {
            OsInput.PressKey(OsInput.VK_RETURN);
            OsInput.PressKey(OsInput.VK_DOWN);
        });
        app.WaitUntil(() => !app.Mail.Trashed.IsEmpty, () => "nothing was deleted; focus is on " + app.FocusedDescription);
        app.Settle();

        Assert.Equal(app.Messages[1].MessageId, Assert.Single(app.Mail.Trashed));
    });

    /// <summary>
    /// A menu is about the row or conversation it opens on, by key as by mouse. The tab's message is still loading, and in
    /// the flat list its own row is the selected one by then.
    /// </summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void ARowsMenuWhileATabLoadsTakesThatRow(bool conversations, bool fromAnotherFolder) => MouseClickInputTests.Run(app =>
    {
        StartOnARowBesideATab(app, conversations, fromAnotherFolder);
        var loading = app.HoldTheLoadOf(app.Messages[1]);
        GoToTheTab(app, CtrlTab);

        OpenTheRowsMenu(app);
        app.ChooseOpenMenuItemNamed(conversations ? "Delete Conversation" : "Delete");
        app.WaitUntil(() => !app.Mail.Trashed.IsEmpty, () => "nothing was deleted; focus is on " + app.FocusedDescription);
        app.LetGo(loading);
        app.Settle();

        Assert.Equal(app.Messages[3].MessageId, Assert.Single(app.Mail.Trashed));
        Assert.True(app.HasTabOf(app.Messages[1]), "the message's tab closed: " + app.Tabs);
    });

    /// <summary>Opening a row's menu is being on that row, so after Escape the Delete key takes it too.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(false)]
    [InlineData(true)]
    public void DeleteAfterLeavingARowsMenuWhileATabLoadsTakesThatRow(bool conversations) => MouseClickInputTests.Run(app =>
    {
        StartOnARowBesideATab(app, conversations);
        var loading = app.HoldTheLoadOf(app.Messages[1]);
        GoToTheTab(app, CtrlTab);
        OpenTheRowsMenu(app);
        OsInput.PressKey(OsInput.VK_ESCAPE);
        app.WaitUntil(() => app.FocusedMenuItem is null, "Escape did not close the menu");
        app.Settle();
        Assert.True(app.IsBusy, "setup: Escape dropped the tab's message.");

        OsInput.PressKey(OsInput.VK_DELETE);
        app.WaitUntil(() => !app.Mail.Trashed.IsEmpty, () => "Delete deleted nothing; focus is on " + app.FocusedDescription);
        app.LetGo(loading);
        app.Settle();

        Assert.Equal(app.Messages[3].MessageId, Assert.Single(app.Mail.Trashed));
        Assert.True(app.HasTabOf(app.Messages[1]), "the message's tab closed: " + app.Tabs);
    });

    /// <summary>A reply joins the conversation while its menu is open. The user has not heard of it, and Delete leaves it.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void AMessageThatJoinsAConversationWhileItsMenuIsOpenIsNotDeletedWithIt() => MouseClickInputTests.Run(app =>
    {
        StartOnAConversation(app);
        OpenTheRowsMenu(app);
        app.Receive(app.Messages[1].Subject);
        app.FillTheListAgain();

        app.ChooseOpenMenuItemNamed("Delete Conversation");
        app.WaitUntil(() => !app.Mail.Trashed.IsEmpty, () => "nothing was deleted; focus is on " + app.FocusedDescription);
        app.Settle();

        Assert.Equal(app.Messages[1].MessageId, Assert.Single(app.Mail.Trashed));
    });

    /// <summary>The conversation leaves while its menu is open, and the tree selects the next. Delete takes nothing.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void AConversationThatLeavesWhileItsMenuIsOpenLeavesTheNextOneAlone() => MouseClickInputTests.Run(app =>
    {
        StartOnAConversation(app);
        var moving = app.HoldTheMoves();
        app.MoveTo("Projects");
        app.WaitUntil(() => !app.Mail.Moved.IsEmpty, "setup: nothing was moved");
        OpenTheRowsMenu(app);
        app.LetGo(moving);
        app.WaitUntil(() => app.ConversationCount == app.Messages.Count - 1, "setup: the conversation did not leave");
        app.Settle();
        Assert.True(app.SelectedConversationIndex >= 0, "setup: no conversation is selected.");

        app.ChooseOpenMenuItemNamed("Delete Conversation");
        app.WaitUntil(() => app.FocusedMenuItem is null, "the menu did not close");
        app.Settle();

        Assert.Empty(app.Mail.Trashed);
    }, withGroupsMadeAgain: true);

    /// <summary>
    /// The conversations are made again in the background, and Delete is pressed before one of the new ones is selected.
    /// Nothing is, so it must not take the message the user was on some time before.
    /// </summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void DeleteWhileTheConversationsAreMadeAgainNeverTakesAMessageLeftLongAgo() => MouseClickInputTests.Run(app =>
    {
        StartOnAConversation(app);
        var before = app.Messages[4];
        app.HaveBeenOn(before);
        app.Settle();
        Assert.Equal(app.ConversationIndexOf(app.Messages[1]), app.SelectedConversationIndex);
        var taken = new List<string>();
        using var replaced = new ManualResetEventSlim();
        using var pressed = new ManualResetEventSlim();
        app.AsTheConversationsAreReplaced(() =>
        {
            taken.AddRange(app.WhatACommandTakes);
            replaced.Set();
            pressed.Wait(TimeSpan.FromSeconds(5));   // the key is waiting when the window goes on
        });

        app.StartSortingBy("dateAsc");
        Assert.True(replaced.Wait(TimeSpan.FromSeconds(10)), "setup: the conversations were not made again.");
        OsInput.PressKey(OsInput.VK_DELETE);
        pressed.Set();
        app.Settle();

        Assert.Empty(taken);
        Assert.DoesNotContain(before.MessageId, app.Mail.Trashed);
    }, withGroupsMadeAgain: true);

    /// <summary>
    /// The toolbar stays open while the Delete key there takes one row after another. Its Delete button then takes the row
    /// the user is on by that time, not the first one, which has gone.
    /// </summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void AToolbarButtonTakesTheRowTheUserIsOnAfterAKeyThereTookOne() => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], MessageOpenMode.ReadingPane);
        var rows = Enumerable.Range(0, app.ListedCount).Select(app.ListedMessage).ToList();
        app.SelectInTheList(rows[1]);
        app.FocusMessageRow(rows[1]);
        app.Settle();
        PressCtrlTo(app, '0', "the toolbar", () => app.IsToolbarFocused);
        for (var i = 0; i < 10 && !app.IsToolbarButtonFocused("Delete"); i++)
        {
            OsInput.PressKey(OsInput.VK_RIGHT);
            app.Settle();
        }
        Assert.True(app.IsToolbarButtonFocused("Delete"), "setup: Right did not reach the Delete button; focus is on " + app.FocusedDescription);

        OsInput.PressKey(OsInput.VK_DELETE);
        app.WaitUntil(() => app.Mail.Trashed.Count == 1, () => "the Delete key deleted nothing; focus is on " + app.FocusedDescription);
        app.Settle();
        Assert.True(app.IsToolbarFocused, "focus left the toolbar for " + app.FocusedDescription);
        OsInput.PressKey(OsInput.VK_SPACE);
        app.WaitUntil(() => app.Mail.Trashed.Count == 2, () => "the button deleted nothing; focus is on " + app.FocusedDescription);
        app.Settle();

        Assert.Equal([rows[1].MessageId, rows[2].MessageId], app.Mail.Trashed);
    });

    /// <summary>
    /// A link of QuickMail's own in a message's page, such as Accept, can arrive once another message is on show. It is about
    /// the message whose page it was in, and does nothing to the one that has taken its place.
    /// </summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ALinkFromThePageBeforeDoesNothingToTheMessageOnShow() => MouseClickInputTests.Run(app =>
    {
        app.PutAPictureInEveryMessage();
        app.ReadInTabs([], MessageOpenMode.ReadingPane);
        app.OpenMessageWithItsBody(app.Messages[0]);
        var before = app.PageToken;
        app.OpenMessageWithItsBody(app.Messages[1]);
        var onShow = app.PageToken;
        Assert.NotEqual(before, onShow);
        using var speech = Listen(app);
        var rendered = app.BodiesRendered;

        app.FollowALinkOfQuickMails(Helpers.MessageBodyHtmlBuilder.LoadPicturesAction, before);
        app.Settle();
        CheckNothingSaid(speech, "a link from the page before");
        Assert.Equal(rendered, app.BodiesRendered);

        app.FollowALinkOfQuickMails(Helpers.MessageBodyHtmlBuilder.LoadPicturesAction, onShow);
        app.WaitUntil(() => app.BodiesRendered > rendered, "the link in the page on show did nothing");
    });

    // ── Helpers ─────────────────────────────────────────────────────────────

    /// <summary>The second message has a tab, and the user is in the list on the fourth, or on its conversation.</summary>
    private static void StartOnARowBesideATab(AppUnderMouse app, bool conversations, bool fromAnotherFolder = false)
    {
        app.OpenInTabs(MessageOpenMode.Tab, app.Messages[1]);
        PressCtrlTo(app, '3', "the list", () => app.FocusedMessage is not null);
        if (fromAnotherFolder) app.TakeFromTheList(app.Messages[1]);
        if (conversations)
        {
            app.ShowConversations();
            app.Settle();
            app.FocusConversation(app.ConversationIndexOf(app.Messages[3]));
            app.Settle();
            Assert.Equal(app.ConversationIndexOf(app.Messages[3]), app.FocusedConversationIndex);
        }
        else
        {
            app.SelectInTheList(app.Messages[3]);
            app.FocusMessageRow(app.Messages[3]);
            app.Settle();
            Assert.Equal(app.Messages[3], app.FocusedMessage);
        }
    }

    /// <summary>Goes to the message's tab with real keys, and returns while it is still loading.</summary>
    private static void GoToTheTab(AppUnderMouse app, string way)
    {
        var subject = app.Messages[1].Subject;
        switch (way)
        {
            case CtrlTab:
                OsInput.PressCtrlKey(OsInput.VK_TAB);
                break;
            case TheTabStrip:
                app.FocusTheActiveTab();
                for (var i = 0; i < 5 && app.FocusedTab != subject; i++)
                {
                    OsInput.PressKey(OsInput.VK_RIGHT);
                    app.Settle();
                }
                Assert.True(app.FocusedTab == subject && !app.IsACloseButtonFocused, "setup: Right did not reach the tab; focus is on " + app.FocusedDescription);
                OsInput.PressKey(OsInput.VK_RETURN);
                break;
            default:
                OsInput.PressKeyWith(OsInput.VK_OEM_3, ctrl: true, shift: true);
                app.WaitUntil(() => app.IsTabListFocused, () => "setup: the tab list did not open; focus is on " + app.FocusedDescription);
                app.Settle();
                OsInput.PressKey(OsInput.VK_END);
                app.Settle();
                OsInput.PressKey(OsInput.VK_RETURN);
                app.WaitUntil(() => app.IsMainWindowActive, () => "setup: the tab list did not close");
                break;
        }
        app.WaitUntil(() => app.Tabs.Contains("*" + subject, StringComparison.Ordinal) && app.IsBusy, () => "setup: the tabs are " + app.Tabs);
        app.Settle();
        Assert.False(app.IsMessageOpen, "setup: the message did not wait.");
    }

    /// <summary>In Conversations, on the second message's.</summary>
    private static void StartOnAConversation(AppUnderMouse app)
    {
        app.ReadInTabs([], MessageOpenMode.ReadingPane);
        app.ShowConversations();
        app.Settle();
        app.FocusConversation(app.ConversationIndexOf(app.Messages[1]));
        app.Settle();
        Assert.Equal(app.ConversationIndexOf(app.Messages[1]), app.FocusedConversationIndex);
    }

    private static void OpenTheRowsMenu(AppUnderMouse app)
    {
        OsInput.ParkPointer();
        OsInput.PressKey(OsInput.VK_F10, shift: true);
        app.WaitUntil(() => app.FocusedMenuItem is not null, () => "Shift+F10 opened no menu; focus is on " + app.FocusedDescription);
        app.Settle();
    }
}

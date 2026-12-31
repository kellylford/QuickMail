using System.Linq;
using QuickMail.Models;
using Xunit;
using static QuickMail.Tests.MainWindowPaneKeyInputTests;
using AppUnderMouse = QuickMail.Tests.MouseClickInputTests.AppUnderMouse;

namespace QuickMail.Tests;

/// <summary>
/// Which row is selected once a search has been cleared while a message is open (#1555), with real keys. It is the open
/// message's, in every view and however the search was cleared, and closing the message goes to it.
/// </summary>
[Collection("WpfTests")]
public class SearchClearedInputTests
{
    private const string Escape = "Escape";
    private const string Emptying = "emptying the box";
    private const string ClearSearch = "Clear search";

    /// <summary>"5" finds only another message, and "message" finds them all, so that the groups are not made again.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(ViewMode.Messages, "5", Escape)]
    [InlineData(ViewMode.Messages, "5", Emptying)]
    [InlineData(ViewMode.Messages, "5", ClearSearch)]
    [InlineData(ViewMode.Messages, "message", Escape)]
    [InlineData(ViewMode.Messages, "message", Emptying)]
    [InlineData(ViewMode.Conversations, "5", Escape)]
    [InlineData(ViewMode.Conversations, "5", Emptying)]
    [InlineData(ViewMode.Conversations, "message", Escape)]
    [InlineData(ViewMode.Conversations, "message", Emptying)]
    [InlineData(ViewMode.From, "5", Escape)]
    [InlineData(ViewMode.From, "5", Emptying)]
    [InlineData(ViewMode.To, "5", Escape)]
    [InlineData(ViewMode.To, "5", Emptying)]
    public void ClearingASearchSelectsTheOpenMessage(ViewMode view, string search, string way) => MouseClickInputTests.Run(app =>
    {
        var open = OpenIn(app, view);
        SearchWithTheMessageOpen(app, view, search);

        Clear(app, search, way);

        app.WaitUntil(() => app.SelectedRow(view) == (open, app.Messages.Count),
            () => $"the selected row is {app.SelectedRow(view).Message?.Subject ?? "none"} of {app.SelectedRow(view).Listed}, not {open.Subject}");
        app.Settle();
        Assert.Equal((open, app.Messages.Count), app.SelectedRow(view));
        Assert.Equal(open, app.OpenMessage);
        if (way == Escape) Assert.True(app.FocusedRow == open, "focus is not on the open message's row; it is on " + app.FocusedDescription);
        if (way == Emptying) Assert.Equal("SearchBox", app.FocusedField);
        Assert.Equal([open.MessageId], app.WhatACommandTakes);

        PressCtrlTo(app, '4', "the message", () => app.BodyHasFocus && !app.IsOpeningMessageBody);
        OsInput.PressKey(OsInput.VK_ESCAPE);
        app.WaitUntil(() => !app.IsMessageOpen && app.FocusedRow == open,
            () => "closing the message did not go to its row; focus is on " + app.FocusedDescription);
        app.Settle();
        Assert.True(app.FocusedRow == open, "focus left the message's row for " + app.FocusedDescription);
    }, withGroupsMadeAgain: view != ViewMode.Messages);

    /// <summary>The message was opened from the unread ones, and is read now, so it isn't in the list to go to.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ClearingASearchGoesToTheFirstRowWhenTheOpenMessageIsNotInTheList() => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], MessageOpenMode.ReadingPane);
        app.RunCommand("view.filterUnread");
        app.Settle();
        var open = app.Messages[1];
        app.OpenMessageWithItsBody(open);
        SearchWithTheMessageOpen(app, ViewMode.Messages, "5");

        Clear(app, "5", Escape);

        app.WaitUntil(() => app.SelectedRow(ViewMode.Messages) == (app.ListedMessage(0), app.Messages.Count - 1),
            () => "the first row is not selected; focus is on " + app.FocusedDescription);
        app.Settle();
        Assert.Equal(open, app.OpenMessage);
        Assert.True(app.FocusedRow == app.ListedMessage(0), "focus is on " + app.FocusedDescription);
        Assert.Equal([app.ListedMessage(0).MessageId], app.WhatACommandTakes);
    });

    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ClearingASearchWithNoMessageOpenGoesToTheFirstRow() => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], MessageOpenMode.ReadingPane);
        app.SelectInTheList(app.Messages[1]);
        app.FocusMessageRow(app.Messages[1]);
        SearchWithTheMessageOpen(app, ViewMode.Messages, "5");

        Clear(app, "5", Escape);

        app.WaitUntil(() => app.SelectedRow(ViewMode.Messages) == (app.ListedMessage(0), app.Messages.Count),
            () => "the first row is not selected; focus is on " + app.FocusedDescription);
        app.Settle();
        Assert.True(app.FocusedRow == app.ListedMessage(0), "focus is on " + app.FocusedDescription);
    });

    /// <summary>
    /// The conversation has other messages, which the search left out. Its row would stand for all of them, and Delete
    /// would take them all, so the message's own row is the one selected.
    /// </summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(Escape)]
    [InlineData(Emptying)]
    public void ClearingASearchDoesNotSelectTheWholeConversation(string way) => MouseClickInputTests.Run(app =>
    {
        app.PutEveryMessageInOneGroup();
        app.On(() => { app.Messages[1].From = "zed@example.com"; });
        var open = OpenIn(app, ViewMode.Conversations);
        SearchWithTheMessageOpen(app, ViewMode.Conversations, "zed", found: 1);

        Clear(app, "zed", way);

        app.WaitUntil(() => app.SelectedRow(ViewMode.Conversations) == (open, app.Messages.Count),
            () => $"the message's own row is not selected of {app.SelectedRow(ViewMode.Conversations).Listed}; focus is on " + app.FocusedDescription);
        app.Settle();
        Assert.Equal((open, app.Messages.Count), app.SelectedRow(ViewMode.Conversations));
        Assert.Equal([open.MessageId], app.WhatACommandTakes);
    }, withGroupsMadeAgain: true);

    // ── Helpers ─────────────────────────────────────────────────────────────

    /// <summary>Opens the second message from its row in this view, with Enter, and leaves focus in its text.</summary>
    private static MailMessageSummary OpenIn(AppUnderMouse app, ViewMode view)
    {
        if (view == ViewMode.Messages)
        {
            OpenOne(app, MessageOpenMode.ReadingPane);
            return app.Messages[1];
        }
        var open = app.Messages[1];
        app.ReadInTabs([], MessageOpenMode.ReadingPane);
        app.ShowGroups(view);
        app.WaitUntil(() => app.SelectedRow(view).Listed == app.Messages.Count, "setup: the groups were not made");
        app.Settle();
        if (view == ViewMode.Conversations && app.ConversationCount > 1) app.FocusConversation(app.ConversationIndexOf(open));
        else app.OpenTheOnlyGroup(view, focusOn: app.Messages.OrderByDescending(m => m.Date).ToList().IndexOf(open));
        app.Settle();
        Assert.True(app.FocusedRow == open, "setup: focus is on " + app.FocusedDescription);
        var rendered = app.BodiesRendered;
        OsInput.PressKey(OsInput.VK_RETURN);
        app.WaitForABody(rendered);
        app.WaitUntil(() => app.BodyHasFocus && !app.IsOpeningMessageBody, () => "setup: focus is not in the message; it is on " + app.FocusedDescription);
        app.Settle();
        Assert.Equal(open, app.OpenMessage);
        return open;
    }

    private static void SearchWithTheMessageOpen(AppUnderMouse app, ViewMode view, string search, int? found = null)
    {
        OsInput.PressKeyWith(OsInput.VK_S, ctrl: true, shift: true);
        app.WaitUntil(() => app.FocusedField == "SearchBox", () => "setup: Ctrl+Shift+S went to " + app.FocusedDescription);
        app.Settle();
        MouseClickInputTests.Type(search);
        var expected = found ?? (search == "5" ? 1 : app.Messages.Count);
        app.WaitUntil(() => app.SearchTextIn(theCalendar: false) == search && app.SelectedRow(view).Listed == expected,
            () => $"setup: the search found {app.SelectedRow(view).Listed}, not {expected}");
        app.Settle();
    }

    private static void Clear(AppUnderMouse app, string search, string way)
    {
        switch (way)
        {
            case Escape:
                OsInput.PressKey(OsInput.VK_ESCAPE);
                break;
            case Emptying:
                foreach (var _ in search) OsInput.PressKey(OsInput.VK_BACK);
                break;
            default:
                OsInput.PressKey(OsInput.VK_TAB, shift: true);
                app.WaitUntil(() => app.IsClearSearchFocused, () => "setup: Shift+Tab went to " + app.FocusedDescription);
                app.Settle();
                OsInput.PressKey(OsInput.VK_SPACE);
                break;
        }
        app.WaitUntil(() => app.SearchTextIn(theCalendar: false).Length == 0, () => way + " did not clear the search; focus is on " + app.FocusedDescription);
    }
}

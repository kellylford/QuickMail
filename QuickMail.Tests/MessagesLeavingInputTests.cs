using System;
using System.Linq;
using QuickMail.Models;
using QuickMail.Views;
using Xunit;
using static QuickMail.Tests.MainWindowPaneKeyInputTests;
using AppUnderMouse = QuickMail.Tests.MouseClickInputTests.AppUnderMouse;

namespace QuickMail.Tests;

/// <summary>
/// Which message a command takes, and where focus is once it has gone, with real keys (#1555). A command acts on what the
/// user was on when they asked for it, whatever arrives meanwhile, and focus moves only when its own place goes.
/// </summary>
[Collection("WpfTests")]
public class MessagesLeavingInputTests
{
    private const string TheFolderTree = "the folder tree";

    /// <summary>
    /// The user has gone on to another row while a tab's message loads, and opens a menu or the palette there. The message
    /// arrives and covers the list, and is not what Delete takes.
    /// </summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("the Message menu")]
    [InlineData("the palette")]
    public void AMessageArrivingWhileAMenuIsOpenIsNotWhatItsCommandTakes(string way) => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], MessageOpenMode.Tab);
        var loading = StartASlowOpen(app, app.Messages[1]);
        CheckDownMoves(app);
        var row = app.FocusedMessage!;
        Assert.NotSame(app.Messages[1], row);
        if (way == "the palette")
        {
            OsInput.PressKeyWith(OsInput.VK_P, ctrl: true, shift: true);
            app.WaitUntil(() => app.HasOwnedWindow, "setup: the palette did not open");
        }
        else app.OpenTheMessageMenu();
        app.Settle();

        app.LetGo(loading);
        app.WaitUntil(() => app.IsMessageOpen, "setup: the message did not arrive");
        app.Settle();
        using var speech = Listen(app);
        if (way == "the palette")
        {
            MouseClickInputTests.Type(app.TitleOf("mail.delete"));
            app.Settle();
            OsInput.PressKey(OsInput.VK_RETURN);
        }
        else app.ChooseOpenMenuItem("mail.delete");
        app.WaitUntil(() => !app.Mail.Trashed.IsEmpty, () => "nothing was deleted; focus is on " + app.FocusedDescription);
        app.Settle();

        Assert.Equal(row.MessageId, Assert.Single(app.Mail.Trashed));
        Assert.True(app.HasTabOf(app.Messages[1]), "the message's tab closed: " + app.Tabs);
        app.WaitUntil(() => app.BodyHasFocus, () => "focus is not in the message that is open; it is on " + app.FocusedDescription);
        // The next row is not read, so nothing else says that it went.
        Assert.Equal("MessageAction: 1 message deleted.", Assert.Single(speech.TakeOnceQuiet()).ToString());
    });

    /// <summary>
    /// In Conversations the tree's selection doesn't follow the tab. Delete, with the tab's message still loading and focus
    /// in no pane, takes that message, not the conversation left behind.
    /// </summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void DeleteWhileATabLoadsLeavesTheConversationThatWasSelected() => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], MessageOpenMode.Tab);
        app.ShowConversations();
        app.Settle();
        var selected = app.Messages[3];
        app.FocusConversation(app.ConversationIndexOf(selected));
        app.Settle();
        Assert.NotEqual(app.ConversationIndexOf(app.Messages[1]), app.SelectedConversationIndex);
        var loading = app.HoldEveryLoad();
        app.OpenATabOf(app.Messages[1]);
        app.PutFocusNowhere();
        app.Settle();
        Assert.False(app.IsMessageOpen, "setup: the message did not wait.");

        OsInput.PressKey(OsInput.VK_DELETE);
        app.WaitUntil(() => !app.Mail.Trashed.IsEmpty, () => "Delete deleted nothing; focus is on " + app.FocusedDescription);
        app.LetGo(loading);
        app.Settle();

        Assert.Equal(app.Messages[1].MessageId, Assert.Single(app.Mail.Trashed));
    });

    /// <summary>A move waits for the server. The user has gone to the folders by the time the row goes, and stays there.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void AMoveThatEndsLaterLeavesTheUserWhereTheyWent() => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], MessageOpenMode.ReadingPane);
        app.SelectInTheList(app.Messages[1]);
        app.FocusMessageRow(app.Messages[1]);
        app.Settle();
        var moving = app.HoldTheMoves();
        app.MoveTo("Projects");
        PressCtrlTo(app, '2', TheFolderTree, () => app.IsIn(TheFolderTree));
        using var speech = Listen(app);

        app.LetGo(moving);
        app.WaitUntil(() => app.ListedCount == app.Messages.Count - 1, "the message did not leave the list");
        app.Settle();

        Assert.True(app.IsIn(TheFolderTree), "focus was taken to " + app.FocusedDescription);
        // The next row is not read there, so nothing else says that the move is done.
        Assert.Equal("MessageAction: 1 message moved to Projects.", Assert.Single(speech.TakeOnceQuiet()).ToString());
    });

    /// <summary>
    /// None of the calendar's rows is a message, so none goes when a move ends there. It used to count as the user's, with no
    /// message selected, and took focus out of the search box to the list of events (#1555).
    /// </summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void AMoveThatEndsWhileTheUserTypesInTheCalendarsSearchLeavesThemThere() => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], MessageOpenMode.ReadingPane);
        app.SelectInTheList(app.Messages[1]);
        app.FocusMessageRow(app.Messages[1]);
        app.Settle();
        var moving = app.HoldTheMoves();
        app.MoveTo("Projects");
        app.WaitUntil(() => !app.Mail.Moved.IsEmpty, "setup: nothing was moved");
        app.SearchFor("lun", inTheCalendar: true);
        Assert.True(app.IsBusy, "setup: the move has ended.");

        app.LetGo(moving);
        app.WaitUntil(() => !app.IsBusy, "the move did not end");
        app.Settle();
        MouseClickInputTests.Type("ch");
        app.Settle();

        Assert.Equal("lunch", app.SearchTextIn(theCalendar: true));
    }, withCalendar: true);

    /// <summary>
    /// A conversation unwatched from the folder tree leaves the Watched folder, and the user stays in the tree. How many are
    /// left goes to the status bar, and is not said as well as the command's own result.
    /// </summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void UnwatchingFromTheFolderTreeSaysOnlyThat() => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], MessageOpenMode.ReadingPane);
        app.WatchEveryMessage();
        app.SelectInTheList(app.Messages[1]);
        app.FocusMessageRow(app.Messages[1]);
        PressCtrlTo(app, '2', TheFolderTree, () => app.IsIn(TheFolderTree));
        using var speech = app.RecordSpeech();
        speech.TakeOnceQuiet();

        OsInput.PressKeyWith(OsInput.VK_W, ctrl: true, shift: true);
        app.WaitUntil(() => app.ListedCount == app.Messages.Count - 1, "the message did not leave the list");

        Assert.Equal("Result: Stopped watching: Message 2", Assert.Single(speech.TakeOnceQuiet()).ToString());
        Assert.True(app.IsIn(TheFolderTree), "focus was taken to " + app.FocusedDescription);
    }, withManagers: true);

    /// <summary>
    /// One message is being read and another is moved. The one on show stays, with focus in it. It used to close.
    /// </summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void MovingAnotherMessageLeavesTheOneBeingReadOpen() => MouseClickInputTests.Run(app =>
    {
        OpenOne(app, MessageOpenMode.ReadingPane);
        PressCtrlTo(app, '3', "the list", () => app.FocusedMessage is not null);
        CheckDownMoves(app);
        var row = app.FocusedMessage!;
        var moving = app.HoldTheMoves();
        app.MoveTo("Projects");
        PressCtrlTo(app, '4', "the message", () => app.BodyHasFocus && !app.IsOpeningMessageBody);

        app.LetGo(moving);
        app.WaitUntil(() => app.ListedCount == app.Messages.Count - 1, "the message did not leave the list");
        app.Settle();

        Assert.Equal(row.MessageId, Assert.Single(app.Mail.Moved));
        Assert.Equal(app.Messages[1], app.OpenMessage);
        Assert.True(app.BodyHasFocus, "focus left the message for " + app.FocusedDescription);
        CheckEndReachesThePage(app);
    });

    /// <summary>Delete in the list with another message on show takes the row, and focus goes to the next.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void DeletingARowBesideTheOpenMessageGoesToTheNextRow() => MouseClickInputTests.Run(app =>
    {
        OpenOne(app, MessageOpenMode.ReadingPane);
        PressCtrlTo(app, '3', "the list", () => app.FocusedMessage is not null);
        var rows = Enumerable.Range(0, app.ListedCount).Select(app.ListedMessage).ToList();
        app.SelectInTheList(rows[0]);
        app.FocusMessageRow(rows[0]);
        app.Settle();
        using var speech = Listen(app);

        OsInput.PressKey(OsInput.VK_DELETE);
        app.WaitUntil(() => app.FocusedMessage == rows[1], () => "focus did not go to the next row; it is on " + app.FocusedDescription);
        app.Settle();
        CheckNothingSaid(speech, "Delete, with the next row read,");

        Assert.Equal(rows[0].MessageId, Assert.Single(app.Mail.Trashed));
        Assert.Equal(app.Messages[1], app.OpenMessage);
        CheckDownMoves(app);
    });
}

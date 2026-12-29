using System;
using QuickMail.Models;
using QuickMail.Views;
using Xunit;
using static QuickMail.Tests.MainWindowPaneKeyInputTests;
using AppUnderMouse = QuickMail.Tests.MouseClickInputTests.AppUnderMouse;

namespace QuickMail.Tests;

/// <summary>
/// Where focus is once the message list, or the conversations in its place, has filled again (#719, #1555). Real keys at a
/// real window: someone in the list stays on a row, and someone who has gone anywhere else stays there.
/// </summary>
[Collection("WpfTests")]
public class ListFillInputTests
{
    private const string TheFolderTree = "the folder tree";

    /// <summary>A sync, or a removal the server reported. The user did nothing to the list.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(false, TheFolderTree)]
    [InlineData(false, "the accounts")]
    [InlineData(false, "the status bar")]
    [InlineData(false, "the toolbar")]
    [InlineData(true, TheFolderTree)]
    [InlineData(true, "the toolbar")]
    public void SomeoneElsewhereStaysThereWhenTheListFillsAgain(bool conversations, string place) => MouseClickInputTests.Run(app =>
    {
        StartInTheList(app, conversations);
        var isThere = GoTo(app, place);

        app.FillTheListAgain();

        Assert.True(isThere(), "focus went to " + app.FocusedDescription);
    });

    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(false)]
    [InlineData(true)]
    public void SomeoneInTheListStaysOnARowWhenItFillsAgain(bool conversations) => MouseClickInputTests.Run(app =>
    {
        StartInTheList(app, conversations);

        app.FillTheListAgain();

        if (conversations) Assert.True(app.FocusedConversationIndex == 1, "focus is not on the conversation it was on; it is on " + app.FocusedDescription);
        else Assert.True(app.FocusedMessage is not null, "focus is on " + app.FocusedDescription);
        CheckDownMoves(app, conversations);
    });

    /// <summary>
    /// A saved view's key, or a click on a folder. The last folder's rows are on show until the new ones come, and going to
    /// one of them would read it.
    /// </summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(false)]
    [InlineData(true)]
    public void AnotherFolderIsGoneToOnceItsRowsHaveCome(bool conversations) => MouseClickInputTests.Run(app =>
    {
        StartInTheList(app, conversations);
        var isInTheTree = GoTo(app, TheFolderTree);

        app.OpenAnotherFolderWithoutItsRows();
        Assert.True(isInTheTree(), "focus left the folder tree before there were any rows; it is on " + app.FocusedDescription);
        app.FillTheListAgain();

        if (conversations) Assert.True(app.FocusedConversationIndex == 0, "focus is not on the first conversation; it is on " + app.FocusedDescription);
        else Assert.True(app.FocusedMessage is not null, "focus is on " + app.FocusedDescription);
        CheckDownMoves(app, conversations);
    });

    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(false)]
    [InlineData(true)]
    public void AKeyPressedWhileAnotherFolderLoadsHasTheLastWord(bool conversations) => MouseClickInputTests.Run(app =>
    {
        StartInTheList(app, conversations);
        GoTo(app, TheFolderTree);
        app.OpenAnotherFolderWithoutItsRows();
        var isThere = GoTo(app, "the status bar");

        app.FillTheListAgain();

        Assert.True(isThere(), "focus was taken to " + app.FocusedDescription);
    });

    /// <summary>The groups are made again a while after Delete. The user can have gone on by then.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(false)]
    [InlineData(true)]
    public void AfterDeleteInAConversationFocusLandsOnTheNextUnlessTheUserHasGoneOn(bool goesOn) => MouseClickInputTests.Run(app =>
    {
        StartInTheList(app, conversations: true);
        OsInput.PressKey(OsInput.VK_DELETE);
        app.WaitUntil(() => !app.Mail.Trashed.IsEmpty, () => "nothing was deleted; focus is on " + app.FocusedDescription);
        app.Settle();
        var isThere = goesOn ? GoTo(app, "the status bar") : null;

        app.FillTheListAgain();

        if (isThere is not null) Assert.True(isThere(), "focus was taken to " + app.FocusedDescription);
        else Assert.True(app.FocusedConversationIndex == 1, "focus is not where the conversation was; it is on " + app.FocusedDescription);
    });

    // ── Helpers ─────────────────────────────────────────────────────────────

    /// <summary>On the second row, so that going to the first would show.</summary>
    private static void StartInTheList(AppUnderMouse app, bool conversations)
    {
        app.ReadInTabs([], MessageOpenMode.ReadingPane);
        if (conversations)
        {
            app.ShowConversations();
            app.Settle();   // the new groups select a row of their own
            app.FocusConversation(1);
            app.Settle();
            Assert.True(app.FocusedConversationIndex == 1, "setup: focus is on " + app.FocusedDescription);
        }
        else
        {
            app.SelectInTheList(app.Messages[1]);
            app.FocusMessageRow(app.Messages[1]);
        }
        app.Settle();
    }

    /// <summary>Goes there by its key, and returns how to tell that focus is there.</summary>
    private static Func<bool> GoTo(AppUnderMouse app, string place)
    {
        Func<bool> isThere = place switch
        {
            TheFolderTree    => () => app.IsIn(TheFolderTree),
            "the accounts"   => () => app.FocusedAccount is not null,
            "the toolbar"    => () => app.IsToolbarFocused,
            "the status bar" => () => app.IsStatusBarFocused,
            _ => throw new ArgumentOutOfRangeException(nameof(place), place, null),
        };
        PressCtrlTo(app, place switch { TheFolderTree => '2', "the accounts" => '1', "the toolbar" => '0', _ => '9' }, place, isThere);
        app.Settle();
        return isThere;
    }

    private static void CheckDownMoves(AppUnderMouse app, bool conversations)
    {
        var before = app.FocusedDescription;
        var row = conversations ? (object?)app.FocusedConversationIndex : app.FocusedMessage;
        OsInput.PressKey(OsInput.VK_DOWN);
        app.WaitUntil(() => !Equals(conversations ? app.FocusedConversationIndex : app.FocusedMessage, row),
            () => "Down did nothing on " + before);
        Assert.True(conversations ? app.FocusedConversationIndex >= 0 : app.FocusedMessage is not null, "Down went to " + app.FocusedDescription);
    }
}

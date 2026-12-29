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
        else Assert.True(app.FocusedMessage == app.Messages[1], "focus is not on the message it was on; it is on " + app.FocusedDescription);
        CheckDownMoves(app, conversations);
    });

    /// <summary>
    /// The folder could not be loaded, and the last one's rows are still on show. The folder's request has ended with its
    /// load, so a sync long after it doesn't take focus out of the folder tree (#1555).
    /// </summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void AFolderThatCouldNotBeLoadedDoesNotTakeFocusLater() => MouseClickInputTests.Run(app =>
    {
        StartInTheList(app, conversations: false);
        var isInTheTree = GoTo(app, TheFolderTree);

        app.OpenAnotherFolderWithoutItsRows();
        app.EndTheLoad();
        app.FillTheListAgain();

        Assert.True(isInTheTree(), "focus was taken to " + app.FocusedDescription);
    });

    /// <summary>
    /// A delete the server was slow over ends while another folder loads. Only the folder's own load ends its request, so its
    /// rows are still gone to when they come (#1555).
    /// </summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ADeleteThatEndsMeanwhileLeavesAnotherFolderToBeGoneTo() => MouseClickInputTests.Run(app =>
    {
        StartInTheList(app, conversations: false);
        var deleting = app.HoldTheDeletes();
        OsInput.PressKey(OsInput.VK_DELETE);
        app.WaitUntil(() => !app.Mail.Trashed.IsEmpty, () => "nothing was deleted; focus is on " + app.FocusedDescription);
        app.Settle();
        var isInTheTree = GoTo(app, TheFolderTree);
        app.OpenAnotherFolderWithoutItsRows();
        Assert.True(app.IsBusy, "setup: the delete has ended.");

        app.LetGo(deleting);
        app.WaitUntil(() => !app.IsBusy, "setup: the delete did not end");
        app.Settle();
        Assert.True(isInTheTree(), "focus left the folder tree before there were any rows; it is on " + app.FocusedDescription);
        app.FillTheListAgain();

        Assert.True(app.FocusedMessage is not null, "focus is on " + app.FocusedDescription);
        MainWindowPaneKeyInputTests.CheckDownMoves(app);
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

    /// <summary>
    /// One message of a conversation goes, by its key or its context menu, and focus lands on the next in that conversation
    /// (#1555). The menu's Delete used to leave it to the ordinary place-keeping, which goes to the conversation.
    /// </summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(ViewMode.Conversations, false)]
    [InlineData(ViewMode.Conversations, true)]
    [InlineData(ViewMode.From, true)]
    [InlineData(ViewMode.To, true)]
    public void AfterDeletingAMessageInAGroupFocusLandsOnTheNextOne(ViewMode view, bool byItsMenu) => MouseClickInputTests.Run(app =>
    {
        var messages = StartInAGroup(app, view);
        using var speech = Listen(app);

        DeleteTheFocusedMessage(app, view, byItsMenu);

        Assert.Equal(messages[1].MessageId, Assert.Single(app.Mail.Trashed));
        app.WaitUntil(() => app.FocusedInAGroup == messages[2], () => "focus is not on the next message; it is on " + app.FocusedDescription);
        app.Settle();
        Assert.True(app.FocusedInAGroup == messages[2], "focus left the next message for " + app.FocusedDescription);
        CheckNothingSaid(speech, "Delete, with the next message read,");
        OsInput.PressKey(OsInput.VK_DOWN);
        app.WaitUntil(() => app.FocusedInAGroup == messages[3], () => "Down did not go to the message after it; focus is on " + app.FocusedDescription);
    });

    /// <summary>Where the menu's Delete landed is used once. A list that fills again later leaves the user where they are.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void AfterDeletingInAGroupTheNextRefillKeepsTheRowTheUserWentTo() => MouseClickInputTests.Run(app =>
    {
        var messages = StartInAGroup(app, ViewMode.Conversations);
        DeleteTheFocusedMessage(app, ViewMode.Conversations, byItsMenu: true);
        app.WaitUntil(() => app.FocusedInAGroup == messages[2], () => "focus is not on the next message; it is on " + app.FocusedDescription);
        app.Settle();
        OsInput.PressKey(OsInput.VK_DOWN);
        app.WaitUntil(() => app.FocusedInAGroup == messages[3], () => "Down went to " + app.FocusedDescription);
        app.Settle();

        app.FillTheListAgain();

        Assert.True(app.FocusedInAGroup == messages[3], "focus is not on the message it was on; it is on " + app.FocusedDescription);
    });

    // ── Helpers ─────────────────────────────────────────────────────────────

    /// <summary>In a group that holds every message, on its second. Returns them in the order they are listed.</summary>
    private static System.Collections.Generic.List<MailMessageSummary> StartInAGroup(AppUnderMouse app, ViewMode view)
    {
        app.ReadInTabs([], MessageOpenMode.ReadingPane);
        app.PutEveryMessageInOneGroup();
        app.ShowGroups(view);
        var messages = app.OpenTheOnlyGroup(view, focusOn: 1);
        app.Settle();
        Assert.True(app.FocusedInAGroup == messages[1], "setup: focus is on " + app.FocusedDescription);
        return messages;
    }

    private static void DeleteTheFocusedMessage(AppUnderMouse app, ViewMode view, bool byItsMenu)
    {
        if (!byItsMenu) OsInput.PressKey(OsInput.VK_DELETE);
        else
        {
            OsInput.ParkPointer();
            OsInput.PressKey(OsInput.VK_F10, shift: true);
            app.WaitUntil(() => app.FocusedMenuItem is not null, () => "Shift+F10 opened no menu; focus is on " + app.FocusedDescription);
            app.Settle();
            app.ChooseOpenMenuItem("mail.delete");
        }
        app.WaitUntil(() => !app.Mail.Trashed.IsEmpty, () => "nothing was deleted; focus is on " + app.FocusedDescription);
        app.Settle();
        app.ShowGroups(view);   // the groups made again, which this harness has to do itself
    }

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

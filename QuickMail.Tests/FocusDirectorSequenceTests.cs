using System;
using System.Linq;
using QuickMail.Helpers;
using Xunit;
using static QuickMail.Helpers.FocusOutcome;
using static QuickMail.Helpers.FocusRequestKind;

namespace QuickMail.Tests;

/// <summary>
/// Sequences a review of the first focus director found going wrong (#1555): menus during a load, clicks that activate
/// the window, entries that take several turns, and requests the user has left behind.
/// </summary>
public class FocusDirectorSequenceTests : FocusDirectorHarness
{
    // ── Menus and the palette ───────────────────────────────────────────────

    /// <summary>Enter on a slow message, then Alt alone. A page given focus now would get the menu's Escape.</summary>
    [Fact]
    public void AMessageThatLoadsWhileAMenuIsOpenIsEnteredWhenItCloses()
    {
        var open = Open();
        var menu = OpenOverlay(Pane.List);
        Director.UserPressedKey();   // Down, in the menu
        Director.RenderReady(1);
        Assert.Empty(Window.Entered);

        CloseOverlay(menu);
        Assert.Equal([Pane.Body], Window.Entered);
        Assert.Equal(Entered, OutcomeOf(open));
        Assert.Equal(Superseded, OutcomeOf(menu));
    }

    /// <summary>Alt+F is a key pressed in the list, so it ends the open, and the menu goes back to the list.</summary>
    [Fact]
    public void AMessageLeftBehindForAMenuDoesNotTakeFocus()
    {
        var open = Open();
        Director.UserPressedKey();
        Window.Where = Pane.Nowhere;   // the menu has focus before it asks for its Return
        var menu = OpenOverlay(Pane.List);
        Director.RenderReady(1);
        Assert.Empty(Window.Entered);
        Assert.Equal(Superseded, OutcomeOf(open));

        CloseOverlay(menu);
        Assert.Equal([Pane.List], Window.Entered);
    }

    [Fact]
    public void AMenuOpenedAsSoonAsAMessageIsEnteredGoesBackToIt()
    {
        Open();
        Director.RenderReady(1);
        var menu = OpenOverlay(Pane.Body);
        CloseOverlay(menu);
        Assert.Equal([Pane.Body, Pane.Body], Window.Entered);
        Assert.Equal(Entered, OutcomeOf(menu));
    }

    /// <summary>The menu closing says nothing about the palette that was chosen from it.</summary>
    [Fact]
    public void ThePaletteChosenFromAMenuIsWaitedForByItself()
    {
        Window.Where = Pane.Body;
        var menu = OpenOverlay(Pane.Body);
        var palette = OpenOverlay(Pane.Body, "palette");
        LeaveWindow();
        CloseOverlay(menu);
        Activate(Pane.Body);
        Assert.Empty(Window.Entered);

        var command = Director.Request(Pane.Folders, Move, "Go to Folders");
        CloseOverlay(palette);
        Assert.Equal([Pane.Folders], Window.Entered);
        Assert.Equal(Entered, OutcomeOf(command));
    }

    /// <summary>The page has to report its focus again (#1408), and Go to Message on its own does nothing there.</summary>
    [Fact]
    public void GoToMessageFromThePaletteInTheMessageStillReturnsToIt()
    {
        Window.Where = Pane.Body;
        var palette = OpenOverlay(Pane.Body, "palette");
        Window.Where = Pane.Body;
        var command = Director.Request(Pane.Body, Move, "Go to Message");
        CloseOverlay(palette);
        Assert.Equal(AlreadyThere, OutcomeOf(command));
        Assert.Equal([Pane.Body], Window.Entered);
        Assert.Equal(Return, Assert.Single(Window.EnteredFor).Kind);
    }

    [Fact]
    public void ACommandThatCannotMoveFocusGoesBackToTheMessage()
    {
        Window.Where = Pane.Body;
        Window.Showing.Remove(Pane.Search);
        var menu = OpenOverlay(Pane.Body);
        var command = Director.Request(Pane.Search, Move, "Go to Search");
        CloseOverlay(menu);
        Assert.Equal(Unavailable, OutcomeOf(command));
        Assert.Equal([Pane.Body], Window.Entered);
    }

    /// <summary>The user is in a pane, so the menu has gone, whether or not the window said so.</summary>
    [Fact]
    public void AMenuNeverReportedClosedHoldsNothingUpOnceAKeyIsPressedInAPane()
    {
        var menu = OpenOverlay(Pane.Body);
        Window.Where = Pane.List;
        Director.UserPressedKey();
        Director.Request(Pane.Folders, Move, "Ctrl+2");
        Assert.Equal([Pane.Folders], Window.Entered);

        CloseOverlay(menu);   // late
        Assert.Equal([Pane.Folders], Window.Entered);
        Assert.Equal(Superseded, OutcomeOf(menu));
    }

    /// <summary>The toolbar is a pane, so the next F6 goes on from it. A menu one of its buttons opens is an overlay.</summary>
    [Fact]
    public void TheToolbarHoldsNothingUpAndItsButtonsMenuGoesBackToTheMessage()
    {
        Window.Where = Pane.Body;
        Director.UserPressedKey();
        Director.Request(Pane.Toolbar, Move, "F6");
        var menu = OpenOverlay(Pane.Body, "a toolbar button's menu");
        Director.UserPressedKey();   // Down, in the menu
        CloseOverlay(menu);
        Assert.Equal([Pane.Toolbar, Pane.Body], Window.Entered);

        Director.UserPressedKey();
        Director.Request(Pane.Toolbar, Move, "F6");
        Director.UserPressedKey();
        Director.Request(Pane.Accounts, Move, "F6");
        Assert.Equal([Pane.Toolbar, Pane.Body, Pane.Toolbar, Pane.Accounts], Window.Entered);
    }

    // ── Coming back to the window ───────────────────────────────────────────

    /// <summary>
    /// WPF gives focus back to the Date field, or to the row, by itself. Entering the pane would go to its first field.
    /// </summary>
    [Theory]
    [InlineData(Pane.Header)]
    [InlineData(Pane.List)]
    [InlineData(Pane.Toolbar)]
    public void AReturnToAPaneThatAlreadyHasFocusLeavesItAlone(Pane pane)
    {
        Window.Where = pane;
        LeaveProgram();
        Activate(pane);
        Assert.Empty(Window.Entered);
        Assert.Equal(AlreadyThere, OutcomeOf(Director.Request(pane, Return, "closed")));
    }

    /// <summary>A message window has nothing else to go to while its message loads, but for empty header fields.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ComingBackToAMessageStillLoadingWaitsForIt(bool pageStartedBefore)
    {
        Window.Where = Pane.Nowhere;
        Window.Showing.Remove(Pane.Body);
        Director.Request(Pane.Body, Move, "open", FocusWait.Render);
        if (pageStartedBefore) StartPage(1);
        LeaveProgram();
        Activate(Pane.Body);
        Assert.Empty(Window.Entered);

        if (!pageStartedBefore) StartPage(1);
        Window.Showing.Add(Pane.Body);
        Director.RenderReady(1);
        Assert.Equal([Pane.Body], Window.Entered);
        Assert.Equal(1, Window.EnteredFor[^1].RenderVersion);
    }

    /// <summary>The Return that waited for it goes to what stands in for the message.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ComingBackToAMessageThatThenDoesNotLoadGoesElsewhere(bool pageStarted)
    {
        Window.Where = Pane.Nowhere;
        Window.Showing.Remove(Pane.Body);
        Window.Showing.Remove(Pane.List);
        var open = Director.Request(Pane.Body, Move, "open", FocusWait.Render);
        if (pageStarted) StartPage(1);
        LeaveProgram();
        Activate(Pane.Body);
        Assert.Empty(Window.Entered);

        if (pageStarted) Director.RenderFailed(1);
        else Director.Cancel(open);
        Assert.Equal([Pane.Header], Window.Entered);
    }

    [Fact]
    public void AClickThatActivatesTheWindowWins()
    {
        Window.Where = Pane.Body;
        LeaveProgram();
        Activate(Pane.Body, () =>
        {
            Director.UserMoved();
            Window.Where = Pane.Folders;
        });
        Assert.Empty(Window.Entered);
    }

    // ── An entry that takes several turns ───────────────────────────────────

    /// <summary>Move to Main Window: the closed window's Return to the list comes while the message is being entered.</summary>
    [Fact]
    public void AReturnDoesNotStopAMessageThatIsBeingEntered()
    {
        Window.BodyArrivesLater = true;
        var open = Open();
        Director.RenderReady(1);
        var back = Director.Request(Pane.List, Return, "a message window closed");
        Assert.Null(OutcomeOf(open));

        Land();
        Assert.Equal(Entered, OutcomeOf(open));
        Assert.Equal(Superseded, OutcomeOf(back));
        Assert.Equal([Pane.Body], Window.Entered);
    }

    [Fact]
    public void ComingBackToAMessageHalfEnteredEntersItAsItsOpen()
    {
        Window.BodyArrivesLater = true;
        var open = Open();
        Director.RenderReady(1);
        var first = Window.EnteredFor[^1];
        LeaveWindow();
        Assert.False(Director.IsStillEntering(first));   // another step would bring this window to the front
        Activate(Pane.Body);
        Assert.Equal([open.Id, open.Id], Window.EnteredFor.Select(r => r.Id));
        Assert.False(Director.IsStillEntering(first));
        Land();
        Assert.Equal(Entered, OutcomeOf(open));
    }

    /// <summary>Leaving the toolbar asks for the message while F6 is entering it.</summary>
    [Fact]
    public void AReturnToThePaneBeingEnteredDoesNotEnterItTwice()
    {
        Window.Where = Pane.Toolbar;
        Window.WhileEntering = () => Director.Request(Pane.Body, Return, "left the toolbar");
        Director.Request(Pane.Body, Move, "F6");
        Assert.Equal([Pane.Body], Window.Entered);
    }

    [Fact]
    public void AMessageThatNeverTakesFocusGivesWayToTheList()
    {
        Window.BodyArrivesLater = true;
        var back = Director.Request(Pane.Body, Return, "closed");
        FailToLand();
        Director.Request(Pane.Body, Repair, "nowhere");
        Assert.Equal(Pane.List, Window.Where);
        Assert.Equal(Entered, OutcomeOf(back));
    }

    /// <summary>What was expected of an entry that failed must not hide a later change that nothing asked for.</summary>
    [Fact]
    public void AfterAnEntryThatFailedAnUnownedChangeIsLogged()
    {
        Window.BodyArrivesLater = true;
        Director.Request(Pane.Body, Return, "closed");
        FailToLand();
        Director.FocusChanged(Pane.List);
        Director.FocusChanged(Pane.Body);
        Assert.Contains("[FOCUS] Test: unowned change, List to Body", Log);
    }

    /// <summary>Escape while the message is fetched. Nothing is on its way after that, so nothing waits for it.</summary>
    [Fact]
    public void AfterAMessageStillBeingFetchedIsClosedAReturnToItGoesToTheList()
    {
        Window.Where = Pane.Nowhere;
        Window.Showing.Remove(Pane.Body);
        Director.Request(Pane.Body, Move, "open", FocusWait.Render);
        Director.PageClosed();
        Assert.Equal(Entered, OutcomeOf(Director.Request(Pane.Body, Return, "a dialog closed")));
        Assert.Equal([Pane.List], Window.Entered);
    }

    // ── Go to Message while one is loading ──────────────────────────────────

    /// <summary>The key ends the open, and asks for the same message itself.</summary>
    [Theory]
    [InlineData(FocusWait.None, false)]
    [InlineData(FocusWait.None, true)]
    [InlineData(FocusWait.Render, false)]
    public void GoToMessageWhileAMessageLoadsEntersItWhenItHasLoaded(FocusWait wait, bool pageStartedBefore)
    {
        Window.Showing.Remove(Pane.Body);
        Director.Request(Pane.Body, Move, "open", FocusWait.Render);
        if (pageStartedBefore) StartPage(1);
        Director.UserPressedKey();
        var key = Director.Request(Pane.Body, Move, "Ctrl+4", wait);
        Assert.True(Director.HasPendingMove);

        if (!pageStartedBefore) StartPage(1);
        Window.Showing.Add(Pane.Body);
        Director.RenderReady(1);
        Assert.Equal(Entered, OutcomeOf(key));
        Assert.Equal([Pane.Body], Window.Entered);
        Assert.Equal(1, Window.EnteredFor[^1].RenderVersion);
    }

    /// <summary>Ctrl+2, and then Ctrl+4 before the folder tree has its row.</summary>
    [Fact]
    public void GoToMessageWhileAMessageLoadsReplacesAnEntryOnItsWay()
    {
        Window.Showing.Remove(Pane.Body);
        Director.Request(Pane.Body, Move, "open", FocusWait.Render);
        Director.UserPressedKey();
        FocusRequest? key = null;
        Window.WhileEntering = () => key = Director.Request(Pane.Body, Move, "Ctrl+4");
        Director.Request(Pane.Folders, Move, "Ctrl+2");
        Assert.Null(OutcomeOf(key!));
        StartPage(1);
        Window.Showing.Add(Pane.Body);
        Director.RenderReady(1);
        Assert.Equal(Entered, OutcomeOf(key!));
    }

    [Fact]
    public void GoToMessageForAMessageThatDoesNotLoadIsNotLeftWaiting()
    {
        Window.Showing.Remove(Pane.Body);
        var open = Director.Request(Pane.Body, Move, "open", FocusWait.Render);
        Director.UserPressedKey();
        var key = Director.Request(Pane.Body, Move, "Ctrl+4");
        Director.Cancel(open);
        Assert.Equal(Unavailable, OutcomeOf(key));
        Assert.False(Director.HasPendingMove);
        Assert.Empty(Window.Entered);
    }

    // ── A new page under the user ───────────────────────────────────────────

    /// <summary>A change of theme, or Load Pictures, while reading: not an open, so not from the top.</summary>
    [Fact]
    public void ThePageBeingReadIsReturnedToWhenTheSameMessageIsRenderedAgain()
    {
        Open(1);
        Director.RenderReady(1);
        StartPageAgain(2);
        Director.RenderReady(2);
        Director.RenderReady(2);
        Assert.Equal([1, null], Window.EnteredFor.Select(r => r.RenderVersion));
        Assert.Equal([Move, Return], Window.EnteredFor.Select(r => r.Kind));
    }

    /// <summary>The theme changes while the user is in the list. Coming back to the message is still coming back.</summary>
    [Fact]
    public void AMessageRenderedAgainWhileTheUserIsElsewhereIsNotANewOne()
    {
        Open(1);
        Director.RenderReady(1);
        Director.UserPressedKey();
        Window.Where = Pane.List;
        StartPageAgain(2);
        Director.RenderReady(2);
        Director.Request(Pane.Body, Return, "closed");
        Assert.Equal([1, null], Window.EnteredFor.Select(r => r.RenderVersion));
    }

    /// <summary>The next message is rendered twice before it is ready. It is not the one that was read.</summary>
    [Fact]
    public void ANewMessageRenderedAgainBeforeItIsReadyIsStillNew()
    {
        Open(1);
        Director.RenderReady(1);
        Open(2);
        Director.UserPressedKey();
        StartPageAgain(3);
        Director.RenderReady(3);
        Assert.Equal([1, 3], Window.EnteredFor.Select(r => r.RenderVersion));
    }

    /// <summary>Enter on a second message, then Ctrl+4 into the first while the second is fetched.</summary>
    [Fact]
    public void APageThatReplacesTheOneTheUserWentToIsEntered()
    {
        Director.Request(Pane.Body, Move, "open", FocusWait.Render);
        Director.UserPressedKey();
        Director.Request(Pane.Body, Move, "Ctrl+4");
        StartPage(2);
        Director.RenderReady(2);
        Assert.Equal([Pane.Body, Pane.Body], Window.Entered);
        Assert.Equal(2, Window.EnteredFor[^1].RenderVersion);
    }

    /// <summary>Alt+Right in the page, then a key while the next message loads.</summary>
    [Fact]
    public void TheNextMessageIsEnteredWhenAKeyWasPressedInThePageItReplaces()
    {
        Window.Where = Pane.Body;
        Open();
        Director.UserPressedKey();
        Director.RenderReady(1);
        Assert.Equal([Pane.Body], Window.Entered);
        Assert.Equal(1, Window.EnteredFor[^1].RenderVersion);
    }

    // ── Left behind for good ────────────────────────────────────────────────

    /// <summary>Down in the list, and then a refill leaves focus nowhere for a moment as the page loads.</summary>
    [Fact]
    public void AMessageTheUserLeftBehindStaysLeftWhenFocusIsNowhereLater()
    {
        var open = Open();
        Director.UserPressedKey();
        Director.UserPressedKey();
        Window.Where = Pane.Nowhere;
        Assert.False(Director.HasPendingMove);
        Assert.False(Director.IsStillWanted(open));
        Director.RenderReady(1);
        Assert.Empty(Window.Entered);
        Assert.Equal(Superseded, OutcomeOf(open));
    }

    [Fact]
    public void AReturnEndedByAClickIsNotRevivedByAKey()
    {
        Window.Where = Pane.Body;
        var menu = OpenOverlay(Pane.Body);
        Director.UserMoved();
        Window.Where = Pane.Folders;
        Director.UserPressedKey();
        CloseOverlay(menu);
        Assert.Empty(Window.Entered);
        Assert.Equal(Superseded, OutcomeOf(menu));
    }

    [Fact]
    public void AReturnEndedByAKeyIsNotRevivedByLeavingTheProgram()
    {
        Window.Where = Pane.Folders;
        Window.Showing.Remove(Pane.Body);
        Director.Request(Pane.Body, Move, "open", FocusWait.Render);
        Director.UserPressedKey();
        var back = Director.Request(Pane.Body, Return, "closed");   // waits for the page
        Director.UserPressedKey();
        LeaveProgram();
        Window.IsActive = true;
        Window.Showing.Add(Pane.Body);
        StartPage(1);
        Director.RenderReady(1);
        Assert.Empty(Window.Entered);
        Assert.Equal(Superseded, OutcomeOf(back));
    }

    /// <summary>Tab with focus nowhere may go somewhere. Only what it did can say.</summary>
    [Fact]
    public void AKeyThatTakesFocusSomewhereEndsAMoveThatWasWaiting()
    {
        Window.Where = Pane.Nowhere;
        var open = Open();
        Director.UserPressedKey();
        Assert.True(Director.IsStillWanted(open));
        Window.Where = Pane.Folders;
        Director.FocusChanged(Pane.Folders);
        Assert.Equal(Superseded, OutcomeOf(open));
        Director.RenderReady(1);
        Assert.Empty(Window.Entered);
    }

    /// <summary>Shift+Tab out of the page while it is being entered.</summary>
    [Fact]
    public void AKeyThatTakesFocusOutOfThePaneBeingEnteredStopsTheEntry()
    {
        Window.BodyArrivesLater = true;
        Window.WhereWhileArriving = Pane.Body;
        var open = Open();
        Director.RenderReady(1);
        Director.UserPressedKey();
        Window.Where = Pane.Header;
        Director.FocusChanged(Pane.Header);
        Assert.False(Director.IsStillEntering(Window.EnteredFor[^1]));
        Assert.Equal(Superseded, OutcomeOf(open));
    }

    /// <summary>A key pressed before the menu opened is not why focus is back in the list after it.</summary>
    [Fact]
    public void FocusComingBackFromAMenuDoesNotEndAMove()
    {
        Window.Where = Pane.Nowhere;
        var open = Open();
        Director.UserPressedKey();
        var menu = OpenOverlay(Pane.List);
        CloseOverlay(menu);
        Director.FocusChanged(Pane.List);
        Assert.True(Director.IsStillWanted(open));
    }

    // ── Opens that come to nothing ──────────────────────────────────────────

    /// <summary>Escape closes the message while its open is still going into it, or still waiting.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ClosingAMessageThatIsStillOpeningGoesToTheList(bool pageReady)
    {
        Window.BodyArrivesLater = true;
        Window.Where = Pane.Nowhere;
        var open = Open();
        if (pageReady) Director.RenderReady(1);
        Director.UserPressedKey();
        Window.Showing.Remove(Pane.Body);
        Director.PageClosed();
        Director.Request(Pane.List, Return, "message closed");
        Assert.Equal(Cancelled, OutcomeOf(open));
        Assert.Equal(Pane.List, Window.Entered[^1]);
        Assert.Single(Window.Entered, Pane.List);
        Assert.False(Director.IsEntering);
        Director.RenderReady(1);
        Assert.Equal(Pane.List, Window.Entered[^1]);
    }

    /// <summary>The window asks for the list next, on the right row. Going there first would read out another.</summary>
    [Fact]
    public void ClosingAMessageThatIsBeingReturnedToLeavesTheListToTheWindow()
    {
        Window.BodyArrivesLater = true;
        var back = Director.Request(Pane.Body, Return, "activated");
        Window.Showing.Remove(Pane.Body);
        Director.PageClosed();
        Assert.Equal(Cancelled, OutcomeOf(back));
        Assert.False(Director.IsEntering);
        Assert.Equal([Pane.Body], Window.Entered);
        Director.Request(Pane.List, Return, "message closed");
        Assert.Equal([Pane.Body, Pane.List], Window.Entered);
    }

    [Fact]
    public void AMessageThatDoesNotLoadLeavesFocusWhereAReturnMadeMeanwhileWanted()
    {
        Window.Where = Pane.Nowhere;
        var open = Open();
        var back = Director.Request(Pane.Folders, Return, "a dialog closed");
        Director.Cancel(open);
        Assert.Equal(Cancelled, OutcomeOf(open));
        Assert.Equal(Entered, OutcomeOf(back));
        Assert.Equal([Pane.Folders], Window.Entered);
    }

    [Fact]
    public void AMessageThatDoesNotLoadDoesNotLeaveFocusNowhere()
    {
        var open = Open();
        Window.Where = Pane.Nowhere;
        Director.Cancel(open);
        Assert.Equal([Pane.List], Window.Entered);
        Assert.False(Director.IsStillWanted(open));
    }

    [Fact]
    public void AnEntryThatThrowsHasAnOutcomeAndDoesNotHoldUpWhatWasAskedForInsideIt()
    {
        FocusRequest? inner = null;
        Window.WhileEntering = () =>
        {
            inner = Director.Request(Pane.Folders, Return, "inner");
            throw new InvalidOperationException("no focus");
        };
        Assert.Throws<InvalidOperationException>(() => Director.Request(Pane.List, Move, "outer"));
        Assert.Equal(Entered, OutcomeOf(inner!));
        Assert.Contains(Log, line => line.EndsWith("to List (outer): Unavailable", StringComparison.Ordinal));
    }
}

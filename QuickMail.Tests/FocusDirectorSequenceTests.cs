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

    // ── Coming back to the window ───────────────────────────────────────────

    [Fact]
    public void AClickThatActivatesTheWindowWins()
    {
        Window.Where = Pane.Body;
        LeaveProgram();
        Activate(Pane.Body, () =>
        {
            Director.UserClicked();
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

    // ── A new page under the user ───────────────────────────────────────────

    /// <summary>Enter on a second message, then Ctrl+4 into the first while the second is fetched.</summary>
    [Fact]
    public void APageThatReplacesTheOneTheUserWentToIsEntered()
    {
        var second = Director.Request(Pane.Body, Move, "open", FocusWait.Render);
        Director.UserPressedKey();
        Director.Request(Pane.Body, Move, "Ctrl+4");
        Director.RenderStarted(second, 2);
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
        Director.UserClicked();
        Window.Where = Pane.Folders;
        Director.UserPressedKey();
        CloseOverlay(menu);
        Assert.Empty(Window.Entered);
        Assert.Equal(Superseded, OutcomeOf(menu));
    }

    [Fact]
    public void AReturnEndedByAKeyIsNotRevivedByLeavingTheProgram()
    {
        var back = Director.Request(Pane.List, Return, "closed", FocusWait.Row);
        Director.UserPressedKey();
        Window.Where = Pane.Folders;
        LeaveProgram();
        Window.IsActive = true;
        Director.RowReady();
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

    [Fact]
    public void ClosingAMessageThatIsBeingReturnedToGoesToTheList()
    {
        Window.BodyArrivesLater = true;
        var back = Director.Request(Pane.Body, Return, "activated");
        Window.Showing.Remove(Pane.Body);
        Director.PageClosed();
        Assert.Equal(Entered, OutcomeOf(back));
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

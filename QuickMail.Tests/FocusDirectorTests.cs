using System;
using System.Linq;
using QuickMail.Helpers;
using Xunit;
using static QuickMail.Helpers.FocusOutcome;
using static QuickMail.Helpers.FocusRequestKind;

namespace QuickMail.Tests;

/// <summary>What the focus director does with each request (#1555), on a window that is only a few variables.</summary>
public class FocusDirectorTests : FocusDirectorHarness
{
    // ── Moving at once ──────────────────────────────────────────────────────

    [Fact]
    public void AMoveWithNothingToWaitForRunsAtOnce()
    {
        var request = Director.Request(Pane.Folders, Move, "Ctrl+2");
        Assert.Equal([Pane.Folders], Window.Entered);
        Assert.Equal(Entered, OutcomeOf(request));
    }

    [Fact]
    public void GoingToTheMessageFromTheMessageDoesNothing()
    {
        Window.Where = Pane.Body;
        Assert.Equal(AlreadyThere, OutcomeOf(Director.Request(Pane.Body, Move, "Ctrl+4")));
        Assert.Empty(Window.Entered);
    }

    /// <summary>Another message opened from the message, as Ctrl+Tab does, is entered.</summary>
    [Fact]
    public void ANewPageIsEnteredFromTheMessage()
    {
        Window.Where = Pane.Body;
        var open = Open();
        Director.RenderReady(1);
        Assert.Equal(Entered, OutcomeOf(open));
        Assert.Equal([Pane.Body], Window.Entered);
    }

    /// <summary>Ctrl+0 on the third button goes to the first.</summary>
    [Fact]
    public void AnotherPaneIsEnteredAgainFromItself()
    {
        Window.Where = Pane.Toolbar;
        Assert.Equal(Entered, OutcomeOf(Director.Request(Pane.Toolbar, Move, "Ctrl+0")));
        Assert.Equal([Pane.Toolbar], Window.Entered);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AMoveToAPlaceThatCannotTakeFocusLeavesTheUserWhereTheyAre(bool showing)
    {
        if (showing) Window.Refusing.Add(Pane.Body);
        else Window.Showing.Remove(Pane.Body);
        Assert.Equal(Unavailable, OutcomeOf(Director.Request(Pane.Body, Move, "Ctrl+4")));
        Assert.Equal(Pane.List, Window.Where);
        Assert.Empty(Window.Entered);
    }

    // ── A slow load ─────────────────────────────────────────────────────────

    [Fact]
    public void AMessageIsEnteredWhenItsPageHasLoadedAndOnlyOnce()
    {
        var open = Open(render: 7);
        Assert.Null(OutcomeOf(open));
        Assert.True(Director.HasPendingMove);

        Director.RenderReady(6);   // an earlier page, overtaken
        Assert.Empty(Window.Entered);

        Director.RenderReady(7);
        Director.RenderReady(7);
        Director.WindowActivated();
        Assert.Equal([Pane.Body], Window.Entered);
        Assert.Equal(Entered, OutcomeOf(open));
        Assert.False(Director.HasPendingMove);
    }

    [Fact]
    public void AMessageDoesNotTakeFocusFromAUserWhoMovedOn()
    {
        var open = Open();
        Director.UserPressedKey();   // Down, in the list
        Assert.False(Director.HasPendingMove);
        Assert.Equal(Superseded, OutcomeOf(open));
        Director.RenderReady(1);
        Assert.Empty(Window.Entered);
    }

    [Theory]
    [InlineData(Pane.List)]
    [InlineData(Pane.Nowhere)]   // the exception for keys that go nowhere does not cover clicks
    public void AClickIsMovingOnToo(Pane where)
    {
        Window.Where = where;
        var open = Open();
        Director.UserMoved();
        Director.RenderReady(1);
        Assert.Equal(Superseded, OutcomeOf(open));
        Assert.Empty(Window.Entered);
    }

    /// <summary>Down while nothing has focus, to hear whether anything is there, goes nowhere.</summary>
    [Fact]
    public void KeysPressedWithFocusNowhereDoNotEndAMove()
    {
        Window.Where = Pane.Nowhere;
        var open = Open();
        Director.UserPressedKey();
        Assert.True(Director.HasPendingMove);
        Director.RenderReady(1);
        Assert.Equal(Entered, OutcomeOf(open));
        Assert.Equal([Pane.Body], Window.Entered);
    }

    /// <summary>
    /// The window need not say whether a command chosen from a menu or the palette moved focus: what the command asks for
    /// takes the place of the way back.
    /// </summary>
    [Theory]
    [InlineData(FocusRequestKind.Move)]
    [InlineData(FocusRequestKind.Return)]
    public void WhereAChosenCommandGoesTakesThePlaceOfTheWayBack(FocusRequestKind kind)
    {
        Window.Where = Pane.Nowhere;
        var menu = Director.OverlayOpened(Pane.List, "a menu");
        var command = Director.Request(Pane.Folders, kind, "the command");
        Assert.Empty(Window.Entered);

        Director.OverlayClosed(menu);

        Assert.Equal([Pane.Folders], Window.Entered);
        Assert.Equal((Entered, Superseded), (OutcomeOf(command), OutcomeOf(menu)));
    }

    [Fact]
    public void F6WhileAMessageLoadsWins()
    {
        var open = Director.Request(Pane.Body, Move, "open", FocusWait.Render);
        Director.UserPressedKey();
        Director.Request(Pane.Toolbar, Move, "F6");
        Assert.Equal(Superseded, OutcomeOf(open));
        Assert.False(Director.IsStillWanted(open));
        StartPage(2);
        Director.RenderReady(2);
        Assert.Equal([Pane.Toolbar], Window.Entered);
    }

    [Fact]
    public void TheNewerOfTwoMessagesIsEntered()
    {
        var first = Open(1);
        var second = Open(2);
        Director.RenderReady(1);
        Assert.Empty(Window.Entered);
        Director.RenderReady(2);
        Assert.Equal(Superseded, OutcomeOf(first));
        Assert.Equal(Entered, OutcomeOf(second));
        Assert.Equal([Pane.Body], Window.Entered);
    }

    [Fact]
    public void AMessageThatDidNotLoadIsWithdrawn()
    {
        var open = Open();
        Director.Cancel(open);
        Director.Cancel(open);
        Director.RenderReady(1);
        Assert.Equal(Cancelled, OutcomeOf(open));
        Assert.Empty(Window.Entered);
    }

    [Fact]
    public void CancellingAnOldRequestLeavesTheNewOne()
    {
        var old = Open(1);
        var current = Open(2);
        Director.Cancel(old);
        Director.RenderReady(2);
        Assert.Equal(Entered, OutcomeOf(current));
    }

    // ── How a render can end ────────────────────────────────────────────────

    /// <summary>The theme changes while a message loads: its open goes on to the page rendered in its place.</summary>
    [Fact]
    public void AMessageRenderedAgainBeforeItIsReadyIsEnteredOnce()
    {
        var open = Open(1);
        StartPageAgain(2);
        Director.RenderReady(1);
        Assert.Empty(Window.Entered);
        Director.RenderReady(2);
        Assert.Equal(Entered, OutcomeOf(open));
        Assert.Equal(2, Assert.Single(Window.EnteredFor).RenderVersion);
    }

    /// <summary>The message on show is rendered again while the next one is still being fetched.</summary>
    [Fact]
    public void AnotherMessagesPageDoesNotStandForOneThatIsStillBeingFetched()
    {
        var open = Director.Request(Pane.Body, Move, "open", FocusWait.Render);
        StartPageAgain(1);
        Director.RenderReady(1);
        Assert.Empty(Window.Entered);
        StartPage(2);
        Director.RenderReady(2);
        Assert.Equal(Entered, OutcomeOf(open));
    }

    [Theory]
    [InlineData(Pane.List, false)]
    [InlineData(Pane.Nowhere, true)]
    public void APageThatFailsToRenderEndsItsOpenAndLeavesFocusSomewhere(Pane where, bool goesToTheList)
    {
        var open = Open();
        Window.Where = where;
        Director.RenderFailed(1);
        Assert.Equal(Cancelled, OutcomeOf(open));
        Assert.False(Director.HasPendingMove);
        Assert.Equal(goesToTheList ? [Pane.List] : [], Window.Entered);
    }

    /// <summary>
    /// The browser or the page's process ends, and the message is still open. The list's selected row can be another
    /// message, and a command there acts on that one. Focus that was in the page, or on its way, goes to the header.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenThePageWithFocusIsLostTheHeaderHasIt(bool onItsWay)
    {
        Open();
        Window.BodyArrivesLater = onItsWay;
        Director.RenderReady(1);
        LoseThePage();
        Assert.Equal([Pane.Body, Pane.Header], Window.Entered);
    }

    [Fact]
    public void WhenThePageIsLostFocusElsewhereStays()
    {
        Open();
        Director.RenderReady(1);
        Window.Where = Pane.Folders;
        Window.Showing.Remove(Pane.Body);
        Director.PageLost(1);
        Assert.Equal([Pane.Body], Window.Entered);
    }

    /// <summary>The user was in the page when they left, or opened a menu from it.</summary>
    [Theory]
    [InlineData("another program")]
    [InlineData("a menu")]
    public void ComingBackToAPageLostMeanwhileGoesToTheHeader(string from)
    {
        Open();
        Director.RenderReady(1);
        if (from == "a menu")
        {
            var menu = OpenOverlay(Pane.Body);
            LoseThePage();
            CloseOverlay(menu);
        }
        else
        {
            LeaveProgram();
            LoseThePage();
            Activate(Pane.Body);
        }
        Assert.Equal([Pane.Body, Pane.Header], Window.Entered);
    }

    /// <summary>What was lost says nothing about the messages after it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AfterALostPageTheNextFailureGoesToTheListAsBefore(bool closedFirst)
    {
        Open(1);
        Director.RenderReady(1);
        LoseThePage();
        if (closedFirst) Director.PageClosed();
        Open(2);
        Window.Where = Pane.Nowhere;
        Director.RenderFailed(2);
        Assert.Equal(Pane.List, Window.Where);
    }

    private void LoseThePage()
    {
        Window.Showing.Remove(Pane.Body);
        Window.Where = Pane.Nowhere;
        Director.PageLost(1);
    }

    /// <summary>Also when the user had moved on, so that the page after it isn't taken for one that never came.</summary>
    [Fact]
    public void AfterAPageThatFailedTheOneOnShowIsStillEnteredAsBefore()
    {
        Open(1);
        Director.RenderReady(1);
        Director.UserPressedKey();
        StartPageAgain(2);
        Director.RenderFailed(2);
        Window.Where = Pane.List;
        Director.Request(Pane.Body, Return, "closed");
        Assert.Null(Window.EnteredFor[^1].RenderVersion);
    }

    /// <summary>The theme changes while the next message is fetched, and then that fails to load.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReplacedPageIsEnteredOnceNothingElseIsWaiting(bool byCtrl4)
    {
        Open(1);
        Director.RenderReady(1);
        var next = Director.Request(Pane.Body, Move, "next message", FocusWait.Render);
        StartPageAgain(2);
        Director.RenderReady(2);
        Assert.Equal([Pane.Body], Window.Entered);
        if (byCtrl4)
        {
            Director.UserPressedKey();
            Assert.Equal(Entered, OutcomeOf(Director.Request(Pane.Body, Move, "Ctrl+4")));
        }
        Director.Cancel(next);
        Assert.Equal([1, null], Window.EnteredFor.Select(r => r.RenderVersion));
    }

    /// <summary>The user is busy in it by the time the next message fails to load.</summary>
    [Fact]
    public void AReplacedPageTheUserPressedAKeyInIsLeftAloneLater()
    {
        Window.Where = Pane.Body;
        var next = Director.Request(Pane.Body, Move, "next message", FocusWait.Render);
        StartPageAgain(1);
        Director.RenderReady(1);
        Director.UserPressedKey();
        Director.Cancel(next);
        Assert.Empty(Window.Entered);
    }

    /// <summary>A page that won't take focus is tried once, not for ever.</summary>
    [Fact]
    public void AReplacedPageThatRefusesFocusIsTriedOnce()
    {
        Window.Where = Pane.Body;
        Window.BodyArrivesLater = true;
        Window.WhereWhileArriving = Pane.Body;
        Window.Showing.Remove(Pane.List);
        Window.Refusing.Add(Pane.Header);
        Window.Refusing.Add(Pane.Toolbar);
        StartPageAgain(1);
        Director.RenderReady(1);
        Director.EntryFailed(Window.EnteredFor[^1]);
        Director.WindowActivated();
        Assert.Equal([Pane.Body], Window.Entered);
    }

    /// <summary>
    /// A message chosen in the tab list, which closes over the page. Windows has put focus back in it, and sent in again a
    /// screen reader hears it arrive twice (#1515). An entry that was interrupted finds that out again.
    /// </summary>
    [Theory]
    [InlineData(Pane.Body, true)]
    [InlineData(Pane.Nowhere, false)]
    public void AnEntryKnowsThatFocusCameBackToThePageWithTheWindow(Pane where, bool isThere)
    {
        Window.BodyArrivesLater = true;
        Director.WindowDeactivated();
        Window.IsActive = false;
        Open();
        Director.RenderReady(1);
        Assert.Empty(Window.Entered);

        Window.IsActive = true;
        Window.Where = where;
        Director.WindowActivated();
        Assert.Equal(isThere, Assert.Single(Window.EnteredFor).FocusCameBackToThePage);

        Director.OverlayClosed(Director.OverlayOpened(Pane.Body, "a menu"));
        Assert.Equal(2, Window.Entered.Count);
        Assert.False(Window.EnteredFor[^1].FocusCameBackToThePage);
    }

    /// <summary>A message opened from the one that has focus is sent focus as ever: its page is a new one.</summary>
    [Fact]
    public void AMessageOpenedFromAnotherDoesNotCountFocusAsBack()
    {
        ReadThenGoToTheList();
        Window.Where = Pane.Body;
        Open(render: 9);
        Director.RenderReady(9);
        Assert.False(Window.EnteredFor[^1].FocusCameBackToThePage);
    }

    /// <summary>Reading, then away and back: the page has been entered, so it is not entered from its top.</summary>
    [Fact]
    public void ComingBackToAMessageThatWasOpenedAndReadIsNotANewPage()
    {
        Open();
        Director.RenderReady(1);
        LeaveProgram();
        Activate(Pane.Body);
        Assert.Equal([1, null], Window.EnteredFor.Select(r => r.RenderVersion));
    }

    /// <summary>A page that failed leaves the one before it, which focus has not been in.</summary>
    [Fact]
    public void AfterAPageThatFailedOneNeverEnteredIsStillNew()
    {
        Open(1);
        Director.UserPressedKey();
        Director.RenderReady(1);
        StartPageAgain(2);
        Director.RenderFailed(2);
        Director.Request(Pane.Body, Move, "F6");
        Assert.Equal(1, Assert.Single(Window.EnteredFor).RenderVersion);
    }

    /// <summary>Tab into a page that is about to be replaced is not having been in the new one.</summary>
    [Fact]
    public void GoingIntoAPageAboutToBeReplacedDoesNotCountForTheNewOne()
    {
        StartPageAgain(1);
        Director.UserPressedKey();
        Window.Where = Pane.Body;
        Director.FocusChanged(Pane.Body);
        Director.RenderReady(1);
        Assert.Equal(1, Assert.Single(Window.EnteredFor).RenderVersion);
    }

    [Fact]
    public void APageReplacedWhileTheUserIsElsewhereDoesNotTakeFocus()
    {
        Open(1);
        Director.RenderReady(1);
        Director.UserPressedKey();
        Window.Where = Pane.List;
        StartPageAgain(2);
        Director.RenderReady(2);
        Assert.Equal([Pane.Body], Window.Entered);
    }

    /// <summary>F6 into a message being rendered again waits there for its page, and is not sent in again when it is ready.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void APageEnteredWhileItLoadsIsEnteredOnce(bool readyFirst)
    {
        ReadThenGoToTheList();
        StartPageAgain(3);
        var f6 = Director.Request(Pane.Body, Move, "F6");
        Assert.Equal(3, Window.EnteredFor[^1].RenderVersion);
        if (readyFirst) Director.RenderReady(3);
        Land();
        if (!readyFirst) Director.RenderReady(3);
        Director.WindowActivated();
        Assert.Equal(Entered, OutcomeOf(f6));
        Assert.Equal([Pane.Body, Pane.Body], Window.Entered);
    }

    /// <summary>Ctrl+4 once a message has loaded and before its page has. Going in then would be into a blank page, and
    /// would stand for the real entry.</summary>
    [Theory]
    [InlineData(Move)]
    [InlineData(Return)]
    public void ANewMessageIsNotEnteredBeforeItsPageIsReady(FocusRequestKind kind)
    {
        Open(1);
        Director.UserPressedKey();
        var key = Director.Request(Pane.Body, kind, "Ctrl+4");
        Assert.True(Director.IsMessageOnItsWay);
        Assert.Empty(Window.Entered);

        Director.RenderReady(1);
        Assert.False(Director.IsMessageOnItsWay);
        Assert.Equal(Entered, OutcomeOf(key));
        Assert.Equal(1, Assert.Single(Window.EnteredFor).RenderVersion);
    }

    /// <summary>A message rendered again is entered at once. If its page is slower than the entry waits, the entry has not
    /// landed, and the page is entered when it is ready.</summary>
    [Theory]
    [InlineData(Move)]
    [InlineData(Return)]
    public void AnEntryThatGaveUpBeforeItsPageWasReadyIsMadeAgainWhenItIs(FocusRequestKind kind)
    {
        ReadThenGoToTheList();
        StartPageAgain(2);
        var request = Director.Request(Pane.Body, kind, "back");
        Director.EntryFailed(Window.EnteredFor[^1]);
        Director.WindowActivated();
        Assert.Null(OutcomeOf(request));
        Assert.Equal(2, Window.Entered.Count);

        Director.RenderReady(2);
        Assert.Equal(3, Window.Entered.Count);
        Assert.Equal(2, Window.EnteredFor[^1].RenderVersion);
        Land();
        Assert.Equal(Entered, OutcomeOf(request));
    }

    [Theory]
    [InlineData(Move)]
    [InlineData(Return)]
    public void AnEntryWaitingForItsPageEndsWhenTheMessageCloses(FocusRequestKind kind)
    {
        ReadThenGoToTheList();
        StartPageAgain(2);
        var request = Director.Request(Pane.Body, kind, "back");
        Director.EntryFailed(Window.EnteredFor[^1]);
        Window.Showing.Remove(Pane.Body);
        Director.PageClosed();
        Assert.Equal(Cancelled, OutcomeOf(request));
    }

    /// <summary>The page has had as long as it gets, and still shows nothing. Focus is in it, and stays, but it has not
    /// been read: going to it again starts from its top.</summary>
    [Theory]
    [InlineData(Move)]
    [InlineData(Return)]
    public void AnEntryThatGaveUpInAReadyPageLeavesFocusThereAndThePageNew(FocusRequestKind kind)
    {
        Window.BodyArrivesLater = true;
        Window.WhereWhileArriving = Pane.Body;
        Open(1);
        Director.UserPressedKey();
        Director.RenderReady(1);
        var request = Director.Request(Pane.Body, kind, "back");
        Director.EntryFailed(Window.EnteredFor[^1]);
        Assert.Equal(Unavailable, OutcomeOf(request));
        Assert.Equal([Pane.Body], Window.Entered);

        Director.Request(Pane.Body, Move, "Ctrl+4");
        Assert.Equal([1, 1], Window.EnteredFor.Select(r => r.RenderVersion));
    }

    /// <summary>The message has been read, focus is in the list, and the page takes several turns from here on.</summary>
    private void ReadThenGoToTheList()
    {
        Open(1);
        Director.RenderReady(1);
        Director.UserPressedKey();
        Window.Where = Pane.List;
        Window.BodyArrivesLater = true;
        Window.WhereWhileArriving = Pane.Body;
    }

    /// <summary>The page being entered is replaced: the entry starts again, on the new one.</summary>
    [Fact]
    public void AnEntryGoesOnToThePageThatReplacesItsOwn()
    {
        Window.BodyArrivesLater = true;
        var open = Open(1);
        Director.RenderReady(1);
        var first = Window.EnteredFor[^1];
        StartPageAgain(2);
        Assert.False(Director.IsStillEntering(first));
        Director.EntryFailed(first);   // the entry that was stopped has nothing to say
        Assert.Null(OutcomeOf(open));
        Assert.Equal(2, Window.EnteredFor[^1].RenderVersion);
        Land();
        Assert.Equal(Entered, OutcomeOf(open));
    }

    /// <summary>
    /// A menu closes while the message is being rendered again. The page on show is about to go, and can't say when it is
    /// done: the entry is for the one that takes its place, whichever came first.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AReturnWhileTheMessageIsRenderedAgainIsToTheNewPage(bool returnFirst)
    {
        Open(1);
        Director.RenderReady(1);
        Director.UserPressedKey();
        Window.BodyArrivesLater = true;
        Window.WhereWhileArriving = Pane.Body;
        if (returnFirst) Director.Request(Pane.Body, Return, "a menu closed");
        StartPageAgain(2);
        if (!returnFirst) Director.Request(Pane.Body, Return, "a menu closed");

        Assert.Equal(2, Window.EnteredFor[^1].RenderVersion);
        Director.RenderReady(2);
        var entries = Window.Entered.Count;
        Land();
        Director.WindowActivated();
        Assert.Equal(entries, Window.Entered.Count);
    }

    /// <summary>A click in the page is not reported as a click. Ctrl+3 while the list has no rows yet, then the click: the
    /// rows, when they come, must not take focus out of the message.</summary>
    [Fact]
    public void FocusGoingToThePageEndsAnEntryElsewhere()
    {
        Window.ListArrivesLater = true;
        var list = Director.Request(Pane.List, Move, "Ctrl+3");
        var entry = Window.EnteredFor[^1];
        Assert.True(Director.IsStillEntering(entry));

        Window.Where = Pane.Body;
        Director.FocusChanged(Pane.Body);

        Assert.False(Director.IsStillEntering(entry));
        Assert.Equal(Superseded, OutcomeOf(list));
    }

    /// <summary>The user went into the page with Tab or a click and read on: coming back keeps their place.</summary>
    [Fact]
    public void AReturnToAPageTheUserWentIntoThemselvesIsNotANewPage()
    {
        Open();
        Director.UserPressedKey();
        Director.RenderReady(1);
        Director.UserPressedKey();
        Window.Where = Pane.Body;
        Director.FocusChanged(Pane.Body);
        LeaveProgram();
        Activate(Pane.Body);
        Assert.Null(Assert.Single(Window.EnteredFor).RenderVersion);
    }

    // ── An entry that takes several turns ───────────────────────────────────

    /// <summary>In the page it changes nothing: that is where they are being taken.</summary>
    [Theory]
    [InlineData(Pane.Nowhere, true)]
    [InlineData(Pane.Body, true)]
    [InlineData(Pane.List, false)]
    public void AKeyEndsALongEntryOnlyWhenTheUserIsElsewhere(Pane where, bool goesOn)
    {
        Window.BodyArrivesLater = true;
        var open = Open();
        Director.RenderReady(1);
        var entry = Assert.Single(Window.EnteredFor);
        Assert.True(Director.IsStillEntering(entry));
        Window.Where = where;
        Director.UserPressedKey();
        Assert.Equal(goesOn, Director.IsStillEntering(entry));
        Assert.Equal(goesOn ? null : Superseded, OutcomeOf(open));
    }

    [Fact]
    public void AClickEndsALongEntry()
    {
        Window.BodyArrivesLater = true;
        Open();
        Director.RenderReady(1);
        Director.UserMoved();
        Assert.False(Director.IsStillEntering(Window.EnteredFor[^1]));
        Assert.False(Director.IsEntering);
    }

    [Fact]
    public void ALongEntryStopsForANewerRequestAndNotForAWeakerOne()
    {
        Window.BodyArrivesLater = true;
        var open = Open();
        Director.RenderReady(1);
        var entry = Assert.Single(Window.EnteredFor);
        Director.Request(Pane.List, Return, "a dialog closed");
        Assert.Equal(Superseded, OutcomeOf(Director.Request(Pane.List, Repair, "nowhere")));
        Assert.True(Director.IsStillEntering(entry));

        Director.Request(Pane.Folders, Move, "Ctrl+2");
        Assert.False(Director.IsStillEntering(entry));
        Assert.Equal(Superseded, OutcomeOf(open));
        Director.EntryLanded(entry);   // too late
        Assert.Equal([Pane.Body, Pane.Folders], Window.Entered);
    }

    [Theory]
    [InlineData(Move)]
    [InlineData(Return)]
    [InlineData(Repair)]
    public void ARequestForThePaneBeingEnteredIsMerged(FocusRequestKind kind)
    {
        Window.BodyArrivesLater = true;
        Director.Request(Pane.Body, Return, "closed");
        Assert.Equal(Merged, OutcomeOf(Director.Request(Pane.Body, kind, "again")));
        Assert.Equal([Pane.Body], Window.Entered);
    }

    [Fact]
    public void AKeyThatCannotDoAnythingDoesNotStopALongEntry()
    {
        Window.BodyArrivesLater = true;
        Window.Showing.Remove(Pane.Search);
        var back = Director.Request(Pane.Body, Return, "closed");
        Assert.Equal(Unavailable, OutcomeOf(Director.Request(Pane.Search, Move, "Go to Search")));
        Land();
        Assert.Equal(Entered, OutcomeOf(back));
        Assert.Equal([Pane.Body], Window.Entered);
    }

    /// <summary>Alt just as the message arrives. Going on would take focus out of the menu.</summary>
    [Fact]
    public void ALongEntryStopsForAMenuAndStartsAgainWhenItCloses()
    {
        Window.BodyArrivesLater = true;
        var open = Open();
        Director.RenderReady(1);
        var entry = Window.EnteredFor[^1];
        var menu = OpenOverlay(Pane.Body);
        Assert.False(Director.IsStillEntering(entry));
        Assert.True(Director.IsStillWanted(open));

        CloseOverlay(menu);
        Assert.False(Director.IsStillEntering(entry));   // that one stopped; this is another
        Land();
        Assert.Equal([Pane.Body, Pane.Body], Window.Entered);
        Assert.Equal(Entered, OutcomeOf(open));
        Assert.Equal(Superseded, OutcomeOf(menu));
    }

    [Fact]
    public void AStandInThatFailsGivesWayToTheNext()
    {
        Window.BodyArrivesLater = true;
        Window.Showing.Remove(Pane.List);
        Window.Showing.Remove(Pane.Search);
        var back = Director.Request(Pane.Search, Return, "closed");
        FailToLand();
        Assert.Equal([Pane.Body, Pane.Header], Window.Entered);
        Assert.Equal(Entered, OutcomeOf(back));
    }

    [Fact]
    public void AMoveThatFailsAfterItBeganLeavesTheUserWhereTheyAreUnlessThatIsNowhere()
    {
        Window.BodyArrivesLater = true;
        Window.WhereWhileArriving = Pane.List;
        var stays = Director.Request(Pane.Body, Move, "Ctrl+4");
        Director.EntryFailed(Window.EnteredFor[^1]);
        Assert.Equal(Unavailable, OutcomeOf(stays));
        Assert.Equal([Pane.Body], Window.Entered);

        Director.Request(Pane.Body, Move, "Ctrl+4");
        FailToLand();
        Assert.Equal(Pane.List, Window.Where);
        Assert.Equal([Pane.Body, Pane.Body, Pane.List], Window.Entered);
    }

    /// <summary>The message stands in for a search that has gone. Ctrl+F then opens the search.</summary>
    [Fact]
    public void AKeyForThePlaceAStandInIsForStillGoesThere()
    {
        Window.BodyArrivesLater = true;
        Window.Showing.Remove(Pane.List);
        Window.Showing.Remove(Pane.Search);
        Director.Request(Pane.Search, Return, "closed");
        Window.Showing.Add(Pane.Search);
        Assert.Equal(Merged, OutcomeOf(Director.Request(Pane.Body, Return, "again")));
        Assert.Equal(Entered, OutcomeOf(Director.Request(Pane.Search, Move, "Ctrl+F")));
        Assert.Equal([Pane.Body, Pane.Search], Window.Entered);
    }

    /// <summary>Next message, pressed again before the first has been entered.</summary>
    [Fact]
    public void TheNextMessageIsNotMergedWithTheOneBeingEntered()
    {
        Window.BodyArrivesLater = true;
        var first = Open(1);
        Director.RenderReady(1);
        var second = Open(2);
        Assert.Equal(Superseded, OutcomeOf(first));
        Director.RenderReady(2);
        Land();
        Assert.Equal(Entered, OutcomeOf(second));
        Assert.Equal([1, 2], Window.EnteredFor.Select(r => r.RenderVersion));
    }

    [Fact]
    public void AReturnToAPaneThatRefusesFocusGivesWayToAStandIn()
    {
        Window.Refusing.Add(Pane.Body);
        Assert.Equal(Entered, OutcomeOf(Director.Request(Pane.Body, Return, "closed")));
        Assert.Equal([Pane.List], Window.Entered);
        Assert.False(Director.IsEntering);
    }

    // ── Other windows, and other programs ───────────────────────────────────

    /// <summary>One that became active and lost it again before the later turn waits for the next time.</summary>
    [Fact]
    public void AnActivationThatDidNotLastDoesNotCompleteItsReturn()
    {
        Window.IsActive = false;
        var back = Director.Request(Pane.Body, Return, "activated", FocusWait.Activation);
        Director.WindowActivated();
        Window.IsActive = true;
        CloseOverlay(OpenOverlay(Pane.Body));   // anything else that makes what can run do so
        Assert.Null(OutcomeOf(back));
        Director.WindowActivated();
        Assert.Equal(Entered, OutcomeOf(back));
    }

    [Fact]
    public void AnActivationCanHappenWhileItsReturnIsBehindAMove()
    {
        var open = Open();
        var back = Director.Request(Pane.Folders, Return, "activated", FocusWait.Activation);
        Director.WindowActivated();
        Director.Cancel(open);
        Assert.Equal(Entered, OutcomeOf(back));
    }

    [Fact]
    public void ARequestIsHeldUntilTheWindowIsActive()
    {
        Window.IsActive = false;
        var request = Director.Request(Pane.Body, Return, "a message window closed");
        Director.WindowActivated();   // another window became active before this ran
        Assert.Null(OutcomeOf(request));
        Window.IsActive = true;
        Director.WindowActivated();
        Assert.Equal(Entered, OutcomeOf(request));
        Assert.Equal([Pane.Body], Window.Entered);
    }

    /// <summary>Move to Main Window: the message opens while its old window is still closing.</summary>
    [Fact]
    public void ChangingBetweenQuickMailsWindowsDoesNotEndAMove()
    {
        var open = Open();
        LeaveWindow();
        Director.RenderReady(1);
        Assert.Empty(Window.Entered);
        Activate(Pane.List);
        Assert.Equal(Entered, OutcomeOf(open));
        Assert.Equal([Pane.Body], Window.Entered);
    }

    /// <summary>With focus nowhere too: the exception is for keys.</summary>
    [Theory]
    [InlineData(Pane.List)]
    [InlineData(Pane.Nowhere)]
    public void LeavingForAnotherProgramEndsAMove(Pane where)
    {
        Window.Where = where;
        var open = Open();
        LeaveProgram();
        Director.RenderReady(1);
        Window.IsActive = true;
        Director.WindowActivated();
        Assert.Equal(Superseded, OutcomeOf(open));
        Assert.Empty(Window.Entered);
    }

    [Fact]
    public void LeavingForAnotherProgramEndsAMoveAndKeepsTheReturnBehindIt()
    {
        var open = Open();
        var back = Director.Request(Pane.Folders, Return, "a dialog closed");
        LeaveProgram();
        Assert.Equal(Superseded, OutcomeOf(open));
        Window.IsActive = true;
        Director.WindowActivated();
        Assert.Equal(Entered, OutcomeOf(back));
    }

    /// <summary>The palette is still open when the user goes to another program and back.</summary>
    [Fact]
    public void LeavingForAnotherProgramDoesNotEndAReturn()
    {
        var back = OpenOverlay(Pane.Body, "palette");
        LeaveProgram();
        Window.IsActive = true;
        Director.WindowActivated();
        Assert.Empty(Window.Entered);
        CloseOverlay(back);
        Assert.Equal(Entered, OutcomeOf(back));
        Assert.Equal([Pane.Body], Window.Entered);
    }

    [Fact]
    public void ComingBackReturnsOnceTheLaterTurnComes()
    {
        Window.Where = Pane.Body;
        LeaveProgram();
        Activate(Pane.Body, () => Assert.Empty(Window.Entered));
        Assert.Equal([Pane.Body], Window.Entered);
    }

    /// <summary>A click on an empty part of the window ends the Return and moves focus nowhere. The window then asks for a Repair.</summary>
    [Fact]
    public void AfterAClickThatWentNowhereARepairGoesBackToTheMessage()
    {
        LeaveProgram();
        Window.Where = Pane.Nowhere;
        Activate(Pane.Body, Director.UserMoved);
        Assert.Empty(Window.Entered);
        Director.Request(Pane.Body, Repair, "activated by a click");
        Assert.Equal([Pane.Body], Window.Entered);
    }

    // ── Things closing ──────────────────────────────────────────────────────

    [Fact]
    public void KeysInAMenuDoNotEndItsReturn()
    {
        Window.Where = Pane.Body;
        var back = OpenOverlay(Pane.Body);
        Director.UserPressedKey();
        Director.UserPressedKey();
        CloseOverlay(back);
        Assert.Equal(Entered, OutcomeOf(back));
        Assert.Equal([Pane.Body], Window.Entered);
    }

    [Fact]
    public void AClickElsewhereWhileAMenuIsOpenWins()
    {
        var back = OpenOverlay(Pane.Body);
        Director.UserMoved();
        Window.Where = Pane.Folders;
        CloseOverlay(back);
        Assert.Equal(Superseded, OutcomeOf(back));
        Assert.Empty(Window.Entered);
    }

    [Fact]
    public void ClosingAMenuTwiceReturnsOnce()
    {
        var first = OpenOverlay(Pane.Body);
        CloseOverlay(first);
        var second = OpenOverlay(Pane.Body);
        CloseOverlay(first);
        Assert.Null(OutcomeOf(second));
        Assert.Equal([Pane.Body], Window.Entered);
    }

    /// <summary>The palette's command runs before the palette is reported closed.</summary>
    [Fact]
    public void ACommandThatMovesFocusBeatsTheReturn()
    {
        var back = OpenOverlay(Pane.Body, "palette");
        Director.Request(Pane.Folders, Move, "Go to Folders");
        Assert.Empty(Window.Entered);
        CloseOverlay(back);
        Assert.Equal(Superseded, OutcomeOf(back));
        Assert.Equal([Pane.Folders], Window.Entered);
    }

    /// <summary>A menu's command runs after focus is back, because commands read where it is.</summary>
    [Fact]
    public void AMenusReturnRunsBeforeItsCommand()
    {
        var back = OpenOverlay(Pane.Body);
        CloseOverlay(back);
        Assert.Equal(Pane.Body, Window.Where);
        Director.Request(Pane.Folders, Move, "Go to Folders");
        Assert.Equal([Pane.Body, Pane.Folders], Window.Entered);
    }

    /// <summary>Focus set by a command without asking the director.</summary>
    [Fact]
    public void ACommandThatPutFocusSomewhereItselfEndsTheReturn()
    {
        var back = OpenOverlay(Pane.Body, "palette");
        Window.Where = Pane.Search;
        Director.UserMoved();
        CloseOverlay(back);
        Assert.Equal(Superseded, OutcomeOf(back));
        Assert.Empty(Window.Entered);
    }

    /// <summary>Also when a message was on its way before the palette opened.</summary>
    [Fact]
    public void ACommandThatPutFocusSomewhereItselfEndsAWaitingMoveToo()
    {
        var open = Open();
        var palette = OpenOverlay(Pane.List, "palette");
        Window.Where = Pane.Search;
        Director.UserMoved();
        CloseOverlay(palette);
        Director.RenderReady(1);
        Assert.Equal(Superseded, OutcomeOf(open));
        Assert.Equal(Superseded, OutcomeOf(palette));
        Assert.Empty(Window.Entered);
    }

    /// <summary>Alt and a letter no menu has.</summary>
    [Fact]
    public void AMenuThatDidNotOpenIsWithdrawnAndHoldsNothingUp()
    {
        var menu = Director.OverlayOpened(Pane.List, "Alt+Q");
        Director.Cancel(menu);
        Director.Request(Pane.Folders, Move, "Ctrl+2");
        Assert.Equal([Pane.Folders], Window.Entered);
    }

    /// <summary>The click closed the menu, whether or not the window goes on to say so.</summary>
    [Fact]
    public void AClickOutsideAMenuMeansNothingIsHeldForIt()
    {
        OpenOverlay(Pane.Body);
        Director.UserMoved();
        Director.Request(Pane.Folders, Move, "Ctrl+2");
        Assert.Equal([Pane.Folders], Window.Entered);
    }

    /// <summary>The window asks for the Repair on a later turn, when it can see that the click put focus nowhere.</summary>
    [Fact]
    public void AfterAClickThatOnlyClosedAMenuARepairGoesBackToTheMessage()
    {
        var menu = OpenOverlay(Pane.Body);
        Director.UserMoved();
        CloseOverlay(menu);
        Assert.Empty(Window.Entered);
        Director.Request(Pane.Body, Repair, "a click closed the menu");
        Assert.Equal([Pane.Body], Window.Entered);
    }

    [Fact]
    public void ACommandThatCannotMoveFocusDoesNotStopAMessageBeingOpened()
    {
        Window.Showing.Remove(Pane.Search);
        var open = Open();
        var palette = OpenOverlay(Pane.List, "palette");
        Assert.Equal(Unavailable, OutcomeOf(Director.Request(Pane.Search, Move, "Go to Search")));
        CloseOverlay(palette);
        Director.RenderReady(1);
        Assert.Equal(Entered, OutcomeOf(open));
    }

    [Fact]
    public void ACommandThatOpensAMessageAndFailsGivesTheReturnBack()
    {
        var back = OpenOverlay(Pane.Body, "palette");
        var open = Director.Request(Pane.Body, Move, "open", FocusWait.Render);
        CloseOverlay(back);
        Assert.Empty(Window.Entered);
        Director.Cancel(open);
        Assert.Equal([Pane.Body], Window.Entered);
        Assert.Equal(Entered, OutcomeOf(back));
    }

    [Fact]
    public void AWaitingMoveBeatsALaterReturnAndRepair()
    {
        var open = Open();
        var back = Director.Request(Pane.List, Return, "closed");
        Assert.Equal(Superseded, OutcomeOf(Director.Request(Pane.List, Repair, "nowhere")));
        Assert.Empty(Window.Entered);
        Director.RenderReady(1);
        Assert.Equal(Entered, OutcomeOf(open));
        Assert.Equal(Superseded, OutcomeOf(back));
        Assert.Equal([Pane.Body], Window.Entered);
    }

    [Fact]
    public void OnlyTheNewestReturnWaitsBehindAMove()
    {
        var open = Open();
        var first = Director.Request(Pane.Folders, Return, "1");
        var second = Director.Request(Pane.Accounts, Return, "2");
        Assert.Equal(Superseded, OutcomeOf(first));
        Assert.Equal(Merged, OutcomeOf(Director.Request(Pane.Accounts, Return, "3")));
        Director.Cancel(open);
        Assert.Equal(Entered, OutcomeOf(second));
        Assert.Equal([Pane.Accounts], Window.Entered);
    }

    [Fact]
    public void AReturnBehindAMoveCanBeWithdrawn()
    {
        var open = Open();
        var back = Director.Request(Pane.Folders, Return, "closed");
        Director.Cancel(back);
        Assert.Equal(Cancelled, OutcomeOf(back));
        Assert.True(Director.IsStillWanted(open));
        Director.Cancel(open);
        Assert.Empty(Window.Entered);
    }

    /// <summary>The user moved on, so the Move would not run: it does not stand in the way either.</summary>
    [Fact]
    public void AMoveTheUserLeftBehindDoesNotBeatAReturn()
    {
        var open = Open();
        Director.UserPressedKey();
        var back = Director.Request(Pane.Folders, Return, "a dialog closed");
        Assert.Equal(Superseded, OutcomeOf(open));
        Assert.Equal(Entered, OutcomeOf(back));
    }

    [Fact]
    public void AReturnBeatsAWaitingRepair()
    {
        Window.IsActive = false;
        Window.Where = Pane.Nowhere;
        var repair = Director.Request(Pane.List, Repair, "nowhere");
        var back = Director.Request(Pane.Body, Return, "closed");
        Window.IsActive = true;
        Director.WindowActivated();
        Assert.Equal(Superseded, OutcomeOf(repair));
        Assert.Equal(Entered, OutcomeOf(back));
    }

    /// <summary>Closing the palette activates the window, which asks for a Return of its own.</summary>
    [Fact]
    public void TwoReturnsToOnePlaceAreOneWhileTheFirstWaits()
    {
        var palette = OpenOverlay(Pane.Body, "palette");
        LeaveWindow();
        Activate(Pane.Body);
        Assert.Empty(Window.Entered);   // still for the palette to say when
        CloseOverlay(palette);
        Assert.Equal(Entered, OutcomeOf(palette));
        Assert.Equal([Pane.Body], Window.Entered);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TwoReturnsToOnePlaceAreOneWhenTheFirstHasRun(bool bodyArrivesLater)
    {
        Window.BodyArrivesLater = bodyArrivesLater;
        Director.Request(Pane.Body, Return, "message window closed");
        Assert.Equal(Merged, OutcomeOf(Director.Request(Pane.Body, Return, "activated")));
        if (bodyArrivesLater) Land();
        Assert.Equal(Merged, OutcomeOf(Director.Request(Pane.Body, Return, "again")));
        Assert.Equal([Pane.Body], Window.Entered);
    }

    /// <summary>Each time the user comes back, the page has to report its focus again (#1408).</summary>
    [Theory]
    [InlineData("a key")]
    [InlineData("a click")]
    [InlineData("another window")]
    [InlineData("another program")]
    public void AReturnAfterSomethingElseHappenedRunsAgain(string what)
    {
        Director.Request(Pane.Body, Return, "first");
        switch (what)
        {
            case "a key": Director.UserPressedKey(); break;
            case "a click": Director.UserMoved(); break;
            case "another window": Director.WindowDeactivated(); break;
            default: Director.LeftProgram(); break;
        }
        Assert.Equal(Entered, OutcomeOf(Director.Request(Pane.Body, Return, "second")));
        Assert.Equal([Pane.Body, Pane.Body], Window.Entered);
    }

    [Fact]
    public void TheNewerOfTwoReturnsToDifferentPlacesRuns()
    {
        Window.IsActive = false;
        var first = Director.Request(Pane.Folders, Return, "first");
        var second = Director.Request(Pane.Body, Return, "second");
        Window.IsActive = true;
        Director.WindowActivated();
        Assert.Equal(Superseded, OutcomeOf(first));
        Assert.Equal(Entered, OutcomeOf(second));
        Assert.Equal([Pane.Body], Window.Entered);
    }

    // ── One place in a pane ─────────────────────────────────────────────────

    /// <summary>Focus in the pane already does not cover it: it can be on another of its controls.</summary>
    [Fact]
    public void AReturnToOnePlaceGoesThereFromElsewhereInItsPane()
    {
        Window.Where = Pane.Header;
        var times = 0;
        var back = Director.Request(Pane.Header, Return, "closed", at: () => { times++; return true; });
        Assert.Equal(Entered, OutcomeOf(back));
        Assert.Equal(1, times);
        Assert.Empty(Window.Entered);   // the pane itself is not entered as well
    }

    [Fact]
    public void AReturnToOnePlaceThatHasGoneEntersItsPane()
    {
        Assert.Equal(Entered, OutcomeOf(Director.Request(Pane.Header, Return, "closed", at: () => false)));
        Assert.Equal([Pane.Header], Window.Entered);
    }

    /// <summary>The place is in the pane that has gone, and what stands in for that has nothing to do with it.</summary>
    [Fact]
    public void AStandInIsEnteredAsUsual()
    {
        Window.Showing.Remove(Pane.Header);
        var asked = false;
        Director.Request(Pane.Header, Return, "closed", at: () => asked = true);
        Assert.False(asked);
        Assert.Equal([Pane.List], Window.Entered);
    }

    /// <summary>The window is active before the one over it says it has closed, so the plain Return comes first.</summary>
    [Fact]
    public void AReturnToOnePlaceTakesOverFromOneToItsPane()
    {
        LeaveWindow();
        var there = 0;
        FocusRequest? closed = null;
        Activate(Pane.Header, () => closed = Director.Request(Pane.Header, Return, "closed", FocusWait.Activation, at: () => { there++; return true; }));
        Assert.Equal(Entered, OutcomeOf(closed!));
        Assert.Equal(1, there);
        Assert.Empty(Window.Entered);
    }

    [Fact]
    public void AReturnToThePaneDoesNotTakeOverFromOneToAPlaceInIt()
    {
        LeaveWindow();
        var there = 0;
        Director.Request(Pane.Header, Return, "closed", FocusWait.Activation, at: () => { there++; return true; });
        Activate(Pane.Header);
        Assert.Equal(1, there);
        Assert.Empty(Window.Entered);
    }

    // ── Where a Return is going ─────────────────────────────────────────────

    /// <summary>A dialog over the message: focus waits in the header, and the user is still in the message.</summary>
    [Fact]
    public void WhileAReturnWaitsItSaysWhereTheUserWas()
    {
        Assert.Null(Director.ReturningTo);
        Window.Where = Pane.Header;
        Director.Request(Pane.Body, Return, "a dialog", FocusWait.Activation);
        LeaveProgram();
        Assert.Equal(Pane.Body, Director.ReturningTo);
        Activate(Pane.Body);
        Assert.Null(Director.ReturningTo);
        Assert.Equal([Pane.Body], Window.Entered);
    }

    /// <summary>The user has not been where a Move goes, so it says nothing about where they were.</summary>
    [Fact]
    public void AMoveIsNoPlaceToReturnTo()
    {
        Open();
        Assert.Null(Director.ReturningTo);
        Director.Request(Pane.Folders, Return, "closed");
        Assert.Equal(Pane.Folders, Director.ReturningTo);   // behind the Move
        Director.UserMoved();
        Assert.Null(Director.ReturningTo);
    }

    // ── Never nowhere ───────────────────────────────────────────────────────

    [Fact]
    public void AReturnToAPlaceThatHasGoneGoesToTheList()
    {
        Window.Showing.Remove(Pane.Body);
        Assert.Equal(Entered, OutcomeOf(Director.Request(Pane.Body, Return, "closed")));
        Assert.Equal([Pane.List], Window.Entered);
    }

    [Fact]
    public void WithNoListAReturnGoesToTheMessageThenItsHeaderThenTheToolbar()
    {
        Window.Showing.Remove(Pane.Search);
        Window.Showing.Remove(Pane.List);
        Director.Request(Pane.Search, Return, "1");
        Window.Showing.Remove(Pane.Body);
        Director.Request(Pane.Search, Return, "2");
        Window.Refusing.Add(Pane.Header);
        Director.UserPressedKey();
        Director.Request(Pane.Search, Return, "3");
        Assert.Equal([Pane.Body, Pane.Header, Pane.Toolbar], Window.Entered);
    }

    [Fact]
    public void WithNothingToGoToAReturnSaysSo()
    {
        Window.Showing.Clear();
        Assert.Equal(Unavailable, OutcomeOf(Director.Request(Pane.Body, Return, "closed")));
    }

    [Fact]
    public void AMoveThatFailsWithFocusNowhereStillLandsSomewhere()
    {
        Window.Where = Pane.Nowhere;
        Window.Showing.Remove(Pane.Body);
        Director.Request(Pane.Body, Move, "open");
        Assert.Equal([Pane.List], Window.Entered);
    }

    [Theory]
    [InlineData(Pane.Nowhere, Entered)]
    [InlineData(Pane.Folders, AlreadyThere)]
    public void ARepairActsOnlyWhenFocusIsNowhere(Pane where, FocusOutcome expected)
    {
        Window.Where = where;
        Assert.Equal(expected, OutcomeOf(Director.Request(Pane.List, Repair, "lost")));
        Assert.Equal(expected == Entered ? [Pane.List] : [], Window.Entered);
    }

    /// <summary>A menu has focus, which the window reports as nowhere. That is not lost focus.</summary>
    [Fact]
    public void ARepairDoesNotTakeFocusFromAMenu()
    {
        var menu = OpenOverlay(Pane.Body);
        Assert.Equal(Superseded, OutcomeOf(Director.Request(Pane.List, Repair, "lost")));
        Assert.Empty(Window.Entered);
        CloseOverlay(menu);
        Assert.Equal([Pane.Body], Window.Entered);
    }

    // ── During the call to Enter ────────────────────────────────────────────

    [Theory]
    [InlineData(Move, Entered)]
    [InlineData(Return, Superseded)]
    [InlineData(Repair, Superseded)]
    public void OnlyAMoveMadeDuringTheCallToEnterRunsAfterIt(FocusRequestKind kind, FocusOutcome expected)
    {
        FocusRequest? inner = null;
        var enteringThen = false;
        Window.WhileEntering = () =>
        {
            enteringThen = Director.IsEntering;
            inner = Director.Request(Pane.Folders, kind, "inner");
            Assert.Equal([Pane.List], Window.Entered);
        };
        Director.Request(Pane.List, Move, "outer");
        Assert.True(enteringThen);
        Assert.False(Director.IsEntering);
        Assert.Equal(expected, OutcomeOf(inner!));
        Assert.Equal(kind == Move ? [Pane.List, Pane.Folders] : [Pane.List], Window.Entered);
    }

    [Fact]
    public void AnEntryCanLandDuringTheCallToEnter()
    {
        Window.BodyArrivesLater = true;
        Window.WhileEntering = Land;
        var request = Director.Request(Pane.Body, Return, "closed");
        Assert.Equal(Entered, OutcomeOf(request));
        Assert.False(Director.IsEntering);
    }

    [Fact]
    public void AnEntryThatThrowsLeavesTheDirectorWorking()
    {
        Window.WhileEntering = () => throw new InvalidOperationException("no focus");
        Assert.Throws<InvalidOperationException>(() => Director.Request(Pane.List, Move, "first"));
        Assert.False(Director.IsEntering);
        Assert.False(Director.HasPendingMove);
        Assert.Contains("[FOCUS] Test: Move 1 to List (first): Unavailable", Log);
        Assert.Equal(Entered, OutcomeOf(Director.Request(Pane.Folders, Move, "second")));
    }

    // ── The log ─────────────────────────────────────────────────────────────

    [Fact]
    public void EveryRequestAndItsOutcomeAreLogged()
    {
        Director.Request(Pane.Folders, Move, "Ctrl+2");
        Assert.Equal(
            ["[FOCUS] Test: Move 1 to Folders (Ctrl+2): asked, waits for None",
             "[FOCUS] Test: Move 1 to Folders (Ctrl+2): Entered"], Log);
    }

    [Fact]
    public void AChangeOfPaneThatNothingAskedForIsLogged()
    {
        Director.UserPressedKey();
        Director.FocusChanged(Pane.List);      // the key's own move
        Director.FocusChanged(Pane.List);      // another row
        Assert.Empty(Log);

        Director.FocusChanged(Pane.Folders);
        Assert.Equal("[FOCUS] Test: unowned change, List to Folders", Assert.Single(Log));
    }

    [Fact]
    public void AChangeTheDirectorMadeIsNotLoggedAsUnowned()
    {
        Window.WhileEntering = () => Director.FocusChanged(Pane.Folders);
        Director.Request(Pane.Folders, Move, "Ctrl+2");
        Window.BodyArrivesLater = true;
        Director.Request(Pane.Body, Return, "closed");
        Director.FocusChanged(Pane.Nowhere);   // on its way
        Director.FocusChanged(Pane.Body);
        Land();
        OpenOverlay(Pane.Body);
        Director.FocusChanged(Pane.Nowhere);   // in the menu
        Assert.DoesNotContain(Log, line => line.Contains("unowned", StringComparison.Ordinal));

        Director.FocusChanged(Pane.List);
        Director.FocusChanged(Pane.Body);      // not expected a second time
        Assert.Equal(2, Log.Count(line => line.Contains("unowned", StringComparison.Ordinal)));
    }

    // ── Messages leaving ────────────────────────────────────────────────────

    /// <summary>Focus loses its place only with the row it is on, or with the message it is in.</summary>
    [Theory]
    [InlineData(Pane.List, true, false, true)]
    [InlineData(Pane.List, false, true, false)]
    [InlineData(Pane.Body, false, true, true)]
    [InlineData(Pane.Body, true, false, false)]
    [InlineData(Pane.Header, false, true, true)]
    [InlineData(Pane.Header, true, false, false)]
    [InlineData(Pane.Folders, true, true, false)]
    [InlineData(Pane.Search, true, true, false)]
    [InlineData(Pane.TabStrip, true, true, false)]
    [InlineData(Pane.Nowhere, false, false, true)]
    public void MessagesLeavingMoveFocusOnlyFromWhatGoesWithThem(Pane where, bool rowGoes, bool messageGoes, bool loses)
    {
        Window.Where = where;
        Assert.Equal(loses, Director.LosesItsPlace(rowGoes, messageGoes));
    }

    [Fact]
    public void MessagesLeavingWhileTheUserIsInAnotherWindowMoveNothing()
    {
        LeaveWindow();
        Assert.False(Director.LosesItsPlace(rowGoes: true, messageGoes: true));
    }

    /// <summary>In a menu opened from the folders, the user is in the folders.</summary>
    [Fact]
    public void AMenuCountsAsWhereItWasOpened()
    {
        OpenOverlay(Pane.Folders);
        Assert.False(Director.LosesItsPlace(rowGoes: true, messageGoes: true));
    }

    [Fact]
    public void AMenuOpenedFromTheListIsInTheList()
    {
        OpenOverlay(Pane.List);
        Assert.True(Director.LosesItsPlace(rowGoes: true, messageGoes: false));
        Assert.False(Director.LosesItsPlace(rowGoes: false, messageGoes: true));
    }
}

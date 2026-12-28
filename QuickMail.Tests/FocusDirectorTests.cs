using System;
using System.Collections.Generic;
using System.Linq;
using QuickMail.Helpers;
using Xunit;
using static QuickMail.Helpers.FocusOutcome;
using static QuickMail.Helpers.FocusRequestKind;

namespace QuickMail.Tests;

/// <summary>What the focus director does with each request (#1555), on a window that is only a few variables.</summary>
public class FocusDirectorTests
{
    private sealed class FakeWindow : IFocusSurface
    {
        public bool IsActive { get; set; } = true;
        public Pane Where { get; set; } = Pane.List;
        public HashSet<Pane> Showing { get; } = [.. Enum.GetValues<Pane>().Where(p => p != Pane.Nowhere)];
        public HashSet<Pane> Refusing { get; } = [];
        public List<Pane> Entered { get; } = [];
        /// <summary>The page reports focus on a later turn.</summary>
        public bool BodyArrivesLater { get; set; }
        public Action? WhileEntering { get; set; }

        public bool IsAvailable(Pane pane) => Showing.Contains(pane);

        public bool Enter(Pane pane, FocusRequest request)
        {
            if (Refusing.Contains(pane)) return false;
            Entered.Add(pane);
            Where = pane == Pane.Body && BodyArrivesLater ? Pane.Nowhere : pane;
            var act = WhileEntering;
            WhileEntering = null;
            act?.Invoke();
            return true;
        }
    }

    private readonly FakeWindow _window = new();
    private readonly List<string> _log = [];
    private readonly Dictionary<int, FocusOutcome> _outcomes = [];
    private readonly FocusDirector _director;

    public FocusDirectorTests()
    {
        _director = new FocusDirector("Test", _window, _log.Add)
        {
            // Add throws on a second outcome for one request, so every test here checks that each finishes once.
            Finished = (request, outcome) => _outcomes.Add(request.Id, outcome),
        };
    }

    private FocusOutcome? OutcomeOf(FocusRequest request) =>
        _outcomes.TryGetValue(request.Id, out var outcome) ? outcome : null;

    private FocusRequest Open(int render = 1)
    {
        var open = _director.Request(Pane.Body, Move, "open", FocusWait.Render);
        Assert.True(_director.RenderStarted(open, render));
        return open;
    }

    // ── Moving at once ──────────────────────────────────────────────────────

    [Fact]
    public void AMoveWithNothingToWaitForRunsAtOnce()
    {
        var request = _director.Request(Pane.Folders, Move, "Ctrl+2");
        Assert.Equal([Pane.Folders], _window.Entered);
        Assert.Equal(Entered, OutcomeOf(request));
    }

    [Fact]
    public void GoingToTheMessageFromTheMessageDoesNothing()
    {
        _window.Where = Pane.Body;
        Assert.Equal(AlreadyThere, OutcomeOf(_director.Request(Pane.Body, Move, "Ctrl+4")));
        Assert.Empty(_window.Entered);
    }

    /// <summary>Another message opened from the message, as Ctrl+Tab does, is entered.</summary>
    [Fact]
    public void ANewPageIsEnteredFromTheMessage()
    {
        _window.Where = Pane.Body;
        var open = Open();
        _director.RenderReady(1);
        Assert.Equal(Entered, OutcomeOf(open));
    }

    /// <summary>Ctrl+0 on the third button goes to the first.</summary>
    [Fact]
    public void AnotherPaneIsEnteredAgainFromItself()
    {
        _window.Where = Pane.Toolbar;
        Assert.Equal(Entered, OutcomeOf(_director.Request(Pane.Toolbar, Move, "Ctrl+0")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AMoveToAPlaceThatCannotTakeFocusLeavesTheUserWhereTheyAre(bool showing)
    {
        if (showing) _window.Refusing.Add(Pane.Body);
        else _window.Showing.Remove(Pane.Body);
        Assert.Equal(Unavailable, OutcomeOf(_director.Request(Pane.Body, Move, "Ctrl+4")));
        Assert.Equal(Pane.List, _window.Where);
        Assert.Empty(_window.Entered);
    }

    // ── A slow load ─────────────────────────────────────────────────────────

    [Fact]
    public void AMessageIsEnteredWhenItsPageHasLoadedAndOnlyOnce()
    {
        var open = Open(render: 7);
        Assert.Null(OutcomeOf(open));
        Assert.True(_director.HasPendingMove);

        _director.RenderReady(6);   // an earlier page, overtaken
        Assert.Empty(_window.Entered);

        _director.RenderReady(7);
        _director.RenderReady(7);
        _director.WindowActivated();
        Assert.Equal([Pane.Body], _window.Entered);
        Assert.Equal(Entered, OutcomeOf(open));
        Assert.False(_director.HasPendingMove);
    }

    [Fact]
    public void AMessageDoesNotTakeFocusFromAUserWhoMovedOn()
    {
        var open = Open();
        _director.UserPressedKey();   // Down, in the list
        Assert.False(_director.HasPendingMove);
        _director.RenderReady(1);
        Assert.Empty(_window.Entered);
        Assert.Equal(Superseded, OutcomeOf(open));
    }

    [Fact]
    public void AClickIsMovingOnToo()
    {
        var open = Open();
        _director.UserClicked();
        _director.RenderReady(1);
        Assert.Equal(Superseded, OutcomeOf(open));
    }

    /// <summary>Down while nothing has focus, to hear whether anything is there, goes nowhere.</summary>
    [Fact]
    public void KeysPressedWithFocusNowhereDoNotEndAMove()
    {
        _window.Where = Pane.Nowhere;
        var open = Open();
        _director.UserPressedKey();
        Assert.True(_director.HasPendingMove);
        _director.RenderReady(1);
        Assert.Equal(Entered, OutcomeOf(open));
    }

    [Fact]
    public void F6WhileAMessageLoadsWins()
    {
        var open = Open();
        _director.UserPressedKey();
        _director.Request(Pane.Toolbar, Move, "F6");
        Assert.Equal(Superseded, OutcomeOf(open));
        Assert.False(_director.RenderStarted(open, 2));
        _director.RenderReady(1);
        Assert.Equal([Pane.Toolbar], _window.Entered);
    }

    [Fact]
    public void TheNewerOfTwoMessagesIsEntered()
    {
        var first = Open(1);
        var second = Open(2);
        _director.RenderReady(1);
        Assert.Empty(_window.Entered);
        _director.RenderReady(2);
        Assert.Equal(Superseded, OutcomeOf(first));
        Assert.Equal(Entered, OutcomeOf(second));
        Assert.Equal([Pane.Body], _window.Entered);
    }

    /// <summary>The user stays wanted through an entry that takes several turns, until they press a key in the page.</summary>
    [Fact]
    public void ALongEntryStopsWhenTheUserMoves()
    {
        var open = Open();
        _director.RenderReady(1);
        Assert.True(_director.IsStillWanted(open));
        _director.UserPressedKey();
        Assert.False(_director.IsStillWanted(open));
    }

    [Fact]
    public void ALongEntryStopsForANewerRequestAndNotForAWeakerOne()
    {
        var open = Open();
        _director.Request(Pane.List, Return, "a dialog closed");
        Assert.True(_director.IsStillWanted(open));
        _director.Request(Pane.Folders, Move, "Ctrl+2");
        Assert.False(_director.IsStillWanted(open));
    }

    [Fact]
    public void AMessageThatDidNotLoadIsWithdrawn()
    {
        var open = Open();
        _director.Cancel(open);
        _director.Cancel(open);
        _director.RenderReady(1);
        Assert.Equal(Cancelled, OutcomeOf(open));
        Assert.Empty(_window.Entered);
    }

    [Fact]
    public void CancellingAnOldRequestLeavesTheNewOne()
    {
        var old = Open(1);
        var current = Open(2);
        _director.Cancel(old);
        _director.RenderReady(2);
        Assert.Equal(Entered, OutcomeOf(current));
    }

    [Fact]
    public void ARowIsEnteredOnceItExists()
    {
        var request = _director.Request(Pane.List, Move, "show the list", FocusWait.Row);
        _director.OverlayClosed();   // not what it waits for
        Assert.Null(OutcomeOf(request));
        _director.RowReady();
        Assert.Equal(Entered, OutcomeOf(request));
    }

    // ── Other windows, and other programs ───────────────────────────────────

    [Fact]
    public void ARequestIsHeldUntilTheWindowIsActive()
    {
        _window.IsActive = false;
        var request = _director.Request(Pane.Body, Return, "a message window closed");
        Assert.Null(OutcomeOf(request));
        _window.IsActive = true;
        _director.WindowActivated();
        Assert.Equal(Entered, OutcomeOf(request));
        Assert.Equal([Pane.Body], _window.Entered);
    }

    /// <summary>Move to Main Window: the message opens while its old window is still closing.</summary>
    [Fact]
    public void ChangingBetweenQuickMailsWindowsDoesNotEndAMove()
    {
        var open = Open();
        _window.IsActive = false;
        _director.WindowDeactivated();
        _director.RenderReady(1);
        Assert.Empty(_window.Entered);
        _window.IsActive = true;
        _director.WindowActivated();
        Assert.Equal(Entered, OutcomeOf(open));
    }

    /// <summary>With focus nowhere too: the exception is for keys.</summary>
    [Theory]
    [InlineData(Pane.List)]
    [InlineData(Pane.Nowhere)]
    public void LeavingForAnotherProgramEndsAMove(Pane where)
    {
        _window.Where = where;
        var open = Open();
        _window.IsActive = false;
        _director.WindowDeactivated();
        _director.LeftProgram();
        _director.RenderReady(1);
        _window.IsActive = true;
        _director.WindowActivated();
        Assert.Equal(Superseded, OutcomeOf(open));
        Assert.Empty(_window.Entered);
    }

    /// <summary>The palette is still open when the user goes to another program and back.</summary>
    [Fact]
    public void LeavingForAnotherProgramDoesNotEndAReturn()
    {
        var back = _director.Request(Pane.Body, Return, "palette", FocusWait.Overlay);
        _window.IsActive = false;
        _director.LeftProgram();
        _window.IsActive = true;
        _director.OverlayClosed();
        Assert.Equal(Entered, OutcomeOf(back));
    }

    // ── Things closing ──────────────────────────────────────────────────────

    [Fact]
    public void KeysInAMenuDoNotEndItsReturn()
    {
        _window.Where = Pane.Body;
        var back = _director.Request(Pane.Body, Return, "menu", FocusWait.Overlay);
        _window.Where = Pane.Toolbar;   // where the menu's button leaves focus
        _director.UserPressedKey();
        _director.UserPressedKey();
        _director.OverlayClosed();
        Assert.Equal(Entered, OutcomeOf(back));
        Assert.Equal([Pane.Body], _window.Entered);
    }

    [Fact]
    public void AClickElsewhereWhileAMenuIsOpenWins()
    {
        var back = _director.Request(Pane.Body, Return, "menu", FocusWait.Overlay);
        _director.UserClicked();
        _window.Where = Pane.Folders;
        _director.OverlayClosed();
        Assert.Equal(Superseded, OutcomeOf(back));
        Assert.Empty(_window.Entered);
    }

    /// <summary>A command chosen in the palette moves focus: the palette's Return, asked for when it opened, never runs.</summary>
    [Fact]
    public void ACommandThatMovesFocusBeatsTheReturn()
    {
        var back = _director.Request(Pane.Body, Return, "palette", FocusWait.Overlay);
        _director.Request(Pane.Folders, Move, "Go to Folders");
        _director.OverlayClosed();
        Assert.Equal(Superseded, OutcomeOf(back));
        Assert.Equal([Pane.Folders], _window.Entered);
    }

    [Fact]
    public void AWaitingMoveBeatsALaterReturnAndRepair()
    {
        var open = Open();
        Assert.Equal(Superseded, OutcomeOf(_director.Request(Pane.List, Return, "closed")));
        Assert.Equal(Superseded, OutcomeOf(_director.Request(Pane.List, Repair, "nowhere")));
        _director.RenderReady(1);
        Assert.Equal(Entered, OutcomeOf(open));
        Assert.Equal([Pane.Body], _window.Entered);
    }

    /// <summary>The user moved on, so the Move would not run: it does not stand in the way either.</summary>
    [Fact]
    public void AMoveTheUserLeftBehindDoesNotBeatAReturn()
    {
        var open = Open();
        _director.UserPressedKey();
        var back = _director.Request(Pane.Folders, Return, "a dialog closed");
        Assert.Equal(Superseded, OutcomeOf(open));
        Assert.Equal(Entered, OutcomeOf(back));
    }

    [Fact]
    public void AReturnBeatsAWaitingRepair()
    {
        _window.IsActive = false;
        _window.Where = Pane.Nowhere;
        var repair = _director.Request(Pane.List, Repair, "nowhere");
        var back = _director.Request(Pane.Body, Return, "closed");
        _window.IsActive = true;
        _director.WindowActivated();
        Assert.Equal(Superseded, OutcomeOf(repair));
        Assert.Equal(Entered, OutcomeOf(back));
    }

    /// <summary>Closing the palette activates the window, which asks for a Return of its own.</summary>
    [Fact]
    public void TwoReturnsToOnePlaceAreOneWhileTheFirstWaits()
    {
        var palette = _director.Request(Pane.Body, Return, "palette", FocusWait.Overlay);
        var activation = _director.Request(Pane.Body, Return, "activated");
        Assert.Equal(Merged, OutcomeOf(activation));
        Assert.Empty(_window.Entered);   // still for the palette to say when
        _director.OverlayClosed();
        Assert.Equal(Entered, OutcomeOf(palette));
        Assert.Equal([Pane.Body], _window.Entered);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TwoReturnsToOnePlaceAreOneWhenTheFirstHasRun(bool bodyArrivesLater)
    {
        _window.BodyArrivesLater = bodyArrivesLater;
        _director.Request(Pane.Body, Return, "message window closed");
        Assert.Equal(Merged, OutcomeOf(_director.Request(Pane.Body, Return, "activated")));
        Assert.Equal([Pane.Body], _window.Entered);
    }

    /// <summary>Each time the user comes back, the page has to report its focus again (#1408).</summary>
    [Theory]
    [InlineData("a key")]
    [InlineData("another window")]
    [InlineData("another program")]
    public void AReturnAfterSomethingElseHappenedRunsAgain(string what)
    {
        _director.Request(Pane.Body, Return, "first");
        switch (what)
        {
            case "a key": _director.UserPressedKey(); break;
            case "another window": _director.WindowDeactivated(); break;
            default: _director.LeftProgram(); break;
        }
        Assert.Equal(Entered, OutcomeOf(_director.Request(Pane.Body, Return, "second")));
        Assert.Equal([Pane.Body, Pane.Body], _window.Entered);
    }

    [Fact]
    public void TheNewerOfTwoReturnsToDifferentPlacesRuns()
    {
        _window.IsActive = false;
        var first = _director.Request(Pane.Folders, Return, "first");
        var second = _director.Request(Pane.Body, Return, "second");
        _window.IsActive = true;
        _director.WindowActivated();
        Assert.Equal(Superseded, OutcomeOf(first));
        Assert.Equal(Entered, OutcomeOf(second));
        Assert.Equal([Pane.Body], _window.Entered);
    }

    // ── Never nowhere ───────────────────────────────────────────────────────

    [Fact]
    public void AReturnToAPlaceThatHasGoneGoesToTheList()
    {
        _window.Showing.Remove(Pane.Body);
        Assert.Equal(Entered, OutcomeOf(_director.Request(Pane.Body, Return, "closed")));
        Assert.Equal([Pane.List], _window.Entered);
    }

    [Fact]
    public void WithNoListAReturnGoesToTheMessageThenItsHeaderThenTheToolbar()
    {
        _window.Showing.Remove(Pane.Search);
        _window.Showing.Remove(Pane.List);
        _director.Request(Pane.Search, Return, "1");
        _window.Showing.Remove(Pane.Body);
        _director.Request(Pane.Search, Return, "2");
        _window.Refusing.Add(Pane.Header);
        _director.UserPressedKey();
        _director.Request(Pane.Search, Return, "3");
        Assert.Equal([Pane.Body, Pane.Header, Pane.Toolbar], _window.Entered);
    }

    [Fact]
    public void WithNothingToGoToAReturnSaysSo()
    {
        _window.Showing.Clear();
        Assert.Equal(Unavailable, OutcomeOf(_director.Request(Pane.Body, Return, "closed")));
    }

    [Fact]
    public void AMoveThatFailsWithFocusNowhereStillLandsSomewhere()
    {
        _window.Where = Pane.Nowhere;
        _window.Showing.Remove(Pane.Body);
        _director.Request(Pane.Body, Move, "open");
        Assert.Equal([Pane.List], _window.Entered);
    }

    [Theory]
    [InlineData(Pane.Nowhere, Entered)]
    [InlineData(Pane.Folders, AlreadyThere)]
    public void ARepairActsOnlyWhenFocusIsNowhere(Pane where, FocusOutcome expected)
    {
        _window.Where = where;
        Assert.Equal(expected, OutcomeOf(_director.Request(Pane.List, Repair, "lost")));
    }

    // ── While entering ──────────────────────────────────────────────────────

    [Fact]
    public void ARequestMadeWhileEnteringRunsAfterwards()
    {
        FocusRequest? inner = null;
        var enteringThen = false;
        _window.WhileEntering = () =>
        {
            enteringThen = _director.IsEntering;
            inner = _director.Request(Pane.Folders, Move, "inner");
            Assert.Null(OutcomeOf(inner));
        };
        _director.Request(Pane.List, Move, "outer");
        Assert.True(enteringThen);
        Assert.False(_director.IsEntering);
        Assert.Equal([Pane.List, Pane.Folders], _window.Entered);
        Assert.Equal(Entered, OutcomeOf(inner!));
    }

    [Fact]
    public void AnEntryThatThrowsLeavesTheDirectorWorking()
    {
        _window.WhileEntering = () => throw new InvalidOperationException("no focus");
        Assert.Throws<InvalidOperationException>(() => _director.Request(Pane.List, Move, "first"));
        Assert.False(_director.IsEntering);
        Assert.Equal(Entered, OutcomeOf(_director.Request(Pane.Folders, Move, "second")));
    }

    // ── The log ─────────────────────────────────────────────────────────────

    [Fact]
    public void EveryRequestAndItsOutcomeAreLogged()
    {
        _director.Request(Pane.Folders, Move, "Ctrl+2");
        Assert.Equal(
            ["[FOCUS] Test: Move 1 to Folders (Ctrl+2): asked, waits for None",
             "[FOCUS] Test: Move 1 to Folders (Ctrl+2): Entered"], _log);
    }

    [Fact]
    public void AChangeOfPaneThatNothingAskedForIsLogged()
    {
        _director.UserPressedKey();
        _director.FocusChanged(Pane.List);      // the key's own move
        _director.FocusChanged(Pane.List);      // another row
        Assert.Empty(_log);

        _director.FocusChanged(Pane.Folders);
        Assert.Equal("[FOCUS] Test: unowned change, List to Folders", Assert.Single(_log));
    }

    [Fact]
    public void AChangeTheDirectorMadeIsNotLoggedAsUnowned()
    {
        _window.WhileEntering = () => _director.FocusChanged(Pane.Folders);
        _director.Request(Pane.Folders, Move, "Ctrl+2");
        _director.Request(Pane.Body, Return, "closed");
        _director.FocusChanged(Pane.Body);      // the page takes focus on a later turn
        Assert.DoesNotContain(_log, line => line.Contains("unowned", StringComparison.Ordinal));

        _director.FocusChanged(Pane.List);
        _director.FocusChanged(Pane.Body);      // not expected a second time
        Assert.Equal(2, _log.Count(line => line.Contains("unowned", StringComparison.Ordinal)));
    }
}

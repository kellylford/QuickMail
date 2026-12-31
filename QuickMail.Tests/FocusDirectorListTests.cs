using System;
using QuickMail.Helpers;
using Xunit;
using static QuickMail.Helpers.FocusOutcome;
using static QuickMail.Helpers.FocusRequestKind;

namespace QuickMail.Tests;

/// <summary>
/// The director's part in going to the message list (#1555): a folder that is still loading, a list that fills again
/// under the user, and rows that are about to go.
/// </summary>
public class FocusDirectorListTests : FocusDirectorHarness
{
    // ── A list that is still loading ────────────────────────────────────────

    /// <summary>Enter on a folder: the rows on show are still the last folder's, and going to one would read it.</summary>
    [Fact]
    public void AMoveToTheListWaitsForItsRows()
    {
        Window.Where = Pane.Folders;
        var go = Director.Request(Pane.List, Move, "Enter on a folder", FocusWait.List);
        Assert.Empty(Window.Entered);
        Assert.True(Director.HasPendingMove);
        Director.ListReady();
        Assert.Equal(Entered, OutcomeOf(go));
        Assert.Equal([Pane.List], Window.Entered);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AKeyOrAClickWhileTheListLoadsWins(bool click)
    {
        Window.Where = Pane.Folders;
        var go = Director.Request(Pane.List, Move, "Enter on a folder", FocusWait.List);
        if (click) Director.UserMoved();
        else Director.UserPressedKey();
        Director.ListReady();
        Assert.Equal(Superseded, OutcomeOf(go));
        Assert.Empty(Window.Entered);
    }

    /// <summary>Opening a folder closes the message on show, which is not a reason to stop going to the list.</summary>
    [Fact]
    public void TheMessageClosingDoesNotEndAMoveToTheList()
    {
        Window.Where = Pane.Folders;
        var go = Director.Request(Pane.List, Move, "Enter on a folder", FocusWait.List);
        Director.PageClosed();
        Director.ListReady();
        Assert.Equal(Entered, OutcomeOf(go));
    }

    [Fact]
    public void AReturnBehindAMoveIsReadyWithTheListToo()
    {
        var open = Open();
        var back = Director.Request(Pane.List, Return, "to the list", FocusWait.List);
        Director.ListReady();
        Assert.Null(OutcomeOf(back));
        Window.Where = Pane.Nowhere;
        Director.Cancel(open);
        Assert.Equal(Entered, OutcomeOf(back));
    }

    /// <summary>
    /// A folder opened from a message's tab shows the list's tab too, which is laid out long before the folder's rows come.
    /// Going there then would read a row of the last folder.
    /// </summary>
    [Fact]
    public void AChangeOfTabDoesNotHurryAFolderThatIsLoading()
    {
        Window.Where = Pane.Folders;
        var folder = Director.Request(Pane.List, Move, "Enter on a folder", FocusWait.List);
        var tab = Director.Request(Pane.List, Move, "the list has taken a tab's place", FocusWait.List);
        Assert.Equal(Merged, OutcomeOf(tab));
        Director.ListReady(tab);
        Assert.Empty(Window.Entered);

        Director.ListReady(folder);
        Assert.Equal(Entered, OutcomeOf(folder));
    }

    [Fact]
    public void AListReadyForAReturnBehindAMoveLeavesTheMoveWaiting()
    {
        Window.Where = Pane.Folders;
        var folder = Director.Request(Pane.List, Move, "Enter on a folder", FocusWait.List);
        var back = Director.Request(Pane.List, Return, "a command changed the list", FocusWait.List, at: () => false);
        Director.ListReady(back);
        Assert.Null(OutcomeOf(folder));
        Assert.Empty(Window.Entered);
    }

    /// <summary>The closed tab's own row is asked for by name, and that is more than the list.</summary>
    [Fact]
    public void AMoveToOneRowTakesThePlaceOfAMoveToTheList()
    {
        Window.Where = Pane.Folders;
        var list = Director.Request(Pane.List, Move, "the list", FocusWait.List);
        var row = Director.Request(Pane.List, Move, "the closed tab's row", FocusWait.List, at: () => true);
        Assert.Equal(Superseded, OutcomeOf(list));
        Director.ListReady(row);
        Assert.Equal(Entered, OutcomeOf(row));
    }

    [Fact]
    public void AListThatFillsDoesNotHurryAnythingElse()
    {
        var open = Open();
        Director.ListReady();
        Assert.Null(OutcomeOf(open));
        Assert.Empty(Window.Entered);
    }

    // ── A list that fills again ─────────────────────────────────────────────

    /// <summary>
    /// The rows were made again under focus, which says it is still in the list. Only then, or with focus nowhere, does a
    /// refill put it on a row (#719).
    /// </summary>
    [Theory]
    [InlineData(Pane.List, true)]
    [InlineData(Pane.Nowhere, true)]
    [InlineData(Pane.Folders, false)]
    [InlineData(Pane.TabStrip, false)]
    [InlineData(Pane.Body, false)]
    [InlineData(Pane.Search, false)]
    public void ARefillPutsFocusOnARowOnlyForSomeoneInTheList(Pane where, bool lands)
    {
        Window.Where = where;
        var onTheRow = 0;
        var refill = Director.Request(Pane.List, Repair, "the list filled again", at: () => ++onTheRow > 0);
        Assert.Equal(lands ? 1 : 0, onTheRow);
        Assert.Equal(lands ? Entered : AlreadyThere, OutcomeOf(refill));
        Assert.Equal(lands ? Pane.List : where, Window.Where);
    }

    [Fact]
    public void ARefillEntersTheListWhenItsRowHasGone()
    {
        Window.Where = Pane.List;
        Director.Request(Pane.List, Repair, "the list filled again", at: () => false);
        Assert.Equal([Pane.List], Window.Entered);
    }

    [Theory]
    [InlineData(Move)]
    [InlineData(Return)]
    public void ARefillStandsAsideForWhatIsWaiting(FocusRequestKind kind)
    {
        Window.Where = Pane.List;
        Window.IsActive = false;
        var waiting = Director.Request(Pane.Folders, kind, "waiting");
        var refill = Director.Request(Pane.List, Repair, "the list filled again", at: () => true);
        Assert.Equal(Superseded, OutcomeOf(refill));
        Assert.True(Director.IsStillWanted(waiting));
    }

    [Fact]
    public void ARefillDoesNotTakeFocusFromAMenu()
    {
        var asked = false;
        var menu = OpenOverlay(Pane.Body);
        Director.Request(Pane.List, Repair, "the list filled again", at: () => asked = true);
        CloseOverlay(menu);
        Assert.False(asked);
        Assert.Equal([Pane.Body], Window.Entered);
    }

    // ── Focus moved before rows go (#667) ───────────────────────────────────

    [Fact]
    public void AMoveMadeBeforeRowsGoIsNotAnUnownedOne()
    {
        Window.Where = Pane.Body;
        Director.FocusChanged(Pane.Body);
        Log.Clear();
        Assert.True(Director.MoveNow(Pane.List, "rows are going", () =>
        {
            Window.Where = Pane.List;
            Director.FocusChanged(Pane.List);
            return true;
        }));
        Assert.DoesNotContain(Log, line => line.Contains("unowned", StringComparison.Ordinal));
    }

    /// <summary>A Return to the message, say, would take focus out of the list again.</summary>
    [Fact]
    public void AMoveMadeBeforeRowsGoEndsAReturn()
    {
        Window.IsActive = false;
        var back = Director.Request(Pane.Body, Return, "back");
        Window.IsActive = true;
        Director.MoveNow(Pane.List, "rows are going", () => true);
        Assert.Equal(Superseded, OutcomeOf(back));
        Assert.Empty(Window.Entered);
    }

    [Fact]
    public void AMoveMadeBeforeRowsGoLeavesTheUsersMoveAlone()
    {
        var open = Open();
        Director.MoveNow(Pane.List, "rows are going", () => true);
        Director.RenderReady(1);
        Assert.Equal(Entered, OutcomeOf(open));
        Assert.Equal([Pane.Body], Window.Entered);
    }

    [Fact]
    public void AMoveMadeBeforeRowsGoThatFailsChangesNothing()
    {
        Window.IsActive = false;
        var back = Director.Request(Pane.Folders, Return, "back");
        Assert.False(Director.MoveNow(Pane.List, "rows are going", () => false));
        Assert.True(Director.IsStillWanted(back));
    }

    // ── The palette gives focus back to the control it was opened from ──────

    [Fact]
    public void ThePaletteGoesBackToTheControlItWasOpenedFrom()
    {
        var back = 0;
        var palette = Director.OverlayOpened(Pane.List, "the palette", () => ++back > 0);
        Window.Where = Pane.Nowhere;
        CloseOverlay(palette);
        Assert.Equal(1, back);
        Assert.Empty(Window.Entered);
        Assert.Equal(Entered, OutcomeOf(palette));
    }

    [Fact]
    public void ACommandFromThePaletteThatGoesSomewhereWins()
    {
        var back = 0;
        var palette = Director.OverlayOpened(Pane.List, "the palette", () => ++back > 0);
        Window.Where = Pane.Nowhere;
        Director.Request(Pane.Folders, Move, "the command");
        CloseOverlay(palette);
        Assert.Equal(0, back);
        Assert.Equal([Pane.Folders], Window.Entered);
    }
}

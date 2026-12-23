using QuickMail.Helpers;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Where a command was asked for (#1278). The window's own reports to it are tested with real input in
/// MouseClickInputTests; this is when the record is made, kept and dropped.
/// </summary>
public class CommandOriginTests
{
    [Fact]
    public void NothingIsRecordedUntilACommandIsAskedFor() => Assert.Null(new CommandOrigin().Current);

    [Fact]
    public void TheRecordOutlivesFocusLeavingTheBarUntilTheCommandHasRun()
    {
        var origin = new CommandOrigin();
        origin.EnteredBar(FocusPlace.MessageBody);
        var visit = origin.LeftBar();

        Assert.NotNull(visit);
        Assert.Equal(FocusPlace.MessageBody, origin.Current);

        origin.Forget(visit.Value);
        Assert.Null(origin.Current);
    }

    [Fact]
    public void MovingAboutInsideTheBarOrTheWindowComingBackKeepsWhereItWasEnteredFrom()
    {
        var origin = new CommandOrigin();
        origin.EnteredBar(FocusPlace.FolderTree);
        origin.EnteredBar(from: null);

        Assert.Equal(FocusPlace.FolderTree, origin.Current);
    }

    [Fact]
    public void AVisitThatStartsFromNowhereIsNotTheFolderTree()
    {
        var origin = new CommandOrigin();
        origin.EnteredBar(FocusPlace.FolderTree);
        origin.LeftBar();
        // The earlier record has not been cleared yet, and is not this visit's.
        origin.EnteredBar(from: null);

        Assert.Equal(FocusPlace.Elsewhere, origin.Current);
    }

    [Fact]
    public void EnteringFromSomewhereElseReplacesTheRecord()
    {
        // Focus went from the toolbar to the page with no report of it, then back to the toolbar.
        var origin = new CommandOrigin();
        origin.EnteredBar(FocusPlace.FolderTree);
        origin.EnteredBar(FocusPlace.MessageBody);

        Assert.Equal(FocusPlace.MessageBody, origin.Current);
    }

    [Fact]
    public void AnEarlierVisitsClearingLeavesANewerRecordAlone()
    {
        var origin = new CommandOrigin();
        origin.EnteredBar(FocusPlace.Elsewhere);
        var first = origin.LeftBar();
        origin.EnteredBar(FocusPlace.FolderTree);

        origin.Forget(first!.Value);

        Assert.Equal(FocusPlace.FolderTree, origin.Current);
    }

    [Theory]
    [InlineData(FocusPlace.MessageBody, FocusPlace.MessageBody)]
    [InlineData(FocusPlace.MessageFields, FocusPlace.MessageFields)]
    [InlineData(FocusPlace.Elsewhere, FocusPlace.Elsewhere)]
    // Empty Trash asked for in the status bar goes by the open folder, wherever the user came from (#1278).
    [InlineData(FocusPlace.FolderTree, FocusPlace.Elsewhere)]
    public void PassingThroughCountsAsBeingInTheMessageOnlyWhenThatWasLast(FocusPlace place, FocusPlace expected)
    {
        var origin = new CommandOrigin();
        origin.WasIn(FocusPlace.MessageBody);
        origin.WasIn(place);

        Assert.Equal(expected, origin.LastIn);
        Assert.Null(origin.Current);   // no command has been asked for
    }

    [Fact]
    public void ClosingTheMessageForgetsTheUserWasInIt()
    {
        var origin = new CommandOrigin();
        origin.WasIn(FocusPlace.MessageBody);
        origin.MessageClosed();

        Assert.Equal(FocusPlace.Elsewhere, origin.LastIn);
    }

    [Fact]
    public void OnlyLeavingABarNeedsClearing() => Assert.Null(new CommandOrigin().LeftBar());

    [Fact]
    public void AKeysOwnPlaceWinsWhileItsCommandRunsEvenWhenItThrows()
    {
        var origin = new CommandOrigin();
        origin.EnteredBar(FocusPlace.FolderTree);
        origin.LeftBar();
        FocusPlace? during = null;

        Assert.Throws<System.InvalidOperationException>(() => origin.Run(FocusPlace.MessageBody, () =>
        {
            during = origin.Current;
            throw new System.InvalidOperationException();
        }));

        Assert.Equal(FocusPlace.MessageBody, during);
        Assert.Equal(FocusPlace.FolderTree, origin.Current);
    }
}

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
        origin.EnteredBar(FocusPlace.MessageBody, fromBar: false);
        var visit = origin.LeftBar();

        Assert.NotNull(visit);
        Assert.Equal(FocusPlace.MessageBody, origin.Current);

        origin.Forget(visit.Value);
        Assert.Null(origin.Current);
    }

    [Fact]
    public void MovingAboutInsideTheBarKeepsWhereItWasEnteredFrom()
    {
        var origin = new CommandOrigin();
        origin.EnteredBar(FocusPlace.FolderTree, fromBar: false);
        origin.EnteredBar(FocusPlace.Elsewhere, fromBar: true);

        Assert.Equal(FocusPlace.FolderTree, origin.Current);
    }

    [Fact]
    public void EnteringFromSomewhereElseReplacesTheRecord()
    {
        // Focus went from the toolbar to the page with no report of it, then back to the toolbar.
        var origin = new CommandOrigin();
        origin.EnteredBar(FocusPlace.FolderTree, fromBar: false);
        origin.EnteredBar(FocusPlace.MessageBody, fromBar: false);

        Assert.Equal(FocusPlace.MessageBody, origin.Current);
    }

    [Fact]
    public void AnEarlierVisitsClearingLeavesANewerRecordAlone()
    {
        var origin = new CommandOrigin();
        origin.EnteredBar(FocusPlace.Elsewhere, fromBar: false);
        var first = origin.LeftBar();
        origin.EnteredBar(FocusPlace.FolderTree, fromBar: false);

        origin.Forget(first!.Value);

        Assert.Equal(FocusPlace.FolderTree, origin.Current);
    }

    [Fact]
    public void OnlyLeavingABarNeedsClearing() => Assert.Null(new CommandOrigin().LeftBar());

    [Fact]
    public void AKeysOwnPlaceWinsWhileItsCommandRunsEvenWhenItThrows()
    {
        var origin = new CommandOrigin();
        origin.EnteredBar(FocusPlace.FolderTree, fromBar: false);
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

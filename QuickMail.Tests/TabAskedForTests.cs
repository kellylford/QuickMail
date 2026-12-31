using QuickMail.Helpers;
using QuickMail.Models;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// When a change of focus means the user has gone on from a tab they changed to, and when it is only Windows or the list
/// moving focus (#1555). What the window's commands then take is tested with real keys, in CommandTargetInputTests.
/// </summary>
public class TabAskedForTests
{
    private static TabAskedFor From(Pane pane) => new(new MailMessageSummary(), pane);

    [Theory]
    [InlineData(Pane.List, Pane.Folders)]
    [InlineData(Pane.List, Pane.Search)]
    [InlineData(Pane.TabStrip, Pane.List)]
    public void GoingFromOnePaneToAnotherEndsIt(Pane left, Pane landed) =>
        Assert.True(From(Pane.List).EndsWith(left, landed, isRowToRow: false, isListToRow: false, isSentThere: false));

    /// <summary>The tab is in the strip, and the bars are only passed through.</summary>
    [Theory]
    [InlineData(Pane.TabStrip)]
    [InlineData(Pane.Toolbar)]
    [InlineData(Pane.StatusBar)]
    [InlineData(Pane.Nowhere)]
    public void GoingToTheStripOrABarDoesNot(Pane landed)
    {
        var tab = From(Pane.List);
        tab.UserActed();
        Assert.False(tab.EndsWith(Pane.List, landed, isRowToRow: false, isListToRow: false, isSentThere: false));
    }

    [Theory]
    [InlineData(Pane.Body)]
    [InlineData(Pane.Header)]
    public void FocusInTheMessageDoes(Pane landed) =>
        Assert.True(From(Pane.List).EndsWith(Pane.Nowhere, landed, isRowToRow: false, isListToRow: false, isSentThere: true));

    [Fact]
    public void GoingToAnotherRowDoesUnlessTheListPutFocusThere()
    {
        Assert.True(From(Pane.List).EndsWith(Pane.List, Pane.List, isRowToRow: true, isListToRow: false, isSentThere: false));
        Assert.False(From(Pane.List).EndsWith(Pane.List, Pane.List, isRowToRow: true, isListToRow: false, isSentThere: true));
    }

    /// <summary>With nothing selected focus is on the list itself, and so it is while the list is filled again.</summary>
    [Fact]
    public void GoingFromTheListItselfToARowDoesOnlyAfterAKey()
    {
        var tab = From(Pane.List);
        Assert.False(tab.EndsWith(Pane.List, Pane.List, isRowToRow: false, isListToRow: true, isSentThere: false));
        tab.UserActed();
        Assert.True(tab.EndsWith(Pane.List, Pane.List, isRowToRow: false, isListToRow: true, isSentThere: false));
    }

    /// <summary>
    /// A menu or the tab list closes, and Windows gives focus back to the row it was on. The message is still to come, or
    /// has. Once it has failed to load, the row is where the user is.
    /// </summary>
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public void FocusGivenBackToWhereItWasDoesOnlyOnceTheLoadHasFailed(bool isLoadOver, bool failed, bool ends)
    {
        var tab = From(Pane.List);
        tab.UserActed();
        if (isLoadOver) tab.LoadIsOver(failed);
        Assert.Equal(ends, tab.EndsWith(Pane.Nowhere, Pane.List, isRowToRow: false, isListToRow: false, isSentThere: false));
    }

    /// <summary>
    /// The page they were in closed with the change of tab. Focus that comes to the list from nowhere has gone there to stay
    /// once a key has been pressed or nothing is loading, and is on its way to the message before that.
    /// </summary>
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    public void FocusThatComesToAnotherPaneFromNowhereDoesOnceItIsToStay(bool acted, bool isLoadOver, bool ends)
    {
        var tab = From(Pane.Nowhere);
        if (acted) tab.UserActed();
        if (isLoadOver) tab.LoadIsOver(failed: false);
        Assert.Equal(ends, tab.EndsWith(Pane.Nowhere, Pane.List, isRowToRow: false, isListToRow: false, isSentThere: false));
    }
}

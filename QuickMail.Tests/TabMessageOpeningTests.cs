using QuickMail.Helpers;
using Xunit;

namespace QuickMail.Tests;

public class TabMessageOpeningTests
{
    [Theory]
    // Nothing going on: going back to the message is what reports it.
    [InlineData(true, false, false, false, false)]
    // Still loading, wherever the change came from: the tab strip, or the tab list, open or already closed.
    [InlineData(false, false, false, false, true)]
    [InlineData(false, true, true, false, true)]
    [InlineData(false, false, true, true, true)]
    // Loaded behind the tab list, which opens it once it has closed.
    [InlineData(true, true, true, false, true)]
    [InlineData(true, true, true, true, true)]
    // The active tab chosen again is shown again.
    [InlineData(true, true, false, true, true)]
    // The tab list closed with Escape: back to the message that was there.
    [InlineData(true, true, false, false, false)]
    // What happened in a tab list that has closed no longer counts.
    [InlineData(true, false, true, true, false)]
    public void AMessageIsStillToOpenWhileItsTabIsLoadingOrBehindTheTabList(
        bool tabChangeFinished, bool tabListIsOpen, bool tabChangedInList, bool tabChosenInList, bool expected) =>
        Assert.Equal(expected, TabMessageOpening.IsStillToCome(tabChangeFinished, tabListIsOpen, tabChangedInList, tabChosenInList));
}

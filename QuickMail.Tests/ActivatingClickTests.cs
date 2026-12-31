using QuickMail.Helpers;
using Xunit;

namespace QuickMail.Tests;

/// <summary>Whether a click in the window's content activated it (#1555). ComingBackInputTests uses a real mouse.</summary>
public class ActivatingClickTests
{
    private const int Client = 1, Caption = 2;

    [Theory]
    [InlineData(2, Client, true)]      // a click in the content
    [InlineData(2, Caption, false)]    // a click on the title bar
    [InlineData(1, Client, false)]     // Alt+Tab, with the pointer resting on the content
    [InlineData(0, Client, false)]     // the window is being left
    public void OnlyAClickInTheContentCounts(int how, int hit, bool counts) =>
        Assert.Equal(counts, ActivatingClick.IsInContent(how, () => hit));

    /// <summary>The high word says whether the window is minimized.</summary>
    [Fact]
    public void OnlyTheLowWordSaysHowItWasActivated()
    {
        Assert.True(ActivatingClick.IsInContent(0x0001_0002, () => Client));
        Assert.False(ActivatingClick.IsInContent(0x0002_0001, () => Client));
    }

    [Fact]
    public void ThePointerIsLookedAtOnlyForAClick()
    {
        var looked = false;
        ActivatingClick.IsInContent(1, () => { looked = true; return Client; });
        Assert.False(looked);
    }
}

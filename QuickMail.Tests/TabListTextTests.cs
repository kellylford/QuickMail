using QuickMail.Helpers;
using QuickMail.Resources;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The Open Tabs window's text, now from Strings.resx (#1313, phase 2): the heading with its count
/// in English and in the pseudo language, and a scan of the window's code. Windowless: only the
/// window's static heading helper and the strings are used.
/// </summary>
public class TabListTextTests
{
    [Fact]
    public void TheHeadingKeepsItsEnglish()
    {
        var (one, many, title) = WindowSourceScan.InUiCulture("en-US", () => (TabListWindow.Heading(1), TabListWindow.Heading(4), Strings.TabList_Title));
        Assert.Equal("Open tabs (1)", one);
        Assert.Equal("Open tabs (4)", many);
        Assert.Equal("Open Tabs", title);
    }

    [Fact]
    public void TheTextIsReadInTheUiLanguage()
    {
        var texts = WindowSourceScan.InUiCulture(UiLanguage.PseudoLocale, () => new[]
        {
            TabListWindow.Heading(1), TabListWindow.Heading(3), Strings.TabList_Title, Strings.TabList_ListName,
        });
        foreach (var text in texts)
            Assert.False(UiLanguage.HasEnglishOutsideStrings(text), text);
    }

    [Fact]
    public void TheWindowsCodeTypesNoEnglish() =>
        WindowSourceScan.AssertNoTypedEnglish("TabListWindow.xaml.cs", minimumCommands: 0, minimumAnnouncements: 0);
}

using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// #1436: Alt+D and Alt+M in the calendar opened the Folder and Message menus, not the Day and Month
/// views, because the menu bar has the same letters. No calendar button may share a letter with a
/// top-level menu, or with another calendar button. Read from the XAML; windowless.
/// </summary>
public class CalendarAccessKeyTests
{
    [Fact]
    public void NoCalendarButtonSharesALetterWithATopLevelMenuOrAnotherButton()
    {
        var xaml = XamlSource.Load(MainWindowXaml());
        var menus = Named(xaml, "MainMenuBar").Elements()
            .Where(e => e.Name.LocalName == "MenuItem")
            .Select(e => (string)e.Attribute("Header")!).ToList();
        var buttons = Named(xaml, "CalendarPane").Descendants()
            .Where(e => e.Name.LocalName is "Button" or "RadioButton" or "CheckBox" or "Label")
            .Select(e => (string?)e.Attribute("Content") ?? "")
            .Where(label => AccessKey(label) is not null).ToList();

        Assert.Equal(6, menus.Count);
        // Agenda, Day, Week, Month, Go To Date, New, Edit, Delete.
        Assert.True(buttons.Count >= 8, $"found only {string.Join(", ", buttons)}");

        var clashes = menus.Concat(buttons)
            .GroupBy(label => AccessKey(label))
            .Where(g => g.Count() > 1)
            .Select(g => $"Alt+{g.Key}: {string.Join(" | ", g)}");
        Assert.Empty(clashes);
    }

    /// <summary>The letter is one of the label's own, so it is underlined where it is read.</summary>
    [Theory]
    [InlineData("Agenda", 'A')]
    [InlineData("Day", 'Y')]
    [InlineData("Week", 'W')]
    [InlineData("Month", 'O')]
    public void EachViewKeepsItsNameAndHasALetterInIt(string view, char key)
    {
        var button = Assert.Single(Named(XamlSource.Load(MainWindowXaml()), "CalendarViewGroup").Elements(),
            e => (string?)e.Attribute("AutomationProperties.Name") == view);
        var label = (string)button.Attribute("Content")!;
        Assert.Equal(view, label.Replace("_", "", StringComparison.Ordinal));
        Assert.Equal(key, AccessKey(label));
    }

    private static char? AccessKey(string label)
    {
        var mark = label.IndexOf('_', StringComparison.Ordinal);
        return mark >= 0 && mark < label.Length - 1 ? char.ToUpperInvariant(label[mark + 1]) : null;
    }

    private static XElement Named(XDocument xaml, string name) =>
        xaml.Descendants().Single(e => e.Attributes().Any(a => a.Name.LocalName == "Name" && a.Value == name));

    private static string MainWindowXaml()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var file = Path.Combine(dir.FullName, "QuickMail", "Views", "MainWindow.xaml");
            if (File.Exists(file)) return file;
        }
        throw new InvalidOperationException("MainWindow.xaml not found from " + AppContext.BaseDirectory + ".");
    }
}

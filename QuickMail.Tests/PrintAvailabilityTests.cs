// Print is one message. With several selected it shows as unavailable in the File menu, the message
// context menu and the Command Palette; the shortcut still says why, once, as a result (#1365).
// Read from the source: what is selected is known only to the real window.

using System;
using System.IO;
using Xunit;

namespace QuickMail.Tests;

public class PrintAvailabilityTests
{
    private static string AppSource(params string[] parts)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var path = Path.Combine([dir.FullName, "QuickMail", .. parts]);
            if (File.Exists(path)) return File.ReadAllText(path);
        }
        throw new InvalidOperationException(string.Join("/", parts) + " not found from " + AppContext.BaseDirectory + ".");
    }

    [Fact]
    public void ThePaletteOffersPrintOnlyForOneMessage()
    {
        var source = AppSource("Views", "MainWindow.xaml.cs");
        Assert.Contains("private bool CanPrint() => CanActOnSelectionOutsideCalendar() && HasOnePrintTarget();", source, StringComparison.Ordinal);
        Assert.Contains("isAvailable: CanPrint));", source, StringComparison.Ordinal);
        Assert.Contains("SelectedGroupTarget() is not null || GetSelectedMessages().Count <= 1", source, StringComparison.Ordinal);
    }

    [Fact]
    public void BothMenusDimPrintByThePrintTarget()
    {
        var xaml = AppSource("Views", "MainWindow.xaml");
        var count = 0;
        for (var i = xaml.IndexOf("Click=\"MenuPrint_Click\"", StringComparison.Ordinal); i >= 0;
             i = xaml.IndexOf("Click=\"MenuPrint_Click\"", i + 1, StringComparison.Ordinal))
        {
            count++;
            var end = xaml.IndexOf("</MenuItem>", i, StringComparison.Ordinal);
            Assert.True(end > i, "a Print menu item has no style.");
            Assert.Contains("{Binding HasPrintTarget}", xaml[i..end], StringComparison.Ordinal);
        }
        Assert.Equal(2, count);

        // And the View works the target out as each menu opens.
        Assert.Contains("RefreshPrintTarget();", AppSource("Views", "MainWindow.RecentFolders.cs"), StringComparison.Ordinal);
    }
}

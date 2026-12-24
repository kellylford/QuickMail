// Keyboard basics every window meets, read from the XAML source so every window is covered,
// including ones no test ever constructs:
//
// - Tab never reaches the menu bar; it is reached with Alt or F10. WPF puts a Menu and each of its
//   top-level items in the Tab order unless told not to, so every Menu needs IsTabStop="False" and
//   KeyboardNavigation.TabNavigation="None". The message window's menu lacked both, and Tab from the
//   body walked File, Message, Navigate and Tools one at a time.
// - A toolbar is one tab stop, with the arrow keys inside it. WPF's ToolBar defaults to Cycle, so a
//   toolbar left alone traps Tab inside it for good: the message window's did, and Subject, From,
//   To and Date could not be reached again. A toolbar kept out of the Tab order altogether
//   (TabNavigation="None", the main window's, reached with Ctrl+0) is allowed too.
// - A TabControl is not a Tab group of its own. It remembers its headers as the place to enter it,
//   and WPF goes there when it is a group, so Shift+Tab from a header came back to it for good, as
//   in the Address Book (#1470). Its template already keeps the headers and the page in order.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace QuickMail.Tests;

public class KeyboardBasicsXamlTests
{
    private const string Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private const string XamlNs = "http://schemas.microsoft.com/winfx/2006/xaml";

    public static TheoryData<string> XamlFiles() => new(Files());

    private static List<string> Files()
    {
        var data = new List<string>();
        foreach (var dir in new[] { "Views", "Controls" })
        {
            var full = Path.Combine(RepoRoot(), "QuickMail", dir);
            if (!Directory.Exists(full)) continue;
            foreach (var file in Directory.GetFiles(full, "*.xaml", SearchOption.AllDirectories).Order())
                data.Add(Path.GetRelativePath(Path.Combine(RepoRoot(), "QuickMail"), file));
        }
        return data;
    }

    [Fact]
    public void The_scan_finds_the_windows_with_menus_and_toolbars()
    {
        // A broken path would make every theory below pass on nothing.
        var all = Files();
        var menus = all.Count(f => Elements(f, "Menu").Any());
        var toolbars = all.Count(f => Elements(f, "ToolBar").Any());
        Assert.True(menus >= 3, $"expected at least 3 files with a Menu, found {menus}");
        Assert.True(toolbars >= 3, $"expected at least 3 files with a ToolBar, found {toolbars}");
    }

    [Theory]
    [MemberData(nameof(XamlFiles))]
    public void Every_menu_bar_is_kept_out_of_the_Tab_order(string xamlFile)
    {
        var problems = new List<string>();
        foreach (var menu in Elements(xamlFile, "Menu"))
        {
            var where = Describe(menu);
            if (menu.Attribute("IsTabStop")?.Value != "False")
                problems.Add($"{where} needs IsTabStop=\"False\"");
            if (menu.Attribute("KeyboardNavigation.TabNavigation")?.Value != "None")
                problems.Add($"{where} needs KeyboardNavigation.TabNavigation=\"None\"");
        }
        Assert.True(problems.Count == 0, $"{xamlFile}: {string.Join("; ", problems)}");
    }

    [Theory]
    [MemberData(nameof(XamlFiles))]
    public void Every_toolbar_is_one_tab_stop_with_arrow_keys_inside(string xamlFile)
    {
        var problems = new List<string>();
        foreach (var toolbar in Elements(xamlFile, "ToolBar"))
        {
            var where = Describe(toolbar);
            var tab = toolbar.Attribute("KeyboardNavigation.TabNavigation")?.Value;
            if (tab is not ("Once" or "None"))
                problems.Add($"{where} has KeyboardNavigation.TabNavigation=\"{tab ?? "(default Cycle)"}\"; "
                             + "use Once (one tab stop) or None (out of the Tab order)");
            var arrows = toolbar.Attribute("KeyboardNavigation.DirectionalNavigation")?.Value;
            if (arrows is not ("Cycle" or "Contained"))
                problems.Add($"{where} needs KeyboardNavigation.DirectionalNavigation=\"Cycle\" or \"Contained\"");
        }
        Assert.True(problems.Count == 0, $"{xamlFile}: {string.Join("; ", problems)}");
    }

    [Fact]
    public void NoTabControlIsATabGroupOfItsOwn()
    {
        var tabControls = Files().SelectMany(f => Elements(f, "TabControl").Select(e => (File: f, Element: e))).ToList();
        Assert.True(tabControls.Count >= 2, $"expected at least 2 TabControls, found {tabControls.Count}");
        var problems = tabControls
            .Where(t => t.Element.Attribute("KeyboardNavigation.TabNavigation")?.Value is not (null or "Continue"))
            .Select(t => $"{t.File}: {Describe(t.Element)} sets KeyboardNavigation.TabNavigation");
        Assert.Empty(problems);
    }

    private static IEnumerable<XElement> Elements(string relativeFile, string localName) =>
        XamlSource.Load(Path.Combine(RepoRoot(), "QuickMail", relativeFile), LoadOptions.SetLineInfo)
            .Descendants(XName.Get(localName, Presentation));

    private static string Describe(XElement e)
    {
        var name = e.Attribute(XName.Get("Name", XamlNs))?.Value;
        var line = ((System.Xml.IXmlLineInfo)e).HasLineInfo() ? ((System.Xml.IXmlLineInfo)e).LineNumber : 0;
        return name is null ? $"<{e.Name.LocalName}> at line {line}" : $"<{e.Name.LocalName}> {name}";
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(System.AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (Directory.Exists(Path.Combine(dir.FullName, "QuickMail", "Views")))
                return dir.FullName;
        throw new System.InvalidOperationException("Repo source tree not found from " + System.AppContext.BaseDirectory + ".");
    }
}

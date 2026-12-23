using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Xml.Linq;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// #1425: WPF turns <c>IsTabStop</c> off for ListBox and everything built on it, because Tab lands on
/// a row. A list with no rows therefore had no Tab stop at all, and Tab skipped it. The shared list
/// styles make the list itself the stop while it is empty.
///
/// <para>These walk the real Tab order, both ways, in both of the app's style setups: the usual themes,
/// and a Windows contrast theme, where ThemedControls is taken out. The styles are put on the window
/// itself, so the shared Application the other tests use is left alone.</para>
/// </summary>
[Collection("WpfTests")]
public class EmptyListTabStopTests
{
    public static TheoryData<Type, bool, bool> Lists()
    {
        var data = new TheoryData<Type, bool, bool>();
        foreach (var type in new[] { typeof(ListBox), typeof(ListView) })
            foreach (var contrastTheme in new[] { false, true })
                foreach (var ownStyle in new[] { false, true })
                    data.Add(type, contrastTheme, ownStyle);
        return data;
    }

    [StaTheory]
    [MemberData(nameof(Lists))]
    public void AListIsOneTabStopEmptyOrNot(Type listType, bool contrastTheme, bool ownStyle)
    {
        WpfTestHost.EnsureApplication();   // pack: URIs need one

        var rows = new ObservableCollection<string>();
        var before = new Button { Name = "Before", Content = "Before" };
        var after = new Button { Name = "After", Content = "After" };
        var list = (ListBox)Activator.CreateInstance(listType)!;
        list.Name = "TheList";
        list.ItemsSource = rows;

        var window = new Window
        {
            WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false,
            Width = 300, Height = 300,
        };
        window.Resources.MergedDictionaries.Add(Styles("AccessibleStyles"));
        if (!contrastTheme) window.Resources.MergedDictionaries.Add(Styles("ThemedControls"));
        // As a view's own list style is written: BasedOn the shared one.
        if (ownStyle) list.Style = new Style(listType, (Style)window.FindResource(listType));

        window.Content = new StackPanel { Children = { before, list, after } };
        window.Show();
        try
        {
            AssertRing("empty");

            rows.Add("One");
            rows.Add("Two");
            AssertRing("with rows");

            rows.Clear();
            AssertRing("emptied again");
        }
        finally { window.Close(); }

        void AssertRing(string state)
        {
            window.UpdateLayout();
            TabOrderWalker.Drain();

            TabOrderWalker.StartAt(window, before, "Before");
            var forward = string.Join(" -> ", TabOrderWalker.Walk(window));
            Assert.True(forward == "TheList -> After -> Before", $"Tab, {state}: {forward}");

            TabOrderWalker.StartAt(window, before, "Before");
            var back = string.Join(" -> ", TabOrderWalker.WalkBackward(window));
            Assert.True(back == "After -> TheList -> Before", $"Shift+Tab, {state}: {back}");
        }
    }

    private static ResourceDictionary Styles(string name) =>
        new() { Source = new Uri($"pack://application:,,,/QuickMail;component/Styles/{name}.xaml", UriKind.Absolute) };
}

/// <summary>
/// Every list in every window gets the shared style above, read from the XAML so windows no test
/// constructs are covered too. Windowless.
/// </summary>
public class EmptyListStyleInheritanceTests
{
    private static readonly string[] ListTypes = ["ListBox", "ListView", "DataGrid"];

    /// <summary>Lists that are meant to stay out of the Tab order, and why.</summary>
    private static readonly Dictionary<string, string> NeverATabStop = new(StringComparer.Ordinal)
    {
        ["CommandPaletteWindow.xaml/CommandList"] = "Driven by the arrow keys from the filter box, which keeps focus.",
    };

    [Fact]
    public void EveryListInEveryWindowGetsTheSharedStyle()
    {
        var problems = new List<string>();
        var lists = 0;
        var ownStyles = 0;
        foreach (var file in XamlFiles())
        {
            var fileName = Path.GetFileName(file);
            foreach (var element in XDocument.Load(file).Descendants().Where(e => ListTypes.Contains(e.Name.LocalName)))
            {
                lists++;
                var type = element.Name.LocalName;
                var where = $"{fileName}/{element.Attributes().FirstOrDefault(a => a.Name.LocalName == "Name")?.Value ?? type}";

                // The app has no DataGrid, so there is no shared style for one. Add it, with the same
                // trigger, along with the first DataGrid.
                if (type == "DataGrid") problems.Add($"{where}: there is no shared DataGrid style yet");

                if ((string?)element.Attribute("Style") is { } named)
                    problems.Add($"{where}: Style=\"{named}\" replaces the shared style");

                if ((string?)element.Attribute("IsTabStop") == "False" && !NeverATabStop.ContainsKey(where))
                    problems.Add($"{where}: IsTabStop=\"False\" keeps it out of the Tab order when it is empty");
            }

            // A style written in a view: in one list's <ListBox.Style>, or a window's resources.
            foreach (var style in XDocument.Load(file).Descendants().Where(e => e.Name.LocalName == "Style"))
            {
                var target = ((string?)style.Attribute("TargetType") ?? "").Replace("{x:Type ", "").TrimEnd('}');
                if (!ListTypes.Contains(target)) continue;
                ownStyles++;
                if ((string?)style.Attribute("BasedOn") != $"{{StaticResource {{x:Type {target}}}}}")
                    problems.Add($"{fileName}: a {target} style that is not BasedOn the shared one");
                if (style.Descendants().Any(s => s.Name.LocalName == "Setter" && (string?)s.Attribute("Property") == "IsTabStop"))
                    problems.Add($"{fileName}: a {target} style sets IsTabStop itself; the shared style does");
            }
        }

        // A broken path or name match would otherwise pass on nothing.
        Assert.True(lists >= 30, $"found only {lists} lists");
        Assert.True(ownStyles >= 2, $"found only {ownStyles} list styles in views");
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Theory]
    [InlineData("AccessibleStyles.xaml", "ListBox")]
    [InlineData("AccessibleStyles.xaml", "ListView")]
    [InlineData("ThemedControls.xaml", "ListBox")]
    [InlineData("ThemedControls.xaml", "ListView")]
    public void TheSharedStyleMakesAnEmptyListATabStop(string file, string type)
    {
        var style = XDocument.Load(Path.Combine(RepoRoot(), "QuickMail", "Styles", file)).Root!.Elements()
            .Single(e => e.Name.LocalName == "Style" && (string?)e.Attribute("TargetType") == type);
        var trigger = Assert.Single(style.Descendants(), e => e.Name.LocalName == "Trigger");
        Assert.Equal("HasItems", (string?)trigger.Attribute("Property"));
        Assert.Equal("False", (string?)trigger.Attribute("Value"));
        var setter = Assert.Single(trigger.Elements());
        Assert.Equal("IsTabStop", (string?)setter.Attribute("Property"));
        Assert.Equal("True", (string?)setter.Attribute("Value"));
    }

    private static IEnumerable<string> XamlFiles() => XamlIn("Views").Concat(XamlIn("Controls"));

    private static string[] XamlIn(string folder) =>
        Directory.GetFiles(Path.Combine(RepoRoot(), "QuickMail", folder), "*.xaml", SearchOption.AllDirectories);

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (Directory.Exists(Path.Combine(dir.FullName, "QuickMail", "Views")))
                return dir.FullName;
        throw new InvalidOperationException("Repo source tree not found from " + AppContext.BaseDirectory + ".");
    }
}

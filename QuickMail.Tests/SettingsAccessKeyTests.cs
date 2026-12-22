using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Access keys on the Settings window's General tab. That tab has more labeled controls than letters,
/// so letters repeat, and a repeated letter moves focus to each control with it in turn. A group heading
/// that shared a letter broke the turn: the heading sends focus into its group, and the next press starts
/// over at the heading, so Alt+A stuck on "Confirm before emptying trash". The headings have no access
/// keys now, no letter is shared with Save or Cancel, and no letter repeats inside one group. Read from
/// the XAML source, with each Strings reference put back as its English (<see cref="XamlSource"/>). The
/// Dutch letters are checked by LocalizedAccessKeyTests.
/// </summary>
public class SettingsAccessKeyTests
{
    private static readonly XNamespace Wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    [Fact]
    public void GeneralTabGroupHeadingsHaveNoAccessKey()
    {
        var headings = Groups(Tab("General")).Select(g => (string?)g.Attribute("Header") ?? "").ToList();
        Assert.True(headings.Count >= 8, $"Only {headings.Count} groups were found on the General tab.");
        Assert.All(headings, h => Assert.DoesNotContain("_", h, StringComparison.Ordinal));
    }

    [Fact]
    public void NoTabUsesSaveOrCancelsLetter()
    {
        var buttons = ButtonLetters();
        Assert.Equal("sc", new string(buttons.ToArray()));

        var clashes = Document().Descendants(Wpf + "TabItem").SelectMany(Keys)
            .Where(k => buttons.Contains(k.Letter))
            .Select(k => $"'{k.Text}' uses Alt+{char.ToUpperInvariant(k.Letter)}")
            .ToList();
        Assert.True(clashes.Count == 0, string.Join(Environment.NewLine, clashes));
    }

    [Fact]
    public void GeneralTabRepeatsNoLetterInsideAGroup()
    {
        var repeats = new List<string>();
        foreach (var group in Groups(Tab("General")))
        {
            repeats.AddRange(Keys(group)
                .GroupBy(k => k.Letter)
                .Where(g => g.Count() > 1)
                .Select(g => $"{group.Attribute("Header")?.Value}: Alt+{char.ToUpperInvariant(g.Key)} on " +
                             string.Join(", ", g.Select(k => $"'{k.Text}'"))));
        }
        Assert.True(repeats.Count == 0, string.Join(Environment.NewLine, repeats));
    }

    [Fact]
    public void NoGroupHeadingSharesALetterWithAnotherControlOnItsTab()
    {
        // The stuck letter: a heading and a control on the same tab, or Save or Cancel, with one key.
        var buttons = ButtonLetters();
        var stuck = new List<string>();
        foreach (var tab in Document().Descendants(Wpf + "TabItem"))
        {
            var others = Keys(tab).Select(k => k.Letter).Concat(buttons).ToList();
            foreach (var group in Groups(tab))
            {
                if (AccessKey((string?)group.Attribute("Header")) is not { } letter) continue;
                if (others.Contains(letter))
                    stuck.Add($"{tab.Attribute("Header")?.Value}: heading '{group.Attribute("Header")?.Value}' shares Alt+{char.ToUpperInvariant(letter)}");
            }
        }
        Assert.True(stuck.Count == 0, string.Join(Environment.NewLine, stuck));
    }

    private sealed record Key(char Letter, string Text);

    private static List<char> ButtonLetters()
    {
        var tabs = Document().Descendants(Wpf + "TabControl").Single();
        return tabs.ElementsAfterSelf().DescendantsAndSelf(Wpf + "Button")
            .Select(b => AccessKey((string?)b.Attribute("Content")))
            .OfType<char>()
            .ToList();
    }

    // Labeled controls inside the element, read from Content only: SettingsDialog.xaml writes every
    // control's access key there. A Header (other than a group's), or an AccessText, would need adding.
    private static List<Key> Keys(XElement scope) =>
        scope.Descendants()
            .Where(e => e.Name != Wpf + "GroupBox" && e.Name != Wpf + "TabItem")
            .Select(e => (string?)e.Attribute("Content"))
            .Where(t => t is not null && AccessKey(t) is not null)
            .Select(t => new Key(AccessKey(t)!.Value, t!))
            .ToList();

    private static IEnumerable<XElement> Groups(XElement scope) => scope.Descendants(Wpf + "GroupBox");

    private static XElement Tab(string header) =>
        Document().Descendants(Wpf + "TabItem").Single(t => (string?)t.Attribute("Header") == header);

    private static char? AccessKey(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        for (var i = 0; i < text.Length - 1; i++)
        {
            if (text[i] != '_') continue;
            if (text[i + 1] == '_') { i++; continue; }   // "__" is a literal underscore
            return char.ToLowerInvariant(text[i + 1]);
        }
        return null;
    }

    private static XDocument Document() =>
        XamlSource.Load(Path.Combine(RepoRoot(), "QuickMail", "Views", "SettingsDialog.xaml"));

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "QuickMail", "Views")))
                return dir.FullName;
        }
        throw new InvalidOperationException($"Repo source tree not found from {AppContext.BaseDirectory}.");
    }
}

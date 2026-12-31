using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// A Settings check box, radio button or button with text has a name that contains that text
/// (WCAG 2.5.3, Label in Name), so voice control reaches it by what it shows. Three check boxes
/// used to be named by longer sentences, such as "Show a confirmation dialog before permanently
/// deleting all messages in trash" for "Confirm before emptying trash" (#1342). Read from the
/// XAML source.
/// </summary>
public class SettingsControlNameTests
{
    [Fact]
    public void EveryNamedControlsNameContainsItsText()
    {
        var controls = Controls();
        Assert.True(controls.Count > 40, $"Only {controls.Count} controls with text were found; the scan is not reading the file.");

        var missing = controls
            .Where(c => c.Name is not null && !c.Name.Contains(c.Text, StringComparison.OrdinalIgnoreCase))
            .Select(c => $"'{c.Text}' is named '{c.Name}'")
            .ToList();

        Assert.True(missing.Count == 0, string.Join(Environment.NewLine, missing));
    }

    // These used to be named something else ("Desktop shortcut", "Choose save folder", "Cancel
    // and close without saving"); with no override, WPF names each by its text.
    [Theory]
    [InlineData("Keep a QuickMail shortcut on the desktop")]
    [InlineData("Choose Folder")]
    [InlineData("Cancel")]
    public void TheControlHasNoNameOverride(string text)
    {
        var control = Controls().SingleOrDefault(c => c.Text == text);
        Assert.NotNull(control.Text);
        Assert.Null(control.Name);
    }

    [Theory]
    [InlineData("Confirm before emptying trash")]
    [InlineData("Automatically save drafts while composing")]
    [InlineData("Announce formatting while navigating in HTML compose")]
    public void TheCheckBoxIsNamedByItsLabel(string label)
    {
        var control = Controls().SingleOrDefault(c => c.Text == label);
        Assert.NotNull(control.Text);
        Assert.Equal(label, control.Name);
    }

    // Tabs are reached with Ctrl+Tab, so their headers take no access key: one would clash with
    // the letters of the controls on whichever tab is showing.
    [Fact]
    public void NoTabHeaderHasAnAccessKey()
    {
        var path = Path.Combine(RepoRoot(), "QuickMail", "Views", "SettingsDialog.xaml");
        var headers = XamlSource.Load(path).Descendants()
            .Where(e => e.Name.LocalName == "TabItem")
            .Select(e => e.Attribute("Header")?.Value)
            .ToList();

        Assert.True(headers.Count >= 7, $"Only {headers.Count} tabs were found; the scan is not reading the file.");
        Assert.All(headers, h =>
        {
            Assert.True(h is not null, "A tab header is not set as an attribute; this test can't check it.");
            Assert.DoesNotContain("_", h, StringComparison.Ordinal);
        });
    }

    // Every CheckBox, RadioButton and Button with text Content: the text with the access-key
    // underscore, a trailing ellipsis, colon, or "(recommended)" / "(default)" removed (none of
    // them is part of the label a person says), and its AutomationProperties.Name if it sets one.
    private static List<(string Text, string? Name)> Controls()
    {
        var path = Path.Combine(RepoRoot(), "QuickMail", "Views", "SettingsDialog.xaml");
        return XamlSource.Load(path).Descendants()
            .Where(e => e.Name.LocalName is "CheckBox" or "RadioButton" or "Button")
            .Select(e => (Text: e.Attribute("Content")?.Value, Name: e.Attribute("AutomationProperties.Name")?.Value))
            .Where(c => c.Text is not null && !c.Text.StartsWith('{'))
            .Select(c => (System.Text.RegularExpressions.Regex.Replace(
                              c.Text!.Replace("_", "", StringComparison.Ordinal).Replace("...", "", StringComparison.Ordinal),
                              @"\s*\((recommended|default)\)$", "").TrimEnd('…', ':', ' '), c.Name))
            .ToList();
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (Directory.Exists(Path.Combine(dir.FullName, "QuickMail", "Views")))
                return dir.FullName;
        throw new InvalidOperationException("Repo source tree not found from " + AppContext.BaseDirectory + ".");
    }
}

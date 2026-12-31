using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// A compose window button with text is named by that text: the name is the label (WCAG 2.5.3,
/// Label in Name). Send, Save Draft, Add Files… and the rest used to set AutomationProperties.Name
/// to longer phrases ("Save as draft", "Add file attachments"), so the name wasn't what the button
/// shows (#1284). Only buttons whose text is an icon (B, I, U, S, "• List", "1. List") carry a
/// name of their own. Read from the XAML source.
/// </summary>
public class ComposeButtonNameTests
{
    // Buttons whose visible text is a symbol rather than a label, and the name each one has.
    private static readonly Dictionary<string, string> IconButtons = new(StringComparer.Ordinal)
    {
        ["B"] = "Bold",
        ["I"] = "Italic",
        ["U"] = "Underline",
        ["S"] = "Strikethrough",
        ["• List"] = "Bullet list",
        ["1. List"] = "Numbered list",
    };

    [Fact]
    public void NoTextButtonHasANameOtherThanItsText()
    {
        var buttons = Buttons();
        Assert.NotEmpty(buttons);

        var mismatched = buttons
            .Where(b => b.Name is not null && !IconButtons.ContainsKey(b.Text) && b.Name != b.Text)
            .Select(b => $"'{b.Text}' is named '{b.Name}'")
            .ToList();

        Assert.True(mismatched.Count == 0, string.Join(Environment.NewLine, mismatched));
    }

    [Fact]
    public void IconButtonsKeepTheirNames()
    {
        var buttons = Buttons();
        foreach (var (icon, name) in IconButtons)
        {
            var button = buttons.SingleOrDefault(b => b.Text == icon);
            Assert.True(button.Text is not null, $"No button shows '{icon}'.");
            Assert.Equal(name, button.Name);
        }
    }

    [Theory]
    [InlineData("Send")]
    [InlineData("Insert Template…")]
    [InlineData("Save as Template")]
    [InlineData("Save Draft")]
    [InlineData("_Cancel")]
    [InlineData("Add Files…")]
    [InlineData("Link")]
    [InlineData("Image")]
    [InlineData("Clear")]
    public void TheButtonHasNoNameOverride(string content)
    {
        var path = Path.Combine(RepoRoot(), "QuickMail", "Views", "ComposeWindow.xaml");
        var button = XamlSource.Load(path).Descendants()
            .SingleOrDefault(e => e.Name.LocalName == "Button" && e.Attribute("Content")?.Value == content);
        Assert.NotNull(button);
        Assert.Null(button.Attribute("AutomationProperties.Name"));
    }

    // Every Button with visible text, whether it's in Content or a child TextBlock, with the
    // access-key underscore removed (WPF leaves it out of the name too), and its Name override.
    private static List<(string Text, string? Name)> Buttons()
    {
        var path = Path.Combine(RepoRoot(), "QuickMail", "Views", "ComposeWindow.xaml");
        return XamlSource.Load(path).Descendants()
            .Where(e => e.Name.LocalName == "Button")
            .Select(e => (Text: e.Attribute("Content")?.Value
                                ?? e.Elements().FirstOrDefault(c => c.Name.LocalName == "TextBlock")?.Attribute("Text")?.Value,
                          Name: e.Attribute("AutomationProperties.Name")?.Value))
            .Where(b => b.Text is not null)
            .Select(b => (b.Text!.Replace("_", "", StringComparison.Ordinal), b.Name))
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

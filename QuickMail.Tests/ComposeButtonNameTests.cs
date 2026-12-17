using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The compose window's button row (Send, Insert Template…, Save as Template, Save Draft, Cancel)
/// takes its accessible name from its visible text. Each used to set AutomationProperties.Name to
/// a longer phrase ("Send message", "Save as draft"), so a voice-control user saying the label
/// they see wasn't matched, and the label wasn't in the name (WCAG 2.5.3). Found in acceptance
/// testing of 0.8.83 build 3. Read from the XAML source.
/// </summary>
public class ComposeButtonNameTests
{
    [Fact]
    public void EveryButtonWithTextIsNamedByThatText()
    {
        var path = Path.Combine(RepoRoot(), "QuickMail", "Views", "ComposeWindow.xaml");
        var buttons = XDocument.Load(path).Descendants()
            .Where(e => e.Name.LocalName == "Button" && e.Attribute("Content") is not null)
            .ToList();
        Assert.NotEmpty(buttons);

        var mismatched = buttons
            .Where(b => b.Attribute("AutomationProperties.Name") is { } name
                        && !ContainsEveryWord(name.Value, b.Attribute("Content")!.Value))
            .Select(b => $"'{b.Attribute("Content")!.Value}' is named '{b.Attribute("AutomationProperties.Name")!.Value}'")
            .ToList();

        Assert.True(mismatched.Count == 0, string.Join(Environment.NewLine, mismatched));
    }

    [Theory]
    [InlineData("Send")]
    [InlineData("Insert Template…")]
    [InlineData("Save as Template")]
    [InlineData("Save Draft")]
    [InlineData("_Cancel")]
    [InlineData("Add Files…")]
    public void TheButtonRowHasNoNameOverride(string content)
    {
        var path = Path.Combine(RepoRoot(), "QuickMail", "Views", "ComposeWindow.xaml");
        var button = XDocument.Load(path).Descendants()
            .SingleOrDefault(e => e.Name.LocalName == "Button" && e.Attribute("Content")?.Value == content);
        Assert.NotNull(button);
        Assert.Null(button.Attribute("AutomationProperties.Name"));
    }

    // The name holds every word the button shows. Symbols and numbering ("•", "1.", "…") and the
    // access-key underscore aren't words, so "• List" is satisfied by the name "Bullet list".
    // A lone letter is an icon, not a label: the B and I buttons are named Bold and Italic, as in Word.
    private static bool ContainsEveryWord(string name, string content)
    {
        var nameWords = Words(name);
        return Words(content).Where(w => w.Length > 1)
            .All(w => nameWords.Contains(w, StringComparer.OrdinalIgnoreCase));
    }

    private static string[] Words(string text) =>
        System.Text.RegularExpressions.Regex.Matches(text.Replace("_", "", StringComparison.Ordinal), @"\p{L}+")
            .Select(m => m.Value).ToArray();

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (Directory.Exists(Path.Combine(dir.FullName, "QuickMail", "Views")))
                return dir.FullName;
        throw new InvalidOperationException("Repo source tree not found from " + AppContext.BaseDirectory + ".");
    }
}

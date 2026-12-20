using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The source scan the window text tests share (#1313): a window's code must not type English into a
/// command palette title or category, a title: or description: argument, or an announcement. The
/// minimum counts prove the scan is really seeing the registrations and announcements it checks.
/// </summary>
internal static partial class WindowSourceScan
{
    [GeneratedRegex(@"new CommandDefinition\(\s*""[^""]*"",\s*(?:[$@]*""|[\w.]+,\s*[$@]*"")")]
    private static partial Regex LiteralCommandText();

    [GeneratedRegex(@"(?:title:|description:)\s*[$@]*""")]
    private static partial Regex LiteralNamedArgument();

    [GeneratedRegex(@"Announce\(\w+,\s*[$@]*""")]
    private static partial Regex LiteralAnnouncement();

    [GeneratedRegex(@"new CommandDefinition\(\s*""[^""]*"",\s*Strings\.\w+,\s*Strings\.")]
    private static partial Regex LocalizedCommand();

    [GeneratedRegex(@"Announce\(\w+,")]
    private static partial Regex AnyAnnouncement();

    /// <summary>Runs <paramref name="body"/> with the UI culture set, and puts it back.</summary>
    public static T InUiCulture<T>(string uiCulture, System.Func<T> body)
    {
        var ui = System.Globalization.CultureInfo.CurrentUICulture;
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(uiCulture);
        try { return body(); }
        finally { System.Globalization.CultureInfo.CurrentUICulture = ui; }
    }

    public static void AssertNoTypedEnglish(string viewFile, int minimumCommands, int minimumAnnouncements)
    {
        var source = File.ReadAllText(Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail", "Views", viewFile));
        var found = LiteralCommandText().Matches(source)
            .Concat(LiteralNamedArgument().Matches(source))
            .Concat(LiteralAnnouncement().Matches(source))
            .Select(m => m.Value).ToList();
        Assert.True(found.Count == 0, $"English typed into {viewFile}: " + string.Join(", ", found));
        Assert.True(LocalizedCommand().Count(source) >= minimumCommands, $"The scan is not seeing {viewFile}'s command registrations.");
        Assert.True(AnyAnnouncement().Count(source) >= minimumAnnouncements, $"The scan is not seeing {viewFile}'s announcements.");
    }
}

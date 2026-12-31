using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The tests with real keys are skipped unless a variable is set, and CI fails if one it knows of was skipped. A class it
/// doesn't know of could stop running with no sign of it (#1555).
/// </summary>
public class InputTestsRunInCiTests
{
    [Fact]
    public void CiChecksThatEveryClassOfInputTestsRan()
    {
        var workflow = File.ReadAllText(Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), ".github", "workflows", "quickmail.yml"));
        var listed = Regex.Matches(workflow, @"testName -like '\*([^'*]+)\*'").Select(m => m.Groups[1].Value).ToList();
        Assert.Contains("MessageOpenInputTests", listed);

        var gated = typeof(InputTests).Assembly.GetTypes()
            .Where(t => t.Name.EndsWith("InputTests", System.StringComparison.Ordinal) && t != typeof(InputTests))
            .Where(t => t.GetMethods().Any(m => m.GetCustomAttributes<FactAttribute>().Any(f => f.SkipType == typeof(InputTests))))
            .Select(t => t.Name)
            .ToList();
        Assert.Contains("MessageWindowFocusInputTests", gated);

        Assert.All(gated, name => Assert.True(
            listed.Exists(l => name.Contains(l, System.StringComparison.Ordinal) || l.StartsWith(name + ".", System.StringComparison.Ordinal)),
            name + " is not in the list in quickmail.yml."));
    }
}

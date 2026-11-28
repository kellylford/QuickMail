using System.Reflection;
using QuickMail.Helpers;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// <see cref="AppVersion.Full"/> is what people read (About, the Help menu, bug reports) and
/// carries a test build's "-test.N.M" suffix; <see cref="AppVersion.Display"/> stays numeric for
/// everything that parses it.
/// </summary>
public class AppVersionTests
{
    [Theory]
    [InlineData("0.8.77-test.110.1", "0.8.77-test.110.1")]
    [InlineData("0.8.77", "0.8.77")]
    [InlineData("0.8.77.1", "0.8.77.1")]
    // SourceLink's commit-sha suffix is build metadata, not part of the version.
    [InlineData("0.8.77-test.110.1+0123456789abcdef0123456789abcdef01234567", "0.8.77-test.110.1")]
    [InlineData("0.8.77+0123456789abcdef", "0.8.77")]
    [InlineData("  0.8.77-test.5.2  ", "0.8.77-test.5.2")]
    public void FullFrom_KeepsTheVersionAndDropsBuildMetadata(string informational, string expected)
    {
        Assert.Equal(expected, AppVersion.FullFrom(informational, "0.8.77"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("+0123456789abcdef")]
    public void FullFrom_FallsBackToTheNumericVersion_WhenThereIsNoVersionText(string? informational)
    {
        Assert.Equal("0.8.77", AppVersion.FullFrom(informational, "0.8.77"));
    }

    [Fact]
    public void Full_IsTheAssemblysInformationalVersion()
    {
        var informational = typeof(AppVersion).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

        Assert.Equal(AppVersion.FullFrom(informational, AppVersion.Display), AppVersion.Full);
        Assert.DoesNotContain("+", AppVersion.Full, System.StringComparison.Ordinal);
    }

    [Fact]
    public void Display_StaysNumeric_SoTheUpdateCheckCanParseIt()
    {
        Assert.True(System.Version.TryParse(AppVersion.Display, out _), $"'{AppVersion.Display}' did not parse.");
    }

    /// <summary>
    /// A build that does not set an informational version (a release, a local build) reads the
    /// same in both forms, so nothing changes for people running a release.
    /// </summary>
    [Fact]
    public void Full_StartsWithTheNumericVersion()
    {
        Assert.StartsWith(AppVersion.Display, AppVersion.Full, System.StringComparison.Ordinal);
    }
}

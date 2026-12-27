using System.IO;
using QuickMail.Helpers;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The About dialog credits every contributor (#1543). The list is approved as written, so the
/// test pins it exactly, in order: adding, removing or reordering a name is a decision, not an
/// edit. Windowless: it reads the list and the dialog's source, and never builds the dialog.
/// </summary>
public class AboutContributorsTests
{
    private static readonly string[] Approved =
    [
        "André Polykanine",
        "douglawlor",
        "Muntazir Fadhel",
        "Robbert van der Starre (Dutch translation)",
        "serrebidev",
        "Timothy Spaulding",
        "valiant8086",
    ];

    [Fact]
    public void TheListIsExactlyTheApprovedNamesInOrder()
    {
        Assert.Equal(Approved, AppContributors.Names);
    }

    [Fact]
    public void TheListIsAlphabetical()
    {
        var sorted = AppContributors.Names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
        Assert.Equal(sorted, AppContributors.Names);
    }

    [Fact]
    public void TheDialogShowsTheListUnderAContributorsHeading()
    {
        var views = Path.Combine(RepoRoot(), "QuickMail", "Views");
        var xaml = File.ReadAllText(Path.Combine(views, "AboutDialog.xaml"));
        var code = File.ReadAllText(Path.Combine(views, "AboutDialog.xaml.cs"));

        Assert.Contains("Text=\"Contributors\"", xaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"ContributorsPanel\"", xaml, StringComparison.Ordinal);
        Assert.Contains("AppContributors.Names", code, StringComparison.Ordinal);
        // No name is written into the dialog itself: the list lives in one place.
        foreach (var name in Approved)
        {
            Assert.DoesNotContain(name, xaml, StringComparison.Ordinal);
            Assert.DoesNotContain(name, code, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TheDialogGrowsToFitSoTheCloseButtonIsNeverClipped()
    {
        var xaml = File.ReadAllText(Path.Combine(RepoRoot(), "QuickMail", "Views", "AboutDialog.xaml"));
        Assert.Contains("SizeToContent=\"Height\"", xaml, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"\sHeight=""\d", xaml);
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (Directory.Exists(Path.Combine(dir.FullName, "QuickMail", "Views")))
                return dir.FullName;
        throw new InvalidOperationException("Repo source tree not found from " + AppContext.BaseDirectory + ".");
    }
}

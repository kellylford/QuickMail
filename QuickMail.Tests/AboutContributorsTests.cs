using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using QuickMail.Helpers;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The About dialog credits every contributor (#1543). The list is approved as written, so the
/// test pins it exactly, in order: adding, removing or reordering a name is a decision, not an
/// edit. These tests are windowless: they read the list and the dialog's source.
/// </summary>
public class AboutContributorsTests
{
    internal static readonly string[] Approved =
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
    public void TheDialogShowsExactlyTheApprovedNamesInOrder()
    {
        Assert.Equal(Approved, AppContributors.All.Select(c => c.DisplayText));
    }

    [Fact]
    public void ANameIsKeptApartFromItsRole()
    {
        // The role is translated and the name is not, so they are separate strings.
        var robbert = Assert.Single(AppContributors.All, c => c.Role is not null);
        Assert.Equal("Robbert van der Starre", robbert.Name);
        Assert.Equal("Dutch translation", robbert.Role);
    }

    [Fact]
    public void NoNameIsWrittenIntoTheDialogItself()
    {
        var views = Path.Combine(RepoRoot(), "QuickMail", "Views");
        var xaml = File.ReadAllText(Path.Combine(views, "AboutDialog.xaml"));
        var code = File.ReadAllText(Path.Combine(views, "AboutDialog.xaml.cs"));

        Assert.Contains("AppContributors.All", code, StringComparison.Ordinal);
        foreach (var c in AppContributors.All)
        {
            Assert.DoesNotContain(c.Name, xaml, StringComparison.Ordinal);
            Assert.DoesNotContain(c.Name, code, StringComparison.Ordinal);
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

/// <summary>
/// What screen readers get from the About dialog: the Contributors heading and each name as a
/// text element in the UI Automation control view. It shows the dialog off screen, so it runs in
/// WpfTests (the VM and CI only).
/// </summary>
[Collection("WpfTests")]
public class AboutContributorsAutomationTests
{
    [StaFact]
    public void TheHeadingAndEveryNameAreTextElementsInOrder()
    {
        WpfTestHost.EnsureApplication();
        // Shown, off screen and not activated: an unshown window has no visual tree under its
        // automation peer, so there would be nothing to walk.
        var dialog = new AboutDialog
        {
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000,
        };
        try
        {
            dialog.Show();
            dialog.UpdateLayout();
            var peer = UIElementAutomationPeer.CreatePeerForElement(dialog);
            var texts = new List<AutomationPeer>();
            Collect(peer, texts);
            var names = texts.Select(p => p.GetName()).ToList();

            var heading = Assert.Single(texts, p => p.GetName() == "Contributors");
            Assert.Equal(AutomationHeadingLevel.Level2, heading.GetHeadingLevel());

            var start = names.IndexOf("Contributors");
            Assert.Equal(AboutContributorsTests.Approved, names.Skip(start + 1).Take(AboutContributorsTests.Approved.Length));
        }
        finally
        {
            dialog.Close();
        }
    }

    // The control view: the elements a screen reader walks.
    private static void Collect(AutomationPeer peer, List<AutomationPeer> texts)
    {
        foreach (var child in peer.GetChildren() ?? [])
        {
            if (child.IsControlElement() && child.GetAutomationControlType() == AutomationControlType.Text)
                texts.Add(child);
            Collect(child, texts);
        }
    }
}

using System;
using System.IO;
using System.Linq;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Issue #483: a link opened from a message window landed in an in-app WebView2 popup
/// instead of the user's default browser — no browser cookies, passkeys, or password
/// manager. The reading pane was fine; the message window was not.
///
/// The cause is that WebView2 splits link activation across two events. An ordinary link
/// raises <c>NavigationStarting</c>; a link carrying <c>target="_blank"</c>, or one
/// activated with Ctrl/Shift/middle-click, raises <c>NewWindowRequested</c> INSTEAD, and
/// the parent WebView never sees a NavigationStarting for it. Handling only the first
/// event looks correct in every hand-written test message and fails on real newsletter
/// mail, which is why this shipped.
///
/// These are source-text guards rather than behaviour tests because exercising the real
/// events requires an initialised WebView2 runtime and a live network navigation. They
/// discover the hosts from the XAML, so a new WebView2-hosting window is covered the day
/// it is added — no test-side registration list to forget.
/// </summary>
public class ExternalLinkWiringTests
{
    private static DirectoryInfo RepoRoot()
    {
        var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "QuickMail", "Views")))
            dir = dir.Parent;

        Assert.NotNull(dir);
        return dir!;
    }

    /// <summary>
    /// Every Views/*.xaml that instantiates a WebView2 (or QuickMail's MessageBodyWebView, which is one),
    /// paired with its code-behind. Matches the element tag, not the bare word: several views mention
    /// WebView2 only in a comment or carry a leftover xmlns for it without hosting one.
    /// </summary>
    public static TheoryData<string> WebViewHosts()
    {
        var data = new TheoryData<string>();
        foreach (var name in WebViewHostFiles()) data.Add(name);
        return data;
    }

    private static string[] WebViewHostFiles()
    {
        var viewsDir = Path.Combine(RepoRoot().FullName, "QuickMail", "Views");
        var element  = new System.Text.RegularExpressions.Regex(@"<[A-Za-z0-9_.]*:?(?:WebView2|MessageBodyWebView)\b");
        return Directory.EnumerateFiles(viewsDir, "*.xaml")
                        .Where(xaml => element.IsMatch(XamlSource.ReadAllText(xaml)))
                        .Select(xaml => Path.GetFileName(xaml))
                        .ToArray();
    }

    [Fact]
    public void WebViewHosts_AreDiscovered()
    {
        // Guards the discovery itself: if the XAML scan silently found nothing, every
        // [Theory] case below would vacuously pass.
        Assert.NotEmpty(WebViewHosts());
    }

    /// <summary>The message windows host the WebView2 through MessageBodyWebView; the scan still finds them.</summary>
    [Theory]
    [InlineData("MainWindow.xaml")]
    [InlineData("MessageWindow.xaml")]
    [InlineData("MarkdownPreviewWindow.xaml")]
    public void WebViewHostsIncludeTheMessageWindows(string xamlFileName) =>
        Assert.Contains(xamlFileName, WebViewHostFiles());

    /// <summary>
    /// A window that writes link outcomes into its document ("Could not open the link.") must also
    /// create the region they're written into; without it TextScript finds nowhere to write and the
    /// outcome is silent. The message window had the first and not the second (found in the VM test
    /// of #1196, 9 of 9 runs silent).
    /// </summary>
    [Theory]
    [MemberData(nameof(WebViewHosts))]
    public void EveryHostThatWritesLinkOutcomesCreatesTheirRegion(string xamlFileName)
    {
        var codeBehind = Path.Combine(RepoRoot().FullName, "QuickMail", "Views", xamlFileName + ".cs");
        var source = XamlSource.ReadAllText(codeBehind);
        if (!source.Contains("LinkContextMenuSupport.TextScript(", StringComparison.Ordinal)) return;

        Assert.True(
            source.Contains("LinkContextMenuSupport.StatusRegionScript", StringComparison.Ordinal),
            $"{xamlFileName}.cs writes link outcomes into its document but never adds " +
            "LinkContextMenuSupport.StatusRegionScript, so they are never written or spoken.");
    }

    [Theory]
    [MemberData(nameof(WebViewHosts))]
    public void EveryWebViewHost_HandlesNewWindowRequested(string xamlFileName)
    {
        var codeBehind = Path.Combine(RepoRoot().FullName, "QuickMail", "Views", xamlFileName + ".cs");
        Assert.True(File.Exists(codeBehind), $"missing code-behind for {xamlFileName}");
        var source = XamlSource.ReadAllText(codeBehind);

        Assert.True(
            source.Contains("NewWindowRequested", StringComparison.Ordinal),
            $"{xamlFileName}.cs hosts a WebView2 but never handles NewWindowRequested. " +
            "Without it, target=\"_blank\" links and Ctrl/Shift/middle-clicks open in an " +
            "in-app WebView2 popup instead of the user's default browser (issue #483).");
    }

    [Theory]
    [MemberData(nameof(WebViewHosts))]
    public void EveryWebViewHost_RoutesExternalLinksThroughThePolicy(string xamlFileName)
    {
        var codeBehind = Path.Combine(RepoRoot().FullName, "QuickMail", "Views", xamlFileName + ".cs");
        var source = XamlSource.ReadAllText(codeBehind);

        // Message content is untrusted, so the URI must go through ExternalUriPolicy's
        // scheme allow-list rather than straight to ShellExecute. The reading pane and the message
        // window reach it through MailtoLink.Activate, which keeps email links in QuickMail and
        // hands every other link to ExternalUriPolicy (#1196; MailtoLinkTests pins that route).
        Assert.True(
            source.Contains("ExternalUriPolicy", StringComparison.Ordinal) ||
            source.Contains("OpenExternal", StringComparison.Ordinal) ||
            source.Contains("MailtoLink.Activate(", StringComparison.Ordinal),
            $"{xamlFileName}.cs must hand external URIs to ExternalUriPolicy, not to Process.Start directly.");

        // Mentioning the route is not proof that it is the only one: a host could still pass
        // MailtoLink.Activate an opener of its own that calls Process.Start (#1196 review). Starting
        // a process belongs to ExternalUriPolicy alone.
        Assert.DoesNotContain("Process.Start", source, StringComparison.Ordinal);
    }
}

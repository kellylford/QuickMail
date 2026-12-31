using System;
using System.IO;
using System.Linq;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Xml.Linq;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Every toolbar has a short accessible name, a label without the role: a screen reader already says
/// "tool bar", so "Main toolbar" was heard as "Main toolbar tool bar", and an unnamed one as only
/// "tool bar". The scan covers every ToolBar in the app's XAML; the peer tests read the names the
/// way a screen reader does, from the automation peer.
/// </summary>
[Collection("WpfTests")]
public class ToolbarNameTests
{
    private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    [Fact]
    public void EveryToolbarHasANameWithoutTheRole()
    {
        var views = Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail");
        var toolbars = Directory.EnumerateFiles(views, "*.xaml", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                     && !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .SelectMany(f => XamlSource.Load(f).Descendants(Presentation + "ToolBar")
                .Select(t => (File: Path.GetFileName(f), Name: (string?)t.Attribute("AutomationProperties.Name"))))
            .ToList();

        // Guards the scan itself: it must be finding the toolbars there are.
        Assert.True(toolbars.Count >= 4, $"Found only {toolbars.Count} ToolBar elements.");
        Assert.All(toolbars, t =>
        {
            Assert.False(string.IsNullOrWhiteSpace(t.Name), $"A ToolBar in {t.File} has no AutomationProperties.Name.");
            var squeezed = t.Name!.Replace(" ", string.Empty, StringComparison.Ordinal);
            Assert.False(squeezed.Contains("toolbar", StringComparison.OrdinalIgnoreCase),
                $"The ToolBar \"{t.Name}\" in {t.File} names its role; the screen reader says it already.");
        });
    }

    [StaFact]
    public void TheMainToolbarIsNamedMain()
    {
        WpfTestHost.EnsureStyles("AccessibleStyles", "ThemedControls");
        var imap     = new StubImapMailService();
        var accounts = new StubAccountService();
        var creds    = new StubCredentialService();
        var store    = new StubLocalStoreService();
        var config   = new StubConfigService();
        var registry = new StubCommandRegistry();
        var vm = new MainViewModel(imap, accounts, creds, store, new StubOAuthService(),
            new StubSyncService(), config, registry, new StubViewService(), new StubRuleService(),
            new StubSmtpService());
        var window = new MainWindow(vm, new StubSmtpService(), accounts, creds, imap,
            new StubOAuthService(), registry, new StubContactService(), config, store,
            new StubViewService(), new StubRuleService(), new StubTemplateService(),
            new StubFeatureGate());
        try
        {
            AssertToolbarName(window.FindName("MainToolbar") as ToolBar, "Main");
        }
        finally
        {
            window.Close();
        }
    }

    [StaFact]
    public void TheComposeFormattingToolbarIsNamedFormatting()
    {
        var vm = new ComposeViewModel(new StubSmtpService(), new StubAccountService(),
            new StubCredentialService(), new StubImapMailService(), new StubTemplateService());
        var window = new ComposeWindow(vm, new StubContactService(), new StubTemplateService(), new StubConfigService());
        try
        {
            AssertToolbarName(window.FindName("FormattingToolbar") as ToolBar, "Formatting");
        }
        finally
        {
            window.Close();
        }
    }

    [StaFact]
    public void TheMessageWindowToolbarIsNamedMessage()
    {
        var window = new MessageWindow(new MessageWindowViewModel(), new StubImapMailService(), new StubLocalStoreService());
        try
        {
            AssertToolbarName(window.FindName("MessageToolbar") as ToolBar, "Message");
        }
        finally
        {
            window.Close();
        }
    }

    private static void AssertToolbarName(ToolBar? toolbar, string expected)
    {
        Assert.NotNull(toolbar);
        var peer = UIElementAutomationPeer.CreatePeerForElement(toolbar!);
        Assert.NotNull(peer);
        Assert.Equal(expected, peer.GetName());
        Assert.Equal(AutomationControlType.ToolBar, peer.GetAutomationControlType());
    }
}

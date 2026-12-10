using System.Linq;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// View → Views (#1102): each item is read by its visible label. Save View… was named "Save current
/// state as a view" and Manage Views… "Open View Manager", names a screen reader said in place of
/// what the menu shows.
/// </summary>
[Collection("WpfTests")]
public class ViewsMenuNameTests
{
    private static MainWindow MakeWindow()
    {
        var imap     = new StubImapMailService();
        var accounts = new StubAccountService();
        var creds    = new StubCredentialService();
        var store    = new StubLocalStoreService();
        var config   = new StubConfigService();
        var registry = new StubCommandRegistry();

        var vm = new MainViewModel(imap, accounts, creds, store, new StubOAuthService(),
            new StubSyncService(), config, registry, new StubViewService(), new StubRuleService(),
            new StubSmtpService());

        return new MainWindow(vm, new StubSmtpService(), accounts, creds, imap,
            new StubOAuthService(), registry, new StubContactService(), config, store,
            new StubViewService(), new StubRuleService(), new StubTemplateService(),
            new StubFeatureGate());
    }

    private static string PeerName(MenuItem item) =>
        UIElementAutomationPeer.CreatePeerForElement(item).GetName();

    [StaFact]
    public void EveryViewsMenuItem_IsNamedByItsLabel()
    {
        WpfTestHost.EnsureStyles("AccessibleStyles", "ThemedControls");
        var window = MakeWindow();
        try
        {
            var views = window.FindName("ViewsMenuItem") as MenuItem;
            Assert.NotNull(views);
            var items = views!.Items.OfType<MenuItem>().ToList();

            Assert.Equal("Save View…", PeerName(items.Single(i => (string)i.Header == "_Save View…")));
            Assert.Equal("Manage Views…", PeerName(items.Single(i => (string)i.Header == "_Manage Views…")));
            Assert.Equal("Clear View", PeerName(items.Single(i => (string)i.Header == "_Clear View")));

            // And any other item there: the label, with the access key's underscore taken out.
            foreach (var item in items)
                if (item.Header is string header)
                    Assert.Equal(header.Replace("_", ""), PeerName(item));
        }
        finally { window.Close(); }
    }
}

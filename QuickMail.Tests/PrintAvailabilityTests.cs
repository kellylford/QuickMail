// Print is one message. With several selected, the File menu's and the message context menu's Print
// items dim (HasPrintTarget, worked out as each menu opens), but the command itself stays available:
// the key dispatcher drops an unavailable command without a word, and the Command Palette lists and
// runs every command whatever its availability. So every route reaches PrintSelectedMessageCoreAsync,
// which says why, once, as a result. The key and the registered command are run against a real
// window, with two messages selected, in MouseClickInputTests (gated with the other input tests).

using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using QuickMail.Models;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

public class PrintAvailabilityTests
{
    [Fact]
    public void ThePaletteListsAndRunsACommandWhateverItsAvailability()
    {
        // Why Print's refusal lives in the command and not in its availability: the palette does not
        // ask. A one-message check in isAvailable would hide nothing there, only silence the key.
        var registry = new StubCommandRegistry();
        var ran = 0;
        registry.Register(new CommandDefinition("mail.print", "Mail", "Print…", () => ran++,
            isAvailable: () => false));

        var palette = new CommandPaletteViewModel(registry);

        var listed = Assert.Single(palette.FilteredCommands);
        Assert.Equal("mail.print", listed.Id);
        palette.SelectedCommand = listed;
        palette.ExecuteSelectedCommand.Execute(null);
        Assert.Equal(1, ran);
    }
}

// Loads a real MainWindow (not shown), so it is in the collection that serializes window-loading
// tests (#590).
[Collection("WpfTests")]
public class PrintMenuDimmingTests
{
    private static MainWindow MakeWindow(out MainViewModel vm)
    {
        WpfTestHost.EnsureStyles("AccessibleStyles", "ThemedControls");
        var imap     = new StubImapMailService();
        var accounts = new StubAccountService();
        var creds    = new StubCredentialService();
        var store    = new StubLocalStoreService();
        var config   = new StubConfigService();
        var registry = new StubCommandRegistry();

        vm = new MainViewModel(imap, accounts, creds, store, new StubOAuthService(),
            new StubSyncService(), config, registry, new StubViewService(), new StubRuleService(),
            new StubSmtpService());

        return new MainWindow(vm, new StubSmtpService(), accounts, creds, imap,
            new StubOAuthService(), registry, new StubContactService(), config, store,
            new StubViewService(), new StubRuleService(), new StubTemplateService(),
            new StubFeatureGate());
    }

    private static MenuItem PrintItemIn(ItemsControl menu) =>
        Descendants(menu).Single(i => (string)i.Header == "_Print…");

    private static System.Collections.Generic.IEnumerable<MenuItem> Descendants(ItemsControl menu)
    {
        foreach (var item in menu.Items.OfType<MenuItem>())
        {
            yield return item;
            foreach (var inner in Descendants(item)) yield return inner;
        }
    }

    private static void Drain()
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(
            System.Windows.Threading.DispatcherPriority.SystemIdle, new System.Action(() => frame.Continue = false));
        System.Windows.Threading.Dispatcher.PushFrame(frame);
    }

    [StaFact]
    public void BothPrintItemsDimWithoutASinglePrintTargetAndStayEnabled()
    {
        // The theme tokens are loaded by the theme service at run time, which these tests do not
        // start. A brush of a colour nothing else uses stands in for the token, application-wide,
        // since the context menu is not in the window's tree and finds resources from there.
        var disabled = Color.FromRgb(0x12, 0x34, 0x56);
        var resources = Application.Current.Resources;
        var hadToken = resources.Contains("Theme.TextDisabled");
        var previous = hadToken ? resources["Theme.TextDisabled"] : null;
        resources["Theme.TextDisabled"] = new SolidColorBrush(disabled);
        var window = MakeWindow(out var vm);
        try
        {
            var menuBar = window.FindName("MainMenuBar") as Menu;
            Assert.NotNull(menuBar);
            var contextMenu = window.FindResource("MessageContextMenu") as ContextMenu;
            Assert.NotNull(contextMenu);
            // What opening it does: a context menu takes its DataContext from its placement target.
            contextMenu.DataContext = vm;

            foreach (var item in new[] { PrintItemIn(menuBar), PrintItemIn(contextMenu) })
            {
                // From true to false, so the change is raised; with the dispatcher drained, since a
                // binding whose source was not ready when the window was built attaches at DataBind
                // priority, on a later turn.
                vm.HasPrintTarget = true;
                Drain();
                vm.HasPrintTarget = false;
                Drain();
                Assert.True(item.Foreground is SolidColorBrush dim && dim.Color == disabled,
                            $"Print is not dimmed with no single print target: Foreground {item.Foreground}, " +
                            $"DataContext {item.DataContext?.GetType().Name ?? "null"}, in {(ReferenceEquals(item, PrintItemIn(menuBar)) ? "the File menu" : "the context menu")}.");
                // Dimmed, not disabled: it stays in the arrow-key order and says why when chosen.
                Assert.True(item.IsEnabled);

                vm.HasPrintTarget = true;
                Drain();
                Assert.False(item.Foreground is SolidColorBrush shown && shown.Color == disabled,
                             "Print stayed dimmed with a single print target.");
            }
        }
        finally
        {
            window.Close();
            if (hadToken) resources["Theme.TextDisabled"] = previous;
            else resources.Remove("Theme.TextDisabled");
        }
    }
}

using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// #1386, #1454: in Add Account, Alt+V (Advanced settings) clicked the header without moving focus.
/// The section is already open once Other is chosen or a settings lookup finds nothing, so the first
/// press closed it, with nothing reported, and it took a second press to open it again.
/// </summary>
[Collection("WpfTests")]
public class AdvancedSettingsAccessKeyTests
{
    [StaTheory]
    [InlineData(false)]
    [InlineData(true)]   // opened already, by choosing Other or by a lookup that found nothing
    public void OnePressFromAFieldEndsOpenWithFocusOnTheHeader(bool alreadyOpen)
    {
        using var dialog = new Dialog();
        dialog.Vm.IsAdvancedExpanded = alreadyOpen;
        dialog.FocusTheDisplayName();

        dialog.PressAltV();

        Assert.True(dialog.Vm.IsAdvancedExpanded);
        Assert.Equal("HeaderSite", dialog.FocusedName);

        // Focus on the header: now the key closes and opens it, and focus stays. The control asks
        // about real keyboard focus, which only an active window has.
        dialog.SkipUnlessActive();
        dialog.PressAltV();
        Assert.False(dialog.Vm.IsAdvancedExpanded);
        Assert.Equal("HeaderSite", dialog.FocusedName);
        dialog.PressAltV();
        Assert.True(dialog.Vm.IsAdvancedExpanded);
        Assert.Equal("HeaderSite", dialog.FocusedName);
    }

    [StaFact]
    public void TheSectionKeepsItsNameRoleAndState()
    {
        using var dialog = new Dialog();
        dialog.Vm.IsAdvancedExpanded = false;
        var peer = UIElementAutomationPeer.CreatePeerForElement(dialog.Advanced);

        Assert.Equal("Advanced settings", peer.GetName());
        Assert.Equal(AutomationControlType.Group, peer.GetAutomationControlType());
        var state = Assert.IsAssignableFrom<IExpandCollapseProvider>(peer.GetPattern(PatternInterface.ExpandCollapse));
        Assert.Equal(ExpandCollapseState.Collapsed, state.ExpandCollapseState);

        dialog.FocusTheDisplayName();
        dialog.PressAltV();
        Assert.Equal(ExpandCollapseState.Expanded, state.ExpandCollapseState);
    }

    /// <summary>A key inside the open section still goes to its own field.</summary>
    [StaFact]
    public void AKeyInsideTheSectionIsLeftAlone()
    {
        using var dialog = new Dialog();
        dialog.Vm.SelectedProvider = new ProviderCatalog().Other;
        dialog.Vm.IsAdvancedExpanded = true;
        dialog.Settle();

        Assert.Same(dialog.Named<TextBox>("ImapHostBox"), dialog.TargetOf("H"));
    }

    /// <summary>#1454: Manage Accounts has the same section and the same key.</summary>
    [StaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ManageAccountsDoesTheSame(bool alreadyOpen)
    {
        WpfTestHost.EnsureStyles("AccessibleStyles", "ThemedControls");
        var vm = new AccountManagerViewModel(
            new StubAccountService(), new StubCredentialService(), new StubImapMailService(),
            new StubOAuthService(), new StubLocalStoreService(), new StubConfigService(),
            new StubFeatureGate(), new ProviderCatalog());
        var account = new AccountModel
        {
            Id = Guid.NewGuid(), AccountName = "Test account", Username = "someone@example.com",
            AuthType = AuthType.Password, ImapHost = "imap.example.com", SmtpHost = "smtp.example.com",
        };
        vm.Accounts.Add(account);
        vm.SelectedAccount = account;   // the form is disabled without one
        using var dialog = new Dialog(new AccountManagerDialog(vm));
        vm.IsAdvancedExpanded = alreadyOpen;
        dialog.Focus("AccountNameBox");

        dialog.PressAltV();

        Assert.True(vm.IsAdvancedExpanded);
        Assert.Equal("HeaderSite", dialog.FocusedName);
    }

    /// <summary>
    /// Alt+V from the address box leaves the box, which starts the settings lookup. When the lookup
    /// succeeds, the section the user just opened stays open and focus stays on its header.
    /// </summary>
    [StaTheory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ALookupThatSucceedsLeavesTheSectionOpen(bool alreadyOpen, bool findsMicrosoft)
    {
        var lookup = new WaitingLookup();
        using var dialog = new Dialog(lookup);
        dialog.Focus("UsernameBox");
        dialog.Vm.Username = "someone@example.edu";
        if (alreadyOpen)
        {
            // Choosing Other opens the section for the user. The form starts on Other, so leave it first.
            var other = dialog.Vm.SelectedProvider;
            dialog.Vm.SelectedProvider = new ProviderCatalog().ById(ProviderCatalog.YahooId);
            dialog.Vm.SelectedProvider = other;
        }
        dialog.Settle();
        Assert.Equal(alreadyOpen, dialog.Vm.IsAdvancedExpanded);

        dialog.PressAltV();
        Assert.Equal(1, lookup.Calls);
        lookup.Finish(findsMicrosoft);
        dialog.Settle();

        Assert.Equal(findsMicrosoft ? "outlook.office365.com" : "mail.example.edu", dialog.Vm.ImapHost);
        Assert.True(dialog.Vm.IsAdvancedExpanded);
        Assert.Equal("HeaderSite", dialog.FocusedName);
    }

    /// <summary>
    /// A lookup that finds Microsoft 365 hides the server fields. Focus in one of them goes to the header.
    /// </summary>
    [StaFact]
    public void FocusInAServerFieldTheLookupHidesGoesToTheHeader()
    {
        var lookup = new WaitingLookup();
        var gate = new StubFeatureGate();
        gate[FeatureFlag.GraphBackend] = true;
        using var dialog = new Dialog(lookup, gate);
        dialog.Focus("UsernameBox");
        dialog.Vm.Username = "someone@example.edu";
        dialog.PressAltV();
        dialog.Focus("ImapHostBox");

        lookup.Finish(findsMicrosoft: true);
        dialog.Settle();

        Assert.True(dialog.Vm.IsGraphBackend, "test premise: a work account connects over Graph");
        Assert.True(dialog.Vm.IsAdvancedExpanded);
        Assert.Equal("HeaderSite", dialog.FocusedName);
    }

    /// <summary>
    /// A lookup that finishes with focus in a server field selects what it filled in, so typing replaces it.
    /// </summary>
    [StaTheory]
    [InlineData("ImapHostBox", "mail.example.edu")]
    [InlineData("SmtpPortBox", "587")]
    public void AServerFieldFilledUnderFocusIsSelected(string field, string found)
    {
        var lookup = new WaitingLookup();
        using var dialog = new Dialog(lookup);
        dialog.Focus("UsernameBox");
        dialog.Vm.Username = "someone@example.edu";
        dialog.PressAltV();
        dialog.Focus(field);
        Assert.Equal("", dialog.Named<TextBox>(field).SelectedText);

        lookup.Finish(findsMicrosoft: false);
        dialog.Settle();

        Assert.Equal(field, dialog.FocusedName);
        Assert.Equal(found, dialog.Named<TextBox>(field).Text);
        Assert.Equal(found, dialog.Named<TextBox>(field).SelectedText);
    }

    /// <summary>A field the lookup does not fill keeps its selection.</summary>
    [StaFact]
    public void AFieldTheLookupLeavesAloneIsNotSelected()
    {
        var lookup = new WaitingLookup();
        using var dialog = new Dialog(lookup);
        dialog.Focus("UsernameBox");
        dialog.Vm.Username = "someone@example.edu";
        dialog.Vm.DisplayName = "Someone";
        dialog.FocusTheDisplayName();

        lookup.Finish(findsMicrosoft: false);
        dialog.Settle();

        Assert.Equal("mail.example.edu", dialog.Vm.ImapHost);
        Assert.Equal("", dialog.Named<TextBox>("DisplayNameBox").SelectedText);
    }

    /// <summary>
    /// The usual way through the form: Tab from the address lands in Password while the lookup runs. When
    /// it finds Microsoft 365 the password box goes, and focus moves to the sign-in button.
    /// </summary>
    [StaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void FocusInThePasswordTheLookupHidesGoesToSignIn(bool graph)
    {
        var lookup = new WaitingLookup();
        var gate = new StubFeatureGate();
        gate[FeatureFlag.GraphBackend] = graph;
        using var dialog = new Dialog(lookup, gate);
        dialog.Focus("UsernameBox");
        dialog.Vm.Username = "someone@example.edu";
        dialog.PressTab();
        Assert.Equal("PasswordBox", dialog.FocusedName);
        Assert.Equal(1, lookup.Calls);

        lookup.Finish(findsMicrosoft: true);
        dialog.Settle();

        Assert.False(dialog.Named<PasswordBox>("PasswordBox").IsVisible);
        Assert.Equal("SignInMicrosoftButton", dialog.FocusedName);
    }

    /// <summary>
    /// A letter shared with another control moves between the two. WPF goes on from the control that
    /// says it has focus, and this one's focus is on its header.
    /// </summary>
    [StaFact]
    public void ASharedLetterOnlyMovesAndTheHeaderCountsAsHavingFocus()
    {
        using var dialog = new Dialog();
        dialog.Vm.IsAdvancedExpanded = false;
        dialog.FocusTheDisplayName();

        dialog.PressAltV(shared: true);

        Assert.False(dialog.Vm.IsAdvancedExpanded);
        Assert.Equal("HeaderSite", dialog.FocusedName);
        dialog.SkipUnlessActive();
        Assert.True(HasEffectiveKeyboardFocus(dialog.Advanced));
        dialog.FocusTheDisplayName();
        Assert.False(HasEffectiveKeyboardFocus(dialog.Advanced));
    }

    /// <summary>What AccessKeyManager asks each control with the letter.</summary>
    private static bool HasEffectiveKeyboardFocus(UIElement element) =>
        (bool)typeof(UIElement).GetProperty("HasEffectiveKeyboardFocus", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(element)!;

    /// <summary>A settings lookup that is still running until the test finishes it.</summary>
    private sealed class WaitingLookup : IAutoDiscoverService
    {
        private readonly TaskCompletionSource<DiscoveredSettings?> _result = new();

        public int Calls { get; private set; }

        public Task<DiscoveredSettings?> DiscoverAsync(string emailAddress, CancellationToken ct)
        {
            Calls++;
            return _result.Task;
        }

        public void Finish(bool findsMicrosoft)
        {
            var microsoft = new ProviderCatalog().ById(ProviderCatalog.MicrosoftId)!;
            _result.SetResult(findsMicrosoft
                ? new DiscoveredSettings(microsoft.ImapHost, microsoft.ImapPort, microsoft.ImapUseSsl,
                    microsoft.SmtpHost, microsoft.SmtpPort, microsoft.SmtpUseSsl,
                    microsoft.Id, microsoft.DisplayName, DiscoverySource.ExchangeAutodiscover)
                : new DiscoveredSettings("mail.example.edu", 993, true, "smtp.example.edu", 587, false,
                    ProviderId: null, DisplayName: "Example University", DiscoverySource.Ispdb));
        }
    }

    private sealed class Dialog : IDisposable
    {
        private readonly Window _window;

        /// <summary>Add Account's view model.</summary>
        public AddAccountViewModel Vm => (AddAccountViewModel)_window.DataContext;

        public Dialog(IAutoDiscoverService? lookup = null, StubFeatureGate? gate = null)
            : this(AddAccount(lookup, gate ?? new StubFeatureGate()))
        {
        }

        public Dialog(Window window)
        {
            _window = window;
            _window.WindowStyle = WindowStyle.None;
            _window.ShowInTaskbar = false;
            _window.ShowActivated = true;
            _window.Show();
            _window.Activate();
            Settle();
        }

        private static AddAccountDialog AddAccount(IAutoDiscoverService? lookup, StubFeatureGate gate)
        {
            WpfTestHost.EnsureStyles("AccessibleStyles", "ThemedControls");
            return new AddAccountDialog(new AddAccountViewModel(gate, new StubImapMailService(),
                new StubOAuthService(), new ProviderCatalog(), lookup));
        }

        public void SkipUnlessActive() => Assert.SkipUnless(_window.IsActive,
            "Windows would not make the test window active, so keyboard focus cannot be checked here.");

        public Expander Advanced => Named<Expander>("AdvancedExpander");

        public string? FocusedName => (FocusManager.GetFocusedElement(_window) as FrameworkElement)?.Name;

        public T Named<T>(string name) where T : class
        {
            var element = _window.FindName(name) as T;
            Assert.NotNull(element);
            return element!;
        }

        public void FocusTheDisplayName() => Focus("DisplayNameBox");

        public void Focus(string name)
        {
            TabOrderWalker.StartAt(_window, Named<TextBox>(name), name);
            Settle();
        }

        public void PressTab()
        {
            _window.Dispatcher.Invoke(() => ((UIElement)FocusManager.GetFocusedElement(_window))
                .MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)));
            Settle();
        }

        public void PressAltV(bool shared = false)
        {
            var target = TargetOf("V");
            // What AccessKeyManager does with the one control a key belongs to. ProcessKey itself takes
            // no target for a window shown on a test thread (ViewManagerTabOrderTests).
            var args = typeof(AccessKeyEventArgs).GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance,
                null, [typeof(string), typeof(bool), typeof(bool)], null)!.Invoke(["V", shared, true]);
            // On the dispatcher, as a key press is, so a lookup it starts comes back to this thread.
            _window.Dispatcher.Invoke(() => typeof(UIElement)
                .GetMethod("OnAccessKey", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(target, [args]));
            Settle();
        }

        /// <summary>The control a key belongs to, asked as WPF asks: AccessKeyPressed, raised from the label.</summary>
        public UIElement TargetOf(string key)
        {
            _window.UpdateLayout();
            var label = FindLabel(_window, key);
            Assert.NotNull(label);
            var question = new AccessKeyPressedEventArgs(key);
            label!.RaiseEvent(question);
            Assert.NotNull(question.Target);
            return question.Target;
        }

        private static AccessText? FindLabel(DependencyObject node, string key)
        {
            if (node is AccessText { IsVisible: true } text
                && string.Equals(text.AccessKey.ToString(), key, StringComparison.OrdinalIgnoreCase))
                return text;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                if (FindLabel(VisualTreeHelper.GetChild(node, i), key) is { } found)
                    return found;
            return null;
        }

        public void Settle()
        {
            _window.UpdateLayout();
            TabOrderWalker.Drain();
        }

        public void Dispose()
        {
            _window.Close();
            Keyboard.ClearFocus();
            TabOrderWalker.Drain();
        }
    }
}

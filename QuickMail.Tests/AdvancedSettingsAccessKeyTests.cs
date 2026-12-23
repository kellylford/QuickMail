using System;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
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

        // Focus on the header: now the key closes and opens it, and focus stays.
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

    private sealed class Dialog : IDisposable
    {
        private readonly AddAccountDialog _window;

        public AddAccountViewModel Vm { get; }

        public Dialog()
        {
            WpfTestHost.EnsureStyles("AccessibleStyles", "ThemedControls");
            Vm = new AddAccountViewModel(new StubFeatureGate(), new StubImapMailService(), new StubOAuthService(),
                new ProviderCatalog(), null);
            _window = new AddAccountDialog(Vm)
            {
                WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false,
            };
            _window.Show();
            Settle();
        }

        public Expander Advanced => Named<Expander>("AdvancedExpander");

        public string? FocusedName => (FocusManager.GetFocusedElement(_window) as FrameworkElement)?.Name;

        public T Named<T>(string name) where T : class
        {
            var element = _window.FindName(name) as T;
            Assert.NotNull(element);
            return element!;
        }

        public void FocusTheDisplayName()
        {
            TabOrderWalker.StartAt(_window, Named<TextBox>("DisplayNameBox"), "DisplayNameBox");
            Settle();
        }

        public void PressAltV()
        {
            var target = TargetOf("V");
            // What AccessKeyManager does with the one control a key belongs to. ProcessKey itself takes
            // no target for a window shown on a test thread (ViewManagerTabOrderTests).
            var args = typeof(AccessKeyEventArgs).GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance,
                null, [typeof(string), typeof(bool), typeof(bool)], null)!.Invoke(["V", false, true]);
            typeof(UIElement).GetMethod("OnAccessKey", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(target, [args]);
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

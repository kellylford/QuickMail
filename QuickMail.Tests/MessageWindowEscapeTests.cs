// Escape inside a message window's menu closed the whole window: OnPreviewKeyDown tunnels ahead of
// the menu and closed on any Escape. These raise the real PreviewKeyDown route from a menu item and
// from a header field of a window that is constructed but never shown.

using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

public class MessageWindowEscapeTests
{
    [StaFact]
    public void Escape_from_a_menu_item_leaves_the_window_open()
    {
        var win = new MessageWindow(new MessageWindowViewModel(), new StubImapMailService(), new StubLocalStoreService());
        var closed = false;
        win.Closed += (_, _) => closed = true;
        try
        {
            var menu = win.FindName("MainMenuBar") as Menu;
            Assert.NotNull(menu);
            var file = menu.Items.OfType<MenuItem>().First();
            var save = file.Items.OfType<MenuItem>().First();

            Assert.False(PressEscape(file));
            Assert.False(closed);
            Assert.False(PressEscape(save));
            Assert.False(closed);
        }
        finally
        {
            win.Close();   // constructed windows join Application.Current.Windows (#252)
        }
    }

    [StaFact]
    public void Escape_from_a_header_field_still_closes_the_window()
    {
        var win = new MessageWindow(new MessageWindowViewModel(), new StubImapMailService(), new StubLocalStoreService());
        var closed = false;
        win.Closed += (_, _) => closed = true;
        try
        {
            var subject = win.FindName("SubjectField") as TextBox;
            Assert.NotNull(subject);

            Assert.True(PressEscape(subject));
            Assert.True(closed);
        }
        finally
        {
            if (!closed) win.Close();
        }
    }

    [StaFact]
    public void The_toolbar_is_one_tab_stop_and_not_a_focus_scope()
    {
        // Not a focus scope, so leaving the menu bar with Escape goes back to the toolbar button.
        var win = new MessageWindow(new MessageWindowViewModel(), new StubImapMailService(), new StubLocalStoreService());
        try
        {
            var toolbar = win.FindName("MessageToolbar") as ToolBar;
            Assert.NotNull(toolbar);
            Assert.False(FocusManager.GetIsFocusScope(toolbar));
            Assert.Equal(KeyboardNavigationMode.Once, KeyboardNavigation.GetTabNavigation(toolbar));

            var menu = win.FindName("MainMenuBar") as Menu;
            Assert.NotNull(menu);
            Assert.False(menu.IsTabStop);
            Assert.Equal(KeyboardNavigationMode.None, KeyboardNavigation.GetTabNavigation(menu));
        }
        finally
        {
            win.Close();
        }
    }

    [StaFact]
    public void The_toolbar_has_a_short_accessible_name()
    {
        // Unnamed, a screen reader said only "tool bar". The name is a label, without the role.
        var win = new MessageWindow(new MessageWindowViewModel(), new StubImapMailService(), new StubLocalStoreService());
        try
        {
            var toolbar = win.FindName("MessageToolbar") as ToolBar;
            Assert.NotNull(toolbar);
            var peer = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(toolbar);
            Assert.NotNull(peer);
            Assert.Equal("Message", peer.GetName());
            Assert.Equal(System.Windows.Automation.Peers.AutomationControlType.ToolBar, peer.GetAutomationControlType());
        }
        finally
        {
            win.Close();
        }
    }

    /// <summary>Raises Escape's PreviewKeyDown from <paramref name="from"/>; returns whether it was handled.</summary>
    private static bool PressEscape(UIElement from)
    {
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, new StubPresentationSource(), 0, Key.Escape)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent,
        };
        from.RaiseEvent(args);
        return args.Handled;
    }

    private sealed class StubPresentationSource : PresentationSource
    {
        private Visual _root = new System.Windows.Shapes.Rectangle();
        public override Visual RootVisual { get => _root; set => _root = value; }
        public override bool IsDisposed => false;
        protected override CompositionTarget GetCompositionTargetCore() => null!;
    }
}

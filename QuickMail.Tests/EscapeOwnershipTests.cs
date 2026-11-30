// The guard that keeps a window-level Escape (close the message window, close the reading pane)
// from firing while a menu, context menu or combo list is open. Escape inside a message window's
// File menu closed the whole window, because its PreviewKeyDown tunnels ahead of the menu.
//
// Nothing here is shown or activated: the popup case uses an HwndSource created without
// WS_VISIBLE, which is all PresentationSource needs to report a different root.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using QuickMail.Helpers;
using Xunit;

namespace QuickMail.Tests;

public class EscapeOwnershipTests
{
    [StaFact]
    public void A_menu_item_owns_Escape()
    {
        var window = new Border();
        Assert.True(EscapeOwnership.BelongsToOpenUi(new MenuItem(), window));
    }

    [StaFact]
    public void An_item_in_a_combo_list_owns_Escape()
    {
        Assert.True(EscapeOwnership.BelongsToOpenUi(new ComboBoxItem(), new Border()));
    }

    [StaFact]
    public void A_closed_combo_box_and_a_text_box_do_not()
    {
        Assert.False(EscapeOwnership.BelongsToOpenUi(new ComboBox(), new Border()));
        Assert.False(EscapeOwnership.BelongsToOpenUi(new TextBox(), new Border()));
    }

    [StaFact]
    public void Nothing_focused_does_not()
    {
        Assert.False(EscapeOwnership.BelongsToOpenUi(null, new Border()));
    }

    [StaFact]
    public void An_element_under_another_root_owns_Escape_and_one_under_the_window_does_not()
    {
        var windowRoot = new Grid();
        var inWindow = new TextBox();
        windowRoot.Children.Add(inWindow);

        var popupRoot = new Grid();
        var inPopup = new Button();
        popupRoot.Children.Add(inPopup);

        using var windowSource = Invisible(windowRoot);
        using var popupSource = Invisible(popupRoot);

        Assert.False(EscapeOwnership.BelongsToOpenUi(inWindow, windowRoot));
        Assert.True(EscapeOwnership.BelongsToOpenUi(inPopup, windowRoot));
    }

    private static HwndSource Invisible(Visual root)
    {
        const int WsPopup = unchecked((int)0x80000000);
        var source = new HwndSource(new HwndSourceParameters("EscapeOwnershipTests")
        {
            WindowStyle = WsPopup,   // no WS_VISIBLE: never shown, never activated
            Width = 10,
            Height = 10,
        });
        source.RootVisual = root;
        return source;
    }
}

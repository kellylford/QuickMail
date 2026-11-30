using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace QuickMail.Helpers;

/// <summary>
/// Says whether an Escape belongs to something open in front of the window, so a window-level
/// <c>PreviewKeyDown</c> that gives Escape a meaning of its own (closing the window, closing the
/// reading pane) steps aside and lets that thing close instead.
///
/// <para>
/// A preview handler tunnels ahead of every control, so without this check it sees the Escape
/// that should close an open menu before the menu does. In a message window that closed the whole
/// window from inside its File menu. ComposeWindow guards its own Escape the same way, by name.
/// </para>
///
/// <para>
/// Keyboard focus is what tells: an open menu, menu bar in menu mode, context menu or combo box
/// list holds focus on one of its items, and anything in a popup (a toolbar's overflow, a context
/// menu) has a different root visual from the window's own.
/// </para>
/// </summary>
public static class EscapeOwnership
{
    /// <summary>
    /// True when <paramref name="focused"/> is part of a menu, an open combo box list, or a popup
    /// rather than the content of <paramref name="window"/>.
    /// </summary>
    public static bool BelongsToOpenUi(DependencyObject? focused, Visual? window)
    {
        switch (focused)
        {
            case null:
                return false;
            case MenuItem or ComboBoxItem:
                return true;
            case ComboBox { IsDropDownOpen: true }:
                return true;
        }

        // In a popup: its own HwndSource, whose root is not the window.
        var root = PresentationSource.FromDependencyObject(focused)?.RootVisual;
        return root is not null && window is not null && !ReferenceEquals(root, window);
    }
}

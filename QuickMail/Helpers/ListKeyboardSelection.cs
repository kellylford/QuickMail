using System.Reflection;
using System.Windows.Controls;
using System.Windows.Input;

namespace QuickMail.Helpers;

/// <summary>
/// Ctrl+Home and Ctrl+End in the message views (issue #1258).
///
/// <para>
/// WPF reads Ctrl on a navigation key in a list as "move focus, leave the selection": in an
/// Extended-selection <see cref="ListBox"/> Ctrl+Home focused the first row and kept the old
/// selection, so a screen reader read the first row without "selected" and Enter opened the
/// message selected before. In a <see cref="TreeView"/> Ctrl+Home only scrolls. In the message
/// views Ctrl+Home and Ctrl+End go to the first and last message and select it, as Home and End
/// do and as mail programs' message lists do; Ctrl+arrow keys still move focus alone.
/// </para>
/// </summary>
internal static class ListKeyboardSelection
{
    // ListBox.AnchorItem is protected, and the message list is a plain ListView declared in XAML.
    // The anchor is what WPF extends a Shift+End, Shift+Page Down or Shift+click selection from;
    // plain Home updates it, so the same move made here must too, or Shift+End after Ctrl+Home
    // would select from the message selected before.
    private static readonly PropertyInfo? AnchorItemProperty =
        typeof(ListBox).GetProperty("AnchorItem", BindingFlags.Instance | BindingFlags.NonPublic);

    /// <summary>Whether WPF's anchor property was found, for the test that guards the reflection.</summary>
    internal static bool CanSetAnchor => AnchorItemProperty is not null;

    /// <summary>True for Ctrl+Home and Ctrl+End with no other modifier.</summary>
    public static bool IsCtrlHomeOrEnd(Key key, ModifierKeys modifiers) =>
        key is Key.Home or Key.End && modifiers == ModifierKeys.Control;

    /// <summary>
    /// Makes <paramref name="item"/> the one selected item, as a click or an arrow key would.
    /// </summary>
    public static void SelectOnly(ListBox list, object item)
    {
        // Setting SelectedItem selects just that item in one change, but does nothing when it
        // already is the SelectedItem with others selected beside it. Clear those in one change too:
        // removing them one at a time raises a selection event per message, thousands after Ctrl+A.
        if (ReferenceEquals(list.SelectedItem, item) && list.SelectedItems.Count > 1)
            list.UnselectAll();
        if (!ReferenceEquals(list.SelectedItem, item))
            list.SelectedItem = item;
    }

    /// <summary>
    /// Makes <paramref name="item"/> the anchor that Shift+navigation and Shift+click extend from.
    /// Needs the item's row to exist: call it once the row has been realized and focused. When it
    /// has not been, the anchor is left where it was (WPF itself throws in that case).
    /// </summary>
    public static void SetAnchor(ListBox list, object item)
    {
        if (AnchorItemProperty is null) return;
        if (list.ItemContainerGenerator.ContainerFromItem(item) is not ListBoxItem) return;
        AnchorItemProperty.SetValue(list, item);
    }
}

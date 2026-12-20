using System.Windows.Input;

namespace QuickMail.Helpers;

/// <summary>What an arrow key does on an item of the new message window's formatting toolbar.</summary>
internal enum ToolbarArrowAction
{
    /// <summary>The item handles the key itself.</summary>
    LeaveToItem,
    /// <summary>Move to the item before.</summary>
    MoveLeft,
    /// <summary>Move to the item after.</summary>
    MoveRight,
    /// <summary>Take the key and do nothing.</summary>
    Ignore,
}

/// <summary>
/// The formatting toolbar's arrow rule (#1293, #1302), kept apart from the window so it can be
/// tested without one.
/// </summary>
internal static class ComposeToolbarArrow
{
    /// <summary>
    /// One rule for the whole toolbar. Left and Right, bare or with Ctrl, Shift or both, move to the
    /// neighboring item, from a button and from a closed combo box alike; a closed ComboBox would
    /// otherwise take them as a change of value, and the items after it could not be reached. On a
    /// closed combo box only plain Up and Down choose a value (and Alt+Down opens the list); with
    /// Ctrl or Shift they do nothing, so a modified arrow cannot change the choice in passing. An
    /// open list keeps every key, and so does anything with Alt, which is the box's own Alt+Down and
    /// the menu's.
    /// </summary>
    public static ToolbarArrowAction Decide(Key key, ModifierKeys modifiers, bool onComboBox, bool dropDownOpen)
    {
        if (dropDownOpen) return ToolbarArrowAction.LeaveToItem;
        if ((modifiers & ~(ModifierKeys.Control | ModifierKeys.Shift)) != ModifierKeys.None)
            return ToolbarArrowAction.LeaveToItem;
        return key switch
        {
            Key.Left => ToolbarArrowAction.MoveLeft,
            Key.Right => ToolbarArrowAction.MoveRight,
            Key.Up or Key.Down when onComboBox && modifiers != ModifierKeys.None => ToolbarArrowAction.Ignore,
            _ => ToolbarArrowAction.LeaveToItem,
        };
    }
}

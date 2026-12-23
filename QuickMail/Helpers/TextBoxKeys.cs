using System.Windows.Input;

namespace QuickMail.Helpers;

/// <summary>
/// The keys a single-line text box types, edits or moves with. The main window looks for a command before the
/// focused control sees the key, so without this Delete in the search box deleted the selected message, not a
/// character (#1469). Everything else is left for a command: function keys, Escape, Enter, Tab, Up and Down,
/// and Ctrl with any key a text box has no use for.
/// </summary>
internal static class TextBoxKeys
{
    public static bool Uses(Key key, ModifierKeys modifiers) => modifiers switch
    {
        ModifierKeys.None or ModifierKeys.Shift => Types(key) || Moves(key) || key is Key.Delete or Key.Back or Key.Insert,
        ModifierKeys.Control => Moves(key) || key is Key.Delete or Key.Back or Key.Insert   // a word at a time, and Copy
                                or Key.A or Key.C or Key.V or Key.X or Key.Z,
        ModifierKeys.Control | ModifierKeys.Shift => Moves(key),   // selects a word at a time, or to the end
        ModifierKeys.Alt => key is Key.Back,                       // Undo
        _ => false,
    };

    private static bool Moves(Key key) => key is Key.Left or Key.Right or Key.Home or Key.End;

    private static bool Types(Key key) =>
        key is Key.Space
            or (>= Key.A and <= Key.Z)
            or (>= Key.D0 and <= Key.D9)
            or (>= Key.NumPad0 and <= Key.Divide)
            or (>= Key.Oem1 and <= Key.Oem102);   // punctuation, on every layout
}

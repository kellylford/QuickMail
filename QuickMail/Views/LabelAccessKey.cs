using System.Windows.Input;

namespace QuickMail.Views;

/// <summary>
/// The access key a label marks with an underscore, as the key that presses it and as the text a
/// screen reader is told (#1313). A window that handles Alt+letter for a label itself reads the
/// letter from the label's text, so a translation that marks another letter moves the handling
/// with it instead of leaving it on the English letter.
/// </summary>
internal static class LabelAccessKey
{
    /// <summary>
    /// The key for the label's access key: A to Z, or a digit on the main keyboard. Null when the
    /// label has none, or marks a character with no key of its own (an accented letter); WPF's own
    /// access key handling still moves focus to the label's target then.
    /// </summary>
    public static Key? KeyOf(string? label)
    {
        var letter = char.ToUpperInvariant(MenuBarAccess.AccessKey(label));
        if (letter is >= 'A' and <= 'Z') return Key.A + (letter - 'A');
        if (letter is >= '0' and <= '9') return Key.D0 + (letter - '0');
        return null;
    }

    /// <summary>"Alt+U" for "S_ubject:", or null when the label marks no access key.</summary>
    public static string? GestureOf(string? label)
    {
        var letter = MenuBarAccess.AccessKey(label);
        // Key names stay as written, like every other shortcut the app shows (#1313).
        return letter == '\0' ? null : $"Alt+{char.ToUpperInvariant(letter)}";
    }
}

using System.Windows.Input;

namespace QuickMail.Helpers;

/// <summary>
/// Alt shortcuts whose letter is written in Strings (#1313), for windows that match Alt+letter in
/// code rather than through an access key, so a translation can move the letter with the label.
/// </summary>
public static class AltLetters
{
    /// <summary>
    /// The key for an Alt shortcut written as one letter in Strings; <see cref="Key.None"/> for
    /// anything else, which then matches no key press.
    /// </summary>
    public static Key KeyFor(string letter) =>
        letter.Length == 1 && char.IsAsciiLetter(letter[0])
            ? Key.A + (char.ToUpperInvariant(letter[0]) - 'A')
            : Key.None;
}

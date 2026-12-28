using System.Windows.Input;

namespace QuickMail.Helpers;

/// <summary>A snapshot of a window's <see cref="FocusIntent"/>, taken when a focus move is asked for.</summary>
public readonly record struct FocusTicket(int Value);

/// <summary>
/// Counts the user's own moves in one window, so a focus move that waits for something slow (a page loading, the
/// window being activated) can tell whether the user has gone somewhere since it was asked for (#1175, #1555).
/// Focus moves made by code are not counted. Used on the UI thread only.
/// </summary>
public sealed class FocusIntent
{
    private int _value;

    /// <summary>Records a user move. Every ticket taken before it is now stale.</summary>
    public void Bump() => _value++;

    /// <summary>A ticket for a focus move asked for now.</summary>
    public FocusTicket Capture() => new(_value);

    /// <summary>True while no user move has happened since <paramref name="ticket"/> was taken.</summary>
    public bool IsCurrent(FocusTicket ticket) => ticket.Value == _value;

    /// <summary>
    /// Whether a key press counts as the user moving on. Modifier keys pressed alone do not: Ctrl stops speech, Insert
    /// and Caps Lock are screen reader keys, and none of them moves focus. Every other key does, including those that
    /// move within a control, such as the arrows in the message list: the user is then busy there. For a key pressed
    /// with Alt, pass <c>SystemKey</c>, not <see cref="Key.System"/>.
    /// </summary>
    public static bool CountsAsMove(Key key) => key switch
    {
        Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
            or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin
            or Key.Insert or Key.CapsLock or Key.NumLock or Key.Scroll
            or Key.None or Key.ImeProcessed or Key.DeadCharProcessed
            or Key.VolumeMute or Key.VolumeDown or Key.VolumeUp
            or Key.MediaNextTrack or Key.MediaPreviousTrack or Key.MediaStop or Key.MediaPlayPause => false,
        _ => true,
    };

    /// <summary>
    /// Whether a focus move asked for earlier should still happen. Yes while the user has not moved since. Also yes
    /// when they have, but focus is nowhere: someone who presses Down while a message loads, to find out whether
    /// anything is there, has not gone anywhere, and leaving them nowhere is the bug (rule 2).
    /// </summary>
    public static bool StillWanted(bool intentUnchanged, bool windowActive, Pane where) =>
        intentUnchanged || (windowActive && where == Pane.Nowhere);
}

using System.Windows.Input;

namespace QuickMail.Helpers;

/// <summary>A snapshot of a window's <see cref="FocusIntent"/>, taken when a late focus move is queued.</summary>
public readonly record struct FocusTicket(int Value);

/// <summary>
/// Counts the times the user has moved focus in one window, so a focus move that was queued or is
/// waiting on something slow (a page loading, rows being realized, the window being activated) can
/// tell whether the user has gone somewhere since it was asked for. Prototype for #1175 and #1353.
///
/// <para>
/// Every user move bumps it: a key or a mouse press in the window, a key relayed out of a message
/// body, the window being activated or deactivated. Programmatic focus moves do not. A late focus move
/// captures a <see cref="FocusTicket"/> when it is asked for, and does nothing if the count has moved
/// on by the time it runs, unless focus is still nowhere (<see cref="StillWanted"/>). Before this, a message opened in the reading pane pulled focus back into
/// its body once the page loaded, even after the user had pressed Ctrl+0 and Ctrl+3 to go elsewhere.
/// </para>
///
/// <para>Used on the UI thread only.</para>
/// </summary>
public sealed class FocusIntent
{
    private int _value;

    /// <summary>The number of user moves so far.</summary>
    public int Value => _value;

    /// <summary>Records a user move. Every ticket taken before it is now stale.</summary>
    public void Bump() => _value++;

    /// <summary>A ticket for a focus move asked for now.</summary>
    public FocusTicket Capture() => new(_value);

    /// <summary>True while no user move has happened since <paramref name="ticket"/> was taken.</summary>
    public bool IsCurrent(FocusTicket ticket) => ticket.Value == _value;

    /// <summary>
    /// Whether a key press counts as the user moving on. Modifier keys pressed alone do not: Ctrl is
    /// how a screen reader user stops speech, Insert and Caps Lock are screen reader keys, and none of
    /// them moves focus. Every other key does, including ones that move within a control (the arrows
    /// in the message list), since the user is then busy somewhere other than where the late focus
    /// would take them.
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
    /// Whether a late focus move into the message body should still happen. Yes while the user has not
    /// moved since the ticket was taken. Also yes when they have pressed keys but focus is still
    /// nowhere: the window itself, or nothing at all, and not in the body (where WPF also reports
    /// nothing focused, #672). A user who presses Down while a message is still loading, to find out
    /// whether anything is there, has not gone anywhere, and leaving them nowhere is the bug.
    /// </summary>
    /// <param name="intentUnchanged">No user move since the ticket was taken.</param>
    /// <param name="windowActive">The window is the active one.</param>
    /// <param name="focused">WPF's keyboard focus (<see cref="Keyboard.FocusedElement"/>).</param>
    /// <param name="window">The window.</param>
    /// <param name="bodyHasFocus">The message body holds keyboard focus.</param>
    public static bool StillWanted(bool intentUnchanged, bool windowActive, object? focused, object window, bool bodyHasFocus) =>
        intentUnchanged
        || (windowActive && !bodyHasFocus && (focused is null || ReferenceEquals(focused, window)));
}

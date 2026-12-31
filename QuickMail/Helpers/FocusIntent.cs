using System.Windows.Input;

namespace QuickMail.Helpers;

/// <summary>
/// Which input counts as the user moving on, which ends a focus move they were waiting for (#1175, #1555).
/// <see cref="FocusDirector.UserPressedKey"/> decides at that moment, and for good.
/// </summary>
public static class FocusIntent
{
    /// <summary>
    /// Whether a key press counts as the user moving on. Modifier keys pressed alone do not: Ctrl stops speech, Insert
    /// and Caps Lock are screen reader keys, and none of them moves focus. F10 opens the menu bar as Alt alone does, and
    /// is reported as that. Every other key does, including those that
    /// move within a control, such as the arrows in the message list: the user is then busy there. For a key pressed
    /// with Alt, pass <c>SystemKey</c>, not <see cref="Key.System"/>.
    /// </summary>
    public static bool CountsAsMove(Key key) => key switch
    {
        Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
            or Key.LeftAlt or Key.RightAlt or Key.F10 or Key.LWin or Key.RWin
            or Key.Insert or Key.CapsLock or Key.NumLock or Key.Scroll
            or Key.None or Key.ImeProcessed or Key.DeadCharProcessed
            or Key.VolumeMute or Key.VolumeDown or Key.VolumeUp
            or Key.MediaNextTrack or Key.MediaPreviousTrack or Key.MediaStop or Key.MediaPlayPause => false,
        _ => true,
    };
}

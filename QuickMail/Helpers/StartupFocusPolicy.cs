namespace QuickMail.Helpers;

/// <summary>
/// Who gets the foreground when QuickMail starts, or is asked by a later launch to come forward. An email
/// file opened from File Explorer must end up in front with focus in its own window, not behind the
/// window the user opened it from, and not taken back by the main window once its first sync is done.
///
/// Pure decisions, no WPF, so each case is unit-tested; App and MainWindow only act on them.
/// </summary>
public static class StartupFocusPolicy
{
    /// <summary>
    /// The main window holds back its focus and its one-time startup dialogs until the user first
    /// brings it up (see <see cref="QuietStartGate"/>). A quiet start at sign-in (#770) does, and so does
    /// a start to open an email file: that file's window is where the user is, and the main window
    /// moving focus to its message list, or opening a dialog, would pull them out of it.
    /// </summary>
    public static bool DefersStartupFocus(bool quietSignInStart, bool opensEmailFile) =>
        quietSignInStart || opensEmailFile;

    /// <summary>
    /// The main window is shown activated only when nothing else is to have the foreground: not for a
    /// quiet start at sign-in, and not when a file's window is about to open over it.
    /// </summary>
    public static bool ShowsMainWindowActivated(bool quietSignInStart, bool opensEmailFile) =>
        !DefersStartupFocus(quietSignInStart, opensEmailFile);

    /// <summary>
    /// An activation of the main window that came before Loaded counts as the user bringing it up only at
    /// sign-in. At a start to open a file the window was shown without activation, so an activation
    /// anyway came before the file's window opened, and only a later one is the user's.
    /// </summary>
    public static bool EarlyActivationCounts(bool quietSignInStart) => quietSignInStart;

    /// <summary>
    /// A later launch asked the running QuickMail to come forward. The main window comes forward for a
    /// plain launch with no file, as it always has. With files, the windows they open come forward
    /// instead, and the main window stays as it was (minimized, in the notification area, or behind),
    /// as other mail programs leave theirs; unless none of them opened, when it comes forward instead, its
    /// status bar giving the reason.
    /// </summary>
    public static bool RestoresMainWindow(int filesRequested, bool anyWindowOpened) =>
        filesRequested == 0 || !anyWindowOpened;
}

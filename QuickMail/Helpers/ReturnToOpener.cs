using System;
using System.ComponentModel;
using System.Windows;

namespace QuickMail.Helpers;

/// <summary>
/// Hands activation back to QuickMail when the user closes a modeless window they opened from it.
/// <para>
/// A compose window has no Owner (an Owner made JAWS read the main window's title for it, 54d4ae13), so
/// when it closed Windows activated whatever window came next in the z-order. That was QuickMail only
/// until the user had been to another program: after an Alt+Tab trip to Notepad and back, closing a new
/// message brought Notepad forward, and the next key went there (found in 0.8.83 acceptance testing).
/// </para>
/// <para>
/// The window it goes back to is the one the user opened it from. When that has closed or is minimized
/// (an address book or message window closed since, a preview window), it is the main window, unless that
/// is minimized too. A window opened while no QuickMail window was active (an email file opened from File
/// Explorer) hands nothing back, so Windows returns the user to where they came from, as in Outlook.
/// </para>
/// <para>
/// Activation happens in <see cref="Window.Closing"/>, once the close is no longer cancelled, so Windows
/// never activates the other program first and a screen reader never announces it. Only a window that is
/// active as it closes hands activation back: one closed while the user is somewhere else (a send that
/// finishes after they switched away) takes nothing from them. Activating a window puts keyboard focus
/// back where it was in it.
/// </para>
/// </summary>
public static class ReturnToOpener
{
    /// <summary>
    /// Attach after every other <see cref="Window.Closing"/> handler the window adds in its constructor,
    /// so this one sees whether the close was cancelled.
    /// </summary>
    /// <param name="opener">The QuickMail window that was active when this one was opened, or null.</param>
    /// <param name="mainWindow">Where to go when the opener is gone or minimized.</param>
    /// <param name="appClosing">True once the main window is closing for good: windows closed then hand nothing back.</param>
    public static void Attach(Window window, Window? opener, Window? mainWindow, Func<bool>? appClosing = null)
    {
        if (opener is null || ReferenceEquals(opener, window)) return;

        void OnClosing(object? sender, CancelEventArgs e)
        {
            if (e.Cancel || !window.IsActive) return;
            window.Closing -= OnClosing;
            if (appClosing?.Invoke() == true) return;

            var target = Usable(opener, window) ? opener : Usable(mainWindow, window) ? mainWindow : null;
            target?.Activate();
        }

        window.Closing += OnClosing;
    }

    /// <summary>
    /// Open, shown and not minimized. A minimized window is still IsVisible, and Windows itself passes
    /// over it when the active window closes; activating it would send keys to a window no one can see.
    /// </summary>
    private static bool Usable(Window? w, Window closing) =>
        w is not null && !ReferenceEquals(w, closing) && w.IsVisible
        && w.WindowState != WindowState.Minimized && PresentationSource.FromVisual(w) is not null;
}

using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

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

        ParkMessageBodyFocus(window, opener);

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
    /// When the user opens this window from inside a message body, moves focus out of the body first, and
    /// puts it back the way Tab enters it the next time the opener is active again: when this window
    /// closes, or when the user switches back to the opener while it is still open. Left in the body, focus
    /// came back to the WebView2 host but not into the page, so the body read nothing (NVDA "blank", JAWS
    /// only the title) until the user left it (#1175, 0.8.83 acceptance steps 22.3 and 22.4). It is the
    /// same parking <see cref="Views.SafeModal"/> does around a message box (#1123). Focus goes back only
    /// if it is still where it was parked, so a move the user made in the opener meanwhile stands.
    /// </summary>
    private static void ParkMessageBodyFocus(Window window, Window opener)
    {
        if (!opener.IsActive || opener is not Views.IParksMessageBodyFocus parks) return;
        var restore = parks.MoveFocusOutOfMessageBody();
        if (restore is null) return;
        var parkedOn = FocusManager.GetFocusedElement(opener);

        void Done()
        {
            opener.Activated -= OnOpenerActivated;
            opener.Closed -= OnOpenerClosed;
            window.Closed -= OnWindowClosed;
        }

        void TryRestore()
        {
            if (!opener.IsActive || PresentationSource.FromVisual(opener) is null) return;
            Done();
            if (ReferenceEquals(FocusManager.GetFocusedElement(opener), parkedOn)) restore();
        }

        // After activation WPF puts focus back on the parked element; restore once that has happened.
        void OnOpenerActivated(object? s, EventArgs e) =>
            opener.Dispatcher.BeginInvoke(DispatcherPriority.Input, TryRestore);

        // A window that closes while the opener is already active (it never took activation, or the
        // opener was activated first) raises no Activated.
        void OnWindowClosed(object? s, EventArgs e) =>
            opener.Dispatcher.BeginInvoke(DispatcherPriority.Input, TryRestore);

        void OnOpenerClosed(object? s, EventArgs e) => Done();

        opener.Activated += OnOpenerActivated;
        opener.Closed += OnOpenerClosed;
        window.Closed += OnWindowClosed;
    }

    /// <summary>
    /// Open, shown and not minimized. A minimized window is still IsVisible, and Windows itself passes
    /// over it when the active window closes; activating it would send keys to a window no one can see.
    /// </summary>
    private static bool Usable(Window? w, Window closing) =>
        w is not null && !ReferenceEquals(w, closing) && w.IsVisible
        && w.WindowState != WindowState.Minimized && PresentationSource.FromVisual(w) is not null;
}

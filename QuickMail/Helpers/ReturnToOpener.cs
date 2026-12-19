using System.ComponentModel;
using System.Windows;

namespace QuickMail.Helpers;

/// <summary>
/// Hands activation back to the window that opened a modeless window, when the user closes it.
/// <para>
/// A compose window has no Owner, so when it closed Windows activated whatever window came next in
/// the z-order. That was QuickMail only until the user had been to another program: after an Alt+Tab
/// trip to Notepad and back, closing a new message brought Notepad forward, and the next key went
/// there (found in 0.8.83 acceptance testing). Giving the compose window an Owner would fix it but
/// would also keep it above the main window and minimize it with it, which other mail programs don't
/// do.
/// </para>
/// <para>
/// The opener is activated in <see cref="Window.Closing"/>, once the close is no longer cancelled, so
/// that Windows never activates the other program first and a screen reader never announces it. A
/// window closed while the user is somewhere else (a send that finishes after they switched away)
/// takes nothing from them: only a window that is active as it closes hands activation back.
/// Activating the opener puts keyboard focus back where it was in that window.
/// </para>
/// </summary>
public static class ReturnToOpener
{
    /// <summary>
    /// Attach after every other <see cref="Window.Closing"/> handler the window adds in its constructor,
    /// so this one sees whether the close was cancelled.
    /// </summary>
    public static void Attach(Window window, Window? opener)
    {
        if (opener is null || ReferenceEquals(opener, window)) return;

        void OnClosing(object? sender, CancelEventArgs e)
        {
            if (e.Cancel || !window.IsActive) return;
            window.Closing -= OnClosing;
            if (opener.IsVisible && PresentationSource.FromVisual(opener) is not null)
                opener.Activate();
        }

        window.Closing += OnClosing;
    }
}

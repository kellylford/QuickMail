using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using QuickMail.Services;

namespace QuickMail.Helpers;

/// <summary>
/// Opens a window so that a failure is never silent (#1123).
///
/// <para>Window opens that run inside <c>Dispatcher.InvokeAsync</c> (the compose window defers one turn
/// for #181) cannot rely on <c>DispatcherUnhandledException</c>: an exception thrown there is stored in
/// the returned operation's task, nothing observes it, and the user's key press simply does nothing
/// until the finalizer logs it as an UnobservedTask. This catches the failure where it happens, logs
/// it, closes whatever the failed open left behind, and only then reports it.</para>
///
/// <para>Closing matters as much as reporting: a <see cref="Window"/> joins
/// <c>Application.Current.Windows</c> in its base constructor, so a window whose own constructor or
/// <c>Show</c> threw is still listed, and one listed window that is never closed keeps the app from
/// shutting down (#252). The caller may not even hold a reference to it (a throwing derived constructor
/// never returns one), so the windows created during the open are found by comparing the list before
/// and after. Only windows that never got on screen (neither loaded nor visible) are closed. One that
/// did is in front of the user (a window that was shown and then threw, or one the user opened during a
/// nested modal loop), so it stays, and <see cref="Open{TWindow}"/> returns it rather than orphaning it.
/// A window's Loaded handler runs after Show has returned, outside this guard; its failures reach App's
/// DispatcherUnhandledException.</para>
///
/// <para>Call it on the Application's thread, where every QuickMail window lives; that is the only
/// thread that can read <c>Application.Windows</c>.</para>
/// </summary>
public static class WindowOpenGuard
{
    /// <summary>
    /// Builds and shows a window, and returns it. When either step throws, the failure is logged, the
    /// leftovers closed, and <paramref name="reportFailure"/> called with the error and the window if it
    /// got on screen anyway (null when it did not). Returns that window, or null.
    /// </summary>
    /// <param name="beforeClose">
    /// Called on each leftover window just before it is closed, to stop it asking anything on the way
    /// out (a compose window's "Save Draft?" prompt, from a window the user never saw).
    /// </param>
    public static TWindow? Open<TWindow>(
        string what,
        Func<TWindow> build,
        Action<TWindow> show,
        Action<Exception, Window?> reportFailure,
        Action<string, Exception>? log = null,
        Action<Window>? beforeClose = null) where TWindow : Window
    {
        TWindow? window = null;
        var opened = Run(what, () =>
        {
            window = build();
            show(window);
        }, reportFailure, log, beforeClose, () => window);
        return opened || OnScreen(window) ? window : null;
    }

    /// <summary>
    /// Runs a whole open (a method that builds and shows its window itself). Returns false when it threw,
    /// with the failure handled as for <see cref="Open{TWindow}"/>: <paramref name="reportFailure"/> gets
    /// the window the open put on screen before it threw, if there is one, so a window the user can see is
    /// not reported as one that could not open.
    /// </summary>
    public static bool Run(
        string what,
        Action open,
        Action<Exception, Window?> reportFailure,
        Action<string, Exception>? log = null,
        Action<Window>? beforeClose = null) => Run(what, open, reportFailure, log, beforeClose, known: null);

    private static bool Run(
        string what,
        Action open,
        Action<Exception, Window?> reportFailure,
        Action<string, Exception>? log,
        Action<Window>? beforeClose,
        Func<Window?>? known)
    {
        log ??= LogService.Log;
        var before = OpenWindows();
        try
        {
            open();
            return true;
        }
        catch (Exception ex)
        {
            log($"Could not open the {what}", ex);
            var onScreen = CloseLeftovers(before, log, beforeClose);
            // The window the caller built, if it is the one on screen; else whatever the open put there.
            var opened = known?.Invoke() is { } built && OnScreen(built) ? built : onScreen;
            reportFailure(ex, opened);
            return false;
        }
    }

    /// <summary>Loaded or visible: in front of the user, so not a leftover to close.</summary>
    private static bool OnScreen(Window? window) => window is not null && (window.IsLoaded || window.IsVisible);

    /// <summary>
    /// The application's windows, or null when they cannot be read from this thread
    /// (<c>Application.Windows</c> belongs to the thread that created the Application).
    /// </summary>
    private static HashSet<Window>? OpenWindows()
    {
        var app = Application.Current;
        if (app is null || !app.Dispatcher.CheckAccess()) return null;
        return app.Windows.OfType<Window>().ToHashSet();
    }

    /// <summary>Closes the new windows that never got on screen; returns a new one that did, if any.</summary>
    private static Window? CloseLeftovers(HashSet<Window>? before, Action<string, Exception> log, Action<Window>? beforeClose)
    {
        if (before is null || OpenWindows() is not { } now) return null;
        var created = now.Where(w => !before.Contains(w)).ToList();
        foreach (var window in created.Where(w => !OnScreen(w)))
        {
            try
            {
                beforeClose?.Invoke(window);
                window.Close();
            }
            catch (Exception ex) { log("Could not close a window left by a failed open", ex); }
        }
        return created.FirstOrDefault(OnScreen);
    }
}

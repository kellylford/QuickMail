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
/// and after. Only windows that never loaded are closed: one the user opened and is using (a nested
/// modal loop lets that happen) has loaded, and is left alone.</para>
///
/// <para>Call it on the Application's thread, where every QuickMail window lives; that is the only
/// thread that can read <c>Application.Windows</c>.</para>
/// </summary>
public static class WindowOpenGuard
{
    /// <summary>
    /// Builds and shows a window. Returns it, or null when either step threw, in which case the failure
    /// has been logged, the half-built window closed, and <paramref name="reportFailure"/> called.
    /// </summary>
    /// <param name="beforeClose">
    /// Called on each leftover window just before it is closed, to stop it asking anything on the way
    /// out (a compose window's "Save Draft?" prompt, from a window the user never saw).
    /// </param>
    public static TWindow? Open<TWindow>(
        string what,
        Func<TWindow> build,
        Action<TWindow> show,
        Action<Exception> reportFailure,
        Action<string, Exception>? log = null,
        Action<Window>? beforeClose = null) where TWindow : Window
    {
        TWindow? window = null;
        var opened = Run(what, () =>
        {
            window = build();
            show(window);
        }, reportFailure, log, beforeClose);
        return opened ? window : null;
    }

    /// <summary>
    /// Runs a whole open (a method that builds and shows its window itself). Returns false when it threw,
    /// with the failure handled as for <see cref="Open{TWindow}"/>.
    /// </summary>
    public static bool Run(
        string what,
        Action open,
        Action<Exception> reportFailure,
        Action<string, Exception>? log = null,
        Action<Window>? beforeClose = null)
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
            CloseLeftovers(before, log, beforeClose);
            reportFailure(ex);
            return false;
        }
    }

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

    private static void CloseLeftovers(HashSet<Window>? before, Action<string, Exception> log, Action<Window>? beforeClose)
    {
        if (before is null || OpenWindows() is not { } now) return;
        foreach (var window in now.Where(w => !before.Contains(w) && !w.IsLoaded))
        {
            try
            {
                beforeClose?.Invoke(window);
                window.Close();
            }
            catch (Exception ex) { log("Could not close a window left by a failed open", ex); }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using QuickMail.Services;

namespace QuickMail.Views;

/// <summary>
/// A window with a WebView2 message body that can move keyboard focus out of the body before a modal
/// opens, and put it back after. <see cref="SafeModal"/> asks the active window to.
/// </summary>
internal interface IParksMessageBodyFocus
{
    /// <summary>Moves focus out of the message body if it is there; returns how to put it back, or null.</summary>
    Action? MoveFocusOutOfMessageBody();
}

/// <summary>
/// Tells the user that something they asked for failed (#1123): a window that could not open, or a
/// command that threw. A standard error message box, owned by the window the user is in and shown
/// through <see cref="SafeModal"/>. The caller logs the failure first.
/// </summary>
internal static class FailureReport
{
    public const string CommandFailed = "QuickMail couldn't finish that command.";

    public static string WindowFailed(string what) => $"QuickMail couldn't open the {what}.";

    public static string WindowOpenedWithError(string what) =>
        $"The {what} opened, but something went wrong while it was opening.";

    /// <summary>Shows the report. In a ui-probe run, which is unattended, exits with code 3 instead.</summary>
    public static void Show(string headline, Exception ex, Window? owner)
    {
        // A box would park the probe until the orchestrator's kill timeout. The failure is logged already;
        // exit distinctly, as App's dispatcher handler does.
        if ((Application.Current as App)?.UiProbe != null)
        {
            Application.Current.Shutdown(3);
            return;
        }
        ShowCore(headline, ex, owner,
            (o, text) => SafeModal.MessageBox(o, text, "QuickMail", MessageBoxButton.OK, MessageBoxImage.Error));
    }

    /// <summary>
    /// Runs a command, and logs and reports a SYNCHRONOUS failure instead of letting it escape: run on a
    /// later dispatcher turn with InvokeAsync, it would otherwise be kept where nothing sees it. A command
    /// that starts async work (Save, Print) reports that work's failures its own way: an async void
    /// handler or an AsyncRelayCommand rethrows on the dispatcher, where App's DispatcherUnhandledException
    /// shows its box, also through <see cref="SafeModal"/>.
    /// </summary>
    public static void RunCommand(Action command, Window? owner)
    {
        try
        {
            command();
        }
        catch (Exception ex)
        {
            LogService.Log("Command failed", ex);
            Show(CommandFailed, ex, owner);
        }
    }

    /// <summary>The report's text: the headline, the innermost error, and where the log is when logging is on.</summary>
    internal static string Text(string headline, Exception ex)
    {
        var cause = ex.GetBaseException();
        var text = headline + Environment.NewLine + Environment.NewLine + $"{cause.GetType().Name}: {cause.Message}";
        if (LogService.Enabled || LogService.DebugMode)
            text += Environment.NewLine + Environment.NewLine +
                    "The details are in this file:" + Environment.NewLine + LogService.LogFilePath;
        return text;
    }

    /// <summary>Shows the box through <paramref name="showBox"/>; a box that fails is logged, never thrown.</summary>
    internal static void ShowCore(string headline, Exception ex, Window? owner, Action<Window?, string> showBox)
    {
        try
        {
            showBox(owner, Text(headline, ex));
        }
        catch (Exception boxFailure)
        {
            LogService.Log("Could not show a failure report", boxFailure);
        }
    }

    /// <summary>
    /// The window to own the report: <paramref name="preferred"/> if it is visible, else the visible window
    /// that is active (a reply can come from a message window), else <paramref name="fallback"/> if
    /// visible, else none. Never <paramref name="exclude"/>, the window whose open just went wrong.
    /// </summary>
    internal static Window? ChooseOwner(Window? preferred, IEnumerable<Window> windows, Window? fallback,
        Func<Window, bool> isVisible, Func<Window, bool> isActive, Window? exclude = null)
    {
        bool Usable(Window? w) => w is not null && !ReferenceEquals(w, exclude) && isVisible(w);
        if (Usable(preferred)) return preferred;
        return windows.FirstOrDefault(w => isActive(w) && Usable(w))
               ?? (Usable(fallback) ? fallback : null);
    }

    /// <summary>
    /// <see cref="ChooseOwner(Window?, IEnumerable{Window}, Window?, Func{Window, bool}, Func{Window, bool}, Window?)"/>
    /// over the application's windows.
    /// </summary>
    public static Window? ChooseOwner(Window? preferred, Window? fallback, Window? exclude = null) =>
        ChooseOwner(preferred, ApplicationWindows(), fallback, w => w.IsVisible, w => w.IsActive, exclude);

    // Looked up only if they are needed: the Application lets only its own thread see them, and the tests run a
    // window on another one.
    private static IEnumerable<Window> ApplicationWindows()
    {
        foreach (var window in Application.Current?.Windows.OfType<Window>() ?? []) yield return window;
    }
}

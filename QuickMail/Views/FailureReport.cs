using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using QuickMail.Services;

namespace QuickMail.Views;

/// <summary>
/// A window with a WebView2 message body that can move keyboard focus out of the body before a modal
/// dialog opens, and put it back after (see <see cref="MessageSaveUi"/>). A modal loop opened over a
/// focused WebView2 with a screen reader running froze GrabAddresses and crashed the palette (#676).
/// </summary>
internal interface IParksMessageBodyFocus
{
    /// <summary>Moves focus out of the message body if it is there; returns how to put it back, or null.</summary>
    Action? MoveFocusOutOfMessageBody();
}

/// <summary>
/// Tells the user that something they asked for failed (#1123): a window that could not open, or a
/// command relayed out of a message body that threw. A standard error message box, owned by the window
/// the user is in, with focus moved out of that window's message body for as long as the box is up.
/// The caller logs the failure first.
/// </summary>
internal static class FailureReport
{
    public const string CommandFailed = "QuickMail couldn't finish that command.";

    public static string WindowFailed(string what) => $"QuickMail couldn't open the {what}.";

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
        ShowCore(headline, ex, owner, ShowMessageBox);
    }

    /// <summary>
    /// Runs a command, and logs and reports a failure instead of letting it escape. For commands run on a
    /// later dispatcher turn, whose exceptions would otherwise go to App's generic error box with focus
    /// still in a message body, or with InvokeAsync be kept where nothing sees them.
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

    /// <summary>
    /// Shows the box through <paramref name="showBox"/> with the owner's message-body focus parked, and
    /// restores it afterwards, even if the box itself fails. Separate from <see cref="Show"/> so tests can
    /// check the order without putting up a real message box.
    /// </summary>
    internal static void ShowCore(string headline, Exception ex, Window? owner, Action<Window?, string> showBox)
    {
        var text = Text(headline, ex);
        var restore = (owner as IParksMessageBodyFocus)?.MoveFocusOutOfMessageBody();
        try
        {
            showBox(owner, text);
        }
        catch (Exception boxFailure)
        {
            LogService.Log("Could not show a failure report", boxFailure);
        }
        finally
        {
            restore?.Invoke();
        }
    }

    /// <summary>
    /// The window to own the report: <paramref name="preferred"/> if it is visible, else the visible window
    /// that is active (a reply can come from a message window), else <paramref name="fallback"/> if
    /// visible, else none.
    /// </summary>
    internal static Window? ChooseOwner(Window? preferred, IEnumerable<Window> windows, Window? fallback,
        Func<Window, bool> isVisible, Func<Window, bool> isActive)
    {
        if (preferred is not null && isVisible(preferred)) return preferred;
        return windows.FirstOrDefault(w => isActive(w) && isVisible(w))
               ?? (fallback is not null && isVisible(fallback) ? fallback : null);
    }

    /// <summary><see cref="ChooseOwner(Window?, IEnumerable{Window}, Window?, Func{Window, bool}, Func{Window, bool})"/> over the application's windows.</summary>
    public static Window? ChooseOwner(Window? preferred, Window? fallback) =>
        ChooseOwner(preferred, Application.Current?.Windows.OfType<Window>() ?? [], fallback,
            w => w.IsVisible, w => w.IsActive);

    private static void ShowMessageBox(Window? owner, string text)
    {
        if (owner is not null)
            MessageBox.Show(owner, text, "QuickMail", MessageBoxButton.OK, MessageBoxImage.Error);
        else
            MessageBox.Show(text, "QuickMail", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}

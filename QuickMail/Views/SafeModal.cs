using System;
using System.Linq;
using System.Windows;
using QuickMail.Services;

namespace QuickMail.Views;

/// <summary>
/// The one way QuickMail shows anything modal from a window that may host a WebView2 message body
/// (#1123): a message box, a <c>ShowDialog</c>, a file or print dialog.
///
/// <para>A modal loop opened while a WebView2 body has keyboard focus, with a screen reader running, is
/// what froze GrabAddresses and crashed the command palette (#676; CLAUDE.md, "Prefer modeless"). That
/// was fixed site by site: two dialogs made modeless, Save and Print parking focus first (#728), the
/// failure report doing the same. This replaces the site-by-site fixes. Before a dialog opens, the
/// active window, if it hosts a message body (<see cref="IParksMessageBodyFocus"/>), moves focus out of
/// it; once the dialog has closed, focus goes back into the body the way Tab enters it. A window that is
/// not active is left alone: its body does not have focus, whatever WPF's focus tracking says inside it.</para>
///
/// <para>Measured in the VM with NVDA 2026.2 (#1123 review; evidence in the PR): after the palette or Save
/// As from line 6 of a long message, NVDA came back to "document", read line 6 again, and Down read line 7.
/// The reader stays where they were. The intermediate stop on the Date field was not spoken. Giving focus
/// back any other way (WPF focus on the host, or Win32 focus on the browser's window) left NVDA on the
/// closed window, reading "blank". Not checked with JAWS.</para>
///
/// <para>This is for the modal boxes that remain. A dialog with editable text opened over a message is
/// still made modeless, as CLAUDE.md says. <c>ModalSiteTests</c> fails on any <c>MessageBox.Show</c> or
/// <c>ShowDialog</c> in QuickMail/Views or App.xaml.cs that does not come through here, unless its file is
/// on that test's allowlist with a reason.</para>
/// </summary>
internal static class SafeModal
{
    /// <summary>Runs <paramref name="show"/> (anything that opens a modal loop) with message-body focus parked.</summary>
    public static T Run<T>(Func<T> show)
    {
        var active = ActiveWindow();
        return RunParked(active, active?.IsActive == true, show, () => active?.IsActive == true);
    }

    /// <summary>
    /// <see cref="Run{T}"/> with the active window and its state given, so tests can check the order
    /// without a real active window or a real modal. Focus is put back only if
    /// <paramref name="stillActive"/> says the parked window is active again once the modal has closed:
    /// putting it back into a window the user has left would pull them back there.
    /// </summary>
    internal static T RunParked<T>(Window? active, bool isActive, Func<T> show, Func<bool>? stillActive = null)
    {
        // Parking is a courtesy around the modal, never a reason for it not to show: App's last-chance
        // error box comes through here, from a window that may be in any state.
        Action? restore = null;
        try
        {
            restore = isActive ? (active as IParksMessageBodyFocus)?.MoveFocusOutOfMessageBody() : null;
        }
        catch (Exception ex)
        {
            LogService.Log("Could not move focus out of the message body before a dialog", ex);
        }
        try
        {
            return show();
        }
        finally
        {
            try
            {
                if (restore is not null && (stillActive?.Invoke() ?? true)) restore();
            }
            catch (Exception ex) { LogService.Log("Could not return focus to the message body after a dialog", ex); }
        }
    }

    /// <summary>
    /// The owner for a box asked for on behalf of <paramref name="fallback"/>: the active window if there is
    /// a visible one (a message window whose action the main window carries out), else the fallback. The
    /// box then hands focus back, on closing, to the window the user was in.
    /// </summary>
    public static Window OwnerFor(Window fallback) =>
        ActiveWindow() is { IsVisible: true } active ? active : fallback;

    /// <summary><see cref="Window.ShowDialog"/>, with message-body focus parked.</summary>
    public static bool? ShowDialog(Window dialog) => Run(dialog.ShowDialog);

    /// <summary>A file or folder dialog, owned by <paramref name="owner"/>, with message-body focus parked.</summary>
    public static bool? ShowDialog(Microsoft.Win32.CommonDialog dialog, Window owner) =>
        Run(() => dialog.ShowDialog(owner));

    /// <summary>A file or folder dialog with no owner, with message-body focus parked.</summary>
    public static bool? ShowDialog(Microsoft.Win32.CommonDialog dialog) => Run(dialog.ShowDialog);

    /// <summary><see cref="System.Windows.MessageBox.Show(Window, string, string, MessageBoxButton, MessageBoxImage, MessageBoxResult, MessageBoxOptions)"/>, with message-body focus parked. A null owner shows it unowned.</summary>
    public static MessageBoxResult MessageBox(
        Window? owner,
        string text,
        string caption = "",
        MessageBoxButton button = MessageBoxButton.OK,
        MessageBoxImage icon = MessageBoxImage.None,
        MessageBoxResult defaultResult = MessageBoxResult.None,
        MessageBoxOptions options = MessageBoxOptions.None) =>
        Run(() => owner is null
            ? System.Windows.MessageBox.Show(text, caption, button, icon, defaultResult, options)
            : System.Windows.MessageBox.Show(owner, text, caption, button, icon, defaultResult, options));

    /// <summary>An unowned message box, with message-body focus parked.</summary>
    public static MessageBoxResult MessageBox(
        string text,
        string caption = "",
        MessageBoxButton button = MessageBoxButton.OK,
        MessageBoxImage icon = MessageBoxImage.None,
        MessageBoxResult defaultResult = MessageBoxResult.None,
        MessageBoxOptions options = MessageBoxOptions.None) =>
        MessageBox(null, text, caption, button, icon, defaultResult, options);

    /// <summary>The application's active window, if it can be read from this thread.</summary>
    public static Window? ActiveWindow()
    {
        var app = Application.Current;
        if (app is null || !app.Dispatcher.CheckAccess()) return null;
        return app.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive);
    }
}

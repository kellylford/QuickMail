namespace QuickMail.Helpers;

/// <summary>
/// Whether a message window that is active again gives focus back to its message (#1237). WPF does put focus back into a
/// WebView2: it remembers the child window that had it, and the browser keeps its own focused element.
/// <c>MessageBodyWebView.ReturnFocus</c> then has the page report it, since a page focused on its body is otherwise silent
/// (#1408). The main window asks its <see cref="FocusDirector"/> instead.
/// </summary>
public static class ActivationFocusPolicy
{
    /// <summary>
    /// Not when focus is on another control, which something did on purpose (a click that activated the window). WPF
    /// reports nothing focused while the page has focus, and the window itself when its own restore did not happen.
    /// </summary>
    public static bool BodyTakesFocus(object? wpfFocused, object window, object body) =>
        wpfFocused is null || ReferenceEquals(wpfFocused, window) || ReferenceEquals(wpfFocused, body);
}

namespace QuickMail.Helpers;

/// <summary>
/// How the main window keeps its "the message body has focus" flag, which the context-menu policy
/// (<see cref="ContextMenuFocusPolicy"/>), the F6 ring and the return of focus on activation read.
/// WPF reports nothing focused while the reading pane's WebView2 holds Win32 focus, the same as before
/// anything is focused at startup, so the window tracks the body instead of asking WPF (#672).
///
/// <para>
/// Three sources set it. WPF's GotKeyboardFocus names the body when something calls Focus() on it (Enter
/// on a message, F6, Tab from the Date field). But keyboard navigation can also hand focus to a hosted window
/// with <c>IKeyboardInputSink.TabInto</c> alone, as Tab does while a message is on its way, and never give the host
/// WPF keyboard focus, so that source alone missed it, and Shift+F10 on a link reached that way moved
/// focus to the message list (#1244). The WebView2 raises GotFocus on itself whenever its browser takes
/// focus, by any route; that is the second source. A click in the page from another pane raises it too
/// early to be believed, so the window also looks once WPF has lost focus to nothing (#1469). Only WPF
/// focus landing somewhere else clears it.
/// </para>
/// </summary>
public static class MessageBodyFocusFlag
{
    /// <summary>The flag once WPF keyboard focus has landed on <paramref name="newFocus"/>.</summary>
    public static bool AfterWpfFocus(object? newFocus, object body) => ReferenceEquals(newFocus, body);

    /// <summary>
    /// The flag once the WebView2 reports that its browser took focus. Set while WPF reports nothing
    /// focused (focus is in the browser's own window) or the host itself; left as it was when WPF focus
    /// is on another element, since the report is delivered after the fact and focus may already have
    /// moved on (Shift+Tab out to the Date field, say). A flag left standing there would make Shift+F10
    /// on that field leave focus "in the message body" and open no menu.
    /// </summary>
    public static bool AfterBrowserFocus(bool current, object? wpfFocused, object body) =>
        wpfFocused is null || ReferenceEquals(wpfFocused, body) || current;
}

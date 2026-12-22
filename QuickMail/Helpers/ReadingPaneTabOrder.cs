namespace QuickMail.Helpers;

/// <summary>
/// Where Shift+Tab from the main window's account list goes. WPF's own reverse wrap stops at the account
/// list (#106), so the window does it by hand, and it must be the exact reverse of Tab wrapping from the
/// last stop to the account list.
///
/// <para>
/// The last stop is WPF's to say, not a list of cases: the window asks WPF for its last Tab stop
/// (<see cref="TabStop.LastInWindow"/>), which is by definition where Tab wraps from, whatever pane,
/// view or bar is showing. That replaced a case per situation (the message panel in #106, the reading
/// pane in #1245, then the calendar), each of which went wrong when something new came after it: the
/// calendar's buttons, an open search bar, the tab strip.
/// </para>
///
/// <para>
/// Hand-routed only where WPF cannot go: when the message body is the last stop. With a message open,
/// Tab goes message list, Subject, From, To, Cc, Date, attachments, message body, and then the stops of
/// the list area that follow the body in the window: the contact-mail bar, the search results bar, the
/// search bar and the calendar, whichever are showing. Only when none is showing (or the list area is
/// hidden, a message in a tab) does Tab go from the body to the account list. The body's host is then
/// WPF's last stop, and focusing it does not enter the page at its last link the way reverse Tab should
/// (#1245). Without a body yet, the last header field stands in.
/// </para>
/// </summary>
public static class ReadingPaneTabOrder
{
    public enum TabStop
    {
        /// <summary>WPF's last Tab stop in the window: the one Tab wraps to the account list from.</summary>
        LastInWindow,
        /// <summary>The message body, on the last element Tab reaches in the page.</summary>
        MessageBodyEnd,
        /// <summary>The last header field (attachments if any, else Date): a message open with no body yet.</summary>
        LastHeaderField,
    }

    /// <param name="isMessageOpen">A message is open in the reading pane (or a tab).</param>
    /// <param name="bodyReady">The reading pane's WebView2 is ready to take focus.</param>
    /// <param name="stopsAfterBody">Something with Tab stops that come after the body is showing: the
    /// contact-mail bar, the search results bar, the search bar or the calendar.</param>
    public static TabStop BeforeAccountList(bool isMessageOpen, bool bodyReady, bool stopsAfterBody) =>
        !isMessageOpen || stopsAfterBody ? TabStop.LastInWindow
        : bodyReady                      ? TabStop.MessageBodyEnd
        :                                  TabStop.LastHeaderField;
}

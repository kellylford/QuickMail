namespace QuickMail.Helpers;

/// <summary>
/// Shift+Tab from the main window's account list (#1245). With a message open, Tab goes message list,
/// Subject, From, To, Cc, Date, attachments, message body, account list, folder tree, message list; so
/// Shift+Tab from the account list goes back into the message body, at its last link, and the body's
/// own Shift+Tab carries on back through the links and out to the header fields. It used to go straight
/// to the message list, and the reading pane could not be reached backwards. WPF's own reverse wrap
/// stops at the account list (#106), which is why this is decided by hand.
///
/// <para>
/// In the calendar, Tab goes event list (or Month grid), details, the view radio group, the period
/// buttons, Go To Date, the search box when it shows, New, Edit, Delete, then the account list. The
/// calendar's buttons come after everything else in the pane in document order, so Delete is the stop
/// before the accounts whether or not a message is open behind the calendar. Shift+Tab from the
/// account list used to go to the event list, whose Shift+Tab skipped the folder tree for the account
/// list: a trap that never reached the tree, the buttons or the details.
/// </para>
/// </summary>
public static class ReadingPaneTabOrder
{
    public enum TabStop
    {
        /// <summary>The active message panel: the list or a tree.</summary>
        MessagePanel,
        /// <summary>The message body, on the last element Tab reaches in the page.</summary>
        MessageBodyEnd,
        /// <summary>The last header field (attachments if any, else Date): a message open with no body yet.</summary>
        LastHeaderField,
        /// <summary>The calendar's last button, Delete.</summary>
        CalendarEnd,
    }

    /// <param name="isMessageOpen">A message is open in the reading pane (or a tab).</param>
    /// <param name="bodyReady">The reading pane's WebView2 is ready to take focus.</param>
    /// <param name="isCalendarView">The calendar is showing in place of the message list.</param>
    public static TabStop BeforeAccountList(bool isMessageOpen, bool bodyReady, bool isCalendarView = false) =>
        isCalendarView ? TabStop.CalendarEnd
        : !isMessageOpen ? TabStop.MessagePanel
        : bodyReady    ? TabStop.MessageBodyEnd
        :                TabStop.LastHeaderField;
}

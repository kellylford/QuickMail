namespace QuickMail.Helpers;

/// <summary>
/// Shift+Tab from the main window's account list (#1245). With a message open, Tab goes message list,
/// Subject, From, To, Cc, Date, attachments, message body, account list, folder tree, message list; so
/// Shift+Tab from the account list goes back into the message body, at its last link, and the body's
/// own Shift+Tab carries on back through the links and out to the header fields. It used to go straight
/// to the message list, and the reading pane could not be reached backwards. WPF's own reverse wrap
/// stops at the account list (#106), which is why this is decided by hand.
/// </summary>
public static class ReadingPaneTabOrder
{
    public enum TabStop
    {
        /// <summary>The active message panel: the list, a tree, or the calendar.</summary>
        MessagePanel,
        /// <summary>The message body, on the last element Tab reaches in the page.</summary>
        MessageBodyEnd,
        /// <summary>The last header field (attachments if any, else Date): a message open with no body yet.</summary>
        LastHeaderField,
    }

    /// <param name="isMessageOpen">A message is open in the reading pane (or a tab).</param>
    /// <param name="bodyReady">The reading pane's WebView2 is ready to take focus.</param>
    public static TabStop BeforeAccountList(bool isMessageOpen, bool bodyReady) =>
        !isMessageOpen ? TabStop.MessagePanel
        : bodyReady    ? TabStop.MessageBodyEnd
        :                TabStop.LastHeaderField;
}

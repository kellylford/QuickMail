namespace QuickMail.Helpers;

/// <summary>
/// Where focus goes when the main window is activated again: after Alt+Tab back, after a window it
/// opened closes (a new message from a link, a reply, a dialog), after the browser a web link opened,
/// or after a screen reader's own window. Kept pure so the decision can be unit-tested; the window
/// reads the state and acts on the answer.
///
/// <para>
/// WPF's own restore fails for virtualised list rows (the row may have been recycled while the window
/// was away), so focus that was in the message list is put back on its selection explicitly. Focus that
/// was in the message body used to be sent to the list as well (#1237), on the belief that WPF cannot
/// put focus back into a WebView2. It does: it remembers the child window that had focus and gives it
/// focus again, and the browser keeps its own focused element, so the reader was back on the link a
/// moment before the list took focus from it. Screen readers heard both, and which one they kept varied
/// from run to run. Now focus that was in the body stays there.
/// </para>
/// </summary>
public static class ActivationFocusPolicy
{
    /// <summary>The pane numbers <c>MainWindow.GetFocusedPaneIndex</c> uses for the two panes this decides.</summary>
    public const int MessagePanelPane = 3;
    public const int MessageBodyPane = 4;

    public enum Target
    {
        /// <summary>Leave focus where WPF restores it: every pane whose controls it restores on its own.</summary>
        LeaveAlone,
        /// <summary>Put focus on the active message panel's selection (the list, a tree, the calendar).</summary>
        MessagePanel,
        /// <summary>Keep focus in the message body, on the element the page had focused.</summary>
        MessageBody,
    }

    /// <param name="paneBeforeDeactivation">The pane that had focus when the window was deactivated, or -1.</param>
    /// <param name="isMessageOpen">A message is open in the reading pane now.</param>
    /// <param name="sameMessage">
    /// It is the message that was open when the window was deactivated. If that one has gone (deleted or
    /// moved from a message window, say), the body on show is not where the user was, and the list is.
    /// </param>
    public static Target Decide(int paneBeforeDeactivation, bool isMessageOpen, bool sameMessage) =>
        paneBeforeDeactivation switch
        {
            MessagePanelPane => Target.MessagePanel,
            MessageBodyPane  => isMessageOpen && sameMessage ? Target.MessageBody : Target.MessagePanel,
            _                => Target.LeaveAlone,
        };

    /// <summary>
    /// For <see cref="Target.MessageBody"/>, once the window is active: whether the body still has to be
    /// given focus. Not when WPF has already put it back (<paramref name="win32FocusInBody"/>) or WPF
    /// focus is on the body's host, and not when focus is on another control, which something did on
    /// purpose (a click on a list row that activated the window). Only when focus is nowhere, or on the
    /// window itself, which is where WPF leaves it when its restore did not happen.
    /// </summary>
    public static bool BodyNeedsFocus(object? wpfFocused, bool win32FocusInBody, object window, object body)
    {
        if (ReferenceEquals(wpfFocused, body)) return false;
        if (wpfFocused is null) return !win32FocusInBody;
        return ReferenceEquals(wpfFocused, window);
    }
}

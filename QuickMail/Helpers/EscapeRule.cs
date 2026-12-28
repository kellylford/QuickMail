namespace QuickMail.Helpers;

/// <summary>What Escape does in the main window; see <see cref="EscapeRule"/>.</summary>
public enum EscapeAction
{
    /// <summary>Not for the open message or the search: the key goes on to whatever else uses it.</summary>
    NotOurs,
    CloseMessage,
    /// <summary>The message fills a tab: show the message list, and leave the tab in the strip.</summary>
    ShowListKeepTab,
    ClearSearch,
}

/// <summary>
/// Escape goes back one step from where the user is (#1555, rule 7). It leaves the message only from the message, its
/// header fields or its attachments. From the list, folder tree, account list, toolbar and status bar the message
/// stays open.
///
/// <para>An open menu, a link's menu and the calendar take their own Escape before this is asked.</para>
/// </summary>
public static class EscapeRule
{
    /// <param name="where">The pane with focus.</param>
    /// <param name="messageOpen">A message is on show. False once it has closed, so a second Escape does nothing.</param>
    /// <param name="fillsTab">Tab mode, and a message's tab is the active one, its message on show or still loading.</param>
    public static EscapeAction Decide(Pane where, bool messageOpen, bool fillsTab) => where switch
    {
        Pane.Search => EscapeAction.ClearSearch,
        Pane.Header or Pane.Body when messageOpen =>
            fillsTab ? EscapeAction.ShowListKeepTab : EscapeAction.CloseMessage,
        // The tab's message is still loading. The list shows until it has, so focus is on a row, or nowhere if the message
        // before it had focus. Going to the list's tab drops the load.
        Pane.List when fillsTab && !messageOpen => EscapeAction.ShowListKeepTab,
        // Or it has loaded and its page has not: it covers the row that had focus, and has not been given focus yet.
        Pane.Nowhere when fillsTab => EscapeAction.ShowListKeepTab,
        _ => EscapeAction.NotOurs,
    };
}

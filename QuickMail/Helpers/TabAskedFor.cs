using QuickMail.Models;

namespace QuickMail.Helpers;

/// <summary>
/// The message of the tab the user has changed to. That is the last thing they asked for, so it is what a message command
/// acts on, whatever row focus is still on while the message loads or after it has failed to, until they move to a row or
/// to another pane, or open the context menu of a row or a group, which is about that one (#1555). Once it has failed to
/// load, focus that comes back to the row they were on ends it too: the row is read again, and is the last thing they heard.
/// </summary>
/// <param name="message">The tab's message.</param>
/// <param name="from">The pane they changed tab from. Nowhere when the page they were in closed with the change.</param>
internal sealed class TabAskedFor(MailMessageSummary message, Pane from)
{
    private bool _hasPressedOrClicked;
    private bool _isLoadOver;

    /// <summary>The message could not be shown, so nothing will take focus from where it is.</summary>
    public bool HasFailed { get; private set; }

    public MailMessageSummary Message { get; } = message;

    /// <summary>The user has pressed a key that can move focus, or clicked.</summary>
    public void UserActed() => _hasPressedOrClicked = true;

    /// <summary>Nothing is on its way any more, so focus that lands in another pane has gone there to stay.</summary>
    public void LoadIsOver(bool failed)
    {
        _isLoadOver = true;
        HasFailed = failed;
    }

    /// <summary>
    /// Whether a change of focus is the user moving to a row or another pane. Windows and WPF move focus as well: back to
    /// a row when a menu or the tab list closes, and onto one when the list is filled again.
    /// </summary>
    /// <param name="left">Where focus was. Nowhere for a menu, the window itself and nothing at all.</param>
    /// <param name="landed">Where it is.</param>
    /// <param name="isRowToRow">Both are rows, and the one it left is still there.</param>
    /// <param name="isListToRow">It was on the list itself.</param>
    /// <param name="isSentThere">The director put it there, and not for the user, as when the list has changed.</param>
    public bool EndsWith(Pane left, Pane landed, bool isRowToRow, bool isListToRow, bool isSentThere)
    {
        // The tab they chose is in the strip, and the bars are only passed through.
        if (landed is Pane.Nowhere or Pane.TabStrip or Pane.Toolbar or Pane.StatusBar) return false;
        if (landed is Pane.Body or Pane.Header || HasFailed) return true;
        if (left is Pane.Nowhere or Pane.Toolbar or Pane.StatusBar) return landed != from && (_hasPressedOrClicked || _isLoadOver);
        if (left != landed) return true;
        return !isSentThere && (isRowToRow || (isListToRow && _hasPressedOrClicked));
    }
}

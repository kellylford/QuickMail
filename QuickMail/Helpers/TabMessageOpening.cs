namespace QuickMail.Helpers;

/// <summary>
/// Whether a change of tab has still to open the message on show. Opening it puts focus in its page, so a return to
/// the message that comes first (the window is active again, or a menu has closed) only gives the page the keyboard.
/// Both moving focus in the page left JAWS with nothing to read on from.
/// </summary>
public static class TabMessageOpening
{
    /// <param name="tabChangeFinished">The latest change of tab has shown its message, or failed to.</param>
    /// <param name="tabListIsOpen">The tab list is open, or closing. A message it puts on show is opened once it has gone.</param>
    /// <param name="tabChangedInList">Another tab is active than when the tab list opened: one was chosen, or the
    /// active one was closed.</param>
    /// <param name="tabChosenInList">A tab was chosen in the list. The one already active is shown again.</param>
    public static bool IsStillToCome(bool tabChangeFinished, bool tabListIsOpen, bool tabChangedInList, bool tabChosenInList) =>
        !tabChangeFinished || (tabListIsOpen && (tabChangedInList || tabChosenInList));
}

using System;

namespace QuickMail.Helpers;

/// <summary>What is showing in the main window, as far as F6 is concerned (#1555).</summary>
/// <param name="ListShown">The message list area is showing. A message tab that fills the pane hides it.</param>
/// <param name="SearchActive">The search bar is open. It is part of the list area, and hidden with it.</param>
/// <param name="TabStripShown">The tab strip is showing.</param>
/// <param name="MessageOpen">A message is on show, in the reading pane or a tab.</param>
/// <param name="BodyReady">Its browser has started, so the page can take focus.</param>
/// <param name="ToolbarReady">One of the toolbar's buttons can take focus. With none, F6 would stop there for good.</param>
public readonly record struct MainWindowPanes(
    bool ListShown, bool SearchActive, bool TabStripShown, bool MessageOpen, bool BodyReady, bool ToolbarReady = true)
{
    /// <summary>Whether <paramref name="pane"/> can take focus now.</summary>
    public bool IsAvailable(Pane pane) => pane switch
    {
        Pane.Toolbar  => ToolbarReady,
        Pane.Accounts or Pane.Folders or Pane.StatusBar => true,
        Pane.Search   => SearchActive && ListShown,
        Pane.List     => ListShown,
        Pane.TabStrip => TabStripShown,
        Pane.Header   => MessageOpen,
        Pane.Body     => MessageOpen && BodyReady,
        _             => false,
    };
}

/// <summary>
/// Where F6 and Shift+F6 go (#1555, rule 9): the next part of the window from wherever focus is. One order serves the
/// main window and message windows, which have fewer of the parts.
/// </summary>
public static class FocusRing
{
    private static readonly Pane[] Order =
    [
        Pane.Toolbar, Pane.Accounts, Pane.Folders, Pane.Search, Pane.List,
        Pane.TabStrip, Pane.Header, Pane.Body, Pane.StatusBar,
    ];

    /// <summary>
    /// The next available pane after <paramref name="from"/>, or before it. A pane that has stopped being available
    /// still has its place in the order. From <see cref="Pane.Nowhere"/> it is the first pane, or going back the last.
    /// <see cref="Pane.Nowhere"/> when no pane is available.
    /// </summary>
    public static Pane Next(Pane from, Func<Pane, bool> isAvailable, bool forward)
    {
        var step = forward ? 1 : Order.Length - 1;
        var at = Array.IndexOf(Order, from);
        if (at < 0) at = forward ? Order.Length - 1 : 0;   // so that one step reaches the first, or the last
        for (var i = 0; i < Order.Length; i++)
        {
            at = (at + step) % Order.Length;
            if (isAvailable(Order[at])) return Order[at];
        }
        return Pane.Nowhere;
    }
}

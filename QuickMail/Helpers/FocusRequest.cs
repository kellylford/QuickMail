using System;

namespace QuickMail.Helpers;

/// <summary>Why focus is to move, weakest first: a stronger request is never put aside for a weaker one (#1555).</summary>
public enum FocusRequestKind
{
    /// <summary>Focus is nowhere.</summary>
    Repair,
    /// <summary>Something closed, or the window is active again: back to where the user was.</summary>
    Return,
    /// <summary>The user asked to go there. Opening a message is one.</summary>
    Move,
}

/// <summary>What has to happen before a request can run. Each is a real event, never a delay.</summary>
public enum FocusWait
{
    /// <summary>
    /// Nothing of its own. Every request also waits for the window to be active and for menus and the palette to close.
    /// </summary>
    None,
    /// <summary>
    /// The message's page has loaded: <see cref="FocusDirector.RenderReady"/>. Only for opening a message. A request for
    /// one that is loading already waits by itself.
    /// </summary>
    Render,
    /// <summary>
    /// The window is active and a click that made it so has been counted: <see cref="FocusDirector.WindowActivated"/>.
    /// </summary>
    Activation,
    /// <summary>
    /// The list has its rows, or the later turn that lays them out has come: <see cref="FocusDirector.ListReady"/>.
    /// </summary>
    List,
}

/// <summary>What came of trying to enter a pane.</summary>
public enum FocusEntry
{
    /// <summary>The pane did not take focus.</summary>
    Refused,
    /// <summary>Focus is in it now.</summary>
    Landed,
    /// <summary>
    /// It takes more turns. The window reports <see cref="FocusDirector.EntryLanded"/> or
    /// <see cref="FocusDirector.EntryFailed"/> when it knows.
    /// </summary>
    Arriving,
}

/// <summary>What became of a request. Each request gets exactly one.</summary>
public enum FocusOutcome
{
    /// <summary>Focus went in, to the target or, when that has gone, to what stands in for it.</summary>
    Entered,
    /// <summary>Focus was there already, so nothing was done and nothing is read again.</summary>
    AlreadyThere,
    /// <summary>A newer or stronger request took its place, or the user went somewhere.</summary>
    Superseded,
    /// <summary>Another request for the same place stands for it.</summary>
    Merged,
    /// <summary>The place is not showing, or did not take focus.</summary>
    Unavailable,
    /// <summary>The window withdrew it: the message did not load, say.</summary>
    Cancelled,
}

/// <summary>One request to move focus, held by a <see cref="FocusDirector"/>.</summary>
/// <param name="Id">Tells requests apart; the director may replace the record itself.</param>
/// <param name="Target">Where to.</param>
/// <param name="Kind">Why.</param>
/// <param name="Reason">For the log. No mail content.</param>
/// <param name="WaitsFor">What has to happen first.</param>
/// <param name="RenderVersion">
/// The page to enter from its start, because focus has not been in its message yet, or because the page is on its way in
/// place of the one on show. Null for a page of a message focus has been in.
/// </param>
/// <param name="Attempt">Tells an entry from an earlier one of the same request that was interrupted.</param>
public sealed record FocusRequest(
    int Id, Pane Target, FocusRequestKind Kind, string Reason, FocusWait WaitsFor,
    int? RenderVersion = null, int Attempt = 0)
{
    /// <summary>
    /// For one place in the pane, such as the field a window was opened from or a row of the list: puts focus there, or
    /// returns false when it has gone, and the pane is entered as usual. A Repair with one also acts when focus is in its
    /// pane already, whose rows may have been made again. Only the window calls it.
    /// </summary>
    public Func<bool>? At { get; init; }

    /// <summary>
    /// The window became active, and Windows had put focus back in the message's page by the time this entry began. Only
    /// the page's text is left to go to: sent in again first, a screen reader hears the page arrive twice (#1515). The
    /// director sets it.
    /// </summary>
    public bool FocusCameBackToThePage { get; init; }
}

/// <summary>
/// A window, as its <see cref="FocusDirector"/> sees it: where focus is, what can take it, and how to put it there.
/// It never decides whether focus should move.
/// </summary>
public interface IFocusSurface
{
    bool IsActive { get; }

    /// <summary>The pane with focus. See <see cref="Pane.Nowhere"/> for what counts as none.</summary>
    Pane Where { get; }

    /// <summary>Whether the pane is showing and something in it can take focus.</summary>
    bool IsAvailable(Pane pane);

    /// <summary>
    /// Puts focus in <paramref name="pane"/>, which is not the request's target when that has gone. An entry that
    /// finishes later, as the message's page does, returns <see cref="FocusEntry.Arriving"/>, checks
    /// <see cref="FocusDirector.IsStillEntering"/> before each later step, and reports how it ended, each time with this
    /// <paramref name="request"/>. A second call for the same request starts again: the first has been interrupted.
    /// </summary>
    FocusEntry Enter(Pane pane, FocusRequest request);
}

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
    /// <summary>Nothing: it runs now, or when the window is next active.</summary>
    None,
    /// <summary>The message's page has loaded: <see cref="FocusDirector.RenderReady"/>.</summary>
    Render,
    /// <summary>The row to land on exists: <see cref="FocusDirector.RowReady"/>.</summary>
    Row,
    /// <summary>The menu or command palette has closed: <see cref="FocusDirector.OverlayClosed"/>.</summary>
    Overlay,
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
/// <param name="Ticket">The user's moves so far when it was made.</param>
/// <param name="Reason">For the log. No mail content.</param>
/// <param name="WaitsFor">What has to happen first.</param>
/// <param name="RenderVersion">The page it opens, once that is known. Null when it goes to the page already on show.</param>
public sealed record FocusRequest(
    int Id, Pane Target, FocusRequestKind Kind, FocusTicket Ticket, string Reason, FocusWait WaitsFor,
    int? RenderVersion = null);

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
    /// Puts focus in <paramref name="pane"/>, which is not the request's target when that has gone. False when it did
    /// not take focus. An entry that finishes later, as the message's page does, returns true and checks
    /// <see cref="FocusDirector.IsStillWanted"/> before each later step.
    /// </summary>
    bool Enter(Pane pane, FocusRequest request);
}

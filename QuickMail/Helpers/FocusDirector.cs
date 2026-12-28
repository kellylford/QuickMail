using System;
using QuickMail.Services;

namespace QuickMail.Helpers;

/// <summary>
/// The one piece of code that decides where focus goes in a window (#1555). Everything that wants to move focus asks
/// it, with <see cref="Request"/>; it holds at most one request, and is the only caller of
/// <see cref="IFocusSurface.Enter"/>.
///
/// <para>
/// A request is made when the key is handled, before anything slow. It runs once what it waits for has happened and
/// the window is active, unless by then the user has gone somewhere or a newer request has taken its place. So a
/// message that loads slowly does not take focus from someone who has moved on, and two things closing at once do not
/// have the message read twice.
/// </para>
///
/// <para>
/// A menu or the palette asks for its Return when it opens, with <see cref="FocusWait.Overlay"/>. A command that moves
/// focus is then a later Move, and wins; and the Return that the window's own activation asks for is merged with it.
/// </para>
///
/// <para>
/// The window reports the user's own moves. Its handler for <c>Activated</c> calls <see cref="WindowActivated"/> on a
/// later turn, so that a click that activated the window has been counted first. Used on the UI thread only.
/// </para>
/// </summary>
public sealed class FocusDirector
{
    /// <summary>Where focus goes instead, when the place asked for has gone and it would be left nowhere (rules 2 and 3).</summary>
    private static readonly Pane[] StandIns = [Pane.List, Pane.Body, Pane.Header, Pane.Toolbar];

    private readonly string _name;
    private readonly IFocusSurface _surface;
    private readonly Action<string> _log;
    private readonly FocusIntent _intent = new();

    private int _lastId;
    private FocusRequest? _pending;
    /// <summary>The last request that was not put aside for another as it was made. It may have finished.</summary>
    private FocusRequest? _latest;
    private Entry? _lastEntry;
    /// <summary>The pane last entered, until focus is reported there: the page takes focus on a later turn.</summary>
    private Pane? _expected;
    private Pane _lastPane;
    private FocusTicket _ticketAtLastPane;

    /// <param name="Asked">The pane the request named.</param>
    /// <param name="Went">The pane focus went to.</param>
    private sealed record Entry(Pane Asked, Pane Went, FocusTicket Ticket);

    /// <param name="name">The window, for the log.</param>
    /// <param name="surface">The window.</param>
    /// <param name="log">Where to log; the debug log when null.</param>
    public FocusDirector(string name, IFocusSurface surface, Action<string>? log = null)
    {
        _name = name;
        _surface = surface;
        _log = log ?? LogService.Debug;
    }

    /// <summary>For tests: told what became of each request.</summary>
    internal Action<FocusRequest, FocusOutcome>? Finished { get; set; }

    /// <summary>
    /// True while <see cref="IFocusSurface.Enter"/> runs. A window's own GotKeyboardFocus handlers stand aside then.
    /// </summary>
    public bool IsEntering { get; private set; }

    /// <summary>A Move is waiting and still wanted: a list that refills leaves focus alone (rule 1).</summary>
    public bool HasPendingMove => _pending is { Kind: FocusRequestKind.Move } move && IsStillWanted(move);

    // ── Requests ────────────────────────────────────────────────────────────

    /// <summary>
    /// Asks for focus to go to <paramref name="target"/>, at once if nothing stands in the way. The result names the
    /// request in later calls, whatever has become of it already.
    /// </summary>
    public FocusRequest Request(Pane target, FocusRequestKind kind, string reason, FocusWait waitsFor = FocusWait.None)
    {
        var request = new FocusRequest(++_lastId, target, kind, _intent.Capture(), reason, waitsFor);
        Log($"asked, waits for {waitsFor}", request);

        var waiting = _pending is { } p && IsStillWanted(p) ? p : null;
        if (waiting is not null && waiting.Kind > kind)
        {
            Finish(request, FocusOutcome.Superseded);
            return request;
        }
        if (kind != FocusRequestKind.Move
            && (waiting is not null ? waiting.Kind == kind && waiting.Target == target : IsBackIn(target)))
        {
            Finish(request, FocusOutcome.Merged);
            return request;
        }

        var replaced = _pending;
        _pending = _latest = request;
        if (replaced is not null) Finish(replaced, FocusOutcome.Superseded);
        RunIfReady();
        return request;
    }

    /// <summary>
    /// Names the page that <paramref name="request"/> opens, once rendering starts. False if the request is no longer
    /// waiting, so the page is to be shown without focus.
    /// </summary>
    public bool RenderStarted(FocusRequest request, int renderVersion)
    {
        if (_pending?.Id != request.Id) return false;
        Update(_pending with { RenderVersion = renderVersion });
        return true;
    }

    /// <summary>The page of this render has loaded. A request for another render goes on waiting.</summary>
    public void RenderReady(int renderVersion)
    {
        if (_pending?.RenderVersion == renderVersion) Happened(FocusWait.Render);
    }

    /// <summary>The row to land on has been made.</summary>
    public void RowReady() => Happened(FocusWait.Row);

    /// <summary>The menu or palette has closed, and any command chosen from it has run.</summary>
    public void OverlayClosed() => Happened(FocusWait.Overlay);

    /// <summary>Withdraws a request that can't be met any more. Does nothing if it has finished.</summary>
    public void Cancel(FocusRequest request)
    {
        if (_pending?.Id != request.Id) return;
        var cancelled = _pending;
        _pending = null;
        Finish(cancelled, FocusOutcome.Cancelled);
    }

    /// <summary>
    /// Whether <paramref name="request"/> should still move focus: no newer one has taken its place, and the user has
    /// not gone anywhere since. For the steps of an entry that takes more than one turn.
    /// </summary>
    public bool IsStillWanted(FocusRequest request) =>
        _latest is { } latest && latest.Id == request.Id
        && FocusIntent.StillWanted(_intent.IsCurrent(latest.Ticket), _surface.IsActive, _surface.Where);

    // ── What the user and Windows do ────────────────────────────────────────

    /// <summary>
    /// The user pressed a key in this window or its message, one that <see cref="FocusIntent.CountsAsMove"/>. Keys
    /// pressed while a menu is open are how the menu is used, so its Return stands.
    /// </summary>
    public void UserPressedKey()
    {
        _intent.Bump();
        if (_pending is { WaitsFor: FocusWait.Overlay }) KeepPending();
    }

    /// <summary>The user clicked in this window or its message. Clicks in an open menu are not reported.</summary>
    public void UserClicked() => _intent.Bump();

    /// <summary>
    /// The user left QuickMail for another program (<c>Application.Deactivated</c>). That ends a Move. A Return says
    /// where they were, which is still so when they come back.
    /// </summary>
    public void LeftProgram()
    {
        _intent.Bump();
        _lastEntry = null;
        if (_pending is { Kind: FocusRequestKind.Move } move)
        {
            _pending = null;
            Finish(move, FocusOutcome.Superseded);
        }
        else if (_pending is not null) KeepPending();
    }

    /// <summary>Another window is active, QuickMail's or not. By itself this is not the user moving on.</summary>
    public void WindowDeactivated() => _lastEntry = null;

    /// <summary>This window is active again: a request held for it runs.</summary>
    public void WindowActivated() => RunIfReady();

    /// <summary>
    /// Focus is now in <paramref name="now"/>. Only for the log: a change of pane that no request made and that
    /// followed no key or click is one that something else decided.
    /// </summary>
    public void FocusChanged(Pane now)
    {
        if (now == _lastPane) return;
        if (!IsEntering && now != _expected && _intent.IsCurrent(_ticketAtLastPane))
            _log($"[FOCUS] {_name}: unowned change, {_lastPane} to {now}");
        if (now == _expected) _expected = null;
        _lastPane = now;
        _ticketAtLastPane = _intent.Capture();
    }

    // ── Running one ─────────────────────────────────────────────────────────

    private void Happened(FocusWait what)
    {
        if (_pending is null || _pending.WaitsFor != what) return;
        Update(_pending with { WaitsFor = FocusWait.None });
        RunIfReady();
    }

    private void RunIfReady()
    {
        // One made while another is being entered runs once that is done.
        if (IsEntering || _pending is not { WaitsFor: FocusWait.None } request) return;
        if (!_surface.IsActive)
        {
            Log("held, the window is not active", request);
            return;
        }

        var wanted = IsStillWanted(request);
        _pending = null;   // before anything runs, so that it can only run once
        if (!wanted) Finish(request, FocusOutcome.Superseded);
        else if (IsThereAlready(request)) Finish(request, FocusOutcome.AlreadyThere);
        else Finish(request, EnterFor(request) ? FocusOutcome.Entered : FocusOutcome.Unavailable);

        if (_pending is not null) RunIfReady();
    }

    /// <summary>
    /// A Repair has nothing to do once focus is somewhere. Going to the message from the message would send some
    /// screen readers back to its top. Other panes are entered again, which is how Ctrl+0 goes to the first button.
    /// </summary>
    private bool IsThereAlready(FocusRequest request) => request.Kind switch
    {
        FocusRequestKind.Repair => _surface.Where != Pane.Nowhere,
        FocusRequestKind.Move   => request is { Target: Pane.Body, RenderVersion: null } && _surface.Where == Pane.Body,
        _                       => false,
    };

    private bool EnterFor(FocusRequest request)
    {
        if (TryEnter(request.Target, request)) return true;
        // A key that can't do anything leaves the user where they are, unless that is nowhere.
        if (request.Kind == FocusRequestKind.Move && _surface.Where != Pane.Nowhere) return false;
        foreach (var pane in StandIns)
        {
            if (_pending is not null) return false;   // asked for while entering: that one decides
            if (pane != request.Target && TryEnter(pane, request)) return true;
        }
        return false;
    }

    private bool TryEnter(Pane pane, FocusRequest request)
    {
        if (!_surface.IsAvailable(pane)) return false;
        IsEntering = true;
        _expected = pane;
        var entered = false;
        try { entered = _surface.Enter(pane, request); }
        finally
        {
            IsEntering = false;
            if (!entered) _expected = null;
        }
        if (entered) _lastEntry = new Entry(request.Target, pane, _intent.Capture());
        return entered;
    }

    /// <summary>
    /// Focus has just been put back for <paramref name="target"/>, and nothing has happened since: a second Return
    /// would have it read twice.
    /// </summary>
    private bool IsBackIn(Pane target) =>
        _lastEntry is { } entry && entry.Asked == target && _intent.IsCurrent(entry.Ticket)
        && _surface.IsActive && _surface.IsAvailable(entry.Went)
        && (_surface.Where == entry.Went || _expected == entry.Went);

    private void KeepPending()
    {
        if (_pending is not null) Update(_pending with { Ticket = _intent.Capture() });
    }

    /// <summary>Replaces the waiting request with a changed copy of itself.</summary>
    private void Update(FocusRequest changed) => _pending = _latest = changed;

    private void Finish(FocusRequest request, FocusOutcome outcome)
    {
        Log(outcome.ToString(), request);
        Finished?.Invoke(request, outcome);
    }

    private void Log(string what, FocusRequest request) =>
        _log($"[FOCUS] {_name}: {request.Kind} {request.Id} to {request.Target} ({request.Reason}): {what}");
}

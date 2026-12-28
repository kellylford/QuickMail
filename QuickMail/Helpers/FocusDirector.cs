using System;
using System.Collections.Generic;
using System.Linq;
using QuickMail.Services;

namespace QuickMail.Helpers;

/// <summary>
/// The one piece of code that decides where focus goes in a window (#1555). Everything that wants to move focus asks
/// it, with <see cref="Request"/>, and it is the only caller of <see cref="IFocusSurface.Enter"/>.
///
/// <para>
/// It has one request at a time, which is either waiting or being entered. It waits for what it was made to wait for,
/// for the window to be active, and for every menu and palette to close. Being entered ends when the window says focus
/// has landed or has not; until then the request can still be interrupted, and is still in the way of weaker ones.
/// Behind a Move there can be one Return, which runs if the Move ends without moving focus.
/// </para>
///
/// <para>
/// A key, a click or leaving QuickMail ends requests as it happens, so one the user has left behind never comes back.
/// </para>
///
/// <para>
/// The window reports what the user does, what opens and closes, and what becomes of each page and each entry. The
/// design document (<c>docs/planning/focus-prototype-design.md</c>) lists each call and when to make it. There are no
/// timers or awaits here. Used on the UI thread only.
/// </para>
/// </summary>
public sealed class FocusDirector
{
    /// <summary>Where focus goes instead, when the place asked for has gone and it would be left nowhere (rules 2 and 3).</summary>
    private static readonly Pane[] StandIns = [Pane.List, Pane.Body, Pane.Header, Pane.Toolbar];

    private readonly string _name;
    private readonly IFocusSurface _surface;
    private readonly Action<string> _log;

    private int _lastId;
    private FocusRequest? _current;
    /// <summary>The pane <see cref="_current"/> is being entered in. Null while it waits.</summary>
    private Pane? _entering;
    /// <summary>The Return that runs if the Move in <see cref="_current"/> ends without moving focus.</summary>
    private FocusRequest? _behind;
    /// <summary>The menus and palettes that are open, by the request each made. While there are any, they have focus.</summary>
    private readonly HashSet<int> _overlays = [];
    /// <summary>True during the call to <see cref="IFocusSurface.Enter"/> itself.</summary>
    private bool _calling;
    /// <summary>The window reported during that call that the entry failed.</summary>
    private bool _failedInCall;

    /// <summary>The latest page to start rendering, the page on show, and the page focus last went into.</summary>
    private int? _page;
    private int? _pageShown;
    private int? _pageEntered;
    /// <summary>The page on show took the place of one that had focus, and has not been entered yet.</summary>
    private bool _pageReplaced;

    /// <summary>The last entry that landed, until anything else happens.</summary>
    private (Pane Asked, Pane Went)? _landed;

    private Pane _lastPane;
    /// <summary>The user has pressed a key or clicked since focus came to <see cref="_lastPane"/>.</summary>
    private bool _userActed;
    /// <summary>A key ended nothing because it seemed to go nowhere. If focus then moves to a pane, it did.</summary>
    private bool _keyMayMoveFocus;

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
    /// True from the start of an entry until it lands or fails. A window's own GotKeyboardFocus handlers stand aside.
    /// </summary>
    public bool IsEntering => _entering is not null;

    /// <summary>A Move is waiting or being entered: a list that refills leaves focus alone (rule 1).</summary>
    public bool HasPendingMove => _current is { Kind: FocusRequestKind.Move };

    // ── Requests ────────────────────────────────────────────────────────────

    /// <summary>
    /// Asks for focus to go to <paramref name="target"/>, at once if nothing stands in the way. The result names the
    /// request in later calls, whatever has become of it already.
    /// </summary>
    public FocusRequest Request(Pane target, FocusRequestKind kind, string reason, FocusWait waitsFor = FocusWait.None)
    {
        var request = new FocusRequest(++_lastId, target, kind, reason, waitsFor);
        Log($"asked, waits for {waitsFor}", request);
        Accept(request);
        return request;
    }

    /// <summary>
    /// Whether <paramref name="request"/> may still move focus. False once it has finished, been replaced, or been
    /// left behind by the user. For slow work that comes before an entry; the entry's own steps check
    /// <see cref="IsStillEntering"/>.
    /// </summary>
    public bool IsStillWanted(FocusRequest request) => _current?.Id == request.Id || _behind?.Id == request.Id;

    /// <summary>
    /// Withdraws a request that can't be met any more, such as a message that did not load. The Return behind it runs,
    /// and with none, focus that is nowhere goes to a stand-in. Also for a menu that did not open after all.
    /// </summary>
    public void Cancel(FocusRequest request)
    {
        _overlays.Remove(request.Id);
        if (_behind is { } behind && behind.Id == request.Id)
        {
            _behind = null;
            Finish(behind, FocusOutcome.Cancelled);
        }
        else if (_current?.Id == request.Id) End(FocusOutcome.Cancelled);
        RunOrRepair("a request was withdrawn");
    }

    /// <summary>The row to land on has been made.</summary>
    public void RowReady()
    {
        Happened(FocusWait.Row);
        RunIfReady();
    }

    // ── Menus and the palette ───────────────────────────────────────────────

    /// <summary>
    /// A menu or the palette is opening. Nothing moves focus until it has closed, so every one must end in
    /// <see cref="OverlayClosed"/>, or in <see cref="Cancel"/> if it did not open. The result names it, and is its Return.
    /// </summary>
    /// <param name="returnTo">Where the user was, which for one opened from another is where they were before both.</param>
    /// <param name="reason">For the log.</param>
    public FocusRequest OverlayOpened(Pane returnTo, string reason)
    {
        var overlay = new FocusRequest(++_lastId, returnTo, FocusRequestKind.Return, reason, FocusWait.None);
        Log("opened, returns when it closes", overlay);
        _overlays.Add(overlay.Id);
        _landed = null;   // the page has to report its focus again
        _keyMayMoveFocus = false;
        Interrupt();
        Accept(overlay);
        return overlay;
    }

    /// <summary>
    /// <paramref name="overlay"/> has closed. Once no other is open, what was held runs. A second call does nothing.
    /// </summary>
    /// <param name="overlay">What <see cref="OverlayOpened"/> returned.</param>
    /// <param name="commandMovedFocus">The command chosen put focus somewhere itself, without a request: nothing held runs.</param>
    public void OverlayClosed(FocusRequest overlay, bool commandMovedFocus = false)
    {
        if (!_overlays.Remove(overlay.Id)) return;
        if (commandMovedFocus) EndAll();
        RunIfReady();
    }

    // ── The message's page ──────────────────────────────────────────────────

    /// <summary>
    /// A page has started to render, for whatever reason. It must end in <see cref="RenderReady"/>,
    /// <see cref="RenderFailed"/>, <see cref="PageClosed"/>, or another call to this with a newer version.
    /// </summary>
    /// <param name="request">The request that opens it. Null when nothing asked for focus: a change of theme, say.</param>
    /// <param name="renderVersion">Tells pages apart. Never used twice.</param>
    public void RenderStarted(FocusRequest? request, int renderVersion)
    {
        _page = renderVersion;
        _pageReplaced = false;
        _landed = null;
        // The page an open was waiting for can be rendered again, with other colors, before it is ready.
        if (_current is { WaitsFor: FocusWait.Render } open && (open.Id == request?.Id || open.RenderVersion is not null))
            _current = open with { RenderVersion = renderVersion };
        // The page being entered is going. Its request goes on to this one.
        if (_entering == Pane.Body)
        {
            Interrupt();
            RunIfReady();
        }
    }

    /// <summary>
    /// The page of this render has loaded, or has had as long as it gets. The request that opens it runs. When it has
    /// replaced a page that had focus, it is entered whether or not anything asked: focus was in a page that has gone.
    /// </summary>
    public void RenderReady(int renderVersion)
    {
        if (_page != renderVersion) return;
        _pageShown = renderVersion;
        _pageReplaced = _pageEntered != renderVersion && _entering != Pane.Body && _surface.Where == Pane.Body;
        if (_current?.RenderVersion == renderVersion) Happened(FocusWait.Render);
        RunIfReady();
    }

    /// <summary>The page of this render will not be shown: building or loading it failed.</summary>
    public void RenderFailed(int renderVersion)
    {
        if (_page != renderVersion) return;
        _page = _pageShown;   // what was on show before it still is
        if (_current is { } request && request.RenderVersion == renderVersion)
        {
            if (_entering is not null)
            {
                EntryFailed(request);
                return;
            }
            End(FocusOutcome.Cancelled);
        }
        RunOrRepair("a page did not load");
    }

    /// <summary>
    /// The message has closed, with its page or before it had one. Called once the message is no longer available, and
    /// before asking for the list. An open that was on its way ends.
    /// </summary>
    public void PageClosed()
    {
        _page = _pageShown = _pageEntered = null;
        _pageReplaced = false;
        if (_current is { Kind: FocusRequestKind.Move, Target: Pane.Body }) End(FocusOutcome.Cancelled);
        else if (_entering == Pane.Body)
        {
            EntryFailed(_current!);
            return;
        }
        RunOrRepair("the message closed");
    }

    // ── An entry that takes more than one turn ──────────────────────────────

    /// <summary>
    /// Whether this entry is to go on. Checked before each step, with the request that <see cref="IFocusSurface.Enter"/>
    /// was given. False once it is interrupted, even when the same request has been entered again since.
    /// </summary>
    public bool IsStillEntering(FocusRequest entry) =>
        _entering is not null && _current is { } current && current.Id == entry.Id && current.Attempt == entry.Attempt;

    /// <summary>Focus is in the pane. Ignored for an entry that was interrupted.</summary>
    public void EntryLanded(FocusRequest entry)
    {
        if (IsStillEntering(entry)) Landed();
    }

    /// <summary>The pane did not take focus: it goes to a stand-in. Ignored for an entry that was interrupted.</summary>
    public void EntryFailed(FocusRequest entry)
    {
        if (!IsStillEntering(entry)) return;
        if (_calling)
        {
            _failedInCall = true;   // the next pane is tried once the call returns
            return;
        }
        var after = _entering;
        _entering = null;
        EnterFirstOf(_current!, PanesFor(_current!).SkipWhile(p => p != after).Skip(1));
        RunIfReady();
    }

    // ── What the user and Windows do ────────────────────────────────────────

    /// <summary>
    /// The user pressed a key in this window or its message, one that <see cref="FocusIntent.CountsAsMove"/>. Call it
    /// before the key's own command runs. It ends every request, except when the key went nowhere else: into an open
    /// menu, with focus nowhere (Down, to hear whether anything is there), or in the pane being entered. In the last two
    /// the key may still move focus, as Tab does, and then <see cref="FocusChanged"/> ends them.
    /// </summary>
    public void UserPressedKey()
    {
        _userActed = true;
        _landed = null;
        if (_overlays.Count > 0) return;
        _pageReplaced = false;
        var where = _surface.Where;
        _keyMayMoveFocus = where == Pane.Nowhere || where == _entering;
        if (!_keyMayMoveFocus) EndAll();
    }

    /// <summary>
    /// The user clicked in this window or its message. Clicks in an open menu are not reported, so any that was open is
    /// closing.
    /// </summary>
    public void UserClicked()
    {
        _userActed = true;
        _landed = null;
        _pageReplaced = false;
        _overlays.Clear();
        EndAll();
    }

    /// <summary>
    /// The user left QuickMail for another program (<c>Application.Deactivated</c>). That ends a Move. A Return says
    /// where they were, which is still so when they come back.
    /// </summary>
    public void LeftProgram()
    {
        _userActed = true;
        WindowDeactivated();
        if (_current is not { Kind: FocusRequestKind.Move } move) return;
        _current = _behind;
        _behind = null;
        Finish(move, FocusOutcome.Superseded);
    }

    /// <summary>
    /// Another window is active, QuickMail's or not. By itself this is not the user moving on, so an entry on its way
    /// is held, and starts again when they come back.
    /// </summary>
    public void WindowDeactivated()
    {
        _landed = null;
        _keyMayMoveFocus = false;
        Interrupt();
    }

    /// <summary>
    /// This window is active again. Called on a later turn than <c>Activated</c>, so that a click that activated the
    /// window has been counted. The Return itself is asked for at <c>Activated</c>, with <see cref="FocusWait.Activation"/>.
    /// </summary>
    public void WindowActivated()
    {
        if (!_surface.IsActive) return;   // another window has become active since
        Happened(FocusWait.Activation);
        RunIfReady();
    }

    /// <summary>
    /// Focus is now in <paramref name="now"/>. When a key took it there, away from where a request was going, the request
    /// ends. A change of pane that no request made and that followed no key or click is logged: something else decided it.
    /// </summary>
    public void FocusChanged(Pane now)
    {
        if (_keyMayMoveFocus && !_calling && now != Pane.Nowhere && now != _entering)
        {
            _keyMayMoveFocus = false;
            EndAll();
        }
        if (now == _lastPane) return;
        // The user went into the page themselves. A Return then goes back to their place in it, not to its top.
        if (now == Pane.Body && !IsEntering && _page == _pageShown) _pageEntered = _page;
        var explained = _userActed || _calling || now == _entering
                        || (now == Pane.Nowhere && (IsEntering || _overlays.Count > 0));
        if (!explained) _log($"[FOCUS] {_name}: unowned change, {_lastPane} to {now}");
        _lastPane = now;
        _userActed = false;
    }

    // ── Which request ───────────────────────────────────────────────────────

    private void Accept(FocusRequest request)
    {
        var isMove = request.Kind == FocusRequestKind.Move;
        if (_current is not { } current)
        {
            if (!isMove && request.WaitsFor == FocusWait.None && IsBackIn(request.Target))
            {
                Finish(request, FocusOutcome.Merged);
                return;
            }
            _current = request;
            RunIfReady();
            return;
        }

        if (request.WaitsFor == FocusWait.None)
        {
            // On its way there already. If the user has now asked for it too, it is as strong as that.
            if (request.Target == _entering)
            {
                if (request.Kind > current.Kind) _current = current with { Kind = request.Kind };
                Finish(request, FocusOutcome.Merged);
                return;
            }
            // Something that can't be done does not stop a message being opened, or an entry.
            if (isMove && (IsEntering || current.Kind == FocusRequestKind.Move) && !_surface.IsAvailable(request.Target))
            {
                Finish(request, FocusOutcome.Unavailable);
                return;
            }
        }

        if (request.Kind < current.Kind)
        {
            if (request.Kind == FocusRequestKind.Return) PutBehind(request);
            else Finish(request, FocusOutcome.Superseded);
            return;
        }
        if (!isMove && StandsFor(current, request))
        {
            Finish(request, FocusOutcome.Merged);
            return;
        }

        Interrupt();
        current = _current!;
        _current = request;
        if (isMove && current.Kind == FocusRequestKind.Return) _behind = current;
        else Finish(current, FocusOutcome.Superseded);
        RunIfReady();
    }

    private void PutBehind(FocusRequest request)
    {
        if (_behind is { } behind && StandsFor(behind, request))
        {
            Finish(request, FocusOutcome.Merged);
            return;
        }
        EndBehind(FocusOutcome.Superseded);
        _behind = request;
    }

    /// <summary>
    /// Whether a waiting request does what <paramref name="other"/> asks for, no sooner than it may. Being active is
    /// something every request waits for, so waiting for activation adds nothing.
    /// </summary>
    private static bool StandsFor(FocusRequest waiting, FocusRequest other) =>
        waiting.Kind == other.Kind && waiting.Target == other.Target
        && (waiting.WaitsFor == other.WaitsFor || other.WaitsFor is FocusWait.None or FocusWait.Activation);

    /// <summary>
    /// Focus has just been put back for <paramref name="target"/>, and nothing has happened since: a second Return
    /// would have it read twice.
    /// </summary>
    private bool IsBackIn(Pane target) =>
        _landed is { } landed && landed.Asked == target
        && _surface.IsActive && _surface.IsAvailable(landed.Went) && _surface.Where == landed.Went;

    // ── Running it ──────────────────────────────────────────────────────────

    private void Happened(FocusWait what)
    {
        if (_current?.WaitsFor == what) _current = _current with { WaitsFor = FocusWait.None };
        if (_behind?.WaitsFor == what) _behind = _behind with { WaitsFor = FocusWait.None };
    }

    private void RunIfReady()
    {
        // One made during the call to Enter runs once that returns.
        while (!_calling && !IsEntering)
        {
            if (_current is null && _pageReplaced && _surface.Where == Pane.Body)
            {
                _pageReplaced = false;   // asked for once, whatever comes of it
                Request(Pane.Body, FocusRequestKind.Return, "a new page replaced the one with focus");
                return;
            }
            if (_current is not { WaitsFor: FocusWait.None } request) return;
            if (!_surface.IsActive || _overlays.Count > 0)
            {
                Log(_surface.IsActive ? "held, a menu or the palette is open" : "held, the window is not active", request);
                return;
            }
            if (IsThereAlready(request)) End(FocusOutcome.AlreadyThere);
            else EnterFirstOf(request, PanesFor(request));
        }
    }

    private void RunOrRepair(string reason)
    {
        RunIfReady();
        if (_current is null && _surface.Where == Pane.Nowhere) Request(Pane.List, FocusRequestKind.Repair, reason);
    }

    /// <summary>
    /// A Repair has nothing to do once focus is somewhere. Going to the message from the message would send some
    /// screen readers back to its top, unless its page is one that focus has not really been in. Other panes are entered
    /// again, which is how Ctrl+0 goes to the first button.
    /// </summary>
    private bool IsThereAlready(FocusRequest request) => request.Kind switch
    {
        FocusRequestKind.Repair => _surface.Where != Pane.Nowhere,
        FocusRequestKind.Move   => request is { Target: Pane.Body, RenderVersion: null } && _surface.Where == Pane.Body
                                   && _page == _pageEntered,
        _                       => false,
    };

    private static IEnumerable<Pane> PanesFor(FocusRequest request) =>
        StandIns.Where(p => p != request.Target).Prepend(request.Target);

    /// <summary>Enters the first of <paramref name="panes"/> that takes focus, or that may yet.</summary>
    private void EnterFirstOf(FocusRequest request, IEnumerable<Pane> panes)
    {
        foreach (var pane in panes)
        {
            // A key that can't do anything leaves the user where they are, or where a Return would put them, unless
            // that is nowhere.
            if (pane != request.Target && request.Kind == FocusRequestKind.Move
                && (_behind is not null || _surface.Where != Pane.Nowhere)) break;
            if (!_surface.IsAvailable(pane)) continue;

            // A page focus has not been in yet is entered as a new one, whoever asks.
            if (pane == Pane.Body && _page != _pageEntered) request = request with { RenderVersion = _page };
            request = request with { Attempt = request.Attempt + 1 };
            _current = request;
            _entering = pane;
            if (pane == Pane.Body) _pageReplaced = false;
            var entry = CallEnter(pane, request);
            // It was replaced, interrupted or reported from inside the call.
            if (!IsStillEntering(request)) return;
            request = _current;   // a Move merged into it makes it one
            if (entry == FocusEntry.Landed) Landed();
            if (entry != FocusEntry.Refused) return;
            _entering = null;
        }
        End(FocusOutcome.Unavailable);
    }

    private FocusEntry CallEnter(Pane pane, FocusRequest request)
    {
        _calling = true;
        _failedInCall = false;
        try
        {
            var entry = _surface.Enter(pane, request);
            return _failedInCall ? FocusEntry.Refused : entry;
        }
        catch
        {
            _calling = false;
            if (IsStillEntering(request)) End(FocusOutcome.Unavailable);
            RunIfReady();
            throw;
        }
        finally { _calling = false; }
    }

    private void Landed()
    {
        var went = _entering!.Value;
        if (went == Pane.Body) _pageEntered = _page;
        _landed = (_current!.Target, went);
        _lastPane = went;
        _userActed = false;
        _keyMayMoveFocus = false;
        End(FocusOutcome.Entered);
    }

    /// <summary>Stops an entry on its way. Its request waits again, and is entered from the start when it can be.</summary>
    private void Interrupt()
    {
        if (!IsEntering) return;
        _entering = null;
        _current = _current! with { Attempt = _current.Attempt + 1 };
        Log("interrupted", _current);
    }

    /// <summary>Ends the current request. Unless focus moved for it, the Return behind it takes its place.</summary>
    private void End(FocusOutcome outcome)
    {
        var ended = _current!;
        _current = null;
        _entering = null;
        if (outcome == FocusOutcome.Entered) EndBehind(FocusOutcome.Superseded);
        _current = _behind;
        _behind = null;
        Finish(ended, outcome);
    }

    private void EndBehind(FocusOutcome outcome)
    {
        if (_behind is not { } behind) return;
        _behind = null;
        Finish(behind, outcome);
    }

    /// <summary>The user has gone somewhere: nothing asked for before that may move focus.</summary>
    private void EndAll()
    {
        EndBehind(FocusOutcome.Superseded);
        if (_current is not null) End(FocusOutcome.Superseded);
    }

    private void Finish(FocusRequest request, FocusOutcome outcome)
    {
        Log(outcome.ToString(), request);
        Finished?.Invoke(request, outcome);
    }

    private void Log(string what, FocusRequest request) =>
        _log($"[FOCUS] {_name}: {request.Kind} {request.Id} to {request.Target} ({request.Reason}): {what}");
}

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
    /// <summary>The same for the message, when it is open and has lost its page.</summary>
    private static readonly Pane[] StandInsForALostPage = [Pane.Header, Pane.List, Pane.Toolbar];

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

    /// <summary>A page, by its render, and the message in it, by the first render of that.</summary>
    private readonly record struct Page(int Render, int Message);

    /// <summary>The latest page to start rendering, the page on show, and the page focus last went into.</summary>
    private Page? _page;
    private Page? _pageShown;
    private Page? _pageEntered;
    /// <summary>The latest message asked for whose page has not started: it is on its way, whatever became of the request.</summary>
    private int? _opening;
    /// <summary>The page on show took the place of one that had focus, and has not been entered yet.</summary>
    private bool _pageReplaced;
    /// <summary>The open message has lost its page (<see cref="PageLost"/>), and no other has started since.</summary>
    private bool _pageLost;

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

    /// <summary>The pane is being entered for a request that says where in it to go, so arriving there is no reason to go elsewhere.</summary>
    public bool IsEnteringAPlaceIn(Pane pane) => _entering == pane && _current is { At: not null };

    /// <summary>Focus is being put in <paramref name="pane"/> now, and not because the user asked to go there.</summary>
    public bool IsSendingFocusTo(Pane pane) =>
        _calling && !(_entering == pane && _current is { Kind: FocusRequestKind.Move });

    /// <summary>A Move is waiting or being entered: a list that refills leaves focus alone (rule 1).</summary>
    public bool HasPendingMove => _current is { Kind: FocusRequestKind.Move };

    /// <summary>
    /// Where a Return that has not finished goes. That is where the user was, though focus can be somewhere else until
    /// then, as while a dialog is over the message.
    /// </summary>
    public Pane? ReturningTo => _current is { Kind: FocusRequestKind.Return } current ? current.Target : _behind?.Target;

    // ── Requests ────────────────────────────────────────────────────────────

    /// <summary>
    /// Asks for focus to go to <paramref name="target"/>, at once if nothing stands in the way. The result names the
    /// request in later calls, whatever has become of it already.
    /// </summary>
    /// <param name="at">See <see cref="FocusRequest.At"/>.</param>
    public FocusRequest Request(Pane target, FocusRequestKind kind, string reason, FocusWait waitsFor = FocusWait.None,
        Func<bool>? at = null)
    {
        var request = new FocusRequest(++_lastId, target, kind, reason, waitsFor) { At = at };
        Log($"asked, waits for {waitsFor}", request);
        if (waitsFor == FocusWait.Render) _opening = request.Id;
        Accept(request);
        return request;
    }

    /// <summary>
    /// Whether <paramref name="request"/> may still move focus. False once it has finished, been replaced, or been
    /// left behind by the user. A message goes on loading all the same. An entry's own steps check
    /// <see cref="IsStillEntering"/>.
    /// </summary>
    public bool IsStillWanted(FocusRequest request) => _current?.Id == request.Id || _behind?.Id == request.Id;

    /// <summary>
    /// Withdraws a request that can't be met any more, such as a message that did not load. The Return behind it runs,
    /// and with none, focus that is nowhere goes to a stand-in. Also for a menu that did not open after all. A message
    /// that did not load is reported even when its request has finished: another may be waiting for it.
    /// </summary>
    public void Cancel(FocusRequest request)
    {
        _overlays.Remove(request.Id);
        if (_opening == request.Id) _opening = null;
        if (_behind?.Id == request.Id) EndBehind(FocusOutcome.Cancelled);
        else if (_current?.Id == request.Id) End(FocusOutcome.Cancelled);
        RunOrRepair("a request was withdrawn");
    }

    /// <summary>The list has its rows. A request that waited for them runs, unless the user has gone on meanwhile.</summary>
    /// <param name="only">The one request the list is ready for. Null when it is ready for any, as once it has filled.</param>
    public void ListReady(FocusRequest? only = null)
    {
        if (IsForIt(_current)) _current = _current! with { WaitsFor = FocusWait.None };
        if (IsForIt(_behind)) _behind = _behind! with { WaitsFor = FocusWait.None };
        RunIfReady();

        bool IsForIt(FocusRequest? waiting) => waiting?.WaitsFor == FocusWait.List && (only is null || only.Id == waiting.Id);
    }

    /// <summary>
    /// Whether focus loses its place as messages leave the list: it is on the row of one, in the message on show and that
    /// is one, or nowhere. Someone anywhere else stays there (rule 1). A Return on its way says where the user is. Asked
    /// before anything has gone.
    /// </summary>
    public bool LosesItsPlace(bool rowGoes, bool messageGoes)
    {
        if (!_surface.IsActive) return false;
        var place = _surface.Where;
        if (place == Pane.Nowhere) place = ReturningTo ?? Pane.Nowhere;
        return place switch
        {
            Pane.List                => rowGoes,
            Pane.Body or Pane.Header => messageGoes,
            _                        => place == Pane.Nowhere,
        };
    }

    /// <summary>
    /// For focus that has to be out of the way before this returns, because the rows it is on are about to go (#667). The
    /// one move that is not a request. It takes the place of a Return, and the user's own Move still runs after it.
    /// </summary>
    /// <param name="move">Moves focus into <paramref name="pane"/>, and returns whether it did.</param>
    public bool MoveNow(Pane pane, string reason, Func<bool> move)
    {
        var wasCalling = _calling;
        _calling = true;
        bool moved;
        try { moved = move(); }
        finally { _calling = wasCalling; }
        _log($"[FOCUS] {_name}: at once to {pane} ({reason}): {(moved ? "moved" : "not moved")}");
        if (!moved) return false;

        _lastPane = pane;
        _landed = null;
        if (HasPendingMove) EndBehind(FocusOutcome.Superseded);
        else EndAll();
        return true;
    }

    // ── Menus and the palette ───────────────────────────────────────────────

    /// <summary>
    /// A menu or the palette is opening. Not the toolbar: it is a pane. Nothing moves focus until it has closed, so every
    /// one must end in <see cref="OverlayClosed"/>, or in <see cref="Cancel"/> if it did not open. One that doesn't is
    /// given up at the next key pressed in a pane. The result names it, and is its Return.
    /// </summary>
    /// <param name="returnTo">Where the user was, which for one opened from another is where they were before both.</param>
    /// <param name="reason">For the log.</param>
    /// <param name="at">See <see cref="FocusRequest.At"/>.</param>
    public FocusRequest OverlayOpened(Pane returnTo, string reason, Func<bool>? at = null)
    {
        var overlay = new FocusRequest(++_lastId, returnTo, FocusRequestKind.Return, reason, FocusWait.None) { At = at };
        Log("opened, returns when it closes", overlay);
        _overlays.Add(overlay.Id);
        _landed = null;   // the page has to report its focus again
        _keyMayMoveFocus = false;
        Interrupt();
        Accept(overlay);
        return overlay;
    }

    /// <summary>
    /// <paramref name="overlay"/>, which <see cref="OverlayOpened"/> returned, has closed. Once no other is open, what was
    /// held runs. A second call does nothing.
    /// </summary>
    public void OverlayClosed(FocusRequest overlay)
    {
        if (_overlays.Remove(overlay.Id)) RunIfReady();
    }

    // ── The message's page ──────────────────────────────────────────────────

    /// <summary>
    /// A page has started to render, for whatever reason. It must end in <see cref="RenderReady"/>,
    /// <see cref="RenderFailed"/>, <see cref="PageClosed"/>, or another call to this with a newer version.
    /// </summary>
    /// <param name="renderVersion">Tells pages apart. Never used twice.</param>
    /// <param name="sameMessage">
    /// The message in the latest page is rendered again, for a change of theme or its pictures. That is not an open: focus
    /// goes back to it as it was, and one still being fetched goes on waiting. Otherwise the page goes to any Move that
    /// waits for one, whichever key asked.
    /// </param>
    public void RenderStarted(int renderVersion, bool sameMessage)
    {
        _page = new Page(renderVersion, sameMessage && _page is { } latest ? latest.Message : renderVersion);
        _pageReplaced = false;
        _pageLost = false;
        _landed = null;
        if (!sameMessage) _opening = null;
        // An open whose page is rendered again before it is ready waits for the new one.
        if (_current is { WaitsFor: FocusWait.Render } open && (!sameMessage || open.RenderVersion is not null))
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
        if (_page?.Render != renderVersion) return;
        _pageShown = _page;
        _pageReplaced = _pageEntered != _page && _entering != Pane.Body && _surface.Where == Pane.Body;
        if (_current?.RenderVersion == renderVersion) _current = _current with { WaitsFor = FocusWait.None };
        RunIfReady();
    }

    /// <summary>The page of this render will not be shown: building or loading it failed.</summary>
    public void RenderFailed(int renderVersion)
    {
        if (_page?.Render != renderVersion) return;
        _page = _pageShown;   // what was on show before it still is
        if (_entering == Pane.Body) EntryFailed(_current!);
        else if (_current?.RenderVersion == renderVersion) End(FocusOutcome.Cancelled);
        RunOrRepair("a page did not load", _pageLost ? Pane.Body : Pane.List);
    }

    /// <summary>
    /// The page of the open message has gone, with the process that showed it. Called once the message can't take focus.
    /// Focus that was in it, or comes back to it, goes to its header: a command there acts on the same message, and the
    /// list's selected row can be another one.
    /// </summary>
    public void PageLost(int renderVersion)
    {
        _pageLost = true;
        RenderFailed(renderVersion);
    }

    /// <summary>
    /// The message has closed, with its page or before it had one. Called once the message is no longer available, and
    /// before asking for the list, which the window always does. An open or an entry that was on its way ends.
    /// </summary>
    public void PageClosed()
    {
        _page = _pageShown = _pageEntered = null;
        _opening = null;
        _pageReplaced = false;
        _pageLost = false;
        if (_entering == Pane.Body || _current is { Kind: FocusRequestKind.Move, Target: Pane.Body }
                                   || _current is { WaitsFor: FocusWait.Render })
            End(FocusOutcome.Cancelled);
        RunIfReady();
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

    /// <summary>
    /// The pane did not take focus: it goes to a stand-in. Ignored for an entry that was interrupted. During the call to
    /// <see cref="IFocusSurface.Enter"/> itself, return <see cref="FocusEntry.Refused"/> instead. Also for a message that
    /// has focus but whose page never came: focus stays there, and the entry is made again when a page still on its way
    /// is ready.
    /// </summary>
    public void EntryFailed(FocusRequest entry)
    {
        if (!IsStillEntering(entry)) return;
        var after = _entering;
        if (after == Pane.Body && _surface.Where == Pane.Body)
        {
            if (_page == _pageShown || _current!.Target != Pane.Body) End(FocusOutcome.Unavailable);
            else
            {
                Interrupt();
                _current = _current with { WaitsFor = FocusWait.Render, RenderVersion = _page?.Render };
            }
            RunIfReady();
            return;
        }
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
        var where = _surface.Where;
        if (_overlays.Count > 0 && where == Pane.Nowhere) return;
        _overlays.Clear();   // one still here has closed without a word, or focus would not be in a pane
        _pageReplaced = false;
        _keyMayMoveFocus = where == Pane.Nowhere || where == _entering;
        if (!_keyMayMoveFocus) EndAll();
    }

    /// <summary>
    /// The user has moved in a way the director can't see for itself: a click in this window or its message, or a command
    /// that put focus somewhere without a request. Clicks in an open menu are not reported, so any that was open is
    /// closing.
    /// </summary>
    public void UserMoved()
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
        if (HasPendingMove) End(FocusOutcome.Superseded);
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
        if (_current?.WaitsFor == FocusWait.Activation) _current = _current with { WaitsFor = FocusWait.None };
        if (_behind?.WaitsFor == FocusWait.Activation) _behind = _behind with { WaitsFor = FocusWait.None };
        if (!IsEntering && _current is { Target: Pane.Body, WaitsFor: FocusWait.None } && _surface.Where == Pane.Body)
            _current = _current with { FocusCameBackToThePage = true };
        RunIfReady();
    }

    /// <summary>
    /// Focus is now in <paramref name="now"/>. When a key took it there, away from where a request was going, the request
    /// ends. So does an entry elsewhere when focus goes into the page: a click there is not reported as one. A change of
    /// pane that no request made and that followed no key or click is logged: something else decided it.
    /// </summary>
    public void FocusChanged(Pane now)
    {
        var wentIntoThePage = now == Pane.Body && IsEntering;
        if ((_keyMayMoveFocus || wentIntoThePage) && !_calling && now != Pane.Nowhere && now != _entering)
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
        if (NotNeeded(request) is { } outcome)
        {
            Finish(request, outcome);
            return;
        }
        if (_current is { } stronger && stronger.Kind > request.Kind)
        {
            EndBehind(FocusOutcome.Superseded);
            _behind = request;
            return;
        }

        Interrupt();
        var replaced = _current;
        _current = request;
        if (replaced is { Kind: FocusRequestKind.Return } && request.Kind == FocusRequestKind.Move) _behind = replaced;
        else if (replaced is not null) Finish(replaced, FocusOutcome.Superseded);
        RunIfReady();
    }

    /// <summary>How a request ends as soon as it is made, when what there is already covers it. Null when it goes on.</summary>
    private FocusOutcome? NotNeeded(FocusRequest request)
    {
        var isMove = request.Kind == FocusRequestKind.Move;
        // Being in the pane, or on the way to it, does not cover one for a place in it.
        var atOnce = request is { WaitsFor: FocusWait.None, At: null };
        if (_current is not { } current)
            return !isMove && atOnce && IsBackIn(request.Target) ? FocusOutcome.Merged : null;

        // On its way there already.
        if (atOnce && request.Target == _entering) return FocusOutcome.Merged;
        // A folder being opened from a message's tab changes the tab too. The folder's rows are what the list waits for.
        if (isMove && request is { WaitsFor: FocusWait.List, At: null }
            && current is { Kind: FocusRequestKind.Move, WaitsFor: FocusWait.List }) return FocusOutcome.Merged;
        // Something that can't be done does not stop a message being opened, or an entry.
        if (atOnce && isMove && (IsEntering || current.Kind == FocusRequestKind.Move)
            && !_surface.IsAvailable(request.Target) && !IsOnItsWay(request.Target)) return FocusOutcome.Unavailable;
        // Only a Return waits behind something stronger.
        if (request.Kind == FocusRequestKind.Repair && current.Kind > request.Kind) return FocusOutcome.Superseded;
        return !isMove && request.At is null && (StandsFor(current) || StandsFor(_behind)) ? FocusOutcome.Merged : null;

        bool StandsFor(FocusRequest? waiting) => waiting?.Kind == request.Kind && waiting.Target == request.Target;
    }

    /// <summary>
    /// The message can't take focus yet, but its page is on its way: a request for it waits, and does not go to a
    /// stand-in. A message window that is left during its first load and come back to has nothing else to show.
    /// </summary>
    private bool IsOnItsWay(Pane pane) => pane == Pane.Body && IsMessageOnItsWay;

    /// <summary>
    /// A message is loading and there is nothing to go into yet: no message can take focus, or the one that can is new and
    /// its page is still blank. One being rendered again can be gone into meanwhile.
    /// </summary>
    public bool IsMessageOnItsWay =>
        _page?.Message != _pageShown?.Message
        || ((_opening is not null || _page != _pageShown) && !_surface.IsAvailable(Pane.Body));

    /// <summary>A request to go to <paramref name="pane"/> is waiting or being entered.</summary>
    public bool IsGoingTo(Pane pane) => _current?.Target == pane;

    /// <summary>
    /// Focus has just been put back for <paramref name="target"/>, and nothing has happened since: a second Return
    /// would have it read twice.
    /// </summary>
    private bool IsBackIn(Pane target) =>
        _landed is { } landed && landed.Asked == target
        && _surface.IsActive && _surface.IsAvailable(landed.Went) && _surface.Where == landed.Went;

    // ── Running it ──────────────────────────────────────────────────────────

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
            var heldBy = !_surface.IsActive ? "the window is not active"
                : _overlays.Count > 0 ? "a menu or the palette is open"
                : IsOnItsWay(request.Target) ? "the message is loading" : null;
            if (heldBy is not null)
            {
                Log($"held, {heldBy}", request);
                return;
            }
            if (IsThereAlready(request)) End(FocusOutcome.AlreadyThere);
            else EnterFirstOf(request, PanesFor(request));
        }
    }

    private void RunOrRepair(string reason, Pane target = Pane.List)
    {
        RunIfReady();
        if (_current is null && _surface.Where == Pane.Nowhere) Request(target, FocusRequestKind.Repair, reason);
    }

    /// <summary>
    /// A Repair has nothing to do once focus is somewhere, unless it is for a row of the pane focus is in. Going to the message from the message would send some
    /// screen readers back to its top, unless its page is one that focus has not really been in. A Move enters any other
    /// pane again, which is how Ctrl+0 goes to the first button. A Return does not, because Windows may have put focus
    /// back in the right field already, unless it is for one place there. The message is the exception: its page has to
    /// report its focus again (#1408).
    /// </summary>
    private bool IsThereAlready(FocusRequest request) => request.Kind switch
    {
        FocusRequestKind.Repair => _surface.Where is var where && where != Pane.Nowhere
                                   && (request.At is null || where != request.Target),
        FocusRequestKind.Return => request is { At: null, Target: not Pane.Body } && _surface.Where == request.Target,
        _                       => request is { Target: Pane.Body, RenderVersion: null } && _surface.Where == Pane.Body
                                   && _page == _pageEntered,
    };

    private IEnumerable<Pane> PanesFor(FocusRequest request) =>
        (_pageLost && request.Target == Pane.Body ? StandInsForALostPage : StandIns).Where(p => p != request.Target).Prepend(request.Target);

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

            // A message focus has not been in yet is entered as a new one, whoever asks. So is one being rendered again:
            // the page on show is about to go, with whatever was asked of it.
            if (pane == Pane.Body && (_page?.Message != _pageEntered?.Message || _page != _pageShown))
                request = request with { RenderVersion = _page?.Render };
            request = request with { Attempt = request.Attempt + 1 };
            _current = request;
            _entering = pane;
            if (pane == Pane.Body) _pageReplaced = false;
            var entry = CallEnter(pane, request);
            // It was replaced, interrupted or reported from inside the call.
            if (!IsStillEntering(request)) return;
            if (entry == FocusEntry.Landed) Landed();
            if (entry != FocusEntry.Refused) return;
            _entering = null;
        }
        End(FocusOutcome.Unavailable);
    }

    private FocusEntry CallEnter(Pane pane, FocusRequest request)
    {
        _calling = true;
        try
        {
            return _surface.Enter(pane, request);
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
        _current = _current! with { Attempt = _current.Attempt + 1, FocusCameBackToThePage = false };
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

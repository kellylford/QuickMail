using System;
using QuickMail.ViewModels;

namespace QuickMail.Helpers;

/// <summary>Where the user was, and what they were on.</summary>
/// <param name="Target">
/// What a message command acts on from there, as it was then. Null for a key, and on the toolbar, which act on what is
/// there as the key or the button is pressed.
/// </param>
internal sealed record UsersPlace(Pane Pane, MessageTarget? Target = null);

/// <summary>
/// Where the user was when they went into a menu, the toolbar or the palette: where focus goes back to, and what the
/// command they choose acts on (#1278, #1555). Neither live nor logical focus says so by the time the command runs: a
/// message body takes focus without WPF moving its logical focus, which can still name a folder the user left long ago.
/// And a message can arrive meanwhile and cover the row they were on. So both are recorded as they go into a menu. The
/// toolbar stays open while the user acts on one row after another, so only where they came from is recorded there, and
/// what they are on as they open a menu from it.
/// </summary>
internal sealed class CommandOrigin
{
    // Until focus is given back.
    private UsersPlace? _before;
    // Until the command that was chosen is over, which is later.
    private UsersPlace? _asked;
    // While a command run by a key or the palette is starting, which knows its own place.
    private UsersPlace? _running;
    private int _visit;

    /// <summary>Whether focus is in a menu or the toolbar, as last reported.</summary>
    public bool InBar { get; private set; }

    /// <summary>Where the command being run, or about to be, was asked for; null when none is.</summary>
    public UsersPlace? Current => _running ?? _asked;

    /// <summary>
    /// Where focus goes back to from the menu or the toolbar the user is in: the pane before both, when a toolbar button
    /// opened the menu. Null when they are in neither, or have been taken back.
    /// </summary>
    public Pane? PaneBefore => _before?.Pane;

    /// <summary>
    /// The pane the user was in last, not counting those they only pass through: the status bar, the toolbar and the menus.
    /// From the status bar they are still in the message, if that is what they were in (#1469).
    /// </summary>
    public Pane LastIn { get; private set; } = Pane.Nowhere;

    public bool WasLastInTheMessage => LastIn is Pane.Body or Pane.Header;

    /// <summary>Focus landed in, or is leaving, <paramref name="pane"/>, which is not one only passed through.</summary>
    public void WasIn(Pane pane) => LastIn = pane;

    /// <summary>The message was closed, so nobody is in it.</summary>
    public void MessageClosed()
    {
        if (WasLastInTheMessage) LastIn = Pane.Nowhere;
    }

    /// <summary>Focus landed in a menu or the toolbar.</summary>
    /// <param name="from">
    /// The pane focus was in. Nowhere or the toolbar when it was in one already, or the window is active again. Neither is a
    /// new visit, and the record stays.
    /// </param>
    /// <param name="isMenu">It was a menu.</param>
    /// <param name="targetFrom">What a command acts on from a pane.</param>
    public void EnteredBar(Pane from, bool isMenu, Func<Pane, MessageTarget> targetFrom)
    {
        ArgumentNullException.ThrowIfNull(targetFrom);
        if (_before is null || from is not (Pane.Nowhere or Pane.Toolbar)) _before = new UsersPlace(from);
        if (!isMenu) _before = _before with { Target = null };
        else if (_before.Target is null) _before = _before with { Target = targetFrom(_before.Pane) };
        _asked = _before;
        InBar = true;
        _visit++;
    }

    /// <summary>
    /// Focus landed outside a menu or the toolbar. The command has still to run, so what it was asked for from stays: when
    /// this returns a visit, pass it to <see cref="Forget"/> once it has.
    /// </summary>
    public int? LeftBar()
    {
        if (!InBar) return null;
        InBar = false;
        return _visit;
    }

    /// <summary>Focus has been given back, or has gone somewhere else for good.</summary>
    public void GaveBack() => _before = null;

    /// <summary>The command chosen on <paramref name="visit"/> has run, unless a menu or the toolbar has been entered since.</summary>
    public void Forget(int visit)
    {
        if (visit == _visit) _asked = null;
    }

    /// <summary>
    /// A key was pressed outside the menus and the toolbar. A command chosen there has run by now, as it goes ahead of any
    /// key, and this key acts on what is there as it is pressed. <see cref="Forget"/> comes behind keys that were waiting.
    /// </summary>
    public void KeyPressedOutside() => _asked = null;

    /// <summary>Runs a command asked for at <paramref name="place"/>, by a key or from the palette.</summary>
    public void Run(UsersPlace place, Action command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var outer = _running;
        _running = place;
        try { command(); }
        finally { _running = outer; }
    }
}

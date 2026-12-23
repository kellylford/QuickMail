using System;

namespace QuickMail.Helpers;

/// <summary>Where the user was, as far as a command that can act on the folder tree is concerned.</summary>
public enum FocusPlace
{
    /// <summary>Anywhere else, or not known. Never read as the folder tree.</summary>
    Elsewhere,
    FolderTree,
    MessageBody,
}

/// <summary>
/// Where the user was when they asked for a command (#1278). A menu, the toolbar and the command
/// palette borrow keyboard focus, and WPF gives it back before the command runs, to the element the
/// window's logical focus names. That can be a folder tree item the user left long ago: a message body
/// takes focus without WPF moving its logical focus. So neither live nor logical focus says, by then,
/// where the user was. This is recorded from where real focus was when they went in, and kept until
/// the command has run.
/// </summary>
public sealed class CommandOrigin
{
    // From going into a menu or the toolbar until the command it ran is over.
    private FocusPlace? _borrowed;
    // While a command run by a key or the palette is starting, which knows its own place.
    private FocusPlace? _running;
    private int _visit;

    /// <summary>Whether focus is in a menu or the toolbar, as last reported.</summary>
    public bool InBar { get; private set; }

    /// <summary>Where the command being run, or about to be, was asked for; null when none is.</summary>
    public FocusPlace? Current => _running ?? _borrowed;

    /// <summary>Focus landed in a menu or the toolbar.</summary>
    /// <param name="from">Where real focus was before.</param>
    /// <param name="fromBar">Focus was already in one: moving about inside keeps the record.</param>
    public void EnteredBar(FocusPlace from, bool fromBar)
    {
        if (!(InBar && fromBar)) _borrowed = from;
        InBar = true;
        _visit++;
    }

    /// <summary>
    /// Focus landed outside a menu or the toolbar. The record stays, since the command has still to
    /// run: when this returns a visit, pass it to <see cref="Forget"/> once it has.
    /// </summary>
    public int? LeftBar()
    {
        if (!InBar) return null;
        InBar = false;
        return _visit;
    }

    /// <summary>Drops the record of <paramref name="visit"/>, unless a menu or the toolbar has been entered since.</summary>
    public void Forget(int visit)
    {
        if (visit == _visit) _borrowed = null;
    }

    /// <summary>Runs a command asked for at <paramref name="place"/>, by a key or from the palette.</summary>
    public void Run(FocusPlace place, Action command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var outer = _running;
        _running = place;
        try { command(); }
        finally { _running = outer; }
    }
}

using System.Collections.Generic;
using QuickMail.ViewModels;

namespace QuickMail.Helpers;

/// <summary>
/// When the main window shows the error boxes for email files that could not be opened
/// (<see cref="EmailFileOpenFailure"/>). Pure decisions, no WPF, so each case is unit-tested; MainWindow
/// only shows what this hands it.
///
/// <list type="bullet">
/// <item>A request's failures come in together, once every file of it has been tried, so a box never
/// comes before the request has decided whether the main window comes forward.</item>
/// <item>When none of the request's files opened, the main window has come forward and the boxes wait for
/// its startup focus, and come before its startup dialogs (Add Account, the update notice): a box opened
/// inside one of those would talk over it and hand focus back to it, not to a message.</item>
/// <item>When some opened, nothing is waited for: the user is in the file's window, and the box is shown
/// there at once, not seconds later when the main window's load happens to finish.</item>
/// <item>One box at a time. A request that fails while a box is up is queued, and shown when it closes.</item>
/// </list>
/// </summary>
public sealed class EmailFileFailureQueue
{
    private readonly List<EmailFileOpenFailure> _pending = [];
    private bool _startupWorkStarted;
    private bool _showing;

    /// <summary>How many boxes are waiting. For tests.</summary>
    public int Pending => _pending.Count;

    /// <summary>
    /// Adds one request's failures. True when the boxes are due now: show them (<see cref="TryBeginShowing"/>).
    /// False when they wait for the startup work (<see cref="StartupWorkStarting"/>) or for the box already up.
    /// </summary>
    public bool Add(IEnumerable<EmailFileOpenFailure> failures, bool anyOpened)
    {
        foreach (var failure in failures)
        {
            // Records compare by value: a file asked for twice is said once.
            if (!_pending.Contains(failure)) _pending.Add(failure);
        }
        return _pending.Count > 0 && !_showing && (anyOpened || _startupWorkStarted);
    }

    /// <summary>
    /// The main window's startup work is about to run its dialogs, its focus already on the message list.
    /// True when boxes are waiting for it: show them first.
    /// </summary>
    public bool StartupWorkStarting()
    {
        _startupWorkStarted = true;
        return _pending.Count > 0 && !_showing;
    }

    /// <summary>True when the caller is to show the waiting boxes now; false if there are none or a box is up.</summary>
    public bool TryBeginShowing()
    {
        if (_showing || _pending.Count == 0) return false;
        _showing = true;
        return true;
    }

    /// <summary>The next box to show, while showing; null when there are no more, which ends the showing.</summary>
    public EmailFileOpenFailure? TakeNext()
    {
        if (!_showing) return null;
        if (_pending.Count == 0)
        {
            _showing = false;
            return null;
        }
        var next = _pending[0];
        _pending.RemoveAt(0);
        return next;
    }

    /// <summary>Ends the showing early (a box failed to show); what is left waits for the next request.</summary>
    public void EndShowing() => _showing = false;
}

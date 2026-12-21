namespace QuickMail.Helpers;

/// <summary>The places F6 and Shift+F6 move between in the new message window (#1304).</summary>
public enum ComposeFocusStop
{
    /// <summary>From, To, Cc, Bcc and Subject (and the attachments below them).</summary>
    Header,
    /// <summary>The formatting toolbar, shown in HTML mode only.</summary>
    Toolbar,
    /// <summary>The message body, plain or rich.</summary>
    Body,
    /// <summary>The bottom row: Send and the other buttons, and the Compose mode box.</summary>
    Buttons,
}

/// <summary>
/// The order of the new message window's F6 stops, kept apart from the window so it can be tested
/// without one. Stops that are not shown are skipped.
/// </summary>
internal static class ComposeFocusCycle
{
    private static readonly ComposeFocusStop[] Order =
        [ComposeFocusStop.Header, ComposeFocusStop.Toolbar, ComposeFocusStop.Body, ComposeFocusStop.Buttons];

    /// <summary>
    /// The stop after <paramref name="current"/> (before it with <paramref name="forward"/> false),
    /// wrapping around. With focus in none of them (<paramref name="current"/> null), F6 goes to the
    /// first stop and Shift+F6 to the last.
    /// </summary>
    public static ComposeFocusStop Next(ComposeFocusStop? current, bool forward, bool toolbarShown)
    {
        var stops = toolbarShown ? Order : Order.Where(s => s != ComposeFocusStop.Toolbar).ToArray();
        var at = current is { } c ? Array.IndexOf(stops, c) : -1;
        if (at < 0)
            return forward ? stops[0] : stops[^1];
        return stops[(at + (forward ? 1 : stops.Length - 1)) % stops.Length];
    }
}

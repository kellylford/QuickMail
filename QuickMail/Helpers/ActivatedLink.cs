using System;

namespace QuickMail.Helpers;

/// <summary>
/// What a link the user activated in a message is: one of QuickMail's own actions (an invitation's
/// Accept, Tentative or Decline, a <c>quickmail:</c> link) or a link to open. Enter and Ctrl+click
/// (a new-window request) both decide it here, so they cannot differ: Ctrl+click on Accept used to
/// go to the link path, which cannot open it, and said "Could not open the link." (#1196 review).
/// </summary>
public static class ActivatedLink
{
    /// <summary>
    /// Hands <paramref name="uri"/> to <paramref name="quickMailAction"/> if it is one of QuickMail's
    /// own actions, else to <paramref name="link"/> with the render token of the page it was in.
    /// </summary>
    public static void Open(string uri, string? token, Action<string> quickMailAction, Action<string, string?> link)
    {
        ArgumentNullException.ThrowIfNull(quickMailAction);
        Open(uri, token, (action, _) => quickMailAction(action), link);
    }

    /// <summary>
    /// The same, for a window whose page can still be the message before's. Its own actions are given the page's render
    /// token too, so that an Accept pressed in one invitation doesn't answer another.
    /// </summary>
    public static void Open(string uri, string? token, Action<string, string?> quickMailAction, Action<string, string?> link)
    {
        ArgumentNullException.ThrowIfNull(uri);
        ArgumentNullException.ThrowIfNull(quickMailAction);
        ArgumentNullException.ThrowIfNull(link);

        if (uri.StartsWith("quickmail:", StringComparison.OrdinalIgnoreCase))
            quickMailAction(uri, token);
        else
            link(uri, token);
    }
}

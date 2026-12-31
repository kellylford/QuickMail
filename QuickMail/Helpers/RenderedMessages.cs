using System;
using System.Collections.Generic;
using QuickMail.Models;

namespace QuickMail.Helpers;

/// <summary>
/// Which message each page a message surface has shown belongs to, by the page's render token
/// (<see cref="MessageBodyHtmlBuilder.WithRenderToken"/>). A link reports the token of the page it
/// was in, so its new message is sent from that message's account however the loads were timed: a
/// link in a page still on screen while the next one loads, or in a page that loaded late or not
/// at all, still names its own message (#1196 review). Filled in
/// <see cref="Views.MessageBodyNavigation.Navigate"/>; bounded, since only the latest few pages can
/// still be on screen.
/// </summary>
public sealed class RenderedMessages
{
    /// <summary>How many pages are remembered; the oldest is forgotten first.</summary>
    public const int Capacity = 16;

    private readonly Dictionary<string, MailMessageSummary> _byToken = new(StringComparer.Ordinal);
    private readonly Queue<string> _order = new();

    /// <summary>Records that the page with render token <paramref name="token"/> shows <paramref name="message"/>.</summary>
    public void Add(string token, MailMessageSummary message)
    {
        ArgumentNullException.ThrowIfNull(token);
        ArgumentNullException.ThrowIfNull(message);
        if (!_byToken.ContainsKey(token))
        {
            _order.Enqueue(token);
            while (_order.Count > Capacity) _byToken.Remove(_order.Dequeue());
        }
        // Only what choosing a sending account needs, so a closed message's body is not kept alive.
        _byToken[token] = ShownMessage.Of(message);
    }

    /// <summary>The message the page with render token <paramref name="token"/> shows, or null if it is unknown.</summary>
    public MailMessageSummary? Find(string? token) =>
        token is not null && _byToken.TryGetValue(token, out var message) ? message : null;

    /// <summary>
    /// Whether the page with render token <paramref name="token"/> shows <paramref name="message"/>. A link in the page
    /// before it can arrive once another message is on show, and one that acts on the message must not act on that one.
    /// </summary>
    public bool IsPageOf(string? token, MailMessageSummary? message) =>
        message is not null && Find(token) is { } shown
        && shown.MessageId == message.MessageId && shown.AccountId == message.AccountId && shown.FolderName == message.FolderName;
}

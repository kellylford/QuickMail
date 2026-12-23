using System;
using System.Collections.Generic;

namespace QuickMail.Services;

/// <summary>
/// Some messages of a batch were marked read or unread on the server and these were not (#1416). When none
/// were, the server's own error is thrown instead.
/// </summary>
public sealed class MarksNotSentException(IReadOnlyList<string> messageIds, Exception firstError)
    : Exception($"{messageIds.Count} message(s) could not be marked: {firstError.Message}", firstError)
{
    public IReadOnlyList<string> MessageIds { get; } = messageIds;
}

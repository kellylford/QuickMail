using System.Collections.Generic;
using System.Linq;
using QuickMail.Helpers;
using QuickMail.Models;

namespace QuickMail.ViewModels;

/// <summary>Messages that are about to leave the list. See <see cref="MainViewModel.MessagesLeaving"/>.</summary>
/// <param name="Messages">Not all of them need have a row there.</param>
/// <param name="ClosesPage">The message on show is one of them, and closes with them.</param>
public sealed record LeavingMessages(IReadOnlyList<MailMessageSummary> Messages, bool ClosesPage)
{
    /// <summary>Whether the row of someone in the list goes. No row of the calendar's does: its own are not mail.</summary>
    /// <param name="selected">The selected message.</param>
    /// <param name="focused">What the row with focus shows, a message or a group. Null when focus is on none.</param>
    /// <param name="isOnTheListItself">Focus is on the list and not on a row, as when nothing is selected.</param>
    public bool TakeTheUsersRow(MailMessageSummary? selected, object? focused, bool isOnTheListItself, bool isCalendar)
    {
        if (isCalendar) return false;
        if (selected is null ? isOnTheListItself : Messages.Contains(selected)) return true;
        return focused is MailMessageSummary message ? Messages.Contains(message)
            : GroupedPlace.MessagesOf(focused) is { Count: > 0 } group && group.All(Messages.Contains);
    }
}

/// <summary>What the user hears of the row that follows messages that have left the list.</summary>
public enum NextRow
{
    /// <summary>Nothing: they are somewhere else, and stay there.</summary>
    NotRead,
    /// <summary>Nothing yet. It is selected, and read when they go to the list.</summary>
    Selected,
    /// <summary>It is being read, or is the selected row of a window they are to come back to.</summary>
    Read,
    /// <summary>Where they land is read soon: once the groups are made again, a menu has closed, or they are back in this window.</summary>
    ReadSoon,
}

using System;
using System.Collections.Generic;
using QuickMail.Models;

namespace QuickMail.Views;

/// <summary>
/// What Mark as Read and Mark as Unread act on (#1416). Worked out from where focus is when the key is
/// pressed, or was when the menu bar or the Command Palette opened: both take focus, so by the time a
/// command is chosen there the window can no longer tell the open message from the list.
/// </summary>
/// <param name="Messages">The messages to mark.</param>
/// <param name="FolderTreeFocused">Focus is in the folder tree. With no message to mark, Mark as Read then
/// marks everything in the folder. Mark as Unread never does: which of its messages had been read could
/// not be got back.</param>
internal sealed record ReadStateTarget(IReadOnlyList<MailMessageSummary> Messages, bool FolderTreeFocused)
{
    /// <summary>
    /// The open message when the user is in it, whatever is selected in the list behind it; else a selected
    /// group's messages; else every selected message.
    /// </summary>
    public static ReadStateTarget Choose(
        MailMessageSummary? openMessage, IReadOnlyList<MailMessageSummary>? selectedGroup,
        Func<IReadOnlyList<MailMessageSummary>> selectedMessages, bool folderTreeFocused) =>
        new(openMessage is not null ? [openMessage] : selectedGroup ?? selectedMessages(), folderTreeFocused);

    /// <summary>What Mark as Read marks.</summary>
    public IReadOnlyList<MailMessageSummary> ForMarkAsRead(IReadOnlyList<MailMessageSummary> wholeFolder) =>
        Messages.Count == 0 && FolderTreeFocused ? wholeFolder : Messages;
}

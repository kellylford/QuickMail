using System.Collections.Generic;
using QuickMail.Models;
using QuickMail.Resources;

namespace QuickMail.ViewModels;

/// <summary>
/// What a message command acts on (#1416, #1469): the message being read, or what is selected in the list.
/// See <see cref="MainViewModel.MessageTargetFor"/> for the rule.
/// </summary>
/// <param name="Messages">The messages, newest first for a group. Empty when there is nothing to act on.</param>
/// <param name="FolderTreeFocused">The user is in the folder tree. With no message to mark, Mark as Read then
/// marks everything in the folder. Mark as Unread never does: which of its messages had been read could
/// not be got back.</param>
/// <param name="IsOpenMessage">It is the message being read, not what is selected in the list.</param>
internal sealed record MessageTarget(
    IReadOnlyList<MailMessageSummary> Messages, bool FolderTreeFocused, bool IsOpenMessage = false)
{
    /// <summary>Said by a command that has nothing to act on until the message the user asked for has come.</summary>
    internal static string StillLoading => Strings.MainWindow_MessageStillLoading;

    /// <summary>The group header selected in a grouped view, when that is what <see cref="Messages"/> came from.</summary>
    public object? Group { get; init; }

    /// <summary>Something is selected, but the calendar is showing in place of the list (#1014).</summary>
    public bool HiddenByCalendar { get; init; }

    /// <summary>The message a command that takes only one acts on: in a group, the newest; with several
    /// selected, the list's current one.</summary>
    public MailMessageSummary? One
    {
        get => _one ?? (Messages.Count > 0 ? Messages[0] : null);
        init => _one = value;
    }
    private readonly MailMessageSummary? _one;

    /// <summary>The subject whose conversation Watch Conversation acts on. A From or To group spans many
    /// conversations, so its header is not one.</summary>
    public string? WatchSubject => Group switch
    {
        null                           => One?.Subject,
        ConversationGroup conversation => conversation.NormalizedSubject,
        _                              => null,
    };

    /// <summary>What Mark as Read marks.</summary>
    public IReadOnlyList<MailMessageSummary> ForMarkAsRead(IReadOnlyList<MailMessageSummary> wholeFolder) =>
        Messages.Count == 0 && FolderTreeFocused ? wholeFolder : Messages;
}

using System.Collections.Generic;
using QuickMail.Models;
using QuickMail.ViewModels;

namespace QuickMail.Tests;

internal static class MessageTargetTestExtensions
{
    /// <summary>
    /// Says a group header is selected, as the window does for the view model. Empty means none is: what is
    /// selected is then the selected message.
    /// </summary>
    public static void SelectGroup(this MainViewModel vm, IReadOnlyList<MailMessageSummary> messages, object? header = null) =>
        vm.MessageTargetResolver = messages.Count == 0 ? null : () => vm.MessageTargetFor(
            reading: false, (header ?? new ConversationGroup { Messages = messages }, messages), () => [], folderTreeFocused: false);
}

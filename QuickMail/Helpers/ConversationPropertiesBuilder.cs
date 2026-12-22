using System.Collections.Generic;
using System.Linq;
using QuickMail.Models;
using QuickMail.Resources;

namespace QuickMail.Helpers;

public static class ConversationPropertiesBuilder
{
    public static (string Title, IReadOnlyList<PropertySection> Sections)
        Build(ConversationGroup group)
    {
        var unreadCount = group.UnreadCount;

        // Each "Name <address>", as a single message's Properties shows its sender (review of #806).
        var participants = SenderList.Of(group.Messages);

        var items = new List<PropertyItem>
        {
            new(Strings.PropertiesVm_Subject,      group.SubjectDisplay),
            new(Strings.PropertiesVm_Messages,     group.Messages.Count.ToString()),
            new(Strings.PropertiesVm_Unread,       unreadCount == 0 ? Strings.PropertiesVm_None : unreadCount.ToString()),
            new(Strings.PropertiesVm_Participants, participants.Count > 0
                                    ? SenderList.Describe(participants)
                                    : Strings.PropertiesVm_NoneBracketed),
        };

        if (group.Messages.Count > 1)
        {
            var newest = group.Messages.Max(m => m.Date).ToLocalTime().ToString("f");
            var oldest = group.Messages.Min(m => m.Date).ToLocalTime().ToString("f");
            items.Add(new(Strings.PropertiesVm_Newest, newest));
            items.Add(new(Strings.PropertiesVm_Oldest, oldest));
        }
        else if (group.Messages.Count == 1)
        {
            items.Add(new(Strings.PropertiesVm_Date, group.Messages[0].Date.ToLocalTime().ToString("f")));
        }

        return (Strings.PropertiesVm_ConversationTitle, [new(Strings.PropertiesVm_SectionConversation, items)]);
    }
}

using System.Collections.Generic;
using System.Linq;
using QuickMail.Models;
using QuickMail.Resources;

namespace QuickMail.Helpers;

public static class SenderGroupPropertiesBuilder
{
    /// <param name="isToGroup">True when the group is from the To/Recipient view rather than the From/Sender view.</param>
    public static (string Title, IReadOnlyList<PropertySection> Sections)
        Build(SenderGroup group, bool isToGroup = false)
    {
        var role       = isToGroup ? Strings.PropertiesVm_Recipient : Strings.PropertiesVm_Sender;
        var unreadCount = group.UnreadCount;

        // A sender group is keyed on the name, so it can hold mail from several addresses under that name: a
        // forger's among them. Each is listed as "Name <address>", as a single message's Properties shows its sender
        // (review of #806). A recipient group's key is already the To text, addresses and all.
        var senders = isToGroup ? [] : SenderList.Of(group.Messages);
        var who = isToGroup ? group.SenderKey : SenderList.Describe(senders);
        if (who.Length == 0) who = group.SenderKey;

        var items = new List<PropertyItem>
        {
            new(senders.Count > 1 ? Strings.PropertiesVm_Senders : role, who),
            new(Strings.PropertiesVm_Messages, group.Messages.Count.ToString()),
            new(Strings.PropertiesVm_Unread,   unreadCount == 0 ? Strings.PropertiesVm_None : unreadCount.ToString()),
        };

        if (group.Messages.Count > 0)
        {
            items.Add(new(Strings.PropertiesVm_Latest,        group.Messages[0].Date.ToLocalTime().ToString("f")));
            items.Add(new(Strings.PropertiesVm_NewestSubject, group.Messages[0].Subject));
        }

        // Whole titles per kind rather than the role dropped into one, so each can be worded on its own.
        return isToGroup
            ? (Strings.PropertiesVm_RecipientGroupTitle, [new(Strings.PropertiesVm_SectionRecipientGroup, items)])
            : (Strings.PropertiesVm_SenderGroupTitle, [new(Strings.PropertiesVm_SectionSenderGroup, items)]);
    }
}

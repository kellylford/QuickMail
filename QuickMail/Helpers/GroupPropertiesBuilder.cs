using System;
using System.Collections.Generic;
using System.Linq;
using QuickMail.Models;
using QuickMail.Resources;

namespace QuickMail.Helpers;

public static class GroupPropertiesBuilder
{
    public static (string Title, IReadOnlyList<PropertySection> Sections)
        Build(GroupModel group, IReadOnlyList<ContactModel> members)
    {
        var details = new List<PropertyItem>
        {
            new(Strings.PropertiesVm_GroupName,       group.Name),
            new(Strings.PropertiesVm_Members,         StringsHelper.Count(group.MemberContactIds.Count,
                                        Strings.PropertiesVm_MembersValue_One, Strings.PropertiesVm_MembersValue_Other,
                                        group.ResolvedMemberCount)),
            new(Strings.PropertiesVm_MissingContacts, group.MissingContactCount.ToString()),
            new(Strings.PropertiesVm_LastUsed,        group.LastUsedTicks == 0
                                        ? Strings.PropertiesVm_Never
                                        : new DateTime(group.LastUsedTicks, DateTimeKind.Utc)
                                              .ToLocalTime().ToString("D")),
        };

        var memberItems = members
            .Select(c => new PropertyItem(
                string.IsNullOrWhiteSpace(c.DisplayName) ? c.EmailAddress : c.DisplayName,
                c.EmailAddress))
            .ToList();

        IReadOnlyList<PropertySection> sections = memberItems.Count > 0
            ? [new(Strings.PropertiesVm_SectionGroup, details), new(Strings.PropertiesVm_SectionMembers, memberItems)]
            : [new(Strings.PropertiesVm_SectionGroup, details)];

        return (Strings.PropertiesVm_GroupTitle, sections);
    }
}

using System;
using System.Collections.Generic;
using QuickMail.Models;
using QuickMail.Resources;

namespace QuickMail.Helpers;

public static class ContactPropertiesBuilder
{
    public static (string Title, IReadOnlyList<PropertySection> Sections)
        Build(ContactModel contact, IReadOnlyList<string> groupNames)
    {
        var details = new List<PropertyItem>
        {
            new(Strings.PropertiesVm_DisplayName,  NoneIfBlank(contact.DisplayName)),
            new(Strings.PropertiesVm_EmailAddress, contact.EmailAddress),
            new(Strings.PropertiesVm_LastUsed,     contact.LastUsedTicks == 0
                                     ? Strings.PropertiesVm_Never
                                     : new DateTime(contact.LastUsedTicks, DateTimeKind.Utc)
                                           .ToLocalTime().ToString("D")),
            new(Strings.PropertiesVm_Groups,       groupNames.Count == 0
                                     ? Strings.PropertiesVm_NoGroups
                                     : string.Join(", ", groupNames)),
        };
        return (Strings.PropertiesVm_ContactTitle, [new(Strings.PropertiesVm_SectionContact, details)]);
    }

    private static string NoneIfBlank(string? s) =>
        string.IsNullOrWhiteSpace(s) ? Strings.PropertiesVm_NoneBracketed : s;
}

// Deviation from spec: AttachmentModel uses FileSize (not Size) and does not carry
// Encoding, ContentId, or IsInline fields — those rows are omitted.

using System.Collections.Generic;
using QuickMail.Models;
using QuickMail.Resources;

namespace QuickMail.Helpers;

public static class AttachmentPropertiesBuilder
{
    public static (string Title, IReadOnlyList<PropertySection> Sections)
        Build(AttachmentModel attachment)
    {
        var items = new List<PropertyItem>
        {
            new(Strings.PropertiesVm_FileName,  NoneIfBlank(attachment.FileName)),
            new(Strings.PropertiesVm_MimeType,  attachment.ContentType),
            new(Strings.PropertiesVm_Size,      FormatBytes(attachment.FileSize)),
        };
        return (Strings.PropertiesVm_AttachmentTitle, [new(Strings.PropertiesVm_SectionFile, items)]);
    }

    private static string NoneIfBlank(string? s) =>
        string.IsNullOrWhiteSpace(s) ? Strings.PropertiesVm_Unnamed : s;

    private static string FormatBytes(long bytes) => bytes switch
    {
        <= 0          => Strings.PropertiesVm_Unknown,
        < 1024        => StringsHelper.Format(Strings.PropertiesVm_SizeBytes, bytes),
        < 1024 * 1024 => StringsHelper.Format(Strings.PropertiesVm_SizeKilobytes, bytes / 1024.0),
        _             => StringsHelper.Format(Strings.PropertiesVm_SizeMegabytes, bytes / (1024.0 * 1024)),
    };
}

// Deviation from spec: MailMessageSummary does not carry Cc, ReplyTo, MessageId, or Size.
// Those fields are on MailMessageDetail only. When detail is null the rows show "(not loaded)".
// The full header block is not here: MailMessageDetail does not carry it. Properties fetches it
// on request through IMailService.GetRawHeadersAsync (see MainViewModel.ShowPropertiesAsync).

using System.Collections.Generic;
using QuickMail.Models;
using QuickMail.Resources;

namespace QuickMail.Helpers;

public static class MessagePropertiesBuilder
{
    public static (string Title, IReadOnlyList<PropertySection> Sections)
        Build(MailMessageSummary summary, MailMessageDetail? detail, string accountName)
    {
        var headers = new List<PropertyItem>
        {
            // Detail first: the summary's From is the display name alone, which is what the message
            // list's From column wants but leaves Properties with no address to show (issue #636).
            // For a message whose body is not cached, the summary's name and address together (#803) —
            // the address stopped riding in a Microsoft row's From with #801, and an IMAP row never had it.
            new(Strings.PropertiesVm_From,      NoneIfBlank(detail is not null && !string.IsNullOrWhiteSpace(detail.From)
                                              ? detail.From : summary.FromWithAddress)),
            new(Strings.PropertiesVm_To,        NoneIfBlank(summary.To)),
            new(Strings.PropertiesVm_Cc,        detail is not null ? NoneIfBlank(detail.Cc) : Strings.PropertiesVm_NotLoaded),
            new(Strings.PropertiesVm_ReplyTo,   detail is not null ? NoneIfBlank(detail.ReplyTo) : Strings.PropertiesVm_NotLoaded),
            new(Strings.PropertiesVm_Subject,   NoneIfBlank(summary.SubjectDisplay)),
            new(Strings.PropertiesVm_Date,      summary.Date.ToLocalTime().ToString("f")),
            new(Strings.PropertiesVm_MessageId, detail is not null ? NoneIfBlank(detail.MessageId) : Strings.PropertiesVm_NotLoaded),
        };

        var storage = new List<PropertyItem>
        {
            new(Strings.PropertiesVm_Account, accountName),
            new(Strings.PropertiesVm_Folder,  summary.FolderName),
            new(Strings.PropertiesVm_ImapUid, summary.MessageId),
            new(Strings.PropertiesVm_Flag,    summary.IsFlagged ? summary.FlagLabel : Strings.PropertiesVm_None),
            new(Strings.PropertiesVm_Status,  FormatStatus(summary)),
        };

        var sections = new List<PropertySection>
        {
            new(Strings.PropertiesVm_SectionHeaders, headers),
            new(Strings.PropertiesVm_SectionStorage, storage),
        };

        if (detail is not null)
        {
            var content = BuildContentSection(detail);
            if (content.Items.Count > 0)
                sections.Add(content);
        }

        return (Strings.PropertiesVm_MessageTitle, sections);
    }

    private static PropertySection BuildContentSection(MailMessageDetail d)
    {
        var items = new List<PropertyItem>();

        items.Add(new(Strings.PropertiesVm_Format,
            d.HtmlBody.Length > 0 && d.PlainTextBody.Length > 0
                ? Strings.PropertiesVm_FormatHtmlAndText
                : d.HtmlBody.Length > 0
                    ? Strings.PropertiesVm_FormatHtml
                    : Strings.PropertiesVm_FormatText));

        if (d.Attachments.Count > 0)
            items.Add(new(Strings.PropertiesVm_Attachments,
                StringsHelper.Count(d.Attachments.Count, Strings.PropertiesVm_AttachmentCount_One, Strings.PropertiesVm_AttachmentCount_Other)));

        return new(Strings.PropertiesVm_SectionContent, items);
    }

    private static string NoneIfBlank(string? s) =>
        string.IsNullOrWhiteSpace(s) ? Strings.PropertiesVm_NoneBracketed : s;

    private static string FormatStatus(MailMessageSummary s)
    {
        var parts = new List<string>();
        if (!s.IsRead)      parts.Add(Strings.PropertiesVm_StatusUnread);
        if (s.IsReplied)    parts.Add(Strings.PropertiesVm_StatusReplied);
        if (s.IsForwarded)  parts.Add(Strings.PropertiesVm_StatusForwarded);
        return parts.Count > 0 ? string.Join(Strings.PropertiesVm_StatusSeparator, parts) : Strings.PropertiesVm_StatusRead;
    }
}

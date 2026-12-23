using System.Collections.Generic;

namespace QuickMail.Models;

public partial class MailMessageDetail : MailMessageSummary
{
    // Cc is inherited from MailMessageSummary, which carries it for a rule's "Sent to" condition.
    public string ReplyTo { get; set; } = string.Empty;

    /// <summary>
    /// Bcc recipients, where the message records them: a draft, a message in Sent, or a .eml file
    /// written to be sent (#1151). Filled from the IMAP envelope and from the parsed message (POP3 and
    /// opened files); not kept in the local cache, and empty from Graph.
    /// </summary>
    public string Bcc { get; set; } = string.Empty;
    // InternetMessageId (the RFC 5322 Message-ID, used for reply threading) is inherited from
    // MailMessageSummary, which now carries it for cross-folder duplicate collapse (issue #220).
    public string PlainTextBody { get; set; } = string.Empty;
    /// <summary>HTML body from the message, if the sender included one. Preferred over PlainTextBody for display.</summary>
    public string HtmlBody { get; set; } = string.Empty;

    /// <summary>
    /// Attachment parts of this message. Assigning this list also updates the inherited
    /// <see cref="MailMessageSummary.HasAttachments"/> flag, so a detail is never in the
    /// contradictory state of carrying attachments while reporting it has none.
    /// <para>
    /// This matters because no loader sets <c>HasAttachments</c> on a detail — IMAP, Graph and
    /// the local store all populate <c>Attachments</c> only. <c>MessageWindow</c> binds its
    /// attachment list's Visibility to <c>MessageDetail.HasAttachments</c>, so without this the
    /// list stayed collapsed in Window mode: Alt+A announced "No attachments." for a message that
    /// had them, and Shift+Tab from the body could never reach them (issue #439).
    /// </para>
    /// <para>
    /// The sync happens on assignment only. Building a detail whose attachments arrive by
    /// <c>Attachments.Add(…)</c>, or setting <c>HasAttachments</c> after this property in an object
    /// initializer, leaves the flag stale — assign the finished list instead. No current producer
    /// does either.
    /// </para>
    /// </summary>
    public List<AttachmentModel> Attachments
    {
        get => _attachments;
        set
        {
            _attachments = value ?? [];
            HasAttachments = _attachments.Count > 0;
        }
    }

    private List<AttachmentModel> _attachments = [];

    /// <summary>
    /// Pictures sent inside the message — the parts its HTML shows as <c>cid:</c> — as metadata
    /// only: each has a <see cref="AttachmentModel.ContentId"/> and a
    /// <see cref="AttachmentModel.PartSpecifier"/> for <c>DownloadAttachmentAsync</c>, and no bytes.
    /// Not attachments: they never set <see cref="MailMessageSummary.HasAttachments"/>. Filled by
    /// the IMAP and POP backends from the message structure; empty from Graph and from the local
    /// cache, where the pictures are read from the stored original instead (#729).
    /// </summary>
    public List<AttachmentModel> InlineImages { get; set; } = [];

    /// <summary>Parsed calendar invite, if this message contains a text/calendar MIME part.</summary>
    public IcsModel? CalendarInvite { get; set; }

    /// <summary>
    /// Raw ICS text from the text/calendar MIME part, persisted in the MessageDetail table
    /// so <c>LocalCacheCalendarProvider</c> can harvest events without re-fetching from IMAP.
    /// Empty string when the message has no calendar part.
    /// </summary>
    public string CalendarIcs { get; set; } = string.Empty;

    /// <summary>
    /// Compose mode stored in the X-QuickMail-Compose-Mode header when this message was saved as a
    /// QuickMail draft. PlainText for messages not authored by QuickMail or authored before 0.7.2.
    /// </summary>
    public ComposeMode DraftComposeMode { get; set; } = ComposeMode.PlainText;

    /// <summary>As the base, with the body. The attachment list is the same list: the reading pane is
    /// bound to it, and what has been downloaded into it stays.</summary>
    public override MailMessageSummary CopyAt(string folderName, string messageId)
    {
        var copy = new MailMessageDetail
        {
            AccountId = AccountId, FolderName = folderName, MessageId = messageId,
            ReplyTo = ReplyTo, Bcc = Bcc, PlainTextBody = PlainTextBody, HtmlBody = HtmlBody,
            Attachments = Attachments, InlineImages = InlineImages,
            CalendarInvite = CalendarInvite, CalendarIcs = CalendarIcs, DraftComposeMode = DraftComposeMode,
        };
        copy.TakeStateOf(this);
        return copy;
    }
}

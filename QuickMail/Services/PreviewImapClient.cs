using System;
using System.IO;
using MailKit;
using MailKit.Net.Imap;
using QuickMail.Helpers;

namespace QuickMail.Services;

/// <summary>
/// An IMAP client whose previews keep table cells apart (#1430). On a server without IMAP PREVIEW,
/// MailKit makes the preview itself from the first bytes of the body, and for an HTML-only message it
/// runs cells, rows and blocks together. This makes the preview again from the bytes MailKit has just
/// fetched, so it costs no further request.
/// </summary>
internal sealed class PreviewImapClient : ImapClient
{
    protected override ImapFolder CreateImapFolder(ImapFolderConstructorArgs args) => new PreviewImapFolder(args, this);

    private sealed class PreviewImapFolder(ImapFolderConstructorArgs args, ImapClient client) : ImapFolder(args)
    {
        // What MailKit asks for at most when it makes an HTML preview. Anything longer is a message or
        // an attachment being read, and is not kept hold of here.
        private const int MostFetchedForAPreview = 16384;

        // The part start being fetched. MailKit fills the stream and then reports the message's preview,
        // before it reads anything else. The UID is null when the server sends it after the body, which
        // is why this takes the stream here and not from CommitStream: that is called only with a UID.
        private (UniqueId? Uid, string Section, Stream Stream)? _last;

        protected override Stream CreateStream(UniqueId? uid, string section, long offset, long length)
        {
            var stream = base.CreateStream(uid, section, offset, length);
            _last = offset == 0 && length <= MostFetchedForAPreview ? (uid, section, stream) : null;
            return stream;
        }

        protected override void OnMessageSummaryFetched(IMessageSummary message)
        {
            var last = _last;
            _last = null;
            // MailKit previews the plain-text part when there is one. An empty preview is left empty:
            // the sync fills those in from the whole body. A server that has PREVIEW wrote its own, and
            // the last part fetched then has nothing to do with this message.
            if (last is { } fetched && !client.Capabilities.Contains(ImapCapability.Preview)
                && message is MessageSummary { TextBody: null, HtmlBody: { } html } summary
                && (fetched.Uid is null || fetched.Uid == summary.UniqueId) && !string.IsNullOrEmpty(summary.PreviewText)
                && string.Equals(fetched.Section, html.PartSpecifier is { Length: > 0 } part ? part : "TEXT", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    fetched.Stream.Position = 0;
                    var preview = HtmlPreview.FromPartStart(html.ContentType, html.ContentTransferEncoding, fetched.Stream);
                    if (preview.Length > 0) summary.PreviewText = preview;
                }
                catch (Exception ex)
                {
                    // MailKit's own preview stands.
                    LogService.Log($"Preview/{summary.UniqueId}", ex);
                }
            }
            base.OnMessageSummaryFetched(message);
        }
    }
}

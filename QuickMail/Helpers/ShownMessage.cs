using QuickMail.Models;

namespace QuickMail.Helpers;

/// <summary>
/// A message kept as just what choosing a sending account needs: a link in it is answered from that
/// message's account (#1196). A copy, not the message itself, so a closed message's body is not kept
/// alive for as long as a surface remembers which message a page showed.
/// </summary>
public static class ShownMessage
{
    /// <summary>The identifying fields of <paramref name="message"/>, without its body or attachments.</summary>
    public static MailMessageSummary Of(MailMessageSummary message) => new()
    {
        MessageId  = message.MessageId,
        AccountId  = message.AccountId,
        FolderName = message.FolderName,
    };
}

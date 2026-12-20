using System;
using System.IO;
using System.Text;
using MimeKit;
using MimeKit.Text;

namespace QuickMail.Services;

/// <summary>
/// Reads a message's text the way other mail programs do (#1341). A part labeled iso-8859-1 or us-ascii,
/// or a part with no label that isn't UTF-8, is read as windows-1252, following the WHATWG Encoding
/// Standard that browsers, Thunderbird and Outlook use. Mail labeled that way is very often really
/// windows-1252 (older Outlook sends it so), and read as Latin-1 its curly quotes, apostrophes, dashes
/// and euro sign became invisible C1 control characters (U+0080 to U+009F). windows-1252 agrees with
/// Latin-1 everywhere else, so correct Latin-1 mail reads the same.
/// <para>
/// Only reading changes: nothing here alters a part, so a message written back out (a POP3 download
/// stored after it is read, a saved email file) keeps its bytes. Outgoing mail is untouched.
/// </para>
/// </summary>
internal static class MimeText
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static Encoding Windows1252 => Encoding.GetEncoding(1252);

    /// <summary>The labels read as windows-1252: Latin-1's names and aliases, and US-ASCII's.</summary>
    internal static bool ReadsAsWindows1252(string? charset)
    {
        if (string.IsNullOrWhiteSpace(charset)) return false;
        switch (charset.Trim().ToLowerInvariant())
        {
            case "iso-8859-1":
            case "iso8859-1":
            case "iso_8859-1":
            case "iso_8859-1:1987":
            case "latin1":
            case "l1":
            case "cp819":
            case "ibm819":
            case "iso-ir-100":
            case "csisolatin1":
            case "us-ascii":
            case "ascii":
            case "ansi_x3.4-1968":
            case "iso646-us":
            case "us":
            case "cp367":
            case "ibm367":
            case "csascii":
                return true;
            default:
                return false;
        }
    }

    /// <summary>The part's text, read as windows-1252 where the label calls for it, else as MimeKit reads it.</summary>
    public static string Read(TextPart part)
    {
        ArgumentNullException.ThrowIfNull(part);
        var charset = part.ContentType.Charset;
        var unlabeled = string.IsNullOrWhiteSpace(charset);
        if (!unlabeled && !ReadsAsWindows1252(charset)) return part.Text ?? string.Empty;
        if (part.Content is null) return string.Empty;

        byte[] bytes;
        using (var ms = new MemoryStream())
        {
            part.Content.DecodeTo(ms);
            bytes = ms.ToArray();
        }

        if (unlabeled)
        {
            // No label: UTF-8 if the bytes are UTF-8, as MimeKit and every mail program try first.
            try { return StrictUtf8.GetString(bytes); }
            catch (DecoderFallbackException) { }
        }
        return Windows1252.GetString(bytes);
    }

    /// <summary>
    /// The message's plain-text or HTML body, as <see cref="MimeMessage.TextBody"/> or
    /// <see cref="MimeMessage.HtmlBody"/> chooses it, read with <see cref="Read"/>. When the part found
    /// here isn't provably the one MimeKit chose, MimeKit's text is returned unchanged.
    /// </summary>
    public static string? Body(MimeMessage message, TextFormat format)
    {
        ArgumentNullException.ThrowIfNull(message);
        var mimeKits = format == TextFormat.Html ? message.HtmlBody : message.TextBody;
        if (mimeKits is null) return null;

        var part = Find(message.Body, format);
        if (part is null) return mimeKits;
        // Same part only if MimeKit's own reading of it is what MimeKit returned for the message.
        if (!string.Equals(part.Text, mimeKits, StringComparison.Ordinal)) return mimeKits;
        return Read(part);
    }

    /// <summary>The body part MimeKit picks: the last match in an alternative, the root of a related, the first elsewhere.</summary>
    private static TextPart? Find(MimeEntity? entity, TextFormat format)
    {
        switch (entity)
        {
            case MultipartAlternative alternative:
                for (var i = alternative.Count - 1; i >= 0; i--)
                {
                    var found = Find(alternative[i], format);
                    if (found is not null) return found;
                }
                return null;
            case MultipartRelated related:
                return Find(related.Root, format);
            case Multipart multipart:
                foreach (var child in multipart)
                {
                    var found = Find(child, format);
                    if (found is not null) return found;
                }
                return null;
            case TextPart text when !text.IsAttachment && (format == TextFormat.Html ? text.IsHtml : text.IsPlain):
                return text;
            default:
                return null;
        }
    }
}

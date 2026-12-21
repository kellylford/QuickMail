using System;
using System.IO;
using System.Linq;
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

    /// <summary>
    /// The labels read as windows-1252: Latin-1's names and aliases, and US-ASCII's, matched however
    /// they are spelled (case, hyphens, underscores and spaces ignored, so "ISO8859_1" and WHATWG's
    /// "iso88591" count).
    /// </summary>
    internal static bool ReadsAsWindows1252(string? charset) =>
        Normalize(charset) is "iso88591" or "iso88591:1987" or "latin1" or "l1" or "cp819" or "ibm819"
            or "isoir100" or "csisolatin1" || IsAscii(charset);

    private static bool IsAscii(string? charset) =>
        Normalize(charset) is "usascii" or "ascii" or "ansix3.41968" or "iso646us" or "us" or "cp367"
            or "ibm367" or "csascii";

    private static string Normalize(string? charset) =>
        string.IsNullOrWhiteSpace(charset)
            ? string.Empty
            : charset.Trim().ToLowerInvariant().Replace("-", "", StringComparison.Ordinal)
                .Replace("_", "", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal);

    /// <summary>A label MimeKit can't resolve to an encoding, such as unknown-8bit or x-unknown.</summary>
    private static bool IsUnknown(ContentType type)
    {
        try { return type.CharsetEncoding is null; }
        catch (ArgumentException) { return true; }
        catch (NotSupportedException) { return true; }
    }

    /// <summary>
    /// The part's text, read as windows-1252 where the label calls for it, else as MimeKit reads it.
    /// No label, a label MimeKit doesn't know, or a US-ASCII label with 8-bit bytes: UTF-8 if the bytes
    /// are valid UTF-8, as every mail program tries first, else windows-1252.
    /// </summary>
    public static string Read(TextPart part)
    {
        ArgumentNullException.ThrowIfNull(part);
        var charset = part.ContentType.Charset;
        var tryUtf8 = string.IsNullOrWhiteSpace(charset) || IsAscii(charset) || IsUnknown(part.ContentType);
        if (!tryUtf8 && !ReadsAsWindows1252(charset)) return part.Text ?? string.Empty;
        if (part.Content is null) return string.Empty;

        byte[] bytes;
        using (var ms = new MemoryStream())
        {
            part.Content.DecodeTo(ms);
            bytes = ms.ToArray();
        }

        if (tryUtf8)
        {
            try { return StrictUtf8.GetString(bytes); }
            catch (DecoderFallbackException) { }
        }
        return Windows1252.GetString(bytes);
    }

    /// <summary>
    /// Text someone else already decoded as Latin-1, re-read as windows-1252: each C1 control character
    /// (U+0080 to U+009F) becomes the character that byte is in windows-1252, so U+0093 becomes a left
    /// curly quote and U+0080 the euro sign. Latin-1 and windows-1252 differ only in those 32 bytes, so
    /// this is the same result as decoding the original bytes as windows-1252. Correct text has no C1
    /// characters, so anything else passes through unchanged. Used for the message list's preview, which
    /// MailKit (or a server's IMAP PREVIEW) decodes itself and <see cref="Read"/> never sees.
    /// </summary>
    public static string RepairC1(string? text)
    {
        if (string.IsNullOrEmpty(text)) return text ?? string.Empty;
        var span = text.AsSpan();
        var first = span.IndexOfAnyInRange('\u0080', '\u009F');
        if (first < 0) return text;

        var table = C1AsWindows1252.Value;
        var chars = text.ToCharArray();
        for (var i = first; i < chars.Length; i++)
        {
            if (chars[i] is >= '\u0080' and <= '\u009F') chars[i] = table[chars[i] - 0x80];
        }
        return new string(chars);
    }

    // Bytes 0x80 to 0x9F as windows-1252 reads them. The five it leaves undefined (0x81, 0x8D, 0x8F,
    // 0x90, 0x9D) stay the same C1 characters, as they do in an opened body. Built on first use, after
    // MimeParsing has registered the code pages.
    private static readonly Lazy<string> C1AsWindows1252 = new(() =>
        Windows1252.GetString(Enumerable.Range(0x80, 0x20).Select(i => (byte)i).ToArray()));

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
        // MimeKit unflows format=flowed text for TextBody (honoring DelSp); do the same to both sides.
        var flowed = format == TextFormat.Plain && part.IsFlowed();
        // Same part only if MimeKit's own reading of it is what MimeKit returned for the message.
        var theirs = flowed ? Unflow(part, part.Text ?? string.Empty) : part.Text;
        if (!string.Equals(theirs, mimeKits, StringComparison.Ordinal)) return mimeKits;
        var ours = Read(part);
        return flowed ? Unflow(part, ours) : ours;
    }

    private static bool IsFlowed(this TextPart part) =>
        string.Equals(part.ContentType.Parameters["format"], "flowed", StringComparison.OrdinalIgnoreCase);

    private static string Unflow(TextPart part, string text)
    {
        var delSp = string.Equals(part.ContentType.Parameters["delsp"], "yes", StringComparison.OrdinalIgnoreCase);
        return new FlowedToText { DeleteSpace = delSp }.Convert(text);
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

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using MimeKit;
using MimeKit.Text;
using MimeKit.Utils;
using QuickMail.Services;

namespace QuickMail.Helpers;

/// <summary>
/// The message list's preview line, from an HTML body (#1430). Text in different table cells, rows,
/// list items or blocks is separate on screen, so the preview puts a space between them: "Total" and
/// "$88.10" in two cells read "Total $88.10", not "Total$88.10". Inline tags add nothing, so a word
/// with one letter in bold stays one word.
/// </summary>
internal static partial class HtmlPreview
{
    // Every tag a browser starts a new line or cell for. Inline tags (b, i, span, a, font) are left out.
    [GeneratedRegex(
        @"</?(?:address|article|aside|blockquote|br|caption|center|dd|details|div|dl|dt|fieldset|figcaption|figure"
        + @"|footer|form|h[1-6]|header|hr|li|main|nav|ol|p|pre|section|summary|table|tbody|td|tfoot|th|thead|tr|ul)(?=[\s/>])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BlockTag();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhiteSpace();

    /// <summary>The same HTML with a space before each block or cell tag.</summary>
    internal static string SeparateBlocks(string html) => BlockTag().Replace(html, " $0");

    /// <summary>An HTML body as text for a preview. Link addresses are left out: see <see cref="HtmlStripper"/>.</summary>
    public static string ToText(string? html) =>
        HtmlStripper.ToPlainText(SeparateBlocks(html ?? string.Empty), includeLinkTargets: false);

    /// <summary>The first <paramref name="maxLines"/> lines with text in them, joined as one line.</summary>
    public static string FirstLines(string text, int maxLines) =>
        string.Join(" ", text
            .Split('\n')
            .Select(l => WhiteSpace().Replace(l, " ").Trim())
            .Where(l => l.Length > 0)
            .Take(maxLines));

    /// <summary>
    /// The preview MailKit would make from the start of an HTML part, with cells and blocks kept apart.
    /// <paramref name="content"/> is the part as sent, still transfer-encoded, and may stop anywhere.
    /// </summary>
    public static string FromPartStart(ContentType type, string? transferEncoding, Stream content)
    {
        if (string.IsNullOrEmpty(transferEncoding) || !MimeUtils.TryParse(transferEncoding, out ContentEncoding encoding))
            encoding = ContentEncoding.EightBit;
        using var decoded = new MemoryStream();
        new MimeContent(content, encoding).DecodeTo(decoded);
        decoded.SetLength(LengthOfWholeUtf8(decoded.GetBuffer().AsSpan(0, (int)decoded.Length)));
        decoded.Position = 0;

        // Read as an opened body is, so a mislabeled windows-1252 part reads the same in both (#1341).
        var part = new TextPart("html") { Content = new MimeContent(decoded) };
        if (type.Charset is { Length: > 0 } charset) part.ContentType.Charset = charset;
        return new HtmlTextPreviewer().GetPreviewText(SeparateBlocks(MimeText.Read(part)));
    }

    /// <summary>
    /// The length without a UTF-8 character cut short at the end. One would make the whole text invalid
    /// UTF-8, and a part with no charset label would then be read as windows-1252 throughout.
    /// </summary>
    private static int LengthOfWholeUtf8(ReadOnlySpan<byte> bytes)
    {
        for (var back = 1; back <= Math.Min(3, bytes.Length); back++)
        {
            var b = bytes[^back];
            if ((b & 0xC0) == 0x80) continue;   // inside a character: its first byte is further back
            var needs = b >= 0xF0 ? 4 : b >= 0xE0 ? 3 : b >= 0xC0 ? 2 : 1;
            return needs > back ? bytes.Length - back : bytes.Length;
        }
        return bytes.Length;
    }
}

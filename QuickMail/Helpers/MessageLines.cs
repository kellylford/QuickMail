using System;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace QuickMail.Helpers;

/// <summary>
/// Keeps a message's lines as its sender spaced them, on the page that shows it and in what is
/// copied from that page (#1458, #1464).
///
/// Chromium puts an empty line after every <c>&lt;p&gt;</c> in the plain text it copies, whatever
/// its margin. QuickMail, Outlook and others write each line as a <c>&lt;p&gt;</c> with no margin,
/// and an empty line as a <c>&lt;p&gt;</c> holding a line break, so one empty line was copied as
/// three, and lines sent close together came apart. The page also drops the sender's styles, so
/// those lines were shown apart too. A <c>&lt;div&gt;</c> has neither fault, and
/// <c>role="paragraph"</c> keeps it a paragraph for screen readers.
///
/// This runs before the sanitizing passes, so nothing it writes escapes them. A paragraph it
/// isn't sure of stays as it was.
/// </summary>
internal static partial class MessageLines
{
    private const int TimeoutMs = 500;

    // A whole <p>…</p> with no block inside it. One whose end tag is missing, or that a table or
    // list closes early, is left alone: as a <div> it would swallow what follows.
    [GeneratedRegex("""
        <p(?=[\s/>])(?<attributes>(?>(?:[^>"']|"[^"]*"|'[^']*')*))>
        (?<content>(?>(?:[^<]+|<(?!!--|/?(?:p|div|h[1-6]|ul|ol|li|dl|dt|dd|table|caption|colgroup|col|thead|tbody|tfoot|tr|td|th|
            blockquote|pre|hr|address|article|aside|section|header|footer|main|nav|figure|figcaption|details|summary|
            fieldset|legend|form|center|dir|menu|listing|xmp|plaintext|search|hgroup|html|head|body|
            title|style|script|svg|math|select|textarea|template|noscript|iframe|object|embed)(?=[\s/>])))*))
        </p\s*>
        """, RegexOptions.IgnoreCase | RegexOptions.IgnorePatternWhitespace | RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex SimpleParagraph();

    [GeneratedRegex("""(?:^|[\s"'/])style\s*=\s*(?:"(?<value>[^"]*)"|'(?<value>[^']*)')""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex StyleAttribute();

    [GeneratedRegex("""(?:^|[\s"'/])class\s*=\s*["']?MsoNormal(?=["'\s/]|$)""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex OutlookLine();

    // Outlook's own rule for its lines: "p.MsoNormal, li.MsoNormal, div.MsoNormal {margin:0in; …}".
    [GeneratedRegex(@"\bp\.MsoNormal\b[^{}<]*\{(?<value>[^{}]*)\}",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex OutlookRule();

    [GeneratedRegex(@"<br(?=[\s/>])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex LineBreak();

    [GeneratedRegex("<[^>]*>", RegexOptions.None, TimeoutMs)]
    private static partial Regex AnyTag();

    /// <summary>The message with each close-set or empty paragraph written as a line.</summary>
    internal static string Keep(string html)
    {
        try
        {
            string outlook = string.Join(';', OutlookRule().Matches(html).Select(m => m.Groups["value"].Value));
            return SimpleParagraph().Replace(html, paragraph =>
            {
                string attributes = paragraph.Groups["attributes"].Value;
                string content = paragraph.Groups["content"].Value;
                string style = StyleAttribute().Match(attributes).Groups["value"].Value;
                if (OutlookLine().IsMatch(attributes)) style = outlook + ";" + style;

                return HasNoSpace(style) || IsEmptyLine(content)
                    ? "<div role=\"paragraph\"" + (attributes.Length > 0 && attributes[0] == '/' ? " " : "") + attributes + ">" + content + "</div>"
                    : paragraph.Value;
            });
        }
        catch (RegexMatchTimeoutException)
        {
            return html;
        }
    }

    /// <summary>
    /// Whether the style leaves no space above or below, the later of two declarations winning.
    /// One that doesn't say has the browser's own space, and so has one this can't read.
    /// </summary>
    internal static bool HasNoSpace(string style)
    {
        string? top = null, bottom = null;
        foreach (var declaration in style.Split(';'))
        {
            int colon = declaration.IndexOf(':', StringComparison.Ordinal);
            if (colon < 0) continue;
            var sides = declaration[(colon + 1)..].Replace("!important", "", StringComparison.OrdinalIgnoreCase)
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (sides.Length == 0) continue;
            switch (declaration[..colon].Trim().ToLowerInvariant())
            {
                case "margin":
                    top = sides[0];
                    bottom = sides.Length >= 3 ? sides[2] : sides[0];
                    break;
                case "margin-top":
                    top = sides[0];
                    break;
                case "margin-bottom":
                    bottom = sides[0];
                    break;
                // Outlook's "auto" space, and space made another way.
                case "mso-margin-top-alt" or "mso-margin-bottom-alt" or "padding" or "padding-top" or "padding-bottom"
                    when !sides.All(IsZero):
                    return false;
            }
        }
        return IsZero(top) && IsZero(bottom);
    }

    // Outlook writes zero as ".0001pt".
    private static bool IsZero(string? length) =>
        length is not null
        && double.TryParse(length.TrimEnd("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ%".ToCharArray()),
            NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double n)
        && n < 0.01;

    /// <summary>Only a line break or a non-breaking space. With neither, a browser shows no line at all.</summary>
    private static bool IsEmptyLine(string content)
    {
        if (content.Contains("<img", StringComparison.OrdinalIgnoreCase)) return false;
        string text = WebUtility.HtmlDecode(AnyTag().Replace(content, string.Empty));
        return string.IsNullOrWhiteSpace(text)
            && (text.Contains('\u00A0', StringComparison.Ordinal) || LineBreak().IsMatch(content));
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using QuickMail.Services;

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
/// The styles are gone once the message is sanitized, and the sanitizing passes pair start and end
/// tags, so they must see the sender's own. So this is done in two steps: <see cref="Mark"/> notes
/// the close-set paragraphs beforehand with an attribute, and <see cref="Write"/> changes them
/// afterwards. A paragraph it isn't sure of stays as it was.
/// </summary>
internal static partial class MessageLines
{
    private const int TimeoutMs = 500;
    private const string Marker = " qm-line";

    // Each line written is a little longer than the paragraph was, and WebView2 takes no page over 2 MB.
    private const int MaxChars = 1_500_000;

    [GeneratedRegex("""<p(?=[\s/>])(?<attributes>(?>(?:[^<>"']|"[^"]*"|'[^']*')*))>""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex StartTag();

    [GeneratedRegex("""(?:^|[\s"'/])style\s*=\s*(?:"(?<value>[^"]*)"|'(?<value>[^']*)')""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex StyleAttribute();

    [GeneratedRegex("""(?:^|[\s"'/])class\s*=\s*(?:"(?<value>[^"]*)"|'(?<value>[^']*)'|(?<value>[^\s"'>]+))""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex ClassAttribute();

    [GeneratedRegex(@"<style(?=[\s>])[^>]*>(?<css>.*?)</style",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex StyleBlock();

    // Comments, the comment marks Outlook puts around its rules, and @media and the like, whose
    // rules may not apply here.
    [GeneratedRegex(@"/\*.*?\*/|<!--|-->|@[^{};]*(?:;|\{(?>(?:[^{}]|\{[^{}]*\})*)\})",
        RegexOptions.Singleline | RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex NotARule();

    [GeneratedRegex(@"(?<selectors>[^{}]+)\{(?<value>[^{}]*)\}", RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex Rule();

    // In sanitized markup, where no attribute holds "<" or ">": a whole <p>…</p> with no block
    // inside it. One whose end tag is missing, or that a table or list closes early, is left
    // alone: as a <div> it would swallow what follows.
    [GeneratedRegex("""
        <p(?<attributes>(?:[\s/][^<>]*)?)>
        (?<content>(?>(?:[^<]+|<(?!!--|/?(?:p|div|h[1-6]|ul|ol|li|dl|dt|dd|table|caption|colgroup|col|thead|tbody|tfoot|tr|td|th|
            blockquote|pre|hr|address|article|aside|section|header|footer|main|nav|figure|figcaption|details|summary|
            fieldset|legend|form|center|dir|menu|listing|xmp|plaintext|search|hgroup|html|head|body|
            title|style|script|svg|math|select|textarea|template|noscript|iframe|object|embed)(?=[\s/>])))*))
        </p>
        """, RegexOptions.IgnoreCase | RegexOptions.IgnorePatternWhitespace | RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex SimpleParagraph();

    [GeneratedRegex(@"\G\s*<p(?<attributes>(?:[\s/][^<>]*)?)>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex NextParagraph();

    [GeneratedRegex(@"(?<=<t[dh](?:\s[^<>]*)?>\s*)\G", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex StartsCell();

    [GeneratedRegex(@"\G\s*</t[dh]>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex EndsCell();

    [GeneratedRegex(@"\srole(?=[\s=]|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex OwnRole();

    [GeneratedRegex(@"(<p[^<>]*)" + Marker + ">", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex MarkedStart();

    [GeneratedRegex(@"<br(?=[\s/>])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex LineBreak();

    [GeneratedRegex("<[^>]*>", RegexOptions.None, TimeoutMs)]
    private static partial Regex AnyTag();

    /// <summary>The sender's message with an attribute on each paragraph that has no space around it.</summary>
    internal static string Mark(string html)
    {
        try
        {
            var rules = ParagraphRules(html);
            return StartTag().Replace(html, tag =>
            {
                string attributes = tag.Groups["attributes"].Value;
                string style = rules.GetValueOrDefault("", "");
                foreach (var name in ClassAttribute().Match(attributes).Groups["value"].Value
                             .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                    style += ";" + rules.GetValueOrDefault(name, "");
                style += ";" + StyleAttribute().Match(attributes).Groups["value"].Value;
                return HasNoSpace(style) ? string.Concat(tag.Value.AsSpan(0, tag.Length - 1), Marker, ">") : tag.Value;
            });
        }
        catch (RegexMatchTimeoutException)
        {
            LogService.Log("Finding a message's close-set lines timed out; they are shown with space between them.");
            return html;
        }
    }

    /// <summary>The sanitized message with each marked paragraph, and each empty one, written as a line.</summary>
    internal static string Write(string body)
    {
        try
        {
            string written = SimpleParagraph().Replace(body, paragraph =>
            {
                string attributes = paragraph.Groups["attributes"].Value;
                string content = paragraph.Groups["content"].Value;
                bool marked = attributes.EndsWith(Marker, StringComparison.Ordinal);
                if (!marked && !IsEmptyLine(content)) return paragraph.Value;
                // A paragraph the sender made something else, such as a heading, stays that.
                if (OwnRole().IsMatch(attributes)) return paragraph.Value;

                int end = paragraph.Index + paragraph.Length;
                if (marked && !IsEmptyLine(content))
                {
                    // The next paragraph's own space above it has to stay, on the page and in a copy.
                    if (NextParagraph().Match(body, end) is { Success: true } next
                        && !next.Groups["attributes"].Value.EndsWith(Marker, StringComparison.Ordinal)
                        && !(SimpleParagraph().Match(body, next.Index) is { Success: true } following
                             && following.Index < next.Index + next.Length
                             && IsEmptyLine(following.Groups["content"].Value)))
                        return paragraph.Value;
                    // Alone in a table cell, as in newsletters, its space came from the cell, and
                    // the page drops that.
                    if (StartsCell().IsMatch(body, paragraph.Index) && EndsCell().IsMatch(body, end))
                        return paragraph.Value;
                }
                if (marked) attributes = attributes[..^Marker.Length];
                return "<div role=\"paragraph\"" + attributes + ">" + content + "</div>";
            });
            return MarkedStart().Replace(written.Length <= MaxChars ? written : body, "$1>");
        }
        catch (RegexMatchTimeoutException)
        {
            LogService.Log("Writing a message's close-set lines timed out; they are shown with space between them.");
            return body;
        }
    }

    /// <summary>
    /// What the message's own style rules say about paragraphs: "" for every one, or by class, as
    /// Outlook ("p.MsoNormal"), Outlook on the web ("P") and Apple ("p.p1") write them.
    /// </summary>
    private static Dictionary<string, string> ParagraphRules(string html)
    {
        var rules = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match block in StyleBlock().Matches(html))
        {
            foreach (Match rule in Rule().Matches(NotARule().Replace(block.Groups["css"].Value, " ")))
            {
                foreach (var selector in rule.Groups["selectors"].Value.Split(','))
                {
                    string name = selector.Trim();
                    if (name.StartsWith("p.", StringComparison.OrdinalIgnoreCase)) name = name[2..];
                    else if (name.StartsWith('.')) name = name[1..];
                    else if (name.Equals("p", StringComparison.OrdinalIgnoreCase)) name = "";
                    else continue;
                    if (name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
                        rules[name] = rules.GetValueOrDefault(name, "") + ";" + rule.Groups["value"].Value;
                }
            }
        }
        return rules;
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
        string text = WebUtility.HtmlDecode(AnyTag().Replace(content, string.Empty));
        return string.IsNullOrWhiteSpace(text)
            && (text.Contains('\u00A0', StringComparison.Ordinal) || LineBreak().IsMatch(content));
    }
}

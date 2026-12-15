using System;
using System.Collections.Generic;
using System.Net;
using System.Text;

namespace QuickMail.Helpers;

/// <summary>
/// Converts HTML to readable plain text for the text/plain part of
/// multipart/alternative messages and for rich → plain mode conversion.
/// No external parser: a single forward scan that understands the bounded
/// HTML subset the compose pipeline produces (Markdig output and serialized
/// RichTextBox content), and degrades gracefully on anything else.
/// </summary>
public static class HtmlStripper
{
    /// <param name="includeLinkTargets">
    /// Whether a link whose text differs from its href is rendered as <c>text (href)</c>. True for a
    /// body conversion, where losing the destination loses the only way to reach it.
    /// <para>False for a message-list preview. A preview is one line the user reads — or hears — to
    /// decide whether to open the message, and marketing mail routinely opens with a logo wrapped in
    /// a tracking link, so the first thing in the preview becomes a hundred characters of query
    /// string. The destination is not lost: it is still in the body, where activating the link is
    /// what the user would do with it.</para>
    /// </param>
    /// <param name="labelImages">
    /// Whether a described picture reads "[Image: alt text]" rather than "[alt text]". True for the
    /// text/plain part of a message written in compose (#729), where the reader of the plain part
    /// should know a picture was there; false for received mail and previews, which keep the
    /// shorter form. A picture with empty or no alt text is left out either way.
    /// </param>
    public static string ToPlainText(string? html, bool includeLinkTargets = true, bool labelImages = false)
    {
        if (string.IsNullOrEmpty(html)) return string.Empty;

        var sb = new StringBuilder(html.Length);
        // Stack of list contexts: counter < 0 means unordered, >= 0 is the next ordinal.
        var listStack = new Stack<int>();
        int linkTextStart = -1;
        string? linkHref = null;
        // Where each written " (address)" ends, so text that follows it directly (a link touching
        // the next one) can be kept from running into the ")".
        var targetEnds = new List<int>();
        int preDepth = 0;
        // True when the last thing written was a line break written by a tag (<br />, </p>).
        bool tagBreakLast = false;
        int i = 0;

        while (i < html.Length)
        {
            var c = html[i];
            if (c != '<')
            {
                // The one source line break straight after a tag's break (<br />\n, </p>\n) is
                // markup layout, not content: outside <pre> HTML doesn't render it. Kept, every
                // <br /> became a blank line (#887). Line breaks in the text itself still pass
                // through: some HTML-only mail is plain text with blank lines between paragraphs.
                if (tagBreakLast && preDepth == 0 && c is '\n' or '\r')
                {
                    i += c == '\r' && i + 1 < html.Length && html[i + 1] == '\n' ? 2 : 1;
                    tagBreakLast = false;
                    continue;
                }
                tagBreakLast = false;
                sb.Append(c); i++; continue;
            }

            int end = html.IndexOf('>', i + 1);
            if (end < 0) { sb.Append(html, i, html.Length - i); break; }

            var tag = html.Substring(i + 1, end - i - 1);
            i = end + 1;
            int lengthBeforeTag = sb.Length;

            var isClosing = tag.StartsWith('/');
            var name = TagName(tag);

            switch (name)
            {
                case "script" or "style" or "head" when !isClosing:
                    // Skip the element's entire content.
                    var close = html.IndexOf("</" + name, i, StringComparison.OrdinalIgnoreCase);
                    if (close < 0) { i = html.Length; break; }
                    var closeEnd = html.IndexOf('>', close);
                    i = closeEnd < 0 ? html.Length : closeEnd + 1;
                    break;

                case "br":
                    sb.Append('\n');
                    break;

                case "hr":
                    AppendBlockBreak(sb);
                    sb.Append("----------\n");
                    break;

                case "p" or "div" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6"
                     or "table" or "blockquote" or "pre":
                    AppendBlockBreak(sb);
                    if (name == "pre") preDepth = isClosing ? Math.Max(0, preDepth - 1) : preDepth + 1;
                    break;

                case "tr":
                    if (isClosing) sb.Append('\n');
                    break;

                case "td" or "th":
                    if (isClosing) sb.Append('\t');
                    break;

                case "ul":
                    if (isClosing) { if (listStack.Count > 0) listStack.Pop(); AppendBlockBreak(sb); }
                    else listStack.Push(-1);
                    break;

                case "ol":
                    if (isClosing) { if (listStack.Count > 0) listStack.Pop(); AppendBlockBreak(sb); }
                    else listStack.Push(1);
                    break;

                case "li":
                    if (isClosing) break;
                    if (sb.Length > 0 && sb[^1] != '\n') sb.Append('\n');
                    if (listStack.Count > 0 && listStack.Peek() >= 0)
                    {
                        var n = listStack.Pop();
                        listStack.Push(n + 1);
                        sb.Append(n).Append(". ");
                    }
                    else
                    {
                        sb.Append("• ");
                    }
                    break;

                case "a":
                    if (!isClosing)
                    {
                        linkHref = ExtractAttribute(tag, "href");
                        linkTextStart = sb.Length;
                    }
                    else if (linkHref != null && linkTextStart >= 0)
                    {
                        var text = sb.ToString(linkTextStart, sb.Length - linkTextStart).Trim();
                        var decodedHref = WebUtility.HtmlDecode(linkHref);
                        if (includeLinkTargets
                            && decodedHref.Length > 0
                            && !decodedHref.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase)
                            && !decodedHref.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
                            && !string.Equals(text, decodedHref, StringComparison.OrdinalIgnoreCase)
                            && !string.Equals("mailto:" + text, decodedHref, StringComparison.OrdinalIgnoreCase))
                        {
                            // The link's own trailing spaces go after the address, not before it:
                            // "See the (address) map", never "See the  (address)map".
                            int textEnd = sb.Length;
                            while (textEnd > linkTextStart)
                            {
                                if (char.IsWhiteSpace(sb[textEnd - 1])) textEnd--;
                                else if (textEnd - 6 >= linkTextStart && sb.ToString(textEnd - 6, 6) == "&nbsp;") textEnd -= 6;
                                else break;
                            }
                            var trailing = sb.ToString(textEnd, sb.Length - textEnd);
                            sb.Length = textEnd;
                            sb.Append(" (").Append(decodedHref).Append(')');
                            targetEnds.Add(sb.Length);
                            sb.Append(trailing);
                        }
                        linkHref = null;
                        linkTextStart = -1;
                    }
                    break;

                case "img":
                    var alt = ExtractAttribute(tag, "alt");
                    if (!string.IsNullOrWhiteSpace(alt))
                        sb.Append(labelImages ? "[Image: " : "[").Append(WebUtility.HtmlDecode(alt)).Append(']');
                    break;
            }

            // A tag that writes nothing (</span>, </a>) leaves the flag as it was.
            if (sb.Length != lengthBeforeTag)
                tagBreakLast = sb[^1] == '\n';
        }

        // A link touching the next one ("(https://a.example)map"): a space after the ")" keeps the
        // next text out of the address, where plain-text link detection would read
        // "https://a.example)map" as one address. That detection runs to whitespace and then drops
        // trailing punctuation (MessageBodyHtmlBuilder.AutoLinkUrl), so anything else that follows
        // gets the space. Later positions first, so earlier ones hold.
        for (int t = targetEnds.Count - 1; t >= 0; t--)
        {
            int at = targetEnds[t];
            if (at < sb.Length && !char.IsWhiteSpace(sb[at])
                && !(at + 6 <= sb.Length && sb.ToString(at, 6) == "&nbsp;")   // still encoded here
                && Array.IndexOf(MessageBodyHtmlBuilder.AutoLinkTrailingPunct, sb[at]) < 0)
                sb.Insert(at, ' ');
        }

        var decoded = WebUtility.HtmlDecode(sb.ToString());
        return CollapseWhitespace(decoded);
    }

    private static string TagName(string tag)
    {
        int start = tag.StartsWith('/') ? 1 : 0;
        int end = start;
        while (end < tag.Length && (char.IsLetterOrDigit(tag[end]))) end++;
        return tag[start..end].ToLowerInvariant();
    }

    private static string? ExtractAttribute(string tag, string attribute)
    {
        var idx = tag.IndexOf(attribute + "=", StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return null;
        // Word-boundary check so e.g. data-href= doesn't match href=.
        if (idx > 0 && (char.IsLetterOrDigit(tag[idx - 1]) || tag[idx - 1] == '-')) return null;
        int v = idx + attribute.Length + 1;
        if (v >= tag.Length) return null;
        char quote = tag[v];
        if (quote is '"' or '\'')
        {
            int endQuote = tag.IndexOf(quote, v + 1);
            return endQuote < 0 ? tag[(v + 1)..] : tag[(v + 1)..endQuote];
        }
        int endSpace = tag.IndexOf(' ', v);
        return endSpace < 0 ? tag[v..] : tag[v..endSpace];
    }

    private static void AppendBlockBreak(StringBuilder sb)
    {
        if (sb.Length == 0) return;
        if (sb[^1] != '\n') { sb.Append("\n\n"); return; }
        if (sb.Length == 1 || sb[^2] != '\n') sb.Append('\n');
    }

    /// <summary>Trims each line's trailing whitespace and collapses 3+ consecutive newlines to 2.</summary>
    private static string CollapseWhitespace(string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var sb = new StringBuilder(text.Length);
        int blankRun = 0;
        foreach (var raw in lines)
        {
            var line = raw.TrimEnd();
            if (line.Length == 0)
            {
                blankRun++;
                if (blankRun > 1) continue;
            }
            else
            {
                blankRun = 0;
            }
            sb.Append(line).Append('\n');
        }
        return sb.ToString().Trim('\n');
    }
}

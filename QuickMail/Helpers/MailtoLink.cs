using System;
using System.Text;
using QuickMail.Services;

namespace QuickMail.Helpers;

/// <summary>What QuickMail takes from an email link: who to write to, and optionally a subject.</summary>
public sealed record MailtoRequest(string Address, string? Subject);

/// <summary>
/// Email links in messages. A <c>mailto:</c> link is message content, so it is opened in QuickMail's
/// own compose window and never handed to Windows: the mail program Windows has registered would
/// take every field the sender wrote into it — a cc or bcc back to the sender, the body, and in some
/// mail programs an <c>attach=</c> naming a file on this computer. Only the address and the subject
/// are taken. The subject is kept because some unsubscribe links depend on it, and it is cleaned to
/// a single short line, shown in the compose window where the user can see and change it.
/// </summary>
public static class MailtoLink
{
    /// <summary>Longest subject taken from a link.</summary>
    public const int MaxSubjectLength = 255;

    private const string Scheme = "mailto:";

    /// <summary>
    /// True when <paramref name="uri"/> is an email link, usable or not. Decided by the scheme
    /// <see cref="Uri"/> reads, which is what <see cref="ExternalUriPolicy"/> goes by, and also by the
    /// text once what <see cref="Uri"/> ignores around it is removed, for a link it cannot parse.
    /// Checking only the first characters of the raw text let " mailto:…" through as not an email
    /// link, while the allow-list, which trims it, accepted it as one and handed it to Windows whole.
    /// </summary>
    public static bool IsMailto(string? uri)
    {
        if (string.IsNullOrEmpty(uri)) return false;
        if (Uri.TryCreate(uri, UriKind.Absolute, out var parsed)
            && string.Equals(parsed.Scheme, Uri.UriSchemeMailto, StringComparison.OrdinalIgnoreCase))
            return true;
        return Trimmed(uri).StartsWith(Scheme, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The text without the spaces and control characters around it, which <see cref="Uri"/> ignores.</summary>
    private static string Trimmed(string uri)
    {
        int start = 0, end = uri.Length;
        while (start < end && IsIgnored(uri[start])) start++;
        while (end > start && IsIgnored(uri[end - 1])) end--;
        return uri[start..end];

        static bool IsIgnored(char c) => c <= ' ' || char.IsWhiteSpace(c);
    }

    /// <summary>
    /// The address and subject of an email link, or null when it is not one QuickMail can write to:
    /// another scheme, no address, an address that does not parse, or one with a line break in it.
    /// </summary>
    public static MailtoRequest? Parse(string? href)
    {
        if (!IsMailto(href) || !ExternalUriPolicy.IsAllowed(href)) return null;

        // Taken from the raw string rather than through Uri: for a mailto, .NET puts the address in
        // UserInfo and Host and leaves AbsolutePath empty, so the obvious reading is silently wrong.
        // Read without what Uri ignores around it, so " mailto:…" reads as the link Uri sees.
        var link = Trimmed(href!);
        if (!link.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase)) return null;
        var rest = link[Scheme.Length..];
        var separator = rest.IndexOf('?');
        var address = Uri.UnescapeDataString(separator >= 0 ? rest[..separator] : rest).Trim();
        var query = separator >= 0 ? rest[(separator + 1)..] : string.Empty;

        // A percent-encoded line break is a header-injection attempt; it must not reach compose.
        if (address.Length == 0 || address.Contains('\r') || address.Contains('\n')) return null;

        return new MailtoRequest(address, SubjectOf(query));
    }

    /// <summary>
    /// Opens a link the user activated in a message: an email link in QuickMail's compose window,
    /// anything else through <paramref name="openExternal"/>. An email link QuickMail cannot use
    /// goes nowhere — never on to Windows, which would take it whole. Returns whether anything opened.
    /// </summary>
    public static bool Open(string uri, Action<MailtoRequest> compose, Func<string, bool> openExternal)
    {
        ArgumentNullException.ThrowIfNull(compose);
        ArgumentNullException.ThrowIfNull(openExternal);

        if (!IsMailto(uri)) return openExternal(uri);

        if (Parse(uri) is not { } request)
        {
            LogService.Log("MailtoLink: ignored an email link with no usable address.");
            return false;
        }
        compose(request);
        return true;
    }

    /// <summary>The first <c>subject=</c> field, decoded and cleaned, or null when there is none.</summary>
    private static string? SubjectOf(string query)
    {
        foreach (var field in query.Split('&'))
        {
            var eq = field.IndexOf('=');
            var name = eq >= 0 ? field[..eq] : field;
            if (!name.Equals("subject", StringComparison.OrdinalIgnoreCase)) continue;
            // "+" stays a plus: RFC 6068 percent-encodes a space, and a mailto is not a form.
            return Clean(Uri.UnescapeDataString(eq >= 0 ? field[(eq + 1)..] : string.Empty));
        }
        return null;
    }

    /// <summary>
    /// One line: every control character and line or paragraph separator becomes a space, runs of
    /// spaces become one, and the result is cut to <see cref="MaxSubjectLength"/> without splitting
    /// a character in two.
    /// </summary>
    private static string? Clean(string subject)
    {
        var sb = new StringBuilder(Math.Min(subject.Length, MaxSubjectLength + 1));
        var pendingSpace = false;
        foreach (var c in subject)
        {
            var category = char.GetUnicodeCategory(c);
            if (char.IsWhiteSpace(c) || char.IsControl(c)
                || category is System.Globalization.UnicodeCategory.LineSeparator
                            or System.Globalization.UnicodeCategory.ParagraphSeparator)
            {
                pendingSpace = sb.Length > 0;
                continue;
            }
            if (pendingSpace) { sb.Append(' '); pendingSpace = false; }
            sb.Append(c);
            if (sb.Length >= MaxSubjectLength) break;
        }

        if (sb.Length > MaxSubjectLength) sb.Length = MaxSubjectLength;
        if (sb.Length > 0 && char.IsHighSurrogate(sb[^1])) sb.Length--;
        return sb.Length == 0 ? null : sb.ToString();
    }
}

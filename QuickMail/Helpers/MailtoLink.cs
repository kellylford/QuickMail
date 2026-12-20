using System;
using System.Collections.Generic;
using System.Text;
using QuickMail.Services;
using QuickMail.Resources;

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
    /// Longest address part a link may have, as written in the link (before decoding): room for a
    /// long list of recipients, and a bound on what message content can put in the To field.
    /// </summary>
    public const int MaxAddressLength = 2000;

    /// <summary>
    /// Longest part of a raw <c>subject=</c> field that is decoded. A firm bound on work done for a
    /// field that is cut to <see cref="MaxSubjectLength"/> characters anyway, and far beyond what a
    /// real link holds: a cap of just enough for 255 characters (about 3 KB) let a run of spaces or
    /// invisible characters, which the subject drops, push the real text past it (#1196 review).
    /// </summary>
    public const int MaxRawSubjectLength = 64 * 1024;

    /// <summary>What a link that cannot be opened reports, from Enter and from the link menu alike.</summary>
    public static string CouldNotOpenText => Strings.MarkdownPreview_CouldNotOpenLink;

    /// <summary>
    /// Reports whether a link opened, the one rule every way of opening a link follows:
    /// <see cref="CouldNotOpenText"/> when it did not, so it is never silent, and empty when it did,
    /// which retires an earlier notice.
    /// </summary>
    public static void Report(bool opened, Action<string> report)
    {
        ArgumentNullException.ThrowIfNull(report);
        report(opened ? string.Empty : CouldNotOpenText);
    }

    /// <summary>
    /// The address and subject of an email link, or null when it is not one QuickMail can write to:
    /// another scheme, no address, or anything in the address part that is not a plain address.
    /// </summary>
    public static MailtoRequest? Parse(string? href) => IsMailto(href) ? ReadMailto(href!, toFields: true) : null;

    /// <summary>
    /// The addresses in the link's address part, before the "?", without any to= field's: what New
    /// Message to This Address takes, so a to= field cannot add recipients its name does not show
    /// (#1196 review). Null when the address part has none, or holds anything but addresses.
    /// </summary>
    public static string? AddressPartOf(string? href) =>
        IsMailto(href) ? ReadMailto(href!, toFields: false)?.Address : null;

    /// <summary><see cref="Parse"/> for a link already known to be an email link.</summary>
    private static MailtoRequest? ReadMailto(string href, bool toFields = true)
    {
        // Read from the raw string, not through Uri. For a mailto, .NET puts the address in UserInfo
        // and Host and leaves AbsolutePath empty, so the obvious reading is silently wrong; and Uri
        // refuses a link with several addresses (RFC 6068 separates them with commas) outright.
        // Read without what Uri ignores around it, so " mailto:…" reads as the link Uri sees.
        var link = Trimmed(href);
        if (!link.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase)) return null;
        var rest = link[Scheme.Length..];
        // A #fragment is not part of the address or of any field, as a browser reads the link. A "#"
        // meant as text is written %23 and stays.
        var hash = rest.IndexOf('#');
        if (hash >= 0) rest = rest[..hash];
        var separator = rest.IndexOf('?');
        var rawAddress = separator >= 0 ? rest[..separator] : rest;
        var query = separator >= 0 ? rest[(separator + 1)..] : string.Empty;

        // RFC 6068 lets a to= field name recipients too, as well as or instead of the address part.
        // They are recipients the user sees in To, so they get the address part's check and its cap.
        var raw = new List<string> { rawAddress };
        if (toFields) raw.AddRange(FieldValues(query, "to"));
        var rawLength = 0;
        foreach (var r in raw) rawLength += r.Length;
        if (rawLength > MaxAddressLength) return null;

        var decoded = string.Join(",", raw.ConvertAll(Uri.UnescapeDataString));
        if (AddressesOf(decoded) is not { } address) return null;

        return new MailtoRequest(address, SubjectOf(query));
    }

    /// <summary>The raw (still encoded) values of every field named <paramref name="name"/>, any case.</summary>
    private static IEnumerable<string> FieldValues(string query, string name)
    {
        foreach (var field in query.Split('&'))
        {
            var eq = field.IndexOf('=');
            if (eq >= 0 && field[..eq].Equals(name, StringComparison.OrdinalIgnoreCase))
                yield return field[(eq + 1)..];
        }
    }

    /// <summary>
    /// The addresses, joined as QuickMail writes a list, or null unless every one is a plain address.
    /// Separated by commas, as RFC 6068 writes them, or semicolons, as some senders do; empty entries
    /// are skipped. Nothing is cleaned the way the subject is: an address with a control character, a
    /// line or paragraph separator, or a space inside it is refused, because a changed address could
    /// be someone else's. A display name (Jane &lt;jane@…&gt;) is dropped and only its address kept:
    /// the name is never used, so nothing the sender wrote in it reaches the new message. A comma or
    /// semicolon inside a quoted name is part of the name. The same address twice is kept once, as
    /// first written; the domain is compared without regard to case, the part before the @ exactly,
    /// since RFC 5321 lets the receiving server treat its case as significant.
    /// </summary>
    private static string? AddressesOf(string decoded)
    {
        if (SplitOutsideQuotes(decoded) is not { } parts) return null;
        var addresses = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var part in parts)
        {
            var candidate = part.Trim();
            if (candidate.Length == 0) continue;
            if (AddressIn(candidate) is not { } address) return null;
            if (seen.Add(DuplicateKey(address))) addresses.Add(address);
        }
        return addresses.Count == 0 ? null : string.Join(", ", addresses);
    }

    /// <summary>An address with its domain in lower case: the form two copies of it are compared in.</summary>
    private static string DuplicateKey(string address)
    {
        var at = address.LastIndexOf('@');
        return address[..at] + address[at..].ToLowerInvariant();
    }

    /// <summary>
    /// <paramref name="text"/> split at commas and semicolons that are not inside double quotes (a
    /// backslash inside quotes escapes the next character, as in RFC 5322), or null when a quote is
    /// never closed: what follows it cannot be told apart from the name.
    /// </summary>
    private static List<string>? SplitOutsideQuotes(string text)
    {
        var parts = new List<string>();
        var current = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted && c == '\\' && i + 1 < text.Length)
            {
                current.Append(c).Append(text[++i]);
                continue;
            }
            if (c == '"') quoted = !quoted;
            if (!quoted && c is ',' or ';')
            {
                parts.Add(current.ToString());
                current.Clear();
                continue;
            }
            current.Append(c);
        }
        if (quoted) return null;
        parts.Add(current.ToString());
        return parts;
    }

    /// <summary>
    /// The plain address <paramref name="candidate"/> is, or names in angle brackets after a display
    /// name; null for anything else. A name may hold spaces but no control character or separator.
    /// </summary>
    private static string? AddressIn(string candidate)
    {
        var open = candidate.LastIndexOf('<');
        if (open < 0 || !candidate.EndsWith('>'))
            return IsPlainAddress(candidate) ? candidate : null;

        foreach (var rune in candidate[..open].EnumerateRunes())
            if (IsControlOrSeparator(rune)) return null;
        var inner = candidate[(open + 1)..^1];
        return IsPlainAddress(inner) ? inner : null;
    }

    // One set of character tests for the address and the subject alike. They take whole characters
    // (Rune), not UTF-16 units: the tag characters U+E0000-U+E007F, which can hide text, are outside
    // the Basic Multilingual Plane and would pass a check made one char at a time.

    /// <summary>A control character, or a line or paragraph separator.</summary>
    private static bool IsControlOrSeparator(Rune rune) =>
        Rune.IsControl(rune)
        || Rune.GetUnicodeCategory(rune) is System.Globalization.UnicodeCategory.LineSeparator
                                         or System.Globalization.UnicodeCategory.ParagraphSeparator;

    /// <summary>
    /// An invisible formatting character (Unicode category Cf): a direction override or isolate, a
    /// zero-width space, a soft hyphen, a tag character. Each can make text show as something other
    /// than what it is.
    /// </summary>
    private static bool IsFormat(Rune rune) =>
        Rune.GetUnicodeCategory(rune) == System.Globalization.UnicodeCategory.Format;

    /// <summary>
    /// The zero-width non-joiner and joiner, which a subject keeps although they are formatting
    /// characters: Persian and other scripts need the first to spell words, and emoji sequences are
    /// built with the second. An address keeps neither.
    /// </summary>
    private static bool IsJoiner(Rune rune) => rune.Value is 0x200C or 0x200D;

    private static bool IsPlainAddress(string candidate)
    {
        foreach (var rune in candidate.EnumerateRunes())
            if (Rune.IsWhiteSpace(rune) || IsControlOrSeparator(rune) || IsFormat(rune)) return false;
        var at = candidate.LastIndexOf('@');
        if (at <= 0 || at == candidate.Length - 1) return false;
        // As MimeKit reads it, and nothing more than the address: no name, no route, no group.
        return MimeKit.MailboxAddress.TryParse(candidate, out var mailbox)
               && string.IsNullOrEmpty(mailbox.Name)
               && string.Equals(mailbox.Address, candidate, StringComparison.Ordinal);
    }

    /// <summary>
    /// Opens a link the user activated, as <see cref="Open"/> does, and reports the outcome through
    /// <paramref name="report"/>: <see cref="CouldNotOpenText"/> when nothing opened, so a link that
    /// cannot be opened is never silent, and empty when it opened, which retires an earlier notice.
    /// Pressing Enter on a link and choosing Open from the link menu both come through here.
    /// </summary>
    public static void Activate(string uri, Func<MailtoRequest, bool> compose, Func<string, bool> openExternal,
                                Action<string> report)
    {
        Report(Open(uri, compose, openExternal), report);
    }

    /// <summary>
    /// As <see cref="Activate(string, Func{MailtoRequest, bool}, Func{string, bool}, Action{string})"/>,
    /// with any other link going through <see cref="ExternalUriPolicy"/>: how the reading pane and a
    /// message window open a link, one line each, so the two cannot drift apart.
    /// </summary>
    public static void Activate(string uri, Func<MailtoRequest, bool> compose, Action<string> report) =>
        Activate(uri, compose, ExternalUriPolicy.TryOpenExternal, report);

    /// <summary>
    /// Opens a link the user activated in a message: an email link in QuickMail's compose window,
    /// anything else through <paramref name="openExternal"/>. An email link QuickMail cannot use
    /// goes nowhere — never on to Windows, which would take it whole. Returns whether anything opened:
    /// for an email link, what <paramref name="compose"/> says, since a request no compose window
    /// takes opens nothing either.
    /// </summary>
    public static bool Open(string uri, Func<MailtoRequest, bool> compose, Func<string, bool> openExternal)
    {
        ArgumentNullException.ThrowIfNull(compose);
        ArgumentNullException.ThrowIfNull(openExternal);

        if (!IsMailto(uri)) return openExternal(uri);

        if (ReadMailto(uri) is not { } request)
        {
            LogService.Log("MailtoLink: ignored an email link with no usable address.");
            return false;
        }
        return compose(request);
    }

    /// <summary>The first <c>subject=</c> field, decoded and cleaned, or null when there is none.</summary>
    private static string? SubjectOf(string query)
    {
        foreach (var value in FieldValues(query, "subject"))
            // "+" stays a plus: RFC 6068 percent-encodes a space, and a mailto is not a form.
            return Clean(Uri.UnescapeDataString(CappedRaw(value)));
        return null;
    }

    /// <summary>
    /// The first <see cref="MaxRawSubjectLength"/> characters of a raw field, moved back to a whole
    /// character: never inside a %XX escape, and never between the escapes of one multi-byte UTF-8
    /// character, whose leftover bytes would otherwise be decoded as text ("a%E2%80").
    /// </summary>
    private static string CappedRaw(string value)
    {
        if (value.Length <= MaxRawSubjectLength) return value;
        var cut = MaxRawSubjectLength;
        var percent = value.LastIndexOf('%', cut - 1, Math.Min(2, cut));
        if (percent >= 0) cut = percent;

        // Back over continuation bytes (10xxxxxx) to the byte that starts their character; if that
        // character is not complete before the cut, cut before it.
        var start = cut;
        var continuations = 0;
        while (EscapedByteAt(value, start - 3) is { } b && (b & 0xC0) == 0x80)
        {
            continuations++;
            start -= 3;
        }
        if (EscapedByteAt(value, start - 3) is { } lead && lead >= 0xC0)
        {
            var length = lead >= 0xF0 ? 4 : lead >= 0xE0 ? 3 : 2;
            if (continuations + 1 < length) cut = start - 3;
        }
        return value[..cut];
    }

    /// <summary>The byte a "%XX" escape at <paramref name="index"/> stands for, or null if there is none.</summary>
    private static int? EscapedByteAt(string value, int index)
    {
        if (index < 0 || index + 2 >= value.Length || value[index] != '%') return null;
        return int.TryParse(value.AsSpan(index + 1, 2), System.Globalization.NumberStyles.AllowHexSpecifier,
                            System.Globalization.CultureInfo.InvariantCulture, out var b) ? b : null;
    }

    /// <summary>
    /// One line: every control character and line or paragraph separator becomes a space, runs of
    /// spaces become one, invisible formatting characters other than the two joiners are removed,
    /// and the result is cut to <see cref="MaxSubjectLength"/> without splitting a character in two
    /// or ending in a space.
    /// </summary>
    private static string? Clean(string subject)
    {
        // Whole characters, so nothing is cut in half and a check sees characters outside the BMP.
        // A space is written only together with the character after it, so the subject never ends
        // in one; a character that will not fit within the limit ends it there.
        var sb = new StringBuilder(Math.Min(subject.Length, MaxSubjectLength));
        var pendingSpace = false;
        foreach (var rune in subject.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune) || IsControlOrSeparator(rune))
            {
                pendingSpace = sb.Length > 0;
                continue;
            }
            if (IsFormat(rune) && !IsJoiner(rune)) continue;   // removed, not turned into a space
            var needed = rune.Utf16SequenceLength + (pendingSpace ? 1 : 0);
            if (sb.Length + needed > MaxSubjectLength) break;
            if (pendingSpace) { sb.Append(' '); pendingSpace = false; }
            sb.Append(rune.ToString());
        }
        return sb.Length == 0 ? null : sb.ToString();
    }
}

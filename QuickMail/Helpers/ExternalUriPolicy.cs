using System;
using System.Diagnostics;
using QuickMail.Services;

namespace QuickMail.Helpers;

/// <summary>
/// Gatekeeper for URIs that leave the app via ShellExecute (links activated in message
/// bodies, preview windows, etc.). Message content is untrusted: the HTML sanitizer does
/// not rewrite anchor hrefs, so without this allow-list a crafted message could launch
/// any registered protocol handler (file:, search-ms:, ms-msdt:, …) the moment the user
/// activates a link. Only schemes a mail client legitimately hands to the OS are allowed.
/// </summary>
public static class ExternalUriPolicy
{
    private static readonly string[] AllowedSchemes = ["http", "https", "mailto"];

    /// <summary>True when the URI is absolute and uses an allow-listed scheme.</summary>
    public static bool IsAllowed(string? uri)
    {
        if (string.IsNullOrWhiteSpace(uri)) return false;
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var parsed)) return false;

        foreach (var scheme in AllowedSchemes)
            if (string.Equals(parsed.Scheme, scheme, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    /// <summary>
    /// Opens the URI with the default handler if its scheme is allow-listed;
    /// otherwise logs and drops it. Returns true when the URI was handed to the shell.
    /// </summary>
    public static bool TryOpenExternal(string? uri)
    {
        var target = ShellTargetFor(uri);
        if (target is null)
        {
            LogService.Log($"ExternalUriPolicy: blocked URI: {Truncate(uri)}");
            return false;
        }

        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex)
        {
            LogService.Log($"ExternalUriPolicy: open failed for {Truncate(uri)}", ex);
            return false;
        }
    }

    /// <summary>Longest email address part handed on; far beyond any real list of recipients.</summary>
    internal const int MaxMailtoAddressLength = 2000;

    /// <summary>
    /// What <see cref="TryOpenExternal"/> hands to the shell for <paramref name="uri"/>, or null when it
    /// hands nothing on (issue #1231). An http or https link goes as it is. An email link goes as
    /// <c>mailto:</c>, its address and its subject only: its cc, bcc, body and attach fields come from
    /// content the user may not have written, and some mail programs have attached a file from the
    /// user's computer on an <c>attach=</c> field. The subject stays because list unsubscribe links
    /// depend on it, and it is what PR #1196 keeps for QuickMail's own compose window. Kept here, in the
    /// one gate every caller uses, so no window can hand a whole email link to Windows. An address
    /// that is empty, too long, or carries anything but address characters is refused rather than
    /// cleaned; a subject that is too long or carries control or invisible characters is left out.
    /// </summary>
    internal static string? ShellTargetFor(string? uri)
    {
        if (!IsAllowed(uri)) return null;

        var parsed = new Uri(uri!, UriKind.Absolute);
        if (!string.Equals(parsed.Scheme, "mailto", StringComparison.OrdinalIgnoreCase))
            return uri;

        // The address is read from the raw text: for a mailto, Uri splits it into UserInfo and Host.
        // Uri accepted the link with leading space, tab, CR or LF; Trim() removes those and more
        // (all Unicode whitespace). The difference can only refuse a link, never pass a field, so it
        // must not be "fixed" toward trimming less. A link whose trimmed text still doesn't start with
        // the scheme is not one this reads safely.
        var text = uri!.Trim();
        if (!text.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)) return null;

        var rest = text["mailto:".Length..];
        var fragment = rest.IndexOf('#');
        if (fragment >= 0) rest = rest[..fragment];
        var query = rest.IndexOf('?');
        var address = query >= 0 ? rest[..query] : rest;
        if (address.Length is 0 or > MaxMailtoAddressLength) return null;

        var decoded = Uri.UnescapeDataString(address);

        // Decoded, an address must not carry what would start another field (?, &, #), separate
        // header lines, or hide in invisible formatting characters. A % left over is an escape that
        // didn't decode, which no real address has.
        foreach (var c in decoded)
        {
            if (char.IsControl(c) || char.IsWhiteSpace(c) || c is '?' or '&' or '#' or '<' or '>' or '"' or '%' ||
                char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format)
                return null;
        }

        var subject = query >= 0 ? SubjectFrom(rest[(query + 1)..]) : null;
        return subject is null
            ? "mailto:" + address
            : "mailto:" + address + "?subject=" + Uri.EscapeDataString(subject);
    }

    /// <summary>Longest subject field (as written in the link) handed on.</summary>
    internal const int MaxMailtoSubjectLength = 1000;

    /// <summary>
    /// The first <c>subject</c> field of a mailto query, decoded, or null when there is none or it
    /// can't be passed on safely. It goes back out re-encoded, so nothing in it can start another field.
    /// </summary>
    private static string? SubjectFrom(string query)
    {
        foreach (var field in query.Split('&'))
        {
            var eq = field.IndexOf('=');
            if (eq < 0 || !string.Equals(field[..eq], "subject", StringComparison.OrdinalIgnoreCase))
                continue;

            var raw = field[(eq + 1)..];
            if (raw.Length is 0 or > MaxMailtoSubjectLength) return null;
            // RFC 6068: a space is %20 and "+" is a plus sign, not a space as in a web form.
            var subject = Uri.UnescapeDataString(raw);
            foreach (var c in subject)
            {
                if (char.IsControl(c) ||
                    char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format)
                    return null;
            }
            subject = subject.Trim();
            return subject.Length == 0 ? null : subject;
        }
        return null;
    }

    private static string Truncate(string? uri) =>
        uri is null ? "(null)" : uri.Length <= 200 ? uri : uri[..200] + "…";
}

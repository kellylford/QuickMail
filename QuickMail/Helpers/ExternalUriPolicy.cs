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
    /// <c>mailto:</c> and its address only: its cc, bcc, subject, body and attach fields come from
    /// content the user may not have written, and some mail programs have attached a file from the
    /// user's computer on an <c>attach=</c> field. Kept here, in the one gate every caller uses, so no
    /// window can hand a whole email link to Windows. An address that is empty, too long, or carries
    /// anything but address characters is refused rather than cleaned.
    /// </summary>
    internal static string? ShellTargetFor(string? uri)
    {
        if (!IsAllowed(uri)) return null;

        var parsed = new Uri(uri!, UriKind.Absolute);
        if (!string.Equals(parsed.Scheme, "mailto", StringComparison.OrdinalIgnoreCase))
            return uri;

        // The address is read from the raw text: for a mailto, Uri splits it into UserInfo and Host.
        // Uri ignored surrounding whitespace when it parsed, so the text is trimmed the same way; a link
        // whose trimmed text still doesn't start with the scheme is not one this reads safely.
        var text = uri!.Trim();
        if (!text.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)) return null;

        var address = text["mailto:".Length..];
        var end = address.IndexOfAny(['?', '#']);
        if (end >= 0) address = address[..end];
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

        return "mailto:" + address;
    }

    private static string Truncate(string? uri) =>
        uri is null ? "(null)" : uri.Length <= 200 ? uri : uri[..200] + "…";
}

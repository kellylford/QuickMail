namespace TheIdeaPlace.Editor;

/// <summary>What a link's address may be, as the editor's Insert Link dialog accepts it.</summary>
public static class EditorLinks
{
    /// <summary>
    /// Turns what a person typed into a link's address. Web addresses (http, https) and mail
    /// addresses (mailto) are accepted; a bare domain gets https:// in front, and a bare mail
    /// address gets mailto:. False for anything else, or for nothing at all.
    /// </summary>
    public static bool TryNormalize(string? input, out string url)
    {
        url = string.Empty;
        var text = (input ?? string.Empty).Trim();
        if (text.Length == 0) return false;

        if (!text.Contains("://", StringComparison.Ordinal) && !text.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
        {
            if (text.Contains('@', StringComparison.Ordinal) && !text.Contains('/', StringComparison.Ordinal))
                text = "mailto:" + text;
            else
                text = "https://" + text;
        }

        if (Uri.TryCreate(text, UriKind.Absolute, out var uri)
            && uri.Scheme is "http" or "https" or "mailto"
            && (uri.Scheme == "mailto" || uri.Host.Contains('.', StringComparison.Ordinal)))
        {
            // AbsoluteUri, not ToString: ToString turns %20 back into a space, and the address
            // the person typed with %20 in it would then be held, and sent, with a space.
            url = uri.AbsoluteUri;
            return true;
        }
        return false;
    }
}

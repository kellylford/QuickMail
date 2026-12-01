using System.Text;

namespace TheIdeaPlace.Editor;

/// <summary>Whether an address is for a link's target or a picture's source.</summary>
internal enum AddressUse { Link, Picture }

/// <summary>
/// The one rule for which addresses a document may hold: an allow list, applied when HTML is
/// read and again when HTML or Markdown is written, so a body that did not come through the
/// reader cannot write a bad address either.
/// </summary>
internal static class EditorAddress
{
    /// <summary>
    /// The address as it may be kept, or null when it may not be.
    ///
    /// <para>White space and control characters are taken out first, and what is left is both
    /// what is checked and what is kept: a browser ignores a tab or line end inside an address,
    /// so "java&lt;tab&gt;script:" is a script address. A link is kept when its scheme is http,
    /// https or mailto, or when it has no scheme at all (a relative address or a fragment). A
    /// picture is kept only when its scheme is cid, http or https, so a picture can never be
    /// read from a file share or a protocol-relative address.</para>
    ///
    /// <para>This departs from the converter the editor's converters are otherwise held equal
    /// to. That one refuses four schemes by name after trimming leading white space only, lets
    /// every other scheme through, and checks nothing when it writes.</para>
    /// </summary>
    public static string? Safe(string? address, AddressUse use)
    {
        if (string.IsNullOrEmpty(address)) return null;
        var cleaned = WithoutSpaceAndControls(address);
        if (cleaned.Length == 0) return null;

        // A scheme is whatever comes before a colon that is ahead of any path, query or fragment.
        int end = cleaned.AsSpan().IndexOfAny([':', '/', '\\', '?', '#']);
        var scheme = end >= 0 && cleaned[end] == ':' ? cleaned.AsSpan(0, end) : default;
        bool hasScheme = end >= 0 && cleaned[end] == ':';

        bool allowed = use switch
        {
            AddressUse.Picture => hasScheme && (Is(scheme, "cid") || Is(scheme, "http") || Is(scheme, "https")),
            _ => !hasScheme || Is(scheme, "http") || Is(scheme, "https") || Is(scheme, "mailto"),
        };
        return allowed ? cleaned : null;
    }

    private static bool Is(ReadOnlySpan<char> scheme, string name) =>
        scheme.Equals(name, StringComparison.OrdinalIgnoreCase);

    private static string WithoutSpaceAndControls(string text)
    {
        int first = -1;
        for (int i = 0; i < text.Length; i++)
        {
            if (IsSpaceOrControl(text[i])) { first = i; break; }
        }
        if (first < 0) return text;
        var sb = new StringBuilder(text.Length);
        sb.Append(text, 0, first);
        for (int i = first + 1; i < text.Length; i++)
        {
            if (!IsSpaceOrControl(text[i])) sb.Append(text[i]);
        }
        return sb.ToString();
    }

    private static bool IsSpaceOrControl(char c) => c <= '\u001F' || c == '\u007F' || char.IsWhiteSpace(c);
}

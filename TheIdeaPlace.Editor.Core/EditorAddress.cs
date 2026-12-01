using System.Text;

namespace TheIdeaPlace.Editor;

/// <summary>Whether an address is for a link's target or a picture's source.</summary>
internal enum AddressUse { Link, Picture }

/// <summary>
/// The one rule for which addresses a document may hold: an allow list, applied when HTML is
/// read and again when HTML, Markdown or plain text is written, so a body that did not come
/// through the reader cannot write a bad address either.
///
/// <para>It guards the addresses held on links and pictures. It does not guard text: Markdown
/// that a person, or a message being replied to, wrote as text ("[x](javascript:...)") is
/// text here, and is the business of whatever later turns Markdown into HTML.</para>
/// </summary>
internal static class EditorAddress
{
    /// <summary>
    /// The address as it may be kept, or null when it may not be.
    ///
    /// <para><b>What is checked</b> is the address with every white space and control character
    /// taken out, so "java&lt;tab&gt;script:" is seen as the script address a browser makes of
    /// it. A link is kept when its scheme is http, https, mailto, tel or sms, or when it has no
    /// scheme at all (a relative address or a fragment), unless it could be hiding one: an
    /// entity before the path ("javascript&amp;#58;...", which a Markdown reader turns back
    /// into a colon), or a backslash (a file share). A picture is kept only when its scheme is
    /// cid, http or https, so a picture can never be read from a file share or a
    /// protocol-relative address.</para>
    ///
    /// <para><b>What is kept</b> is the address as it was written, changed only as a browser
    /// changes it: tabs and line ends taken out, white space and control characters trimmed
    /// from its two ends, and a space inside it written as %20. Nothing else inside it is
    /// touched. In particular a space is not taken out: "Shared Documents/a.docx" is a real
    /// address, and with the space gone it is a different one. Taking other characters out
    /// could also turn an address that does not work into one that does, at another host.</para>
    ///
    /// <para>This departs from the converter the editor's converters are otherwise held equal
    /// to. That one refuses four schemes by name after trimming leading white space only, lets
    /// every other scheme through, and checks nothing when it writes.</para>
    /// </summary>
    public static string? Safe(string? address, AddressUse use)
    {
        if (string.IsNullOrEmpty(address)) return null;
        var stripped = WithoutSpaceAndControls(address);
        if (stripped.Length == 0) return null;

        // A scheme is whatever comes before a colon that is ahead of any path, query or fragment.
        int end = stripped.AsSpan().IndexOfAny([':', '/', '\\', '?', '#']);
        bool hasScheme = end >= 0 && stripped[end] == ':';
        var scheme = hasScheme ? stripped.AsSpan(0, end) : default;

        bool allowed = use switch
        {
            AddressUse.Picture => hasScheme && (Is(scheme, "cid") || Is(scheme, "http") || Is(scheme, "https")),
            _ => hasScheme
                ? Is(scheme, "http") || Is(scheme, "https") || Is(scheme, "mailto") || Is(scheme, "tel") || Is(scheme, "sms")
                : !CouldHideAScheme(stripped),
        };
        return allowed ? AsABrowserReadsIt(address) : null;
    }

    private static bool Is(ReadOnlySpan<char> scheme, string name) =>
        scheme.Equals(name, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// For an address with no scheme: true when it has a backslash anywhere (some mail programs
    /// open "\\server\share" as a file share), or an ampersand before its path, query or
    /// fragment begins (an entity there can stand for the colon of a scheme).
    /// </summary>
    private static bool CouldHideAScheme(string stripped)
    {
        if (stripped.Contains('\\', StringComparison.Ordinal)) return true;
        int head = stripped.AsSpan().IndexOfAny(['/', '?', '#']);
        var beforePath = head < 0 ? stripped.AsSpan() : stripped.AsSpan(0, head);
        return beforePath.Contains('&');
    }

    /// <summary>The address with tabs and line ends gone, its ends trimmed, and inner spaces as %20.</summary>
    private static string AsABrowserReadsIt(string address)
    {
        int start = 0, end = address.Length;
        while (start < end && IsSpaceOrControl(address[start])) start++;
        while (end > start && IsSpaceOrControl(address[end - 1])) end--;

        bool clean = start == 0 && end == address.Length;
        for (int i = start; clean && i < end; i++)
            if (address[i] is '\t' or '\r' or '\n' or ' ') clean = false;
        if (clean) return address;

        var sb = new StringBuilder(end - start + 8);
        for (int i = start; i < end; i++)
        {
            char c = address[i];
            if (c is '\t' or '\r' or '\n') continue;
            if (c == ' ') sb.Append("%20");
            else sb.Append(c);
        }
        return sb.ToString();
    }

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

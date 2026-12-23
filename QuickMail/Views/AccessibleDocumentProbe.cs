using System;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Automation;

namespace QuickMail.Views;

/// <summary>What <see cref="AccessibleDocumentProbe.Look"/> found.</summary>
internal enum AccessibleDocumentState
{
    /// <summary>The browser has no render window under the host yet.</summary>
    NoRenderWindow,
    /// <summary>The render window has no UI Automation document yet.</summary>
    NoDocument,
    /// <summary>A document is there, but without the page's first text (empty, or still the previous page).</summary>
    NotYet,
    /// <summary>The document holds the page's first text.</summary>
    Ready,
    /// <summary>UI Automation failed.</summary>
    Error,
}

/// <summary>
/// PROTOTYPE (#1353): looks at a WebView2's page the way a screen reader does, through UI Automation, to
/// tell whether its accessibility tree holds the message yet. Run off the UI thread: the page's
/// provider lives in the browser process, so nothing here waits on QuickMail's own UI thread.
/// </summary>
internal static class AccessibleDocumentProbe
{
    /// <summary>
    /// The page script that returns the first characters of the message's own text, whitespace
    /// collapsed. QuickMail's pictures notice comes first in many messages and would match the previous
    /// page's tree too, so its text is left out.
    /// </summary>
    public const string SnippetScript =
        "(() => {const b=document.body;if(!b)return '';let t=b.innerText||'';" +
        "const n=b.querySelector('.qm-pictures-note');if(n&&n.innerText)t=t.replace(n.innerText,'');" +
        "return t.replace(/\\s+/g,' ').trim().slice(0,48);})()";

    /// <summary>
    /// How many characters of the snippet must match: long enough that two messages opening with the
    /// same greeting rarely match, short enough that list markers or table cells further on do not matter.
    /// </summary>
    public const int MatchLength = 32;

    private const string RenderWindowClass = "Chrome_RenderWidgetHostHWND";

    /// <summary>The snippet from the JSON <c>ExecuteScriptAsync</c> returned.</summary>
    public static string ParseSnippet(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || json == "null") return string.Empty;
        try { return System.Text.Json.JsonSerializer.Deserialize<string>(json) ?? string.Empty; }
        catch (System.Text.Json.JsonException) { return string.Empty; }
    }

    /// <summary>Collapses every run of whitespace to one space and trims.</summary>
    public static string Normalize(string? text) =>
        string.IsNullOrEmpty(text) ? string.Empty : Regex.Replace(text, @"\s+", " ").Trim();

    /// <summary>
    /// Whether <paramref name="documentText"/> holds the start of <paramref name="snippet"/>. An empty
    /// snippet (a message of pictures only) is satisfied by any document.
    /// </summary>
    /// <remarks>
    /// Whitespace is ignored on both sides: the page's text puts tabs and line breaks between table
    /// cells and blocks that the accessibility tree's text may not have.
    /// </remarks>
    public static bool Holds(string? documentText, string? snippet)
    {
        var want = StripWhitespace(snippet);
        if (want.Length == 0) return true;
        if (want.Length > MatchLength) want = want[..MatchLength];
        return StripWhitespace(documentText).Contains(want, StringComparison.Ordinal);
    }

    private static string StripWhitespace(string? text) =>
        string.IsNullOrEmpty(text) ? string.Empty : Regex.Replace(text, @"\s+", string.Empty);

    /// <summary>One look at the page under <paramref name="host"/> (the WebView2's host window).</summary>
    public static AccessibleDocumentState Look(IntPtr host, string snippet)
    {
        try
        {
            var render = FindDescendant(host, RenderWindowClass);
            if (render == IntPtr.Zero) return AccessibleDocumentState.NoRenderWindow;
            var root = AutomationElement.FromHandle(render);
            // Walked, not searched: FindFirst with a condition does not cross from the window's proxy
            // (the "Chrome Legacy Window" pane) into Chromium's own provider, and finds nothing, while
            // the tree walker and screen readers go straight to its Document child (measured in the VM).
            var document = FindDocument(root, depth: 0);
            if (document is null) return AccessibleDocumentState.NoDocument;
            // Chromium's tree reached through the MSAA proxy has no TextPattern; its text is in the
            // names of the document's descendants, which is how a screen reader reading through MSAA
            // sees it too.
            var text = document.TryGetCurrentPattern(TextPattern.Pattern, out var pattern)
                ? ((TextPattern)pattern).DocumentRange.GetText(4000)
                : DescendantNames(document, 4000);
            return Holds(text, snippet) ? AccessibleDocumentState.Ready : AccessibleDocumentState.NotYet;
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException
                                       or ArgumentException or TimeoutException)
        {
            return AccessibleDocumentState.Error;
        }
    }

    /// <summary><paramref name="element"/> if it is a Document, else the first Document among its descendants, three levels down at most.</summary>
    private static AutomationElement? FindDocument(AutomationElement element, int depth)
    {
        if (element.Current.ControlType == ControlType.Document) return element;
        if (depth >= 3) return null;
        var walker = TreeWalker.RawViewWalker;
        for (var child = walker.GetFirstChild(element); child is not null; child = walker.GetNextSibling(child))
        {
            if (FindDocument(child, depth + 1) is { } found) return found;
        }
        return null;
    }

    /// <summary>The names of <paramref name="root"/>'s descendants in document order, up to <paramref name="max"/> characters or 400 elements.</summary>
    private static string DescendantNames(AutomationElement root, int max)
    {
        var walker = TreeWalker.RawViewWalker;
        var text = new System.Text.StringBuilder();
        var stack = new System.Collections.Generic.Stack<AutomationElement>();
        var child = walker.GetFirstChild(root);
        var visited = 0;
        while (child is not null && text.Length < max && visited < 400)
        {
            visited++;
            var first = walker.GetFirstChild(child);
            // Leaves only: a paragraph's name repeats the text of the text inside it.
            if (first is null && child.Current.Name is { Length: > 0 } name) text.Append(name).Append(' ');
            if (first is not null)
            {
                stack.Push(child);
                child = first;
                continue;
            }
            var next = walker.GetNextSibling(child);
            while (next is null && stack.Count > 0)
                next = walker.GetNextSibling(stack.Pop());
            child = next;
        }
        return text.ToString();
    }

    private delegate bool EnumChildProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumChildWindows(IntPtr parent, EnumChildProc callback, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, [Out] char[] name, int max);

    /// <summary>The first window of class <paramref name="className"/> anywhere under <paramref name="parent"/>.</summary>
    private static IntPtr FindDescendant(IntPtr parent, string className)
    {
        var found = IntPtr.Zero;
        var name = new char[64];
        EnumChildWindows(parent, (hwnd, _) =>
        {
            var length = GetClassName(hwnd, name, name.Length);
            if (length <= 0 || !new ReadOnlySpan<char>(name, 0, length).SequenceEqual(className)) return true;
            found = hwnd;
            return false;
        }, IntPtr.Zero);
        return found;
    }
}

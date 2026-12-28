using System;
using System.Globalization;
using System.Runtime.InteropServices;

namespace QuickMail.Helpers;

/// <summary>
/// PROTOTYPE for #1481, not for merging: what to try so that the first message opened after QuickMail starts is read.
/// Chosen by the QM_FIRSTOPEN environment variable; unset, nothing changes.
///
/// <list type="bullet">
/// <item>A&lt;ms&gt; (A300, A800): that long after focus lands in the first message opened in a browser process,
/// <see cref="Views.MessageBodyFocus.ReturnScript"/> runs once, if focus is still there and no key was pressed.</item>
/// <item>B: at startup a second, one-pixel browser window is shown in the same process for a moment, never focused.</item>
/// <item>C: a 50 ms pause between the two focus steps of every open.</item>
/// <item>D&lt;ms&gt; (D700): for the first message opened in a browser process, focus goes into the still empty page
/// first, and the message is put in the page that much later. A screen reader decides how to read a browser window
/// when focus first reaches it, and may keep that answer for half a second.</item>
/// <item>E&lt;ms&gt;: D with a blank title on the empty page.</item>
/// <item>F&lt;ms&gt;: D with the message's own title on the empty page.</item>
/// <item>K: at startup, before the reading pane's browser exists, a browser in a message-only window takes focus
/// within its own process. That window is never the active one and shares no input queue with QuickMail's.</item>
/// </list>
/// </summary>
internal static class FirstOpenPrototype
{
    private static readonly string Value =
        (Environment.GetEnvironmentVariable("QM_FIRSTOPEN") ?? string.Empty).Trim().ToUpperInvariant();

    internal static bool IsOn => Value.Length > 0;
    internal static string Name => Value;
    internal static TimeSpan? RepeatAfter => DelayOf('A');
    internal static bool WarmAtStart => Value == "B";
    internal static bool PauseBetweenSteps => Value == "C";
    internal static TimeSpan? FocusEmptyPageFor => DelayOf('D') ?? DelayOf('E') ?? DelayOf('F');
    /// <summary>F: as D, and the empty page takes the title the message's own page will have.</summary>
    internal static bool EmptyPageTakesTitle => Value.StartsWith('F');
    /// <summary>E: as D, with a title of one no-break space, so the page is not named after its address.</summary>
    internal static string EmptyPage => Value.StartsWith('E')
        ? "<html><head><title>&nbsp;</title></head><body></body></html>"
        : "<html><body></body></html>";
    internal static bool FocusHiddenBrowserAtStart => Value.StartsWith('K');
    internal static bool HiddenBrowserIsVisible => Value != "K0";

    private static TimeSpan? DelayOf(char letter) =>
        Value.Length > 1 && Value[0] == letter
        && int.TryParse(Value.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var ms)
            ? TimeSpan.FromMilliseconds(ms)
            : null;

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);

    /// <summary>When the last key or mouse input came, whichever program took it.</summary>
    internal static uint LastInput()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        return GetLastInputInfo(ref info) ? info.dwTime : 0;
    }
}

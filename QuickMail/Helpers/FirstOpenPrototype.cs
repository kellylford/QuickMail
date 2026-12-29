using System;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using QuickMail.Services;

namespace QuickMail.Helpers;

/// <summary>
/// PROTOTYPE for #1481, not for merging: a second entry of focus into the first message shown by each browser process.
/// Chosen by the QM_FIRSTOPEN environment variable; unset, nothing changes.
///
/// <list type="bullet">
/// <item>A0: once the usual entry has landed and the browser has answered (see <see cref="AnsweredAsync"/>), the page
/// reports its focus again with <see cref="Views.MessageBodyFocus.ReturnScript"/>. No delay.</item>
/// <item>A&lt;ms&gt;: the same, that long after the usual entry landed.</item>
/// <item>P0: the usual entry in two parts. The page is given the keyboard, the browser answers, and only then does focus
/// go to the first text and on to the body. Nothing is added to what the page reports. No delay.</item>
/// <item>P&lt;ms&gt;: the same, with that long between the parts.</item>
/// <item>N: the page is given the keyboard, then the same message is loaded again, and the usual entry runs when that
/// load is complete. No delay.</item>
/// </list>
/// A and N stop when a key or the mouse has been used while they waited. P does not: a key that goes to another pane
/// ends the entry itself, as it does without this, and any other key leaves the usual entry to finish.
/// </summary>
internal static class FirstOpenPrototype
{
    private static readonly string Value =
        (Environment.GetEnvironmentVariable("QM_FIRSTOPEN") ?? string.Empty).Trim().ToUpperInvariant();

    /// <summary>The browser process a message was last opened in. All the message views share one.</summary>
    private static uint s_openedIn;

    internal static bool EntersAgain => Value.StartsWith('A');
    internal static bool EntersInTwoParts => Value.StartsWith('P');
    internal static bool LoadsAgain => Value == "N";

    /// <summary>The page handed to the browser last, for N.</summary>
    internal static string? LastPage { get; set; }

    /// <summary>True once for each browser process, for the first message focus goes to in it.</summary>
    internal static bool TakeFirst(CoreWebView2? core)
    {
        if (core is null || core.BrowserProcessId == s_openedIn) return false;
        s_openedIn = core.BrowserProcessId;
        Log($"first message in browser process {s_openedIn}");
        return Value.Length > 0;
    }

    internal static void Log(string what) =>
        LogService.Log($"[1481] {(Value.Length == 0 ? "base" : Value)}: {what} at {DateTime.Now:HH:mm:ss.fff}");

    /// <summary>Waits for the variant's delay, or with none for the browser to answer. False when the user has done something.</summary>
    internal static async Task<bool> WaitAsync(CoreWebView2 core)
    {
        var input = LastInput();
        var clock = Stopwatch.StartNew();
        if (int.TryParse(Value.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var ms) && ms > 0)
            await Task.Delay(ms);
        else
            await AnsweredAsync(core);
        var still = LastInput() == input;
        Log($"waited {clock.ElapsedMilliseconds} ms, no input since: {still}");
        return still;
    }

    /// <summary>
    /// The window with focus belongs to the browser process, and answers a message only when it has finished raising its
    /// focus event. Then the page answers when it has drawn twice and has nothing left to do.
    /// </summary>
    private static async Task AnsweredAsync(CoreWebView2 core)
    {
        var clock = Stopwatch.StartNew();
        var focused = GetFocus();
        await Task.Run(() => SendMessageTimeout(focused, 0, 0, 0, 0, 1000, out _));
        var window = clock.ElapsedMilliseconds;
        var page = core.CallDevToolsProtocolMethodAsync("Runtime.evaluate",
            "{\"awaitPromise\":true,\"expression\":\"new Promise(r=>requestAnimationFrame(()=>requestAnimationFrame(()=>requestIdleCallback(()=>r(1)))))\"}");
        var answered = await Task.WhenAny(page, Task.Delay(1000)) == page;
        Log($"browser window answered after {window} ms, page {(answered ? "after" : "NOT after")} {clock.ElapsedMilliseconds} ms");
    }

    /// <summary>N: loads the same page again and waits for that load. False when the user has done something meanwhile.</summary>
    internal static async Task<bool> LoadAgainAsync(CoreWebView2 core)
    {
        if (LastPage is not { } page) return true;
        var input = LastInput();
        var clock = Stopwatch.StartNew();
        var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Done(object? sender, CoreWebView2NavigationCompletedEventArgs e) => loaded.TrySetResult();
        core.NavigationCompleted += Done;
        try
        {
            core.NavigateToString(page);
            await Task.WhenAny(loaded.Task, Task.Delay(4000));
        }
        finally { core.NavigationCompleted -= Done; }
        var still = LastInput() == input;
        Log($"loaded again in {clock.ElapsedMilliseconds} ms, no input since: {still}");
        return still;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);

    [DllImport("user32.dll")]
    private static extern IntPtr GetFocus();

    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")]
    private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, nint w, nint l, uint flags, uint timeout, out nint result);

    /// <summary>When the last key or mouse input came, whichever program took it.</summary>
    internal static uint LastInput()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        return GetLastInputInfo(ref info) ? info.dwTime : 0;
    }
}

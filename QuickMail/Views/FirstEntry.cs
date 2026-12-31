using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using QuickMail.Helpers;
using QuickMail.Services;

namespace QuickMail.Views;

/// <summary>
/// The first message in a browser process is gone into in two parts (#1481). The page is given the keyboard, the browser
/// answers, and only then does focus go to the first text and on to the body, as it always does. The first focus in a new
/// process is what makes a screen reader load its part into it, and while that was still under way the message was often
/// not read. Nothing is added to what the page reports.
///
/// <para>Measured with NVDA in the reading pane: silent 1 time of 39, and 15 of 47 without it. Message windows were no
/// better with NVDA (3 of 9, and 3 of 10).</para>
/// </summary>
internal static class FirstEntry
{
    /// <summary>How long the browser's window, and then its page, has to answer. A limit on failure: they take about 20 to
    /// 60 ms, and the message is gone into either way.</summary>
    internal static readonly TimeSpan Limit = TimeSpan.FromSeconds(1);

    /// <summary>The page has drawn twice since it was given the keyboard, and has nothing left to do.</summary>
    private const string PageAnswers =
        "{\"awaitPromise\":true,\"expression\":\"new Promise(r=>requestAnimationFrame(()=>requestAnimationFrame(()=>requestIdleCallback(()=>r(1)))))\"}";

    /// <summary>The browser process a message was last gone into. The reading pane and the message windows share one.</summary>
    internal static uint LastProcess { get; set; }

    /// <summary>For tests: runs once the browser has answered, before the entry goes on.</summary>
    internal static Func<Task>? Answered { get; set; }

    /// <summary>
    /// Waits for the browser to answer, once for each browser process, after <paramref name="body"/> has been given the
    /// keyboard. Whether the entry is still wanted afterwards is the caller's to ask. Never throws.
    /// </summary>
    internal static async Task WaitForTheBrowserAsync(MessageBodyWebView body)
    {
        try
        {
            if (body.CoreWebView2 is not { } core || core.BrowserProcessId == LastProcess) return;
            LastProcess = core.BrowserProcessId;
            var clock = Stopwatch.StartNew();
            // The window with focus is the browser's own, and answers only once it has raised its focus event.
            var focused = HostedWindowFocus.FocusedWindow();
            await Task.Run(() => SendMessageTimeout(focused, 0, 0, 0, 0, (uint)Limit.TotalMilliseconds, out _));
            var page = core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", PageAnswers);
            page.LogFaults("the first entry into a browser");
            var answered = await Task.WhenAny(page, Task.Delay(Limit)) == page;
            LogService.Debug($"[FOCUS] First message in browser process {LastProcess}: {(answered ? "answered" : "NO answer")} after {clock.ElapsedMilliseconds} ms");
            if (Answered is { } then) await then();
        }
        catch (Exception ex) { LogService.Log("FirstEntry.WaitForTheBrowser", ex); }   // it can have exited
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")]
    private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, nint w, nint l, uint flags, uint timeout, out nint result);
}

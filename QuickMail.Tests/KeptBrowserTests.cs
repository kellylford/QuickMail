using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using QuickMail.Helpers;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// #1481 against a real WebView2: a message window that opens after the last one closed is in the same
/// browser process, because <see cref="KeptBrowser"/> holds that process open between them.
/// </summary>
[Collection("WpfTests")]
public class KeptBrowserTests
{
    /// <summary>The first WebView2 of a test run loads the runtime cold; see EmbeddedPictureWebViewTests.</summary>
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(150);

    /// <summary>How long a browser process may take to end once nothing holds it.</summary>
    private static readonly TimeSpan ProcessEnd = TimeSpan.FromSeconds(30);

    [StaFact]
    public void MessageWindowsOpenedOneAfterAnotherShareTheProcessItKeeps() => WithEnvironment(async (env, window) =>
    {
        using var kept = new KeptBrowser();
        await kept.StartAsync(env);
        var held = kept.ProcessId;
        Assert.NotNull(held);

        Assert.Equal(held, await OpenAndCloseAsync(env, window));
        // Without the kept browser the process ends about now, and the next WebView2 starts another.
        Assert.False(await EndsAsync(held!.Value, TimeSpan.FromSeconds(5)), "The kept browser process ended.");
        Assert.Equal(held, await OpenAndCloseAsync(env, window));
    });

    [StaFact]
    public void TheProcessEndsOnceItIsDisposed() => WithEnvironment(async (env, _) =>
    {
        var kept = new KeptBrowser();
        await kept.StartAsync(env);
        var held = kept.ProcessId;
        Assert.NotNull(held);

        kept.Dispose();

        Assert.Null(kept.ProcessId);
        Assert.True(await EndsAsync(held!.Value, ProcessEnd), "The browser process outlived the kept browser.");
    });

    [StaFact]
    public void DisposedWhileStartingItLeavesNoProcess() => WithEnvironment(async (env, window) =>
    {
        // A second WebView2 names the process the kept one is starting in.
        var controller = await env.CreateCoreWebView2ControllerAsync(new WindowInteropHelper(window).Handle);
        var process = controller.CoreWebView2.BrowserProcessId;
        var kept = new KeptBrowser();
        var starting = kept.StartAsync(env);
        kept.Dispose();
        await starting;
        Assert.Null(kept.ProcessId);

        controller.Close();

        Assert.True(await EndsAsync(process, ProcessEnd), "The browser process outlived the kept browser.");
    });

    [StaFact]
    public void AProcessThatCrashedIsReplacedByTheNextStart() => WithEnvironment(async (env, _) =>
    {
        using var kept = new KeptBrowser();
        await kept.StartAsync(env);
        var first = kept.ProcessId;
        Assert.NotNull(first);

        using (var browser = Process.GetProcessById((int)first!.Value)) browser.Kill();
        var until = DateTime.UtcNow + ProcessEnd;
        while (kept.ProcessId != null && DateTime.UtcNow < until) await Task.Delay(50);
        Assert.Null(kept.ProcessId);

        await kept.StartAsync(env);

        Assert.NotNull(kept.ProcessId);
        Assert.NotEqual(first, kept.ProcessId);
    });

    private static async Task<uint> OpenAndCloseAsync(CoreWebView2Environment env, Window window)
    {
        var controller = await env.CreateCoreWebView2ControllerAsync(new WindowInteropHelper(window).Handle);
        try { return controller.CoreWebView2.BrowserProcessId; }
        finally { controller.Close(); }
    }

    private static async Task<bool> EndsAsync(uint processId, TimeSpan within)
    {
        Process process;
        try { process = Process.GetProcessById((int)processId); }
        catch (ArgumentException) { return true; }
        using (process)
        using (var limit = new CancellationTokenSource(within))
        {
            try { await process.WaitForExitAsync(limit.Token); return true; }
            catch (OperationCanceledException) { return false; }
        }
    }

    /// <summary>Runs <paramref name="act"/> on this thread's dispatcher with its own browser data folder.</summary>
    private static void WithEnvironment(Func<CoreWebView2Environment, Window, Task> act)
    {
        WpfTestHost.EnsureApplication();
        var dir = Path.Combine(Path.GetTempPath(), $"QuickMailKept-{Guid.NewGuid():N}");
        var window = new Window
        {
            WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false,
            Width = 400, Height = 300, Left = -10000, Top = -10000,
        };
        window.Show();
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try
        {
            var task = RunAsync();
            var frame = new DispatcherFrame();
            task.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
            var timer = new DispatcherTimer(Limit, DispatcherPriority.Normal, (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
            timer.Start();
            Dispatcher.PushFrame(frame);
            timer.Stop();
            Assert.True(task.IsCompleted, $"The test did not finish within {Limit.TotalSeconds:0} s.");
            task.GetAwaiter().GetResult();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
            window.Close();
            try { Directory.Delete(dir, recursive: true); } catch { /* WebView2 may still hold its data folder */ }
        }

        async Task RunAsync() => await act(await CoreWebView2Environment.CreateAsync(null, dir), window);
    }
}

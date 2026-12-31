using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.ViewModels;
using QuickMail.Views;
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
    private static readonly TimeSpan Startup = TimeSpan.FromSeconds(120);

    /// <summary>How long a test's own steps may take together.</summary>
    private static readonly TimeSpan Body = TimeSpan.FromSeconds(150);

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
        uint process;
        try
        {
            process = controller.CoreWebView2.BrowserProcessId;
            var kept = new KeptBrowser();
            var starting = kept.StartAsync(env);
            kept.Dispose();
            await starting;
            Assert.Null(kept.ProcessId);
        }
        finally { controller.Close(); }

        Assert.True(await EndsAsync(process, ProcessEnd), "The browser process outlived the kept browser.");
    });

    [StaFact]
    public void AProcessThatCrashedIsReplacedByTheNextStart() => WithEnvironment(async (env, _) =>
    {
        using var kept = new KeptBrowser();
        await kept.StartAsync(env);
        var first = kept.ProcessId;
        Assert.NotNull(first);

        await CrashAsync(env, first!.Value);
        await UntilAsync(() => kept.ProcessId == null, "The crash was never noticed.");

        await kept.StartAsync(env);

        Assert.NotNull(kept.ProcessId);
        Assert.NotEqual(first, kept.ProcessId);
    });

    /// <summary>
    /// The same through the main window: its message windows share a process, the reading pane takes it
    /// over when it starts, and closing the main window ends it. The panes are shown in a plain window,
    /// as in MainWindowTabRingTests, because showing MainWindow runs its start-up.
    /// </summary>
    [StaFact]
    public void TheMainWindowKeepsTheProcessUntilTheReadingPaneHasIt() => WithEnvironment(async (env, host) =>
    {
        var main = BuildMainWindow();
        try
        {
            SetField(main, "_webViewEnvironment", env);

            // Closed before focus reached the message: a process no screen reader has attached to is not kept.
            await OpenMessageWindowAsync(main, focus: false);
            Assert.Null(GetField(main, "_keptBrowser"));

            var first = await OpenMessageWindowAsync(main);
            await UntilAsync(() => KeptProcess(main) == first, "The first message window's process was not kept.");
            Assert.False(await EndsAsync(first, TimeSpan.FromSeconds(5)), "The browser process ended with the first message window.");
            Assert.Equal(first, await OpenMessageWindowAsync(main));

            NameScope.SetNameScope(host, NameScope.GetNameScope(main));
            var panes = (UIElement)main.Content;
            main.Content = null;
            host.Content = panes;
            await InitReadingPaneAsync(main);

            Assert.Null(GetField(main, "_keptBrowser"));
            var pane = Assert.IsType<WebView2>(main.FindName("MessageBody"), exactMatch: false);
            Assert.Equal(first, pane.CoreWebView2.BrowserProcessId);
            Assert.Equal(first, await OpenMessageWindowAsync(main));
            Assert.Null(GetField(main, "_keptBrowser"));

            // Once the pane's browser has crashed it holds nothing open, so message windows need the kept one.
            await CrashAsync(env, first);
            await UntilAsync(() => GetField(main, "_readingPaneHoldsBrowser") is false, "The crash was never noticed.");
            var second = await OpenMessageWindowAsync(main);
            Assert.NotEqual(first, second);
            await UntilAsync(() => KeptProcess(main) == second, "The new browser process was not kept.");
            Assert.False(await EndsAsync(second, TimeSpan.FromSeconds(5)), "The new browser process ended with its message window.");

            // With message windows still open, which the main window closes together.
            Assert.Equal(second, await OpenMessageWindowAsync(main, close: false));
            Assert.Equal(second, await OpenMessageWindowAsync(main, close: false));
            main.Close();
            Assert.True(await EndsAsync(second, ProcessEnd), "The browser process outlived the main window.");
        }
        finally { main.Close(); }
    });

    private static MainWindow BuildMainWindow()
    {
        WpfTestHost.EnsureStyles("AccessibleStyles", "ThemedControls");
        var imap     = new StubImapMailService();
        var accounts = new StubAccountService();
        var creds    = new StubCredentialService();
        var store    = new StubLocalStoreService();
        var config   = new StubConfigService();
        var registry = new StubCommandRegistry();
        var vm = new MainViewModel(imap, accounts, creds, store, new StubOAuthService(),
            new StubSyncService(), config, registry, new StubViewService(), new StubRuleService(),
            new StubSmtpService(), rowLayoutService: new StubRowLayoutService());
        return new MainWindow(vm, new StubSmtpService(), accounts, creds, imap,
            new StubOAuthService(), registry, new StubContactService(), config, store,
            new StubViewService(), new StubRuleService(), new StubTemplateService(),
            new StubFeatureGate());
    }

    private static uint? KeptProcess(MainWindow main) => (GetField(main, "_keptBrowser") as KeptBrowser)?.ProcessId;

    /// <summary>Opens a message in its own window as the main window does, closes it, and returns its browser process.</summary>
    /// <param name="focus">Whether focus reaches the message. Raised by hand, as the WebView2 raises it: a test
    /// run's window doesn't always get the foreground.</param>
    private static async Task<uint> OpenMessageWindowAsync(MainWindow main, bool focus = true, bool close = true)
    {
        var message = new MailMessageSummary { Subject = "Hello", MessageId = "<1@example.com>" };
        Method(main, "OpenMessageInNewWindow").Invoke(main, [message, null, null]);
        var open = Assert.IsType<List<MessageWindow>>(GetField(main, "_openMessageWindows"), exactMatch: false);
        var window = open[^1];
        try
        {
            var body = Assert.IsType<WebView2>(window.FindName("MessageBody"), exactMatch: false);
            await UntilAsync(() => body.CoreWebView2 != null, "The message window's browser never started.");
            if (focus) body.RaiseEvent(new RoutedEventArgs(UIElement.GotFocusEvent));
            return body.CoreWebView2!.BrowserProcessId;
        }
        finally
        {
            // The window may have had the foreground and real focus, so this is set rather than assumed.
            if (!focus) typeof(MessageWindow).GetProperty(nameof(MessageWindow.BrowserHasHadFocus), BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, false);
            if (close) window.Close();
        }
    }

    private static Task InitReadingPaneAsync(MainWindow main) =>
        (Task)Method(main, "InitReadingPaneWebViewAsync").Invoke(main, null)!;

    private static MethodInfo Method(MainWindow main, string name)
    {
        var method = main.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(method);
        return method!;
    }

    private static FieldInfo Field(string name)
    {
        var field = typeof(MainWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        return field!;
    }

    private static object? GetField(MainWindow main, string name) => Field(name).GetValue(main);

    private static void SetField(MainWindow main, string name, object? value) => Field(name).SetValue(main, value);

    /// <summary>Kills the browser process and waits until WebView2 has let go of its data folder, so another can start.</summary>
    private static async Task CrashAsync(CoreWebView2Environment env, uint processId)
    {
        var released = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnExited(object? sender, CoreWebView2BrowserProcessExitedEventArgs e)
        {
            if (e.BrowserProcessId == processId) released.TrySetResult();
        }
        env.BrowserProcessExited += OnExited;
        try
        {
            using (var browser = Process.GetProcessById((int)processId)) browser.Kill();
            await released.Task.WaitAsync(ProcessEnd);
        }
        finally { env.BrowserProcessExited -= OnExited; }
    }

    private static async Task UntilAsync(Func<bool> condition, string otherwise)
    {
        var until = DateTime.UtcNow + ProcessEnd;
        while (!condition() && DateTime.UtcNow < until) await Task.Delay(50);
        Assert.True(condition(), otherwise);
    }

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
            CoreWebView2Environment? env = null;
            Run(async () =>
            {
                env = await CoreWebView2Environment.CreateAsync(null, dir);
                // Loads the runtime, so that a slow first start is reported as that.
                await OpenAndCloseAsync(env, window);
            }, Startup, "WebView2 did not start");
            Run(() => act(env!, window), Body, "The test did not finish");
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
            window.Close();
            try { Directory.Delete(dir, recursive: true); } catch { /* WebView2 may still hold its data folder */ }
        }
    }

    private static void Run(Func<Task> operation, TimeSpan limit, string otherwise)
    {
        var task = operation();
        var frame = new DispatcherFrame();
        task.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
        var timer = new DispatcherTimer(limit, DispatcherPriority.Normal, (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
        Assert.True(task.IsCompleted, $"{otherwise} within {limit.TotalSeconds:0} s.");
        task.GetAwaiter().GetResult();
    }
}

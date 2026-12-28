using System;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using QuickMail.Services;

namespace QuickMail.Helpers;

/// <summary>
/// Holds one empty WebView2 that no one sees, so that the browser process message windows share
/// stays running between them (#1481).
///
/// The process ends with the last WebView2 in it. With messages opened in their own windows and no
/// reading pane, closing a message ended it and the next message started a new one. A screen reader
/// has to attach to each new process, and when focus reached the message before it had, the message
/// was not read and the arrow keys said nothing in it.
///
/// Only for when the reading pane has no WebView2 of its own: one that does keeps the process running.
/// UI thread only, as WebView2 is.
/// </summary>
internal sealed class KeptBrowser : IDisposable
{
    /// <summary>
    /// HWND_MESSAGE. WebView2 documents it as the parent for a WebView that is never shown. A child of
    /// the main window would be one more document there for a screen reader to find.
    /// </summary>
    private static readonly IntPtr MessageOnlyParent = new(-3);

    private CoreWebView2Controller? _controller;
    private Task? _starting;
    private bool _disposed;

    /// <summary>The browser process held open, or null while there is none.</summary>
    internal uint? ProcessId { get; private set; }

    /// <summary>
    /// Starts the browser unless it is running or starting. Safe to call before every message window:
    /// a browser process that crashed is replaced by the next call. Never throws; without it, a message
    /// window starts its own process as it always could.
    /// </summary>
    internal Task StartAsync(CoreWebView2Environment environment)
    {
        if (_disposed || _controller != null) return Task.CompletedTask;
        if (_starting is { IsCompleted: false }) return _starting;
        return _starting = CreateAsync(environment);
    }

    private async Task CreateAsync(CoreWebView2Environment environment)
    {
        CoreWebView2Controller? controller = null;
        try
        {
            controller = await environment.CreateCoreWebView2ControllerAsync(MessageOnlyParent);
            if (_disposed)   // closed, or the reading pane took over, while it was starting
            {
                Close(controller);
                return;
            }
            controller.IsVisible = false;
            var core = controller.CoreWebView2;
            var started = controller;
            core.ProcessFailed += (_, e) =>
            {
                if (e.ProcessFailedKind != CoreWebView2ProcessFailedKind.BrowserProcessExited) return;
                LogService.Log($"KeptBrowser: the browser process ended ({e.Reason})");
                // WebView2 has closed the controller already; the next message window starts another.
                if (!ReferenceEquals(_controller, started)) return;
                _controller = null;
                ProcessId = null;
            };
            ProcessId = core.BrowserProcessId;
            _controller = controller;
        }
        catch (Exception ex)
        {
            LogService.Log("KeptBrowser: could not start", ex);
            Close(controller);
        }
    }

    public void Dispose()
    {
        _disposed = true;
        var controller = _controller;
        _controller = null;
        ProcessId = null;
        Close(controller);
    }

    private static void Close(CoreWebView2Controller? controller)
    {
        try { controller?.Close(); }
        catch (Exception ex) { LogService.Log("KeptBrowser: could not close", ex); }
    }
}

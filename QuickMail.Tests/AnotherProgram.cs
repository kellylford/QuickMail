using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// A small window of another process, for tests that leave QuickMail for another program. It closes with this object.
/// </summary>
internal sealed class AnotherProgram : IDisposable
{
    // The first PowerShell on a CI machine once showed no window in 30 seconds.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(120);

    private readonly string _title = "QuickMail test program " + Guid.NewGuid().ToString("N");
    private readonly Process _process;

    public AnotherProgram()
    {
        // Windows PowerShell is on every Windows, and a form in it is a window of that process. Notepad's can belong to
        // a different process from the one started.
        _process = Process.Start(new ProcessStartInfo("powershell.exe",
            ["-NoProfile", "-NonInteractive", "-Command",
             "Add-Type -AssemblyName System.Windows.Forms; $f = New-Object System.Windows.Forms.Form; " +
             $"$f.Text = '{_title}'; $f.Width = 240; $f.Height = 120; [System.Windows.Forms.Application]::Run($f)"])
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        })!;
    }

    /// <summary>Waits for the window and gives it the foreground, with no key press: an Alt here would open QuickMail's menu bar.</summary>
    public void TakeForeground()
    {
        var waited = Stopwatch.StartNew();
        IntPtr window;
        while ((window = FindWindow(null, _title)) == IntPtr.Zero)
        {
            Assert.False(_process.HasExited, "the other program ended by itself.");
            // The processor time tells a slow start from one that is stuck.
            if (waited.Elapsed >= Patience)
                Assert.Fail($"the other program showed no window; it has used {_process.TotalProcessorTime.TotalSeconds:F1}s of processor time.");
            Thread.Sleep(50);
        }
        while (RealMouse.ForegroundWindow != window)
        {
            Assert.True(waited.Elapsed < Patience, "the other program did not get the foreground.");
            RealMouse.RestoreForeground(window);
            Thread.Sleep(50);
        }
    }

    public void Dispose()
    {
        if (!_process.HasExited) _process.Kill();
        _process.WaitForExit(10_000);
        _process.Dispose();
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr FindWindow(string? className, string title);
}

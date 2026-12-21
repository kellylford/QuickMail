using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using QuickMail.Services;

namespace QuickMail.Helpers;

/// <summary>
/// Puts a window QuickMail has just shown in the foreground, for a window opened on behalf of another
/// program: an email file opened from File Explorer (#939, #1151). The window is shown while Explorer has
/// the foreground, and Windows' foreground lock keeps a background process from taking it, so Show alone
/// left the window behind Explorer with a flashing taskbar button. The launch that asked for it passes on
/// its own right to take the foreground (SingleInstanceService), or this process has it, having just been
/// started by Explorer; this uses it. Where QuickMail has no such right (the user has gone to another
/// program since), Windows refuses, exactly as it refused Show, and nothing changes.
/// </summary>
public static class WindowForeground
{
    public static void BringToFront(Window window)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero || NativeMethods.GetForegroundWindow() == hwnd) return;
            if (!NativeMethods.SetForegroundWindow(hwnd))
                LogService.Debug($"WindowForeground: Windows kept {window.GetType().Name} out of the foreground");
        }
        catch (Exception ex)
        {
            LogService.Debug($"WindowForeground: {ex.Message}");
        }
    }

    /// <summary>
    /// Restores a minimized window to the state it had before it was minimized, maximized included,
    /// as Windows does for a window chosen from the taskbar. Setting WindowState to Normal would bring
    /// a maximized window back at its restore size instead.
    /// </summary>
    public static void RestoreFromMinimized(Window window)
    {
        if (window.WindowState != WindowState.Minimized) return;
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) { window.WindowState = WindowState.Normal; return; }
        NativeMethods.ShowWindow(hwnd, SwRestore);
    }

    private const int SwRestore = 9;

    private static class NativeMethods
    {
        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetForegroundWindow(IntPtr hWnd);
    }
}

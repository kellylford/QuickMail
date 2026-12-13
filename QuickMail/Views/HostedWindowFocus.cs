using System;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace QuickMail.Views;

/// <summary>
/// Whether Win32 keyboard focus is inside a hosted window, such as a WebView2's. WPF reports nothing
/// focused while it is (#672), which also describes a window where nothing has focus at all, so the
/// two can only be told apart by asking Windows.
/// </summary>
internal static class HostedWindowFocus
{
    [DllImport("user32.dll")]
    private static extern IntPtr GetFocus();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsChild(IntPtr hWndParent, IntPtr hWnd);

    /// <summary>The window with keyboard focus on this thread's input, for /debug logging; zero for none.</summary>
    public static IntPtr FocusedWindow() => GetFocus();

    /// <summary>
    /// True when the window with keyboard focus on this thread's input is <paramref name="host"/>'s own
    /// window or one inside it (the browser's windows are children of a WebView2's host window). False
    /// when focus is elsewhere, nowhere, or the host has no window yet.
    /// </summary>
    public static bool IsWithin(HwndHost host)
    {
        var hostWindow = host.Handle;
        if (hostWindow == IntPtr.Zero) return false;
        var focused = GetFocus();
        return focused != IntPtr.Zero && (focused == hostWindow || IsChild(hostWindow, focused));
    }
}

using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace QuickMail.Views;

/// <summary>
/// A key pressed inside a WebView2 reaches WPF in WebView2's AcceleratorKeyPressed callback, with the
/// browser process waiting for the answer. A command run there that opens a modal dialog holds the
/// callback open for as long as the dialog is up. So the windows that host a WebView2 queue the command
/// instead, and ask here, when its turn comes, whether it should still run.
/// </summary>
internal static class BodyKeyRelay
{
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowEnabled(IntPtr hWnd);

    /// <summary>
    /// False once <paramref name="window"/> has closed, or while a modal dialog has it disabled. A modal's
    /// own message loop runs queued work, so a second key queued behind the one that opened the dialog
    /// would otherwise run under it: a second dialog, or the window closed beneath the first.
    /// </summary>
    public static bool CanRun(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        return handle != IntPtr.Zero && IsWindowEnabled(handle);
    }
}

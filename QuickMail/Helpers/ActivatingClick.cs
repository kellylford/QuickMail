using System;
using System.Runtime.InteropServices;

namespace QuickMail.Helpers;

/// <summary>
/// Whether a click in a window's content is what activated it (#1555). WPF does not see a click in the message's page, so
/// this comes from Windows' own message. Going back to where the user was would undo the click.
/// </summary>
internal static class ActivatingClick
{
    public const int ActivateMessage = 0x0006;   // WM_ACTIVATE

    private const int ClickActive = 2;   // WA_CLICKACTIVE
    private const int HitTest = 0x0084;  // WM_NCHITTEST
    private const int Client = 1;        // HTCLIENT

    /// <summary>
    /// For a <see cref="ActivateMessage"/>. A click on the title bar activates a window too, and says nothing about where in
    /// it the user wants to be. The pointer alone does not tell either: it can rest on the page during Alt+Tab.
    /// </summary>
    public static bool IsInContent(IntPtr hwnd, IntPtr wParam) => IsInContent(wParam, () => HitTestAtThePointer(hwnd));

    internal static bool IsInContent(IntPtr wParam, Func<int> hitTest) =>
        (wParam.ToInt64() & 0xFFFF) == ClickActive && hitTest() == Client;

    /// <summary>
    /// Whether that click was in a window hosted in this one, as the message's page is. Focus in the page then came from
    /// the click, and otherwise from Windows, which gives it back there without the page saying so.
    /// </summary>
    public static bool IsInAHostedWindow(IntPtr hwnd) => GetCursorPos(out var at) && WindowFromPoint(at) != hwnd;

    // Not GetMessagePos, which can hold an old position.
    private static int HitTestAtThePointer(IntPtr hwnd) =>
        GetCursorPos(out var at)
            ? (int)SendMessage(hwnd, HitTest, IntPtr.Zero, (IntPtr)((at.Y << 16) | (at.X & 0xFFFF)))
            : 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT point);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr WindowFromPoint(POINT point);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);
}

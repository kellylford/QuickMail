using System;
using System.Runtime.InteropServices;
using System.Windows;

namespace QuickMail.Tests;

/// <summary>
/// Real keyboard and mouse input through Windows' <c>SendInput</c>, for the few tests whose claim
/// is about what WPF does with input from an actual device: which device it records as the most
/// recent one, and the <c>WM_CONTEXTMENU</c> that <c>DefWindowProc</c> raises for Shift+F10. A
/// synthesized <c>KeyEventArgs</c> raised inside WPF goes through neither. Only for tests gated by
/// <see cref="InputTests"/>: the input goes to whatever window is in the foreground.
/// </summary>
internal static class OsInput
{
    public const ushort VK_SHIFT = 0x10;
    public const ushort VK_RETURN = 0x0D;
    public const ushort VK_TAB = 0x09;
    public const ushort VK_F10 = 0x79;

    private const uint INPUT_MOUSE = 0;
    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const uint MOUSEEVENTF_MOVE = 0x0001;
    private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
    private const uint MOUSEEVENTF_ABSOLUTE = 0x8000;
    private const uint MOUSEEVENTF_VIRTUALDESK = 0x4000;

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT { public uint type; public InputUnion u; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, INPUT[] inputs, int size);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;

    // The arrow, Home, End, Page, Insert and Delete keys of the separate cluster are extended keys
    // on a real keyboard. Sent without the flag they arrive as the numeric keypad's, which a screen
    // reader running in the test VM (NVDA's desktop layout) takes for its own review commands, so the
    // app never saw them.
    private static bool IsExtended(ushort vk) => vk is >= 0x21 and <= 0x28 or 0x2D or 0x2E;

    private static INPUT Key(ushort vk, bool up) => new()
    {
        type = INPUT_KEYBOARD,
        u = new InputUnion
        {
            ki = new KEYBDINPUT
            {
                wVk = vk,
                dwFlags = (up ? KEYEVENTF_KEYUP : 0) | (IsExtended(vk) ? KEYEVENTF_EXTENDEDKEY : 0),
            },
        },
    };

    private static INPUT Mouse(int x, int y, uint flags) => new()
    {
        type = INPUT_MOUSE,
        u = new InputUnion { mi = new MOUSEINPUT { dx = x, dy = y, dwFlags = flags } },
    };

    private static void Send(params INPUT[] inputs)
    {
        var sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
        if (sent != inputs.Length)
            throw new InvalidOperationException($"SendInput sent {sent} of {inputs.Length} events (error {Marshal.GetLastWin32Error()}).");
    }

    public const ushort VK_MENU = 0x12;   // Alt
    public const ushort VK_UP = 0x26;
    public const ushort VK_CONTROL = 0x11;
    public const ushort VK_HOME = 0x24;
    public const ushort VK_END = 0x23;
    public const ushort VK_A = 0x41;
    public const ushort VK_D = 0x44;
    public const ushort VK_N = 0x4E;
    public const ushort VK_P = 0x50;
    public const ushort VK_E = 0x45;
    public const ushort VK_M = 0x4D;
    public const ushort VK_T = 0x54;
    public const ushort VK_SPACE = 0x20;
    public const ushort VK_BACK = 0x08;
    public const ushort VK_J = 0x4A;
    public const ushort VK_K = 0x4B;
    public const ushort VK_S = 0x53;
    public const ushort VK_U = 0x55;
    public const ushort VK_W = 0x57;
    public const ushort VK_X = 0x58;
    public const ushort VK_OEM_3 = 0xC0;   // ` on a US keyboard
    public const ushort VK_F7 = 0x76;
    public const ushort VK_OEM_COMMA = 0xBC;
    public const ushort VK_F = 0x46;
    public const ushort VK_LEFT = 0x25;
    public const ushort VK_RIGHT = 0x27;
    public const ushort VK_DOWN = 0x28;
    public const ushort VK_ESCAPE = 0x1B;
    public const ushort VK_DELETE = 0x2E;
    public const ushort VK_0 = 0x30;
    public const ushort VK_1 = 0x31;
    public const ushort VK_2 = 0x32;
    public const ushort VK_3 = 0x33;
    public const ushort VK_F4 = 0x73;
    public const ushort VK_F6 = 0x75;

    /// <summary>Presses and releases <paramref name="vk"/> with Ctrl held around it.</summary>
    public static void PressCtrlKey(ushort vk) =>
        Send(Key(VK_CONTROL, false), Key(vk, false), Key(vk, true), Key(VK_CONTROL, true));

    /// <summary>Presses and releases <paramref name="vk"/>, holding Shift around it if asked.</summary>
    public static void PressKey(ushort vk, bool shift = false)
    {
        if (shift)
            Send(Key(VK_SHIFT, false), Key(vk, false), Key(vk, true), Key(VK_SHIFT, true));
        else
            Send(Key(vk, false), Key(vk, true));
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr window);

    /// <summary>
    /// Makes <paramref name="window"/> the foreground window, so keys sent next reach it. A WPF
    /// window can report <c>IsActive</c> while another process holds the foreground: measured with
    /// the first window a freshly started test process shows, where every key went elsewhere.
    /// Windows refuses <c>SetForegroundWindow</c> to a background process; an Alt press and release,
    /// sent while the other window still has the keys, lifts that lock, as it does for a person.
    /// </summary>
    public static bool TakeForeground(IntPtr window)
    {
        if (GetForegroundWindow() == window) return true;
        // Once, and given time to arrive before the switch: SendInput only queues, and an Alt that
        // lands after it would put the window being tested into menu mode.
        Send(Key(VK_MENU, false), Key(VK_MENU, true));
        System.Threading.Thread.Sleep(100);
        for (var i = 0; i < 20 && GetForegroundWindow() != window; i++)
        {
            SetForegroundWindow(window);
            System.Threading.Thread.Sleep(50);
        }
        return GetForegroundWindow() == window;
    }

    /// <summary>Presses and releases <paramref name="vk"/> with Ctrl, Shift or both held around it.</summary>
    public static void PressKeyWith(ushort vk, bool ctrl, bool shift)
    {
        var inputs = new System.Collections.Generic.List<INPUT>();
        if (ctrl) inputs.Add(Key(VK_CONTROL, false));
        if (shift) inputs.Add(Key(VK_SHIFT, false));
        inputs.Add(Key(vk, false));
        inputs.Add(Key(vk, true));
        if (shift) inputs.Add(Key(VK_SHIFT, true));
        if (ctrl) inputs.Add(Key(VK_CONTROL, true));
        Send(inputs.ToArray());
    }

    /// <summary>Presses and releases <paramref name="vk"/> with Alt held around it.</summary>
    public static void PressAltKey(ushort vk) =>
        Send(Key(VK_MENU, false), Key(vk, false), Key(vk, true), Key(VK_MENU, true));

    /// <summary>Alt let go of a moment after the key, as a hand does.</summary>
    public static void PressAltKeySlowly(ushort vk, int after)
    {
        Send(Key(VK_MENU, false));
        System.Threading.Thread.Sleep(30);
        Send(Key(vk, false), Key(vk, true));
        System.Threading.Thread.Sleep(after);
        Send(Key(VK_MENU, true));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public int Size, Flags;
        public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public int L, T, R, B;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr window, [Out] char[] name, int size);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vk);

    /// <summary>Whether Windows is in a menu, and what has its focus.</summary>
    public static string ThreadState()
    {
        var info = new GuiThreadInfo { Size = Marshal.SizeOf<GuiThreadInfo>() };
        if (!GetGUIThreadInfo(0, ref info)) return "unknown";
        string Class(IntPtr w) { var b = new char[200]; return new string(b, 0, GetClassNameW(w, b, 200)); }
        return $"flags 0x{info.Flags:X} (menu 4, system menu 8), focus {Class(info.Focus)}, active {Class(info.Active)}, menu owner {info.MenuOwner}, Alt {GetAsyncKeyState(VK_MENU):X}";
    }

    /// <summary>Presses and releases <paramref name="vk"/> with Ctrl and Alt held around it.</summary>
    public static void PressCtrlAltKey(ushort vk) =>
        Send(Key(VK_CONTROL, false), Key(VK_MENU, false), Key(vk, false), Key(vk, true), Key(VK_MENU, true), Key(VK_CONTROL, true));

    /// <summary>Moves the pointer to <paramref name="screen"/> (physical pixels).</summary>
    public static void MoveTo(Point screen)
    {
        // Absolute coordinates are 0..65535 across the virtual desktop.
        int left = GetSystemMetrics(76), top = GetSystemMetrics(77);
        int width = GetSystemMetrics(78), height = GetSystemMetrics(79);
        var x = (int)Math.Round((screen.X - left) * 65535.0 / (width - 1));
        var y = (int)Math.Round((screen.Y - top) * 65535.0 / (height - 1));
        Send(Mouse(x, y, MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK));
    }

    /// <summary>
    /// Moves the pointer to the top-left corner of the virtual desktop, away from a centred test
    /// window. A menu that opens under the pointer has the item beneath it hovered, and in menu
    /// mode WPF focuses a hovered item (issue #864).
    /// </summary>
    public static void ParkPointer() =>
        // Absolute 0,0 with VIRTUALDESK is the virtual desktop's top-left, whatever its origin.
        Send(Mouse(0, 0, MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK));

    /// <summary>Right-clicks at <paramref name="screen"/> (physical pixels).</summary>
    public static void RightClickAt(Point screen)
    {
        MoveTo(screen);
        Send(Mouse(0, 0, MOUSEEVENTF_RIGHTDOWN), Mouse(0, 0, MOUSEEVENTF_RIGHTUP));
    }
}

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Xunit;

namespace QuickMail.Tests;

/// <summary>Setup shared by the tests that send real keys to a window.</summary>
internal static class InputTestWindow
{
    /// <summary>
    /// Makes <paramref name="window"/> active and the foreground window, with no menu left open by
    /// the Alt that <see cref="OsInput.TakeForeground"/> may send. IsActive alone is not enough:
    /// keys go to the foreground window, and a test window can be active without it.
    /// </summary>
    public static void TakeForeground(Window window, string label)
    {
        window.Activate();
        var handle = new WindowInteropHelper(window).Handle;
        Assert.True(OsInput.TakeForeground(handle), $"{label} setup: the window never became the foreground window");
        Assert.True(PumpUntil(() => window.IsActive), $"{label} setup: the window never became active");
        for (var i = 0; i < 10; i++) { Drain(); System.Threading.Thread.Sleep(10); }
        if (Keyboard.FocusedElement is MenuItem)
        {
            OsInput.PressKey(OsInput.VK_ESCAPE);
            Assert.True(PumpUntil(() => Keyboard.FocusedElement is not MenuItem), $"{label} setup: a menu stayed open");
        }
    }

    public static bool PumpUntil(Func<bool> condition, int timeoutMs = 5000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) return false;
            Drain();
            System.Threading.Thread.Sleep(10);
        }
        return true;
    }

    private static void Drain()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(
            DispatcherPriority.SystemIdle, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }
}

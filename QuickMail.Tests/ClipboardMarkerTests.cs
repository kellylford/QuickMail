using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using QuickMail.Services;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The real clipboard, asked which copied messages it holds (#1511) and whether it holds any (#1478). With the
/// input tests, so that it never replaces what a person has copied on the machine they work on.
/// </summary>
[Collection("WpfTests")]
public class ClipboardMarkerTests
{
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void SomethingElseOnTheClipboardIsReadAsNoMarker()
    {
        var clipboard = new ClipboardService();
        Assert.True(clipboard.SetMarker("one"), "setup: the clipboard could not be set");
        Assert.True(clipboard.TryGetMarker(out var marker));
        Assert.Equal("one", marker);

        Assert.True(clipboard.SetText("something else"), "setup: the clipboard could not be set");
        Assert.True(clipboard.TryGetMarker(out marker));
        Assert.Null(marker);

        Clipboard.Clear();
        Assert.True(clipboard.TryGetMarker(out marker));
        Assert.Null(marker);
    }

    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void AClipboardAnotherProgramHasOpenIsNotReadAsReplaced()
    {
        var clipboard = new ClipboardService();
        Assert.True(clipboard.SetMarker("one"), "setup: the clipboard could not be set");

        WhileAnotherProgramHasTheClipboard(() =>
        {
            Assert.False(clipboard.TryGetMarker(out var busy));
            Assert.Null(busy);
        });

        Assert.True(clipboard.TryGetMarker(out var marker));
        Assert.Equal("one", marker);
    }

    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ItSaysWhetherCopiedMessagesAreStillThere()
    {
        var clipboard = new ClipboardService();
        Assert.True(clipboard.SetMarker("one"), "setup: the clipboard could not be set");
        Assert.True(clipboard.HasMarker());

        Assert.True(clipboard.SetText("something else"), "setup: the clipboard could not be set");
        Assert.False(clipboard.HasMarker());
        Clipboard.Clear();
        Assert.False(clipboard.HasMarker());
    }

    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ItAnswersAtOnceWhileAnotherProgramHasTheClipboardOpen()
    {
        var clipboard = new ClipboardService();
        Assert.True(clipboard.SetMarker("one"), "setup: the clipboard could not be set");

        WhileAnotherProgramHasTheClipboard(() =>
        {
            var asked = Stopwatch.StartNew();
            Assert.True(clipboard.HasMarker());
            Assert.True(asked.ElapsedMilliseconds < 150, $"it took {asked.ElapsedMilliseconds} ms");
        });
    }

    private static void WhileAnotherProgramHasTheClipboard(Action action)
    {
        using var held = new ManualResetEventSlim();
        using var done = new ManualResetEventSlim();
        var opened = false;
        // Opened for a window, as another program does: with none, a second opening in this process succeeds.
        using var window = new HwndSource(new HwndSourceParameters("clipboard holder") { ParentWindow = new IntPtr(-3) });
        var owner = window.Handle;
        var holder = new Thread(() =>
        {
            for (var i = 0; i < 50 && !(opened = OpenClipboard(owner)); i++) Thread.Sleep(20);
            held.Set();
            done.Wait();
            if (opened) CloseClipboard();
        });
        holder.Start();
        try
        {
            held.Wait(TestContext.Current.CancellationToken);
            Assert.True(opened, "setup: the clipboard could not be opened");
            Assert.False(OpenClipboard(IntPtr.Zero), "setup: the clipboard is not held");
            action();
        }
        finally
        {
            done.Set();
            holder.Join();
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenClipboard(IntPtr owner);

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseClipboard();
}

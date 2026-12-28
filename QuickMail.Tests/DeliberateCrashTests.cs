using System;
using System.Runtime.InteropServices;
using Xunit;

namespace QuickMail.Tests;

/// <summary>Temporary (#1560): crashes the test process to prove CI keeps the evidence.</summary>
public sealed class DeliberateCrashTests
{
    private static string? Mode => Environment.GetEnvironmentVariable("QUICKMAIL_DELIBERATE_CRASH"); // set by the Test step only

    [StaFact]
    public void EndsTheProcess()
    {
        if (Mode == "failfast") Environment.FailFast("Deliberate crash, to prove CI keeps the evidence (#1560).");
    }

    private delegate void FlsCallback(IntPtr data);
    private static readonly FlsCallback Callback = static _ => GC.KeepAlive(new object());

    /// <summary>The real crash: managed code called while this test's thread is ending.</summary>
    [StaFact]
    public void RunsManagedCodeAsItsThreadEnds()
    {
        if (Mode != "thread-exit") return;
        var slot = FlsAlloc(Marshal.GetFunctionPointerForDelegate(Callback));
        Assert.True(FlsSetValue(slot, 1));
    }

    [DllImport("kernel32.dll")]
    private static extern uint FlsAlloc(IntPtr callback);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FlsSetValue(uint slot, nint value);
}

using System.Runtime.InteropServices;

namespace QuickMail.Tests;

/// <summary>
/// Turns off Windows' text services on a thread that had WPF windows, before it ends (#1560).
///
/// <para>
/// WPF gives every text box a text store, which the text services call when the thread loses focus. It takes them
/// out as the Dispatcher shuts down, except one whose text box the garbage collector has just found: its finalizer
/// asks the Dispatcher to do it, and a Dispatcher that is shutting down never does. The text services then stay on.
/// Windows turns them off as the thread ends, which can call the store after .NET has let the thread go, and from
/// .NET 10 that ends the process: "Attempt to execute managed code after the .NET runtime thread state has been
/// destroyed." Turning them off first makes the same call while the thread can still run it.
/// </para>
///
/// <para>This is a fault in WPF: https://github.com/dotnet/wpf/issues/11785.</para>
/// </summary>
internal static class StaTextServices
{
    /// <summary>Call on the thread itself, once its Dispatcher has shut down and nothing else will run on it.</summary>
    /// <returns>How many times they had been left on: 0 if WPF turned them off, or they never were on.</returns>
    public static int TurnOff()
    {
        if (TF_GetThreadMgr(out var manager) != 0 || manager is null) return 0;
        try
        {
            // Each Activate needs its own Deactivate, which fails when none is left. The limit is a backstop.
            var leftOn = 0;
            while (leftOn < 100 && manager.Deactivate() == 0) leftOn++;
            return leftOn;
        }
        finally { Marshal.ReleaseComObject(manager); }
    }

    /// <summary>Gives the thread's own manager, and none if the thread never had one.</summary>
    [DllImport("msctf.dll")]
    private static extern int TF_GetThreadMgr(out ITfThreadMgr? manager);

    /// <summary>The first two methods, in the order Windows declares them. The rest are not needed.</summary>
    [ComImport, Guid("aa80e801-2021-11d2-93e0-0060b067b86e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITfThreadMgr
    {
        [PreserveSig] int Activate(out int clientId);
        [PreserveSig] int Deactivate();
    }
}

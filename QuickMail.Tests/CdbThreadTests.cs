using System;
using System.Globalization;
using QuickMail.Tools.ThreadSnapshot;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Reading cdb's stacks for the crash report (#1560). The report is only ever needed on the run that
/// crashed, so a form of output it can't read would otherwise be found out too late.
/// </summary>
public sealed class CdbThreadTests
{
    [Theory]
    [InlineData("", "")]               // cdb from the Windows SDK, as on GitHub's runners
    [InlineData("0a ", "0b ")]         // with frame numbers
    [InlineData("   AMD64 ", " ARM64EC ")]   // the Store version on an Arm64 machine
    public void TheCrashedThreadAndItsFramesAreRead(string first, string second)
    {
        var threads = CdbThread.Parse(
        [
            "Loading Dump File [C:\\somewhere\\crash-1.dmp]",
            "00007ff8`f0fd4d54 c3              ret",
            ".  0  Id: 1198.90ac Suspend: 0 Teb: 000000bc`75f8e000 Unfrozen",
            "Child-SP          RetAddr               Call Site",
            first + "000000bc`7617e570 00007ff8`ec5768dc     ntdll!NtWaitForMultipleObjects+0x14",
            second + "000000bc`7617e580 00007ff8`ec6973a8     0x00007fff`7f001234",
            "",
            "  10  Id: 1198.228c Suspend: 0 Teb: 000000bc`75fa4000 Unfrozen \"A.Test(key: \"F6\")\"",
            first + "000000bc`7707f2a0 00007fff`deb8993e     coreclr!LaunchCreateDump+0xb4",
            second + "(Inline Function) --------`--------     coreclr!OsAttachThread+0xd14ac",
            "quit:",
        ], address => address == 0x7fff7f001234 ? "Some.Test.Method()" : null);

        Assert.Equal(2, threads.Count);
        Assert.False(threads[0].Crashed);
        Assert.Equal("OS thread 0x90ac (37036)", threads[0].Header);
        Assert.Equal(["ntdll!NtWaitForMultipleObjects+0x14", "[managed] Some.Test.Method()"], threads[0].Frames);
        Assert.True(threads[1].Crashed);
        Assert.Equal(string.Create(CultureInfo.InvariantCulture, $"OS thread 0x228c ({0x228c}) \"A.Test(key: \"F6\")\""), threads[1].Header);
        Assert.Equal(["coreclr!LaunchCreateDump+0xb4", "coreclr!OsAttachThread+0xd14ac"], threads[1].Frames);
    }
}

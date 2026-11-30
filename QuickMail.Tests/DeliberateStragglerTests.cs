using System;
using System.Runtime.CompilerServices;
using System.Threading;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Deliberately makes xunit force the test process to exit (#1138), so the workflow's
/// <c>thread-watch-proof</c> job can show that Tools/ThreadSnapshot names the culprit on exactly that
/// path. Each test runs only when <c>QUICKMAIL_DELIBERATE_STRAGGLER</c> names it, which nothing but
/// that job does, and skips otherwise; a normal run is not touched.
/// </summary>
/// <remarks>
/// Two ways to hold a process past its last test, which xunit reports identically ("Foreground
/// threads were left running"): a foreground thread that never ends, and a <c>ProcessExit</c> handler
/// that holds the shutdown well past the forced exit. The report has to name the parked method in both.
/// </remarks>
public sealed class DeliberateStragglerTests
{
    public const string EnvVar = "QUICKMAIL_DELIBERATE_STRAGGLER";

    private static void SkipUnless(string mode) =>
        Assert.SkipUnless(string.Equals(Environment.GetEnvironmentVariable(EnvVar), mode, StringComparison.Ordinal),
            $"Runs only when {EnvVar}={mode}: it makes xunit force-exit the run, to prove the thread watch (#1138).");

    [Fact]
    public void LeavesAForegroundThreadRunning()
    {
        SkipUnless("thread");
        // Foreground and never ends, which is the point.
        new Thread(DeliberateStragglerParksHere) { IsBackground = false, Name = "Deliberate straggler (#1138)" }.Start();
    }

    [Fact]
    public void HangsProcessExit()
    {
        SkipUnless("process-exit");
        AppDomain.CurrentDomain.ProcessExit += (_, _) => DeliberateProcessExitHangParksHere();
    }

    // Not inlined, so these names are on the stacks the report must show.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void DeliberateStragglerParksHere() => Thread.Sleep(Timeout.Infinite);

    // Past xunit's forced exit at 11 s, but not forever: a ProcessExit handler that never returns also
    // blocks xunit's Environment.Exit, and nothing then ends the process or `dotnet test` (seen in CI).
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void DeliberateProcessExitHangParksHere() => Thread.Sleep(TimeSpan.FromSeconds(20));
}

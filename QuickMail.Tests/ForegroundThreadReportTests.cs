using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using Microsoft.Diagnostics.Runtime;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The foreground thread report (#1138) is only ever needed on the CI run that fails, so it has to be
/// proven to work before then: given a foreground thread that stays, it names it and shows its stack,
/// and a foreground thread that ends between the two snapshots is left out. Real ClrMD against this
/// test process, no fakes.
/// </summary>
/// <remarks>
/// In WpfTests, which runs alone: a snapshot may briefly suspend the process's threads, and must not
/// land in the middle of a timing- or focus-sensitive test.
/// </remarks>
[Collection("WpfTests")]
public sealed class ForegroundThreadReportTests
{
    [Fact]
    public void TryWrite_NamesAForegroundThreadThatStays_AndLeavesOutOneThatEnds()
    {
        var path = Path.Combine(Path.GetTempPath(), $"QuickMailForegroundReport-{Guid.NewGuid():N}.txt");
        // Not `using`: disposed only once their threads are known to have ended. A starved thread that
        // touched a disposed event would throw on a raw thread and take the test host down.
        var stayStarted = new ManualResetEventSlim(false);
        var stayRelease = new ManualResetEventSlim(false);
        var endStarted = new ManualResetEventSlim(false);
        var endRelease = new ManualResetEventSlim(false);
        // Deliberately foreground: they are what the report looks for. Released and joined below.
        var stays = new Thread(() => HoldUntilReleased(stayStarted, stayRelease))
        {
            IsBackground = false,
            Name = "ForegroundThreadReportTests stays",
        };
        var ends = new Thread(() => EndsBetweenSnapshots(endStarted, endRelease))
        {
            IsBackground = false,
            Name = "ForegroundThreadReportTests ends",
        };
        stays.Start();
        ends.Start();
        IReadOnlyCollection<int> suspects = [];
        try
        {
            var ct = TestContext.Current.CancellationToken;
            Assert.True(stayStarted.Wait(TimeSpan.FromSeconds(10), ct), "The thread that stays never started.");
            Assert.True(endStarted.Wait(TimeSpan.FromSeconds(10), ct), "The thread that ends never started.");

            var clock = Stopwatch.StartNew();
            var wrote = ForegroundThreadReport.TryWrite(path, "in a test", TimeSpan.FromMilliseconds(200), first =>
            {
                suspects = first;
                endRelease.Set();
                ends.Join(TimeSpan.FromSeconds(10));
            }, out var failure);
            TestContext.Current.TestOutputHelper?.WriteLine($"Report written in {clock.ElapsedMilliseconds} ms.");

            // Unproven where ClrMD cannot snapshot this process (an x64 test host emulated on Arm64, say):
            // say so rather than fail. Any other failure, and every success, is asserted on.
            if (failure is not null
                && (failure is NotSupportedException or ClrDiagnosticsException
                    || failure.GetType().Namespace?.StartsWith("Microsoft.Diagnostics", StringComparison.Ordinal) == true))
                Assert.Skip($"ClrMD could not snapshot this process here: {failure.GetType().Name}: {failure.Message}");
            Assert.Null(failure);

            Assert.True(wrote, "No report, with a foreground thread alive.");
            var report = File.ReadAllText(path);
            TestContext.Current.TestOutputHelper?.WriteLine(report);
            Assert.Contains(stays.ManagedThreadId, suspects);
            Assert.Contains(ends.ManagedThreadId, suspects);
            Assert.Contains($"Managed thread {stays.ManagedThreadId},", report, StringComparison.Ordinal);
            Assert.Contains(nameof(HoldUntilReleased), report, StringComparison.Ordinal);
            Assert.DoesNotContain($"Managed thread {ends.ManagedThreadId},", report, StringComparison.Ordinal);
            Assert.DoesNotContain(nameof(EndsBetweenSnapshots), report, StringComparison.Ordinal);
        }
        finally
        {
            stayRelease.Set();
            endRelease.Set();
            // Never leave a foreground thread behind: that is the failure the report exists for.
            var stayEnded = stays.Join(TimeSpan.FromSeconds(10));
            var endEnded = ends.Join(TimeSpan.FromSeconds(10));
            if (!stayEnded) stays.IsBackground = true;
            if (!endEnded) ends.IsBackground = true;
            if (stayEnded) { stayStarted.Dispose(); stayRelease.Dispose(); }
            if (endEnded) { endStarted.Dispose(); endRelease.Dispose(); }
            try { File.Delete(path); } catch { /* best effort */ }
        }
    }

    // Not inlined, so their frames are on the stacks the report shows.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void HoldUntilReleased(ManualResetEventSlim started, ManualResetEventSlim release)
    {
        started.Set();
        release.Wait(TimeSpan.FromSeconds(60));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void EndsBetweenSnapshots(ManualResetEventSlim started, ManualResetEventSlim release)
    {
        started.Set();
        release.Wait(TimeSpan.FromSeconds(60));
    }
}

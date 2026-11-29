using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The foreground thread report (#1138) is only ever needed on the CI run that fails, so it has to be
/// proven to work before then: given a foreground thread, it names it and shows its stack. Real ClrMD
/// against this test process, no fakes.
/// </summary>
public sealed class ForegroundThreadReportTests
{
    [Fact]
    public void Write_NamesAForegroundThread_WithItsStack()
    {
        var path = Path.Combine(Path.GetTempPath(), $"QuickMailForegroundReport-{Guid.NewGuid():N}.txt");
        using var started = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        // Deliberately foreground: it is what the report looks for. Released and joined below.
        var straggler = new Thread(() => HoldUntilReleased(started, release))
        {
            IsBackground = false,
            Name = "ForegroundThreadReportTests straggler",
        };
        straggler.Start();
        try
        {
            Assert.True(started.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken), "The straggler thread never started.");

            var clock = Stopwatch.StartNew();
            var wrote = ForegroundThreadReport.Write(path, "in a test");
            TestContext.Current.TestOutputHelper?.WriteLine($"Report written in {clock.ElapsedMilliseconds} ms.");

            Assert.True(wrote, "No report, with a foreground thread alive.");
            var report = File.ReadAllText(path);
            TestContext.Current.TestOutputHelper?.WriteLine(report);
            Assert.DoesNotContain("failed:", report, StringComparison.Ordinal);
            Assert.Contains($"Managed thread {straggler.ManagedThreadId},", report, StringComparison.Ordinal);
            Assert.Contains(nameof(HoldUntilReleased), report, StringComparison.Ordinal);
        }
        finally
        {
            release.Set();
            // Never leave a foreground thread behind: that is the failure the report exists for.
            if (!straggler.Join(TimeSpan.FromSeconds(10))) straggler.IsBackground = true;
            try { File.Delete(path); } catch { /* best effort */ }
        }
    }

    // Not inlined, so its frame is on the stack the report shows.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void HoldUntilReleased(ManualResetEventSlim started, ManualResetEventSlim release)
    {
        started.Set();
        release.Wait(TimeSpan.FromSeconds(60));
    }
}

using System;
using System.IO;
using QuickMail.Tools.ThreadSnapshot;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The test assembly writes the marker and Tools/ThreadSnapshot reads it (#1138); these check that
/// the two agree, since a mismatch would leave the watcher waiting forever and the report unwritten
/// on exactly the run that needs it. The watcher's snapshot itself is proven end to end by the
/// workflow's <c>thread-watch-proof</c> job, against a deliberate straggler (DeliberateStragglerTests).
/// </summary>
public sealed class ForegroundThreadReportTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"QuickMailTestsDone-{Guid.NewGuid():N}.txt");

    public void Dispose()
    {
        try { File.Delete(_path); } catch (IOException) { /* best effort */ }
    }

    [Fact]
    public void TheWatcherReadsTheProcessAndTimeTheAssemblyWrites()
    {
        var before = DateTime.UtcNow;
        ForegroundThreadReport.MarkTestsDone(_path);

        Assert.True(Marker.TryRead(_path, out var marker), File.ReadAllText(_path));
        Assert.Equal(Environment.ProcessId, marker.Pid);
        Assert.InRange(marker.LastTest, before.AddSeconds(-1), DateTime.UtcNow.AddSeconds(1));
        Assert.Equal(DateTimeKind.Utc, marker.LastTest.Kind);
        Assert.Null(marker.ProcessExit);
        // The thread that loaded this assembly is a real, nonzero OS thread id.
        Assert.NotNull(marker.MainThreadOsId);
        Assert.NotEqual(0u, marker.MainThreadOsId);
    }

    [Fact]
    public void TheWatcherReadsWhenProcessExitWasRaised()
    {
        ForegroundThreadReport.MarkTestsDone(_path);
        ForegroundThreadReport.MarkProcessExit(_path);

        Assert.True(Marker.TryRead(_path, out var marker), File.ReadAllText(_path));
        Assert.NotNull(marker.ProcessExit);
        Assert.True(marker.ProcessExit >= marker.LastTest);
    }

    [Fact]
    public void AnotherProcessesExit_IsNotTakenForTheRunsOwn()
    {
        // The VSTest adapter's discovery process runs this assembly too, and exits before the tests run.
        File.WriteAllText(_path, $"processExit.{Environment.ProcessId + 1}={DateTime.UtcNow:O}{Environment.NewLine}");
        ForegroundThreadReport.MarkTestsDone(_path);

        Assert.True(Marker.TryRead(_path, out var marker), File.ReadAllText(_path));
        Assert.Null(marker.ProcessExit);
    }

    [Fact]
    public void AMarkerWithoutTheTimeIsNotReadYet()
    {
        Assert.False(Marker.TryRead(_path, out _));
        File.WriteAllText(_path, $"pid={Environment.ProcessId}{Environment.NewLine}");
        Assert.False(Marker.TryRead(_path, out _));
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using Microsoft.Diagnostics.Runtime;
using Xunit;

// Disposed once every test in the assembly has run: the moment to start watching for stragglers.
[assembly: AssemblyFixture(typeof(QuickMail.Tests.ForegroundThreadWatch))]

namespace QuickMail.Tests;

/// <summary>
/// Names the foreground threads still alive after the last test, with their stacks.
///
/// <para>
/// xunit waits about ten seconds at the end of a run for foreground threads, then forces the process
/// to exit and fails a run in which every test passed: <c>[FATAL ERROR] TestPipelineException</c>,
/// "Foreground threads were left running, forcing process exit" in the trx. That says nothing about
/// WHICH thread, it strikes only some CI runs, and it has never reproduced in the test VM — so the
/// only place to catch the culprit is the run that fails. Marking Xunit.StaFact's threads background
/// (<see cref="ShutDownStaDispatcherAttribute"/>) was not enough on its own.
/// </para>
///
/// <para>
/// Off unless <c>QUICKMAIL_FOREGROUND_THREAD_REPORT</c> names a file; CI sets it and uploads the
/// file with the trx.
/// </para>
///
/// <para>
/// <b>When it runs (#1138).</b> This used to take its snapshot in <see cref="AppDomain.ProcessExit"/>,
/// raised by xunit's forced exit, and on the one run that hit the failure it wrote nothing. Under
/// <c>dotnet test</c> the test assembly runs in a child process that xunit's Visual Studio adapter
/// launches, and the adapter kills it 15 s (the 10 s wait plus 5) after it is done with the run, while
/// the forced exit only begins 11 s after <c>ConsoleRunner.Run</c> returns (a 1 s pause plus the 10 s
/// wait). That left the ProcessExit handler at most about four seconds for a ClrMD snapshot and a
/// stack walk of the whole test process before the kill, and a kill leaves no file and no error. So the
/// report is now taken by the watch that <see cref="ForegroundThreadWatch"/> starts once the last test
/// has run: a first snapshot <see cref="WatchDelay"/> later, and a second at <see cref="ConfirmAt"/>,
/// both before the forced exit. Only threads foreground in both are reported, so a thread that was
/// merely finishing on a slow clean run is not mistaken for a straggler. A process that exits before
/// the first snapshot writes nothing and takes no snapshot at all.
/// </para>
///
/// <para>
/// ProcessExit takes a snapshot itself only when the watch never started (a run that never reached
/// the end of its tests). Otherwise it tells the watch the process is exiting, which ends a watch that
/// is still waiting, and waits briefly for one that is mid-snapshot.
/// </para>
/// </summary>
internal static class ForegroundThreadReport
{
    public const string EnvVar = "QUICKMAIL_FOREGROUND_THREAD_REPORT";

    /// <summary>
    /// When the first snapshot is taken, after the last test: past the moment a clean run's process
    /// has exited, and well before xunit's forced exit (11 s) and the adapter's kill (15 s).
    /// </summary>
    public static readonly TimeSpan WatchDelay = TimeSpan.FromSeconds(4);

    /// <summary>
    /// When the confirming second snapshot is taken, after the last test. Two snapshots with stacks took
    /// 2.9 s on a CI runner, so at 7 s the second ends near 10 s, still before the forced exit at 11 s.
    /// </summary>
    public static readonly TimeSpan ConfirmAt = TimeSpan.FromSeconds(7);

    private static int _watchStarted;
    private static int _writing;
    private static readonly ManualResetEventSlim Exiting = new(false);
    private static readonly ManualResetEventSlim Finished = new(false);
    private static int _loaderThreadId = -1;

    private static string? ReportPath =>
        Environment.GetEnvironmentVariable(EnvVar) is { } path && !string.IsNullOrWhiteSpace(path) ? path : null;

    // A module initializer in a test assembly is the one hook that runs before any test and in every
    // runner, which is what registering a process-exit handler needs.
    [SuppressMessage("Usage", "CA2255:The 'ModuleInitializer' attribute should not be used in libraries",
        Justification = "Test assembly, not a library; the handler must be in place before any test runs.")]
    [ModuleInitializer]
    internal static void Register()
    {
        // The test assembly is the entry assembly, so this is normally the main thread. It is waiting
        // for the others at exit, foreground by nature, and not a straggler.
        _loaderThreadId = Environment.CurrentManagedThreadId;
        var path = ReportPath;
        if (path is null) return;
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            Exiting.Set();
            if (Volatile.Read(ref _watchStarted) == 0)
            {
                // The tests never reached their end, so there is no watch: this is the only chance.
                if (Interlocked.Exchange(ref _writing, 1) == 0)
                    TryWrite(path, "at process exit", null, null, out _);
            }
            else
            {
                // A waiting watch ends at once on Exiting; one mid-snapshot gets the time the adapter allows.
                Finished.Wait(TimeSpan.FromSeconds(3));
            }
        };
    }

    /// <summary>Starts the watch, if the report is on. Called once the last test has run.</summary>
    internal static void StartWatch()
    {
        var path = ReportPath;
        if (path is null || Interlocked.Exchange(ref _watchStarted, 1) != 0) return;
        var sinceLastTest = Stopwatch.StartNew();
        new Thread(() =>
        {
            try
            {
                // Exited cleanly before the first snapshot: nothing to report, and no snapshot taken.
                if (Exiting.Wait(WatchDelay)) return;
                if (Interlocked.Exchange(ref _writing, 1) != 0) return;
                var confirmAfter = ConfirmAt - sinceLastTest.Elapsed;
                TryWrite(path,
                    $"both {WatchDelay.TotalSeconds:0} s and {ConfirmAt.TotalSeconds:0} s after the last test",
                    confirmAfter > TimeSpan.Zero ? confirmAfter : TimeSpan.Zero, null, out _);
            }
            finally { Finished.Set(); }
        })
        {
            // Background, or it would be the very straggler it is looking for.
            IsBackground = true,
            Name = "Foreground thread report watch",
        }.Start();
    }

    /// <summary>
    /// Writes the managed stacks of the foreground threads other than the caller and the main thread
    /// to <paramref name="path"/>, if there are any. With <paramref name="confirmAfter"/>, a second
    /// snapshot is taken that long after the first, and only threads foreground in both are reported
    /// (<paramref name="betweenSnapshots"/> is told the first snapshot's managed thread ids); the wait
    /// ends early, reporting nothing, if the process starts to exit. Returns whether a file was
    /// written. Never throws: a failure is written to the file instead, and returned in
    /// <paramref name="failure"/>.
    /// </summary>
    internal static bool TryWrite(string path, string when, TimeSpan? confirmAfter,
        Action<IReadOnlyCollection<int>>? betweenSnapshots, out Exception? failure)
    {
        failure = null;
        try
        {
            var clock = Stopwatch.StartNew();
            var current = Environment.CurrentManagedThreadId;
            bool IsStraggler(int managedId) => managedId != current && managedId != _loaderThreadId;

            // Without a confirming snapshot, this one is the report; with one, it only names suspects.
            List<(ThreadKey Key, string Text)> reported;
            if (confirmAfter is { } wait)
            {
                var suspects = Snapshot(_ => true, null)
                    .Select(t => t.Key).Where(k => IsStraggler(k.ManagedId)).ToHashSet();
                if (suspects.Count == 0) return false;
                betweenSnapshots?.Invoke(suspects.Select(k => k.ManagedId).ToList());
                if (Exiting.Wait(wait)) return false;
                reported = Snapshot(t => !IsStraggler(t.ManagedThreadId) || suspects.Contains(Key(t)), Note);
            }
            else
            {
                reported = Snapshot(_ => true, Note);
            }
            if (!reported.Any(t => IsStraggler(t.Key.ManagedId))) return false;

            var report = new StringBuilder();
            report.AppendLine($"Foreground threads alive {when} ({DateTime.UtcNow:O}, process {Environment.ProcessId}):");
            foreach (var thread in reported) report.Append(thread.Text);
            report.AppendLine();
            report.AppendLine($"Snapshots and stacks took {clock.ElapsedMilliseconds} ms" +
                              (confirmAfter is { } c ? $", including {c.TotalMilliseconds:0} ms between the two." : "."));

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            File.WriteAllText(path, report.ToString());
            return true;

            string Note(ClrThread t) =>
                t.ManagedThreadId == current ? " (running this report)"
                : t.ManagedThreadId == _loaderThreadId ? " (loaded the test assembly: normally the main thread, waiting for the others)"
                : "";
        }
        catch (Exception ex)
        {
            failure = ex;
            // A diagnostic must never be the reason a run fails; say why it produced nothing instead.
            try { File.WriteAllText(path, $"Foreground thread report ({when}) failed: {ex}"); } catch { }
            return true;
        }
    }

    private readonly record struct ThreadKey(int ManagedId, uint OSId);

    private static ThreadKey Key(ClrThread t) => new(t.ManagedThreadId, t.OSThreadId);

    /// <summary>
    /// One snapshot of this process: its live foreground threads that <paramref name="include"/>
    /// accepts, each with its stack written out when <paramref name="note"/> is given.
    /// </summary>
    private static List<(ThreadKey Key, string Text)> Snapshot(Func<ClrThread, bool> include, Func<ClrThread, string>? note)
    {
        using var target = DataTarget.CreateSnapshotAndAttach(Environment.ProcessId);
        if (target.ClrVersions.Length == 0)
            throw new NotSupportedException("ClrMD found no .NET runtime in the snapshot of this process.");
        using var runtime = target.ClrVersions[0].CreateRuntime();

        var threads = new List<(ThreadKey, string)>();
        foreach (var thread in runtime.Threads)
        {
            if (!thread.IsAlive || (thread.State & ClrThreadState.TS_Background) != 0 || !include(thread)) continue;
            var text = new StringBuilder();
            if (note is not null)
            {
                text.AppendLine();
                text.AppendLine($"Managed thread {thread.ManagedThreadId}, OS thread 0x{thread.OSThreadId:x}, " +
                                $"state {thread.State}{note(thread)}");
                foreach (var frame in thread.EnumerateStackTrace(includeContext: false, maxFrames: 60))
                    text.AppendLine("    " + (frame.Method?.Signature ?? frame.FrameName ?? frame.Kind.ToString()));
            }
            threads.Add((Key(thread), text.ToString()));
        }
        return threads;
    }
}

/// <summary>
/// Assembly fixture whose only job is to know when the last test has run, and start
/// <see cref="ForegroundThreadReport"/>'s watch then. Public because xunit constructs it.
/// </summary>
public sealed class ForegroundThreadWatch : IDisposable
{
    public void Dispose() => ForegroundThreadReport.StartWatch();
}

using System;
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
/// launches, and the adapter kills it 15 s (the 10 s wait plus 5) after the run ends, while the forced
/// exit only begins 11 s after (a 1 s pause plus the 10 s wait). That left the ProcessExit handler
/// about four seconds for a ClrMD snapshot and a stack walk of the whole test process before the kill,
/// and a kill leaves no file and no error. So the report is now taken by
/// <see cref="ForegroundThreadWatch"/>, <see cref="WatchDelay"/> after the last test, well inside both
/// deadlines. A process that is still alive by then has something holding it; one that is not has
/// already exited and writes nothing. ProcessExit remains only as a fallback for a run in which the
/// watch never started, and otherwise waits briefly for a report already being written.
/// </para>
/// </summary>
internal static class ForegroundThreadReport
{
    public const string EnvVar = "QUICKMAIL_FOREGROUND_THREAD_REPORT";

    /// <summary>
    /// How long after the last test the snapshot is taken: past the moment a clean run's process has
    /// exited, and well before xunit's forced exit (11 s) and the adapter's kill (15 s).
    /// </summary>
    public static readonly TimeSpan WatchDelay = TimeSpan.FromSeconds(4);

    private const int Idle = 0, Writing = 1, Done = 2;
    private static int _state = Idle;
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
            if (Interlocked.CompareExchange(ref _state, Writing, Idle) == Idle)
            {
                try { Write(path, "at process exit"); }
                finally { Volatile.Write(ref _state, Done); Finished.Set(); }
            }
            else
            {
                // The watch is writing (or has written) the report: give it the time the adapter allows.
                Finished.Wait(TimeSpan.FromSeconds(3));
            }
        };
    }

    /// <summary>Starts the watch, if the report is on. Called once the last test has run.</summary>
    internal static void StartWatch()
    {
        var path = ReportPath;
        if (path is null) return;
        new Thread(() =>
        {
            Thread.Sleep(WatchDelay);
            if (Interlocked.CompareExchange(ref _state, Writing, Idle) != Idle) return;
            try { Write(path, $"{WatchDelay.TotalSeconds:0} s after the last test"); }
            finally { Volatile.Write(ref _state, Done); Finished.Set(); }
        })
        {
            // Background, or it would be the very straggler it is looking for.
            IsBackground = true,
            Name = "Foreground thread report watch",
        }.Start();
    }

    /// <summary>
    /// Writes every live foreground thread's managed stack to <paramref name="path"/>, if any thread
    /// other than the caller and the main thread is foreground; otherwise writes nothing. Returns
    /// whether it wrote one. Never throws.
    /// </summary>
    internal static bool Write(string path, string when)
    {
        try
        {
            var clock = Stopwatch.StartNew();
            var current = Environment.CurrentManagedThreadId;
            using var target = DataTarget.CreateSnapshotAndAttach(Environment.ProcessId);
            using var runtime = target.ClrVersions[0].CreateRuntime();

            var foreground = runtime.Threads
                .Where(t => t.IsAlive && (t.State & ClrThreadState.TS_Background) == 0)
                .ToList();
            if (foreground.All(t => t.ManagedThreadId == current || t.ManagedThreadId == _loaderThreadId))
                return false;

            var report = new StringBuilder();
            report.AppendLine($"Foreground threads alive {when} ({DateTime.UtcNow:O}, process {Environment.ProcessId}):");
            foreach (var thread in foreground)
            {
                var note = thread.ManagedThreadId == current ? " (running this report)"
                    : thread.ManagedThreadId == _loaderThreadId ? " (loaded the test assembly: normally the main thread, waiting for the others)"
                    : "";
                report.AppendLine();
                report.AppendLine($"Managed thread {thread.ManagedThreadId}, OS thread 0x{thread.OSThreadId:x}, " +
                                  $"state {thread.State}{note}");
                foreach (var frame in thread.EnumerateStackTrace(includeContext: false, maxFrames: 60))
                    report.AppendLine("    " + (frame.Method?.Signature ?? frame.FrameName ?? frame.Kind.ToString()));
            }
            report.AppendLine();
            report.AppendLine($"Snapshot and stacks took {clock.ElapsedMilliseconds} ms.");

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            File.WriteAllText(path, report.ToString());
            return true;
        }
        catch (Exception ex)
        {
            // A diagnostic must never be the reason a run fails; say why it produced nothing instead.
            try { File.WriteAllText(path, $"Foreground thread report ({when}) failed: {ex}"); } catch { }
            return true;
        }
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

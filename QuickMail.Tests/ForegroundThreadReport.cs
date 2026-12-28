using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Xunit;

// Disposed once every test in the assembly has run: the moment the watcher starts its clock.
[assembly: AssemblyFixture(typeof(QuickMail.Tests.TestsDoneMarker))]

namespace QuickMail.Tests;

/// <summary>
/// The test assembly's half of the report on what keeps the test process alive after its last test
/// (#1138). The other half, which takes the snapshots, is <c>Tools/ThreadSnapshot</c>, run by
/// <c>scripts/run-unit-tests.ps1</c> as a separate process.
///
/// <para>
/// xunit fails a run in which every test passed if the process is still alive 11 s after the run
/// returns: <c>[FATAL ERROR] TestPipelineException</c>, "Foreground threads were left running, forcing
/// process exit". That is a timer, not a look at the threads: it fires for anything that holds the
/// process, a foreground thread or a hang in shutdown alike. Two snapshots taken inside this process
/// (at <c>ProcessExit</c>, then by a watch thread after the last test that looked only at foreground
/// threads besides the main one and stood down once <c>ProcessExit</c> was raised) found nothing on
/// the runs that failed, so the snapshot moved out of process, where it depends on nothing here being
/// able to run and covers every thread.
/// </para>
///
/// <para>
/// All this side does is write the marker file named by <c>QUICKMAIL_TESTS_DONE_MARKER</c>: the
/// process id and the time when the last test has run, and a line when <c>ProcessExit</c> is raised,
/// which tells the watcher whether every foreground thread had already ended. Off when the variable is
/// unset. Writing a few lines cannot hang or take long, which is the point.
/// </para>
/// </summary>
internal static class ForegroundThreadReport
{
    public const string MarkerEnvVar = "QUICKMAIL_TESTS_DONE_MARKER";

    private static string? MarkerPath =>
        Environment.GetEnvironmentVariable(MarkerEnvVar) is { } path && !string.IsNullOrWhiteSpace(path) ? path : null;

    // A module initializer in a test assembly is the one hook that runs before any test and in every
    // runner, so this handler is registered ahead of any a test adds. It runs first, then, and a later
    // handler that hangs cannot keep it from recording that shutdown began.
    [SuppressMessage("Usage", "CA2255:The 'ModuleInitializer' attribute should not be used in libraries",
        Justification = "Test assembly, not a library; the handler must be in place before any test runs.")]
    [ModuleInitializer]
    internal static void Register()
    {
        // The test assembly is the entry assembly, so this is the main thread: the one that returns from
        // Main and then waits for the others (ProcessExit handlers run on the finalizer thread). The watcher can't tell it
        // from outside (its managed thread id is not reliably 1), so it is told.
        _mainThreadOsId = GetCurrentThreadId();
        if (MarkerPath is not { } path) return;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => MarkProcessExit(path);
    }

    private static uint _mainThreadOsId;

    [DllImport("kernel32.dll")]
    internal static extern uint GetCurrentThreadId();

    /// <summary>Records that the last test has run. Called once, by <see cref="TestsDoneMarker"/>.</summary>
    internal static void MarkTestsDone()
    {
        if (MarkerPath is { } path) MarkTestsDone(path);
    }

    // One write, so the watcher never reads the process id without the time.
    internal static void MarkTestsDone(string path) =>
        TryAppend(path, string.Join(Environment.NewLine,
            $"pid={Environment.ProcessId}",
            $"mainThread={_mainThreadOsId.ToString(CultureInfo.InvariantCulture)}",
            $"lastTest={DateTime.UtcNow:O}"));

    // Keyed by process: the VSTest adapter also runs this assembly in a discovery process first, which
    // exits before the tests start and must not be taken for the run's own shutdown.
    internal static void MarkProcessExit(string path) =>
        TryAppend(path, $"processExit.{Environment.ProcessId}={DateTime.UtcNow:O}");

    private static void TryAppend(string path, string lines)
    {
        // A diagnostic must never be the reason a run fails, so every exception is caught.
#pragma warning disable CA1031
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            File.AppendAllText(path, lines + Environment.NewLine);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Could not write {path}: {ex.Message}"));
        }
#pragma warning restore CA1031
    }
}

/// <summary>
/// Assembly fixture whose only job is to know when the last test has run. xunit disposes assembly
/// fixtures when the assembly finishes, before <c>ConsoleRunner.Run</c> returns and so before the
/// forced-exit timer starts. Public because xunit constructs it.
/// </summary>
public sealed class TestsDoneMarker : IDisposable
{
    public void Dispose() => ForegroundThreadReport.MarkTestsDone();
}

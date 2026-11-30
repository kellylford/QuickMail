using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Diagnostics.Runtime;
using Microsoft.Win32.SafeHandles;

namespace QuickMail.Tools.ThreadSnapshot;

/// <summary>
/// Says what is keeping the unit-test process alive after its last test (#1138).
///
/// <para>
/// xunit fails a run in which every test passed if the test process is still alive 11 s after the
/// run returns ("Foreground threads were left running, forcing process exit"). It does not look at
/// threads at all: the message is a timer, and it fires for anything that keeps the process from
/// exiting, a foreground thread or a hang in shutdown alike.
/// </para>
///
/// <para>
/// Two reports taken inside the test process found nothing on the runs that failed. The first was
/// taken at <c>ProcessExit</c> and was outrun by the adapter's kill; the second watched from inside
/// after the last test, ignored background threads and the main thread, and stood down as soon as
/// <c>ProcessExit</c> was raised, so a process hung in its own shutdown left it nothing to report.
/// This watcher runs as a separate process: it depends on nothing in the test process being able to
/// run, is not killed with it, and reports every managed thread, background ones and the main thread
/// included.
/// </para>
///
/// <para>
/// The test assembly writes the marker file (<c>QUICKMAIL_TESTS_DONE_MARKER</c>) when its last test
/// has run, with its process id and the time, and adds a line when <c>ProcessExit</c> is raised. The
/// watcher waits for that marker; if the process is still alive <see cref="FirstAt"/> after the last
/// test, it writes the report and a small minidump, takes a second snapshot at <see cref="SecondAt"/>,
/// and then notes when the process finally exited. A clean run exits well before the first snapshot,
/// and nothing is written.
/// </para>
/// </summary>
internal static class Program
{
    /// <summary>After the last test: past a clean run's exit, and well before xunit's forced exit at 11 s.</summary>
    private static TimeSpan FirstAt = TimeSpan.FromSeconds(5);

    /// <summary>The second snapshot, to tell what is stuck from what is merely moving.</summary>
    private static TimeSpan SecondAt = TimeSpan.FromSeconds(8);

    /// <summary>How long after the last test to keep waiting to see the process exit (the adapter kills it near 15 s).</summary>
    private static TimeSpan ExitWatchUntil = TimeSpan.FromSeconds(40);

    private static int Main(string[] args)
    {
        string? marker = null, output = null, dump = null;
        for (var i = 0; i + 1 < args.Length; i += 2)
        {
            switch (args[i])
            {
                case "--marker": marker = args[i + 1]; break;
                case "--out": output = args[i + 1]; break;
                case "--dump": dump = args[i + 1]; break;
                case "--first": FirstAt = TimeSpan.FromSeconds(double.Parse(args[i + 1], CultureInfo.InvariantCulture)); break;
                case "--second": SecondAt = TimeSpan.FromSeconds(double.Parse(args[i + 1], CultureInfo.InvariantCulture)); break;
                default: Console.Error.WriteLine($"Unknown argument {args[i]}"); return 2;
            }
        }
        if (marker is null || output is null)
        {
            Console.Error.WriteLine("Usage: ThreadSnapshot --marker <file> --out <report> [--dump <file>] [--first s] [--second s]");
            return 2;
        }

        Log($"waiting for {marker}");
        Marker m;
        while (!Marker.TryRead(marker, out m)) Thread.Sleep(200);
        Log($"the last test ran at {m.LastTest:O} in process {m.Pid}");

        Process proc;
        try { proc = Process.GetProcessById(m.Pid); }
        catch (ArgumentException) { Log("the test process had already exited."); return 0; }
        using var _ = proc;

        if (WaitForExitUntil(proc, m.LastTest + FirstAt))
        {
            Log($"the test process exited {Since(m.LastTest)} after the last test; nothing to report.");
            return 0;
        }

        var report = new StringBuilder();
        report.AppendLine($"The test process ({m.Pid}) was still alive {FirstAt.TotalSeconds:0} s after its last test ran ({m.LastTest:O}).");
        report.AppendLine("xunit force-exits a process still alive 11 s after the run, whatever is holding it, and calls that");
        report.AppendLine("\"Foreground threads were left running\". Every managed thread is listed below, foreground ones first.");
        Snapshot(report, m.Pid, marker, m.LastTest, "First snapshot");
        Write(output, report);

        if (dump is not null)
        {
            report.AppendLine();
            report.AppendLine(WriteMinidump(proc, dump));
            Write(output, report);
        }

        if (WaitForExitUntil(proc, m.LastTest + SecondAt))
        {
            report.AppendLine();
            report.AppendLine($"The process exited {Since(m.LastTest)} after the last test, before the second snapshot: a slow exit, not a hang.");
        }
        else
        {
            Snapshot(report, m.Pid, marker, m.LastTest, "Second snapshot");
        }
        Write(output, report);

        report.AppendLine();
        report.AppendLine(WaitForExitUntil(proc, m.LastTest + ExitWatchUntil)
            ? $"The test process exited {Since(m.LastTest)} after the last test."
            : $"The test process was still alive {Since(m.LastTest)} after the last test, when this watcher stopped waiting.");
        Write(output, report);
        Log($"report written to {output}");
        return 0;
    }

    private static void Snapshot(StringBuilder report, int pid, string markerPath, DateTime lastTest, string title)
    {
        report.AppendLine();
        report.AppendLine($"== {title}, {Since(lastTest)} after the last test ({DateTime.UtcNow:O})");
        if (Marker.TryRead(markerPath, out var m) && m.ProcessExit is { } exit)
            report.AppendLine($"ProcessExit had been raised {Seconds(exit - lastTest)} after the last test, so no foreground thread was left " +
                              "by then; what holds the process is in its shutdown (look at the main thread).");
        else
            report.AppendLine("ProcessExit had not been raised.");
        var clock = Stopwatch.StartNew();
        try
        {
            using var target = DataTarget.CreateSnapshotAndAttach(pid);
            if (target.ClrVersions.Length == 0)
            {
                report.AppendLine("ClrMD found no .NET runtime in the snapshot.");
                return;
            }
            using var runtime = target.ClrVersions[0].CreateRuntime();
            var live = runtime.Threads.Where(t => t.IsAlive).ToList();
            var foreground = live.Where(IsForeground).ToList();
            var stragglers = foreground.Where(t => t.ManagedThreadId != 1).ToList();
            report.AppendLine($"{live.Count} live managed threads, {foreground.Count} foreground; foreground besides the main thread: " +
                              (stragglers.Count == 0 ? "none" : string.Join(", ", stragglers.Select(t => t.ManagedThreadId))) + ".");
            foreach (var thread in foreground.Concat(live.Where(t => !IsForeground(t))))
            {
                report.AppendLine();
                var notes = new List<string> { IsForeground(thread) ? "foreground" : "background" };
                if (thread.ManagedThreadId == 1) notes.Add("managed id 1, normally the main thread");
                if (thread.IsFinalizer) notes.Add("finalizer");
                report.AppendLine($"Managed thread {thread.ManagedThreadId}, OS thread 0x{thread.OSThreadId:x} " +
                                  $"({string.Join(", ", notes)}), state {thread.State}");
                var frames = 0;
                foreach (var frame in thread.EnumerateStackTrace(includeContext: false, maxFrames: 80))
                {
                    report.AppendLine("    " + (frame.Method?.Signature ?? frame.FrameName ?? frame.Kind.ToString()));
                    frames++;
                }
                if (frames == 0) report.AppendLine("    (no managed frames: in native code, or not running managed code yet)");
            }
        }
        catch (Exception ex)
        {
            report.AppendLine($"The snapshot failed: {ex}");
        }
        report.AppendLine();
        report.AppendLine($"Snapshot and stacks took {clock.ElapsedMilliseconds} ms.");
    }

    private static bool IsForeground(ClrThread t) => (t.State & ClrThreadState.TS_Background) == 0;

    /// <summary>Thread list, stacks and modules only: a few MB, enough for native stacks with symbols.</summary>
    private static string WriteMinidump(Process proc, string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            using var file = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
            const int type = 0x0 /* Normal */ | 0x20 /* WithUnloadedModules */ | 0x1000 /* WithThreadInfo */;
            if (!MiniDumpWriteDump(proc.Handle, (uint)proc.Id, file.SafeFileHandle, type, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero))
                return $"Minidump failed: error {Marshal.GetLastPInvokeError()}.";
            return $"Minidump (native stacks of every thread) written to {path}, {file.Length / 1024} KB.";
        }
        catch (Exception ex)
        {
            return $"Minidump failed: {ex.Message}";
        }
    }

    [DllImport("dbghelp.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MiniDumpWriteDump(IntPtr hProcess, uint processId, SafeFileHandle hFile, int dumpType,
        IntPtr exceptionParam, IntPtr userStreamParam, IntPtr callbackParam);

    /// <summary>Waits until <paramref name="deadline"/> (UTC) for the process to exit; true if it has.</summary>
    private static bool WaitForExitUntil(Process proc, DateTime deadline)
    {
        var wait = deadline - DateTime.UtcNow;
        return wait <= TimeSpan.Zero ? proc.HasExited : proc.WaitForExit(wait);
    }

    private static void Write(string path, StringBuilder report)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, report.ToString());
    }

    private static string Since(DateTime utc) => Seconds(DateTime.UtcNow - utc);

    private static string Seconds(TimeSpan t) => $"{t.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture)} s";

    private static void Log(string text) => Console.WriteLine($"[thread watch] {text}");
}

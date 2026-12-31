using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.Diagnostics.Runtime;

namespace QuickMail.Tools.ThreadSnapshot;

/// <summary>
/// Turns the crash dump the runtime saved (<c>DOTNET_DbgEnableMiniDump</c>) into a text file of every
/// thread's stack (#1560).
///
/// <para>
/// The text is what CI uploads, not the dump. A dump is a copy of the process's memory and the
/// artifacts are public, so it could carry a credential that was in memory; see
/// <c>scripts/report-test-crash.ps1</c>. This writes only thread ids, thread names and the names of
/// the functions on each stack: no arguments, locals, registers or memory.
/// </para>
///
/// <para>
/// Native stacks matter most. A thread that crashed because it ran managed code while it was ending has
/// lost its managed state already, so ClrMD has no stack for it; only a native debugger shows it. Hence
/// cdb, with the runtime's own symbols. Jitted methods cdb can't name are looked up here.
/// </para>
/// </summary>
internal static class CrashSummary
{
    /// <summary>Generous: the first run downloads the symbols of the runtime and of Windows.</summary>
    private static readonly TimeSpan CdbPatience = TimeSpan.FromMinutes(6);

    public static int Run(string dump, string output, string? cdb, string symbolCache)
    {
        var report = new StringBuilder();
        report.AppendLine(CultureInfo.InvariantCulture, $"Stacks from {Path.GetFileName(dump)}, saved {File.GetLastWriteTimeUtc(dump):O}.");
        report.AppendLine("Each thread is given by its Windows thread id, as in the crash text and test-threads.txt.");

        DataTarget? target = null;
        ClrRuntime? runtime = null;
        try
        {
            try
            {
                target = DataTarget.LoadDump(dump);
                if (target.ClrVersions.Length > 0) runtime = target.ClrVersions[0].CreateRuntime();
                else report.AppendLine("ClrMD found no .NET runtime in the dump.");
            }
            catch (Exception ex)
            {
                report.AppendLine($"ClrMD could not read the dump: {ex.Message}");
            }

            var native = Native(dump, cdb, symbolCache, runtime, report);
            // Written before the managed list too, so a fault there can't lose the native stacks.
            Write(output, report);
            if (runtime is not null) Managed(runtime, report);
            Write(output, report);
            return native ? 0 : 1;
        }
        finally
        {
            runtime?.Dispose();
            target?.Dispose();
        }
    }

    private static bool Native(string dump, string? cdb, string symbolCache, ClrRuntime? runtime, StringBuilder report)
    {
        if (cdb is null)
        {
            report.AppendLine("No native stacks: cdb.exe was not found.");
            return false;
        }
        List<string> lines;
        try { lines = RunCdb(cdb, dump, symbolCache); }
        catch (Exception ex)
        {
            report.AppendLine($"No native stacks: running cdb failed: {ex.Message}");
            return false;
        }

        var threads = CdbThread.Parse(lines, address =>
        {
            // One address that can't be looked up stays an address; it must not cost every stack.
            try { return runtime?.GetMethodByInstructionPointer(address)?.Signature; }
            catch (Exception) { return null; }
        });
        if (threads.Count == 0)
        {
            report.AppendLine("No native stacks: cdb printed none.");
            return false;
        }
        var crashed = threads.Where(t => t.Crashed).ToList();
        report.AppendLine();
        report.AppendLine(crashed.Count == 0
            ? "== No thread's stack shows the runtime saving the dump; the crash text may give a thread id"
            : "== The thread that crashed");
        foreach (var thread in crashed) thread.AppendTo(report);
        report.AppendLine();
        report.AppendLine("== Every other thread, native and managed frames together");
        foreach (var thread in threads.Where(t => !t.Crashed)) thread.AppendTo(report);
        return true;
    }

    private static List<string> RunCdb(string cdb, string dump, string symbolCache)
    {
        var start = new ProcessStartInfo(cdb) { RedirectStandardOutput = true, UseShellExecute = false };
        foreach (var arg in new[]
                 {
                     "-z", dump, "-y", $"srv*{symbolCache}*https://msdl.microsoft.com/download/symbols",
                     "-c", ".lines -d; ~*k 200; q",
                 })
            start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var lines = new List<string>();
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) lock (lines) lines.Add(e.Data); };
        process.BeginOutputReadLine();
        // Stopped if it takes too long; what it had printed by then is kept.
        if (!process.WaitForExit(CdbPatience)) process.Kill(entireProcessTree: true);
        process.WaitForExit();   // with no limit, this also waits for the last of the output
        lock (lines) return [.. lines];
    }

    private static void Managed(ClrRuntime runtime, StringBuilder report)
    {
        report.AppendLine();
        report.AppendLine("== Managed threads as the runtime lists them (one that was already ending has no stack here)");
        foreach (var thread in runtime.Threads.Where(t => t.IsAlive))
        {
            report.AppendLine();
            report.AppendLine(CultureInfo.InvariantCulture, $"Managed thread {thread.ManagedThreadId}, OS thread 0x{thread.OSThreadId:x} ({thread.OSThreadId}), state {thread.State}");
            try
            {
                foreach (var frame in thread.EnumerateStackTrace(includeContext: false, maxFrames: 200))
                    report.AppendLine("    " + (frame.Method?.Signature ?? frame.FrameName ?? frame.Kind.ToString()));
            }
            catch (Exception ex)
            {
                report.AppendLine($"    (reading this stack failed: {ex.Message})");
            }
        }
    }

    private static void Write(string path, StringBuilder report)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, report.ToString());
    }
}

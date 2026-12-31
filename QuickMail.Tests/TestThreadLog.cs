using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Records which Windows thread each test started on, so the thread a crash names can be matched to a
/// test (#1560).
///
/// <para>
/// When the runtime ends the process it prints the thread, as in <c>Thread: 8844 [0x228c]</c>, and
/// nothing else says whose thread that was: the tests that finished are in the trx without their
/// threads, and the one running is not there at all. Each line here is the time, the thread in that same
/// form, and the test. Windows reuses thread ids, so the LAST line for a thread is the one to read.
/// </para>
///
/// <para>
/// Off unless <c>QUICKMAIL_TEST_THREADS</c> names a file (<c>scripts/run-unit-tests.ps1</c> sets it). The
/// file is opened once and each line goes straight to Windows in one write, so it costs a few
/// microseconds a test and a crash loses nothing. Tests start in parallel, hence the lock.
/// </para>
/// </summary>
internal sealed class TestThreadLog : IDisposable
{
    public const string EnvVar = "QUICKMAIL_TEST_THREADS";

    private static readonly Lazy<TestThreadLog?> Run = new(OpenForRun);

    private readonly Lock _gate = new();
    private readonly FileStream _file;

    // bufferSize 0: nothing is held back in this process, where a crash would lose it.
    internal TestThreadLog(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        _file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete, bufferSize: 0);
    }

    /// <summary>The calling thread is about to run <paramref name="test"/>.</summary>
    public static void TestStarting(string test) => Run.Value?.Record(test);

    /// <summary>
    /// The calling thread was started by the current test rather than being the test's own. Called by
    /// the test helpers that put a window on a thread, which end with the test like the test's own do.
    /// </summary>
    public static void HelperThreadStarting(string name) =>
        Run.Value?.Record($"{TestContext.Current.Test?.TestDisplayName ?? "(no test)"} [thread: {name}]");

    internal void Record(string what)
    {
        // A diagnostic must never be the reason a test fails.
#pragma warning disable CA1031
        try
        {
            var id = ForegroundThreadReport.GetCurrentThreadId();
            var line = Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture,
                $"{DateTime.UtcNow:O}\t{id} [0x{id:x}]\t{OneLine(what)}{Environment.NewLine}"));
            lock (_gate) _file.Write(line);
        }
        catch (Exception) { /* the line is missing; the test goes on */ }
#pragma warning restore CA1031
    }

    /// <summary>A theory's name holds its arguments, which can be long or have line breaks in them.</summary>
    private static string OneLine(string name)
    {
        const int longest = 300;
        var text = name.Length <= longest ? name : name[..longest] + "...";
        return string.Create(text.Length, text, static (to, from) =>
        {
            for (var i = 0; i < to.Length; i++) to[i] = char.IsControl(from[i]) ? ' ' : from[i];
        });
    }

    private static TestThreadLog? OpenForRun()
    {
        if (Environment.GetEnvironmentVariable(EnvVar) is not { } path || string.IsNullOrWhiteSpace(path)) return null;
#pragma warning disable CA1031
        try { return new TestThreadLog(path); }
        catch (Exception ex)
        {
            Console.Error.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Could not open {path}: {ex.Message}"));
            return null;
        }
#pragma warning restore CA1031
    }

    public void Dispose() => _file.Dispose();
}

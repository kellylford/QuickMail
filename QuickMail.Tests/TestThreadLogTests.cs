using System;
using System.IO;
using System.Linq;
using System.Threading;
using Xunit;

namespace QuickMail.Tests;

/// <summary>The file that ties the thread named in a crash to a test (#1560).</summary>
public sealed class TestThreadLogTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"QuickMailTestThreads-{Guid.NewGuid():N}.txt");

    public void Dispose()
    {
        try { File.Delete(_path); } catch (IOException) { /* best effort */ }
    }

    [Fact]
    public void ThreadsWritingAtOnceEachKeepWholeLinesWithTheirOwnId()
    {
        const int threads = 8, each = 200;
        var ids = new uint[threads];
        using (var log = new TestThreadLog(_path))
        {
            var writers = Enumerable.Range(0, threads).Select(n => new Thread(() =>
            {
                ids[n] = ForegroundThreadReport.GetCurrentThreadId();
                for (var i = 0; i < each; i++) log.Record($"Writer{n}.Test{i}");
            }) { IsBackground = true }).ToList();
            writers.ForEach(t => t.Start());
            writers.ForEach(t => t.Join());

            // Read while the log is still open, as it is when a crash ends the process.
            using var reader = new StreamReader(new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
            var lines = reader.ReadToEnd().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(threads * each, lines.Length);
            for (var n = 0; n < threads; n++)
            {
                var mine = lines.Where(l => l.Contains($"\tWriter{n}.Test", StringComparison.Ordinal)).ToList();
                Assert.Equal(each, mine.Count);
                // The form the runtime prints a crashed thread in: "Thread: 8844 [0x228c]".
                Assert.All(mine, l => Assert.Equal($"{ids[n]} [0x{ids[n]:x}]", l.Split('\t')[1]));
            }
        }
    }

    [Fact]
    public void ANameWithLineBreaksOrALongArgumentStaysOnOneLine()
    {
        using (var log = new TestThreadLog(_path)) log.Record("A.Test(text: \"one\r\ntwo\t" + new string('x', 5000) + "\")");

        var line = Assert.Single(File.ReadAllLines(_path));
        Assert.Equal(3, line.Split('\t').Length);
        Assert.InRange(line.Length, 100, 400);
    }
}

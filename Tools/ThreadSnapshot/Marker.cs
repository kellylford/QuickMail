using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace QuickMail.Tools.ThreadSnapshot;

/// <summary>
/// The file the test assembly writes when its last test has run (QuickMail.Tests'
/// <c>ForegroundThreadReport</c>): <c>pid=</c>, <c>lastTest=</c> and <c>mainThread=</c> (the OS id of
/// the thread that loaded the assembly), and <c>processExit.&lt;pid&gt;=</c> from each process that
/// raises <c>ProcessExit</c>, of which only the one for <c>pid</c> counts. Also compiled into
/// QuickMail.Tests, whose tests check that this reads what that writes.
/// </summary>
internal readonly record struct Marker(int Pid, DateTime LastTest, DateTime? ProcessExit, uint? MainThreadOsId)
{
    /// <summary>False until the file exists and holds both the process id and the time.</summary>
    public static bool TryRead(string path, out Marker marker)
    {
        marker = default;
        string[] lines;
        try { lines = File.ReadAllLines(path); }
        catch (IOException) { return false; }               // not there yet, or still being written
        catch (UnauthorizedAccessException) { return false; }

        int? pid = null;
        DateTime? lastTest = null;
        uint? mainThread = null;
        var processExits = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            var eq = line.IndexOf('=', StringComparison.Ordinal);
            if (eq < 0) continue;
            var (key, value) = (line[..eq], line[(eq + 1)..]);
            if (key == "pid" && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var p)) pid = p;
            else if (key == "lastTest" && TryParseUtc(value, out var t)) lastTest = t;
            else if (key == "mainThread" && uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var mt)) mainThread = mt;
            // processExit.<pid>: the adapter's discovery process runs this assembly too, and exits first.
            else if (key.StartsWith("processExit.", StringComparison.Ordinal) && TryParseUtc(value, out var e))
                processExits[key["processExit.".Length..]] = e;
        }
        if (pid is null || lastTest is null) return false;
        marker = new Marker(pid.Value, lastTest.Value,
            processExits.TryGetValue(pid.Value.ToString(CultureInfo.InvariantCulture), out var exit) ? exit : null,
            mainThread);
        return true;
    }

    private static bool TryParseUtc(string value, out DateTime utc) =>
        DateTime.TryParse(value, CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out utc);
}

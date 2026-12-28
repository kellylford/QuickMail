using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace QuickMail.Tools.ThreadSnapshot;

/// <summary>
/// One thread's stack as cdb printed it. Also compiled into QuickMail.Tests, whose tests check it
/// against the forms different versions of cdb print.
/// </summary>
internal sealed partial record CdbThread(string Header, List<string> Frames)
{
    /// <summary>
    /// The runtime saves the dump from the thread that crashed, so that is the one waiting on
    /// createdump. The dump itself doesn't say: createdump passes no exception record.
    /// </summary>
    public bool Crashed => Frames.Any(f =>
        f.Contains("LaunchCreateDump", StringComparison.Ordinal) || f.Contains("CreateCrashDump", StringComparison.Ordinal) ||
        f.Contains("GenerateCrashDump", StringComparison.Ordinal));

    public void AppendTo(StringBuilder report)
    {
        report.AppendLine();
        report.AppendLine(Header);
        foreach (var frame in Frames) report.AppendLine("    " + frame);
    }

    /// <summary>
    /// Picks the thread headers and call sites out of cdb's output. Everything else it prints is left out
    /// on purpose, so nothing but names can reach the uploaded file.
    /// </summary>
    public static List<CdbThread> Parse(IEnumerable<string> lines, Func<ulong, string?> managedName)
    {
        var threads = new List<CdbThread>();
        foreach (var line in lines)
        {
            if (ThreadLine().Match(line) is { Success: true } header)
            {
                var name = header.Groups["name"].Value;
                var id = uint.Parse(header.Groups["tid"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                threads.Add(new CdbThread($"OS thread 0x{id:x} ({id}){(name.Length > 0 ? " " + name : "")}", []));
            }
            else if (threads.Count > 0 && FrameLine().Match(line) is { Success: true } frame)
            {
                var site = frame.Groups["site"].Value.Trim();
                if (AddressOnly().Match(site) is { Success: true } raw &&
                    ulong.TryParse(raw.Groups[1].Value.Replace("`", "", StringComparison.Ordinal), NumberStyles.HexNumber,
                        CultureInfo.InvariantCulture, out var address) &&
                    managedName(address) is { } method)
                    site = "[managed] " + method;
                threads[^1].Frames.Add(site);
            }
        }
        return threads;
    }

    // "   3  Id: 1198.228c Suspend: 0 Teb: 000000d1`5e2f4000 Unfrozen "real-mouse app thread"". The name can
    // hold quotes itself: a test thread is named after its test, arguments included.
    [GeneratedRegex("""^[.#\s]*\d+\s+Id: [0-9a-f]+\.(?<tid>[0-9a-f]+) Suspend: [^"]*(?<name>".*")?\s*$""")]
    private static partial Regex ThreadLine();

    // "000000d1`5e6ff8a0 00007ffb`1c2d3e4f     coreclr!FailFastOnAssert+0x11", or "(Inline Function) --------`--------".
    // Some versions of cdb put the frame number in front, and newer ones the processor on an Arm64 machine.
    [GeneratedRegex(@"^\s*(?:[A-Z0-9]+ +)?(?:[0-9a-f]{2,3} )?(?:[0-9a-f]{8}`[0-9a-f]{8}|\(Inline Function\)) [0-9a-f-]{8}`[0-9a-f-]{8}\s+(?:: )?(?<site>.+)$")]
    private static partial Regex FrameLine();

    [GeneratedRegex("^0x([0-9a-f`]+)$")]
    private static partial Regex AddressOnly();
}

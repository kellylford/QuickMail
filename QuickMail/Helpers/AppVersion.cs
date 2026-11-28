using System.Reflection;

namespace QuickMail.Helpers;

/// <summary>
/// The running application version, in two forms.
/// <para>
/// <see cref="Display"/> is numeric, sourced from the assembly version. The 4th (revision)
/// component is shown only when it is non-zero, so normal releases read "0.7.9" while a hotfix
/// reads "0.7.9.1". Everything that parses or compares a version uses it: the update check, the
/// LastRunVersion tracking, the SMTP and HTTP User-Agent headers. Because the update check parses
/// this string, a hotfix build compares at full precision and does not mistake its own release
/// for a newer one.
/// </para>
/// <para>
/// <see cref="Full"/> is what a person reads: the About dialog, the Help "running version" entry,
/// a bug report, the connection diagnostics report. It is the informational version, which a
/// test build from build-installer.yml sets to its package version (e.g. "0.8.77-test.110.1"),
/// so reports from two test builds can be told apart. A release or local build does not set it,
/// so it equals the csproj &lt;Version&gt; and reads the same as <see cref="Display"/>.
/// </para>
/// </summary>
public static class AppVersion
{
    public static string Display { get; } = Compute();

    // Compute() rather than Display, so this does not depend on the two being declared in order.
    public static string Full { get; } = FullFrom(
        typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion,
        Compute());

    private static string Compute()
    {
        var v = Assembly.GetExecutingAssembly().GetName().Version;
        if (v is null) return "0.0.0";
        return v.Revision > 0 ? v.ToString(4) : v.ToString(3);
    }

    /// <summary>
    /// The readable version from an informational version string: any SemVer build metadata
    /// ("+&lt;commit sha&gt;", which the SDK appends unless the csproj turns it off) is dropped,
    /// and a missing or empty value falls back to <paramref name="numeric"/>.
    /// </summary>
    internal static string FullFrom(string? informational, string numeric)
    {
        if (string.IsNullOrWhiteSpace(informational)) return numeric;
        var plus = informational.IndexOf('+', StringComparison.Ordinal);
        var version = (plus >= 0 ? informational[..plus] : informational).Trim();
        return version.Length == 0 ? numeric : version;
    }
}

using System.Globalization;
using System.IO;

namespace QuickMail.Helpers;

/// <summary>
/// The language QuickMail shows and speaks (#1313). Chosen once at startup, before the first
/// window is built, from the <c>UILanguage</c> setting in config.ini; a change takes effect the
/// next time QuickMail starts.
/// </summary>
public static class UiLanguage
{
    /// <summary>The setting's value for "Same as Windows": QuickMail follows the Windows display language.</summary>
    public const string FollowWindows = "";

    /// <summary>
    /// The languages QuickMail can be shown in, English first, and the gate on every translation:
    /// a language not listed here is never shown, whether chosen in Settings or followed from
    /// Windows, even when its resources are built into the app (see <see cref="Apply"/>). A
    /// translation is added here once it has been reviewed (spec, phase 4). Dutch (nl,
    /// contributed in #1288) is listed on the l10n branch for preview builds, so the translator
    /// can try it; it is partial, and what it lacks shows in English.
    /// </summary>
    public static IReadOnlyList<string> Available { get; } = ["en", "nl", "es", "de"];

    /// <summary>
    /// The setting as stored: <see cref="FollowWindows"/>, or a language tag in
    /// <paramref name="available"/> (case-insensitive, stored as listed). Anything else, such as
    /// a typo or a language no longer offered, reads as <see cref="FollowWindows"/>.
    /// </summary>
    public static string Normalize(string? value, IReadOnlyList<string> available)
    {
        var trimmed = value?.Trim() ?? string.Empty;
        foreach (var tag in available)
            if (string.Equals(tag, trimmed, StringComparison.OrdinalIgnoreCase))
                return tag;
        return FollowWindows;
    }

    /// <summary>
    /// The UI culture to apply for a language chosen in Settings, or null when the setting
    /// follows Windows (see <see cref="FollowingWindows"/> for that case).
    /// </summary>
    public static CultureInfo? Resolve(string? configured, IReadOnlyList<string> available)
    {
        var tag = Normalize(configured, available);
        return tag == FollowWindows ? null : CultureInfo.GetCultureInfo(tag);
    }

    /// <summary>
    /// Following Windows: null to leave the UI culture as Windows set it, or English when the
    /// Windows display language has no offered translation. ResourceManager would otherwise pick
    /// any translation built into the app, offered or not, so a translation still under review
    /// would show on that Windows language. Pinning to English shows what such a user saw before;
    /// <see cref="WindowsUiCulture"/> keeps the Windows language for what leaves the app (the
    /// <c>lang</c> of sent HTML, #1310). The pseudo-locale, a developer's display language, is
    /// left alone so it still shows the pseudo-language.
    /// </summary>
    public static CultureInfo? FollowingWindows(CultureInfo windows, IReadOnlyList<string> available)
    {
        if (string.Equals(windows.Name, PseudoLocale, StringComparison.OrdinalIgnoreCase)) return null;
        var shown = Resources.StringsHelper.ShownLanguage(windows, available);
        if (!string.Equals(shown, "en", StringComparison.OrdinalIgnoreCase)) return null;   // an offered translation
        return windows.TwoLetterISOLanguageName == "en" ? null : CultureInfo.GetCultureInfo("en");
    }

    /// <summary>
    /// Runs <paramref name="text"/> with the UI culture following Windows would give, for what is worded
    /// before <see cref="Apply"/> has run: --help, a bad --profileDir, a missing WebView2 Runtime, a failed
    /// start. Until then the UI culture is the Windows display language as it is, and ResourceManager
    /// would show a translation built into the app but not yet offered. The setting itself can't be read
    /// yet (the profile isn't known), so a language chosen in Settings isn't used here. After Apply this
    /// changes nothing: every language Apply leaves in place is offered. Word the text inside the
    /// callback and show it at once; nothing worded here may be kept.
    /// <para>
    /// The culture is changed only inside a copy of the execution context, which is dropped when the
    /// callback returns or throws. Setting the culture back by hand would leave an explicit value in the
    /// context: work queued after it would keep the Windows language instead of following the
    /// <see cref="CultureInfo.DefaultThreadCurrentUICulture"/> Apply sets, and Apply would record
    /// whatever was set back.
    /// </para>
    /// </summary>
    public static T BeforeApply<T>(Func<T> text)
    {
        var gated = FollowingWindows(CultureInfo.CurrentUICulture, Available);
        if (gated is null) return text();
        // Null only when flow is suppressed, which nothing at startup does; then there is no context to
        // copy, and the value is set back by hand instead.
        var context = ExecutionContext.Capture();
        if (context is null)
        {
            var windows = CultureInfo.CurrentUICulture;
            CultureInfo.CurrentUICulture = gated;
            try { return text(); }
            finally { CultureInfo.CurrentUICulture = windows; }
        }
        T result = default!;
        ExecutionContext.Run(context, _ =>
        {
            CultureInfo.CurrentUICulture = gated;
            result = text();
        }, null);
        return result;
    }

    /// <summary>True when following Windows pinned the UI to English (see <see cref="FollowingWindows"/>).</summary>
    public static bool PinnedToEnglish { get; private set; }

    /// <summary>
    /// The language of what leaves the app, such as the <c>lang</c> of sent HTML: the Windows
    /// display language when the UI shows the pseudo-language or was pinned to English, and
    /// otherwise the UI language: the Windows language when following an offered one, and the
    /// chosen language when one is picked in Settings.
    /// </summary>
    public static CultureInfo ContentCulture =>
        ContentCultureFor(IsPseudo, PinnedToEnglish, WindowsUiCulture, CultureInfo.CurrentUICulture);

    /// <summary>The rule behind <see cref="ContentCulture"/>, kept pure so it can be tested.</summary>
    public static CultureInfo ContentCultureFor(bool isPseudo, bool pinned, CultureInfo windowsCulture, CultureInfo currentUICulture) =>
        isPseudo || pinned ? windowsCulture : currentUICulture;

    /// <summary>
    /// Applies the setting to this thread and every thread started after it. Only the UI culture
    /// changes: dates and numbers keep following the Windows regional format, as they do in other
    /// Windows programs.
    /// </summary>
    public static void Apply(string? configured)
    {
        WindowsUiCulture = CultureInfo.CurrentUICulture;
        var culture = Resolve(configured, Available);
        if (culture == null)
        {
            culture = FollowingWindows(CultureInfo.CurrentUICulture, Available);
            if (culture == null) return;
            PinnedToEnglish = true;
        }
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
    }

    // ── The pseudo-language: finding English that never went through Strings ──────────────

    /// <summary>The startup flag that shows QuickMail in the pseudo-language.</summary>
    public const string PseudoLocaleArg = "--pseudoLocale";

    /// <summary>The pseudo-language's culture: Windows' own pseudo-locale tag.</summary>
    public const string PseudoLocale = "qps-ploc";

    /// <summary>The marks every pseudo-language string is wrapped in.</summary>
    public const char PseudoOpen = '⟦', PseudoClose = '⟧';

    /// <summary>True when QuickMail was started in the pseudo-language.</summary>
    public static bool IsPseudo { get; private set; }

    /// <summary>
    /// The UI culture before QuickMail changed it: the Windows display language, or the language
    /// chosen in Settings when a pseudo-language run follows that choice. Read through
    /// <see cref="ContentCulture"/> for what leaves the app, so a pseudo-language run doesn't tag
    /// real mail "qps" and a pinned-to-English run keeps the Windows language.
    /// </summary>
    public static CultureInfo WindowsUiCulture { get; private set; } = CultureInfo.CurrentUICulture;

    /// <summary>The file a pseudo-language run writes its findings to, in the profile folder.</summary>
    public const string FindingsFileName = "l10n-english.log";

    private static string? _findingsPath;
    private static readonly object FindingsLock = new();

    /// <summary>
    /// Shows QuickMail in the pseudo-language for this run, whatever the setting says. Never
    /// saved and never offered in Settings: it's a tool for finding untranslated text. Findings
    /// go to <see cref="FindingsFileName"/> in <paramref name="profileDir"/>, a file of their own,
    /// so the run needs neither quickmail.log nor the logging setting. Spoken text can include
    /// subjects and names, so run it with a test profile (--profileDir).
    /// </summary>
    public static void ApplyPseudo(string profileDir)
    {
        if (!PinnedToEnglish) WindowsUiCulture = CultureInfo.CurrentUICulture;
        var culture = CultureInfo.GetCultureInfo(PseudoLocale);
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        _findingsPath = Path.Combine(profileDir, FindingsFileName);
        IsPseudo = true;
        ReportEnglish("Start", $"Pseudo-language run ({PseudoLocale}) {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
    }

    /// <summary>
    /// True when <paramref name="text"/> has words outside every ⟦ ⟧ pair: English typed into the
    /// code, even when part of the sentence did come through Strings ("⟦Opened tab⟧ 3 messages").
    /// User data inside a sentence (a subject, a folder name) also counts, so a finding is for a
    /// person to read, not an error.
    /// </summary>
    public static bool HasEnglishOutsideStrings(string text)
    {
        // Peel off innermost pairs until none are left; nested values come from Format.
        var rest = text;
        while (true)
        {
            var close = rest.IndexOf(PseudoClose, StringComparison.Ordinal);
            if (close < 0) break;
            var open = rest.LastIndexOf(PseudoOpen, close);
            if (open < 0) break;
            rest = string.Concat(rest.AsSpan(0, open), " ", rest.AsSpan(close + 1));
        }
        return rest.Any(char.IsLetter);
    }

    /// <summary>Appends a finding to the run's findings file. Never throws: it's a test aid.</summary>
    public static void ReportEnglish(string kind, string text)
    {
        if (_findingsPath is null) return;
        try
        {
            lock (FindingsLock)
                File.AppendAllText(_findingsPath, $"[{kind}] {text.ReplaceLineEndings(" ")}{Environment.NewLine}");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>A language's name in that language, as language pickers show it ("English", "Nederlands").</summary>
    public static string NativeName(string tag)
    {
        var culture = CultureInfo.GetCultureInfo(tag);
        return Capitalize(culture.NativeName, culture, tag);
    }

    /// <summary>
    /// A language as the Settings Language box lists it: its own name, then its name in the
    /// language QuickMail is shown in, as Windows' language settings do ("Nederlands (Dutch)" in
    /// English, "English (Engels)" in Dutch). The current language, or one whose two names are
    /// the same, is just its own name. Someone shown a language they can't read still finds their
    /// own. The second name comes from ICU, in <paramref name="ui"/>'s language. Windows before
    /// 10 version 1903 has no ICU, and .NET's NLS fallback names a language in the Windows display
    /// language instead, so there the second name may be in that language or match the first and
    /// be left out. The list still works; only that second name differs.
    /// </summary>
    public static string ListedName(string tag, CultureInfo ui)
    {
        var native = NativeName(tag);
        var culture = CultureInfo.GetCultureInfo(tag);
        if (string.Equals(culture.TwoLetterISOLanguageName, ui.TwoLetterISOLanguageName, StringComparison.OrdinalIgnoreCase))
            return native;

        // CultureInfo.DisplayName is in the current UI language, so read it with ui applied.
        var before = CultureInfo.CurrentUICulture;
        string local;
        try
        {
            CultureInfo.CurrentUICulture = ui;
            local = Capitalize(culture.DisplayName, ui, tag);
        }
        finally { CultureInfo.CurrentUICulture = before; }

        return string.Equals(local, native, StringComparison.OrdinalIgnoreCase) ? native : $"{native} ({local})";
    }

    private static string Capitalize(string name, CultureInfo culture, string fallback) =>
        name.Length == 0 ? fallback : char.ToUpper(name[0], culture) + name[1..];
}

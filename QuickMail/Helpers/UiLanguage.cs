using System.Globalization;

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
    /// The languages QuickMail can be shown in, English first. A translation is added here only
    /// once it has been reviewed (spec, phase 4); until then its resources may exist but can't
    /// be chosen.
    /// </summary>
    public static IReadOnlyList<string> Available { get; } = ["en"];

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
    /// The UI culture to apply for the setting, or null to leave the culture as Windows set it.
    /// Following Windows changes nothing: resources fall back to English by themselves for a
    /// language with no translation. Leaving the culture alone also keeps everything that reads
    /// it today (the <c>lang</c> of sent HTML, #1310) exactly as it was.
    /// </summary>
    public static CultureInfo? Resolve(string? configured, IReadOnlyList<string> available)
    {
        var tag = Normalize(configured, available);
        return tag == FollowWindows ? null : CultureInfo.GetCultureInfo(tag);
    }

    /// <summary>
    /// Applies the setting to this thread and every thread started after it. Only the UI culture
    /// changes: dates and numbers keep following the Windows regional format, as they do in other
    /// Windows programs.
    /// </summary>
    public static void Apply(string? configured)
    {
        var culture = Resolve(configured, Available);
        if (culture == null) return;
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
    /// Shows QuickMail in the pseudo-language for this run, whatever the setting says. Never
    /// saved and never offered in Settings: it's a tool for finding untranslated text.
    /// </summary>
    public static void ApplyPseudo()
    {
        var culture = CultureInfo.GetCultureInfo(PseudoLocale);
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        IsPseudo = true;
    }

    /// <summary>
    /// True when <paramref name="text"/> came, at least in part, through Strings in the
    /// pseudo-language. Text without the marks is English typed into the code.
    /// </summary>
    public static bool LooksTranslated(string text) => text.Contains(PseudoOpen, StringComparison.Ordinal);

    /// <summary>A language's name in that language, as language pickers show it ("English", "Nederlands").</summary>
    public static string NativeName(string tag)
    {
        var name = CultureInfo.GetCultureInfo(tag).NativeName;
        return name.Length == 0 ? tag : char.ToUpper(name[0], CultureInfo.GetCultureInfo(tag)) + name[1..];
    }
}

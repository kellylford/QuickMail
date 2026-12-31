using System.Globalization;

namespace QuickMail.Resources;

/// <summary>
/// Fills in strings from <see cref="Strings"/> when a sentence takes values or depends on a count
/// (#1313). Use it instead of composing English inline: a translation can reorder numbered
/// placeholders, and choose its own words for one and for several, only when the whole sentence
/// is one resource. An inline <c>(n == 1 ? "" : "s")</c> can't be translated at all.
/// Callers pass the generated properties (<c>Strings.About_Version</c>), never key names, so a
/// renamed or deleted string is a build error rather than a blank in the UI.
/// </summary>
public static class StringsHelper
{
    /// <summary><paramref name="template"/> with its numbered placeholders filled in.</summary>
    public static string Format(string template, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, template, args);

    /// <summary>
    /// <paramref name="one"/> or <paramref name="other"/> (a <c>Key_One</c> / <c>Key_Other</c>
    /// pair), as the UI language's plural rule picks for <paramref name="count"/>, filled in.
    /// <c>{0}</c> is the count; <paramref name="args"/> fill <c>{1}</c> onwards.
    /// </summary>
    public static string Count(long count, string one, string other, params object?[] args)
    {
        var all = new object?[args.Length + 1];
        all[0] = count;
        args.CopyTo(all, 1);
        var shown = ShownLanguage(CultureInfo.CurrentUICulture, Helpers.UiLanguage.Available);
        return string.Format(CultureInfo.CurrentCulture, IsOne(count, shown) ? one : other, all);
    }

    /// <summary>
    /// The language whose strings are actually on screen for <paramref name="uiCulture"/>: the
    /// closest offered translation (the culture itself, then its parents), otherwise English,
    /// which is what ResourceManager falls back to. The plural rule has to be this language's,
    /// not the UI culture's: on French Windows with no French translation the text is English,
    /// and "0 tab open." would be wrong.
    /// </summary>
    public static string ShownLanguage(CultureInfo uiCulture, IReadOnlyList<string> available)
    {
        for (var c = uiCulture; !string.IsNullOrEmpty(c.Name); c = c.Parent)
            foreach (var tag in available)
                if (string.Equals(tag, c.Name, StringComparison.OrdinalIgnoreCase))
                    return tag;
        return "en";
    }

    /// <summary>
    /// True when <paramref name="count"/> takes the "one" form in <paramref name="language"/>
    /// (a tag from <see cref="ShownLanguage"/>). English, Dutch and most European languages use
    /// it for exactly 1; French for 0 as well (CLDR). A language with other rules, or more than
    /// two forms, is added here, with its key suffixes, when its translation is. Some "_One"
    /// strings leave the number out ("Remove this message?"); if a new language's "one" form
    /// covers other numbers (21, 31 in Russian), those strings need the number back first.
    /// </summary>
    public static bool IsOne(long count, string language) =>
        CultureInfo.GetCultureInfo(language).TwoLetterISOLanguageName switch
        {
            "fr" => count is 0 or 1,
            _    => count == 1,
        };
}

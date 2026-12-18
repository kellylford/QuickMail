using System.Globalization;

namespace QuickMail.Resources;

/// <summary>
/// Fills in strings from <see cref="Strings"/> when a sentence takes values or depends on a count
/// (#1313). Use it instead of composing English inline: a translation can reorder numbered
/// placeholders, and choose its own words for one and for several, only when the whole sentence
/// is one resource. An inline <c>(n == 1 ? "" : "s")</c> can't be translated at all.
/// Callers pass the generated properties (<c>Strings.Tabs_Opened</c>), never key names, so a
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
        return string.Format(CultureInfo.CurrentCulture, IsOne(count, CultureInfo.CurrentUICulture) ? one : other, all);
    }

    /// <summary>
    /// True when <paramref name="count"/> takes the "one" form in <paramref name="culture"/>'s
    /// language. English, Dutch and most European languages use it for exactly 1; French and
    /// Portuguese for 0 as well (CLDR). A language with more than two forms needs this, and the
    /// key pairs, extended when one is added.
    /// </summary>
    public static bool IsOne(long count, CultureInfo culture) => culture.TwoLetterISOLanguageName switch
    {
        "fr" or "pt" => count is 0 or 1,
        _            => count == 1,
    };
}

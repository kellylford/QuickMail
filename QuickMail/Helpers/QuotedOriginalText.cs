using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using QuickMail.Models;
using QuickMail.Resources;

namespace QuickMail.Helpers;

/// <summary>
/// The lines a reply or a forward puts above the original message, and how to find them again (#1313). They are
/// written in the app's language (<see cref="UiLanguage.ContentCulture"/>), with the date in the Windows regional
/// format. Spell check looks for them in every offered language: a draft keeps the lines it was started with.
/// </summary>
internal static class QuotedOriginalText
{
    private const string Dashes = "----------";

    /// <summary>"On (date), (sender) wrote:".</summary>
    public static string Attribution(MailMessageDetail detail) =>
        Fill(In(UiLanguage.ContentCulture, nameof(Strings.QuotedOriginal_Attribution)), Date(detail), detail.From);

    /// <summary>The heading and the From, Date, Subject and To lines above a forwarded message.</summary>
    public static IReadOnlyList<string> ForwardHeader(MailMessageDetail detail)
    {
        var language = UiLanguage.ContentCulture;
        return
        [
            $"{Dashes} {In(language, nameof(Strings.QuotedOriginal_ForwardedMessage))} {Dashes}",
            Fill(In(language, nameof(Strings.QuotedOriginal_From)), detail.From),
            Fill(In(language, nameof(Strings.QuotedOriginal_Date)), Date(detail)),
            Fill(In(language, nameof(Strings.QuotedOriginal_Subject)), detail.Subject),
            Fill(In(language, nameof(Strings.QuotedOriginal_To)), detail.To),
        ];
    }

    private static readonly (string Attribution, string Forwarded) Patterns = PatternsFor(
        [.. UiLanguage.Available.Select(CultureInfo.GetCultureInfo).Select(language => (
            In(language, nameof(Strings.QuotedOriginal_Attribution)),
            In(language, nameof(Strings.QuotedOriginal_ForwardedMessage))))]);

    /// <summary>Matches the start of the original in plain text. See <see cref="PlainMarkerFor"/>.</summary>
    public static Regex PlainMarker { get; } = PlainMarkerFor(Patterns);

    /// <summary>Matches a paragraph's text when it starts the original in an HTML body.</summary>
    public static Regex HtmlMarker { get; } = HtmlMarkerFor(Patterns);

    /// <summary>
    /// The reply attribution must be immediately followed by a ">"-quoted line. That extra anchor keeps an ordinary
    /// user sentence that merely ends in "wrote:" from being mistaken for the boundary and silently truncating the
    /// user's own text.
    /// </summary>
    internal static Regex PlainMarkerFor((string Attribution, string Forwarded) patterns) => new(
        $@"(?m)(^(?:{patterns.Attribution})\r?\n>)|(^-{{3,}}\s*(?:{patterns.Forwarded})\s*-{{3,}}\s*$)", RegexOptions.Compiled);

    internal static Regex HtmlMarkerFor((string Attribution, string Forwarded) patterns) => new(
        $@"^(?:{patterns.Attribution}|-{{3,}}\s*(?:{patterns.Forwarded})\s*-{{3,}})", RegexOptions.Compiled);

    /// <summary>One pattern for all the languages' attributions, and one for their forward headings.</summary>
    internal static (string Attribution, string Forwarded) PatternsFor(
        IReadOnlyList<(string Attribution, string Forwarded)> texts) => (
        string.Join('|', texts.Select(t => AnyValues(t.Attribution)).Distinct()),
        string.Join('|', texts.Select(t => Regex.Escape(t.Forwarded)).Distinct()));

    /// <summary><paramref name="template"/> as a pattern, with any text where its placeholders are.</summary>
    private static string AnyValues(string template) =>
        string.Join(".+", Regex.Split(template, @"\{\d\}").Select(Regex.Escape));

    private static string In(CultureInfo language, string key) => Strings.ResourceManager.GetString(key, language)!;

    private static string Fill(string template, params object?[] values) => StringsHelper.Format(template, values);

    private static string Date(MailMessageDetail detail) =>
        detail.Date.ToLocalTime().ToString("f", CultureInfo.CurrentCulture);
}

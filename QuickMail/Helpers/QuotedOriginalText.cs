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

    private static CultureInfo Language => LanguageFor(UiLanguage.ContentCulture, UiLanguage.Available);

    /// <summary>
    /// The language to word the lines in: the content language, or English when no offered translation covers it.
    /// On a Windows language QuickMail doesn't offer, the content language is still that one (it's the <c>lang</c>
    /// of sent HTML), and a translation built in but not yet offered must not go out in mail.
    /// </summary>
    internal static CultureInfo LanguageFor(CultureInfo content, IReadOnlyList<string> available) =>
        UiLanguage.FollowingWindows(content, available) ?? content;

    /// <summary>"On (date), (sender) wrote:".</summary>
    public static string Attribution(MailMessageDetail detail) =>
        Fill(In(Language, nameof(Strings.QuotedOriginal_Attribution)), Date(detail), detail.From);

    /// <summary>The heading and the From, Date, Subject and To lines above a forwarded message.</summary>
    public static IReadOnlyList<string> ForwardHeader(MailMessageDetail detail)
    {
        var language = Language;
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

    /// <summary>
    /// The attribution must be all there is on its line: a translation can start with the date or the sender, and
    /// would otherwise match a sentence of the user's own. Spell check also looks for the quote below it.
    /// </summary>
    internal static Regex HtmlMarkerFor((string Attribution, string Forwarded) patterns) => new(
        $@"^(?:(?<attribution>(?:{patterns.Attribution})[^\S\r\n]*(?:$|[\r\n]))|-{{3,}}\s*(?:{patterns.Forwarded})\s*-{{3,}})", RegexOptions.Compiled);

    /// <summary>One pattern for all the languages' attributions, and one for their forward headings.</summary>
    internal static (string Attribution, string Forwarded) PatternsFor(
        IReadOnlyList<(string Attribution, string Forwarded)> texts) => (
        string.Join('|', texts.Select(t => AnyValues(t.Attribution)).Distinct()),
        string.Join('|', texts.Select(t => Literal(t.Forwarded)).Distinct()));

    /// <summary>
    /// An attribution as a pattern. The date, {0}, always has a digit in it, which a sentence of the user's own often
    /// doesn't. The sender, {1}, can be empty, so the space after it is left to its own pattern: the rich editor makes
    /// one space of the two around an empty sender.
    /// </summary>
    private static string AnyValues(string template)
    {
        var parts = Regex.Split(template, @"\{(\d)\}");   // text at even places, placeholder numbers at odd ones
        return string.Concat(parts.Select((part, i) =>
            i % 2 == 0 ? Literal(i > 0 && parts[i - 1] == "1" ? part.TrimStart() : part)
            : part == "0" ? @"[^\d\n]*\d.*" : ".*"));
    }

    /// <summary>Text as a pattern, any space for any other: the rich editor makes a non-breaking one ordinary.</summary>
    private static string Literal(string text) =>
        string.Join(@"[^\S\r\n]+", Regex.Split(text, @"\s+").Select(Regex.Escape));

    private static string In(CultureInfo language, string key) => Strings.ResourceManager.GetString(key, language)!;

    private static string Fill(string template, params object?[] values) => StringsHelper.Format(template, values);

    private static string Date(MailMessageDetail detail) =>
        detail.Date.ToLocalTime().ToString("f", CultureInfo.CurrentCulture);
}

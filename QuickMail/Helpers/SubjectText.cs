using QuickMail.Resources;

namespace QuickMail.Helpers;

/// <summary>
/// A message with no subject (#1313). The backends put <see cref="NoSubjectStored"/> in the subject
/// they report, and the local cache has held that same text in its rows since long before
/// localization, so it stays the stored value: English, never translated, never shown as it is.
/// Text a person sees or hears goes through <see cref="Shown"/>, which words it in the UI language;
/// logic that needs to know whether there is a subject asks <see cref="IsNone"/>, never compares
/// with a translated string.
/// </summary>
public static class SubjectText
{
    /// <summary>
    /// What the backends and the cache store for a message with no subject. Data, not display text:
    /// changing it would leave every row already cached with the old text.
    /// </summary>
    public const string NoSubjectStored = "(no subject)";

    /// <summary>True when <paramref name="subject"/> is no subject: empty, blank, or the stored stand-in.</summary>
    public static bool IsNone(string? subject) =>
        string.IsNullOrWhiteSpace(subject) || subject == NoSubjectStored;

    /// <summary><paramref name="subject"/> as shown, with "(no subject)" in the UI language when there is none.</summary>
    public static string Shown(string? subject) => IsNone(subject) ? Strings.MainVm_NoSubject : subject!;

    /// <summary>
    /// <paramref name="subject"/> as the message list shows it: the stored stand-in reads "(no subject)"
    /// in the UI language, and a blank subject stays blank. The one rule for the list, its groups and
    /// the message body's document title.
    /// </summary>
    public static string Display(string? subject) =>
        subject == NoSubjectStored ? Shown(subject) : subject ?? string.Empty;
}

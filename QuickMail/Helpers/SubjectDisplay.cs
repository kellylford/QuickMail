using QuickMail.Resources;

namespace QuickMail.Helpers;

/// <summary>
/// A message's subject as it is shown, worded in the UI language when the message has none (#1313).
/// The mail backends have long stored the English "(no subject)" in place of an empty subject, and
/// caches still hold it, so that placeholder reads the same as an empty subject: it is never shown
/// in English to someone using another language.
/// </summary>
public static class SubjectDisplay
{
    /// <summary>The English placeholder the backends store, and caches still hold, for a missing subject.</summary>
    internal const string StoredPlaceholder = "(no subject)";

    /// <summary>True when <paramref name="subject"/> is empty, blank, or the stored placeholder.</summary>
    public static bool IsNone(string? subject) =>
        string.IsNullOrWhiteSpace(subject) || subject.Trim() == StoredPlaceholder;

    /// <summary><paramref name="subject"/>, or the UI language's "(no subject)" when there is none.</summary>
    public static string Of(string? subject) => IsNone(subject) ? Strings.MainVm_NoSubject : subject!;
}

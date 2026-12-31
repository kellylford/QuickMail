using QuickMail.Resources;

namespace QuickMail.Helpers;

/// <summary>
/// One person credited in the About dialog. <see cref="Name"/> is never translated.
/// <see cref="Role"/>, when there is one, is a description such as "Dutch translation", which
/// is translated with the rest of the UI text.
/// </summary>
public sealed record Contributor(string Name, string? Role = null)
{
    /// <summary>The line the About dialog shows: the name, then the role in parentheses.</summary>
    public string DisplayText => Role is null ? Name : StringsHelper.Format(Strings.About_ContributorRole, Name, Role);
}

/// <summary>
/// The people credited in the About dialog, in the order shown there: everyone with merged
/// code on main, plus the translators. Alphabetical by name, ignoring case. A real name is the
/// one on the person's GitHub profile; where a profile has no public name, the GitHub name is
/// used. The list is kept here, in one place, so the About dialog and its test read the same
/// thing (#1543).
/// </summary>
public static class AppContributors
{
    public static IReadOnlyList<Contributor> All =>
    [
        new("André Polykanine"),
        new("douglawlor"),
        new("Muntazir Fadhel"),
        new("Robbert van der Starre", Strings.About_RoleDutchTranslation),
        new("serrebidev"),
        new("Timothy Spaulding"),
        new("valiant8086"),
    ];
}

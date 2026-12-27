namespace QuickMail.Helpers;

/// <summary>
/// The people credited in the About dialog, in the order shown there: everyone with merged
/// code on main, plus the translators. Alphabetical, ignoring case. A real name is the one on
/// the person's GitHub profile; where a profile has no public name, the GitHub name is used.
/// Names are never translated. The list is kept here, in one place, so the About dialog and
/// its test read the same thing (#1543).
/// </summary>
public static class AppContributors
{
    public static IReadOnlyList<string> Names { get; } =
    [
        "André Polykanine",
        "douglawlor",
        "Muntazir Fadhel",
        "Robbert van der Starre (Dutch translation)",
        "serrebidev",
        "Timothy Spaulding",
        "valiant8086",
    ];
}

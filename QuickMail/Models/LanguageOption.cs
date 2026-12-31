namespace QuickMail.Models;

/// <summary>
/// A choice in the Settings language box (#1313): a language tag, or empty for "Same as Windows",
/// and the name shown. <see cref="ToString"/> returns the name because a screen reader reads a
/// bound item's name from <c>ToString()</c>, not from <c>DisplayMemberPath</c>
/// (see SelectorItemAccessibilityTests).
/// </summary>
public sealed record LanguageOption(string Tag, string Name)
{
    public override string ToString() => Name;
}

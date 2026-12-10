using System.Globalization;

namespace TheIdeaPlace.Editor;

/// <summary>
/// Everything about the formatting at the caret, or across the selection, in the formatted
/// editor (<see cref="EditorControl.GetFormatting"/>): as facts, and as words
/// (<see cref="Describe"/>). It is the editor's answer to "what is the formatting here", for
/// an app to put on a command and show or announce when its user asks.
///
/// <para>A fact about characters that is true for part of a selection and not for the rest is
/// null: bold on some of the selected text is neither on nor off.</para>
/// </summary>
/// <param name="Location">
/// The kind of paragraph the caret is in, with every kind there is: this is not narrowed by
/// <see cref="EditorControl.ReportedStructure"/>, because it is asked for.
/// </param>
/// <param name="Bold">Bold. In a heading it is false: a heading is bold as a whole, and that is the heading, not Bold.</param>
/// <param name="Italic">Italic.</param>
/// <param name="Underline">Underline.</param>
/// <param name="Strikethrough">Strikethrough.</param>
/// <param name="Code">Inline code. False in a code block: there the block is what makes the text code.</param>
/// <param name="FontName">The font's name, or null when the selection is in more than one font.</param>
/// <param name="FontSize">The font's size in points, or null when the selection is in more than one size.</param>
/// <param name="Picture">The picture at the caret, or null.</param>
/// <param name="LinkAddress">The address of the link the caret is in; empty for a link with no address; null when the caret is not in a link.</param>
public sealed record EditorFormatting(
    EditorLocation Location,
    bool? Bold,
    bool? Italic,
    bool? Underline,
    bool? Strikethrough,
    bool? Code,
    string? FontName,
    double? FontSize,
    EditorImage? Picture,
    string? LinkAddress)
{
    /// <summary>
    /// Inline code as the caret's own format gives it, without looking across a selection the
    /// control gives no single answer for. The shorter list of words is made from this, as it
    /// always was.
    /// </summary>
    internal bool CodeAtCaret { get; init; }

    /// <summary>
    /// The facts in the editor's own words, in English, one fact for each entry: the kind of
    /// paragraph ("Heading 2", "Table cell, row 1, column 2"), then "Bold on", "Italic off",
    /// "Underline mixed", "Strikethrough off", then "Code on" or "Code mixed" where there is
    /// inline code, "Font Segoe UI" or "Font mixed", "10.5 point" or "Size mixed", a picture
    /// as "Image, " and its description (or what it is without one), and a link as "Link, "
    /// and its address. An app joins them as it likes: with commas to announce, one to a line
    /// to show.
    /// </summary>
    public IReadOnlyList<string> Describe() => Describe(full: true);

    /// <param name="full">
    /// False gives the facts QuickMail's message window has always given, word for word: no
    /// font and no size, and nothing about code for a selection that is only partly code.
    /// </param>
    internal List<string> Describe(bool full)
    {
        static string State(bool? on) => on switch { true => "on", false => "off", _ => "mixed" };
        var parts = new List<string>
        {
            Location.Describe(),
            $"Bold {State(Bold)}",
            $"Italic {State(Italic)}",
            $"Underline {State(Underline)}",
            $"Strikethrough {State(Strikethrough)}",
        };
        if (full ? Code == true : CodeAtCaret) parts.Add("Code on");
        else if (full && Code == null) parts.Add("Code mixed");
        if (full)
        {
            parts.Add(FontName == null ? "Font mixed" : $"Font {FontName}");
            parts.Add(FontSize is { } size ? string.Create(CultureInfo.InvariantCulture, $"{size:0.##} point") : "Size mixed");
        }
        if (Picture != null)
            parts.Add(Picture.Alt is { Length: > 0 } alt ? $"Image, {alt}" : Picture.AccessibleName);
        if (LinkAddress != null)
            parts.Add(LinkAddress.Length == 0 ? "Link" : $"Link, {LinkAddress}");
        return parts;
    }
}

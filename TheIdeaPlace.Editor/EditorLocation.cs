using System.Globalization;

namespace TheIdeaPlace.Editor;

/// <summary>The kind of list a paragraph is an item of (<see cref="EditorLocation.ListKind"/>).</summary>
public enum EditorListKind
{
    /// <summary>Not a list item.</summary>
    None,

    /// <summary>An item of a bullet list.</summary>
    Bullet,

    /// <summary>An item of a numbered list.</summary>
    Numbered,
}

/// <summary>
/// The kinds of structure an editor reports as the caret moves
/// (<see cref="EditorControl.ReportedStructure"/>). An app asks for the kinds its users are not
/// told about some other way. The control underneath tells assistive technology nothing about
/// headings, quotes and code blocks; it does give a list item a bullet style, and an app whose
/// users hear that from their own software leaves lists out, so nothing is said twice.
/// </summary>
[Flags]
public enum EditorStructure
{
    /// <summary>Nothing is reported.</summary>
    None = 0,

    /// <summary>Headings, with their level.</summary>
    Headings = 1,

    /// <summary>List items, bullet and numbered, with their level.</summary>
    Lists = 2,

    /// <summary>Quotes, with their depth.</summary>
    Quotes = 4,

    /// <summary>Code blocks.</summary>
    CodeBlocks = 8,

    /// <summary>Table cells, with their row and column.</summary>
    Tables = 16,

    /// <summary>Every kind.</summary>
    All = Headings | Lists | Quotes | CodeBlocks | Tables,
}

/// <summary>When a heading is reported as the caret moves (<see cref="EditorControl.HeadingReports"/>).</summary>
public enum EditorHeadingReports
{
    /// <summary>
    /// As every other kind: when the caret moves into a different kind of paragraph. Moving
    /// from one heading straight to another of the same level reports nothing.
    /// </summary>
    WhenKindChanges,

    /// <summary>
    /// Every time the caret lands on a heading line it was not on before, also from another
    /// heading of the same level. Moving within one heading line reports nothing.
    /// </summary>
    EveryHeadingLine,
}

/// <summary>
/// What kind of paragraph the caret is in, as facts: the structure of the document at one
/// place. The editor control underneath does not tell assistive technology that a paragraph is
/// a heading, a quote or a code block, so the editor tells the app, and the app passes it on
/// in its own way. A report of where the caret is (<see cref="EditorMessage.Location"/>)
/// carries one of these for where the caret now is and one for where it was.
///
/// <para>An app that only wants words uses <see cref="Describe"/>, or the message's
/// <see cref="EditorMessage.Text"/>, which is the same words. An app that wants its own
/// wording, another language, a sound, or to say "out of list" when a list is left, uses the
/// facts.</para>
///
/// <para>The facts do not exclude each other: a list item inside a quote has a list kind and a
/// quote depth, and a paragraph in a table cell can be a list item. Normal text is the value
/// with nothing set (<see cref="NormalText"/>).</para>
/// </summary>
/// <param name="HeadingLevel">1 to 6 for a heading; 0 when the paragraph is not a heading.</param>
/// <param name="ListKind">The kind of list the paragraph is an item of, or <see cref="EditorListKind.None"/>.</param>
/// <param name="ListLevel">For a list item, how deep it is: 1 for an item of the outer list, 2 for an item of a list inside it. 0 when not a list item.</param>
/// <param name="QuoteDepth">How many quotes the paragraph is inside: 1 for a quote, 2 for a quote in a quote. 0 when not quoted.</param>
/// <param name="IsCodeBlock">True for a code block.</param>
/// <param name="TableRow">For a table cell, its row, counted from 1; 0 when not in a table.</param>
/// <param name="TableColumn">For a table cell, its column, counted from 1; 0 when not in a table.</param>
public sealed record EditorLocation(
    int HeadingLevel = 0,
    EditorListKind ListKind = EditorListKind.None,
    int ListLevel = 0,
    int QuoteDepth = 0,
    bool IsCodeBlock = false,
    int TableRow = 0,
    int TableColumn = 0)
{
    /// <summary>A paragraph that is none of the kinds: not a heading, a list item, a quote, a code block or a table cell.</summary>
    public static EditorLocation NormalText { get; } = new();

    /// <summary>True when the paragraph is in a table cell.</summary>
    public bool IsInTable => TableRow > 0;

    /// <summary>
    /// The editor's own words for this kind of paragraph, in English: "Heading 2", "Bullet list
    /// item", "Numbered list item, level 2", "Code block", "Table cell, row 1, column 2",
    /// "Quote", "Quote, level 2", "Normal text". A quote around another kind follows its name:
    /// "Heading 2, quote", "Bullet list item, quote level 2". These are the words a report of
    /// where the caret is carries as its <see cref="EditorMessage.Text"/>.
    ///
    /// <para>One kind is named, with the quote: a heading before a code block, a code block
    /// before a list item, a list item before a table cell. A list item in a table cell is
    /// "Bullet list item".</para>
    /// </summary>
    public string Describe() =>
        Words(HeadingLevel, IsCodeBlock, ListKind, ListLevel, IsInTable, TableRow, TableColumn, QuoteDepth);

    /// <summary>
    /// This location with only the given kinds of structure kept: a kind that is left out reads
    /// as if the paragraph were not of that kind. A list item inside a quote, with lists left
    /// out, is a quote; with quotes left out as well, it is normal text. This is how the editor
    /// applies <see cref="EditorControl.ReportedStructure"/> to its reports, and an app can use
    /// it to get the words for fewer kinds than a report carries.
    /// </summary>
    public EditorLocation Only(EditorStructure kinds)
    {
        if ((kinds & EditorStructure.All) == EditorStructure.All) return this;
        bool lists = (kinds & EditorStructure.Lists) != 0, tables = (kinds & EditorStructure.Tables) != 0;
        return new EditorLocation(
            (kinds & EditorStructure.Headings) != 0 ? HeadingLevel : 0,
            lists ? ListKind : EditorListKind.None,
            lists ? ListLevel : 0,
            (kinds & EditorStructure.Quotes) != 0 ? QuoteDepth : 0,
            (kinds & EditorStructure.CodeBlocks) != 0 && IsCodeBlock,
            tables ? TableRow : 0,
            tables ? TableColumn : 0);
    }

    /// <summary>
    /// The one place the words for a kind of paragraph are made. A table cell whose row and
    /// column were not worked out (they are found by walking the table, so only where they will
    /// be said) is "Table cell".
    /// </summary>
    internal static string Words(int heading, bool code, EditorListKind list, int listLevel, bool inTable, int row, int column, int quoteDepth)
    {
        string label;
        if (heading > 0) label = string.Create(CultureInfo.InvariantCulture, $"Heading {heading}");
        else if (code) label = "Code block";
        else if (list != EditorListKind.None)
        {
            string kind = list == EditorListKind.Numbered ? "Numbered list item" : "Bullet list item";
            label = listLevel > 1 ? string.Create(CultureInfo.InvariantCulture, $"{kind}, level {listLevel}") : kind;
        }
        else if (inTable)
            label = row > 0 ? string.Create(CultureInfo.InvariantCulture, $"Table cell, row {row}, column {column}") : "Table cell";
        else label = "Normal text";
        return BlockLabels.WithQuote(label, quoteDepth);
    }
}

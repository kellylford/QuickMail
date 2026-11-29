using System;
using System.Collections.Generic;
using System.Text;
using QuickMail.Helpers;

namespace TheIdeaPlace.Editor;

internal enum RichListKind { None, Bullet, Numbered }

/// <summary>
/// A stretch of text with one set of character formatting. A line break inside a paragraph is a
/// run whose text is <see cref="RichBody.LineBreak"/>; a picture is a run whose
/// <see cref="Image"/> is set (its text is <see cref="RichBody.ObjectChar"/>).
/// </summary>
internal sealed record RichRun(
    string Text, bool Bold = false, bool Italic = false, bool Underline = false,
    bool Strike = false, bool Code = false, string? Link = null, ComposeImage? Image = null)
{
    public bool IsLineBreak => Image is null && Text == RichBody.LineBreak;

    public bool SameFormatAs(RichRun other) =>
        Bold == other.Bold && Italic == other.Italic && Underline == other.Underline
        && Strike == other.Strike && Code == other.Code
        && string.Equals(Link, other.Link, StringComparison.Ordinal);
}

/// <summary>
/// One paragraph of a message body, with everything that makes it more than text written on it:
/// heading level, code block, rule, list and level, how many quotes it is inside, and, for a table
/// cell, which table and row.
/// </summary>
internal sealed class RichParagraph
{
    public List<RichRun> Runs { get; } = new();

    /// <summary>1 to 6, or 0 for no heading.</summary>
    public int Heading { get; set; }

    public bool Pre { get; set; }
    public string? PreLanguage { get; set; }
    public bool Rule { get; set; }

    public RichListKind List { get; set; }

    /// <summary>0 for a top-level list item.</summary>
    public int ListLevel { get; set; }

    public int QuoteDepth { get; set; }

    /// <summary>The table this cell is in (tables are numbered in document order), or -1.</summary>
    public int Table { get; set; } = -1;

    public int Row { get; set; }
    public bool HeaderCell { get; set; }

    /// <summary>"L", "C" or "R" for a cell with an alignment, else null.</summary>
    public string? CellAlign { get; set; }

    public bool IsCell => Table >= 0;

    public string Text => string.Concat(Runs.Select(r => r.Text));
}

/// <summary>
/// What the editor's flat list of paragraphs is written with: the characters that stand for a
/// line break, a picture and a rule, and the cleaning that keeps text from carrying a character
/// the editor gives a meaning of its own.
/// </summary>
internal static class RichBody
{
    /// <summary>A line break inside a paragraph: RichEdit's soft break character.</summary>
    public const string LineBreak = "\v";

    /// <summary>Where a picture sits in a paragraph's text.</summary>
    public static readonly string ObjectChar = ((char)0xFFFC).ToString();

    public const string RuleText = "──────────";

    /// <summary>
    /// Text as the editor can hold it in one paragraph: no paragraph breaks, and none of the
    /// characters the editor gives a meaning of its own (cell and row marks, the object character).
    /// </summary>
    internal static string Clean(string text)
    {
        if (text.AsSpan().IndexOfAny(Reserved) < 0) return text;
        var sb = new StringBuilder(text.Length);
        foreach (char c in text)
            sb.Append(Array.IndexOf(Reserved, c) >= 0 ? ' ' : c);
        return sb.ToString();
    }

    private static readonly char[] Reserved = { '\r', '\n', '\v', '\f', '\0', (char)0x0007, (char)0x2028, (char)0x2029, (char)0xE001, (char)0xFFF9, (char)0xFFFA, (char)0xFFFB, (char)0xFFFC };
}

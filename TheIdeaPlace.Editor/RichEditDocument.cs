using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Media.Imaging;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Controls;

namespace TheIdeaPlace.Editor;

/// <summary>
/// A formatted message body in the hosted WinUI editor (#1099, HTML mode): writing a body in,
/// reading it back, and the formatting commands. Bodies pass in and out as
/// <see cref="RichParagraph"/> lists (<see cref="RichBody"/>).
///
/// <para><b>What the editor holds natively</b>, so a screen reader meets the real thing: bold,
/// italic, underline and strikethrough; links (a RichEdit "friendly name" link, announced as a
/// link); bulleted and numbered lists with levels; pictures with alternative text (announced as
/// a graphic with that text); and the Heading 1 to 6 paragraph styles.</para>
///
/// <para><b>What it has no notion of</b> is written in paragraph properties that RichEdit keeps
/// but does not draw, checked in the Stage 3 spike to survive editing and a round trip:
/// a quote's depth is the paragraph's right indent in points (1 per level, too small to see; the
/// visible indent is on the left), and a code block is "keep together". A rule is a paragraph
/// holding <see cref="RichBody.RuleText"/>.</para>
///
/// <para><b>Tables</b> are not RichEdit's own. A screen reader reads one of those a row at a
/// time with the cells run together ("Cell A1Cell B1"). Here each cell is a paragraph of its
/// own, so it reads as its text, and QuickMail can say which row and column it is. A cell is a
/// paragraph marked "keep with next"; "no line number" alternates from one row to the next, and
/// "widow control" from one table to the next, which is how rows and tables are told apart
/// again. What is sent is a real table.</para>
///
/// <para><b>Pictures.</b> RichEdit will not say which picture an object is, so each object
/// carries a number on its own character, which the control keeps with it through edits, Undo
/// and Redo, and the editor looks the picture up by that. Inline code is known the same way,
/// by a mark its characters carry. See <c>_pictures</c> and <c>CodeMarkTwips</c>.</para>
/// </summary>
internal sealed class RichEditDocument
{
    /// <summary>Left indent, in points, for each level of quote or list.</summary>
    private const float LevelIndent = 18f;

    private const char ImagePlaceholder = (char)0xE001;
    private const char RowStart = (char)0xFFF9;
    private const char RowEnd = (char)0xFFFB;
    private const char CellEnd = (char)0x0007;
    private const char ObjectChar = (char)0xFFFC;
    private const string CodeFontName = "Consolas";

    private readonly RichEditBox _editor;
    private readonly Func<string, BitmapSource?> _resolveImage;
    /// <summary>
    /// Which picture each object in the document is. The control will not say: an object has a
    /// name (its description) and nothing else that can be read back, and pictures share
    /// names. Remembering where each picture was does not survive Undo: what Undo brings back
    /// has to be matched to a record by guessing, and the guess was wrong for pictures with the
    /// same name. So each object carries a number, on its own character, and this says which
    /// record the number stands for. The control keeps the number with the object through
    /// everything it does to it: deleting, Undo and Redo, moving, and its own resetting of
    /// fonts after a load.
    ///
    /// <para>A new description draws the picture again as a new object with a new number,
    /// which stands for the new record; the old object, if Undo brings it back, still carries
    /// the number of the old one. A picture drawn again because its bytes arrived is the same
    /// record, and the new object carries the number the old one had. Entries are never taken out while the
    /// document lives, since Undo can bring any object back; a load starts again.</para>
    /// </summary>
    private readonly Dictionary<int, EditorImage> _pictures = new();

    // Inline code is text that carries this mark: a kerning size of 50 points, which the
    // control keeps with each character, draws nothing for on text smaller than that, and
    // reports to nobody. The code font is how code looks, and is put on from the mark; it is
    // not what makes text code. It used to be, and the control sets fonts on its own (after a
    // load, and whenever it is given a new base font or size), so code was sent as plain words
    // after any font write nobody had thought of. Text typed inside or after code takes the
    // mark with the rest of the character format, as it took the font. A picture's number
    // (see _pictures) is a kerning size of 100 points or more, so the two cannot be confused.
    private const int CodeMarkTwips = 1000;

    private static bool IsCodeMark(float kerning) =>
        !float.IsNaN(kerning) && (int)Math.Round(kerning * 20) == CodeMarkTwips;

    /// <summary>
    /// Takes the code mark off the text between two positions. Pictures keep their numbers.
    /// Text only: the caret's own format is <see cref="SetCaretFormat"/>'s.
    /// </summary>
    private void ClearCodeMark(int from, int to)
    {
        foreach (var run in FormatRuns(from, to))
            if (run.Code) Doc.GetRange(run.Start, run.End).CharacterFormat.Kerning = 0;
    }

    /// <param name="resolveImage">The picture for a <c>src</c> as the editor draws it, or null for a placeholder.</param>
    public RichEditDocument(RichEditBox editor, Func<string, BitmapSource?> resolveImage)
    {
        _editor = editor;
        _resolveImage = resolveImage;
    }

    private RichEditTextDocument Doc => _editor.Document;

    /// <summary>Body text size in points: RichEdit sizes text in points, WinUI in pixels.</summary>
    private float BaseSize => (float)(_editor.FontSize * 0.75);

    private string BaseFont => _editor.FontFamily?.Source ?? "Segoe UI";

    private static float HeadingSize(int level) => (float)(EditorMetrics.HeadingFontSize(level) * 0.75);

    private string Raw()
    {
        Doc.GetText(TextGetOptions.None, out var raw);
        return raw ?? string.Empty;
    }

    // ─────────────────────────────── Loading ─────────────────────────────────

    /// <summary>
    /// Raised after the document has been changed by code: loaded, emptied, or a paragraph given
    /// a different kind. The caret may now be in a different kind of paragraph without having
    /// been moved there. Not raised by a paste or a template going in: where the caret ends up
    /// after those is somewhere the user has not been told about, and is reported. Whoever keeps track of "which kind of paragraph the caret
    /// was last known to be in" takes its new answer from here, in one place, so that no caller
    /// of these operations has to remember to say so.
    /// </summary>
    internal event Action? Reshaped;

    /// <summary>Replaces the whole body. Not an edit: the undo history is cleared.</summary>
    public void Load(IReadOnlyList<RichParagraph> paragraphs)
    {
        _pictures.Clear();
        // A load clears the undo history, so no object from before it can come back: the
        // numbers start again.
        _lastPictureTag = 0;
        _wish = null;
        _typingFormat = null;
        Doc.BatchDisplayUpdates();
        try
        {
            int length = Raw().Length;
            // After a table that ends the body, a line to type on: Enter in a cell is a line
            // break in the cell, so there would be no other way past the table.
            if (paragraphs.Count > 0 && paragraphs[^1].IsCell)
                paragraphs = paragraphs.Append(new RichParagraph { QuoteDepth = paragraphs[^1].QuoteDepth }).ToList();
            InsertAt(Doc.GetRange(0, length), paragraphs, wholeDocument: true);
            Doc.Selection.SetRange(0, 0);
            // An empty body has no text to take a format from, and nothing was written over the
            // mark that ends it, so that mark keeps whatever the last body left it: after bold
            // text, a new empty body started out bold, and Ctrl+B then turned bold off while
            // saying nothing was wrong. The mark is made plain, and the caret takes its format
            // from there like any other.
            if (Raw().Length <= 1) MakePlain(Doc.GetRange(0, 1).CharacterFormat);
            SetCaretFormat();
        }
        finally
        {
            Doc.ApplyDisplayUpdates();
            // Also when the load threw part of the way: the picture numbers have started
            // again, so nothing from before the load may come back by Undo.
            Doc.ClearUndoRedoHistory();
        }
        Reshaped?.Invoke();
    }

    /// <summary>
    /// The control sets every character to its own font and size when it finishes loading, which
    /// is after a body loaded as the window opened. That loses how things look: a heading's
    /// size, and the code font of a code block and of inline code. This puts them on again from
    /// what the document says each stretch is (paragraph styles, the code block mark, and the
    /// mark inline code carries). No font here carries meaning.
    ///
    /// <para>It replaces loading the body a second time, which also threw away anything done
    /// in the moment between: Ctrl+B pressed straight after switching to HTML was undone with
    /// nothing said, and the text typed next went in plain.</para>
    /// </summary>
    /// <param name="afterFontChange">
    /// True after the control was given a new base font or size: every character is first
    /// given the base font by name. The control cannot be relied on for that: given a new font
    /// it left a heading in the code font.
    /// </param>
    public void MendFonts(bool afterFontChange = false)
    {
        var raw = Raw();
        if (raw.Length == 0)
        {
            SetCaretFormat();
            return;
        }
        // With nothing to undo yet (the usual case: the body was loaded a moment ago), the
        // history is cleared again afterwards, so this is not a step Undo stops at.
        bool nothingToUndo = !Doc.CanUndo();
        Doc.BatchDisplayUpdates();
        // One undo step for each call, so one for each change of font. With history, Ctrl+Z
        // takes it back whole before the user's own last edit: fonts then look as the control
        // left them, but nothing changes what is sent, since no font here carries meaning.
        Doc.BeginUndoGroup();
        try
        {
            // Only the font's name: sizes, bold and the rest are left as they are.
            if (afterFontChange) Doc.GetRange(0, raw.Length).CharacterFormat.Name = BaseFont;
            foreach (var slot in Slots(raw, 0, raw.Length))
            {
                var paragraph = Doc.GetRange(slot.Start, slot.Start + slot.Length);
                var format = paragraph.ParagraphFormat;
                var style = format.Style;
                if (style is >= ParagraphStyle.Heading1 and <= ParagraphStyle.Heading6)
                {
                    var heading = WithItsMark(paragraph).CharacterFormat;
                    heading.Size = HeadingSize(style - ParagraphStyle.Heading1 + 1);
                    heading.Bold = FormatEffect.On;
                }
                else if (format.KeepTogether == FormatEffect.On && format.KeepWithNext != FormatEffect.On && slot.Length > 0)
                {
                    paragraph.CharacterFormat.Name = CodeFontName;
                }
            }
            foreach (var run in FormatRuns(0, raw.Length))
            {
                if (run.Code) Doc.GetRange(run.Start, run.End).CharacterFormat.Name = CodeFontName;
            }
            // The caret's own format was reset with everything else (and the base font or
            // size it was worked out from may be the thing that changed). Worked out again,
            // with whatever was asked for at the caret (Ctrl+B a moment ago) still in it.
            SetCaretFormat();
        }
        finally
        {
            Doc.EndUndoGroup();
            Doc.ApplyDisplayUpdates();
        }
        if (nothingToUndo) Doc.ClearUndoRedoHistory();
    }

    /// <summary>True when the selection takes in the whole body (as after Ctrl+A).</summary>
    public bool EverythingIsSelected()
    {
        var selection = Doc.Selection;
        int last = Math.Max(0, Doc.GetRange(0, 0).StoryLength - 1);
        return last > 0 && selection.StartPosition == 0 && selection.EndPosition >= last;
    }

    /// <summary>
    /// Deletes the whole body and leaves it plain text, as one undo step. Deleting everything
    /// the control's way leaves one empty paragraph that keeps the kind of the last one (a
    /// heading, a list item, a code block, a quote) and whatever was switched on for typing;
    /// that empty paragraph was then sent as an empty heading or bullet, and counted as
    /// "formatting" that switching to Plain Text would lose.
    /// </summary>
    public void DeleteEverything()
    {
        Doc.BeginUndoGroup();
        try
        {
            var all = Doc.GetRange(0, Math.Max(0, Doc.GetRange(0, 0).StoryLength - 1));
            all.SetText(TextSetOptions.None, string.Empty);
            var range = Doc.GetRange(0, 1);
            var format = range.ParagraphFormat;
            format.Style = ParagraphStyle.Normal;
            format.ListType = MarkerType.None;
            format.KeepTogether = FormatEffect.Off;
            format.KeepWithNext = FormatEffect.Off;
            format.NoLineNumber = FormatEffect.Off;
            format.Alignment = ParagraphAlignment.Left;
            format.SetIndents(0, 0, 0);
            Doc.Selection.SetRange(0, 0);
            // The mark that ends the body, which is all the text there now is; the caret takes
            // its format from it. Whatever was switched on for typing went with the text.
            MakePlain(range.CharacterFormat);
            _wish = null;
            SetCaretFormat();
        }
        finally { Doc.EndUndoGroup(); }
        Reshaped?.Invoke();
    }

    /// <summary>
    /// Makes a stretch of text plain body text: not bold, italic, underlined or struck through,
    /// in the base font and size, with no code mark. Never over a picture, whose number is
    /// written where the code mark is.
    /// </summary>
    private void MakePlain(ITextCharacterFormat characters)
    {
        characters.Bold = FormatEffect.Off;
        characters.Italic = FormatEffect.Off;
        characters.Underline = UnderlineType.None;
        characters.Strikethrough = FormatEffect.Off;
        characters.Size = BaseSize;
        characters.Name = BaseFont;
        characters.Kerning = 0;
    }

    /// <summary>
    /// -1 when the caret is at the start of a table cell, 1 when at its end, 2 when the cell is
    /// empty (both), and 0 otherwise or outside a table or with text selected. Backspace at a
    /// cell's start and Delete at its end would join two cells.
    /// </summary>
    public int TableCellEdge()
    {
        var selection = Doc.Selection;
        if (selection.StartPosition != selection.EndPosition) return 0;
        var block = BlockAtCaret();
        if (!block.InTable) return 0;
        bool atStart = selection.StartPosition == block.Start;
        bool atEnd = selection.StartPosition >= block.End - 1;
        return atStart && atEnd ? 2 : atStart ? -1 : atEnd ? 1 : 0;
    }

    /// <summary>
    /// Puts paragraphs in place of the selection, as one undo step: a paste, or a template. One
    /// paragraph goes in as text within the line the caret is on; several bring their own
    /// paragraph formats. The caret ends after what was inserted.
    /// </summary>
    public void InsertAtSelection(IReadOnlyList<RichParagraph> paragraphs, bool formatLast = true)
    {
        if (paragraphs.Count == 0) return;
        if (paragraphs.Count > 1)
        {
            var block = BlockAt(Doc.Selection.StartPosition);
            if (block.InTable)
            {
                // A paragraph break in a cell would be a new cell: the paragraphs go in as lines.
                var merged = new RichParagraph();
                for (int i = 0; i < paragraphs.Count; i++)
                {
                    if (i > 0) merged.Runs.Add(new RichRun(RichBody.LineBreak));
                    merged.Runs.AddRange(paragraphs[i].Runs);
                }
                paragraphs = new[] { merged };
            }
            else if (Doc.Selection.EndPosition < block.End - 1)
            {
                // Text follows the caret on its line. It ends up on the last pasted paragraph's
                // line and keeps the format it had (its quote, its list), as it would in Word.
                formatLast = false;
            }
        }
        Doc.BeginUndoGroup();
        Doc.BatchDisplayUpdates();
        try
        {
            var selection = Doc.Selection;
            int end = InsertAt(Doc.GetRange(selection.StartPosition, selection.EndPosition), paragraphs,
                wholeDocument: false, formatLast);
            Doc.Selection.SetRange(end, end);
        }
        finally
        {
            Doc.ApplyDisplayUpdates();
            Doc.EndUndoGroup();
        }
    }

    /// <summary>
    /// Puts lines of plain text (a template) in at the caret as plain paragraphs of their own:
    /// never glued to the line the caret is on, nor taking on its heading or quote. The text
    /// after the caret moves to a line of its own and keeps its format. The caret ends after the
    /// last line put in.
    /// </summary>
    public void InsertLines(IReadOnlyList<string> lines)
    {
        var selection = Doc.Selection;
        var block = BlockAt(selection.StartPosition);
        bool atStart = selection.StartPosition == block.Start;
        bool atEnd = selection.EndPosition >= block.End - 1;

        var paragraphs = new List<RichParagraph>();
        if (!atStart) paragraphs.Add(new RichParagraph());
        foreach (var line in lines)
        {
            var paragraph = new RichParagraph();
            if (line.Length > 0) paragraph.Runs.Add(new RichRun(RichBody.Clean(line)));
            paragraphs.Add(paragraph);
        }
        int tail = 0;
        if (!atEnd)
        {
            paragraphs.Add(new RichParagraph());
            tail = 1; // the break that starts the tail's line
        }
        InsertAtSelection(paragraphs, formatLast: atEnd);
        if (tail > 0)
        {
            int caret = Math.Max(0, Doc.Selection.StartPosition - tail);
            Doc.Selection.SetRange(caret, caret);
        }
    }

    /// <summary>Writes <paramref name="paragraphs"/> over <paramref name="target"/>; returns where they end.</summary>
    /// <param name="formatLast">
    /// False when the last paragraph is only there to push the text after the caret onto a line
    /// of its own: that text keeps the format it had.
    /// </param>
    private int InsertAt(ITextRange target, IReadOnlyList<RichParagraph> paragraphs, bool wholeDocument, bool formatLast = true)
    {
        int start = target.StartPosition;
        int lengthBefore = Raw().Length;
        int replaced = target.EndPosition - target.StartPosition;

        // 1. The text, with a placeholder character for each picture.
        var text = new StringBuilder();
        for (int i = 0; i < paragraphs.Count; i++)
        {
            // Between paragraphs, whatever they hold: an empty first paragraph (the blank line a
            // reply starts with) still needs its break.
            if (i > 0) text.Append('\r');
            AppendText(text, paragraphs[i]);
        }
        target.SetText(TextSetOptions.None, text.ToString());

        // Text set over other text takes the format of what was there (a heading's size and
        // bold, a quote's indent). Paragraphs that bring their own formats start from plain.
        bool ownFormats = wholeDocument || paragraphs.Count > 1;
        if (ownFormats)
        {
            var written0 = Doc.GetRange(start, start + text.Length);
            // Pictures are still stand-in characters here, so there is no number to lose.
            MakePlain(written0.CharacterFormat);
            if (wholeDocument)
            {
                var paragraphFormat = written0.ParagraphFormat;
                paragraphFormat.Style = ParagraphStyle.Normal;
                paragraphFormat.ListType = MarkerType.None;
                paragraphFormat.KeepTogether = FormatEffect.Off;
                paragraphFormat.KeepWithNext = FormatEffect.Off;
                paragraphFormat.NoLineNumber = FormatEffect.Off;
                paragraphFormat.Alignment = ParagraphAlignment.Left;
                paragraphFormat.SetIndents(0, 0, 0);
            }
        }

        // 2. Where each paragraph ended up, read back from the document, not assumed.
        var raw = Raw();
        int regionEnd = Math.Min(raw.Length, start + (raw.Length - lengthBefore + replaced));
        if (wholeDocument) regionEnd = raw.Length;
        var slots = Slots(raw, start, regionEnd);
        // An empty last paragraph (a blank line copied with the line before it, a template put
        // in front of other text) is the line the text after the region now starts.
        if (!wholeDocument && slots.Count == paragraphs.Count - 1 && (text.Length == 0 || text[^1] == (char)13))
            slots.Add(new Slot(regionEnd, 0, -1, 0));
        if (slots.Count != paragraphs.Count)
        {
            EditorLog.Write($"New editor: {paragraphs.Count} paragraphs were written but {slots.Count} were found; " +
                           "the text is in place without its formatting.");
            // Never leave a picture's stand-in character in a message.
            for (int i = Math.Min(regionEnd, raw.Length) - 1; i >= start; i--)
                if (raw[i] == ImagePlaceholder) Doc.GetRange(i, i + 1).SetText(TextSetOptions.None, string.Empty);
            return Math.Min(Raw().Length, start + (Raw().Length - lengthBefore + replaced));
        }

        // 3. Formats, last paragraph first: setting a link puts its address into the text, which
        //    moves everything after it.
        bool paragraphFormats = wholeDocument || paragraphs.Count > 1;
        for (int i = slots.Count - 1; i >= 0; i--)
            ApplyFormats(slots[i].Start, paragraphs[i],
                paragraphFormats
                && (i > 0 || wholeDocument || IsParagraphStart(raw, start))
                && (formatLast || i < slots.Count - 1));

        return Math.Min(Raw().Length, start + (Raw().Length - lengthBefore + replaced));
    }

    private static bool IsParagraphStart(string raw, int position) =>
        position == 0 || raw[position - 1] is '\r' or CellEnd;

    private static void AppendText(StringBuilder text, RichParagraph p)
    {
        foreach (var run in p.Runs)
            text.Append(run.Image is null ? run.Text : ImagePlaceholder.ToString());
    }

    private void ApplyFormats(int start, RichParagraph p, bool paragraphFormat)
    {
        // Runs, last first. Runs in a row with one address are one link, set once the first of
        // them has been formatted.
        var offsets = new int[p.Runs.Count + 1];
        for (int i = 0; i < p.Runs.Count; i++)
            offsets[i + 1] = offsets[i] + (p.Runs[i].Image is null ? p.Runs[i].Text.Length : 1);

        for (int i = p.Runs.Count - 1; i >= 0; i--)
        {
            var run = p.Runs[i];
            int from = start + offsets[i], to = start + offsets[i + 1];
            if (run.Image is { } image)
            {
                InsertImageAt(from, to, image);
            }
            else if (to > from)
            {
                var format = Doc.GetRange(from, to).CharacterFormat;
                if (run.Bold) format.Bold = FormatEffect.On;
                if (run.Italic) format.Italic = FormatEffect.On;
                if (run.Underline) format.Underline = UnderlineType.Single;
                if (run.Strike) format.Strikethrough = FormatEffect.On;
                // Text is code when it carries the mark or sits in a code block. A code block's
                // own text needs no mark. But a line of a code block that is put into another
                // paragraph (pasted into a sentence) is not in a block any more: it carries
                // the mark, or it would look like code and be sent as plain words.
                bool inBlock = p.Pre && paragraphFormat;
                if (run.Code || p.Pre) format.Name = CodeFontName;
                if ((run.Code || p.Pre) && !inBlock) format.Kerning = CodeMarkTwips / 20f;
            }

            bool firstOfLink = run.Link is not null
                               && (i == 0 || !string.Equals(p.Runs[i - 1].Link, run.Link, StringComparison.Ordinal));
            if (firstOfLink)
            {
                int last = i;
                while (last + 1 < p.Runs.Count && string.Equals(p.Runs[last + 1].Link, run.Link, StringComparison.Ordinal)) last++;
                SetLink(Doc.GetRange(from, start + offsets[last + 1]), run.Link!);
            }
        }

        if (!paragraphFormat) return;

        if (p.IsCell)
        {
            var cell = WholeParagraph(start);
            if (p.HeaderCell) cell.CharacterFormat.Bold = FormatEffect.On;
            var cellFormat = cell.ParagraphFormat;
            cellFormat.Style = ParagraphStyle.Normal;
            cellFormat.KeepTogether = FormatEffect.Off;
            cellFormat.ListType = MarkerType.None;
            cellFormat.KeepWithNext = FormatEffect.On;
            cellFormat.NoLineNumber = p.Row % 2 == 1 ? FormatEffect.On : FormatEffect.Off;
            cellFormat.WidowControl = p.Table % 2 == 1 ? FormatEffect.On : FormatEffect.Off;
            cellFormat.Alignment = p.CellAlign switch
            {
                "C" => ParagraphAlignment.Center,
                "R" => ParagraphAlignment.Right,
                _ => ParagraphAlignment.Left,
            };
            // One level in, so a table stands apart from the text around it.
            cellFormat.SetIndents(0, LevelIndent * (Math.Clamp(p.QuoteDepth, 0, 20) + 1), Math.Clamp(p.QuoteDepth, 0, 20));
            return;
        }

        var paragraph = WholeParagraph(start);
        // A paragraph being written has its runs' formats already; only a heading adds its own.
        if (p.Heading > 0) SetHeading(paragraph, p.Heading);
        else paragraph.ParagraphFormat.Style = ParagraphStyle.Normal;
        paragraph.ParagraphFormat.KeepTogether = p.Pre ? FormatEffect.On : FormatEffect.Off;
        paragraph.ParagraphFormat.KeepWithNext = FormatEffect.Off;
        SetQuoteAndList(paragraph, p.QuoteDepth, p.List, p.ListLevel);
    }

    private static void SetLink(ITextRange range, string address)
    {
        // RichEdit takes the address in quotes; a quote inside it would end it early.
        try { range.Link = "\"" + address.Replace("\"", "%22", StringComparison.Ordinal) + "\""; }
        catch (Exception ex) when (ex is ArgumentException or System.Runtime.InteropServices.COMException)
        {
            EditorLog.Debug($"New editor: could not set a link to {address}: {ex.Message}");
        }
    }

    /// <summary>
    /// A paragraph stops being a code block. Every way out comes through here, so that what
    /// the paragraph's text is and how it looks change together: the block mark goes, the text
    /// goes back to the base font, and any inline code mark on it goes too (inline code pasted
    /// into the block would otherwise be plain to look at and sent as code).
    /// </summary>
    private void LeaveCodeBlock(ITextRange paragraph)
    {
        paragraph.ParagraphFormat.KeepTogether = FormatEffect.Off;
        paragraph.CharacterFormat.Name = BaseFont;
        ClearCodeMark(paragraph.StartPosition, paragraph.EndPosition);
    }

    /// <summary>
    /// Makes a paragraph a heading, or with 0 normal text. Either way its text takes the size
    /// and weight of what it now is, which is what the command means; a body being loaded sets
    /// only the style on a normal paragraph, so bold text in it stays bold. The range takes in
    /// the mark that ends the paragraph.
    /// </summary>
    private void SetHeading(ITextRange paragraph, int level)
    {
        level = Math.Clamp(level, 0, 6);
        // Asked before the style is set: once a heading style is on, the control no longer
        // says the paragraph was "keep together", and a code block made a heading kept the
        // code font (seen in a test: "Consolas 18 bold").
        bool wasCodeBlock = paragraph.ParagraphFormat.KeepTogether == FormatEffect.On;
        paragraph.ParagraphFormat.Style = level == 0 ? ParagraphStyle.Normal : ParagraphStyle.Heading1 + (level - 1);
        if (level > 0)
        {
            // "Keep with next" and "keep together" mean a table cell and a code block here; a
            // heading style must not bring either with it.
            paragraph.ParagraphFormat.KeepWithNext = FormatEffect.Off;
            if (wasCodeBlock) LeaveCodeBlock(paragraph);
            paragraph.ParagraphFormat.KeepTogether = FormatEffect.Off;
        }
        var format = paragraph.CharacterFormat;
        format.Size = level == 0 ? BaseSize : HeadingSize(level);
        format.Bold = level == 0 ? FormatEffect.Off : FormatEffect.On;
    }

    /// <summary>
    /// A paragraph's text together with the paragraph mark that ends it, for a range that
    /// leaves the mark out: the stretches the font repair walks do. Never for a range that
    /// already takes its mark in, as the ranges of the heading commands do. There the character
    /// after the range is the next paragraph's first, and when that paragraph is empty it is
    /// its mark: the range would reach over the blank line below and format it as a heading.
    /// </summary>
    private ITextRange WithItsMark(ITextRange paragraph)
    {
        string raw = Raw();
        int end = paragraph.EndPosition;
        bool markFollows = end >= raw.Length || raw[end] == '\r';
        return markFollows ? Doc.GetRange(paragraph.StartPosition, end + 1) : paragraph;
    }

    /// <summary>
    /// Quote depth goes in the right indent, one point a level, where it is kept but not seen;
    /// what is seen is a left indent for each level of quote and of list.
    /// </summary>
    private static void SetQuoteAndList(ITextRange paragraph, int quoteDepth, RichListKind list, int listLevel)
    {
        var format = paragraph.ParagraphFormat;
        quoteDepth = Math.Clamp(quoteDepth, 0, 20);
        listLevel = list == RichListKind.None ? 0 : Math.Clamp(listLevel, 0, 8);
        switch (list)
        {
            case RichListKind.Bullet:
                format.ListType = MarkerType.Bullet;
                break;
            case RichListKind.Numbered:
                format.ListType = MarkerType.Arabic;
                format.ListStyle = MarkerStyle.Period;
                format.ListStart = 1;
                break;
            default:
                format.ListType = MarkerType.None;
                break;
        }
        if (list != RichListKind.None) format.ListLevelIndex = listLevel;
        format.SetIndents(0, LevelIndent * (quoteDepth + listLevel), quoteDepth);
    }

    /// <param name="drawing">What to draw, when the caller has already asked for it; otherwise it is asked for here.</param>
    /// <param name="sameAs">
    /// The number of the object this one is drawn in place of, when it is the same record
    /// drawn again (its bytes arrived). The new object carries the same number, so drawing
    /// again uses no numbers up. Null gives the object a number of its own.
    /// </param>
    private void InsertImageAt(int from, int to, EditorImage info, BitmapSource? drawing = null, int? sameAs = null)
    {
        // Before anything is touched: an object that cannot be given a number must never get
        // into the document. It would be shown and not sent, or, having taken the character
        // format of the picture before it, be sent as that picture.
        if (sameAs == null && _lastPictureTag >= LastTagTwips - FirstTagTwips)
            throw new InvalidOperationException("This document has had more pictures put in it than the editor can tell apart.");
        var bitmap = drawing ?? _resolveImage(info.Src);
        double width = bitmap?.PixelWidth ?? 64, height = bitmap?.PixelHeight ?? 48;
        if (bitmap is not null && info.Width is > 0)
        {
            height = height * info.Width.Value / Math.Max(1, width);
            width = info.Width.Value;
        }
        if (width > EditorMetrics.MaxImageWidth)
        {
            height = height * EditorMetrics.MaxImageWidth / width;
            width = EditorMetrics.MaxImageWidth;
        }
        // Never too small to see: a picture sized 1 by 1 would go out unnoticed (#729).
        width = Math.Max(width, EditorMetrics.MinImageSize);
        height = Math.Max(height, EditorMetrics.MinImageSize);

        var range = Doc.GetRange(from, to);
        range.SetText(TextSetOptions.None, string.Empty);
        using var png = new MemoryStream(EncodePng(bitmap ?? Placeholder()));
        range.InsertImage((int)Math.Round(width), (int)Math.Round(height), 0, VerticalCharacterAlignment.Baseline,
            info.AccessibleName, png.AsRandomAccessStream());
        // The number that says which picture this object is. See _pictures. If it cannot be
        // put on, the object comes out again and the failure goes to the caller.
        int tag = sameAs ?? _lastPictureTag + 1;
        try
        {
            Doc.GetRange(from, from + 1).CharacterFormat.Kerning = (FirstTagTwips + tag) / 20f;
            if (TagAt(from) != tag) throw new InvalidOperationException("The control did not keep a picture's number.");
        }
        catch
        {
            Doc.GetRange(from, from + 1).SetText(TextSetOptions.None, string.Empty);
            throw;
        }
        if (sameAs == null) _lastPictureTag = tag;
        _pictures[tag] = info;
    }

    private int _lastPictureTag;

    private static byte[] EncodePng(BitmapSource bitmap)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private static BitmapSource? s_placeholder;

    /// <summary>A plain grey frame, drawn for a picture whose bytes are not here yet.</summary>
    private static BitmapSource Placeholder()
    {
        if (s_placeholder != null) return s_placeholder;
        const int w = 64, h = 48;
        var pixels = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                bool edge = x == 0 || y == 0 || x == w - 1 || y == h - 1;
                byte shade = edge ? (byte)128 : (byte)220;
                int at = (y * w + x) * 4;
                pixels[at] = pixels[at + 1] = pixels[at + 2] = shade;
                pixels[at + 3] = 255;
            }
        }
        var bitmap = BitmapSource.Create(w, h, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, pixels, w * 4);
        bitmap.Freeze();
        return s_placeholder = bitmap;
    }

    // ─────────────────────────────── Reading ─────────────────────────────────

    private readonly record struct Slot(int Start, int Length, int Table, int Row);

    /// <summary>
    /// The paragraphs and table cells of raw document text between two positions, in order. A table
    /// row is a row-start mark and a break, its cells each ended by a cell mark, then a row-end
    /// mark and a break.
    /// </summary>
    internal static List<(int Start, int Length, int Table, int Row)> SlotsOf(string raw, int from, int to)
    {
        var slots = new List<(int, int, int, int)>();
        int table = -1, row = 0;
        bool inTable = false;
        int pos = from;
        while (pos < to)
        {
            if (raw[pos] == RowStart)
            {
                if (!inTable) { table++; row = 0; inTable = true; }
                pos += pos + 1 < to && raw[pos + 1] == '\r' ? 2 : 1;
                while (pos < to && raw[pos] != RowEnd)
                {
                    int cellEnd = raw.IndexOf(CellEnd, pos, to - pos);
                    if (cellEnd < 0) { cellEnd = to; }
                    slots.Add((pos, cellEnd - pos, table, row));
                    pos = Math.Min(to, cellEnd + 1);
                }
                pos += pos + 1 < to && raw[pos + 1] == '\r' ? 2 : 1;
                row++;
                continue;
            }
            inTable = false;
            int end = raw.IndexOf('\r', pos, to - pos);
            if (end < 0) end = to;
            slots.Add((pos, end - pos, -1, 0));
            pos = end + 1;
        }
        return slots;
    }

    private static List<Slot> Slots(string raw, int from, int to) =>
        SlotsOf(raw, from, to).Select(s => new Slot(s.Start, s.Length, s.Table, s.Row)).ToList();

    private readonly record struct FormatRun(int Start, int End, bool Bold, bool Italic, bool Underline, bool Strike,
        bool Code, LinkType LinkType, string? Link);

    /// <summary>The stretches of one character format between two positions.</summary>
    private List<FormatRun> FormatRuns(int from, int to)
    {
        var runs = new List<FormatRun>();
        int at = from;
        while (at < to)
        {
            var range = Doc.GetRange(at, at);
            range.MoveEnd(TextRangeUnit.CharacterFormat, 1);
            int end = Math.Min(Math.Max(range.EndPosition, at + 1), to);
            range = Doc.GetRange(at, end);
            var format = range.CharacterFormat;
            var linkType = format.LinkType;
            string? link = null;
            if (linkType is LinkType.FriendlyLinkName or LinkType.ClientLink)
                link = range.Link?.Trim('"').Replace("%22", "\"", StringComparison.Ordinal);
            runs.Add(new FormatRun(at, end,
                format.Bold == FormatEffect.On, format.Italic == FormatEffect.On,
                format.Underline is not (UnderlineType.None or UnderlineType.Undefined),
                format.Strikethrough == FormatEffect.On,
                IsCodeMark(format.Kerning), linkType, link));
            at = end;
        }
        return runs;
    }

    /// <summary>
    /// For tests: each paragraph's style and marks, and the font and size of each stretch of
    /// one character format in it (with "bold" and "code" where it is bold or carries the
    /// inline code mark), as "[Heading2 kt=Off kn=Off] 0-9 Segoe UI 14.25 bold | ...". It
    /// shows what the control did to fonts, which the HTML only shows by its consequences.
    /// Each stretch is given by where it starts and ends counted from the start of its own
    /// paragraph. With text selected, only the paragraphs the selection touches are given, so
    /// a test can read one line of a long document.
    /// </summary>
    internal string FontsForTest()
    {
        string raw = Raw();
        var selection = Doc.Selection;
        int selectedFrom = selection.StartPosition, selectedTo = selection.EndPosition;
        var parts = new List<string>();
        foreach (var slot in Slots(raw, 0, raw.Length))
        {
            if (selectedTo > selectedFrom && (slot.Start + slot.Length < selectedFrom || slot.Start >= selectedTo)) continue;
            var format = Doc.GetRange(slot.Start, slot.Start + slot.Length).ParagraphFormat;
            var runs = new List<string>();
            int at = slot.Start, to = slot.Start + slot.Length;
            while (at < to)
            {
                var range = Doc.GetRange(at, at);
                range.MoveEnd(TextRangeUnit.CharacterFormat, 1);
                int end = Math.Min(Math.Max(range.EndPosition, at + 1), to);
                var characters = Doc.GetRange(at, end).CharacterFormat;
                runs.Add(string.Create(CultureInfo.InvariantCulture, $"{at - slot.Start}-{end - slot.Start} {characters.Name} {characters.Size}{(characters.Bold == FormatEffect.On ? " bold" : "")}{(IsCodeMark(characters.Kerning) ? " code" : "")}"));
                at = end;
            }
            parts.Add($"[{format.Style} kt={format.KeepTogether} kn={format.KeepWithNext}] {string.Join(", ", runs)}");
        }
        return string.Join(" | ", parts);
    }


    /// <summary>The paragraphs the selection takes in, cut down to what is selected: for Copy.</summary>
    public List<RichParagraph> ReadSelection()
    {
        var selection = Doc.Selection;
        return selection.EndPosition > selection.StartPosition
            ? Read(selection.StartPosition, selection.EndPosition)
            : new List<RichParagraph>();
    }

    /// <summary>The body as it stands now, or the part of it between two positions.</summary>
    public List<RichParagraph> Read(int rangeStart = 0, int rangeEnd = int.MaxValue)
    {
        var raw = Raw();
        var slots = Slots(raw, 0, raw.Length);

        var formats = FormatRuns(0, raw.Length);
        var pictures = PicturePositions(raw);
        var result = new List<RichParagraph>(slots.Count);
        int formatIndex = 0;

        int table = -1, row = 0;
        bool previousWasCell = false;
        FormatEffect rowMark = FormatEffect.Off, tableMark = FormatEffect.Off;

        foreach (var slot in slots)
        {
            var paragraph = new RichParagraph();
            var paragraphFormat = Doc.GetRange(slot.Start, slot.Start).ParagraphFormat;
            paragraph.QuoteDepth = Math.Clamp((int)Math.Round(paragraphFormat.RightIndent), 0, 20);

            // A cell is a paragraph marked "keep with next". A new row is where "no line number"
            // changes; a new table is where "widow control" changes, or after anything not a cell.
            bool isCell = paragraphFormat.KeepWithNext == FormatEffect.On;
            if (isCell)
            {
                var thisRow = paragraphFormat.NoLineNumber;
                var thisTable = paragraphFormat.WidowControl;
                if (!previousWasCell || thisTable != tableMark)
                {
                    table++;
                    row = 0;
                }
                else if (thisRow != rowMark)
                {
                    row++;
                }
                rowMark = thisRow;
                tableMark = thisTable;
                paragraph.Table = table;
                paragraph.Row = row;
            }
            previousWasCell = isCell;

            if (slot.Start + slot.Length < rangeStart || slot.Start >= rangeEnd) continue;
            int begin = Math.Max(slot.Start, rangeStart);
            int end = Math.Min(slot.Start + slot.Length, rangeEnd);
            while (formatIndex < formats.Count && formats[formatIndex].End <= slot.Start) formatIndex++;
            bool allBold = slot.Length > 0;
            for (int f = formatIndex; f < formats.Count && formats[f].Start < end; f++)
            {
                var run = formats[f];
                // A link's address sits in the text, out of sight, in front of its name.
                if (run.LinkType == LinkType.FriendlyLinkAddress) continue;
                int from = Math.Max(run.Start, begin), to = Math.Min(run.End, end);
                if (to <= from) continue;
                string? link = run.LinkType switch
                {
                    LinkType.FriendlyLinkName or LinkType.ClientLink => run.Link,
                    LinkType.AutoLink or LinkType.AutoLinkEmail => AutoLinkAddress(raw[from..to], run.LinkType),
                    _ => null,
                };
                AddRuns(paragraph, raw, from, to, run, string.IsNullOrEmpty(link) ? null : link, pictures);
                if (!run.Bold) allBold = false;
            }

            if (isCell)
            {
                paragraph.HeaderCell = allBold;
                paragraph.CellAlign = paragraphFormat.Alignment switch
                {
                    ParagraphAlignment.Center => "C",
                    ParagraphAlignment.Right => "R",
                    _ => null,
                };
            }
            else
            {
                var style = paragraphFormat.Style;
                if (style is >= ParagraphStyle.Heading1 and <= ParagraphStyle.Heading6)
                    paragraph.Heading = style - ParagraphStyle.Heading1 + 1;
                paragraph.Pre = paragraphFormat.KeepTogether == FormatEffect.On;
                paragraph.Rule = !paragraph.Pre && paragraph.Text == RichBody.RuleText;
                switch (paragraphFormat.ListType)
                {
                    case MarkerType.None or MarkerType.Undefined:
                        break;
                    case MarkerType.Bullet:
                        paragraph.List = RichListKind.Bullet;
                        break;
                    default:
                        paragraph.List = RichListKind.Numbered;
                        break;
                }
                if (paragraph.List != RichListKind.None)
                    paragraph.ListLevel = Math.Clamp(paragraphFormat.ListLevelIndex, 0, 8);
                if (paragraph.Pre)
                {
                    // A code block is its text; fonts inside it are not separate formatting.
                    var text = paragraph.Text;
                    paragraph.Runs.Clear();
                    if (text.Length > 0) paragraph.Runs.Add(new RichRun(text, Code: true));
                }
            }
            result.Add(paragraph);
        }
        // The line Load puts after a table that ends the body is not part of the body.
        if (rangeStart == 0 && rangeEnd == int.MaxValue && result.Count >= 2
            && result[^1] is { IsCell: false, Runs.Count: 0 } && result[^2].IsCell)
            result.RemoveAt(result.Count - 1);
        return result;
    }

    private static string AutoLinkAddress(string text, LinkType type) =>
        type == LinkType.AutoLinkEmail && !text.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
            ? "mailto:" + text
            : text;

    private static void AddRuns(RichParagraph paragraph, string raw, int from, int to, FormatRun format, string? link,
        Dictionary<int, EditorImage> pictures)
    {
        int textStart = from;
        void Flush(int upTo)
        {
            if (upTo <= textStart) return;
            var run = new RichRun(raw[textStart..upTo], format.Bold, format.Italic, format.Underline, format.Strike,
                format.Code, link);
            if (paragraph.Runs.Count > 0 && paragraph.Runs[^1] is { Image: null } last && last.SameFormatAs(run))
                paragraph.Runs[^1] = last with { Text = last.Text + run.Text };
            else
                paragraph.Runs.Add(run);
        }

        for (int i = from; i < to; i++)
        {
            if (raw[i] != ObjectChar) continue;
            Flush(i);
            textStart = i + 1;
            // A picture QuickMail did not put there (it has no record of it) is left out.
            if (pictures.TryGetValue(i, out var info))
                paragraph.Runs.Add(new RichRun(RichBody.ObjectChar, Link: link, Image: info));
        }
        Flush(to);
    }

    /// <summary>
    /// Where each picture in the body is now, and which picture it is: every object character,
    /// with the record for the number it carries (see <see cref="_pictures"/>). An object with
    /// no number this document gave out is not a picture the editor put there, and is left out.
    /// </summary>
    private Dictionary<int, EditorImage> PicturePositions(string raw)
    {
        var positions = new Dictionary<int, EditorImage>();
        int unknown = 0;
        for (int i = raw.IndexOf(ObjectChar); i >= 0; i = raw.IndexOf(ObjectChar, i + 1))
        {
            if (TagAt(i) is { } tag && _pictures.TryGetValue(tag, out var info)) positions[i] = info;
            else unknown++;
        }
        // An object the editor does not know is shown and not sent. That must never pass
        // unseen: it is logged, once for each change in how many there are.
        if (unknown != _unknownObjects)
        {
            _unknownObjects = unknown;
            if (unknown > 0)
                EditorLog.Write($"{unknown} object(s) in the formatted document carry no picture number the editor gave out, and are left out of what is read from it.");
        }
        return positions;
    }

    private int _unknownObjects;

    // A tag is written as the "kerning size" of the object's character: a number the control
    // keeps with the character, draws nothing for on a picture, and reports to nobody. The
    // control holds it in twentieths of a point, so tags are counted in those. They start at
    // 100 points: text typed straight after a picture takes the picture's character format,
    // and a kerning size of 100 points or more changes nothing about text smaller than that.
    private const int FirstTagTwips = 2000;
    private const int LastTagTwips = 65000;

    private int? TagAt(int position)
    {
        float points = Doc.GetRange(position, position + 1).CharacterFormat.Kerning;
        if (float.IsNaN(points) || points < FirstTagTwips / 20f || points > LastTagTwips / 20f) return null;
        return (int)Math.Round(points * 20) - FirstTagTwips;
    }

    /// <summary>
    /// For tests: for each picture in the body, in document order, whether the editor knows
    /// which picture it is ("known") or the object carries no number it gave out ("unknown").
    /// </summary>
    internal string PictureTags()
    {
        string raw = Raw();
        var known = new List<string>();
        for (int i = raw.IndexOf(ObjectChar); i >= 0; i = raw.IndexOf(ObjectChar, i + 1))
            known.Add(TagAt(i) is { } tag && _pictures.ContainsKey(tag) ? "known" : "unknown");
        return known.Count == 0 ? "no pictures" : string.Join(", ", known);
    }

    /// <summary>The Content-IDs and other sources of the pictures in the body now.</summary>
    public IEnumerable<EditorImage> Pictures() => PicturePositions(Raw()).Values;

    // ─────────────────────────────── Pictures ────────────────────────────────

    /// <summary>Puts a picture in place of the selection; the caret ends after it.</summary>
    public void InsertImage(EditorImage info)
    {
        Doc.BeginUndoGroup();
        try
        {
            var selection = Doc.Selection;
            int at = selection.StartPosition;
            InsertImageAt(at, selection.EndPosition, info);
            Doc.Selection.SetRange(at + 1, at + 1);
        }
        finally { Doc.EndUndoGroup(); }
    }

    /// <summary>
    /// The picture just after the caret, else just before it, with where it is; null when there
    /// is none. Just after is where the caret sits when a screen reader reads the picture.
    /// </summary>
    public (int Position, EditorImage Info)? ImageAtCaret()
    {
        var raw = Raw();
        var pictures = PicturePositions(raw);
        int caret = Doc.Selection.StartPosition;
        if (pictures.TryGetValue(caret, out var after)) return (caret, after);
        if (caret > 0 && pictures.TryGetValue(caret - 1, out var before)) return (caret - 1, before);
        return null;
    }

    /// <summary>
    /// Where this very picture (the same record, not an equal one) is now, or null when it is
    /// not in the body: deleted, or replaced by a changed copy.
    /// </summary>
    public int? PositionOf(EditorImage info)
    {
        foreach (var (position, now) in PicturePositions(Raw()))
            if (ReferenceEquals(now, info)) return position;
        return null;
    }

    public void RemoveImage(int position)
    {
        // Undo brings the object back, and with it the number that says which picture it is.
        Doc.GetRange(position, position + 1).SetText(TextSetOptions.None, string.Empty);
        Doc.Selection.SetRange(position, position);
    }

    /// <summary>
    /// Changes a picture's description. The object cannot be renamed in place, so it is drawn
    /// again with the new alternative text, as one undo step. The new object carries a number
    /// of its own, for the new record; Undo puts the old object back, with the old number and
    /// so the old record, and Redo the new one.
    /// </summary>
    public void ReplaceImage(int position, EditorImage info)
    {
        Doc.BeginUndoGroup();
        try
        {
            InsertImageAt(position, position + 1, info);
            Doc.Selection.SetRange(position, position);
        }
        finally { Doc.EndUndoGroup(); }
    }

    /// <summary>Draws pictures whose bytes have arrived since the body was loaded (a reply's quoted pictures).</summary>
    /// <remarks>
    /// The picture source is asked once for each picture <paramref name="arrived"/> lets through,
    /// and a picture it has nothing for is left as it is drawn now. Each is drawn again as the
    /// same picture: the new object carries the number the old one had.
    /// </remarks>
    public void RedrawPictures(Func<EditorImage, bool> arrived)
    {
        var raw = Raw();
        var selection = Doc.Selection;
        int start = selection.StartPosition, end = selection.EndPosition;
        // Drawing a picture again is three changes to the document (the old object out, the
        // new one in, its number on). Undone one at a time, the first Undo would take only the
        // number off, and the picture would be dropped from what is sent or sent as the one
        // before it. So the whole redraw is one step; and with nothing to undo before it, it
        // is no step at all, as for a load.
        bool nothingToUndo = !Doc.CanUndo();
        Doc.BeginUndoGroup();
        try
        {
            foreach (var (position, info) in PicturePositions(raw).OrderByDescending(p => p.Key).ToList())
            {
                if (!arrived(info)) continue;
                if (_resolveImage(info.Src) is not { } drawing) continue;
                InsertImageAt(position, position + 1, info, drawing, sameAs: TagAt(position));
            }
        }
        finally
        {
            Doc.EndUndoGroup();
        }
        if (nothingToUndo) Doc.ClearUndoRedoHistory();
        Doc.Selection.SetRange(start, end);
    }

    // ─────────────────────────── Character formatting ────────────────────────

    // The control keeps a format for the caret that is separate from the text around it, and
    // the next letter typed takes that. Left to the control, it follows the text only when the
    // caret is moved: a line made a heading under the caret went on taking letters in body size,
    // and a code block made normal text went on taking them in the code font. The control also
    // resets it on its own schedule: when it finishes loading, some time after a body has been
    // loaded into it, and when it is given a new base font or size.
    //
    // So the caret's whole format is worked out in one place (SetCaretFormat), from two things:
    // the paragraph the caret is in with the text it continues, and what the user has asked for
    // at this caret position (Ctrl+B and the like with nothing selected). Everything that
    // changes the document under a caret that stays where it is calls it. What it set is
    // remembered whole, and put back before the next letter is typed if the control has
    // dropped any of it (EnsureTypingFormat). Nothing else writes the caret's format.

    /// <summary>Everything about the caret's format that the editor decides.</summary>
    private readonly record struct CaretFormat(string Name, float Size, bool Bold, bool Italic, bool Underline, bool Strike, bool Code);

    /// <summary>
    /// What the user asked for with nothing selected, and where the caret was: each of the four
    /// is null until it is asked for. <c>NotCode</c> is Clear Formatting's: what is typed next
    /// is not inline code.
    /// </summary>
    private readonly record struct CaretWish(int Position, bool? Bold = null, bool? Italic = null, bool? Underline = null,
        bool? Strike = null, bool NotCode = false);

    private CaretWish? _wish;

    // What SetCaretFormat last put on the caret, and where the caret was.
    private (int Position, CaretFormat Format)? _typingFormat;

    /// <summary>
    /// The format the caret has at a position. The rule, in the order it is applied:
    /// <list type="number">
    /// <item>Bold, italic, underline, strikethrough and the inline code mark are those of the
    /// text the caret continues: the character before it, or at the start of a paragraph the
    /// one after it, which in an empty paragraph is the mark that ends it.</item>
    /// <item>The kind of paragraph then decides what is its own. A heading is bold and its
    /// level's size. A code block is in the code font and carries no inline mark (the block is
    /// what makes its text code). Anything else (normal text, a list item, a quote, a table
    /// cell) is body size.</item>
    /// <item>What the user asked for at this position wins over both for the four character
    /// formats, and Clear Formatting's wish takes the inline code mark off. So Ctrl+B in a
    /// heading, where everything is bold, turns bold off for what is typed next, as it does
    /// for selected heading text.</item>
    /// <item>The font follows from the rest: the code font in a code block or with the inline
    /// mark, the base font otherwise. No font carries meaning.</item>
    /// </list>
    /// </summary>
    private CaretFormat CaretFormatAt(int caret, CaretWish? wish)
    {
        var block = BlockAt(caret);
        int continued = caret > block.Start ? caret - 1 : caret;
        var text = Doc.GetRange(continued, continued + 1).CharacterFormat;
        bool bold = text.Bold == FormatEffect.On;
        bool italic = text.Italic == FormatEffect.On;
        bool underline = text.Underline is not (UnderlineType.None or UnderlineType.Undefined);
        bool strike = text.Strikethrough == FormatEffect.On;
        bool code = IsCodeMark(text.Kerning);

        if (block.Heading > 0) bold = true;
        if (block.Pre) code = false;

        if (wish is { } asked)
        {
            bold = asked.Bold ?? bold;
            italic = asked.Italic ?? italic;
            underline = asked.Underline ?? underline;
            strike = asked.Strike ?? strike;
            if (asked.NotCode) code = false;
        }

        return new CaretFormat(
            block.Pre || code ? CodeFontName : BaseFont,
            block.Heading > 0 ? HeadingSize(block.Heading) : BaseSize,
            bold, italic, underline, strike, code);
    }

    /// <summary>
    /// Works out the caret's format (<see cref="CaretFormatAt"/>) and puts it on. The one place
    /// the caret's format is decided. Call it after anything that changes the document under a
    /// caret that stays where it is, with the caret already where it will be left. With text
    /// selected there is no caret, and nothing is remembered.
    /// </summary>
    private void SetCaretFormat()
    {
        var selection = Doc.Selection;
        if (selection.StartPosition != selection.EndPosition)
        {
            _wish = null;
            _typingFormat = null;
            return;
        }
        int caret = selection.StartPosition;
        if (_wish is { } wish && wish.Position != caret) _wish = null;
        var format = CaretFormatAt(caret, _wish);
        PutOnCaret(format);
        _typingFormat = (caret, format);
    }

    /// <summary>Writes a format to the caret: only what differs, so a caret that is right is not touched.</summary>
    private void PutOnCaret(CaretFormat wanted)
    {
        var caret = Doc.Selection.CharacterFormat;
        if (!string.Equals(caret.Name, wanted.Name, StringComparison.Ordinal)) caret.Name = wanted.Name;
        float size = caret.Size;
        if (float.IsNaN(size) || Math.Abs(size - wanted.Size) > 0.01f) caret.Size = wanted.Size;
        if ((caret.Bold == FormatEffect.On) != wanted.Bold) caret.Bold = wanted.Bold ? FormatEffect.On : FormatEffect.Off;
        if ((caret.Italic == FormatEffect.On) != wanted.Italic) caret.Italic = wanted.Italic ? FormatEffect.On : FormatEffect.Off;
        bool underlined = caret.Underline is not (UnderlineType.None or UnderlineType.Undefined);
        if (underlined != wanted.Underline) caret.Underline = wanted.Underline ? UnderlineType.Single : UnderlineType.None;
        if ((caret.Strikethrough == FormatEffect.On) != wanted.Strike) caret.Strikethrough = wanted.Strike ? FormatEffect.On : FormatEffect.Off;
        // Only the code mark is written or taken off. Any other value there is a picture's
        // number, which a caret just after a picture carries and which means nothing on text.
        if (IsCodeMark(caret.Kerning) != wanted.Code) caret.Kerning = wanted.Code ? CodeMarkTwips / 20f : 0;
    }

    /// <summary>
    /// Call before a typed character goes in. If the caret is where its format was last set
    /// and the control has since dropped any of it, it is put back: all of it, the font, size
    /// and code mark with the rest.
    /// </summary>
    public void EnsureTypingFormat()
    {
        if (_typingFormat is not { } remembered) return;
        var selection = Doc.Selection;
        if (selection.StartPosition != selection.EndPosition || selection.StartPosition != remembered.Position)
        {
            ForgetTypingFormat(); // the caret moved: what is there now decides
            return;
        }
        PutOnCaret(remembered.Format);
    }

    /// <summary>The caret moved: a format set or asked for somewhere else no longer applies.</summary>
    public void ForgetTypingFormatIfMoved()
    {
        int? position = _typingFormat?.Position ?? _wish?.Position;
        if (position == null) return;
        var selection = Doc.Selection;
        if (selection.StartPosition != selection.EndPosition || selection.StartPosition != position) ForgetTypingFormat();
    }

    /// <summary>
    /// What was set or asked for at the caret no longer applies: the text beside it is about
    /// to change in a way that does not move the caret (Delete), and what is there then decides.
    /// </summary>
    public void ForgetTypingFormat()
    {
        _wish = null;
        _typingFormat = null;
    }

    /// <summary>
    /// Undo or Redo has run. The paragraph under the caret may be another kind than the one
    /// its format was worked out for, and what was asked for belonged to the text as it was.
    /// </summary>
    public void AfterUndoOrRedo()
    {
        _wish = null;
        SetCaretFormat();
    }

    /// <summary>
    /// Turns one character format on or off: on the selected text, or with nothing selected as
    /// a wish for what is typed next at this caret position.
    /// </summary>
    private bool Toggle(Func<ITextCharacterFormat, bool> isOn, Action<ITextCharacterFormat, bool> set, Func<CaretWish, bool, CaretWish> ask)
    {
        var selection = Doc.Selection;
        var format = selection.CharacterFormat;
        bool on = !isOn(format);
        if (selection.StartPosition != selection.EndPosition)
        {
            set(format, on);
            ForgetTypingFormat();
            return on;
        }
        int caret = selection.StartPosition;
        _wish = ask(_wish is { } wish && wish.Position == caret ? wish : new CaretWish(caret), on);
        SetCaretFormat();
        return on;
    }

    public bool ToggleBold() => Toggle(
        format => format.Bold == FormatEffect.On,
        (format, on) => format.Bold = on ? FormatEffect.On : FormatEffect.Off,
        (wish, on) => wish with { Bold = on });

    public bool ToggleItalic() => Toggle(
        format => format.Italic == FormatEffect.On,
        (format, on) => format.Italic = on ? FormatEffect.On : FormatEffect.Off,
        (wish, on) => wish with { Italic = on });

    public bool ToggleUnderline() => Toggle(
        format => format.Underline is not (UnderlineType.None or UnderlineType.Undefined),
        (format, on) => format.Underline = on ? UnderlineType.Single : UnderlineType.None,
        (wish, on) => wish with { Underline = on });

    public bool ToggleStrikethrough() => Toggle(
        format => format.Strikethrough == FormatEffect.On,
        (format, on) => format.Strikethrough = on ? FormatEffect.On : FormatEffect.Off,
        (wish, on) => wish with { Strike = on });

    // ─────────────────────────── Paragraph formatting ────────────────────────

    /// <summary>What a paragraph is, as the commands and announcements need it.</summary>
    /// <param name="TableRow">For a cell, its row counted from 1; otherwise 0.</param>
    /// <param name="TableColumn">For a cell, its column counted from 1; otherwise 0.</param>
    internal readonly record struct BlockInfo(int Start, int End, int Heading, bool Pre, RichListKind List, int ListLevel,
        int QuoteDepth, bool InTable, int TableRow = 0, int TableColumn = 0);

    /// <summary>The paragraph the caret is in.</summary>
    public BlockInfo BlockAtCaret() => BlockAt(Doc.Selection.StartPosition);

    private BlockInfo BlockAt(int position)
    {
        var range = WholeParagraph(position);
        var format = range.ParagraphFormat;
        var style = format.Style;
        int heading = style is >= ParagraphStyle.Heading1 and <= ParagraphStyle.Heading6 ? style - ParagraphStyle.Heading1 + 1 : 0;
        var list = format.ListType switch
        {
            MarkerType.None or MarkerType.Undefined => RichListKind.None,
            MarkerType.Bullet => RichListKind.Bullet,
            _ => RichListKind.Numbered,
        };
        bool inTable = format.KeepWithNext == FormatEffect.On;
        return new BlockInfo(range.StartPosition, range.EndPosition, heading, format.KeepTogether == FormatEffect.On,
            list, list == RichListKind.None ? 0 : Math.Clamp(format.ListLevelIndex, 0, 8),
            Math.Clamp((int)Math.Round(format.RightIndent), 0, 20), inTable);
    }

    /// <summary>
    /// The whole paragraph at a position. RichEdit's own paragraph unit stops at a line break
    /// inside a paragraph (a second line in a table cell or a code block), which made that line
    /// count as a cell of its own and ending a code block act on its last line alone.
    /// </summary>
    private ITextRange WholeParagraph(int position)
    {
        var range = Doc.GetRange(position, position);
        range.Expand(TextRangeUnit.Paragraph);
        int start = range.StartPosition, end = range.EndPosition;
        for (int guard = 0; start > 0 && guard < 10_000 && CharAt(start - 1) == '\v'; guard++)
        {
            var before = Doc.GetRange(start - 1, start - 1);
            before.Expand(TextRangeUnit.Paragraph);
            if (before.StartPosition >= start) break;
            start = before.StartPosition;
        }
        for (int guard = 0; end > start && guard < 10_000 && CharAt(end - 1) == '\v'; guard++)
        {
            var after = Doc.GetRange(end, end);
            after.Expand(TextRangeUnit.Paragraph);
            if (after.EndPosition <= end) break;
            end = after.EndPosition;
        }
        return Doc.GetRange(start, end);
    }

    private char CharAt(int position)
    {
        Doc.GetRange(position, position + 1).GetText(TextGetOptions.None, out var text);
        return string.IsNullOrEmpty(text) ? '\0' : text[0];
    }

    /// <summary>
    /// The caret's paragraph with, for a table cell, its row and column: found by walking back
    /// through the cells before it, so only asked where it will be spoken.
    /// </summary>
    public BlockInfo BlockAtCaretWithTablePosition()
    {
        var block = BlockAtCaret();
        if (!block.InTable) return block;

        var here = Doc.GetRange(block.Start, block.Start).ParagraphFormat;
        var tableMark = here.WidowControl;
        var rowMark = here.NoLineNumber;
        int row = 1, column = 1;
        bool inFirstRow = true;
        int at = block.Start;
        for (int guard = 0; at > 0 && guard < 5000; guard++)
        {
            var previous = WholeParagraph(at - 1);
            var format = previous.ParagraphFormat;
            if (format.KeepWithNext != FormatEffect.On || format.WidowControl != tableMark) break;
            var mark = format.NoLineNumber;
            if (mark != rowMark)
            {
                row++;
                rowMark = mark;
                inFirstRow = false;
            }
            else if (inFirstRow)
            {
                column++;
            }
            if (previous.StartPosition >= at) break;
            at = previous.StartPosition;
        }
        return block with { TableRow = row, TableColumn = column };
    }

    /// <summary>
    /// Puts the caret at the start of the nearest heading after (or before) the paragraph it
    /// is in, and scrolls it into view. False, with nothing moved, when there is none. The
    /// caret's own paragraph does not count, heading or not. Not an edit.
    /// </summary>
    public bool GoToHeading(bool forward)
    {
        var here = BlockAtCaret();
        int? found = null;
        if (forward)
        {
            int length = Doc.GetRange(0, 0).StoryLength;
            int at = here.End;
            for (int guard = 0; at < length && guard < 100_000; guard++)
            {
                var block = BlockAt(at);
                if (block.Heading > 0) { found = block.Start; break; }
                if (block.End <= at) break;
                at = block.End;
            }
        }
        else
        {
            int at = here.Start;
            for (int guard = 0; at > 0 && guard < 100_000; guard++)
            {
                var block = BlockAt(at - 1);
                if (block.Heading > 0) { found = block.Start; break; }
                if (block.Start >= at) break;
                at = block.Start;
            }
        }
        if (found is not { } start) return false;
        Doc.Selection.SetRange(start, start);
        Doc.Selection.ScrollIntoView(PointOptions.Start);
        return true;
    }

    /// <summary>The paragraphs the selection touches.</summary>
    public List<BlockInfo> SelectedBlocks()
    {
        var selection = Doc.Selection;
        int end = Math.Max(selection.EndPosition, selection.StartPosition);
        var blocks = new List<BlockInfo>();
        int at = selection.StartPosition;
        while (blocks.Count < 10_000)
        {
            var block = BlockAt(at);
            blocks.Add(block);
            // A selection that ends at the very start of a paragraph does not take that paragraph in.
            if (block.End >= end || block.End <= at) break;
            at = block.End;
        }
        return blocks;
    }

    /// <summary>
    /// Runs a change to several paragraphs as one undo step, keeping the selection. Every
    /// paragraph command comes through here, so this is where the caret's own format is made
    /// to follow what its paragraph has become (<see cref="SetCaretFormat"/>), inside the same
    /// undo step as the change.
    /// </summary>
    private void Edit(Action change)
    {
        var selection = Doc.Selection;
        int start = selection.StartPosition, end = selection.EndPosition;
        Doc.BeginUndoGroup();
        try
        {
            change();
            Doc.Selection.SetRange(start, end);
            SetCaretFormat();
        }
        finally { Doc.EndUndoGroup(); }
        Reshaped?.Invoke();
    }

    private ITextRange RangeOf(BlockInfo block) => Doc.GetRange(block.Start, block.End);

    /// <summary>Toggles a heading level on the selected paragraphs; returns true when it was turned on.</summary>
    public bool ToggleHeading(int level)
    {
        var blocks = SelectedBlocks().Where(b => !b.InTable).ToList();
        if (blocks.Count == 0) return false;
        bool turnOff = blocks.All(b => b.Heading == level);
        Edit(() => { foreach (var block in blocks) SetHeading(RangeOf(block), turnOff ? 0 : level); });
        return !turnOff;
    }

    /// <summary>Sets a heading level (0 for none) on the selected paragraphs, without toggling.</summary>
    public void SetHeadingLevel(int level)
    {
        var blocks = SelectedBlocks().Where(b => !b.InTable).ToList();
        Edit(() =>
        {
            foreach (var block in blocks)
                if (level > 0 || block.Heading > 0) SetHeading(RangeOf(block), level);
        });
    }

    /// <summary>
    /// Puts the selected paragraphs one level further into a quote, or, when they are all in one
    /// already, takes them one level out. Returns the first paragraph's depth afterwards and
    /// whether the command was the "out" kind.
    /// </summary>
    public (int Depth, bool TurnedOff) ToggleQuote()
    {
        var blocks = SelectedBlocks();
        if (blocks.Count == 0) return (0, false);
        bool turnOff = blocks.All(b => b.QuoteDepth > 0);
        Edit(() =>
        {
            foreach (var block in blocks)
                SetQuoteAndList(RangeOf(block), block.QuoteDepth + (turnOff ? -1 : 1), block.List, block.ListLevel);
        });
        return (blocks[0].QuoteDepth + (turnOff ? -1 : 1), turnOff);
    }

    public void SetQuoteDepth(int depth, bool onlyWhenShallower = false)
    {
        var blocks = SelectedBlocks();
        Edit(() =>
        {
            foreach (var block in blocks)
            {
                if (onlyWhenShallower && block.QuoteDepth >= depth) continue;
                SetQuoteAndList(RangeOf(block), depth, block.List, block.ListLevel);
            }
        });
    }

    /// <summary>Makes the selected paragraphs plain: no heading, no code block, out of every quote. Lists stay.</summary>
    public void SetNormal()
    {
        var blocks = SelectedBlocks().Where(b => !b.InTable).ToList();
        Edit(() =>
        {
            foreach (var block in blocks)
            {
                var range = RangeOf(block);
                if (block.Heading > 0) SetHeading(range, 0);
                if (block.Pre) LeaveCodeBlock(range);
                SetQuoteAndList(range, 0, block.List, block.ListLevel);
            }
        });
    }

    /// <summary>Turns a list of one kind on for the selected paragraphs, or off when the first is one already.</summary>
    public bool ToggleList(bool ordered)
    {
        var kind = ordered ? RichListKind.Numbered : RichListKind.Bullet;
        var blocks = SelectedBlocks().Where(b => !b.InTable).ToList();
        if (blocks.Count == 0) return false;
        bool turnOff = blocks[0].List == kind;
        Edit(() =>
        {
            foreach (var block in blocks)
                SetQuoteAndList(RangeOf(block), block.QuoteDepth, turnOff ? RichListKind.None : kind,
                    block.List == RichListKind.None ? 0 : block.ListLevel);
        });
        return !turnOff;
    }

    /// <summary>Moves the caret's list item one level in or out. False when the caret is not in a list.</summary>
    public bool IndentListItem(int step)
    {
        var blocks = SelectedBlocks();
        if (blocks.Count == 0 || blocks[0].List == RichListKind.None) return false;
        Edit(() =>
        {
            foreach (var block in blocks.Where(b => b.List != RichListKind.None))
                SetQuoteAndList(RangeOf(block), block.QuoteDepth, block.List, block.ListLevel + step);
        });
        return true;
    }

    /// <summary>Character formatting off across the selection, and its paragraphs made plain.</summary>
    public void ClearFormatting()
    {
        Doc.BeginUndoGroup();
        try
        {
            var selection = Doc.Selection;
            if (selection.StartPosition == selection.EndPosition)
            {
                // Nothing selected: what is typed next is plain. That is a wish for the caret,
                // like Ctrl+B's; SetNormal puts it on, with what the paragraph has become.
                _wish = new CaretWish(selection.StartPosition, Bold: false, Italic: false, Underline: false, Strike: false, NotCode: true);
            }
            else
            {
                var format = selection.CharacterFormat;
                format.Bold = FormatEffect.Off;
                format.Italic = FormatEffect.Off;
                format.Underline = UnderlineType.None;
                format.Strikethrough = FormatEffect.Off;
                format.Name = BaseFont;
                ClearCodeMark(selection.StartPosition, selection.EndPosition);
            }
            SetNormal();
        }
        finally { Doc.EndUndoGroup(); }
    }

    // ─────────────────────────────── Links ───────────────────────────────────

    public string SelectedText()
    {
        Doc.Selection.GetText(TextGetOptions.NoHidden, out var text);
        return text ?? string.Empty;
    }

    /// <summary>Puts a link in place of the selection; the caret ends after it.</summary>
    public void InsertLink(string displayText, string address)
    {
        Doc.BeginUndoGroup();
        try
        {
            var selection = Doc.Selection;
            int at = selection.StartPosition;
            var range = Doc.GetRange(at, selection.EndPosition);
            range.SetText(TextSetOptions.None, RichBody.Clean(displayText));
            range = Doc.GetRange(at, at + displayText.Length);
            SetLink(range, address);
            // The address is now in the text in front of the name; the range has grown to hold it.
            int end = Math.Max(range.EndPosition, at + displayText.Length);
            Doc.Selection.SetRange(end, end);
            // What is typed next is not part of the link: the caret takes the format of the
            // link's text and nothing of the link.
            _wish = null;
            SetCaretFormat();
        }
        finally { Doc.EndUndoGroup(); }
    }

    /// <summary>The address of the link the caret is in, or null.</summary>
    public string? LinkAtCaret()
    {
        int caret = Doc.Selection.StartPosition;
        var raw = Raw();
        foreach (int at in new[] { caret, caret - 1 })
        {
            if (at < 0 || at >= raw.Length) continue;
            var range = Doc.GetRange(at, at + 1);
            var type = range.CharacterFormat.LinkType;
            if (type is LinkType.FriendlyLinkName or LinkType.ClientLink)
                return range.Link?.Trim('"').Replace("%22", "\"", StringComparison.Ordinal);
            if (type is LinkType.AutoLink or LinkType.AutoLinkEmail)
            {
                range.Expand(TextRangeUnit.Link);
                range.GetText(TextGetOptions.NoHidden, out var text);
                return AutoLinkAddress(text ?? string.Empty, type);
            }
        }
        return null;
    }

    // ─────────────────────────── Formatting, described ───────────────────────

    /// <summary>"on", "off" or "mixed" for one character format across the selection.</summary>
    public (string Bold, string Italic, string Underline, string Strike, bool Code) CharacterState()
    {
        var format = Doc.Selection.CharacterFormat;
        static string Effect(FormatEffect e) => e switch { FormatEffect.On => "on", FormatEffect.Off => "off", _ => "mixed" };
        var underline = format.Underline switch
        {
            UnderlineType.None => "off",
            UnderlineType.Undefined => "mixed",
            _ => "on",
        };
        return (Effect(format.Bold), Effect(format.Italic), underline, Effect(format.Strikethrough), IsCodeMark(format.Kerning));
    }

    /// <summary>
    /// Everything about the formatting at the caret or across the selection, one fact for each
    /// entry: the kind of paragraph (with the place in a table), bold, italic, underline and
    /// strikethrough as on, off or mixed, code, the font's name and its size in points, a
    /// picture at the caret with its description, and a link with its address. For an app to
    /// show or speak when its user asks what the formatting is. The one list of these facts:
    /// QuickMail's message window and Editor Test both take theirs from here.
    /// </summary>
    /// <param name="full">
    /// False gives the facts QuickMail's message window has always given, word for word: no
    /// font and no size, and nothing about code for a selection that is only partly code.
    /// True adds the font, the size, and "Code mixed" for such a selection.
    /// </param>
    internal List<string> DescribeFormatting(bool full = true) => Formatting(full).Describe(full);

    /// <summary>
    /// The formatting at the caret or across the selection, as facts
    /// (<see cref="EditorFormatting"/>). The words are made from these.
    /// </summary>
    /// <param name="full">
    /// False leaves out what only the full list of words uses and costs something to find:
    /// the font, its size, and inline code looked for across a selection.
    /// </param>
    internal EditorFormatting Formatting(bool full = true)
    {
        static bool? State(string state) => state switch { "on" => true, "off" => false, _ => null };

        var block = BlockAtCaretWithTablePosition();
        var (bold, italic, underline, strike, code) = CharacterState();
        // A heading is bold as a whole; that is the heading, not Bold.
        if (block.Heading > 0) bold = "off";
        // In a code block the block is what makes the text code: no inline code is reported.
        bool codeAtCaret = code && !block.Pre;
        bool? codeFact = codeAtCaret;
        if (!code && !block.Pre && full)
            codeFact = CodeAcrossSelection() switch { "Code on" => true, "Code mixed" => null, _ => false };

        string? fontName = null;
        double? fontSize = null;
        if (full)
        {
            var format = Doc.Selection.CharacterFormat;
            string name = format.Name;
            float size = format.Size;
            // For a selection in more than one font the control gives the first one's name,
            // not an empty answer (seen in a test), so the stretches are compared here.
            if (!string.IsNullOrEmpty(name) && !FontsDifferAcrossSelection()) fontName = name;
            if (!float.IsNaN(size) && size > 0) fontSize = size;
        }
        return new EditorFormatting(LocationOf(block), State(bold), State(italic), State(underline), State(strike),
            codeFact, fontName, fontSize, ImageAtCaret()?.Info, LinkAtCaret())
        {
            CodeAtCaret = codeAtCaret,
        };
    }

    /// <summary>True when the selection's stretches of one format are not all in one font.</summary>
    private bool FontsDifferAcrossSelection()
    {
        var selection = Doc.Selection;
        if (selection.StartPosition == selection.EndPosition) return false;
        string? first = null;
        foreach (var run in FormatRuns(selection.StartPosition, selection.EndPosition))
        {
            string name = Doc.GetRange(run.Start, run.End).CharacterFormat.Name;
            first ??= name;
            if (!string.Equals(first, name, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    /// <summary>
    /// For a selection the control gives no one answer about the inline code mark for (its
    /// stretches differ, or a picture is in it, whose number is written where the mark is):
    /// "Code on" when all of its text carries the mark, "Code mixed" when some does, null
    /// when none does or nothing is selected. Pictures, a link's hidden address and the marks
    /// that end paragraphs are not text, and are not counted.
    /// </summary>
    private string? CodeAcrossSelection()
    {
        var selection = Doc.Selection;
        if (selection.StartPosition == selection.EndPosition) return null;
        string raw = Raw();
        bool some = false, all = true;
        foreach (var run in FormatRuns(selection.StartPosition, Math.Min(selection.EndPosition, raw.Length)))
        {
            if (run.LinkType == LinkType.FriendlyLinkAddress) continue;
            bool text = false;
            for (int i = run.Start; i < run.End && !text; i++)
                text = raw[i] is not (ObjectChar or '\r' or CellEnd or RowStart or RowEnd);
            if (!text) continue;
            if (run.Code) some = true;
            else all = false;
        }
        return !some ? null : all ? "Code on" : "Code mixed";
    }

    /// <summary>
    /// What a paragraph's kind is called: "Heading 2", "Bullet list item, level 2", "Table cell,
    /// row 1, column 2", "Code block", "Quote", "Normal text". The words QuickMail has always
    /// announced for them.
    /// </summary>
    internal static string LabelOf(BlockInfo block) =>
        EditorLocation.Words(block.Heading, block.Pre, ListKindOf(block), block.List == RichListKind.None ? 0 : block.ListLevel + 1,
            block.InTable, block.TableRow, block.TableColumn, block.QuoteDepth);

    /// <summary>
    /// A paragraph's kind as the facts an app is given (<see cref="EditorLocation"/>). The row
    /// and column of a table cell are there only when the block was read with them
    /// (<see cref="BlockAtCaretWithTablePosition"/>); without them a cell is not told from
    /// text outside a table.
    /// </summary>
    internal static EditorLocation LocationOf(BlockInfo block) => new(
        block.Heading, ListKindOf(block), block.List == RichListKind.None ? 0 : block.ListLevel + 1,
        block.QuoteDepth, block.Pre, block.InTable ? block.TableRow : 0, block.InTable ? block.TableColumn : 0);

    private static EditorListKind ListKindOf(BlockInfo block) => block.List switch
    {
        RichListKind.Bullet => EditorListKind.Bullet,
        RichListKind.Numbered => EditorListKind.Numbered,
        _ => EditorListKind.None,
    };

    // ─────────────────────────────── Enter ───────────────────────────────────

    /// <summary>What <see cref="HandleEnter"/> did, for the caller to announce.</summary>
    internal enum EnterResult { NotHandled, LeftQuote, HeadingBreak, CodeLine, LeftCode, CellLine, LeftList }

    /// <summary>
    /// Enter where RichEdit's own paragraph break is wrong. Call with nothing selected.
    /// <list type="bullet">
    /// <item>On an empty line in a quote, Enter takes the line one level out of the quote.</item>
    /// <item>At the end of a heading, the new line is normal text, as in Word; a heading split
    /// elsewhere leaves both halves headings. Left alone, RichEdit carries the heading on.</item>
    /// <item>In a code block, Enter starts a new line of the same block; on an empty last line it
    /// ends the block.</item>
    /// <item>In a table cell, Enter starts a new line in the cell.</item>
    /// </list>
    /// Whatever it does is one undo step, and the caret's own format is set for the line it
    /// ends on (<see cref="SetCaretFormat"/>): what is typed after a heading is body text, and
    /// what is typed after leaving a code block is not code.
    /// </summary>
    public EnterResult HandleEnter()
    {
        var selection = Doc.Selection;
        if (selection.EndPosition != selection.StartPosition) return EnterResult.NotHandled;
        int caret = selection.StartPosition;
        var block = BlockAt(caret);
        bool empty = block.End - block.Start <= 1;
        // Anything else is the control's own Enter, which carries the caret's format on.
        if (!block.InTable && !block.Pre && block.Heading == 0
            && !(empty && (block.List != RichListKind.None || block.QuoteDepth > 0)))
            return EnterResult.NotHandled;

        Doc.BeginUndoGroup();
        try
        {
            var result = BreakAt(caret, block, empty);
            SetCaretFormat();
            return result;
        }
        finally { Doc.EndUndoGroup(); }
    }

    /// <summary>The break itself, for <see cref="HandleEnter"/>: the text and the paragraphs' kinds, with the caret left where it ends up.</summary>
    private EnterResult BreakAt(int caret, BlockInfo block, bool empty)
    {
        if (block.InTable)
        {
            // A new paragraph here would be a new cell. A line break keeps the text in this one.
            Doc.GetRange(caret, caret).SetText(TextSetOptions.None, RichBody.LineBreak);
            Doc.Selection.SetRange(caret + 1, caret + 1);
            return EnterResult.CellLine;
        }
        bool atEnd = caret >= block.End - 1;

        if (block.Pre)
        {
            var raw = Raw();
            bool onEmptyLastLine = atEnd && caret > block.Start && raw[caret - 1] == '\v';
            if (onEmptyLastLine || empty)
            {
                // End the block: the empty line becomes a plain paragraph after it.
                if (onEmptyLastLine) Doc.GetRange(caret - 1, caret).SetText(TextSetOptions.None, "\r");
                var after = Doc.GetRange(caret, caret);
                after.Expand(TextRangeUnit.Paragraph);
                LeaveCodeBlock(after);
                Doc.Selection.SetRange(caret, caret);
                return EnterResult.LeftCode;
            }
            Doc.GetRange(caret, caret).SetText(TextSetOptions.None, "\v");
            Doc.Selection.SetRange(caret + 1, caret + 1);
            return EnterResult.CodeLine;
        }

        if (empty && block.List != RichListKind.None)
        {
            // Enter on an empty list item ends the list there. The control's own Enter does that
            // and adds a paragraph as well, which left a blank line after every list.
            if (block.ListLevel > 0)
                SetQuoteAndList(RangeOf(block), block.QuoteDepth, block.List, block.ListLevel - 1);
            else
                SetQuoteAndList(RangeOf(block), block.QuoteDepth, RichListKind.None, 0);
            return EnterResult.LeftList;
        }

        if (empty && block.QuoteDepth > 0)
        {
            SetQuoteAndList(RangeOf(block), block.QuoteDepth - 1, block.List, block.ListLevel);
            return EnterResult.LeftQuote;
        }

        // A heading. At its end the new line is normal text: its mark is made body size and
        // not bold here, and the caret takes its format from that.
        bool atStart = !atEnd && caret == block.Start;
        Doc.GetRange(caret, caret).SetText(TextSetOptions.None, "\r");
        var before = Doc.GetRange(block.Start, block.Start);
        before.Expand(TextRangeUnit.Paragraph);
        var next = Doc.GetRange(caret + 1, caret + 1);
        next.Expand(TextRangeUnit.Paragraph);
        SetHeading(next, atEnd ? 0 : block.Heading);
        SetHeading(before, atStart ? 0 : block.Heading);
        Doc.Selection.SetRange(caret + 1, caret + 1);
        return EnterResult.HeadingBreak;
    }

    // ─────────────────────── A code block joined to its neighbor ─────────────

    /// <summary>
    /// Backspace or Delete where it joins a code block to the paragraph beside it: Backspace
    /// at the start of a paragraph, Delete at the end of one, or either with a selection that
    /// runs from one paragraph into another, when the first or the last of them is a code
    /// block. The deletion is the control's own. What the joined paragraph is, is whatever the
    /// control makes it: it keeps one paragraph's format for the whole, the upper one's for
    /// Backspace and Delete with nothing selected, and the one the selection ends in for a
    /// deleted selection (seen in tests). Then the one rule for code is applied to it, as one
    /// undo step with the deletion:
    /// <list type="bullet">
    /// <item>It is a code block: all of its text is in the code font and none of it carries
    /// the inline code mark. The block is what makes its text code.</item>
    /// <item>It is not: the text that came out of a block is plain text, in the base font
    /// with no mark, at a heading's size and weight if it joined a heading. It was code
    /// because of the block it was in, and nobody marked those words as inline code. Other
    /// editors do the same: a code block's line joined to a paragraph becomes that
    /// paragraph's text. Inline code that was already in the other paragraph keeps its mark.</item>
    /// </list>
    /// Left to the control, the text kept the font it had and nothing else: text from a block
    /// looked like code in a normal paragraph and was sent as plain words, and normal text
    /// joined into a block was in the base font.
    /// </summary>
    /// <returns>False when the key is not such a join; it is then left to the control.</returns>
    public bool JoinAtCodeBlock(bool backspace)
    {
        var selection = Doc.Selection;
        int from = selection.StartPosition, to = selection.EndPosition;
        BlockInfo upper, lower;
        if (from == to)
        {
            var here = BlockAt(from);
            if (backspace)
            {
                if (from != here.Start || from == 0) return false;
                lower = here;
                upper = BlockAt(from - 1);
                // At the start of a list item or a quoted paragraph Backspace is the
                // control's: it deals with the list or the indent first.
                if (lower.List != RichListKind.None || lower.QuoteDepth > 0) return false;
            }
            else
            {
                int last = Doc.GetRange(0, 0).StoryLength - 1;
                if (from != here.End - 1 || here.End > last) return false;
                upper = here;
                lower = BlockAt(here.End);
            }
            // Nothing but the mark that ends the upper paragraph lies between the two.
            if (upper.End != lower.Start) return false;
            from = upper.End - 1;
            to = upper.End;
        }
        else
        {
            upper = BlockAt(from);
            lower = BlockAt(to);
            if (upper.Start == lower.Start) return false;
            if (SelectedBlocks().Any(block => block.InTable)) return false;
        }
        if (upper.InTable || lower.InTable || (!upper.Pre && !lower.Pre)) return false;

        // What stays of each paragraph: the upper one's text before the deletion, and the
        // lower one's after it, with the mark that ends it.
        int upperKept = from - upper.Start, lowerKept = lower.End - to;
        int lengthBefore = Raw().Length;
        Doc.BeginUndoGroup();
        try
        {
            if (selection.StartPosition != selection.EndPosition) selection.SetText(TextSetOptions.None, string.Empty);
            else selection.Delete(TextRangeUnit.Character, backspace ? -1 : 1);
            // The control did something else with the key (it did not take the text out):
            // that is its answer, and the key is done.
            if (Raw().Length != lengthBefore - (to - from)) return true;

            var joined = BlockAt(from);
            if (joined.Pre)
            {
                Doc.GetRange(joined.Start, joined.End).CharacterFormat.Name = CodeFontName;
                ClearCodeMark(joined.Start, joined.End);
            }
            else
            {
                if (upper.Pre) OutOfBlock(upper.Start, upper.Start + upperKept, joined);
                if (lower.Pre) OutOfBlock(from, from + lowerKept, joined);
            }
            Doc.Selection.SetRange(from, from);
            SetCaretFormat();
        }
        finally { Doc.EndUndoGroup(); }
        return true;
    }

    /// <summary>Text that was in a code block and is now part of a paragraph that is not one: it is that paragraph's plain text.</summary>
    private void OutOfBlock(int from, int to, BlockInfo now)
    {
        if (to <= from) return;
        var format = Doc.GetRange(from, to).CharacterFormat;
        format.Name = BaseFont;
        if (now.Heading > 0)
        {
            format.Size = HeadingSize(now.Heading);
            format.Bold = FormatEffect.On;
        }
        ClearCodeMark(from, to);
    }

    // ─────────────────────────────── Text for spelling ───────────────────────

    /// <summary>
    /// The document's text with everything that is not the user's words blanked out, character
    /// for character, so positions still line up: a link's address (it sits in the text, out of
    /// sight), table marks, and picture characters.
    /// </summary>
    public string MaskedText()
    {
        var raw = Raw();
        if (raw.Length == 0) return raw;
        char[]? masked = null;
        void Blank(int at)
        {
            masked ??= raw.ToCharArray();
            masked[at] = ' ';
        }

        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            if (c is RowStart or RowEnd or ObjectChar) Blank(i);
            else if (c == CellEnd) { masked ??= raw.ToCharArray(); masked[i] = '\r'; }
        }

        // A link's address is 'HYPERLINK "..."' in the text, found by its character format.
        int search = 0;
        while (search < raw.Length)
        {
            int at = raw.IndexOf("HYPERLINK \"", search, StringComparison.Ordinal);
            if (at < 0) break;
            if (Doc.GetRange(at, at + 1).CharacterFormat.LinkType == LinkType.FriendlyLinkAddress)
            {
                int close = raw.IndexOf('"', at + 11);
                int end = close < 0 ? raw.Length : close + 1;
                for (int i = at; i < end; i++) Blank(i);
                search = end;
            }
            else
            {
                search = at + 11;
            }
        }
        return masked is null ? raw : new string(masked);
    }
}

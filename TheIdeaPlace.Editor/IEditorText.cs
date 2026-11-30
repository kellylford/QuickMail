using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Documents;

namespace TheIdeaPlace.Editor;

/// <summary>
/// The editor's text as an app works on it directly: the text, the selection, focus, and where
/// the misspellings are. An app uses it for things the editor has no command for, such as
/// putting a template in at the caret or stepping through misspellings in its own dialog. Get it
/// from <see cref="EditorControl.TextEditing"/>.
///
/// <para>It is shaped after <see cref="TextBox"/>, so an app that also has an ordinary text box
/// to fall back on can put the same interface over that and keep one set of code.</para>
///
/// <para>Every index is a character index into <see cref="Text"/>, whose line breaks are
/// "\r\n".</para>
/// </summary>
public interface IEditorText
{
    string Text { get; }
    int CaretIndex { get; set; }
    int SelectionStart { get; set; }
    int SelectionLength { get; set; }

    /// <summary>
    /// Setting this replaces the selection as one undo step and leaves the new text selected, as
    /// <see cref="TextBox.SelectedText"/> does.
    /// </summary>
    string SelectedText { get; set; }

    /// <summary>Selects <paramref name="length"/> characters from <paramref name="start"/>; a length of 0 puts the caret there.</summary>
#pragma warning disable CA1716 // the name is TextBox.Select's on purpose: one interface fits this editor and an ordinary text box
    void Select(int start, int length);
#pragma warning restore CA1716

    /// <summary>Puts the keyboard in the editor. True when it is there, or will be as soon as the editor can take it.</summary>
    bool Focus();
    bool IsKeyboardFocusWithin { get; }

    /// <summary>Scrolls the line holding <paramref name="index"/> into view.</summary>
    void ScrollTo(int index);

    /// <summary>
    /// The start of the nearest misspelling from <paramref name="charIndex"/>, or -1. Forward, the
    /// misspelling <paramref name="charIndex"/> is in counts; backward, the nearest one starting at
    /// or before it. As <see cref="TextBoxBase"/>'s method of the same name.
    /// </summary>
    int GetNextSpellingErrorCharacterIndex(int charIndex, LogicalDirection direction);

    /// <summary>The start of the misspelling <paramref name="charIndex"/> is in, or -1.</summary>
    int GetSpellingErrorStart(int charIndex);

    /// <summary>The length of the misspelling <paramref name="charIndex"/> is in, or 0.</summary>
    int GetSpellingErrorLength(int charIndex);

    /// <summary>
    /// Suggestions for the misspelling <paramref name="charIndex"/> is in (possibly none), or null
    /// when it is not in one.
    /// </summary>
    IReadOnlyList<string>? GetSpellingSuggestions(int charIndex);
}

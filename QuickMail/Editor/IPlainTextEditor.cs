using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Documents;

namespace TheIdeaPlace.Editor;

/// <summary>
/// What the compose window needs from a plain-text editor: the text, the selection, focus, and
/// where the misspellings are. It is shaped after <see cref="TextBox"/> so the window's code reads
/// the same whichever editor is behind it: the WPF <see cref="EditorTextBox"/>
/// (<see cref="WpfTextEditor"/>) or the hosted WinUI editor (<see cref="WinUiEditorHost"/>, the
/// #1099 experiment).
///
/// <para>Every index is a character index into <see cref="Text"/>, whose line breaks are
/// "\r\n".</para>
/// </summary>
internal interface IPlainTextEditor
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

    void Select(int start, int length);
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

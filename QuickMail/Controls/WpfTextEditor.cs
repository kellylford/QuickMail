using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Documents;
using TheIdeaPlace.Editor;

namespace QuickMail.Controls;

/// <summary>A WPF <see cref="TextBox"/> as an <see cref="IPlainTextEditor"/>.</summary>
internal sealed class WpfTextEditor : IPlainTextEditor
{
    private readonly TextBox _box;

    public WpfTextEditor(TextBox box) => _box = box;

    public string Text => _box.Text;
    public int CaretIndex { get => _box.CaretIndex; set => _box.CaretIndex = value; }
    public int SelectionStart { get => _box.SelectionStart; set => _box.SelectionStart = value; }
    public int SelectionLength { get => _box.SelectionLength; set => _box.SelectionLength = value; }
    public string SelectedText { get => _box.SelectedText; set => _box.SelectedText = value; }
    public void Select(int start, int length) => _box.Select(start, length);
    public bool Focus() => _box.Focus();
    public bool IsKeyboardFocusWithin => _box.IsKeyboardFocusWithin;

    public void ScrollTo(int index)
    {
        try
        {
            _box.ScrollToLine(_box.GetLineIndexFromCharacterIndex(index));
        }
        catch (System.ArgumentOutOfRangeException)
        {
            // Layout not measured yet (headless tests): the selection alone is enough.
        }
    }

    public int GetNextSpellingErrorCharacterIndex(int charIndex, LogicalDirection direction) =>
        _box.GetNextSpellingErrorCharacterIndex(charIndex, direction);

    public int GetSpellingErrorStart(int charIndex) => _box.GetSpellingErrorStart(charIndex);
    public int GetSpellingErrorLength(int charIndex) => _box.GetSpellingErrorLength(charIndex);

    public IReadOnlyList<string>? GetSpellingSuggestions(int charIndex) =>
        _box.GetSpellingError(charIndex)?.Suggestions.ToList();
}

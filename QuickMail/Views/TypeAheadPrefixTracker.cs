using System;
using System.Collections.Generic;
using System.Linq;

namespace QuickMail.Views;

/// <summary>
/// The prefix accumulator behind QuickMail's hand-rolled type-ahead (folder tree, message
/// list, conversation/sender/recipient trees, and the folder picker's tree view). Keystrokes
/// within <see cref="_resetDelay"/> of each other extend the prefix; a longer gap, or a move
/// to a different list (<c>scope</c>), starts a new one. Shipped in v0.5.5; extracted from
/// MainWindow so it can be tested without a window or synthesized input (issue #415).
///
/// <para>Deliberately free of WPF dependencies: callers check <c>Keyboard.Modifiers</c>
/// themselves before feeding text in, and time comes from <see cref="TimeProvider"/> so tests
/// control the clock.</para>
///
/// <para>Two entry paths exist per keystroke in MainWindow: a <c>PreviewKeyDown</c> route
/// (letters/digits via <c>TreeViewFocusHelper.TryGetTypeAheadKeyText</c>, so type-ahead can
/// preempt single-key command shortcuts) and the ordinary <c>PreviewTextInput</c> route. A
/// matched KeyDown marks the event handled, which suppresses the TextInput for that keystroke.
/// To keep an unmatched KeyDown from double-appending when its TextInput arrives, the KeyDown
/// route must use <see cref="TryPeek"/> and only <see cref="Commit"/> on a match.</para>
/// </summary>
public sealed class TypeAheadPrefixTracker
{
    private static readonly TimeSpan DefaultResetDelay = TimeSpan.FromSeconds(1);

    private readonly TimeProvider _clock;
    private readonly TimeSpan _resetDelay;

    private string _buffer = string.Empty;
    private object? _scope;
    private DateTimeOffset _lastInputUtc = DateTimeOffset.MinValue;
    // The same letter is being pressed to step from match to match, rather than to spell a name.
    private bool _stepping;

    public TypeAheadPrefixTracker(TimeProvider? clock = null, TimeSpan? resetDelay = null)
    {
        _clock = clock ?? TimeProvider.System;
        _resetDelay = resetDelay ?? DefaultResetDelay;
    }

    /// <summary>
    /// Computes the prefix this keystroke would produce without recording it. Returns false
    /// (and leaves all state untouched) for null/whitespace text or text containing control
    /// characters — a rejected keystroke neither extends the prefix nor refreshes the window.
    /// </summary>
    public bool TryPeek(string? text, object scope, out string prefix)
        => TryCompute(text, scope, _clock.GetUtcNow(), out prefix);

    /// <summary>
    /// Computes the prefix and commits it: the buffer, scope, and last-input time all update,
    /// so the next keystroke within the window extends this prefix.
    /// </summary>
    public bool TryAppend(string? text, object scope, out string prefix)
    {
        var now = _clock.GetUtcNow();
        if (!TryCompute(text, scope, now, out prefix))
            return false;

        Record(prefix, scope, now);
        return true;
    }

    /// <summary>
    /// Type-ahead for a list of names that can be typed whole (#1429): the folder tree and the folder
    /// pickers. Differs from <see cref="TryAppend"/> in two ways, both as a native Windows list does it.
    /// <list type="bullet">
    /// <item>A space inside the window is part of the name ("Old Mail"); it never starts one. The other
    /// lists leave it out, because in a list of check boxes Space acts on the item.</item>
    /// <item>The same letter again is first taken as spelling, so "LLC" and "Aaron" can be typed. Only
    /// when no name starts that way does it step to the next name with that letter, and it goes on
    /// stepping while the letter repeats, so every such name is still reached.</item>
    /// </list>
    /// </summary>
    /// <param name="select">Selects the match for a prefix, or returns false when there is none.</param>
    /// <param name="recordUnmatched">Whether text that matches nothing still extends the prefix. False
    /// where the same keystroke comes again by another route (see the class remarks).</param>
    /// <returns>True when a match was selected.</returns>
    public bool TrySelect(string? text, object scope, Func<string, bool> select, bool recordUnmatched = true)
    {
        var now = _clock.GetUtcNow();
        var typing = IsTyping(scope);
        var isSpace = typing && text == " ";
        var typed = isSpace ? " " : text?.Trim();
        if (string.IsNullOrEmpty(typed) || typed.Any(char.IsControl)) return false;

        var prefix = typing ? _buffer + typed : typed;
        var repeats = typing && !isSpace && IsRepeatOfBuffer(typed);
        if (!(repeats && _stepping) && select(prefix))
        {
            Record(prefix, scope, now);
            return true;
        }

        var matched = repeats && select(typed);
        if (matched || recordUnmatched)
        {
            Record(repeats ? typed : prefix, scope, now);
            _stepping = repeats;
        }
        return matched;
    }

    /// <summary>Whether a name is being typed in this list: the next character would extend it.</summary>
    public bool IsTyping(object scope) => _buffer.Length > 0 && !StartsOver(scope, _clock.GetUtcNow());

    /// <summary>
    /// Backspace: takes the last character off the name being typed, leaving the selection where it is,
    /// as a native list does. False when nothing is being typed.
    /// </summary>
    public bool TryBackspace(object scope)
    {
        if (!IsTyping(scope)) return false;
        Record(_buffer[..^1], scope, _clock.GetUtcNow());
        return true;
    }

    private void Record(string prefix, object scope, DateTimeOffset now)
    {
        _buffer = prefix;
        _scope = scope;
        _lastInputUtc = now;
        _stepping = false;
    }

    // Strict '>' so input at exactly the reset delay still accumulates.
    private bool StartsOver(object scope, DateTimeOffset now) =>
        !ReferenceEquals(_scope, scope) || now - _lastInputUtc > _resetDelay;

    /// <summary>
    /// Records a prefix obtained from <see cref="TryPeek"/>. The KeyDown route peeks, matches,
    /// and then commits exactly the prefix it matched — recomputing via <see cref="TryAppend"/>
    /// could land on the other side of the reset boundary and record a different prefix than
    /// the one the selection just moved on.
    /// </summary>
    public void Commit(string prefix, object scope) => Record(prefix, scope, _clock.GetUtcNow());

    private bool TryCompute(string? text, object scope, DateTimeOffset now, out string prefix)
    {
        prefix = string.Empty;

        if (string.IsNullOrWhiteSpace(text))
            return false;

        var trimmed = text.Trim();
        if (trimmed.Any(char.IsControl))
            return false;

        if (StartsOver(scope, now))
            prefix = trimmed;
        else if (IsRepeatOfBuffer(trimmed))
            // The same single letter again keeps the one-character prefix instead of building
            // "ss": the matcher searches from after the current selection, so each press cycles
            // to the next match — the behavior WPF's TextSearch special-cases the same way.
            prefix = _buffer;
        else
            prefix = _buffer + trimmed;
        return true;
    }

    private bool IsRepeatOfBuffer(string trimmed) =>
        trimmed.Length == 1 && _buffer.Length > 0 &&
        _buffer.All(c => char.ToUpperInvariant(c) == char.ToUpperInvariant(trimmed[0]));
}

/// <summary>
/// The matching half of hand-rolled type-ahead: find the next item whose text starts with the
/// prefix, searching forward and wrapping around. A one-letter prefix (a new search, or the same
/// letter again) starts after the current selection, so each press moves on. A longer prefix
/// (letters typed in a run) starts at the current selection, so it stays put while it still
/// matches, as a standard Windows list or tree does. Starting after it made "Receipts" hop between
/// two accounts' Receipts on every letter and end on whichever the last letter reached (#1233
/// acceptance). Searching the full count means a repeated single letter eventually revisits the
/// current item when it is the only match.
/// </summary>
public static class TypeAheadMatcher
{
    /// <param name="startIndex">Index of the current selection, or -1 for none.</param>
    /// <returns>The index of the next match, or -1 if nothing matches.</returns>
    public static int FindNext<T>(IReadOnlyList<T> items, Func<T, string?> textOf, int startIndex, string prefix)
    {
        if (string.IsNullOrEmpty(prefix))
            return -1;

        var first = prefix.Length > 1 && startIndex >= 0 ? 0 : 1;
        for (int i = first; i < first + items.Count; i++)
        {
            var idx = (startIndex + i) % items.Count;
            if ((textOf(items[idx]) ?? string.Empty).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return idx;
        }

        return -1;
    }

    /// <summary>
    /// <see cref="FindNext"/> for names typed whole (#1429). An item whose name is exactly what was
    /// typed comes before one that only starts with it, so "Archive" lands on Archive and not on
    /// "Archive 2024", wherever the selection started. A single letter only steps, as in FindNext.
    /// </summary>
    /// <param name="textsOf">The names an item goes by, in the order they are tried: every item is
    /// tried by the first name before any by the second.</param>
    public static int FindNextName<T>(
        IReadOnlyList<T> items, int startIndex, string prefix, params Func<T, string?>[] textsOf)
    {
        if (prefix.Length > 1)
        {
            var from = Math.Max(startIndex, 0);
            foreach (var textOf in textsOf)
                for (int i = 0; i < items.Count; i++)
                {
                    var idx = (from + i) % items.Count;
                    if (string.Equals(textOf(items[idx]), prefix, StringComparison.OrdinalIgnoreCase)) return idx;
                }
        }

        foreach (var textOf in textsOf)
        {
            var idx = FindNext(items, textOf, startIndex, prefix);
            if (idx >= 0) return idx;
        }
        return -1;
    }
}

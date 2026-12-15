using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using WinUiAutomation = Microsoft.UI.Xaml.Automation.AutomationProperties;

namespace TheIdeaPlace.Editor;

/// <summary>
/// The message body's editor (#1099): WinUI 3's <c>RichEditBox</c> in a XAML island, hosted in
/// the WPF compose window. One instance edits Plain Text and Markdown; another, made with
/// <c>rich: true</c>, edits HTML through <see cref="Rich"/>.
///
/// <para><b>Keys.</b> Every key typed here is taken in the thread's message filter
/// (<see cref="TakeKey"/>, <see cref="DeliverKey"/>), by where Windows' keyboard focus is. WPF's
/// own key events are never raised for them; Alt combinations are the exception, and still go
/// through WPF for access keys and menus. The owner's commands come first
/// (<see cref="KeyRouter"/>), then Tab and the editing combinations, which are carried out here
/// (<see cref="TryEditingChord"/>), and anything else goes to the control as it stands.</para>
///
/// <para><b>Focus.</b> One rule decides when focus may be put into the editor
/// (<see cref="MayTakeFocus"/>) and one path does it (<see cref="Settle"/>). Windows does not give
/// an island its focus back when the window is activated again, so this is not optional.</para>
///
/// <para><b>Text.</b> <see cref="Text"/> and the selection members speak in the offsets the rest
/// of QuickMail uses (line ends as one character each); see <see cref="RichEditOffsets"/>.</para>
/// </summary>
internal sealed class WinUiEditorHost : HwndHost, IEditorText
{
    private readonly RichEditBox _editor;
    private readonly PlainTextSpelling? _spelling;
    private IntPtr _container;
    private DesktopWindowXamlSource? _source;

    // The document's text as QuickMail sees it. Dropped on every change and read again on demand,
    // because WinUI raises TextChanged after the fact and callers read Text straight after an edit.
    private string? _text;

    /// <param name="spelling">Where the misspellings are; null leaves every spelling query empty.</param>
    /// <param name="rich">True for the HTML body: formatted text, driven through <see cref="Rich"/>.</param>
    /// <param name="resolveImage">Rich only: the picture for a <c>src</c>, or null for a placeholder.</param>
    public WinUiEditorHost(string accessibleName, PlainTextSpelling? spelling = null, bool rich = false,
        Func<string, System.Windows.Media.Imaging.BitmapSource?>? resolveImage = null)
    {
        WinUiRuntime.EnsureStarted();
        _spelling = spelling;
        _editor = new RichEditBox
        {
            AcceptsReturn = true,
            TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap,
            // Plain text: no Ctrl+B / Ctrl+I / Ctrl+U of the control's own, and nothing but text
            // on the clipboard when copying.
            DisabledFormattingAccelerators = DisabledFormattingAccelerators.All,
            ClipboardCopyFormat = RichEditClipboardFormat.PlainText,
            IsSpellCheckEnabled = false,
            AllowDrop = true,
        };
        WinUiAutomation.SetName(_editor, accessibleName);
        // The two body editors have one name. The id tells them apart for tests and tools; a
        // screen reader does not speak it.
        WinUiAutomation.SetAutomationId(_editor, rich ? "HtmlMessageBody" : "PlainMessageBody");
        // The control's own menus offer Bold, Italic and Underline, which a plain-text body has
        // no use for and would lose on send. The pop-up over a selection goes; the context menu
        // (Shift+F10, the Applications key) keeps the clipboard commands only.
        _editor.SelectionFlyout = null;
        _editor.ContextFlyout = BuildContextMenu();
        _editor.TextChanging += (_, _) => _text = null;
        // Every handler QuickMail gives the control runs through Guarded: these are called from
        // WinUI's native code, where an exception that escapes ends the process at once
        // (0xc0000409), with nothing in the log and the message lost.
        _editor.TextChanged += (_, _) =>
        {
            _text = null;
            Guarded("text changed", () => TextChanged?.Invoke(this, EventArgs.Empty));
        };
        _editor.SelectionChanged += (_, _) => Guarded("selection changed", () =>
        {
            // What Ctrl+B switched on for the next typing is dropped once the caret is moved away.
            if (Rich is { } rich)
            {
                rich.ForgetTypingFormatIfMoved();
                // Off, the kind of paragraph is neither worked out (in a table that walks the
                // table) nor remembered.
                if (ReportsLocation) ReportCaretMove(rich);
            }
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        });
        _editor.Loaded += (_, _) => Guarded("loaded", () =>
        {
            // The control resets fonts and sizes when it first loads, which is after a document
            // loaded as the window opened. They are put back, in place.
            Rich?.MendFonts();
            EditorLoaded?.Invoke(this, EventArgs.Empty);
        });
        // A keyboard this editor is owed is paid when it becomes visible, once layout has
        // arranged it (WPF refuses focus to an element it has not arranged). The other moments
        // are its window being made (see BuildWindowCore) and, when the app's window was not
        // the active one at either of those, that window being activated (see PayFocusDebt).
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true && FocusOwed)
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, PayFocusDebt);
        };
        // WPF's own record follows the editor, without WPF moving Windows' focus to do it: Alt
        // keys, which still go through WPF, and focus restored after a dialog start from here.
        _editor.GotFocus += (_, _) =>
        {
            // Only when WPF has no focused element at all. If it believes another control is
            // focused, setting the logical focus here would make it move keyboard focus to this
            // element, which puts Windows' focus on the outer window in the middle of whatever
            // brought focus to the editor.
            if (!IsVisible || Keyboard.FocusedElement != null) return;
            try
            {
                var scope = FocusManager.GetFocusScope(this);
                if (scope != null && !ReferenceEquals(FocusManager.GetFocusedElement(scope), this))
                    FocusManager.SetFocusedElement(scope, this);
            }
            catch (InvalidOperationException ex)
            {
                EditorLog.Debug($"New editor: recording focus with WPF: {ex.Message}");
            }
        };
        // While an input method is composing text, every key is its: QuickMail takes none.
        _editor.TextCompositionStarted += (_, _) => _composing = true;
        _editor.TextCompositionEnded += (_, _) => _composing = false;
        _editor.Paste += (sender, e) => Guarded("paste", () => OnPaste(sender, e));
        _editor.DragOver += (sender, e) => Guarded("drag over", () => OnDragOver(sender, e));
        _editor.Drop += OnDrop;
        if (rich)
        {
            Rich = new RichEditDocument(_editor, resolveImage ?? (_ => null));
            // The document was changed by code (loaded, emptied, a paragraph made another kind):
            // the caret's paragraph is known from now, and is not reported as if the caret had
            // moved into it. This is the only place that happens; nothing that changes the
            // document has to remember it.
            // Kept current even while reporting is off: an app turns reporting off around its own
            // loading of the document, and the caret's first report after that arrives later.
            Rich.Reshaped += () => Guarded("document changed", () => RememberCaret(Rich));
            _editor.CopyingToClipboard += (_, e) => Guarded("copy", () => { if (CopyRequested?.Invoke(false) == true) e.Handled = true; });
            _editor.CuttingToClipboard += (_, e) => Guarded("cut", () => { if (CopyRequested?.Invoke(true) == true) e.Handled = true; });
        }
        Focusable = true;
    }

    /// <summary>The formatted body, when this editor was made for HTML messages; otherwise null.</summary>
    public RichEditDocument? Rich { get; }

    /// <summary>Runs one of QuickMail's handlers for a WinUI event; whatever it throws is logged, and said, not passed back to WinUI.</summary>
    private void Guarded(string what, Action handler)
    {
#pragma warning disable CA1031 // an exception returned to WinUI's native caller ends the process
        try { handler(); }
        catch (Exception ex)
#pragma warning restore CA1031
        {
            EditorLog.Write($"New editor: handling '{what}' raised an error", ex);
            KeyFailed?.Invoke(ex);
        }
    }

    // ── Keys ─────────────────────────────────────────────────────────────────
    //
    // Keys are routed by where Windows' keyboard focus is, never by which element WPF believes
    // is focused. WPF's record is sometimes empty, or still on another control, while the island
    // has focus; its key routing then sent keys to the wrong handlers, let its keyboard
    // navigation take Ctrl+arrow as "move focus", and offered typed letters to access keys.
    // So every key message (not the Alt ones) that arrives while focus is inside a host's island
    // is taken out of WPF's hands in the thread's message filter: the owner is asked first
    // (commands), and otherwise the message is dispatched to the island as it stands.

    private static readonly List<WinUiEditorHost> s_hosts = new();

    /// <summary>
    /// Asked for each key pressed in this editor (not Alt combinations, which stay on WPF's
    /// path for access keys and menus). Return true to take the key: it then never reaches the
    /// editor. Runs before the editor sees the key.
    /// </summary>
    public Func<Key, ModifierKeys, bool>? KeyRouter { get; set; }

    /// <summary>A key was pressed in this editor while Alt was down (Ctrl+Alt, or AltGr).</summary>
    public Action? AltCombinationUsed { get; set; }

    /// <summary>A command run from a key in this editor threw. The error has been logged.</summary>
    public Action<Exception>? KeyFailed { get; set; }

    // An input method is composing text in the editor.
    private bool _composing;

    /// <summary>
    /// A key arrived while Windows' focus was in this editor although it is hidden. The key is
    /// dropped; the owner puts focus where it belongs.
    /// </summary>
    public Action? FocusStrayed { get; set; }

    /// <summary>The hosted editor Windows' keyboard focus is inside, for a key message; else null.</summary>
    private static WinUiEditorHost? HostForKey(ref MSG msg, out IntPtr focus, out int vk)
    {
        focus = IntPtr.Zero;
        vk = 0;
        if (msg.message is not (WM_KEYDOWN or WM_KEYUP or WM_CHAR or WM_DEADCHAR)) return null;
        if (s_hosts.Count == 0) return null;
        focus = GetFocus();
        if (focus == IntPtr.Zero) return null;
        vk = msg.message is WM_KEYDOWN or WM_KEYUP ? (int)(msg.wParam.ToInt64() & 0xFFFF) : 0;
        // The Alt key itself stays with WPF, which watches its release for the menu bar.
        if (vk == VK_MENU) return null;
        foreach (var candidate in s_hosts)
        {
            if (candidate._container != IntPtr.Zero && (focus == candidate._container || IsChild(candidate._container, focus)))
                return candidate;
        }

        // Focus is in no editor. If one has been asked to take it and has not yet (a format
        // switch in progress, a dialog just closed), and nothing else has been given the
        // keyboard since, this key is for that editor: it gets focus now, and the key.
        if (s_wanted is { IsVisible: true, _source: not null } wanted && wanted.MayTakeFocus())
        {
            wanted.TakeFocusNow();
            if (wanted.IslandHasFocus)
            {
                EditorLog.Debug("New editor: a key arrived before focus reached the editor; focus and the key went to it.");
                focus = GetFocus();
                msg.hwnd = focus;
                return wanted;
            }
        }
        return null;
    }

    /// <summary>
    /// First stop for every message, from the thread's message filter, before WinUI sees it.
    /// True when the message was a key for a hosted editor and QuickMail has dealt with it
    /// itself: a key in a hidden editor (dropped), a command, Tab, or an editing combination
    /// (see <see cref="TryEditingChord"/>).
    /// </summary>
    internal static bool TakeKey(ref MSG msg)
    {
        var host = HostForKey(ref msg, out var focus, out int vk);
        if (host == null) return false;

        if (!host.IsVisible)
        {
            // Focus is in an editor the user cannot see (the other format's). Nothing typed may
            // go into it. The key goes to the editor that is showing in the same window, with
            // focus, at once: dropping it lost the first letters of whatever was being typed.
            var showing = s_hosts.FirstOrDefault(h => !ReferenceEquals(h, host) && h.IsVisible && h._source != null
                                                      && ReferenceEquals(Window.GetWindow(h), Window.GetWindow(host)));
            if (showing != null)
            {
                showing.TakeFocusNow();
                if (showing.IslandHasFocus)
                {
                    EditorLog.Debug("New editor: a key arrived in the hidden editor; focus and the key went to the one showing.");
                    s_wanted = showing;
                    msg.hwnd = GetFocus();
                    focus = msg.hwnd;
                    host = showing;
                }
            }
            if (!host.IsVisible)
            {
                if (msg.message == WM_KEYDOWN)
                {
                    EditorLog.Debug("New editor: a key arrived in a hidden editor; dropped, and focus is being put right.");
                    host.FocusStrayed?.Invoke();
                }
                return true;
            }
        }

        // Windows' focus can be on a window inside the host while the island itself, the only
        // window whose keys reach the editor, does not have it: Windows does not give an island
        // its focus back when the window is activated again (after a dialog, after Alt+Tab), and
        // whatever restores focus then may land on the wrong window. Keys sent there go nowhere,
        // though everything reports the editor as focused. Mend it before this key is delivered.
        if (!host.IslandHasFocus)
        {
            host.TakeFocusNow();
            var now = GetFocus();
            bool mended = host.IslandHasFocus;
            EditorLog.Debug($"New editor: focus was on window {DescribeWindow(focus)}, not on the editor's island; " +
                                      $"moved to {DescribeWindow(now)} (island has focus now: {mended}).");
            // Only to the island: a key sent to any other window in the host goes nowhere.
            if (mended && now != IntPtr.Zero) msg.hwnd = now;
        }

        if (msg.message != WM_KEYDOWN || vk == VK_PROCESSKEY || host.IsMenuOpen || host._composing) return false;

        var key = KeyInterop.KeyFromVirtualKey(vk);
        var modifiers = CurrentModifiers();
        if ((modifiers & ModifierKeys.Alt) != 0)
        {
            // Ctrl+Alt arrives here (AltGr on many keyboards). WPF sees only the Alt key go down
            // and up, which it would take for "Alt pressed alone" and answer by opening the menu
            // bar; the owner is told a key was used with it.
            host.AltCombinationUsed?.Invoke();
            // And when the combination types a character on this keyboard (AltGr+Q for "@"), it
            // is typing, not a command.
            if (TypesCharacter(vk, msg.lParam)) return false;
        }
        if (EditorLog.DebugEnabled && vk is not (VK_CONTROL or VK_SHIFT))
            EditorLog.Debug($"New editor: key {key} ({modifiers}) in the {(host.Rich != null ? "HTML" : "plain")} editor.");

        // "Was the last key Ctrl+A?" is asked of every key, whoever ends up taking it: a
        // command in between (Ctrl+A, Ctrl+B, Delete) is a key in between.
        bool afterSelectAll = host.NoteKeyForSelectAll(key, modifiers);

        if (host.KeyRouter is { } router && router(key, modifiers)) return true;

        if (host.HandleOwnKey(key, modifiers, afterSelectAll)) return true;

        if (key == Key.Tab && modifiers is ModifierKeys.None or ModifierKeys.Shift)
        {
            // Tab is decided here, with the Shift state of this instant. Left to WinUI, which
            // reads Shift when it gets to the key, a quick Shift+Tab was taken for Tab.
            bool shift = modifiers == ModifierKeys.Shift;
            if (host.TabPressed?.Invoke(shift) != true)
            {
                // On a list item, Tab and Shift+Tab change its level, as in Word, and stay in
                // the editor (F6 leaves it). This is what QuickMail's own handler does too.
                if (host.Rich is { } document && document.IndentListItem(shift ? -1 : 1))
                {
                    host.Edited?.Invoke();
                    host.Said?.Invoke(new EditorMessage(RichEditDocument.LabelOf(document.BlockAtCaret()), EditorMessageKind.Result, EditorMessageSource.Key, Key.Tab));
                    return true;
                }
                if (!shift && host.AcceptsTab) host.TypeTab();
                else host.MoveFocus(new TraversalRequest(shift ? FocusNavigationDirection.Previous : FocusNavigationDirection.Next));
            }
            return true;
        }

        return host.TryEditingChord(key, modifiers);
    }

    // Was the last key Ctrl+A? (The modifier keys arrive as keys of their own.)
    private bool _selectAllJustPressed;

    /// <summary>Records this key for "was the last key Ctrl+A?" and returns the answer as it stood before it.</summary>
    private bool NoteKeyForSelectAll(Key key, ModifierKeys modifiers)
    {
        bool before = _selectAllJustPressed;
        if (key is not (Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift))
            _selectAllJustPressed = key == Key.A && modifiers == ModifierKeys.Control;
        return before;
    }

    /// <summary>
    /// What the editor does with a key no app took: the parts of editing that the control gets
    /// wrong or does not know about. Returns true when the key has been dealt with.
    /// </summary>
    private bool HandleOwnKey(Key key, ModifierKeys modifiers, bool afterSelectAll)
    {
        // The control's own formatting keys (alignment, line spacing, its lists, superscript and
        // subscript, all caps) make things the editor's document cannot hold. They stop here.
        if (IsRichEditFormattingKey(key, modifiers)) return true;

        if (Rich is not { } rich) return false;

        // A character is about to go in: what Ctrl+B and the like switched on for it must
        // still be on.
        if (IsTypingKey(key, modifiers) || key == Key.Space) rich.EnsureTypingFormat();

        if (key == Key.Return && modifiers == ModifierKeys.None) return HandleEnter(rich);

        if (key is Key.Back or Key.Delete && modifiers is ModifierKeys.None or ModifierKeys.Control)
        {
            // Deleting everything, after Select All, leaves plain text, in one undo step. Only
            // after Select All: selecting the words of a one-line heading to retype them selects
            // "everything" too, and must leave it a heading.
            if (afterSelectAll && rich.EverythingIsSelected())
            {
                rich.DeleteEverything();
                Edited?.Invoke();
                return true;
            }

            // Backspace at the start of a table cell and Delete at its end would join two
            // cells, changing the table's shape. They do nothing, and say where the caret is.
            int edge = rich.TableCellEdge();
            if (key == Key.Back && edge is -1 or 2) return RefuseAtCellEdge("Start of cell", key);
            if (key == Key.Delete && edge is 1 or 2) return RefuseAtCellEdge("End of cell", key);

            // A code block joined to the paragraph beside it: the text that changes sides
            // becomes what its new paragraph is. See JoinAtCodeBlock.
            if (modifiers == ModifierKeys.None && rich.JoinAtCodeBlock(backspace: key == Key.Back))
            {
                Edited?.Invoke();
                return true;
            }

            // Delete changes the text beside a caret that stays where it is, so a format
            // worked out for the caret there no longer stands: what is there afterwards decides.
            if (key == Key.Delete) rich.ForgetTypingFormat();
        }
        return false;
    }

    /// <summary>
    /// What the editor has to say, for its owner to pass on or not. The editor announces nothing
    /// itself.
    /// </summary>
    internal Action<EditorMessage>? Said { get; set; }

    /// <summary>A key changed the document in a way its text or caret may not show. See <see cref="EditorControl.Edited"/>.</summary>
    internal Action? Edited { get; set; }

    /// <summary>See <see cref="EditorControl.ReportsLocation"/>.</summary>
    internal bool ReportsLocation { get; set; } = true;

    // The kind of paragraph the caret was last known to be in. Moving the caret within the same
    // kind says nothing; so does finding it in a kind that code has just put it in. It is always
    // read the same way (with the table position), so a cell is never taken for two different
    // places because its row and column were worked out one time and not the other.
    // It holds only the kinds that are reported (ReportedStructure): a kind that is not
    // reported is not there to be compared, so entering or leaving it is not a change.
    private EditorLocation _lastLocation = EditorLocation.NormalText;

    // Where the caret's paragraph started when it was last read: which line the caret is on,
    // for a heading reported on every line (HeadingReports). Text typed in the paragraph does
    // not move its start.
    private int _lastParagraphStart;
    private DateTime _cellEdgeSaid;
    private EditorStructure _reportedStructure = EditorStructure.All;

    /// <summary>See <see cref="EditorControl.ReportedStructure"/>.</summary>
    internal EditorStructure ReportedStructure
    {
        get => _reportedStructure;
        set
        {
            if (_reportedStructure == value) return;
            _reportedStructure = value;
            // Where the caret is, in the kinds now reported, is known from here: a change of
            // the setting is not itself reported as a move.
            if (Rich is { } rich) Guarded("reported structure changed", () => RememberCaret(rich));
        }
    }

    /// <summary>See <see cref="EditorControl.HeadingReports"/>.</summary>
    internal EditorHeadingReports HeadingReports { get; set; }

    /// <summary>The caret's paragraph, in the kinds that are reported, and where it starts.</summary>
    private (EditorLocation Location, int Start) ReadCaret(RichEditDocument rich)
    {
        // A cell's row and column are found by walking the table: only when tables are reported.
        var block = (_reportedStructure & EditorStructure.Tables) != 0 ? rich.BlockAtCaretWithTablePosition() : rich.BlockAtCaret();
        return (RichEditDocument.LocationOf(block).Only(_reportedStructure), block.Start);
    }

    /// <summary>Where the caret is, is known from now: finding it there later is not a move.</summary>
    private void RememberCaret(RichEditDocument rich) => (_lastLocation, _lastParagraphStart) = ReadCaret(rich);

    /// <summary>
    /// The caret moved, or the selection changed. A report is made when the kind of paragraph
    /// the caret is in has changed, and the kind is what its words say
    /// (<see cref="EditorLocation.Describe"/>): the words are what has always been compared, so
    /// what is reported, and when, is what it was before the facts were carried too. A heading
    /// is also reported when the app asked for one on every heading line and the caret is on
    /// another line than before.
    /// </summary>
    private void ReportCaretMove(RichEditDocument rich)
    {
        var (now, start) = ReadCaret(rich);
        var before = _lastLocation;
        int startBefore = _lastParagraphStart;
        _lastLocation = now;
        _lastParagraphStart = start;
        string words = now.Describe();
        bool anotherHeadingLine = HeadingReports == EditorHeadingReports.EveryHeadingLine && now.HeadingLevel > 0 && start != startBefore;
        if (words == before.Describe() && !anotherHeadingLine) return;
        Said?.Invoke(new EditorMessage(words, EditorMessageKind.Location, EditorMessageSource.Caret)
        {
            Location = now,
            PreviousLocation = before,
        });
    }

    private bool RefuseAtCellEdge(string where, Key key)
    {
        // Once, not on every repeat of a held key.
        if ((DateTime.UtcNow - _cellEdgeSaid).TotalSeconds > 1.5)
            Said?.Invoke(new EditorMessage(where, EditorMessageKind.Result, EditorMessageSource.Key, key));
        _cellEdgeSaid = DateTime.UtcNow;
        return true;
    }

    /// <summary>
    /// Enter where the control would do the wrong thing: leaving a quote, a code block or a
    /// list from an empty line, a new line inside a code block or a table cell, the paragraph
    /// after a heading. The words are the ones QuickMail has always used.
    /// </summary>
    private bool HandleEnter(RichEditDocument rich)
    {
        // The paragraph Enter is pressed in, read here and not taken from the last report: with
        // reports turned off for a while, the last report is not where the caret is.
        var from = rich.BlockAtCaret();
        var result = rich.HandleEnter();
        if (result == RichEditDocument.EnterResult.NotHandled) return false;
        var block = rich.BlockAtCaret();
        string label = RichEditDocument.LabelOf(block);
        // Known from now, in the form the caret reports use: a new line in a table cell is not
        // then reported as arriving in that cell (decided 2026-11-30).
        RememberCaret(rich);
        Edited?.Invoke();
        switch (result)
        {
            case RichEditDocument.EnterResult.LeftQuote:
                Said?.Invoke(new EditorMessage(block.QuoteDepth == 0 ? "Quote off" : BlockLabels.WithQuote("Normal text", block.QuoteDepth),
                    EditorMessageKind.Result, EditorMessageSource.Key, Key.Return));
                break;
            case RichEditDocument.EnterResult.LeftCode:
                Said?.Invoke(new EditorMessage("Normal text", EditorMessageKind.Result, EditorMessageSource.Key, Key.Return));
                break;
            case RichEditDocument.EnterResult.LeftList:
                Said?.Invoke(new EditorMessage(label, EditorMessageKind.Result, EditorMessageSource.Key, Key.Return));
                break;
            case RichEditDocument.EnterResult.HeadingBreak:
            {
                // The paragraph after a heading is a different kind: where the caret now is.
                // A heading split in the middle leaves the caret in a heading, and that is
                // reported too, as it always was. With headings not reported there is nothing
                // to say unless another reported kind changed, which Enter here does not do.
                if (!ReportsLocation) break;
                var was = RichEditDocument.LocationOf(from).Only(_reportedStructure);
                string words = _lastLocation.Describe();
                if (_lastLocation.HeadingLevel == 0 && words == was.Describe()) break;
                Said?.Invoke(new EditorMessage(words, EditorMessageKind.Location, EditorMessageSource.Key, Key.Return)
                {
                    Location = _lastLocation,
                    PreviousLocation = was,
                });
                break;
            }
            default:
                // A new line in the same block: nothing has changed that needs saying.
                break;
        }
        return true;
    }

    /// <summary>True for a key that types a character: not a command, a movement or a modifier.</summary>
    private static bool IsTypingKey(Key key, ModifierKeys modifiers)
    {
        if ((modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) != ModifierKeys.None) return false;
        return key switch
        {
            Key.Back or Key.Delete or Key.Return or Key.Tab or Key.Escape or Key.Space or
            Key.Left or Key.Right or Key.Up or Key.Down or
            Key.Home or Key.End or Key.PageUp or Key.PageDown or
            Key.F1 or Key.F2 or Key.F3 or Key.F4 or Key.F5 or Key.F6 or
            Key.F7 or Key.F8 or Key.F9 or Key.F10 or Key.F11 or Key.F12 or
            Key.Insert or Key.PrintScreen or Key.Pause or Key.Scroll or
            Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl or
            Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin or
            Key.CapsLock or Key.NumLock or Key.Apps or Key.Sleep => false,
            _ => true,
        };
    }

    /// <summary>
    /// Last stop, after WinUI has declined the message: a key for a hosted editor is handed to
    /// the editor as it stands, and WPF never sees it. WPF's key routing would otherwise let its
    /// keyboard navigation take an arrow key as "move focus" and offer typed letters to access
    /// keys.
    /// </summary>
    internal static bool DeliverKey(ref MSG msg)
    {
        var host = HostForKey(ref msg, out _, out _);
        if (host == null || !host.IsVisible) return false;
        if (msg.message == WM_KEYDOWN) TranslateMessage(ref msg);
        DispatchMessage(ref msg);
        return true;
    }

    /// <summary>
    /// Carries out a key as if it had been pressed in the editor: the owner's router first, then
    /// the editor's own editing combinations. For a menu item or toolbar button that stands for a
    /// key (Edit, Undo is Ctrl+Z), so the command and the key cannot come to differ.
    /// </summary>
    public bool PerformKey(Key key, ModifierKeys modifiers)
    {
        // Select All from a menu counts as Select All for the Delete that follows.
        NoteKeyForSelectAll(key, modifiers);
        if (KeyRouter is { } router && router(key, modifiers)) return true;
        return TryEditingChord(key, modifiers);
    }

    /// <summary>
    /// Carries out one of the editor's own editing keys (Ctrl+Z, Ctrl+C) without offering it to
    /// the owner's router first. For a command that stands for the key: the owner may have
    /// mapped that very key to the command, and going through its router would never end.
    /// </summary>
    internal bool PerformEditingKey(Key key, ModifierKeys modifiers)
    {
        NoteKeyForSelectAll(key, modifiers);
        return TryEditingChord(key, modifiers);
    }

    /// <summary>
    /// Carries out an editing key combination now, through the editor's document, and returns
    /// true; false for a key that is not one. The control itself acts on a key a moment after
    /// the key is delivered and reads the modifier keys then, so a combination whose modifier
    /// is released quickly (15 ms after the letter) was taken for the bare key or ignored:
    /// Ctrl+A did nothing about one time in three. A person holds Ctrl longer than that; a
    /// screen reader passing a combination through does not. Done here, at the instant the key
    /// arrives and with the modifiers of that instant, the result does not depend on timing.
    /// </summary>
    private bool TryEditingChord(Key key, ModifierKeys modifiers)
    {
        bool control = (modifiers & ModifierKeys.Control) != 0;
        bool shift = (modifiers & ModifierKeys.Shift) != 0;
        if ((modifiers & ModifierKeys.Alt) != 0 || (!control && !shift)) return false;

        var document = _editor.Document;
        var selection = document.Selection;
        switch (key)
        {
            case Key.Left:
                selection.MoveLeft(control ? TextRangeUnit.Word : TextRangeUnit.Character, 1, shift);
                break;
            case Key.Right:
                selection.MoveRight(control ? TextRangeUnit.Word : TextRangeUnit.Character, 1, shift);
                break;
            case Key.Up:
                selection.MoveUp(control ? TextRangeUnit.Paragraph : TextRangeUnit.Line, 1, shift);
                break;
            case Key.Down:
                selection.MoveDown(control ? TextRangeUnit.Paragraph : TextRangeUnit.Line, 1, shift);
                break;
            case Key.Home:
                selection.HomeKey(control ? TextRangeUnit.Story : TextRangeUnit.Line, shift);
                break;
            case Key.End:
            {
                // Extending to the end of a line stops before the mark that ends its paragraph,
                // as the key does; the document's method takes the mark in. The end that moves
                // is the active one, which is the selection's start when it was made upward.
                bool startWasActive = (selection.Options & SelectionOptions.StartActive) != 0
                                      && selection.StartPosition != selection.EndPosition;
                int activeBefore = startWasActive ? selection.StartPosition : selection.EndPosition;
                int anchor = startWasActive ? selection.EndPosition : selection.StartPosition;
                selection.EndKey(control ? TextRangeUnit.Story : TextRangeUnit.Line, shift);
                if (shift && !control)
                {
                    // Where the active end went: the end that is not the anchor (or, when the
                    // two have met, that same place).
                    int active = selection.StartPosition == anchor ? selection.EndPosition : selection.StartPosition;
                    if (active > activeBefore && active > 0)
                    {
                        document.GetRange(active - 1, active).GetText(TextGetOptions.None, out var ch);
                        if (ch == "\r")
                        {
                            active--;
                            selection.SetRange(Math.Min(anchor, active), Math.Max(anchor, active));
                            if (active < anchor) selection.Options |= SelectionOptions.StartActive;
                        }
                    }
                }
                break;
            }
            case Key.PageUp when !control:
                selection.MoveUp(TextRangeUnit.Screen, 1, shift);
                break;
            case Key.PageDown when !control:
                selection.MoveDown(TextRangeUnit.Screen, 1, shift);
                break;

            case Key.A when control && !shift:
                // Everything but the mark that ends the document: with it, copying all and
                // pasting added a blank line.
                selection.SetRange(0, Math.Max(0, document.GetRange(0, 0).StoryLength - 1));
                return true; // nothing to scroll to

            case Key.Back when control && !shift:
                if (selection.StartPosition != selection.EndPosition) selection.SetText(TextSetOptions.None, string.Empty);
                else selection.Delete(TextRangeUnit.Word, -1);
                break;
            case Key.Delete when control && !shift:
                if (selection.StartPosition != selection.EndPosition) selection.SetText(TextSetOptions.None, string.Empty);
                else selection.Delete(TextRangeUnit.Word, 1);
                break;

            case Key.C when control && !shift:
            case Key.Insert when control && !shift:
                CopySelection(cut: false);
                return true;
            case Key.X when control && !shift:
            case Key.Delete when shift && !control:
                CopySelection(cut: true);
                break;
            case Key.V when control && !shift:
            case Key.Insert when shift && !control:
                Paste();
                break;

            // After either, the paragraph under the caret may be another kind (a heading
            // command undone): the caret's own format is worked out again.
            case Key.Z when control && !shift:
                if (document.CanUndo())
                {
                    document.Undo();
                    Rich?.AfterUndoOrRedo();
                }
                break;
            case Key.Y when control && !shift:
                if (document.CanRedo())
                {
                    document.Redo();
                    Rich?.AfterUndoOrRedo();
                }
                break;

            default:
                return false;
        }

        // A selection never takes in the mark that ends the document: copied, it pasted as an
        // extra blank line.
        int lastPosition = Math.Max(0, document.GetRange(0, 0).StoryLength - 1);
        if (shift && selection.EndPosition > lastPosition && selection.StartPosition <= lastPosition)
            selection.SetRange(selection.StartPosition, lastPosition);

        // Keep the end of the selection that moved in view, as the control does for its own keys.
        bool startActive = (selection.Options & SelectionOptions.StartActive) != 0;
        selection.ScrollIntoView(startActive ? PointOptions.Start : PointOptions.None);
        return true;
    }

    /// <summary>
    /// Copy or Cut. A formatted body's owner writes the clipboard (HTML and text). A plain body
    /// puts its text there itself: the document's own Copy writes rich text too, and a Plain Text
    /// message must never put fonts on the clipboard.
    /// </summary>
    private void CopySelection(bool cut)
    {
        if (CopyRequested?.Invoke(cut) == true) return;
        var selection = _editor.Document.Selection;
        if (selection.StartPosition == selection.EndPosition) return;
        if (Rich != null)
        {
            if (cut) selection.Cut(); else selection.Copy();
            return;
        }
        string text = SelectedText.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n')
            .Replace("\n", "\r\n", StringComparison.Ordinal);
        try
        {
            Clipboard.SetDataObject(new DataObject(DataFormats.UnicodeText, text), copy: true);
        }
        catch (COMException)
        {
            return; // another program has the clipboard open: nothing copied, so nothing is cut
        }
        if (cut) selection.SetText(TextSetOptions.None, string.Empty);
    }

    /// <summary>
    /// True when this key, with the modifiers held now, types a character on the current
    /// keyboard layout: AltGr+Q for "@" on a German keyboard arrives as Ctrl+Alt+Q.
    /// </summary>
    private static bool TypesCharacter(int vk, IntPtr lParam)
    {
        var state = new byte[256];
        if (!GetKeyboardState(state)) return false;
        var buffer = new char[8];
        uint scan = (uint)((lParam.ToInt64() >> 16) & 0xFF);
        // Flag 4: do not change the keyboard's state (dead keys) by asking.
        int count = ToUnicode((uint)vk, scan, state, buffer, buffer.Length, 4);
        return count > 0 && !char.IsControl(buffer[0]);
    }

    /// <summary>
    /// Tells the user that a key did not do its work. Called when a command run from a key in
    /// the body threw: the error is in the log, and silence would leave the user guessing.
    /// </summary>
    internal static void ReportKeyError(Exception ex)
    {
        var host = s_hosts.FirstOrDefault(h => h.IsVisible && h.HasFocus) ?? s_hosts.FirstOrDefault(h => h.IsVisible);
        host?.KeyFailed?.Invoke(ex);
    }

    /// <summary>
    /// True when the editor's island itself has Windows' keyboard focus: the only state in which
    /// keys reach the editor. Stricter than <see cref="HasFocus"/>, which is true for any window
    /// inside this host.
    /// </summary>
    private bool IslandHasFocus
    {
        get
        {
            if (_source?.SiteBridge is not { } bridge) return false;
            try
            {
                return Microsoft.UI.Input.InputFocusNavigationHost.GetForSiteBridge(bridge).ContainsFocus;
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException or ObjectDisposedException)
            {
                return false;
            }
        }
    }

    /// <summary>Puts Windows' focus on the island and WinUI's on the editor, now, not queued.</summary>
    private void TakeFocusNow()
    {
        if (_source?.SiteBridge is not { } bridge) return;
        // Focus goes to the bridge's window, which passes it to the island's own.
        SetFocus(Win32Interop.GetWindowFromWindowId(bridge.WindowId));
        if (!_editor.Focus(Microsoft.UI.Xaml.FocusState.Keyboard))
            _source.NavigateFocus(new XamlSourceFocusNavigationRequest(XamlSourceFocusNavigationReason.First));
    }

    private static string DescribeWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return "(none)";
        var name = new char[128];
        int length = GetClassName(hwnd, name, name.Length);
        return $"0x{hwnd.ToInt64():X} ({new string(name, 0, Math.Max(0, length))})";
    }

    /// <summary>The modifier keys as Windows has them now, not as WPF last saw them.</summary>
    private static ModifierKeys CurrentModifiers()
    {
        var modifiers = ModifierKeys.None;
        if (GetKeyState(VK_CONTROL) < 0) modifiers |= ModifierKeys.Control;
        if (GetKeyState(VK_SHIFT) < 0) modifiers |= ModifierKeys.Shift;
        if (GetKeyState(VK_MENU) < 0) modifiers |= ModifierKeys.Alt;
        return modifiers;
    }

    /// <summary>
    /// Rich only. Paste was asked for (Ctrl+V, the context menu). Return true to say it has been
    /// dealt with; false pastes the clipboard's plain text.
    /// </summary>
    public Func<bool>? PasteRequested { get; set; }

    /// <summary>
    /// Rich only. Copy (false) or Cut (true) was asked for. Return true to say it has been dealt
    /// with, and the control's own copy is skipped.
    /// </summary>
    public Func<bool, bool>? CopyRequested { get; set; }

    /// <summary>Takes the selection out, as Cut does once its content is on the clipboard.</summary>
    public void DeleteSelection() => _editor.Document.Selection.SetText(TextSetOptions.None, string.Empty);

    /// <summary>
    /// The text changed, by the user or the program, <see cref="SetText"/> included. WinUI raises
    /// it after the fact, from its own queue, so a listener compares texts and does not count on
    /// a flag raised around the call that made the change.
    /// </summary>
    public event EventHandler? TextChanged;

    public event EventHandler? SelectionChanged;

    /// <summary>
    /// The control has loaded in its island. When it does, it sets every character to its own
    /// font and size, so formatted text written before this (a code font, a heading's size) is
    /// written again by the owner.
    /// </summary>
    public event EventHandler? EditorLoaded;

    /// <summary>
    /// Tab (false) or Shift+Tab (true) was pressed in the editor. Return true to take the key;
    /// otherwise Tab types a tab character (see <see cref="AcceptsTab"/>) and Shift+Tab moves
    /// focus to the field before the editor.
    /// </summary>
    public Func<bool, bool>? TabPressed { get; set; }

    /// <summary>
    /// Whether Tab types a tab character, as it does in Notepad and Word. On unless the app turns
    /// it off (Kelly's decision, 2026-11-29); off, Tab moves focus to the next field. Shift+Tab
    /// always moves focus back, so the keyboard can leave the editor either way.
    /// </summary>
    public bool AcceptsTab { get; set; } = true;

    private void TypeTab()
    {
        SelectedText = ((char)9).ToString();
        Select(SelectionStart + 1, 0);
    }

    /// <summary>Files were dropped on the editor.</summary>
    public event Action<IReadOnlyList<string>>? FilesDropped;

    /// <summary>
    /// The island could not be created when the window was first laid out, which is after the
    /// constructor has succeeded. The owner puts its other editor back: this element is empty.
    /// </summary>
    public event Action<Exception>? HostingFailed;

    /// <summary>
    /// Where this editor stands with Windows: its island not attempted yet, made, or refused.
    /// Windows decides at the window's first layout, after the constructor and after content
    /// may have been loaded, and decides again if the element is moved to another window. An
    /// owner acts on the change (<see cref="HostingReady"/>, <see cref="HostingFailed"/>), not
    /// on having added the element without an exception.
    /// </summary>
    public EditorHosting Hosting { get; private set; }

    /// <summary>The island has been made: <see cref="Hosting"/> is <see cref="EditorHosting.Ready"/>. Raised a moment after, as <see cref="HostingFailed"/> is.</summary>
    public event Action? HostingReady;

    /// <summary>
    /// True when this editor was asked for the keyboard and has not been able to take it yet
    /// (it is not visible, has no island, or its window is not the active one). It takes it
    /// when that changes; an owner that replaces a failed editor gives the keyboard to the
    /// replacement when this is true.
    /// </summary>
    public bool FocusOwed { get; private set; }

    /// <summary>
    /// For tests: the next formatted editor's island fails where Windows would refuse it, in
    /// <see cref="BuildWindowCore"/>, and takes the real path from there. Nothing in an app sets it.
    /// </summary>
    internal static bool FailNextFormattedIsland { get; set; }

    /// <summary>
    /// For tests: this editor's island is lost now, as when the element is moved to a window
    /// that refuses it. The island is released and the failure is reported the real way.
    /// </summary>
    internal void FailHostingForTesting() =>
        ReportHostingFailed(new InvalidOperationException("Forced for testing: the editor's island was taken away."));

    private void ReportHostingFailed(Exception ex)
    {
        ReleaseIsland();
        Hosting = EditorHosting.Failed;
        var failed = HostingFailed;
        Dispatcher.BeginInvoke(() => failed?.Invoke(ex));
    }

    /// <summary>Windows would not create the plain child window the island sits in.</summary>
    public sealed class ContainerFailedException : InvalidOperationException
    {
        public ContainerFailedException()
            : base("The message editor's container window could not be created.") { }

        public ContainerFailedException(string message) : base(message) { }

        public ContainerFailedException(string message, Exception innerException) : base(message, innerException) { }
    }

    /// <summary>
    /// Lets go of the owner when its window has closed. WPF disposes an HwndHost only when its
    /// dispatcher shuts down, so without this every closed message would keep its editor, its
    /// window and its view model alive until QuickMail exits.
    ///
    /// <para>The island itself is released earlier, while the container window is being destroyed
    /// (<see cref="WndProc"/>, WM_DESTROY). Disposing it here, after the window is gone, ended
    /// the process with an access violation.</para>
    /// </summary>
    public void Close()
    {
        TextChanged = null;
        SelectionChanged = null;
        EditorLoaded = null;
        FilesDropped = null;
        HostingFailed = null;
        HostingReady = null;
        ForgiveFocusDebt();
        TabPressed = null;
        PasteRequested = null;
        CopyRequested = null;
        ContextMenuItemsRequested = null;
        KeyRouter = null;
        FocusStrayed = null;
        AltCombinationUsed = null;
        KeyFailed = null;
        if (ReferenceEquals(s_wanted, this)) s_wanted = null;
        s_hosts.Remove(this);
        Dispose();
    }

    private void ReleaseIsland()
    {
        if (_source == null) return;
        var source = _source;
        _source = null;
        source.TakeFocusRequested -= OnTakeFocusRequested;
        try
        {
            source.Dispose();
        }
        catch (Exception ex) when (ex is COMException or ObjectDisposedException or InvalidOperationException)
        {
            EditorLog.Debug($"Releasing the editor island: {ex.Message}");
        }
    }

    /// <summary>
    /// True while the editor's context menu is open. WPF sees Escape before the island does and
    /// knows nothing of a WinUI menu, so the owner asks before treating Escape as "close".
    /// </summary>
    public bool IsMenuOpen { get; private set; }

    /// <summary>
    /// Asked each time the context menu opens: items to put above Cut, Copy and Paste. The owner
    /// uses it for spelling suggestions when the caret is on a misspelled word.
    /// </summary>
    public Func<IReadOnlyList<(string Text, Action Run)>>? ContextMenuItemsRequested { get; set; }

    private MenuFlyout BuildContextMenu()
    {
        var menu = new MenuFlyout();
        menu.Opened += (_, _) => IsMenuOpen = true;
        menu.Closed += (_, _) => IsMenuOpen = false;
        void Add(string text, Action run)
        {
            var item = new MenuFlyoutItem { Text = text };
            item.Click += (_, _) => Guarded("a context menu command", run);
            menu.Items.Add(item);
        }
        void Fill()
        {
            menu.Items.Clear();
            var extra = ContextMenuItemsRequested?.Invoke();
            if (extra is { Count: > 0 })
            {
                foreach (var (text, run) in extra) Add(text, run);
                menu.Items.Add(new MenuFlyoutSeparator());
            }
            // The owner's Cut and Copy first, as for Ctrl+X and Ctrl+C: in a formatted body the
            // control's own would put plain text on the clipboard and lose a picture cut this way.
            Add("Cut", () => { if (CopyRequested?.Invoke(true) != true) _editor.Document.Selection.Cut(); });
            Add("Copy", () => { if (CopyRequested?.Invoke(false) != true) _editor.Document.Selection.Copy(); });
            Add("Paste", Paste);
            Add("Select All", () => Select(0, Text.Length));
        }
        menu.Opening += (_, _) => Guarded("opening the context menu", Fill);
        Fill();
        return menu;
    }

    // ── IEditorText ─────────────────────────────────────────────────────

    public string Text
    {
        get
        {
            if (_text == null)
            {
                string? raw;
                if (Rich != null) raw = Rich.MaskedText();
                else _editor.Document.GetText(TextGetOptions.None, out raw);
                _text = RichEditOffsets.ToText(raw ?? string.Empty);
            }
            return _text;
        }
    }

    /// <summary>
    /// Replaces the whole text: loading a draft, a reply or a template that sets the body. Clears
    /// the undo history, as assigning a WPF TextBox's Text does.
    /// </summary>
    public void SetText(string text)
    {
        _editor.Document.SetText(TextSetOptions.None, RichEditOffsets.ToRaw(text ?? string.Empty));
        _text = null;
    }

    public int SelectionStart
    {
        get => RichEditOffsets.ToIndex(Text, _editor.Document.Selection.StartPosition);
        set => Select(value, SelectionLength);
    }

    public int SelectionLength
    {
        get
        {
            var text = Text;
            var selection = _editor.Document.Selection;
            return Math.Max(0, RichEditOffsets.ToIndex(text, selection.EndPosition)
                               - RichEditOffsets.ToIndex(text, selection.StartPosition));
        }
        set => Select(SelectionStart, value);
    }

    /// <summary>The start of the selection, as <c>TextBox.CaretIndex</c> is.</summary>
    public int CaretIndex
    {
        get => SelectionStart;
        set => Select(value, 0);
    }

    public string SelectedText
    {
        get
        {
            int start = SelectionStart, length = SelectionLength;
            return length > 0 ? Text.Substring(start, Math.Min(length, Text.Length - start)) : string.Empty;
        }
        set
        {
            string text = value ?? string.Empty;
            // In the formatted editor the object character (U+FFFC) is where a picture is. As
            // text (pasted from somewhere that used it as a stand-in) it would be taken for a
            // picture, and next to a real one, for that picture again. It never goes in as text.
            if (Rich != null) text = text.Replace(((char)0xFFFC).ToString(), string.Empty, StringComparison.Ordinal);
            _editor.Document.Selection.SetText(TextSetOptions.None, RichEditOffsets.ToRaw(text));
            _text = null;
        }
    }

    public void Select(int start, int length)
    {
        var text = Text;
        start = Math.Clamp(start, 0, text.Length);
        int end = Math.Clamp(start + Math.Max(0, length), start, text.Length);
        _editor.Document.Selection.SetRange(RichEditOffsets.ToPosition(text, start), RichEditOffsets.ToPosition(text, end));
    }

    public void ScrollTo(int index)
    {
        int position = RichEditOffsets.ToPosition(Text, index);
        _editor.Document.GetRange(position, position).ScrollIntoView(PointOptions.None);
    }

    public int GetNextSpellingErrorCharacterIndex(int charIndex, LogicalDirection direction) =>
        _spelling?.NextErrorStart(Text, charIndex, direction == LogicalDirection.Forward) ?? -1;

    public int GetSpellingErrorStart(int charIndex) => _spelling?.ErrorAt(Text, charIndex)?.Start ?? -1;

    public int GetSpellingErrorLength(int charIndex) => _spelling?.ErrorAt(Text, charIndex)?.Length ?? 0;

    public IReadOnlyList<string>? GetSpellingSuggestions(int charIndex)
    {
        if (_spelling?.ErrorAt(Text, charIndex) is not { } error) return null;
        return _spelling.Suggestions(Text.Substring(error.Start, error.Length));
    }

    // ── Appearance ───────────────────────────────────────────────────────────

    /// <summary>Windows' wavy underlines under misspellings.</summary>
    public bool IsSpellCheckEnabled
    {
        get => _editor.IsSpellCheckEnabled;
        set => _editor.IsSpellCheckEnabled = value;
    }

    /// <summary>Reported to screen readers as the editor's shortcut key, e.g. "Alt+Y".</summary>
    public void SetAcceleratorKey(string? key) => WinUiAutomation.SetAcceleratorKey(_editor, key ?? string.Empty);

    /// <summary>
    /// The font and size of ordinary text. In the formatted editor the control answers a new
    /// base font by setting every character to it, which would turn code into plain words and
    /// headings into body text, and was seen to leave a heading in the code font; so what is
    /// every font is put on again after, from what the document says each stretch is (code is
    /// known by a mark it carries, not by its font). The control does its resetting before the
    /// setter returns (read back in a test straight after and two seconds later).
    /// </summary>
    public void SetFont(string familyName, double size)
    {
        bool sameFamily = string.Equals(_editor.FontFamily?.Source, familyName, StringComparison.Ordinal);
        bool sameSize = size <= 0 || _editor.FontSize == size;
        if (sameFamily && sameSize) return;
        if (!sameFamily) _editor.FontFamily = new Microsoft.UI.Xaml.Media.FontFamily(familyName);
        if (!sameSize) _editor.FontSize = size;
        Rich?.MendFonts(afterFontChange: true);
    }

    /// <summary>
    /// QuickMail's theme colors. The editor's brushes are WinUI theme resources, so they are
    /// overridden on the control, and its theme is flipped to make it look them up again.
    /// </summary>
    public void ApplyColors(System.Windows.Media.Color background, System.Windows.Media.Color foreground,
        System.Windows.Media.Color border, System.Windows.Media.Color accent)
    {
        static Microsoft.UI.Xaml.Media.SolidColorBrush Brush(System.Windows.Media.Color c) =>
            new(Windows.UI.Color.FromArgb(c.A, c.R, c.G, c.B));

        var resources = _editor.Resources;
        foreach (var state in new[] { "", "PointerOver", "Focused", "Disabled" })
        {
            resources["TextControlBackground" + state] = Brush(background);
            resources["TextControlForeground" + state] = Brush(foreground);
            resources["TextControlBorderBrush" + state] = Brush(state == "Focused" ? accent : border);
        }
        resources["TextControlSelectionHighlightColor"] = Brush(accent);

        // The control's own parts (scroll bar, context menu) follow its light or dark theme.
        double luminance = (0.299 * background.R + 0.587 * background.G + 0.114 * background.B) / 255;
        var theme = luminance < 0.5 ? Microsoft.UI.Xaml.ElementTheme.Dark : Microsoft.UI.Xaml.ElementTheme.Light;
        _editor.RequestedTheme = theme == Microsoft.UI.Xaml.ElementTheme.Dark
            ? Microsoft.UI.Xaml.ElementTheme.Light : Microsoft.UI.Xaml.ElementTheme.Dark;
        _editor.RequestedTheme = theme;
    }

    // ── Clipboard and drop ───────────────────────────────────────────────────

    /// <summary>Paste takes the clipboard's text only: this is a plain-text editor.</summary>
    private void OnPaste(object sender, TextControlPasteEventArgs e)
    {
        e.Handled = true;
        Paste();
    }

    private void Paste()
    {
        if (PasteRequested?.Invoke() == true) return;
        PasteText();
    }

    private void PasteText()
    {
        string text;
        try
        {
            if (!Clipboard.ContainsText()) return;
            text = Clipboard.GetText();
        }
        catch (COMException)
        {
            return; // another program has the clipboard open
        }
        if (text.Length == 0) return;
        SelectedText = text;
        int end = SelectionStart + SelectionLength;
        Select(end, 0);
    }

    /// <summary>
    /// Files may be dropped (the owner attaches them). Anything else is refused: left to the
    /// control, dragged text arrives with its formatting and a dragged picture as an object, and
    /// neither survives in a plain-text body.
    /// </summary>
    private static void OnDragOver(object sender, Microsoft.UI.Xaml.DragEventArgs e)
    {
        bool files = e.DataView.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.StorageItems);
        e.AcceptedOperation = files
            ? Windows.ApplicationModel.DataTransfer.DataPackageOperation.Copy
            : Windows.ApplicationModel.DataTransfer.DataPackageOperation.None;
        e.Handled = true;
    }

    private async void OnDrop(object sender, Microsoft.UI.Xaml.DragEventArgs e)
    {
        e.Handled = true;
        if (!e.DataView.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.StorageItems)) return;
        var deferral = e.GetDeferral();
        try
        {
            var items = await e.DataView.GetStorageItemsAsync();
            var paths = items.Select(i => i.Path).Where(p => !string.IsNullOrEmpty(p)).ToList();
            if (paths.Count > 0) FilesDropped?.Invoke(paths);
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException)
        {
            EditorLog.Write("Dropping files on the message body failed", ex);
        }
        finally
        {
            deferral.Complete();
        }
    }

    // ── Hosting ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Whether Windows will create the plain child window an editor sits in, inside the given
    /// top-level window. An owner asks this before an editor is laid out, and uses its other
    /// editor when the answer is no.
    ///
    /// <para>It has to be asked beforehand because of where the real attempt happens.
    /// <see cref="BuildWindowCore"/> must hand HwndHost a window, so it can only throw. For the
    /// first editor of a window that throw comes out of <c>Window.Show()</c>: the window never
    /// appears at all, and with the caller awaiting nothing, neither does any message. Forced in
    /// the test VM, Ctrl+N simply did nothing. For an editor added to a window that is already
    /// showing, the throw comes out of adding it to the tree, where the owner can catch it.</para>
    /// </summary>
    public static bool CanHostIn(IntPtr window)
    {
        if (window == IntPtr.Zero) return true;   // not known yet: the caller asks again once it is
        var probe = CreateWindowEx(0, "Static", "", WS_CHILD,
            0, 0, 1, 1, window, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (probe == IntPtr.Zero) return false;
        DestroyWindow(probe);
        return true;
    }

    protected override HandleRef BuildWindowCore(HandleRef hwndParent)
    {
        _container = CreateWindowEx(0, "Static", "", WS_CHILD | WS_VISIBLE | WS_CLIPCHILDREN,
            0, 0, 100, 100, hwndParent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        // CanHostIn said yes a moment ago if this fails. HwndHost has to be given a window, so
        // there is nothing to do here but throw; see CanHostIn for where that goes.
        if (_container == IntPtr.Zero)
            throw new ContainerFailedException();
        try
        {
            if (Rich != null && FailNextFormattedIsland)
            {
                FailNextFormattedIsland = false;
                throw new InvalidOperationException("Forced for testing: the formatted editor's island was refused.");
            }
            _source = new DesktopWindowXamlSource();
            _source.Initialize(new WindowId((ulong)_container));
            _source.Content = _editor;
            _source.TakeFocusRequested += OnTakeFocusRequested;
            Resize();
            if (!s_hosts.Contains(this)) s_hosts.Add(this);
            Hosting = EditorHosting.Ready;
            var ready = HostingReady;
            Dispatcher.BeginInvoke(() =>
            {
                if (Hosting != EditorHosting.Ready) return;
                ready?.Invoke();
                PayFocusDebt();
            });
        }
#pragma warning disable CA1031 // whatever WinUI throws here, the window must get its other editor back, not lose its body
        catch (Exception ex)
#pragma warning restore CA1031
        {
            // This runs at the window's first layout, long after the constructor returned, so the
            // owner's fallback has to be asked for. The empty container is still a valid child.
            ReportHostingFailed(ex);
        }
        return new HandleRef(this, _container);
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        // Usually a no-op by now: the window's closing destroyed the container already, and
        // WM_DESTROY released the island. This is the path for an element removed from a live
        // window (the fallback after a hosting failure).
        if (IsWindow(hwnd.Handle))
        {
            ReleaseIsland();
            DestroyWindow(hwnd.Handle);
        }
        _source = null;
        _container = IntPtr.Zero;
        s_hosts.Remove(this);
        // The window is gone. If the element is put in another, Windows decides again there.
        if (Hosting == EditorHosting.Ready) Hosting = EditorHosting.Pending;
    }

    /// <summary>Tab or Shift+Tab out of the island: carry on through WPF's tab order.</summary>
    private void OnTakeFocusRequested(DesktopWindowXamlSource sender, DesktopWindowXamlSourceTakeFocusRequestedEventArgs e)
    {
        var direction = e.Request.Reason == XamlSourceFocusNavigationReason.Last
            ? FocusNavigationDirection.Previous : FocusNavigationDirection.Next;
        Dispatcher.BeginInvoke(() => MoveFocus(new TraversalRequest(direction)));
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        Resize();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Resize();
    }

    /// <summary>The island is sized in physical pixels.</summary>
    private void Resize()
    {
        if (_source?.SiteBridge == null) return;
        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(this);
        _source.SiteBridge.MoveAndResize(new Windows.Graphics.RectInt32(0, 0,
            Math.Max(1, (int)(ActualWidth * dpi.DpiScaleX)), Math.Max(1, (int)(ActualHeight * dpi.DpiScaleY))));
    }

    // The editor the keyboard was last asked to be in. Focus is only ever put into this one,
    // so a request made for the HTML editor before the format changed cannot take focus from
    // the Plain Text editor that replaced it.
    private static WinUiEditorHost? s_wanted;
    private int _settleSerial;

    /// <summary>
    /// Asks for keyboard focus in the editor. It is put there by <see cref="Settle"/>, after WPF
    /// has finished moving its own focus (which puts Windows' focus on the outer window), and
    /// checked a few times afterwards.
    /// </summary>
    public void FocusEditor()
    {
        // A request for an editor that is hidden is not a request at all.
        if (!IsVisible) return;
        s_wanted = this;
        ScheduleSettle(0);
    }

    private void ScheduleSettle(int attempt)
    {
        int serial = ++_settleSerial;
        void Run()
        {
            if (serial == _settleSerial) Settle(attempt);
        }

        if (attempt == 0)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, (Action)Run);
            return;
        }
        // Later looks: soon, in case the island refused; then after a quarter second, in case
        // something (WPF restoring focus after a dialog) moved focus to the outer window since.
        var timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(attempt == 1 ? 60 : 250) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            Run();
        };
        timer.Start();
    }

    /// <summary>
    /// The one place focus is put into the editor without a key having been pressed in it.
    /// </summary>
    private void Settle(int attempt)
    {
        if (!ReferenceEquals(s_wanted, this)) return;
        // Queued before the window closed: there is nothing left to focus. Closing destroys the
        // container (a child window) before WPF disposes this element, and the island's bridge
        // goes with it while _source is still set.
        if (_container == IntPtr.Zero || !IsWindow(_container) || _source?.SiteBridge == null) return;
        // Never into an editor that is hidden: keys typed there go nowhere the user can see.
        if (!IsVisible) return;

        if (!MayTakeFocus())
        {
            // The keyboard is somewhere it was put on purpose. Stop wanting it.
            s_wanted = null;
            return;
        }

        bool inEditor = IslandHasFocus && _editor.FocusState != Microsoft.UI.Xaml.FocusState.Unfocused;
        if (!inEditor)
        {
            if (attempt > 0) EditorLog.Debug($"New editor: focus was not in the editor (look {attempt}); putting it there.");
            TakeFocusNow();
        }
        if (attempt < 3) ScheduleSettle(attempt + 1);
        else if (!inEditor) EditorLog.Write("New editor: the message body did not take focus after several tries.");
    }

    /// <summary>
    /// The one rule for when focus may be put into this editor on QuickMail's initiative: its
    /// window is the active one and is not disabled behind a dialog, and Windows' focus is on
    /// nothing, already inside one of the window's editors, or on the window itself with WPF
    /// having no focused element, counting an editor as it, or counting the window itself as
    /// it (which is where WPF leaves focus when the control that had it is hidden, and is no
    /// control a person can be in). Anything else means the user, or a command, has put the
    /// keyboard in another control, and it stays there.
    /// </summary>
    private bool MayTakeFocus()
    {
        if (PresentationSource.FromVisual(this) is not HwndSource root) return false;
        if (!IsLive(root)) return false;
        var focus = GetFocus();
        if (focus == IntPtr.Zero) return true;
        if (focus == root.Handle)
            return Keyboard.FocusedElement is null or WinUiEditorHost || ReferenceEquals(Keyboard.FocusedElement, root.RootVisual);
        foreach (var host in s_hosts)
        {
            if (host._container != IntPtr.Zero && (focus == host._container || IsChild(host._container, focus))
                && ReferenceEquals(Window.GetWindow(host), Window.GetWindow(this)))
                return true;
        }
        return false;
    }

    /// <summary>True when a window is the active one and is not disabled behind a dialog: the only state in which focus is put anywhere in it.</summary>
    private static bool IsLive(HwndSource root) => GetActiveWindow() == root.Handle && IsWindowEnabled(root.Handle);

    /// <summary>
    /// Gives this editor keyboard focus: now if it can take it, and otherwise it is owed the
    /// keyboard (<see cref="FocusOwed"/>) and takes it when what stops it has changed
    /// (<see cref="PayFocusDebt"/>). What stops it is not being visible, or Windows not having
    /// made its window yet: an editor in a window that has not been shown, one made a moment
    /// ago (HTML mode's, on the first switch to it), one that is hidden.
    /// </summary>
    public void FocusWhenReady()
    {
        ForgiveFocusDebt();
        FocusOwed = !TryFocus();
        // Asked before the editor was in a showing window at all: see PayFocusDebt.
        _owedSinceBeforeShown = FocusOwed
            && (PresentationSource.FromVisual(this) == null || Window.GetWindow(this) is { IsVisible: false });
    }

    // The keyboard was asked for before this editor's window was shown.
    private bool _owedSinceBeforeShown;

    // The window whose activation an owed keyboard is waiting for.
    private Window? _awaitedWindow;

    /// <summary>
    /// Gives this editor the keyboard it was asked to take and could not. Called when one of
    /// the things that stopped it changes: its window is made, it becomes visible, or the
    /// app's window is activated after a time when it was not the active one. Nothing is
    /// counted and nothing is tried again on a timer. (It used to try again at every layout
    /// pass, up to a number of times; when and whether it gave up took three fixes and was
    /// still wrong.)
    ///
    /// <para>It pays under the same rule as every other time focus is put into the editor
    /// (<see cref="MayTakeFocus"/>):</para>
    /// <list type="bullet">
    /// <item>The app's window is not the active one, or is disabled behind a dialog: nothing
    /// is taken now. The debt is kept, and paid when that window is next activated.</item>
    /// <item>The window is active and the rule says yes: the editor takes the keyboard.</item>
    /// <item>The window is active and the rule says no, because another control of the window
    /// has the keyboard: the user is elsewhere, and the debt is dropped.</item>
    /// </list>
    ///
    /// <para>One case looks like the last and is not. A request made before the window was
    /// shown says where the keyboard starts in that window. When the window opens, WPF puts
    /// focus on the window's first control by itself, which no user did; so such a request is
    /// paid at the window's first activation whatever WPF has focused by then. An app that
    /// wants the keyboard to start somewhere else does not ask the editor to take it.</para>
    /// </summary>
    private void PayFocusDebt()
    {
        if (!FocusOwed || !IsVisible || _source == null) return;
        if (PresentationSource.FromVisual(this) is not HwndSource root) return;
        if (!IsLive(root))
        {
            AwaitActivation();
            return;
        }
        bool startOfWindow = _owedSinceBeforeShown;
        ForgiveFocusDebt();
        if (startOfWindow || MayTakeFocus()) TryFocus();
    }

    /// <summary>Keeps an owed keyboard until the app's window is next activated.</summary>
    private void AwaitActivation()
    {
        if (_awaitedWindow != null) return;
        if (Window.GetWindow(this) is not { } window)
        {
            // Hosted in something that is not a WPF window: there is no activation to wait
            // for, and focus is never taken in a window that is not the active one.
            ForgiveFocusDebt();
            return;
        }
        _awaitedWindow = window;
        window.Activated += OnAwaitedWindowActivated;
    }

    private void OnAwaitedWindowActivated(object? sender, EventArgs e)
    {
        // Not yet: Windows gives the window its focus after this, and WPF then puts its own
        // focus back where it was. The debt is paid once that has happened.
        Dispatcher.BeginInvoke(DispatcherPriority.Input, PayFocusDebt);
    }

    /// <summary>The editor is owed nothing any more: paid, dropped, or the editor is hidden or closed.</summary>
    private void ForgiveFocusDebt()
    {
        FocusOwed = false;
        _owedSinceBeforeShown = false;
        if (_awaitedWindow is { } window)
        {
            window.Activated -= OnAwaitedWindowActivated;
            _awaitedWindow = null;
        }
    }

    private bool TryFocus()
    {
        if (!IsVisible || _source == null) return false;
        // WPF's record first, so that Tab and focus restored after a dialog start from here.
        // When WPF already counts this element as focused, Focus() changes nothing and raises
        // nothing, so the editor is asked directly either way.
        Focus();
        // And Windows' focus on the island at once, not only when the queued request runs:
        // between the two, keys typed went to no editor at all. (Focus() above has finished by
        // the time it returns, leaving Windows' focus on the outer window.) The queued request
        // still follows, to check it took.
        s_wanted = this;
        TakeFocusNow();
        FocusEditor();
        return true;
    }

    /// <summary>
    /// Takes Windows' focus out of this editor, to the window that owns it, before the editor is
    /// hidden: a hidden window must never be left holding the keyboard.
    /// </summary>
    public void ReleaseFocus()
    {
        // An editor being hidden is owed nothing.
        ForgiveFocusDebt();
        if (!HasFocus) return;
        if (PresentationSource.FromVisual(this) is HwndSource source) SetFocus(source.Handle);
    }

    bool IEditorText.Focus()
    {
        FocusWhenReady();
        return true;
    }

    /// <summary>For callers that hold the editor as text: Windows' answer, not WPF's record.</summary>
    bool IEditorText.IsKeyboardFocusWithin => IsVisible && HasFocus;

    /// <summary>
    /// True when Windows' keyboard focus is in this editor. This is the truth to go by: WPF's
    /// own record of the focused element is sometimes empty while the island has focus (seen
    /// after the window is activated again), and then <c>IsKeyboardFocusWithin</c> is false and
    /// WPF sends its key events to the window, not to this element.
    /// </summary>
    public bool HasFocus
    {
        get
        {
            if (_container == IntPtr.Zero) return false;
            var focus = GetFocus();
            return focus != IntPtr.Zero && (focus == _container || IsChild(_container, focus));
        }
    }

    protected override bool TabIntoCore(TraversalRequest request)
    {
        // Through WPF's own focus, so it knows this element is the focused one;
        // OnGotKeyboardFocus then puts focus in the editor.
        if (!Focus()) FocusEditor();
        return true;
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        if (e.NewFocus == this) FocusEditor();
    }

    /// <summary>
    /// Whenever Win32 focus arrives on the container (WPF restoring focus after a dialog, or the
    /// window activated again), pass it on to the editor. The container itself must never hold
    /// focus: a screen reader would be left on a nameless pane.
    /// </summary>
    protected override IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // Windows or WPF put focus on the outer window: that is a request for the editor.
        if (msg == WM_SETFOCUS && hwnd == _container) FocusEditor();
        // The container is going (its window is closing). Release the island now, while the
        // container and the island's own window still exist.
        else if (msg == WM_DESTROY && hwnd == _container) ReleaseIsland();
        return base.WndProc(hwnd, msg, wParam, lParam, ref handled);
    }

    /// <summary>
    /// Typed characters belong to the editor. Without this, WPF offers every WM_CHAR to its access
    /// keys first: typing "t" in the body moved focus to the To field. Alt+letter (WM_SYSCHAR) is
    /// left alone, so access keys and menus still work from the body.
    /// </summary>
    protected override bool TranslateCharCore(ref MSG msg, ModifierKeys modifiers)
    {
        if (msg.message is WM_CHAR or WM_DEADCHAR)
        {
            DispatchMessage(ref msg);
            return true;
        }
        return base.TranslateCharCore(ref msg, modifiers);
    }

    internal static bool IsRichEditFormattingKey(Key key, ModifierKeys modifiers)
    {
        if (modifiers == ModifierKeys.Control)
            return key is Key.E or Key.L or Key.R or Key.J or Key.D1 or Key.D2 or Key.D5 or Key.OemPlus;
        if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
            return key is Key.L or Key.A or Key.OemPlus or Key.OemComma or Key.OemPeriod;
        return false;
    }

    private const int WS_CHILD = 0x40000000, WS_VISIBLE = 0x10000000, WS_CLIPCHILDREN = 0x02000000;
    private const int WM_DESTROY = 0x0002;
    private const int WM_SETFOCUS = 0x0007, WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101, WM_CHAR = 0x0102, WM_DEADCHAR = 0x0103;
    private const int VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_PROCESSKEY = 0xE5;

    [DllImport("user32")]
    private static extern short GetKeyState(int virtualKey);

    [DllImport("user32", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, [Out] char[] name, int max);

    [DllImport("user32")]
    private static extern IntPtr GetActiveWindow();

    [DllImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowEnabled(IntPtr hwnd);

    [DllImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetKeyboardState([Out] byte[] state);

    [DllImport("user32", CharSet = CharSet.Unicode)]
    private static extern int ToUnicode(uint virtualKey, uint scanCode, byte[] keyState, [Out] char[] buffer, int size, uint flags);

    [DllImport("user32", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(int exStyle, string cls, string name, int style, int x, int y, int w, int h,
        IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);

    [DllImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr hwnd);

    [DllImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr hwnd);

    [DllImport("user32")]
    private static extern IntPtr SetFocus(IntPtr hwnd);

    [DllImport("user32")]
    private static extern IntPtr GetFocus();

    [DllImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsChild(IntPtr parent, IntPtr child);

    [DllImport("user32")]
    private static extern IntPtr DispatchMessage(ref MSG msg);

    [DllImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TranslateMessage(ref MSG msg);
}

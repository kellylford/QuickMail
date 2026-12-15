using System;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using QuickMail.Controls;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Services;

using TheIdeaPlace.Editor;

namespace QuickMail.Views;

// The Plain Text and Markdown body, behind IEditorText (#1099). With "Use the new message
// editor" off it is the WPF EditorTextBox the window has always had (BodyBox). With it on, BodyBox
// stays collapsed and unbound and a hosted WinUI editor takes its place in the same grid cell.
// HTML mode is RichBodyBox either way.
public partial class ComposeWindow
{
    private IEditorText _plainBody = null!; // set by InitializePlainBody, in the constructor
    // The editor, when this window uses the new one: one control that holds the plain editor
    // (Plain Text and Markdown) and the formatted one (HTML), and shows the one in use.
    private EditorControl? _editorControl;

    /// <summary>The new plain editor, when this window uses the new editor.</summary>
    private WinUiEditorHost? _newEditor => _editorControl?.PlainEditor;

    // The hosted editor's text as it was when it and the view model last agreed. The editor
    // reports its text in its own form (line breaks as "\r\n", whatever else the control changes
    // on the way in), so "has the user edited it" is asked against this, never against Body.
    private string _syncedBody = string.Empty;

    // The font the current mode asked for, kept so a theme or text-size change can reapply it.
    private FontFamily? _plainBodyFont;

    // One spell checker for the process: creating Windows' is a COM activation.
    private static WindowsSpellChecker? s_windowsSpeller;

    /// <summary>
    /// The editor the text commands work on: the Plain Text and Markdown editor, or, in HTML mode
    /// with the hosted rich editor in use, that one (for spelling and Alt+1/2/3, which work on
    /// text and positions and so are the same code in every mode).
    /// </summary>
    private IEditorText PlainBody =>
        _vm.CurrentMode == ComposeMode.Html && _newRich != null ? _newRich : _plainBody;

    /// <summary>The plain editor as an element, for focus moves.</summary>
    private UIElement PlainBodyElement => (UIElement?)_newEditor ?? BodyBox;

    /// <summary>True when this window's plain body is the hosted WinUI editor.</summary>
    internal bool UsesNewEditor => _newEditor != null;

    /// <summary>
    /// False keeps every compose window on the WPF editors whatever the setting says. The test
    /// assembly turns it off for the whole run: its compose tests drive BodyBox and RichBodyBox
    /// by name, which the setting-off path still is, and a test host is no place to start WinUI.
    /// Tests of the new editor turn it on for themselves.
    /// </summary>
    internal static bool NewEditorAllowed { get; set; } = true;

    private void InitializePlainBody(ConfigModel config)
    {
        WireEditMenuToNewEditor();
        // What this window actually gets goes on record for bug reports: the setting can change
        // while the window is open, and the new editor may fail to start.
        bool wanted = NewEditorAllowed && config.UseNewEditor;
        if (wanted && TryCreateNewEditor())
        {
            MessageEditorStatus.NoteMessageOpened(settingOn: true, usesNewEditor: true);
            return;
        }
        MessageEditorStatus.NoteMessageOpened(settingOn: wanted, usesNewEditor: false);

        _plainBody = new WpfTextEditor(BodyBox);
        BodyBox.SelectionChanged += BodyBox_SelectionChanged;
    }

    /// <summary>
    /// Puts the hosted WinUI editor in BodyBox's place. If WinUI cannot start (a damaged install,
    /// a missing runtime file), the window falls back to the WPF editor and says so in the log:
    /// a compose window with no body is never acceptable.
    /// </summary>
    private bool TryCreateNewEditor()
    {
        EditorControl control;
        WinUiEditorHost host;
        try
        {
            s_windowsSpeller ??= new WindowsSpellChecker();
            var speller = s_windowsSpeller;
            control = new EditorControl("Message body", () => new PlainTextSpelling(speller, IsKnownWord),
                src => ResolveEditorImage(src) as System.Windows.Media.Imaging.BitmapSource)
            {
                Margin = BodyBox.Margin,
                VerticalAlignment = VerticalAlignment.Stretch,
                EditorTabIndex = BodyBox.TabIndex,
                // This window's commands have their keys in its own registry, where a user can
                // change them; and it has the older editors to fall back to if this one fails.
                HandlesDefaultKeys = false,
                OwnerHandlesHostingFailure = true,
                // Every kind of paragraph is reported as the caret moves into it, and a heading
                // only when the kind changes: what this window has always announced. These are
                // the editor's defaults, said here so that a change to them is a change here.
                ReportedStructure = EditorStructure.All,
                HeadingReports = EditorHeadingReports.WhenKindChanges,
            };
            host = control.PlainEditor;
            host.SetText(_vm.Body);
            _syncedBody = host.Text;
            LogService.Debug($"New editor: body of {_vm.Body.Length} characters loaded as {_syncedBody.Length}.");
        }
#pragma warning disable CA1031 // any failure to start WinUI must fall back to the WPF editor, whatever it throws
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogService.Log("The new message editor could not start; using the standard editor", ex);
            return false;
        }

        // BodyBox stays in the tree, collapsed and unbound, so nothing that names it breaks.
        BindingOperations.ClearBinding(BodyBox, TextBox.TextProperty);
        BodyBox.Visibility = Visibility.Collapsed;
        Grid.SetRow(control, Grid.GetRow(BodyBox));
        BodyEditorGrid.Children.Add(control);

        _editorControl = control;
        _plainBody = host;
        // What the editor reports for a command or a key, and that it changed the message.
        // Insert Link asks with this window's own dialog, opened the one way a modal is opened
        // here (#1123).
        control.LinkDialog = selected =>
        {
            var dialog = new InsertLinkDialog(selected) { Owner = this };
            return SafeModal.ShowDialog(dialog) == true ? new EditorLink(dialog.DisplayText, dialog.Url) : null;
        };
        control.Said += OnEditorSaid;
        control.Edited += (_, _) => OnEditorEdited();

        // The two-way binding BodyBox had, by hand.
        host.TextChanged += OnNewEditorTextChanged;
        _vm.PropertyChanged += OnViewModelBodyChanged;
        host.SelectionChanged += OnNewEditorSelectionChanged;
        host.PreviewKeyDown += BodyBox_PreviewKeyDown; // Alt+1/2/3 only: other keys come through KeyRouter
        host.KeyRouter = (key, modifiers) => RouteBodyKey(host, key, modifiers);
        host.FocusStrayed = FocusActiveEditor;
        host.AltCombinationUsed = () => _suppressNextMenuActivation = true;
        host.KeyFailed = OnBodyKeyFailed;
        host.TabPressed = HandleBodyTab;
        host.FilesDropped += OnNewEditorFilesDropped;
        host.HostingFailed += OnNewEditorHostingFailed;
        host.ContextMenuItemsRequested = NewEditorSpellingMenuItems;
        // Windows' wavy underlines stay off for now. In this control they come with Windows'
        // autocorrect ("recieve" became "receive" as it was typed, with nothing said), and the two
        // cannot be had apart. QuickMail's own spelling announcements, Next Misspelling and Check
        // Spelling ask Windows' spell checker directly and do not need the underlines. Whether to
        // turn them on is an open question for the experiment (#1099).
        // Set on the control, which gives it to the formatted editor too when that is made.
        control.ShowsWindowsSpelling = false;

        ApplyNewEditorTheme();
        // After the window's own key handlers (wired in XAML), so those still go first.
        PreviewKeyDown += HostedFocus_PreviewKeyDown;
        _registry.BindingsChanged += OnBindingsChangedRefreshNewEditor;
        if (_themeService != null)
            _themeService.ThemeChanged += OnThemeChangedRefreshNewEditor;
        Closed += (_, _) => ReleaseNewEditor();
        return true;
    }

    /// <summary>
    /// The window has closed: drop every subscription that points at the hosted editor and release
    /// its island. WPF would not dispose it until QuickMail exits.
    /// </summary>
    private void ReleaseNewEditor()
    {
        _vm.PropertyChanged -= OnViewModelBodyChanged;
        PreviewKeyDown -= HostedFocus_PreviewKeyDown;
        _registry.BindingsChanged -= OnBindingsChangedRefreshNewEditor;
        if (_themeService != null)
            _themeService.ThemeChanged -= OnThemeChangedRefreshNewEditor;
        if (_newEditor is { } host) host.PreviewKeyDown -= BodyBox_PreviewKeyDown;
        if (_newRich is { } rich) rich.PreviewKeyDown -= BodyBox_PreviewKeyDown;
        _editorControl?.Close();   // clears both editors' own events and disposes their islands
    }

    // Words the user chose Ignore All for in this message.
    private readonly System.Collections.Generic.HashSet<string> _ignoredWords = new(StringComparer.Ordinal);

    /// <summary>A word the hosted editors do not count as misspelled: in the custom dictionary, or ignored in this message.</summary>
    private bool IsKnownWord(string word) =>
        _ignoredWords.Contains(word) || _customDictionary?.Contains(word) == true;

    /// <summary>
    /// What the hosted editor's context menu offers above Cut, Copy and Paste when the caret is
    /// on a misspelled word: the suggestions, Ignore All, and Add to Dictionary. The WPF editors
    /// get the first two from WPF's own menu.
    /// </summary>
    private System.Collections.Generic.List<(string Text, Action Run)> NewEditorSpellingMenuItems()
    {
        var items = new System.Collections.Generic.List<(string Text, Action Run)>();
        // As the announcements: nothing while "Check spelling as I type" is off and no check has been asked for.
        if (!_spellCheckEnabled && !_checkSpellingAsYouType) return items;
        var editor = PlainBody;
        var text = editor.Text;
        if (text.Length == 0) return items;

        // The caret may sit just past the word's last letter.
        int caret = Math.Min(editor.CaretIndex, text.Length - 1);
        int start = editor.GetSpellingErrorStart(caret);
        int probe = caret;
        if (start < 0 && caret > 0)
        {
            probe = caret - 1;
            start = editor.GetSpellingErrorStart(probe);
        }
        if (start < 0 || SpellScan.IsInAddress(text, start)) return items;
        int length = editor.GetSpellingErrorLength(probe);
        if (length <= 0 || start + length > text.Length) return items;
        var word = text.Substring(start, length);

        foreach (var suggestion in (editor.GetSpellingSuggestions(probe) ?? Array.Empty<string>()).Take(5))
            items.Add((suggestion, () => ReplaceMisspellingFromMenu(start, word, suggestion)));
        items.Add(("Ignore All", () => _ignoredWords.Add(word)));
        if (_customDictionary != null)
            items.Add(("Add to Dictionary", () => _customDictionary.AddWord(word)));
        return items;
    }

    private void ReplaceMisspellingFromMenu(int start, string word, string replacement)
    {
        var editor = PlainBody;
        var text = editor.Text;
        // The menu was open a while; only replace what is still there.
        if (start + word.Length > text.Length || !text.AsSpan(start, word.Length).SequenceEqual(word)) return;
        var wasSuppressed = _suppressSpellingAnnouncement;
        _suppressSpellingAnnouncement = true;
        try
        {
            editor.Select(start, word.Length);
            editor.SelectedText = replacement;
            editor.Select(start + replacement.Length, 0);
        }
        finally { _suppressSpellingAnnouncement = wasSuppressed; }
        ClearSpellingContext();
        if (_vm.CurrentMode == ComposeMode.Html && NewRich != null) _vm.MarkBodyDirty();
        AccessibilityHelper.Announce(this, $"Replaced with {replacement}.", category: AnnouncementCategory.Result);
    }

    private void OnNewEditorSelectionChanged(object? sender, EventArgs e) =>
        BodyBox_SelectionChanged(sender ?? this, new RoutedEventArgs());

    private async void OnNewEditorFilesDropped(System.Collections.Generic.IReadOnlyList<string> files) =>
        await TakeFilesIntoBodyAsync(files.ToList());

    /// <summary>
    /// The editor's text changed. WinUI raises this after the fact, from its own queue, so no flag
    /// can be held across the call that caused it: the text is compared with what was last agreed.
    /// </summary>
    private void OnNewEditorTextChanged(object? sender, EventArgs e) => FlushNewEditorBody();

    /// <summary>
    /// Writes the hosted editor's text to the view model now, if the user has changed it. Called
    /// when the editor reports a change, and before anything that reads the body (a key that may
    /// be a command, closing, an auto-save), because the editor's own report can still be queued.
    /// </summary>
    private void FlushNewEditorBody()
    {
        FlushNewRichDirty();
        if (_newEditor == null) return;
        var text = _newEditor.Text;
        if (string.Equals(text, _syncedBody, StringComparison.Ordinal)) return;
        _syncedBody = text;
        _vm.Body = text;
    }

    private void OnViewModelBodyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(_vm.Body) || _newEditor == null) return;
        // Our own write coming back, or the same text the editor already shows.
        if (string.Equals(_vm.Body, _syncedBody, StringComparison.Ordinal)) return;
        if (string.Equals(NormalizeLineBreaks(_vm.Body), _newEditor.Text, StringComparison.Ordinal))
        {
            _syncedBody = _newEditor.Text;
            return;
        }
        _newEditor.SetText(_vm.Body);
        _syncedBody = _newEditor.Text;
    }

    /// <summary>
    /// The Edit menu's Undo, Redo, Cut, Copy, Paste and Select All are WPF's own editing commands.
    /// WPF routes them to the focused element and enables each item only if something answers. The
    /// new editor is not a WPF text control, so nothing answered: with the caret in the body all six
    /// items were unavailable and choosing one did nothing (found by a keyboard case, #1124). The
    /// window answers for it here and passes each on as the key it stands for. In To, Subject and
    /// the previous editors the text box answers first, as before.
    /// </summary>
    private void WireEditMenuToNewEditor()
    {
        void Bind(System.Windows.Input.RoutedUICommand command, System.Windows.Input.Key key)
        {
            CommandBindings.Add(new System.Windows.Input.CommandBinding(command,
                (_, e) =>
                {
                    if (e.OriginalSource is not WinUiEditorHost host) return;
                    e.Handled = true;
                    host.PerformKey(key, System.Windows.Input.ModifierKeys.Control);
                    host.Focus();
                },
                (_, e) =>
                {
                    if (e.OriginalSource is not WinUiEditorHost) return;
                    e.CanExecute = true;
                    e.Handled = true;
                }));
        }
        Bind(System.Windows.Input.ApplicationCommands.Undo, System.Windows.Input.Key.Z);
        Bind(System.Windows.Input.ApplicationCommands.Redo, System.Windows.Input.Key.Y);
        Bind(System.Windows.Input.ApplicationCommands.Cut, System.Windows.Input.Key.X);
        Bind(System.Windows.Input.ApplicationCommands.Copy, System.Windows.Input.Key.C);
        Bind(System.Windows.Input.ApplicationCommands.Paste, System.Windows.Input.Key.V);
        Bind(System.Windows.Input.ApplicationCommands.SelectAll, System.Windows.Input.Key.A);
    }

    /// <summary>
    /// Asked once the window has a handle and before its first layout: will Windows create the
    /// child window the new editor sits in? If not, the previous editor goes back now. Left to
    /// layout, the failure is thrown out of <c>Show()</c> and the message window never opens.
    /// </summary>
    private void CheckNewEditorCanBeHosted()
    {
        if (_newEditor == null) return;
        var window = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (!WinUiEditorHost.CanHostIn(window))
            OnNewEditorHostingFailed(new WinUiEditorHost.ContainerFailedException());
    }

    /// <summary>
    /// The island could not be created at the window's first layout. Put the WPF editor back with
    /// the text the view model holds, so the window still has a body.
    /// </summary>
    private void OnNewEditorHostingFailed(Exception ex)
    {
        LogService.Log("The new message editor could not be hosted; using the standard editor", ex);
        if (_newEditor is not { } host) return;
        MessageEditorStatus.NoteFellBack();
        bool hadFocus = host.HasFocus;
        // Releasing closes the rich editor too; put HTML mode back on the WPF editor first, or
        // it would be left with an editor that has been closed.
        if (_newRich != null) OnNewRichHostingFailed(ex);
        ReleaseNewEditor();
        if (_editorControl is { } control) BodyEditorGrid.Children.Remove(control);
        _editorControl = null;
        _newRichWired = false;

        _plainBody = new WpfTextEditor(BodyBox);
        BodyBox.SetBinding(TextBox.TextProperty,
            new Binding(nameof(_vm.Body)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        BodyBox.SelectionChanged += BodyBox_SelectionChanged;
        BodyBox.Visibility = _vm.CurrentMode == ComposeMode.Html ? Visibility.Collapsed : Visibility.Visible;
        if (_plainBodyFont != null) BodyBox.FontFamily = _plainBodyFont;
        if (hadFocus) BodyBox.Focus();
    }

    /// <summary>Every line break as "\r\n", which is how the hosted editor reports its text.</summary>
    internal static string NormalizeLineBreaks(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        if (text.IndexOfAny(LineBreakChars) < 0) return text;
        return text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n')
                   .Replace("\n", "\r\n", StringComparison.Ordinal);
    }

    private static readonly char[] LineBreakChars = { '\r', '\n' };

    private void OnThemeChangedRefreshNewEditor(object? sender, EventArgs e) => ApplyNewEditorTheme();

    private void OnBindingsChangedRefreshNewEditor(object? sender, EventArgs e)
    {
        if (_editorControl is { } control) control.AcceleratorKey = _registry.GetGestureText("compose.focusBody");
    }

    /// <summary>Gives the hosted editor the colors and font BodyBox's style would have had.</summary>
    private void ApplyNewEditorTheme()
    {
        if (_editorControl is not { } control) return;
        Color Token(string key, Color fallback) =>
            TryFindResource(key) is SolidColorBrush brush ? brush.Color : fallback;

        // The control keeps these and gives them to both of its editors, the formatted one too
        // when it is made later.
        control.SetColors(
            Token("Theme.InputBackground", SystemColors.WindowColor),
            Token("Theme.TextPrimary", SystemColors.WindowTextColor),
            Token("Theme.InputBorder", SystemColors.ActiveBorderColor),
            Token("Theme.Accent", SystemColors.HighlightColor));
        control.AcceleratorKey = _registry.GetGestureText("compose.focusBody");
        // BodyBox is collapsed but still in the tree, so its inherited font size is the theme's.
        control.EditorFontSize = BodyBox.FontSize;
        control.PlainFontFamily = (_plainBodyFont ?? BodyBox.FontFamily).Source;
        // As the WPF rich editor's document: Segoe UI at the body size.
        control.FormattedFontFamily = "Segoe UI";
    }

    /// <summary>Shows the plain editor in Plain Text and Markdown, and hides it in HTML mode.</summary>
    /// <summary>
    /// Shows the body editor for the current format and hides the rest. With the new editor, its
    /// control shows whichever of its two editors is in use, so only the control itself is shown
    /// or hidden here: hidden when HTML has fallen back to the older rich editor.
    /// </summary>
    private void SyncEditorVisibility()
    {
        bool html = _vm.CurrentMode == ComposeMode.Html;
        bool olderRich = html && _newRich == null;
        RichBodyBox.Visibility = olderRich ? Visibility.Visible : Visibility.Collapsed;
        if (_editorControl != null) _editorControl.Visibility = olderRich ? Visibility.Collapsed : Visibility.Visible;
        else BodyBox.Visibility = html ? Visibility.Collapsed : Visibility.Visible;
    }

    private void SetPlainBodyFont(FontFamily family)
    {
        _plainBodyFont = family;
        if (_editorControl is { } control && _newEditor != null) control.PlainFontFamily = family.Source;
        else BodyBox.FontFamily = family;
    }
}

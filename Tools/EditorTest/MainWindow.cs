using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using TheIdeaPlace.Editor;

namespace EditorTest;

/// <summary>
/// The test app's one document window: a Title field, the editor, and a status box, under a menu
/// bar that holds every command with its key.
///
/// <para>What is here is the app's side of the line: menus, files, the window's title, where
/// focus goes with F6. What the editor does is the editor's. This first version reaches into the
/// editor's internals for formatting commands and for moving text between its two forms, because
/// the editor has no public surface yet; each such place is marked "editor surface" and goes away
/// as that surface is designed (#1124 step 4 onward).</para>
///
/// <para>Nothing is announced by this app. A command's result is written to the status box,
/// which is an ordinary read-only text box: F6 reaches it, and a screen reader reads it like any
/// other. Whether and how the editor should announce anything is a design question still open.</para>
/// </summary>
internal sealed class MainWindow : Window
{
    private sealed record Command(string Menu, string Title, Key Key, ModifierKeys Modifiers, Action Run,
        Func<bool>? Available = null, bool MenuOnly = false, bool SeparatorBefore = false);

    private readonly List<Command> _commands = new();
    private readonly TextBox _title = new() { MinWidth = 300 };
    private readonly TextBox _status = new() { IsReadOnly = true, IsTabStop = true, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(4, 2, 4, 2) };
    private readonly EditorControl _editor = new("Document body");
    private string? _path;
    private StockWindow? _stock;

    private bool Formatted => _editor.Format == EditorFormat.Formatted;

    public MainWindow()
    {
        Width = 900;
        Height = 640;

        _editor.KeyRouter = (key, modifiers) => HandleKey(key, modifiers, fromEditor: true);
        _editor.KeyFailed = ex => SetStatus($"That did not work: {ex.GetType().Name}: {ex.Message}");
        DefineCommands();

        var titleLabel = new Label { Content = "_Title:", Target = _title, VerticalAlignment = VerticalAlignment.Center };
        var titleRow = new DockPanel { Margin = new Thickness(6) };
        DockPanel.SetDock(titleLabel, Dock.Left);
        titleRow.Children.Add(titleLabel);
        titleRow.Children.Add(_title);
        // A Label's Target gives the field its access key, not its name: the name comes from
        // LabeledBy. Without it the Title field had no name at all (found in the first VM run).
        AutomationProperties.SetLabeledBy(_title, titleLabel);
        AutomationProperties.SetName(_status, "Status");
        AutomationProperties.SetAutomationId(_status, "StatusBox");
        AutomationProperties.SetAutomationId(_title, "TitleBox");

        // Tab order is the order on screen: Title, the document, Status. Left to the order the
        // controls were added in, Status came before the document, because a DockPanel has to be
        // given its bottom child before the one that fills the rest (found in the first VM run).
        KeyboardNavigation.SetTabIndex(_title, 0);
        _editor.EditorTabIndex = 1;
        KeyboardNavigation.SetTabIndex(_status, 2);

        var layout = new DockPanel();
        var menu = BuildMenu();
        DockPanel.SetDock(menu, Dock.Top);
        DockPanel.SetDock(titleRow, Dock.Top);
        DockPanel.SetDock(_status, Dock.Bottom);
        layout.Children.Add(menu);
        layout.Children.Add(titleRow);
        layout.Children.Add(_status);
        layout.Children.Add(_editor);
        Content = layout;

        PreviewKeyDown += (_, e) =>
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (HandleKey(key, Keyboard.Modifiers, fromEditor: false)) e.Handled = true;
        };
        // The window opens with the caret in the document. Asked for at Loaded, WPF then gave focus
        // to the first control, the Title field; ContentRendered comes after that.
        ContentRendered += (_, _) => _editor.FocusEditor();
        UpdateTitle();
        SetStatus("Ready.");
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        if (!EditorControl.CanHostIn(new WindowInteropHelper(this).Handle))
        {
            MessageBox.Show("Windows would not create the editor's window.", "Editor Test", MessageBoxButton.OK, MessageBoxImage.Error);
            Close();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _editor.Close();
        base.OnClosed(e);
    }

    // ── The editor ───────────────────────────────────────────────────────────

    /// <summary>
    /// Shows the plain or the formatted editor. The control carries the text across as plain
    /// paragraphs; carrying formatting across is the editor's work still to come.
    /// </summary>
    private void SetFormatted(bool formatted)
    {
        if (formatted == Formatted) { _editor.FocusEditor(); return; }
        _editor.Show(formatted ? EditorFormat.Formatted : EditorFormat.PlainText);
        UpdateTitle();
        SetStatus(formatted ? "Formatted (HTML)." : "Plain Text.");
    }

    // ── Commands ─────────────────────────────────────────────────────────────

    private void DefineCommands()
    {
        const ModifierKeys C = ModifierKeys.Control, S = ModifierKeys.Shift, A = ModifierKeys.Alt;
        bool Rich() => _editor.FormattedDocument != null;
        void Add(string menu, string title, Key key, ModifierKeys modifiers, Action run,
            Func<bool>? available = null, bool menuOnly = false, bool separatorBefore = false) =>
            _commands.Add(new Command(menu, title, key, modifiers, run, available, menuOnly, separatorBefore));

        Add("_File", "_New", Key.N, C, NewDocument);
        Add("_File", "_Open…", Key.O, C, OpenDocument);
        Add("_File", "_Save", Key.S, C, () => SaveDocument(saveAs: false));
        Add("_File", "Save _As…", Key.S, C | S, () => SaveDocument(saveAs: true));
        Add("_File", "E_xit", Key.F4, A, Close, menuOnly: true, separatorBefore: true);

        // The keys are the editor's own; the menu items stand for them (PerformKey).
        Add("_Edit", "_Undo", Key.Z, C, () => _editor.PerformKey(Key.Z, C), menuOnly: true);
        Add("_Edit", "_Redo", Key.Y, C, () => _editor.PerformKey(Key.Y, C), menuOnly: true);
        Add("_Edit", "Cu_t", Key.X, C, () => _editor.PerformKey(Key.X, C), menuOnly: true, separatorBefore: true);
        Add("_Edit", "_Copy", Key.C, C, () => _editor.PerformKey(Key.C, C), menuOnly: true);
        Add("_Edit", "_Paste", Key.V, C, () => _editor.PerformKey(Key.V, C), menuOnly: true);
        Add("_Edit", "Select _All", Key.A, C, () => _editor.PerformKey(Key.A, C), menuOnly: true);

        Add("_View", "_Plain Text", Key.D1, C | S, () => SetFormatted(false));
        Add("_View", "_Formatted (HTML)", Key.D3, C | S, () => SetFormatted(true));
        Add("_View", "_Stock Windows Editor Control", Key.K, C | S, OpenStockWindow, separatorBefore: true);

        // Editor surface: these call the editor's document directly. They become editor commands.
        Add("F_ormat", "_Bold", Key.B, C, () => Result("Bold", _editor.FormattedDocument!.ToggleBold()), Rich);
        Add("F_ormat", "_Italic", Key.I, C, () => Result("Italic", _editor.FormattedDocument!.ToggleItalic()), Rich);
        Add("F_ormat", "_Underline", Key.U, C, () => Result("Underline", _editor.FormattedDocument!.ToggleUnderline()), Rich);
        Add("F_ormat", "Heading _1", Key.D1, C | A, () => Heading(1), Rich, separatorBefore: true);
        Add("F_ormat", "Heading _2", Key.D2, C | A, () => Heading(2), Rich);
        Add("F_ormat", "Heading _3", Key.D3, C | A, () => Heading(3), Rich);
        Add("F_ormat", "_Normal Text", Key.D0, C | A, () => { _editor.FormattedDocument!.SetNormal(); SetStatus("Normal text."); }, Rich);
        Add("F_ormat", "Bulleted _List", Key.D8, C | S, () => Result("Bulleted list", _editor.FormattedDocument!.ToggleList(ordered: false)), Rich, separatorBefore: true);
        Add("F_ormat", "Nu_mbered List", Key.D7, C | S, () => Result("Numbered list", _editor.FormattedDocument!.ToggleList(ordered: true)), Rich);
        Add("F_ormat", "_Quote", Key.D9, C | S, () =>
        {
            var (depth, off) = _editor.FormattedDocument!.ToggleQuote();
            SetStatus(off ? "Quote off." : $"Quote, level {depth}.");
        }, Rich);

        Add("_Insert", "_Sample Document", Key.D, C | S, InsertSample);

        Add("_Help", "_Keys", Key.F1, ModifierKeys.None, ShowKeys);
    }

    private void Result(string what, bool on) => SetStatus($"{what} {(on ? "on" : "off")}.");

    private void Heading(int level) => SetStatus(_editor.FormattedDocument!.ToggleHeading(level) ? $"Heading {level}." : "Normal text.");

    private Menu BuildMenu()
    {
        // A menu bar is reached with Alt or F10, never with Tab. WPF puts it in the Tab order unless
        // told not to.
        var menu = new Menu { IsTabStop = false };
        KeyboardNavigation.SetTabNavigation(menu, KeyboardNavigationMode.None);
        foreach (var group in _commands.GroupBy(c => c.Menu))
        {
            var top = new MenuItem { Header = group.Key };
            foreach (var command in group)
            {
                if (command.SeparatorBefore) top.Items.Add(new Separator());
                var item = new MenuItem { Header = command.Title, InputGestureText = Gesture(command) };
                // InputGestureText is only drawn; the accelerator key is what is reported.
                AutomationProperties.SetAcceleratorKey(item, Gesture(command));
                item.Click += (_, _) => Run(command, fromMenu: true);
                top.Items.Add(item);
            }
            // Items are never turned off. WPF's arrow keys skip a disabled menu item, unlike a
            // standard Windows menu, so the Format menu in Plain Text opened with nothing that could
            // be reached (Kelly, 2026-11-29). A command that does not apply says so in the status
            // box when it is chosen (Run).
            menu.Items.Add(top);
        }
        return menu;
    }

    private static string Gesture(Command c)
    {
        var sb = new StringBuilder();
        if ((c.Modifiers & ModifierKeys.Control) != 0) sb.Append("Ctrl+");
        if ((c.Modifiers & ModifierKeys.Alt) != 0) sb.Append("Alt+");
        if ((c.Modifiers & ModifierKeys.Shift) != 0) sb.Append("Shift+");
        string key = c.Key switch
        {
            >= Key.D0 and <= Key.D9 => ((int)(c.Key - Key.D0)).ToString(System.Globalization.CultureInfo.InvariantCulture),
            _ => c.Key.ToString(),
        };
        return sb.Append(key).ToString();
    }

    private void Run(Command command, bool fromMenu)
    {
        if (command.Available?.Invoke() == false)
        {
            SetStatus($"{command.Title.Replace("_", string.Empty, StringComparison.Ordinal)} is for the formatted editor (View, Formatted).");
            return;
        }
        command.Run();
        // A menu leaves WPF's focus on the editor's host; the editor has to be given the keyboard.
        if (fromMenu && IsVisible && command.Menu is "_Edit" or "F_ormat" or "_Insert") _editor.FocusEditor();
    }

    /// <summary>
    /// A key for the app. From the editor it arrives through the editor's key router, before the
    /// editor acts on it; from the rest of the window it arrives as a WPF key event.
    /// </summary>
    private bool HandleKey(Key key, ModifierKeys modifiers, bool fromEditor)
    {
        if (key == Key.F6 && (modifiers == ModifierKeys.None || modifiers == ModifierKeys.Shift))
        {
            CyclePane(back: modifiers == ModifierKeys.Shift);
            return true;
        }
        var command = _commands.FirstOrDefault(c => !c.MenuOnly && c.Key == key && c.Modifiers == modifiers);
        if (command == null) return false;
        Run(command, fromMenu: false);
        return true;
    }

    private void CyclePane(bool back)
    {
        int at = _title.IsKeyboardFocusWithin ? 0 : _status.IsKeyboardFocusWithin ? 2 : 1;
        at = (at + (back ? 2 : 1)) % 3;
        if (at == 0) _title.Focus();
        else if (at == 2) _status.Focus();
        else _editor.FocusEditor();
    }

    // ── Files ────────────────────────────────────────────────────────────────

    private void NewDocument()
    {
        _path = null;
        _title.Text = string.Empty;
        SetFormatted(false);
        _editor.Text = string.Empty;
        UpdateTitle();
        SetStatus("New document.");
        _editor.FocusEditor();
    }

    private void OpenDocument()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Text and Markdown (*.txt;*.md)|*.txt;*.md|All files (*.*)|*.*" };
        if (dialog.ShowDialog(this) != true) { _editor.FocusEditor(); return; }
        try
        {
            string text = File.ReadAllText(dialog.FileName);
            SetFormatted(false);
            _editor.Text = text;
            _path = dialog.FileName;
            UpdateTitle();
            SetStatus($"Opened {Path.GetFileName(_path)}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetStatus($"Could not open the file: {ex.Message}");
        }
        _editor.FocusEditor();
    }

    private void SaveDocument(bool saveAs)
    {
        if (saveAs || _path == null)
        {
            var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "Text (*.txt)|*.txt|Markdown (*.md)|*.md", FileName = _path ?? "Untitled.txt" };
            if (dialog.ShowDialog(this) != true) { _editor.FocusEditor(); return; }
            _path = dialog.FileName;
        }
        try
        {
            // The text only, in either form: the editor has no way yet to hand back HTML or Markdown.
            File.WriteAllText(_path, _editor.Text, new UTF8Encoding(false));
            UpdateTitle();
            SetStatus($"Saved {Path.GetFileName(_path)}" + (Formatted ? " as plain text; formatting is not saved yet." : "."));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetStatus($"Could not save the file: {ex.Message}");
        }
        _editor.FocusEditor();
    }

    // ── Sample content ───────────────────────────────────────────────────────

    /// <summary>
    /// A document with one of everything the formatted editor holds, built from the editor's own
    /// model: for trying the keys in each kind of paragraph and for reading what is exposed.
    /// </summary>
    private void InsertSample()
    {
        SetFormatted(true);
        static RichParagraph P(string text, Action<RichParagraph>? shape = null)
        {
            var p = new RichParagraph();
            p.Runs.Add(new RichRun(text));
            shape?.Invoke(p);
            return p;
        }
        var withLink = new RichParagraph();
        withLink.Runs.Add(new RichRun("Normal paragraph with a mispeled word, "));
        withLink.Runs.Add(new RichRun("bold text", Bold: true));
        withLink.Runs.Add(new RichRun(" and a "));
        withLink.Runs.Add(new RichRun("link", Link: "https://example.com"));
        withLink.Runs.Add(new RichRun("."));
        var paragraphs = new List<RichParagraph>
        {
            P("Heading two", p => p.Heading = 2),
            withLink,
            P("bullet one", p => p.List = RichListKind.Bullet),
            P("bullet two", p => p.List = RichListKind.Bullet),
            P("numbered one", p => p.List = RichListKind.Numbered),
            P("quoted text", p => p.QuoteDepth = 1),
            P("code line", p => p.Pre = true),
            P("Name", p => { p.Table = 0; p.Row = 0; p.HeaderCell = true; }),
            P("Size", p => { p.Table = 0; p.Row = 0; p.HeaderCell = true; }),
            P("One", p => { p.Table = 0; p.Row = 1; }),
            P("12", p => { p.Table = 0; p.Row = 1; }),
            P("After the table."),
        };
        _editor.FormattedDocument!.Load(paragraphs);
        SetStatus("Sample document loaded.");
    }

    // ── Windows ──────────────────────────────────────────────────────────────

    public void OpenStockWindow()
    {
        if (_stock is { IsLoaded: true }) { _stock.Activate(); return; }
        _stock = new StockWindow { Owner = null };
        _stock.Show();
    }

    private void ShowKeys()
    {
        var text = new StringBuilder();
        foreach (var group in _commands.GroupBy(c => c.Menu))
        {
            text.AppendLine(group.Key.Replace("_", string.Empty, StringComparison.Ordinal));
            foreach (var c in group)
                text.AppendLine($"  {c.Title.Replace("_", string.Empty, StringComparison.Ordinal).TrimEnd('…')}: {Gesture(c)}");
        }
        text.AppendLine("Panes");
        text.AppendLine("  Next pane: F6");
        text.AppendLine("  Previous pane: Shift+F6");
        var box = new TextBox { Text = text.ToString(), IsReadOnly = true, AcceptsReturn = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        AutomationProperties.SetName(box, "Keys");
        var window = new Window { Title = "Keys - Editor Test", Width = 420, Height = 520, Content = box, Owner = this };
        window.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) window.Close(); };
        window.Loaded += (_, _) => box.Focus();
        window.Closed += (_, _) => _editor.FocusEditor();
        window.Show();
    }

    private void UpdateTitle()
    {
        string name = _path == null ? "Untitled" : Path.GetFileName(_path);
        // The format's name between hyphens, as QuickMail's message window has it: the keyboard
        // tests read the format from the title.
        Title = $"{name} - {(Formatted ? "HTML" : "Plain Text")} - Editor Test";
    }

    private void SetStatus(string text) => _status.Text = text;
}

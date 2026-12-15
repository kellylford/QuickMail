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
/// <para>As it starts, this app announces one thing, and only when asked: Format, Announce
/// Formatting. Everything else, a command's result included, is written to the status box,
/// which is an ordinary read-only text box: F6 reaches it, and a screen reader reads it like
/// any other. With View, Announce Editor Reports checked, the editor's own announcer
/// (<see cref="EditorAnnouncer"/>) also passes each message to assistive technology as a
/// notification, the way an app with no announcements of its own would have it done.</para>
/// </summary>
internal sealed class MainWindow : Window
{
    /// <summary>When a window asks the editor to take the keyboard as it opens.</summary>
    internal enum KeyboardAtStart
    {
        /// <summary>Once the window has drawn itself, when the editor can take it at once. What the app's own window does.</summary>
        WhenRendered,

        /// <summary>In the constructor, before the window is shown: the editor is owed the keyboard and takes it when the window opens.</summary>
        BeforeShown,

        /// <summary>As <see cref="BeforeShown"/>, with the Title field given focus first.</summary>
        TitleThenDocumentBeforeShown,
    }

    private sealed record Command(string Menu, string Title, Key Key, ModifierKeys Modifiers, Action Run,
        Func<bool>? Available = null, bool MenuOnly = false, bool SeparatorBefore = false, bool BackToEditorAfterMenu = false,
        Func<bool>? Checked = null);

    private readonly List<Command> _commands = new();
    private readonly TextBox _title = new() { MinWidth = 300 };
    private readonly TextBox _status = new() { IsReadOnly = true, IsTabStop = true, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(4, 2, 4, 2) };
    private readonly EditorControl _editor = new("Document body") { PictureSource = SamplePicture, PlainFontFamily = "Consolas", FormattedFontFamily = "Segoe UI" };
    private string? _path;
    private readonly string _untitled;
    private StockWindow? _stock;
    private bool _modified;
    private string _cleanText = string.Empty;

    private bool Formatted => _editor.Format == EditorFormat.Formatted;

    /// <param name="keyboard">When the editor is asked to take the keyboard as the window opens.</param>
    /// <param name="untitled">What a document with no file is called in the title: a second window has its own, so the two can be told apart.</param>
    public MainWindow(KeyboardAtStart keyboard = KeyboardAtStart.WhenRendered, string untitled = "Untitled")
    {
        _untitled = untitled;
        Width = 900;
        Height = 640;

        _editor.KeyRouter = (key, modifiers) => HandleKey(key, modifiers, fromEditor: true);
        // The title carries a star while the text has changed since it was new, opened or saved.
        // The editor reports a change a moment after it, so "changed" is decided by comparing
        // with the text as it was when new, opened or saved, not by counting reports.
        _editor.TextChanged += (_, _) =>
        {
            bool modified = !string.Equals(_editor.Text, _cleanText, StringComparison.Ordinal);
            if (modified == _modified) return;
            _modified = modified;
            UpdateTitle();
        };
        // What the editor has to say goes in the status box, and is not announced.
        // The words go in the status box. What kind of message it was, and what led to it, go
        // in the box's item status, where the keyboard tests read them ("Result Command").
        _editor.Said += message =>
        {
            if (message.Kind == EditorMessageKind.Location)
            {
                _lastLocationMessage = message;
                // The report being shown is the last one: a newer one takes its place.
                if (_statusHoldsContent && _statusHoldsLocationReport) { ShowLastLocationReport(); return; }
            }
            // Not while the box holds content a Show command put there: see ShowContent.
            if (_statusHoldsContent) return;
            SetStatus(message.Text);
            AutomationProperties.SetItemStatus(_status, $"{message.Kind} {message.Source}");
        };
        // The title names the form that is showing, whoever changed it: this app's own format
        // commands, or the control itself (LoadHtml shows the formatted form; a formatted editor
        // Windows would not keep goes back to plain text).
        _editor.FormatChanged += (_, _) => UpdateTitle();
        // Windows refused the formatted editor, or took its window away. The control has put
        // the plain editor back by now; this app only says so.
        _editor.Unavailable += _ => SetStatus("The formatted editor is unavailable. Plain text is showing.");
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
        // The window opens with the caret in the document. Asked for at Loaded, when the editor
        // can already take the keyboard, WPF then gave focus to the first control, the Title
        // field; ContentRendered comes after that. Asked for before the window is shown, the
        // editor is owed the keyboard and takes it when the window opens, over WPF's first
        // focus: the Focus menu's second windows open that way, so that path is tested too.
        switch (keyboard)
        {
            case KeyboardAtStart.BeforeShown:
                _editor.FocusEditor();
                break;
            case KeyboardAtStart.TitleThenDocumentBeforeShown:
                _title.Focus();
                _editor.FocusEditor();
                break;
            default:
                ContentRendered += (_, _) => _editor.FocusEditor();
                break;
        }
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
        // Closing the editor stops an announcer by itself; this app owns the one it made, and
        // lets go of it first.
        _announcer?.Dispose();
        _announcer = null;
        _editor.Close();
        base.OnClosed(e);
    }

    // The editor's own announcer, while View, Announce Editor Reports is checked; otherwise null.
    private EditorAnnouncer? _announcer;

    /// <summary>
    /// View, Announce Editor Reports. On, the editor's announcer is made for this window's
    /// editor: every message the editor raises is then passed to assistive technology as a
    /// notification, as well as being written to Status. Off, the announcer is let go and the
    /// messages are only written. This is the app choosing to have the editor's reports
    /// spoken; the editor itself announces nothing either way.
    /// </summary>
    private void ToggleAnnouncer()
    {
        if (_announcer == null)
        {
            _announcer = new EditorAnnouncer(_editor);
            SetStatus("Editor reports are announced.");
        }
        else
        {
            _announcer.Dispose();
            _announcer = null;
            SetStatus("Editor reports are not announced.");
        }
    }

    // ── The editor ───────────────────────────────────────────────────────────

    /// <summary>
    /// Shows the plain or the formatted editor. The control carries the text across as plain
    /// paragraphs; carrying formatting across is the editor's work still to come.
    /// </summary>
    private void SetFormatted(bool formatted) => SetFormat(formatted ? EditorFormat.Formatted : EditorFormat.PlainText);

    private void SetFormat(EditorFormat format)
    {
        if (format == _editor.Format) { _editor.FocusEditor(); return; }
        if (!_editor.Show(format))
        {
            SetStatus("Windows would not create the formatted editor.");
            return;
        }
        UpdateTitle();
        SetStatus(FormatName(format) + ".");
    }

    // The names QuickMail's message window uses in its title: the keyboard tests read the format
    // from the title.
    private static string FormatName(EditorFormat format) => format switch
    {
        EditorFormat.Formatted => "HTML",
        EditorFormat.Markdown => "Markdown",
        _ => "Plain Text",
    };

    // ── Commands ─────────────────────────────────────────────────────────────

    private void DefineCommands()
    {
        const ModifierKeys C = ModifierKeys.Control, S = ModifierKeys.Shift, A = ModifierKeys.Alt;
        void Add(string menu, string title, Key key, ModifierKeys modifiers, Action run,
            Func<bool>? available = null, bool menuOnly = false, bool separatorBefore = false) =>
            _commands.Add(new Command(menu, title, key, modifiers, run, available, menuOnly, separatorBefore));

        Add("_File", "_New", Key.N, C, NewDocument);
        Add("_File", "_Open…", Key.O, C, OpenDocument);
        Add("_File", "_Save", Key.S, C, () => SaveDocument(saveAs: false));
        Add("_File", "Save _As…", Key.S, C | S, () => SaveDocument(saveAs: true));
        Add("_File", "E_xit", Key.F4, A, Close, menuOnly: true, separatorBefore: true);

        // The editor's own commands, from its list: the menu items run them by id. Their keys are
        // the editor's to handle, so they are menu-only here.
        AddEditorCommands("Edit", "_Edit");

        // The format in use is the checked one of these three: the menu says which it is, as
        // the title does. Checked is asked each time the menu opens.
        _commands.Add(new Command("_View", "_Plain Text", Key.D1, C | S, () => SetFormat(EditorFormat.PlainText),
            Checked: () => _editor.Format == EditorFormat.PlainText));
        _commands.Add(new Command("_View", "_Markdown", Key.D2, C | S, () => SetFormat(EditorFormat.Markdown),
            Checked: () => _editor.Format == EditorFormat.Markdown));
        _commands.Add(new Command("_View", "_Formatted (HTML)", Key.D3, C | S, () => SetFormat(EditorFormat.Formatted),
            Checked: () => _editor.Format == EditorFormat.Formatted));
        // Whether what the editor reports is passed to assistive technology, by the editor's
        // own announcer. Off when the app starts. Ctrl+Shift+O was free here and in the editor.
        _commands.Add(new Command("_View", "_Announce Editor Reports", Key.O, C | S, ToggleAnnouncer, SeparatorBefore: true,
            BackToEditorAfterMenu: true, Checked: () => _announcer != null));
        // The document as the editor hands it to an app, shown in the status box. The keys were
        // free: neither this app nor the editor uses Ctrl+Shift+H or Ctrl+Shift+M.
        _commands.Add(new Command("_View", "Show Document as _HTML", Key.H, C | S, ShowAsHtml, SeparatorBefore: true, BackToEditorAfterMenu: true));
        _commands.Add(new Command("_View", "Show Document as Mar_kdown", Key.M, C | S, ShowAsMarkdown, BackToEditorAfterMenu: true));
        Add("_View", "_Stock Windows Editor Control", Key.K, C | S, OpenStockWindow, separatorBefore: true);
        // For testing what the control does when Windows refuses the formatted editor, which
        // cannot be made to happen otherwise. Ctrl+Shift+B was free here and in the editor.
        Add("_View", "_Break the Formatted Editor (for Testing)", Key.B, C | S, BreakFormattedEditor);
        // What an app's theme or text size change does: the editor is given a new size for
        // ordinary text. Ctrl+Shift+F was free here and in the editor.
        Add("_View", "Larger Te_xt", Key.F, C | S, LargerText);
        // What font and size each stretch of the formatted document has. Ctrl+Shift+W was free.
        // What the control reports to UI Automation for the text at the caret: the style id and
        // name a heading, quote or list item should carry. Ctrl+Shift+Q was free.
        _commands.Add(new Command("_View", "Show _Reported Text Attributes", Key.Q, C | S, ShowReportedAttributes, BackToEditorAfterMenu: true));
        _commands.Add(new Command("_View", "Sho_w Fonts", Key.W, C | S,
            () => ShowContent(_editor.FormattedDocument?.FontsForTest() ?? "not the formatted editor", "Content Fonts"), BackToEditorAfterMenu: true));

        AddEditorCommands("Format", "F_ormat");
        // Asked for on 2026-12-02: one command that speaks all the formatting at the caret, for
        // testing with a screen reader. Ctrl+T is the key QuickMail gives the same command.
        Add("F_ormat", "_Announce Formatting", Key.T, C, AnnounceFormatting, separatorBefore: true);
        // The same answer as the facts the editor gives an app, written to Status and not
        // announced. Ctrl+Shift+V was free here and in the editor.
        _commands.Add(new Command("F_ormat", "Show Formatting _Facts", Key.V, C | S, ShowFormattingFacts, BackToEditorAfterMenu: true));

        AddEditorCommands("Insert", "_Insert");
        Add("_Insert", "_Sample Document", Key.D, C | S, InsertSample, separatorBefore: true);
        // Ctrl+Shift+T was free: neither this app nor the editor uses it.
        Add("_Insert", "Load Sample _HTML", Key.T, C | S, LoadSampleHtml);
        // Pictures through the control's public members, with a picture this app draws itself,
        // so no file has to be chosen. Ctrl+Shift+I, J and R were free here and in the editor.
        Add("_Insert", "Sample _Picture", Key.I, C | S, InsertSamplePicture, separatorBefore: true);
        // Ctrl+Shift+U and Ctrl+Shift+E were free here and in the editor.
        Add("_Insert", "_Undescribed Picture", Key.U, C | S, InsertUndescribedPicture);
        Add("_Insert", "D_escribe Picture", Key.E, C | S, DescribePicture);
        // Whether the editor knows which picture each object is. Ctrl+Shift+Y and Ctrl+Shift+G were free.
        _commands.Add(new Command("_Insert", "Show Picture _Tags", Key.Y, C | S, ShowPictureTags, BackToEditorAfterMenu: true));
        Add("_Insert", "Load Sample HTML _with a Picture", Key.G, C | S, LoadSampleHtmlWithPicture);
        // One of every kind of paragraph the editor reports. Ctrl+Shift+8 was free here and in the editor.
        Add("_Insert", "Load Sample HTML with Stru_cture", Key.D8, C | S, LoadSampleHtmlWithStructure);
        Add("_Insert", "Mark Picture _Decorative", Key.J, C | S, MarkPictureDecorative);
        Add("_Insert", "_Remove Picture", Key.R, C | S, RemovePicture);

        // The editor asked for the keyboard when it cannot take it yet, which no other command
        // here does: each of these makes the editor owe the keyboard and pay it later. Nothing
        // gives the editor the keyboard afterwards but the editor itself. Ctrl+Shift+4, 5, 6 and
        // 7 were free here and in the editor.
        Add("Foc_us", "_Hide the Document, Ask for the Keyboard, Show It Again", Key.D4, C | S, () => HideAskShow(behindSecondWindow: false));
        Add("Foc_us", "Open a _Second Window That Asks for the Keyboard Before It Is Shown", Key.D5, C | S,
            () => OpenSecondWindow(KeyboardAtStart.BeforeShown));
        Add("Foc_us", "Open a Second Window with the _Title Focused, Then the Document Asked For", Key.D6, C | S,
            () => OpenSecondWindow(KeyboardAtStart.TitleThenDocumentBeforeShown));
        Add("Foc_us", "Hide the Document, Ask, and Show It Again _Behind a Second Window", Key.D7, C | S, () => HideAskShow(behindSecondWindow: true));

        // What the editor reports about the structure of the document, and what this app asks
        // it to report. Each kind is a checked item: checked, the editor reports it as the caret
        // moves. The function keys were free here, and the editor uses none.
        void Kind(string title, Key key, EditorStructure kind) =>
            _commands.Add(new Command("_Reports", title, key, ModifierKeys.None, () => ToggleReported(kind),
                BackToEditorAfterMenu: true, Checked: () => (_editor.ReportedStructure & kind) != 0));
        Kind("_Headings", Key.F2, EditorStructure.Headings);
        Kind("_Lists", Key.F3, EditorStructure.Lists);
        Kind("_Quotes", Key.F4, EditorStructure.Quotes);
        Kind("_Code Blocks", Key.F5, EditorStructure.CodeBlocks);
        Kind("_Tables", Key.F7, EditorStructure.Tables);
        _commands.Add(new Command("_Reports", "_Every Heading Line", Key.F8, ModifierKeys.None, ToggleEveryHeadingLine,
            SeparatorBefore: true, BackToEditorAfterMenu: true, Checked: () => _editor.HeadingReports == EditorHeadingReports.EveryHeadingLine));
        // What an app does around its own work in the document: reports off, and on again after.
        _commands.Add(new Command("_Reports", "_Pause Reports", Key.F9, ModifierKeys.None, TogglePaused,
            BackToEditorAfterMenu: true, Checked: () => !_editor.ReportsLocation));
        // Ctrl+Shift+P was free here and in the editor.
        _commands.Add(new Command("_Reports", "Show Last Location _Report", Key.P, C | S, ShowLastLocationReport, SeparatorBefore: true, BackToEditorAfterMenu: true));

        Add("_Help", "_Keys", Key.F1, ModifierKeys.None, ShowKeys);
        // Which version of the platform the editor control comes from. No key: from the menu.
        _commands.Add(new Command("_Help", "Editor Platform _Version", Key.None, ModifierKeys.None, ShowPlatformVersion,
            MenuOnly: true, BackToEditorAfterMenu: true));
    }

    private void AddEditorCommands(string group, string menu)
    {
        foreach (var command in EditorControl.Commands.Where(c => c.Group == group))
        {
            string id = command.Id;
            _commands.Add(new Command(menu, command.MenuText, command.Key, command.Modifiers, () => _editor.Run(id),
                MenuOnly: true, SeparatorBefore: command.StartsGroup));
        }
    }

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
                if (command.Checked is { } isChecked)
                {
                    // A checkable item, so that its checked state is reported as a state and
                    // not only drawn. WPF turns the check over by itself when the item is
                    // chosen, which is wrong when the format chosen is the one already in use;
                    // what is true is put back each time the menu opens. That is the only
                    // time it can be seen or read: choosing an item closes the menu.
                    item.IsCheckable = true;
                    // The id is the menu's name and the item's first word: ViewMarkdown, ReportsHeadings.
                    item.SetValue(AutomationProperties.AutomationIdProperty,
                        command.Menu.Replace("_", string.Empty, StringComparison.Ordinal) + command.Title.Replace("_", string.Empty, StringComparison.Ordinal).Split(' ')[0]);
                    top.SubmenuOpened += (_, _) => item.IsChecked = isChecked();
                }
                top.Items.Add(item);
            }
            // Items are never turned off. WPF's arrow keys skip a disabled menu item, unlike a
            // standard Windows menu, so the Format menu in Plain Text opened with nothing that could
            // be reached (reported 2026-11-29). A command that does not apply says so when it is
            // chosen: the editor reports it, and it is shown in the status box.
            menu.Items.Add(top);
        }
        return menu;
    }

    private static string Gesture(Command c)
    {
        // A command with no key shows none and reports none.
        if (c.Key == Key.None) return string.Empty;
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
        command.Run();
        // A menu leaves WPF's focus on the editor's host; the editor has to be given the keyboard.
        if (fromMenu && IsVisible && (command.BackToEditorAfterMenu || command.Menu is "_Edit" or "F_ormat" or "_Insert")) _editor.FocusEditor();
    }

    // ── The document's content ───────────────────────────────────────────────

    /// <summary>
    /// Writes the document as HTML in the status box, on one line. In Markdown the editor has no
    /// HTML to give (it writes Markdown and does not read it), and says so: that is shown instead.
    /// </summary>
    private void ShowAsHtml()
    {
        // This app has no Markdown reader and gives the editor none, so in Markdown there is no
        // HTML: the editor says so by returning false, and the reason is shown.
        ShowContent(_editor.TryGetHtml(out var html)
            ? OnOneLine(html)
            : "There is no HTML in Markdown: the editor does not read Markdown, and this app gives it no converter.", "Content Html");
    }

    private void ShowAsMarkdown() => ShowContent(OnOneLine(_editor.GetMarkdown()), "Content Markdown");

    /// <summary>
    /// Puts the document's content in the status box, and keeps it there until the next key.
    ///
    /// <para>The editor reports where the caret is a moment after the key that moved it, into
    /// the same box. Such a report arriving after a Show command would write over the content
    /// the user asked for, so while <see cref="_statusHoldsContent"/> is set what the editor
    /// says is not shown; any key pressed, in the document or anywhere in the window, clears
    /// it. The box's item status says what is in it ("Content Html", "Content Markdown"), in
    /// place of the kind of the editor's last message, which no longer describes the box.</para>
    /// </summary>
    private void ShowContent(string content, string itemStatus)
    {
        SetStatus(content);
        AutomationProperties.SetItemStatus(_status, itemStatus);
        _statusHoldsContent = true;
        _statusHoldsLocationReport = false;
    }

    // Set by the Show commands and Announce Formatting, cleared at the start of the next key. See ShowContent.
    private bool _statusHoldsContent;

    // ── What the editor reports about structure ──────────────────────────────

    /// <summary>Asks the editor to report a kind of structure, or to stop, and writes what it is now asked for: "Reported structure: Headings, Quotes."</summary>
    private void ToggleReported(EditorStructure kind)
    {
        _editor.ReportedStructure ^= kind;
        SetStatus($"Reported structure: {_editor.ReportedStructure}.");
    }

    private void ToggleEveryHeadingLine()
    {
        bool every = _editor.HeadingReports != EditorHeadingReports.EveryHeadingLine;
        _editor.HeadingReports = every ? EditorHeadingReports.EveryHeadingLine : EditorHeadingReports.WhenKindChanges;
        SetStatus(every ? "A heading is reported on every heading line." : "A heading is reported when the kind of paragraph changes.");
    }

    private void TogglePaused()
    {
        _editor.ReportsLocation = !_editor.ReportsLocation;
        SetStatus(_editor.ReportsLocation ? "Location reports are on." : "Location reports are paused.");
    }

    private EditorMessage? _lastLocationMessage;

    // The content held in the status box is the last location report. See ShowLastLocationReport.
    private bool _statusHoldsLocationReport;

    /// <summary>
    /// Writes the editor's last report of where the caret is, whole: its words, then the facts
    /// it carried for where the caret now is and for where it was, each with the words the
    /// facts give for themselves when asked. The words are what an app that only wants it to
    /// work passes on; the facts are for an app that words it itself.
    ///
    /// <para>It is held in the status box like any Show command's content, with one
    /// difference: a newer report takes its place while it is held, so the box always shows
    /// the last one. A report arrives a moment after the move that caused it, and a caret
    /// moved without a key (by a test, through UI Automation) does not end the hold.</para>
    /// </summary>
    private void ShowLastLocationReport()
    {
        static string Facts(EditorLocation? at) => at == null
            ? "none"
            : $"heading {at.HeadingLevel}, list {at.ListKind} {at.ListLevel}, quote {at.QuoteDepth}, code {(at.IsCodeBlock ? "yes" : "no")}, " +
              $"row {at.TableRow}, column {at.TableColumn} ({at.Describe()})";

        ShowContent(_lastLocationMessage is { } message
            ? $"{message.Text}. Now: {Facts(message.Location)}. Was: {Facts(message.PreviousLocation)}."
            : "The editor has made no location report.", "Content Location");
        _statusHoldsLocationReport = true;
    }

    /// <summary>The text with each line end shown as a backslash and an n, so it fits the one-line status box and no line end is lost.</summary>
    private static string OnOneLine(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Replace("\n", "\\n", StringComparison.Ordinal);

    /// <summary>
    /// A key for the app. From the editor it arrives through the editor's key router, before the
    /// editor acts on it; from the rest of the window it arrives as a WPF key event.
    /// </summary>
    private bool HandleKey(Key key, ModifierKeys modifiers, bool fromEditor)
    {
        // Any key ends the hold a Show command put on the status box (see ShowContent). Both
        // paths come through here: the window's own key handler and the editor's key router.
        _statusHoldsContent = false;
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
        MarkClean();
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
            MarkClean();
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
            MarkClean();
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

    /// <summary>The HTML <see cref="LoadSampleHtml"/> loads: a heading, a paragraph with a bold word and a link, and a quote.</summary>
    internal const string SampleHtml =
        "<h2>Loaded heading</h2><p>A <strong>bold</strong> word and a <a href=\"https://example.com/\">link</a>.</p>" +
        "<blockquote><p>A quoted line.</p></blockquote>";

    /// <summary>
    /// Loads a fixed piece of HTML through the editor's own LoadHtml, from whichever form is
    /// showing: the control changes the form itself, and the title follows from its
    /// FormatChanged. The status is written once, here; what the editor says afterwards is
    /// shown as usual, so a report of the caret's place after the load would be seen.
    /// </summary>
    private void LoadSampleHtml()
    {
        SetStatus(_editor.LoadHtml(SampleHtml) ? "Sample HTML loaded." : "Windows would not create the formatted editor.");
        AutomationProperties.SetItemStatus(_status, string.Empty);
    }

    /// <summary>
    /// Makes the formatted editor fail the way it does when Windows refuses its window. With a
    /// formatted editor already made, its window is taken away now. With none yet, the next one
    /// is refused where Windows would refuse it, at the window's next layout, which is after
    /// Show and LoadHtml have returned true. From there on it is the control's real handling:
    /// the plain editor comes back with the words, the keyboard and the title.
    /// </summary>
    private void BreakFormattedEditor()
    {
        if (_editor.FormattedEditor is { } host)
        {
            SetStatus("The formatted editor's window was taken away.");
            host.FailHostingForTesting();
        }
        else
        {
            WinUiEditorHost.FailNextFormattedIsland = true;
            SetStatus("The next formatted editor will be refused.");
        }
    }

    // ── Pictures ─────────────────────────────────────────────────────────────

    /// <summary>The address of the described sample picture.</summary>
    internal const string SamplePictureAddress = "cid:sample-picture";

    /// <summary>What the editor draws for any of this app's pictures (an address starting "cid:"): a red rectangle, 48 by 32.</summary>
    private static System.Windows.Media.Imaging.BitmapSource? SamplePicture(string address)
    {
        if (!address.StartsWith("cid:", StringComparison.OrdinalIgnoreCase)) return null;
        const int width = 48, height = 32;
        var pixels = new byte[width * height * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i + 2] = 0xC0; // red (the order is blue, green, red, unused)
            pixels[i + 3] = 0xFF;
        }
        var bitmap = System.Windows.Media.Imaging.BitmapSource.Create(width, height, 96, 96,
            System.Windows.Media.PixelFormats.Bgr32, null, pixels, width * 4);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>Puts the sample picture at the caret. The editor reports the result; in Plain Text it does nothing, and this app says why.</summary>
    private void InsertSamplePicture()
    {
        if (!_editor.InsertPicture(new EditorImage(SamplePictureAddress, "A red rectangle", 48, 32)))
            SetStatus("Plain text cannot hold a picture.");
    }

    /// <summary>
    /// Puts in a picture with no description, at an address of its own: "cid:plain-picture-1"
    /// for the first in a document that holds no picture, then 2, 3 and so on. Pictures that
    /// differ only in their address are what tells one picture from another when both have the
    /// same name, which every picture with no description has.
    /// </summary>
    private void InsertUndescribedPicture()
    {
        if (_editor.Pictures.Count == 0) _undescribed = 0;
        if (_editor.InsertPicture(new EditorImage($"cid:plain-picture-{_undescribed + 1}", null, 48, 32))) _undescribed++;
        else SetStatus("Plain text cannot hold a picture.");
    }

    private int _undescribed;

    /// <summary>Writes, for each picture in document order, whether the editor knows which picture it is; held in the status box like a Show command's content.</summary>
    private void ShowPictureTags() =>
        ShowContent(_editor.FormattedDocument?.PictureTags() ?? "not the formatted editor", "Content Tags");

    /// <summary>
    /// Loads pictures (plain, linked, in a list item, in a table cell), inline code, a heading
    /// and, at the end, a code block with a normal paragraph above and below it, through
    /// LoadHtml: for what a load, and the control's resetting of fonts after one, does to them,
    /// and for the keys that leave a code block or join it to the paragraph beside it.
    /// </summary>
    private void LoadSampleHtmlWithPicture()
    {
        SetStatus(_editor.LoadHtml(
            "<p>Before <img src=\"cid:plain-picture-1\" alt=\"First loaded\" width=\"48\" height=\"32\"> between " +
            "<img src=\"cid:plain-picture-2\" alt=\"Second loaded\" width=\"48\" height=\"32\"> after</p>" +
            "<p>Some <code>inline code</code> here</p><h2>A heading</h2>" +
            // A picture that is a link, one in a list item and one in a table cell: each is
            // written into the document by a different path after the picture itself goes in.
            "<p><a href=\"https://example.com/\"><img src=\"cid:plain-picture-3\" alt=\"Linked\" width=\"48\" height=\"32\"></a></p>" +
            "<ul><li>Item <img src=\"cid:plain-picture-4\" alt=\"In a list\" width=\"48\" height=\"32\"></li></ul>" +
            "<table><tr><td>Cell <img src=\"cid:plain-picture-5\" alt=\"In a cell\" width=\"48\" height=\"32\"></td></tr></table>" +
            // Last, so that nothing before it moves: Ctrl+End, then Up, is the code block's line.
            "<p>Above the code.</p><pre><code>code line</code></pre><p>Below the code.</p>")
            ? "Sample HTML loaded." : "Windows would not create the formatted editor.");
    }

    /// <summary>The HTML <see cref="LoadSampleHtmlWithStructure"/> loads. Every piece of text in it is different, so a test can put the caret in any paragraph by its words.</summary>
    internal const string StructureSampleHtml =
        "<h1>First heading</h1><p>Plain one.</p>" +
        // Two headings of one level, one straight after the other.
        "<h2>Second heading</h2><h2>Third heading</h2><p>Plain two.</p>" +
        "<ul><li>Bullet top<ul><li>Bullet nested</li></ul></li></ul><ol><li>Numbered top</li></ol><p>Plain three.</p>" +
        // A quote, a quote inside it, and a list item inside the outer quote.
        "<blockquote><p>Quote one.</p><blockquote><p>Quote two.</p></blockquote><ul><li>Quoted bullet</li></ul></blockquote>" +
        "<p>Plain four.</p><pre><code>sample code</code></pre>" +
        "<table><tr><td>Cell A</td><td>Cell B</td></tr><tr><td>Cell C</td><td>Cell D</td></tr></table>" +
        "<h3>Last heading</h3><p>The end.</p>";

    /// <summary>
    /// Loads one of every kind of paragraph the editor reports: headings at three levels (two
    /// of them the same level, one after the other), list items at two levels, a numbered item,
    /// a quote at two depths with a list item in it, a code block and a table. For what the
    /// editor reports as the caret moves through them, and for moving by heading.
    /// </summary>
    private void LoadSampleHtmlWithStructure()
    {
        SetStatus(_editor.LoadHtml(StructureSampleHtml) ? "Structure sample loaded." : "Windows would not create the formatted editor.");
    }

    /// <summary>
    /// Writes to Status what the editor reports to a UI Automation client for the text at the
    /// caret. It is asked from another thread, as a client asks, and the answer arrives a moment
    /// later; until then Status says it is being read.
    /// </summary>
    private async void ShowReportedAttributes()
    {
        ShowContent("Reading what the editor reports...", "Content Reading");
        string id = _editor.Format == EditorFormat.Formatted ? "HtmlMessageBody" : "PlainMessageBody";
        string answer = await ReportedAttributes.ReadAsync(new WindowInteropHelper(this).Handle, id);
        ShowContent(answer, "Content Reported");
    }

    /// <summary>
    /// Says everything about the formatting at the caret: the kind of paragraph, bold, italic,
    /// underline, strikethrough, code, the font and its size, a picture, a link. It is written
    /// to Status and also announced, which is the one thing this app announces: it is said
    /// because the user asked for it with this command, not on its own. In Status it is held
    /// like a Show command's content, so that a report of the caret's place arriving a moment
    /// later does not write over it.
    /// </summary>
    private void AnnounceFormatting()
    {
        // The editor's public answer, in its own words: what any app that hosts it would get.
        string text = _editor.GetFormatting() is { } formatting
            ? string.Join(", ", formatting.Describe())
            : _editor.Format == EditorFormat.Markdown ? "Markdown, no formatting of its own" : "Plain text, no formatting";
        ShowContent(text, "Formatting");
        var peer = System.Windows.Automation.Peers.UIElementAutomationPeer.FromElement(_status)
            ?? System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(_status);
        peer?.RaiseNotificationEvent(
            AutomationNotificationKind.Other,
            AutomationNotificationProcessing.ImportantMostRecent,
            text, "EditorTestFormatting");
    }

    /// <summary>
    /// Writes the formatting at the caret as the facts the editor gives an app
    /// (<see cref="EditorControl.GetFormatting"/>), not as its words: the kind of paragraph
    /// as in a location report, then each character fact as yes, no or mixed, the font and
    /// size (or mixed), the picture's address and the link's address (or none).
    /// </summary>
    private void ShowFormattingFacts()
    {
        if (_editor.GetFormatting() is not { } f)
        {
            ShowContent("No formatting facts: the formatted editor is not showing.", "Content Formatting");
            return;
        }
        static string State(bool? on) => on switch { true => "yes", false => "no", _ => "mixed" };
        var at = f.Location;
        ShowContent(
            $"heading {at.HeadingLevel}, list {at.ListKind} {at.ListLevel}, quote {at.QuoteDepth}, code block {(at.IsCodeBlock ? "yes" : "no")}, " +
            $"row {at.TableRow}, column {at.TableColumn}; bold {State(f.Bold)}, italic {State(f.Italic)}, underline {State(f.Underline)}, " +
            $"strikethrough {State(f.Strikethrough)}, code {State(f.Code)}; font {f.FontName ?? "mixed"}, " +
            $"size {f.FontSize?.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) ?? "mixed"}; " +
            $"picture {f.Picture?.Src ?? "none"}; link {f.LinkAddress ?? "none"}",
            "Content Formatting");
    }

    /// <summary>
    /// Makes ordinary text two units larger in both forms, as an app does when its theme or
    /// text size changes. In the formatted editor the control answers by setting every
    /// character to the base font; code and headings must come through it as they were.
    /// </summary>
    private void LargerText()
    {
        // The families were given when the control was made, so this is one change of font,
        // and one undo step in a document with history.
        _editor.EditorFontSize = (_editor.EditorFontSize > 0 ? _editor.EditorFontSize : 14) + 2;
        SetStatus($"Text size {_editor.EditorFontSize}.");
    }

    private void DescribePicture()
    {
        if (_editor.PictureAtCaret is { } picture) _editor.DescribePicture(picture, "Described");
        else SetStatus("No picture at the caret.");
    }

    private void MarkPictureDecorative()
    {
        if (_editor.PictureAtCaret is { } picture) _editor.DescribePicture(picture, string.Empty);
        else SetStatus("No picture at the caret.");
    }

    private void RemovePicture()
    {
        if (_editor.PictureAtCaret is { } picture) _editor.RemovePicture(picture);
        else SetStatus("No picture at the caret.");
    }

    // ── Windows ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Hides the document, asks the editor to take the keyboard while it is hidden, and shows
    /// the document again half a second later. The editor cannot take the keyboard while
    /// hidden, so it owes it, and pays when it is visible again. Nothing else here gives it
    /// the keyboard.
    /// </summary>
    /// <param name="behindSecondWindow">
    /// A second document window is opened first and takes the keyboard itself, so this window
    /// is not the active one when its document shows again. The editor must leave the second
    /// window its keyboard, and take the keyboard it is owed when this window is activated
    /// again, which is when the second window is closed. Nothing but the editor gives it then.
    /// </param>
    private void HideAskShow(bool behindSecondWindow)
    {
        _editor.Visibility = Visibility.Collapsed;
        _editor.FocusEditor();
        SetStatus("The document is hidden and has been asked to take the keyboard.");
        if (behindSecondWindow)
        {
            var second = new MainWindow(KeyboardAtStart.WhenRendered, "Second");
            second.Closed += (_, _) => Activate();
            second.Show();
        }
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            _editor.Visibility = Visibility.Visible;
            SetStatus("The document is showing again.");
        };
        timer.Start();
    }

    /// <summary>
    /// Opens a second document window, named Second in its title, whose constructor asks the
    /// editor to take the keyboard before the window is shown. When it closes, this window
    /// comes back with the keyboard in its document.
    /// </summary>
    private void OpenSecondWindow(KeyboardAtStart keyboard)
    {
        var second = new MainWindow(keyboard, "Second");
        second.Closed += (_, _) =>
        {
            Activate();
            _editor.FocusEditor();
        };
        second.Show();
    }

    public void OpenStockWindow()
    {
        if (_stock is { IsLoaded: true }) { _stock.Activate(); return; }
        _stock = new StockWindow { Owner = null };
        _stock.Show();
    }

    /// <summary>
    /// Writes to Status the version of WinUI the editor control comes from, read from the
    /// assembly that is loaded: what the app is running on, not what a project file asks for.
    /// </summary>
    private void ShowPlatformVersion()
    {
        var assembly = typeof(Microsoft.UI.Xaml.Controls.RichEditBox).Assembly;
        string? informational = System.Reflection.CustomAttributeExtensions
            .GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(assembly)?.InformationalVersion;
        string? file = System.Reflection.CustomAttributeExtensions
            .GetCustomAttribute<System.Reflection.AssemblyFileVersionAttribute>(assembly)?.Version;
        ShowContent($"WinUI {assembly.GetName().Name} {assembly.GetName().Version}, file {file ?? "unknown"}, product {informational ?? "unknown"}", "Content Version");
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

    private void MarkClean()
    {
        _cleanText = _editor.Text;
        _modified = false;
        UpdateTitle();
    }

    private void UpdateTitle()
    {
        string name = _path == null ? _untitled : Path.GetFileName(_path);
        // The format's name between hyphens, as QuickMail's message window has it: the keyboard
        // tests read the format from the title.
        Title = $"{name}{(_modified ? "*" : string.Empty)} - {FormatName(_editor.Format)} - Editor Test";
    }

    /// <summary>Writes the status line. The item status describes the line before it, so it is cleared; a caller that has one sets it afterwards.</summary>
    private void SetStatus(string text)
    {
        _status.Text = text;
        AutomationProperties.SetItemStatus(_status, string.Empty);
    }
}

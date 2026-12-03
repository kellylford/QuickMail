using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TheIdeaPlace.Editor;

/// <summary>Which form of the editor is showing.</summary>
public enum EditorFormat
{
    /// <summary>Text with no formatting.</summary>
    PlainText,

    /// <summary>
    /// Markdown source: plain text in which the format commands write Markdown (Bold puts
    /// <c>**</c> around the selection). It is edited in the plain editor.
    /// </summary>
    Markdown,

    /// <summary>Formatted text: headings, lists, links, pictures, tables.</summary>
    Formatted,
}

/// <summary>
/// The editor, as an app uses it: one control to put in a window. It owns the plain and the
/// formatted editor, which of the two is showing, and the keyboard's passage between them, so an
/// app never holds either one itself.
///
/// <para>This is the first part of the editor's public surface (#1124 step 4). What it has today is
/// what an app needs to host the editor and switch its form. Formatting commands, content as
/// Markdown or HTML, and what the editor reports to the app follow; until they do, the two apps in
/// this repository reach the inner editors through <see cref="PlainEditor"/> and
/// <see cref="FormattedEditor"/>, which are internal.</para>
/// </summary>
public sealed partial class EditorControl : Grid
{
    private readonly string _label;
    private readonly Func<PlainTextSpelling?>? _spelling;
    private readonly Func<string, System.Windows.Media.Imaging.BitmapSource?>? _resolveImage;
    private readonly WinUiEditorHost _plain;
    private WinUiEditorHost? _formatted;
    private Func<Key, ModifierKeys, bool>? _keyRouter;
    private Action<Exception>? _keyFailed;
    private bool _acceptsTab = true;
    private int _tabIndex = int.MaxValue;
    private bool _closed;
    private bool _reportsLocation = true;
    private EditorStructure _reportedStructure = EditorStructure.All;
    private EditorHeadingReports _headingReports;
    private bool _formattedUnavailable;

    /// <param name="label">
    /// The editor's accessible name: a short label such as "Message body". It is the label only;
    /// the editor's text is exposed as text, never through its name.
    /// </param>
    public EditorControl(string label) : this(label, spelling: null, resolveImage: null)
    {
    }

    /// <param name="spelling">Makes the spelling for one inner editor; each gets its own. Null for none.</param>
    internal EditorControl(string label, Func<PlainTextSpelling?>? spelling,
        Func<string, System.Windows.Media.Imaging.BitmapSource?>? resolveImage)
    {
        _label = label;
        _spelling = spelling;
        _resolveImage = resolveImage;
        _plain = NewHost(formatted: false);
        Children.Add(_plain);
    }

    /// <summary>
    /// Whether Windows will create the editor's window inside <paramref name="window"/>. Ask
    /// before showing anything, so the app can fall back to another editor instead of failing.
    /// </summary>
    public static bool CanHostIn(IntPtr window) => WinUiEditorHost.CanHostIn(window);

    /// <summary>Which form is showing. Change it with <see cref="Show"/>.</summary>
    public EditorFormat Format { get; private set; } = EditorFormat.PlainText;

    /// <summary>Raised after <see cref="Format"/> has changed.</summary>
    public event EventHandler? FormatChanged;

    /// <summary>
    /// The text of the form that is showing changed: typing, a command, or the app setting it.
    /// It is raised a moment after the change, not during it.
    /// </summary>
    public event EventHandler? TextChanged;

    /// <summary>The caret moved or the selection changed, in the form that is showing.</summary>
    public event EventHandler? SelectionChanged;

    /// <summary>Files were dropped on the editor. The app decides what to do with them.</summary>
    public event Action<IReadOnlyList<string>>? FilesDropped;

    /// <summary>
    /// Asked when the editor's context menu opens: extra items for the top of it, each a label
    /// and what it does (spelling suggestions, for one). Null or an empty list adds nothing.
    /// </summary>
    public Func<IReadOnlyList<(string Text, Action Run)>>? ContextMenuItemsRequested { get; set; }

    /// <summary>True while the editor's context menu is open, when Escape belongs to the menu.</summary>
    public bool IsMenuOpen => !_closed && Active.IsMenuOpen;

    /// <summary>
    /// An editor could not be created, or failed after it was: Windows refused its window. The
    /// editor has logged it. The app decides what to do, such as falling back to another editor.
    ///
    /// <para>For the formatted editor this can come after <see cref="Show"/> or
    /// <see cref="LoadHtml"/> has returned true: Windows usually reports the failure later, and
    /// always does when the app's window was not showing yet. By the time this is raised the
    /// formatted editor has been let go and is not offered again, <see cref="Format"/> is
    /// <see cref="EditorFormat.PlainText"/> (<see cref="FormatChanged"/> has been raised), and
    /// the plain editor is showing. What it holds: the formatted editor's content as it stood,
    /// edits included, as plain text (as <see cref="GetPlainText"/> would have given it). If
    /// the formatted editor was empty and nothing had been loaded into it, the plain editor
    /// keeps the text it had before. Formatting is lost. If the editor had the keyboard, or had been asked to take
    /// it, the plain editor has it.</para>
    ///
    /// <para>An app that must not lose formatting keeps its own copy of what it loaded until
    /// <see cref="FormattedReady"/> is raised (or <see cref="IsFormattedReady"/> is true).</para>
    /// </summary>
    public event Action<Exception>? Unavailable;

    /// <summary>
    /// Windows has made the formatted editor's window, so what <see cref="Show"/> and
    /// <see cref="LoadHtml"/> reported as done will not be undone by a late refusal. Raised a
    /// moment after the window's first layout with the formatted editor in it; for each
    /// formatted editor, either this or <see cref="Unavailable"/> is raised, not both, unless
    /// the control is later moved to another window, where Windows decides again.
    /// </summary>
    public event EventHandler? FormattedReady;

    /// <summary>
    /// True while Windows has the formatted editor's window made: from <see cref="FormattedReady"/>
    /// until the app's window is destroyed or the control is closed. A window closed before
    /// Windows has reported either way gets neither <see cref="FormattedReady"/> nor
    /// <see cref="Unavailable"/>.
    /// </summary>
    public bool IsFormattedReady => !_closed && _formatted?.Hosting == EditorHosting.Ready;

    /// <summary>
    /// A key pressed in the editor is offered here first, before the editor acts on it. Return
    /// true to take it (an app's own shortcut); false leaves it to the editor.
    /// </summary>
    public Func<Key, ModifierKeys, bool>? KeyRouter
    {
        get => _keyRouter;
        set => _keyRouter = value;
    }

    /// <summary>Something a key did threw. The editor has logged it and carried on; the app may tell the user.</summary>
    public Action<Exception>? KeyFailed
    {
        get => _keyFailed;
        set { _keyFailed = value; foreach (var host in Hosts()) host.KeyFailed = value; }
    }

    /// <summary>
    /// Whether Tab types a tab character, as in Notepad and Word. On by default; off, Tab moves
    /// focus to the next field. Shift+Tab moves focus back either way, except on a list item,
    /// where Tab and Shift+Tab change the item's level.
    /// </summary>
    public bool AcceptsTab
    {
        get => _acceptsTab;
        set { _acceptsTab = value; foreach (var host in Hosts()) host.AcceptsTab = value; }
    }

    /// <summary>The editor's place in the window's Tab order (as <see cref="KeyboardNavigation.TabIndexProperty"/>).</summary>
    public int EditorTabIndex
    {
        get => _tabIndex;
        set { _tabIndex = value; foreach (var host in Hosts()) KeyboardNavigation.SetTabIndex(host, value); }
    }

    /// <summary>
    /// The text of the form that is showing, paragraphs ended with a line end. Setting it replaces
    /// everything; in the formatted editor each line becomes a plain paragraph.
    /// </summary>
    public string Text
    {
        get => _closed ? string.Empty : Active.Text;
        set
        {
            if (_closed) return;
            if (Format == EditorFormat.Formatted) LoadFormatted(PlainParagraphs(value ?? string.Empty));
            else _plain.SetText(value ?? string.Empty);
        }
    }

    /// <summary>
    /// What this control last loaded into the formatted editor, kept for one purpose: Windows
    /// can report that the formatted editor's window could not be made after content has been
    /// loaded into it, and the plain editor that is then shown must hold that content's words,
    /// not what it held before the load.
    /// </summary>
    private IReadOnlyList<RichParagraph>? _loadedIntoFormatted;

    private void LoadFormatted(IReadOnlyList<RichParagraph> paragraphs)
    {
        _loadedIntoFormatted = paragraphs;
        _formatted!.Rich!.Load(paragraphs);
    }

    /// <summary>
    /// The text of the form that is showing, for an app to read and change directly: selection,
    /// caret, replacing the selection as one undo step, and the spelling queries. It is a
    /// different object after <see cref="Show"/> changes the form, so ask for it each time
    /// rather than keeping it.
    /// </summary>
    public IEditorText TextEditing => Active;

    /// <summary>
    /// Whether the editor reports the kind of paragraph the caret has moved into
    /// (<see cref="EditorMessageKind.Location"/>). On by default. Off, a move of the caret is
    /// neither reported nor remembered, so once it is on again a report is made against where
    /// the caret was last known to be before it was turned off. A change made by code (a
    /// document loaded, a command) is remembered either way, so it is never reported as a move.
    /// An app turns it off around its own work in the document that moves the caret for the
    /// user (a spelling dialog stepping through words), and on again after.
    ///
    /// <para>This is the switch for "not now". Which kinds of paragraph are reported at all is
    /// <see cref="ReportedStructure"/>, and the two are kept apart so that an app does not
    /// have to put its user's choice back after every pause.</para>
    /// </summary>
    public bool ReportsLocation
    {
        get => _reportsLocation;
        set { _reportsLocation = value; foreach (var host in Hosts()) host.ReportsLocation = value; }
    }

    /// <summary>
    /// Which kinds of structure the editor reports as the caret moves: headings, lists, quotes,
    /// code blocks, tables. Every kind by default. The app says what it wants here, and what it
    /// gets (<see cref="EditorMessageKind.Location"/> messages) follows from it.
    ///
    /// <para>A kind that is left out is neither reported nor counted as a change. With lists
    /// left out, moving from a normal paragraph into a list item reports nothing; a list item
    /// inside a quote is reported as the quote, in the words and in the facts
    /// (<see cref="EditorMessage.Location"/>, <see cref="EditorMessage.PreviousLocation"/>);
    /// and moving from that list item to a plain line of the same quote reports nothing.
    /// <see cref="EditorStructure.None"/> reports nothing at all.</para>
    ///
    /// <para>Changing it is not reported as a move: the caret's place, in the kinds now asked
    /// for, is known from then on. It governs the reports of where the caret is only. What a
    /// command or a key did ("Bullet list on", the level of a list item after Tab) is a result
    /// and is reported whatever is set here, and <see cref="GetFormatting"/> gives every kind.</para>
    ///
    /// <para>An app leaves a kind out when its users are told about it some other way. The
    /// control underneath gives a list item a bullet style that assistive technology can read;
    /// it gives nothing for a heading, a quote or a code block.</para>
    /// </summary>
    public EditorStructure ReportedStructure
    {
        get => _reportedStructure;
        set { _reportedStructure = value; foreach (var host in Hosts()) host.ReportedStructure = value; }
    }

    /// <summary>
    /// When a heading is reported as the caret moves. By default as every other kind: when the
    /// caret moves into a different kind of paragraph, so a heading directly under another of
    /// the same level is not reported. <see cref="EditorHeadingReports.EveryHeadingLine"/>
    /// reports a heading every time the caret lands on a heading line it was not on before.
    /// It applies only while headings are among <see cref="ReportedStructure"/>.
    /// </summary>
    public EditorHeadingReports HeadingReports
    {
        get => _headingReports;
        set { _headingReports = value; foreach (var host in Hosts()) host.HeadingReports = value; }
    }

    /// <summary>
    /// Everything about the formatting at the caret, or across the selection: the kind of
    /// paragraph, bold, italic, underline, strikethrough, inline code, the font and its size, a
    /// picture at the caret and a link the caret is in. As facts, and as the editor's own
    /// words (<see cref="EditorFormatting.Describe"/>).
    ///
    /// <para>It is for a command the app gives its users: "what is the formatting here". The
    /// app chooses the key, and shows or announces the answer its own way; the editor
    /// announces nothing. It is the app's answer to a question a screen reader's own
    /// formatting command cannot answer in full here, since the control underneath does not
    /// report a heading, a quote or a code block. Unlike the reports made as the caret moves,
    /// it is asked for, so it is not narrowed by <see cref="ReportedStructure"/> and is given
    /// while <see cref="ReportsLocation"/> is off.</para>
    ///
    /// <para>Null when the formatted editor is not the form showing: plain text has no
    /// formatting, and Markdown's is in its text.</para>
    /// </summary>
    public EditorFormatting? GetFormatting() => FormattedDocument?.Formatting();

    /// <summary>True when the keyboard is in the editor.</summary>
    public bool HasFocus => !_closed && Active.HasFocus;

    /// <summary>
    /// Puts the keyboard in the editor, now if it can take it. When it cannot yet, it is owed
    /// the keyboard and takes it when it can:
    /// <list type="bullet">
    /// <item>Called before the app's window is shown, this says where the keyboard starts in
    /// that window. The editor takes it when the window opens, over the focus WPF gives the
    /// window's first control by itself. An app that wants the keyboard to start somewhere
    /// else does not call this before showing the window.</item>
    /// <item>Called while the editor is hidden, or while the app's window is not the active
    /// one, the editor takes the keyboard when it is showing in the active window again,
    /// unless another control of the window has the keyboard by then: the user is there, and
    /// stays there.</item>
    /// </list>
    /// </summary>
    public void FocusEditor()
    {
        if (!_closed) Active.FocusWhenReady();
    }

    /// <summary>
    /// Does what a key does in the editor, for a menu item that stands for that key (Edit, Undo
    /// for Ctrl+Z). Returns false when the key means nothing to the editor.
    /// </summary>
    public bool PerformKey(Key key, ModifierKeys modifiers) => !_closed && Active.PerformKey(key, modifiers);

    /// <summary>
    /// Shows the plain or the formatted editor. The text is carried across as plain paragraphs,
    /// and the keyboard stays in the editor if it was there. Carrying formatting across (to and
    /// from Markdown and HTML) is not part of this control yet; an app that has its own
    /// conversion passes <paramref name="carryText"/> false and loads the content itself.
    ///
    /// <para>Returns false, with nothing changed, when the form asked for cannot be shown: Windows
    /// would not create the formatted editor. The first time that happens <see cref="Unavailable"/>
    /// is raised as well, so the app can fall back to something else (unless the app has said it
    /// deals with that itself); after that the formatted form is not tried again, and asking
    /// for it returns false with nothing raised.
    /// True means the form is showing now, not that it will stay: Windows can report later that
    /// the formatted editor's window could not be made, and <see cref="Unavailable"/> says what
    /// the app can rely on then.</para>
    ///
    /// <para><paramref name="keepKeyboard"/> says whether the editor being shown gets the
    /// keyboard. Left out, it gets it when the editor had it. An app says so itself when it knows
    /// better: it asked the user a question first, and the editor had the keyboard before that.</para>
    /// </summary>
    public bool Show(EditorFormat format, bool carryText = true, bool? keepKeyboard = null)
    {
        if (_closed) return false;
        if (format == Format) return true;
        if (format == EditorFormat.Formatted && _formattedUnavailable) return false;
        if (format != EditorFormat.Formatted && Format != EditorFormat.Formatted)
        {
            // Plain Text and Markdown are the same editor and the same text: only what the
            // format commands do changes.
            Format = format;
            FormatChanged?.Invoke(this, EventArgs.Empty);
            return true;
        }
        bool hadFocus = keepKeyboard ?? EditorHasKeyboard();
        if (format == EditorFormat.Formatted)
        {
            if (!EnsureFormatted()) return false;
            if (carryText) LoadFormatted(PlainParagraphs(_plain.Text));
        }
        else if (carryText)
        {
            _plain.SetText(_formatted!.Text);
        }

        var hide = Active;
        Format = format;
        hide.ReleaseFocus();
        hide.Visibility = Visibility.Collapsed;
        Active.Visibility = Visibility.Visible;
        UpdateLayout();
        if (hadFocus) Active.FocusWhenReady();
        FormatChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// Whether the keyboard is the editor's: the one place this is decided. Windows' focus is in
    /// the editor, or WPF holds one of the two inner editors as the window's focused element
    /// while something passing has the keyboard for a moment (an open menu, which is how a
    /// format is chosen from a menu bar). In the second case focus comes back to the editor when
    /// the menu closes, so the form being shown then has to be the one to get it.
    /// </summary>
    /// <remarks>
    /// Or an editor has been asked for the keyboard and has not been able to take it yet: the
    /// app asked before its window was showing, or Windows has not yet said whether the editor
    /// just shown can be made. The keyboard is the editor's then too, and goes with whichever
    /// form is shown next.
    /// </remarks>
    internal bool EditorHasKeyboard()
    {
        if (_closed) return false;
        if (Active.HasFocus || Hosts().Any(host => host.FocusOwed)) return true;
        var scope = FocusManager.GetFocusScope(this);
        var focused = scope == null ? null : FocusManager.GetFocusedElement(scope);
        return focused != null && Hosts().Any(host => ReferenceEquals(host, focused));
    }

    /// <summary>
    /// Releases the editor's windows. Call it when the window that holds the editor has closed;
    /// WPF does not do it for a control.
    /// </summary>
    public void Close()
    {
        if (_closed) return;
        _closed = true;
        // Whatever of the editor's own listens to it (an EditorAnnouncer) lets go now.
        var closed = Closed;
        Closed = null;
        closed?.Invoke();
        foreach (var host in Hosts()) host.Close();
        // Nothing is raised after this, and nothing the app subscribed keeps the app alive.
        _keyRouter = null;
        _keyFailed = null;
        Said = null;
        Edited = null;
        FormatChanged = null;
        Unavailable = null;
        FormattedReady = null;
        MarkdownToHtml = null;
        LinkDialog = null;
        _pictureSource = null;
        TextChanged = null;
        SelectionChanged = null;
        FilesDropped = null;
        ContextMenuItemsRequested = null;
    }

    /// <summary>True once <see cref="Close"/> has been called: nothing is raised any more.</summary>
    internal bool IsClosed => _closed;

    /// <summary>Raised once, at the start of <see cref="Close"/>, for the editor's own helpers that hold on to it.</summary>
    internal event Action? Closed;

    /// <summary>The plain editor. Internal: for this repository's apps until the public surface covers what they use it for.</summary>
    internal WinUiEditorHost PlainEditor => _plain;

    /// <summary>The formatted editor, once it has been shown; otherwise null. Internal, as <see cref="PlainEditor"/>.</summary>
    internal WinUiEditorHost? FormattedEditor => _formatted;

    /// <summary>The formatted document, while the formatted editor is showing; otherwise null. Internal, as <see cref="PlainEditor"/>.</summary>
    internal RichEditDocument? FormattedDocument => !_closed && Format == EditorFormat.Formatted ? _formatted?.Rich : null;

    /// <summary>
    /// Windows reported, after the fact, that an editor's window could not be made. This is how
    /// the failure usually arrives: not as an exception where the editor was added. A formatted
    /// editor that failed is let go, the plain editor is shown again with the text it still
    /// holds, and the formatted form is not offered again. Then the app is told.
    /// </summary>
    private void OnHostingFailed(WinUiEditorHost host, Exception ex)
    {
        if (_closed || OwnerHandlesHostingFailure) return;
        if (ReferenceEquals(host, _formatted)) ReleaseFormatted();
        Unavailable?.Invoke(ex);
    }

    /// <summary>
    /// True when the app deals with an editor Windows would not create by itself: it has other
    /// editors of its own to fall back to, and calls <see cref="ReleaseFormatted"/> when it has.
    /// QuickMail does. Otherwise the control lets the failed editor go, shows the plain one and
    /// raises <see cref="Unavailable"/>.
    /// </summary>
    internal bool OwnerHandlesHostingFailure { get; set; }

    /// <summary>
    /// Makes the formatted editor without showing it, so content can be loaded into it first.
    /// False when it cannot be made, now or the last time it was tried: it is not tried twice.
    /// </summary>
    internal bool EnsureFormatted()
    {
        if (_closed || _formattedUnavailable) return false;
        if (_formatted != null) return true;
        WinUiEditorHost? host = null;
        try
        {
            host = NewHost(formatted: true);
            host.Visibility = Visibility.Collapsed;
            // In a window that is already showing, this is where the editor's own window is
            // made, and where Windows can refuse.
            Children.Add(host);
        }
#pragma warning disable CA1031 // whatever stops the formatted editor being made, the app goes on with another editor
        catch (Exception ex)
#pragma warning restore CA1031
        {
            if (host != null)
            {
                Children.Remove(host);
                host.Close();
            }
            _formattedUnavailable = true;
            EditorLog.Write("The formatted editor could not be created", ex);
            if (!OwnerHandlesHostingFailure) Unavailable?.Invoke(ex);
            return false;
        }
        _formatted = host;
        return true;
    }

    /// <summary>
    /// Lets a formatted editor that failed go: it is removed and closed, the plain form is the
    /// one showing again, and the formatted form is not offered again.
    /// </summary>
    /// <remarks>
    /// This is the one place a formatted editor that failed is dealt with, whenever the failure
    /// comes (before anything was loaded, after a load, or long after, when the control is moved
    /// to a window that refuses it). Everything that follows from the failure is decided here
    /// together: what the plain editor holds, who has the keyboard, and which form is showing.
    /// </remarks>
    internal void ReleaseFormatted()
    {
        _formattedUnavailable = true;
        if (_formatted is not { } host) return;
        bool wasShowing = Format == EditorFormat.Formatted;
        // An app that deals with the failure itself has its own copy of what it loaded and its
        // own editor to show: the plain editor's text and the keyboard are left to it.
        bool ours = wasShowing && !OwnerHandlesHostingFailure;
        string? words = ours ? WordsOf(host) : null;
        // The keyboard was in the failed editor, or it was asked for the keyboard and could
        // never take it (Show hands the keyboard over before Windows has said yes or no).
        bool keyboard = ours && EditorHasKeyboard();
        _loadedIntoFormatted = null;
        _formatted = null;
        Children.Remove(host);
        host.Close();
        if (!wasShowing) return;
        if (words != null) _plain.SetText(words);
        Format = EditorFormat.PlainText;
        _plain.Visibility = Visibility.Visible;
        if (keyboard)
        {
            UpdateLayout();
            _plain.FocusWhenReady();
        }
        FormatChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// The words of a formatted editor that is being let go, as plain text: what it holds now,
    /// edits included (its document outlives its window). If the document cannot be read any
    /// more, what this control last loaded into it. Null when there is neither, and the plain
    /// editor keeps the text it had.
    /// </summary>
    private string? WordsOf(WinUiEditorHost host)
    {
        try
        {
            if (host.Rich is { } document)
            {
                string words = EditorPlainText.Write(document.Read());
                // Nothing was loaded and nothing typed (an app showed the formatted form
                // meaning to load later): the plain editor keeps what it had.
                if (words.Length == 0 && _loadedIntoFormatted == null) return null;
                return words;
            }
        }
#pragma warning disable CA1031 // a document that can no longer be read must not stop the plain editor being shown
        catch (Exception ex)
#pragma warning restore CA1031
        {
            EditorLog.Write("The failed formatted editor's document could not be read; using what was last loaded", ex);
        }
        return _loadedIntoFormatted is { } loaded ? EditorPlainText.Write(loaded) : null;
    }

    private WinUiEditorHost Active => Format == EditorFormat.Formatted && _formatted != null ? _formatted : _plain;

    private IEnumerable<WinUiEditorHost> Hosts()
    {
        yield return _plain;
        if (_formatted != null) yield return _formatted;
    }

    private WinUiEditorHost NewHost(bool formatted)
    {
        var host = formatted
            ? new WinUiEditorHost(_label, _spelling?.Invoke(), rich: true, resolveImage: ResolvePicture)
            : new WinUiEditorHost(_label, _spelling?.Invoke());
        host.KeyRouter = RouteKey;
        host.KeyFailed = _keyFailed;
        host.AcceptsTab = _acceptsTab;
        // Focus that Windows left on the editor's outer window goes to the editor that is showing.
        host.FocusStrayed = () => Active.FocusEditor();
        if (!formatted) host.TabPressed = MarkdownTab;
        host.HostingFailed += ex => OnHostingFailed(host, ex);
        if (formatted)
            host.HostingReady += () => { if (!_closed && ReferenceEquals(host, _formatted)) FormattedReady?.Invoke(this, EventArgs.Empty); };
        // Only the editor that is showing speaks for the control.
        host.Said = message => { if (ReferenceEquals(host, Active)) Said?.Invoke(message); };
        host.Edited = () => { if (ReferenceEquals(host, Active)) Edited?.Invoke(this, EventArgs.Empty); };
        host.ReportsLocation = _reportsLocation;
        host.ReportedStructure = _reportedStructure;
        host.HeadingReports = _headingReports;
        // Only the editor that is showing speaks for the control: the hidden one is being loaded
        // or emptied behind it.
        host.TextChanged += (_, e) => { if (ReferenceEquals(host, Active)) TextChanged?.Invoke(this, e); };
        host.SelectionChanged += (_, e) => { if (ReferenceEquals(host, Active)) SelectionChanged?.Invoke(this, e); };
        host.FilesDropped += files => FilesDropped?.Invoke(files);
        host.ContextMenuItemsRequested = () => ContextMenuItemsRequested?.Invoke() ?? Array.Empty<(string Text, Action Run)>();
        if (_tabIndex != int.MaxValue) KeyboardNavigation.SetTabIndex(host, _tabIndex);
        ApplyAppearance(host, formatted);
        return host;
    }

    private static List<RichParagraph> PlainParagraphs(string text)
    {
        // The text carries no mark for the document's end, so a line end at the end of it is a
        // blank line the user typed, and is kept.
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        var paragraphs = new List<RichParagraph>(lines.Length);
        foreach (var line in lines)
        {
            var paragraph = new RichParagraph();
            if (line.Length > 0) paragraph.Runs.Add(new RichRun(RichBody.Clean(line)));
            paragraphs.Add(paragraph);
        }
        return paragraphs;
    }
}

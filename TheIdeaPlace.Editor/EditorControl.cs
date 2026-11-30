using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TheIdeaPlace.Editor;

/// <summary>Which form of the editor is showing.</summary>
public enum EditorFormat
{
    /// <summary>Text with no formatting.</summary>
    PlainText,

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
    private readonly PlainTextSpelling? _spelling;
    private readonly Func<string, System.Windows.Media.Imaging.BitmapSource?>? _resolveImage;
    private readonly WinUiEditorHost _plain;
    private WinUiEditorHost? _formatted;
    private Func<Key, ModifierKeys, bool>? _keyRouter;
    private Action<Exception>? _keyFailed;
    private bool _acceptsTab = true;
    private int _tabIndex = int.MaxValue;
    private bool _closed;

    /// <param name="label">
    /// The editor's accessible name: a short label such as "Message body". It is the label only;
    /// the editor's text is exposed as text, never through its name.
    /// </param>
    public EditorControl(string label) : this(label, spelling: null, resolveImage: null)
    {
    }

    internal EditorControl(string label, PlainTextSpelling? spelling,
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
            if (Format == EditorFormat.Formatted) _formatted!.Rich!.Load(PlainParagraphs(value ?? string.Empty));
            else _plain.SetText(value ?? string.Empty);
        }
    }

    /// <summary>True when the keyboard is in the editor.</summary>
    public bool HasFocus => !_closed && Active.HasFocus;

    /// <summary>
    /// Puts the keyboard in the editor. Safe to call before the window has finished opening: the
    /// editor takes the keyboard as soon as it can.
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
    /// </summary>
    public void Show(EditorFormat format, bool carryText = true)
    {
        if (_closed) return;
        if (format == Format)
        {
            return;
        }
        bool hadFocus = Active.HasFocus;
        if (format == EditorFormat.Formatted)
        {
            if (_formatted == null)
            {
                _formatted = NewHost(formatted: true);
                _formatted.Visibility = Visibility.Collapsed;
                Children.Add(_formatted);
            }
            if (carryText) _formatted.Rich!.Load(PlainParagraphs(_plain.Text));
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
    }

    /// <summary>
    /// Releases the editor's windows. Call it when the window that holds the editor has closed;
    /// WPF does not do it for a control.
    /// </summary>
    public void Close()
    {
        if (_closed) return;
        _closed = true;
        foreach (var host in Hosts()) host.Close();
        // Nothing is raised after this, and nothing the app subscribed keeps the app alive.
        _keyRouter = null;
        _keyFailed = null;
        Said = null;
        FormatChanged = null;
    }

    /// <summary>The plain editor. Internal: for this repository's apps until the public surface covers what they use it for.</summary>
    internal WinUiEditorHost PlainEditor => _plain;

    /// <summary>The formatted editor, once it has been shown; otherwise null. Internal, as <see cref="PlainEditor"/>.</summary>
    internal WinUiEditorHost? FormattedEditor => _formatted;

    /// <summary>The formatted document, while the formatted editor is showing; otherwise null. Internal, as <see cref="PlainEditor"/>.</summary>
    internal RichEditDocument? FormattedDocument => Format == EditorFormat.Formatted ? _formatted?.Rich : null;

    private WinUiEditorHost Active => Format == EditorFormat.Formatted && _formatted != null ? _formatted : _plain;

    private IEnumerable<WinUiEditorHost> Hosts()
    {
        yield return _plain;
        if (_formatted != null) yield return _formatted;
    }

    private WinUiEditorHost NewHost(bool formatted)
    {
        var host = formatted
            ? new WinUiEditorHost(_label, _spelling, rich: true, resolveImage: _resolveImage ?? (_ => null))
            : new WinUiEditorHost(_label, _spelling);
        host.KeyRouter = RouteKey;
        host.KeyFailed = _keyFailed;
        host.AcceptsTab = _acceptsTab;
        // Focus that Windows left on the editor's outer window goes to the editor that is showing.
        host.FocusStrayed = () => Active.FocusEditor();
        if (_tabIndex != int.MaxValue) KeyboardNavigation.SetTabIndex(host, _tabIndex);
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

using System.Windows.Media;

namespace TheIdeaPlace.Editor;

// How the editor looks, and the one thing about it that is reported but not seen (its shortcut
// key). Each setting is kept by the control and given to both inner editors, the formatted one
// too when it is made later, so an app sets a thing once and at any time. Like every member of
// the control, these are for the UI thread.
public sealed partial class EditorControl
{
    private (Color Background, Color Foreground, Color Border, Color Accent)? _colors;
    private string? _plainFontFamily;
    private string? _formattedFontFamily;
    private double _fontSize;
    private string? _acceleratorKey;
    private bool? _spellingMarks;

    /// <summary>
    /// The editor's colors: its background, its text, its border, and the accent used for the
    /// border while it has the keyboard and for the selection. The editor's own parts (scroll
    /// bar, context menu) are drawn dark or light to suit the background. Until this is called
    /// the editor has Windows' own colors for the app's theme. Call it again when the app's
    /// theme changes.
    /// </summary>
    public void SetColors(Color background, Color foreground, Color border, Color accent)
    {
        _colors = (background, foreground, border, accent);
        if (_closed) return;
        foreach (var host in Hosts()) host.ApplyColors(background, foreground, border, accent);
    }

    /// <summary>
    /// The font of the plain editor (Plain Text and Markdown): a family name such as "Consolas".
    /// Until one is set the editor has the control's own font. Setting null afterwards leaves
    /// the font as it is, and later changes of <see cref="EditorFontSize"/> no longer reach
    /// this editor.
    /// </summary>
    public string? PlainFontFamily
    {
        get => _plainFontFamily;
        set
        {
            if (_plainFontFamily == value) return;
            _plainFontFamily = value;
            if (!_closed) ApplyFont(_plain);
        }
    }

    /// <summary>
    /// The font the formatted editor's text has where nothing else is set (headings and code
    /// have their own). Until one is set the editor has the control's own font. Setting null
    /// afterwards leaves the font as it is, and later changes of <see cref="EditorFontSize"/>
    /// no longer reach this editor.
    /// </summary>
    public string? FormattedFontFamily
    {
        get => _formattedFontFamily;
        set
        {
            // Only when it changes, and only the formatted editor: giving that control a font
            // sets every character in it to the font, which would undo a code font.
            if (_formattedFontFamily == value) return;
            _formattedFontFamily = value;
            if (!_closed && _formatted != null) ApplyFont(_formatted);
        }
    }

    /// <summary>
    /// The size of ordinary text in both forms, in WPF's units (1/96 inch). Zero, the default,
    /// leaves the control's own. The size goes with a family: it is applied to an editor only
    /// once that editor's family has been set.
    /// </summary>
    public double EditorFontSize
    {
        get => _fontSize;
        set
        {
            if (_fontSize == value) return;
            _fontSize = value;
            ApplyFonts();
        }
    }

    /// <summary>
    /// The key that puts the keyboard in the editor, as text ("Alt+Y"), reported to assistive
    /// technology as the editor's shortcut key. The editor does not handle the key: the app
    /// does, and says here what it is. Null or empty for none.
    /// </summary>
    public string? AcceleratorKey
    {
        get => _acceleratorKey;
        set
        {
            _acceleratorKey = value;
            if (_closed) return;
            foreach (var host in Hosts()) host.SetAcceleratorKey(value);
        }
    }

    /// <summary>
    /// Whether Windows marks misspellings in the editor with its own underlines. Windows'
    /// checker also corrects words as they are typed when this is on, so an app with spelling
    /// of its own leaves it off. Off by default.
    /// </summary>
    public bool ShowsWindowsSpelling
    {
        get => _spellingMarks ?? false;
        set
        {
            _spellingMarks = value;
            if (_closed) return;
            foreach (var host in Hosts()) host.IsSpellCheckEnabled = value;
        }
    }

    private void ApplyFonts()
    {
        if (_closed) return;
        foreach (var host in Hosts()) ApplyFont(host);
    }

    private void ApplyFont(WinUiEditorHost host)
    {
        string? family = ReferenceEquals(host, _plain) ? _plainFontFamily : _formattedFontFamily;
        if (!string.IsNullOrEmpty(family)) host.SetFont(family, _fontSize);
    }

    /// <summary>Gives an inner editor that has just been made everything set so far.</summary>
    private void ApplyAppearance(WinUiEditorHost host, bool formatted)
    {
        if (_colors is { } c) host.ApplyColors(c.Background, c.Foreground, c.Border, c.Accent);
        string? family = formatted ? _formattedFontFamily : _plainFontFamily;
        if (!string.IsNullOrEmpty(family)) host.SetFont(family, _fontSize);
        if (!string.IsNullOrEmpty(_acceleratorKey)) host.SetAcceleratorKey(_acceleratorKey);
        if (_spellingMarks is { } on) host.IsSpellCheckEnabled = on;
    }
}

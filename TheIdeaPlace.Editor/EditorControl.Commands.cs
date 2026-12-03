using System.Windows;
using System.Windows.Input;

namespace TheIdeaPlace.Editor;

/// <summary>
/// One thing the editor can be told to do, as an app shows it: in a menu, a command palette, a
/// list of keys.
/// </summary>
/// <param name="Id">The name an app runs it by (<see cref="EditorControl.Run"/>): <c>format.bold</c>.</param>
/// <param name="Group">The menu it belongs in: <c>Edit</c> or <c>Format</c>.</param>
/// <param name="Title">What it is called: <c>Bold</c>.</param>
/// <param name="MenuText">The title with its access key marked the way WPF menus mark it: <c>_Bold</c>.</param>
/// <param name="Key">Its default key.</param>
/// <param name="Modifiers">The modifiers held with <paramref name="Key"/>.</param>
/// <param name="NeedsFormatted">True when it only applies in the formatted editor.</param>
/// <param name="KeyIsEditing">
/// True when the key is one of the editor's ordinary editing keys (Ctrl+Z, Ctrl+C). The editor
/// acts on these itself whenever the app's <see cref="EditorControl.KeyRouter"/> has not taken
/// the key; they are not looked up among the command keys.
/// </param>
/// <param name="StartsGroup">True when a menu would put a separator before it.</param>
public sealed record EditorCommand(string Id, string Group, string Title, string MenuText, Key Key, ModifierKeys Modifiers,
    bool NeedsFormatted, bool KeyIsEditing, bool StartsGroup);

/// <summary>What kind of thing the editor is telling the app (<see cref="EditorControl.Said"/>).</summary>
public enum EditorMessageKind
{
    /// <summary>What a command just did: "Bold on".</summary>
    Result,

    /// <summary>Why something did not happen, or how to do it: "Bold is for the formatted editor."</summary>
    Hint,

    /// <summary>
    /// Where the caret now is, when it has moved into a different kind of paragraph: "Heading 2",
    /// "Bullet list item", "Table cell, row 1, column 2". An app that announces these does so
    /// only if the user has asked to hear formatting while moving through the text. The message
    /// carries the same thing as facts (<see cref="EditorMessage.Location"/>,
    /// <see cref="EditorMessage.PreviousLocation"/>), for an app that words it itself.
    /// </summary>
    Location,
}

/// <summary>What led the editor to say something (<see cref="EditorMessage.Source"/>).</summary>
public enum EditorMessageSource
{
    /// <summary>A command run through <see cref="EditorControl.Run"/>, or by its default key.</summary>
    Command,

    /// <summary>A key the editor handled itself while editing: Enter, Tab, Backspace, Delete.</summary>
    Key,

    /// <summary>The caret moving.</summary>
    Caret,
}

/// <summary>
/// Something the editor has to tell the user (<see cref="EditorControl.Said"/>). The kind and
/// the source together let an app decide whether and how to pass it on: an app may speak a
/// command's result after its menu has closed, and a key's result at once.
/// </summary>
/// <param name="Text">The words: "Bold on", "Heading 2", "Start of cell".</param>
/// <param name="Kind">What sort of message it is.</param>
/// <param name="Source">What led to it.</param>
/// <param name="Key">The key, when <paramref name="Source"/> is a key: Enter, Tab, Backspace or Delete.</param>
public sealed record EditorMessage(string Text, EditorMessageKind Kind, EditorMessageSource Source, Key Key = Key.None)
{
    /// <summary>
    /// For a message about where the caret is (<see cref="EditorMessageKind.Location"/>): the
    /// kind of paragraph the caret is now in, as facts. <see cref="Text"/> is this location's
    /// own words (<see cref="EditorLocation.Describe"/>). Null for every other kind of message.
    /// </summary>
    public EditorLocation? Location { get; init; }

    /// <summary>
    /// For a message about where the caret is: the kind of paragraph the caret was in before,
    /// so an app can say what was left ("out of list", "end of quote") as well as what was
    /// entered. It is where the caret was last known to be: the paragraph it moved from, or,
    /// after the document was changed by code, the paragraph that left it in. Null for every
    /// other kind of message.
    /// </summary>
    public EditorLocation? PreviousLocation { get; init; }
}

/// <summary>A link to put in: the text to show and the address it goes to.</summary>
public sealed record EditorLink(string Text, string Url);

public sealed partial class EditorControl
{
    private const ModifierKeys Ctrl = ModifierKeys.Control, Shift = ModifierKeys.Shift, Alt = ModifierKeys.Alt;

    private static readonly EditorCommand[] AllCommands =
    {
        new("edit.undo", "Edit", "Undo", "_Undo", Key.Z, Ctrl, false, true, false),
        new("edit.redo", "Edit", "Redo", "_Redo", Key.Y, Ctrl, false, true, false),
        new("edit.cut", "Edit", "Cut", "Cu_t", Key.X, Ctrl, false, true, true),
        new("edit.copy", "Edit", "Copy", "_Copy", Key.C, Ctrl, false, true, false),
        new("edit.paste", "Edit", "Paste", "_Paste", Key.V, Ctrl, false, true, false),
        new("edit.selectAll", "Edit", "Select All", "Select _All", Key.A, Ctrl, false, true, false),
        // Moving by heading: what a screen reader's own heading keys do in a web page and
        // cannot do in an edit field. H is those keys' letter, and Ctrl+Alt is where the
        // heading commands below already are (Ctrl+Alt+1 to 6). Ctrl+Alt with the arrow keys
        // or the Page keys would have read better, and screen readers use both.
        new("edit.nextHeading", "Edit", "Next Heading", "_Next Heading", Key.H, Ctrl | Alt, true, false, true),
        new("edit.previousHeading", "Edit", "Previous Heading", "Previous _Heading", Key.H, Ctrl | Alt | Shift, true, false, false),

        new("format.bold", "Format", "Bold", "_Bold", Key.B, Ctrl, true, false, false),
        new("format.italic", "Format", "Italic", "_Italic", Key.I, Ctrl, true, false, false),
        new("format.underline", "Format", "Underline", "_Underline", Key.U, Ctrl, true, false, false),
        new("format.strikethrough", "Format", "Strikethrough", "_Strikethrough", Key.X, Ctrl | Shift, true, false, false),
        new("format.clear", "Format", "Clear Formatting", "_Clear Formatting", Key.Space, Ctrl, true, false, false),
        new("format.normal", "Format", "Normal Text", "_Normal Text", Key.D0, Ctrl | Alt, true, false, true),
        new("format.heading1", "Format", "Heading 1", "Heading _1", Key.D1, Ctrl | Alt, true, false, false),
        new("format.heading2", "Format", "Heading 2", "Heading _2", Key.D2, Ctrl | Alt, true, false, false),
        new("format.heading3", "Format", "Heading 3", "Heading _3", Key.D3, Ctrl | Alt, true, false, false),
        new("format.heading4", "Format", "Heading 4", "Heading _4", Key.D4, Ctrl | Alt, true, false, false),
        new("format.heading5", "Format", "Heading 5", "Heading _5", Key.D5, Ctrl | Alt, true, false, false),
        new("format.heading6", "Format", "Heading 6", "Heading _6", Key.D6, Ctrl | Alt, true, false, false),
        new("format.bulletList", "Format", "Bullet List", "Bullet _List", Key.L, Ctrl | Shift, true, false, true),
        new("format.numberedList", "Format", "Numbered List", "Nu_mbered List", Key.N, Ctrl | Shift, true, false, false),
        new("format.quote", "Format", "Quote", "_Quote", Key.D9, Ctrl | Shift, true, false, false),

        new("insert.link", "Insert", "Insert Link…", "Insert _Link…", Key.L, Ctrl, true, false, false),
    };

    // The default keys are the ones QuickMail's message window has always had for these
    // commands, so a person's hands find the same keys in every app that hosts the editor.

    /// <summary>
    /// Every command the editor has, in menu order. The list does not change while the app runs;
    /// whether a command applies right now is <see cref="CanRun"/>.
    /// </summary>
    public static IReadOnlyList<EditorCommand> Commands { get; } = Array.AsReadOnly(AllCommands);

    /// <summary>
    /// Whether the editor acts on its commands' default keys itself, after
    /// <see cref="KeyRouter"/> has declined a key. On by default. An app that lets its users
    /// rebind keys turns this off and calls <see cref="Run"/> from its own key handling.
    /// </summary>
    public bool HandlesDefaultKeys { get; set; } = true;

    /// <summary>
    /// The editor has something to tell the user: what a command did, or why it did nothing. The
    /// editor never announces anything itself. The app decides what to do with it: show it, pass
    /// it to a screen reader under the user's own announcement settings, or drop it.
    /// </summary>
    public event Action<EditorMessage>? Said;

    /// <summary>
    /// A command or an editing key changed the document in a way that may not change its text or
    /// move the caret: a paragraph left a quote or a list, a list item changed level. Raised
    /// after the change, alongside whatever <see cref="TextChanged"/> and
    /// <see cref="SelectionChanged"/> report. An app marks its document edited here.
    /// </summary>
    public event EventHandler? Edited;

    /// <summary>
    /// Asks the user for a link, for Insert Link. It is given the selected text, to offer as the
    /// text to show, and returns the link, or null when the user cancelled. Left unset, the editor
    /// shows its own dialog. An app sets it to use a dialog of its own.
    /// </summary>
    public Func<string, EditorLink?>? LinkDialog { get; set; }

    /// <summary>Whether the command applies now. False for an unknown id.</summary>
    public bool CanRun(string id)
    {
        var command = Find(id);
        return command != null && !_closed
            && (!command.NeedsFormatted || Format == EditorFormat.Markdown || FormattedDocument != null);
    }

    /// <summary>
    /// Runs a command. Returns false, and says why through <see cref="Said"/>, when it does not
    /// apply now. Throws for an id the editor does not have: that is a mistake in the app.
    /// </summary>
    public bool Run(string id)
    {
        var command = Find(id) ?? throw new ArgumentException($"The editor has no command '{id}'.", nameof(id));
        if (_closed) return false;
        // Straight to the editor, not through the app's key router: the app may have mapped this
        // key to this command.
        if (command.KeyIsEditing) return Active.PerformEditingKey(command.Key, command.Modifiers);

        if (command.Id == "insert.link") return InsertLink(command);
        if (command.Id == "edit.nextHeading") return GoToHeading(command, forward: true);
        if (command.Id == "edit.previousHeading") return GoToHeading(command, forward: false);

        if (Format == EditorFormat.Markdown)
        {
            if (!Active.HasFocus) Active.FocusWhenReady();
            return RunInMarkdown(command);
        }

        var document = FormattedDocument;
        if (document == null)
        {
            Said?.Invoke(new EditorMessage($"{command.Title} is for the formatted editor.", EditorMessageKind.Hint, EditorMessageSource.Command));
            return false;
        }
        // A command run from a menu, a toolbar or a palette acts on the editor wherever the
        // keyboard was, and leaves it in the editor.
        if (!Active.HasFocus) Active.FocusWhenReady();

        string result = command.Id switch
        {
            "format.bold" => OnOff("Bold", document.ToggleBold()),
            "format.italic" => OnOff("Italic", document.ToggleItalic()),
            "format.underline" => OnOff("Underline", document.ToggleUnderline()),
            "format.strikethrough" => OnOff("Strikethrough", document.ToggleStrikethrough()),
            "format.clear" => Clear(document),
            "format.heading1" => Heading(document, 1),
            "format.heading2" => Heading(document, 2),
            "format.heading3" => Heading(document, 3),
            "format.heading4" => Heading(document, 4),
            "format.heading5" => Heading(document, 5),
            "format.heading6" => Heading(document, 6),
            "format.normal" => Normal(document),
            "format.bulletList" => OnOff("Bullet list", document.ToggleList(ordered: false)),
            "format.numberedList" => OnOff("Numbered list", document.ToggleList(ordered: true)),
            "format.quote" => Quote(document),
            _ => throw new InvalidOperationException($"The command '{command.Id}' is listed but not carried out."),
        };
        Edited?.Invoke(this, EventArgs.Empty);
        Said?.Invoke(new EditorMessage(result, EditorMessageKind.Result, EditorMessageSource.Command));
        return true;
    }

    /// <summary>
    /// Insert Link: asks for the link (the app's dialog, or the editor's own), puts it in place of
    /// the selection, as formatted text or as Markdown, and leaves the keyboard in the editor
    /// whether or not a link went in.
    /// </summary>
    private bool InsertLink(EditorCommand command)
    {
        bool markdown = Format == EditorFormat.Markdown;
        var document = FormattedDocument;
        if (!markdown && document == null)
        {
            Said?.Invoke(new EditorMessage($"{command.Title.TrimEnd('…')} is for the formatted editor.", EditorMessageKind.Hint, EditorMessageSource.Command));
            return false;
        }

        string selected = (markdown ? _plain.SelectedText : document!.SelectedText()).Trim();
        var link = LinkDialog != null ? LinkDialog(selected) : InsertLinkWindow.Ask(Window.GetWindow(this), selected);
        if (link == null)
        {
            Active.FocusWhenReady();
            return false;
        }

        if (markdown)
        {
            var text = _plain;
            ApplyMarkdownEdit(MarkdownEditing.InsertLink(text.Text, text.SelectionStart, text.SelectionLength, link.Text, link.Url));
        }
        else
        {
            document!.InsertLink(link.Text, link.Url);
        }
        Active.FocusWhenReady();
        if (!markdown) Edited?.Invoke(this, EventArgs.Empty);
        Said?.Invoke(new EditorMessage("Link inserted", EditorMessageKind.Result, EditorMessageSource.Command));
        return true;
    }

    /// <summary>
    /// Next Heading and Previous Heading: the caret goes to the start of the nearest heading's
    /// line after, or before, the paragraph it is in, and the line is scrolled into view. From
    /// inside a heading, Previous Heading goes to the heading before it, not to its own start.
    /// Nothing is edited, so Undo is as it was.
    ///
    /// <para>In the formatted editor the move is a move like any other: where the caret now is
    /// is reported as for an arrow key (<see cref="EditorMessageKind.Location"/>), under
    /// <see cref="ReportedStructure"/>, <see cref="HeadingReports"/> and
    /// <see cref="ReportsLocation"/>. Nothing more is said for the command itself. In Markdown
    /// a heading is a line that starts with one to six # and a space (after any quote marks,
    /// and not inside a fenced code block); there is no report there, as for any move in
    /// Markdown.</para>
    ///
    /// <para>With no heading in that direction the caret stays where it is, the command
    /// returns false and a hint says so: "No next heading", "No previous heading".</para>
    /// </summary>
    private bool GoToHeading(EditorCommand command, bool forward)
    {
        bool markdown = Format == EditorFormat.Markdown;
        var document = FormattedDocument;
        if (!markdown && document == null)
        {
            Said?.Invoke(new EditorMessage($"{command.Title} is for the formatted editor.", EditorMessageKind.Hint, EditorMessageSource.Command));
            return false;
        }
        if (!Active.HasFocus) Active.FocusWhenReady();

        bool moved;
        if (markdown)
        {
            var text = _plain;
            int at = MarkdownEditing.FindHeading(text.Text, text.CaretIndex, forward);
            moved = at >= 0;
            if (moved)
            {
                text.Select(at, 0);
                text.ScrollTo(at);
            }
        }
        else
        {
            moved = document!.GoToHeading(forward);
        }
        if (!moved)
            Said?.Invoke(new EditorMessage(forward ? "No next heading" : "No previous heading", EditorMessageKind.Hint, EditorMessageSource.Command));
        return moved;
    }

    /// <summary>
    /// A format command in Markdown: the Markdown for it is written into the text, as one undo
    /// step, and the result is reported in the same words as in the formatted editor.
    /// </summary>
    private bool RunInMarkdown(EditorCommand command)
    {
        var text = _plain;
        string all = text.Text;
        int start = text.SelectionStart, length = text.SelectionLength;
        MarkdownEdit edit;
        string result;
        switch (command.Id)
        {
            case "format.bold":
                edit = MarkdownEditing.ToggleInline(all, start, length, "**");
                result = OnOff("Bold", edit.TurnedOn);
                break;
            case "format.italic":
                edit = MarkdownEditing.ToggleInline(all, start, length, "*");
                result = OnOff("Italic", edit.TurnedOn);
                break;
            case "format.strikethrough":
                edit = MarkdownEditing.ToggleInline(all, start, length, "~~");
                result = OnOff("Strikethrough", edit.TurnedOn);
                break;
            case "format.underline":
                // Markdown has no underline. A result, as QuickMail has always given it: it is
                // what the command did, and is heard by someone who has hints turned off.
                Said?.Invoke(new EditorMessage("Underline is not available in Markdown. Use HTML mode for underline.", EditorMessageKind.Result, EditorMessageSource.Command));
                return false;
            case "format.normal":
                edit = MarkdownEditing.SetNormalText(all, start, length);
                result = "Normal text";
                break;
            case "format.quote":
                edit = MarkdownEditing.ToggleQuote(all, start, length);
                result = OnOff("Quote", edit.TurnedOn);
                break;
            case "format.bulletList":
                edit = MarkdownEditing.ToggleListPrefix(all, start, length, ordered: false);
                result = OnOff("Bullet list", edit.TurnedOn);
                break;
            case "format.numberedList":
                edit = MarkdownEditing.ToggleListPrefix(all, start, length, ordered: true);
                result = OnOff("Numbered list", edit.TurnedOn);
                break;
            case "format.clear":
                edit = MarkdownEditing.ClearFormatting(all, start, length);
                result = "Formatting cleared";
                break;
            default:
                if (!command.Id.StartsWith("format.heading", StringComparison.Ordinal))
                    throw new InvalidOperationException($"The command '{command.Id}' is listed but not carried out in Markdown.");
                int level = command.Id[^1] - '0';
                edit = MarkdownEditing.ToggleHeading(all, text.CaretIndex, level);
                result = edit.TurnedOn ? $"Heading {level}" : "Normal text";
                break;
        }
        // No Edited here: in Markdown a change is a change to the text, which TextChanged reports,
        // and a command that leaves the text as it was (Normal Text on a normal line) has not
        // edited anything.
        ApplyMarkdownEdit(edit);
        Said?.Invoke(new EditorMessage(result, EditorMessageKind.Result, EditorMessageSource.Command));
        return true;
    }

    private void ApplyMarkdownEdit(MarkdownEdit edit)
    {
        var text = _plain;
        text.Select(edit.ReplaceStart, edit.ReplaceLength);
        text.SelectedText = edit.Replacement;
        text.Select(edit.SelectionStart, edit.SelectionLength);
    }

    /// <summary>
    /// Tab and Shift+Tab in the plain editor: in Markdown, on a list item, they change its
    /// level. Anything else is left to the editor (a tab character, or moving focus back).
    /// </summary>
    private bool MarkdownTab(bool shift)
    {
        if (Format != EditorFormat.Markdown) return false;
        var text = _plain;
        var edit = shift
            ? MarkdownEditing.DedentListItem(text.Text, text.CaretIndex)
            : MarkdownEditing.IndentListItem(text.Text, text.CaretIndex);
        if (!edit.HasValue) return false;
        ApplyMarkdownEdit(edit.Value);
        return true;
    }

    private static EditorCommand? Find(string id) => Array.Find(AllCommands, c => c.Id == id);

    // The words are the ones QuickMail's message window has always used for these results, so
    // nothing a person hears changes when QuickMail takes them from here.
    private static string OnOff(string what, bool on) => on ? $"{what} on" : $"{what} off";

    private static string Heading(RichEditDocument document, int level) =>
        document.ToggleHeading(level) ? $"Heading {level}" : "Normal text";

    private static string Normal(RichEditDocument document)
    {
        document.SetNormal();
        return "Normal text";
    }

    private static string Clear(RichEditDocument document)
    {
        document.ClearFormatting();
        return "Formatting cleared";
    }

    private static string Quote(RichEditDocument document)
    {
        var (depth, off) = document.ToggleQuote();
        return depth == 0 ? "Quote off"
            : !off && depth == 1 ? "Quote on"
            : !off ? $"Quote on, level {depth}"
            : $"Quote, level {depth}";
    }

    /// <summary>
    /// A key pressed in the editor: the app first, then the editor's own command keys. Editing
    /// keys are not looked up here; the editor's key handling takes those after this returns false.
    /// </summary>
    private bool RouteKey(Key key, ModifierKeys modifiers)
    {
        if (_keyRouter?.Invoke(key, modifiers) == true) return true;
        if (!HandlesDefaultKeys) return false;
        var command = Array.Find(AllCommands, c => !c.KeyIsEditing && c.Key == key && c.Modifiers == modifiers);
        if (command == null) return false;
        Run(command.Id);
        return true;
    }
}

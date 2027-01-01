using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using QuickMail.Controls;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;
using QuickMail.ViewModels;

namespace QuickMail.Views;

/// <summary>
/// Modeless editor for a locally-created calendar appointment. Modeless per the CLAUDE.md modal
/// rules — an editable-text dialog opened over the main window's live WebView2 reading pane must
/// not use <c>ShowDialog()</c>. Escape / Cancel / Ctrl+Enter and the command palette are wired
/// explicitly because a modeless window has no <c>DialogResult</c>.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001", Justification = "_suggestions is disposed in OnClosed; WPF never calls Dispose on a Window, so implementing IDisposable would be dead code.")]
public partial class EventEditorWindow : Window
{
    private readonly EventEditorViewModel _vm;
    private readonly CommandRegistry _registry = new();

    /// <summary>The commands of this window, for tests.</summary>
    internal CommandRegistry Commands => _registry;

    // Address book suggestions for the Invite field (#869), the same ones compose's To field
    // offers. Null where no contact service is given (the XAML tests).
    private readonly AddressSuggestionController? _suggestions;

    /// <summary>The Invite field's suggestions, for tests.</summary>
    internal AddressSuggestionController? Suggestions => _suggestions;

    /// <param name="configService">Settings → Composing's address suggestion choices (#1037); null suggests
    /// from the address book only.</param>
    /// <param name="recipientHistory">People remembered from sent mail, suggested when Settings say so.</param>
    /// <param name="sounds">Plays the address suggestion sounds; null for none.</param>
    public EventEditorWindow(EventEditorViewModel vm, IContactService? contactService = null,
        IConfigService? configService = null, IRecipientHistory? recipientHistory = null, ISoundService? sounds = null)
    {
        _vm = vm;
        DataContext = vm;
        InitializeComponent();

        if (contactService != null)
        {
            _suggestions = new AddressSuggestionController(this, contactService, InviteSuggestionPopup, InviteSuggestionList,
                recipientHistory, configService is null ? null : () => SuggestionSources.From(configService.Load()), sounds);
            _suggestions.Attach(new TextBoxAddressEntry(InviteBox, Strings.EventEditor_InviteName));
        }
        Closed += (_, _) => _suggestions?.Dispose();

        _vm.Saved += _ => Close();
        _vm.Cancelled += Close;
        _vm.AnnouncementRequested += (text, category) =>
            AccessibilityHelper.Announce(this, text, category: category);
        _vm.FieldFocusRequested += FocusField;

        RegisterPaletteCommands();

        Loaded += (_, _) =>
        {
            TitleBox.Focus();
            TitleBox.SelectAll();
            AccessibilityHelper.Announce(this, OpeningHint(vm.IsRecurringEdit),
                category: AnnouncementCategory.Hint);
        };
    }

    /// <summary>
    /// The tip announced on opening. Two whole strings rather than a prefix joined to the common
    /// part, so a translation can word the repeating-event version as one passage.
    /// </summary>
    internal static string OpeningHint(bool recurringEdit) =>
        recurringEdit ? Strings.EventEditor_HintRecurring : Strings.EventEditor_Hint;

    private void RegisterPaletteCommands()
    {
        _registry.Register(new CommandDefinition(
            id: "editor.save", category: Strings.Commands_CategoryCalendar, title: Strings.EventEditor_CommandSave,
            execute: Save,
            defaultKey: Key.Enter, defaultModifiers: ModifierKeys.Control));
        _registry.Register(new CommandDefinition(
            id: "editor.cancel", category: Strings.Commands_CategoryCalendar, title: Strings.Common_Cancel,
            execute: () => _vm.CancelCommand.Execute(null),
            defaultKey: Key.Escape, defaultModifiers: ModifierKeys.None));
    }

    /// <summary>
    /// Enter with no modifiers, in Invite, while its suggestions show: choose the first. Any other
    /// key, or Enter anywhere else or with the list closed, is left to mean what it usually does.
    /// </summary>
    internal bool TryChooseSuggestionOnEnter(Key key, ModifierKeys modifiers, bool inInvite)
        => key == Key.Enter && modifiers == ModifierKeys.None && inInvite && _suggestions?.AcceptTabChoice() == true;

    /// <summary>Every way of saving comes here, so that a date still being typed is used (#1600).</summary>
    private void Save()
    {
        if (DateTimeField.CommitFocused(this)) _vm.SaveCommand.Execute(null);
    }

    private void Save_Click(object sender, RoutedEventArgs e) => Save();

    // A click would take focus out of the field first, which refuses the entry, and then go on all the same. So
    // would the second click of a double-click.
    private void Save_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e) =>
        e.Handled = e.ClickCount > 1 || !DateTimeField.CommitFocused(this);

    private void Cancel_Click(object sender, RoutedEventArgs e) => _vm.CancelCommand.Execute(null);

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Ctrl+Shift+P — command palette (framework-level; cannot dispatch through itself).
        if (e.Key == Key.P && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            e.Handled = true;
            new CommandPaletteWindow(_registry) { Owner = this }.ShowDialog();
            return;
        }

        // F6 / Shift+F6 — cycle the logical field groups (framework-level, like the palette).
        if (e.Key == Key.F6)
        {
            e.Handled = true;
            CycleFocus(forward: Keyboard.Modifiers != ModifierKeys.Shift);
            return;
        }

        // Enter in Invite while its suggestions show picks the first one, as choosing from the
        // list would, rather than saving with the half-typed address the list was offering to
        // complete. With the list closed, Enter saves as everywhere else in the editor.
        if (TryChooseSuggestionOnEnter(e.Key, Keyboard.Modifiers, InviteBox.IsKeyboardFocusWithin))
        {
            e.Handled = true;
            return;
        }

        // Escape while a ComboBox dropdown is open: let the control consume it (the
        // modeless-dialog Escape guard in CLAUDE.md). The two DatePickers that used to be listed
        // here are gone — their date entry is now a plain editable field with no popup at all.
        if (e.Key == Key.Escape
            && (RepeatCombo.IsDropDownOpen || SaveTargetCombo.IsDropDownOpen || _suggestions?.IsOpen == true))
            return;

        // Registry dispatch (ComposeWindow pattern) — so editor.save / editor.cancel rebindings
        // in the keyboard customizations dialog actually take effect.
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var cmd = _registry.FindByGesture(key, Keyboard.Modifiers);
        if (cmd != null && (cmd.IsAvailable?.Invoke() ?? true))
        {
            e.Handled = true;
            // Once for a key held down: a save that was just refused would go through on the repeat (#1600).
            if (!e.IsRepeat) cmd.Execute();
        }
    }

    /// <summary>
    /// Puts focus on the field a refused save blamed, and selects its text so a correction can be
    /// typed straight over it. Focus movement is announced by the screen reader as ordinary
    /// navigation, which is why it still tells the user something when every QuickMail
    /// announcement setting is switched off.
    /// </summary>
    private void FocusField(EditorField field)
    {
        Control? target = field switch
        {
            EditorField.Title => TitleBox,
            EditorField.Start => StartDateField,
            EditorField.End => EndDateField,
            EditorField.Repeat => RepeatCombo,
            EditorField.RepeatInterval => RepeatIntervalField,
            EditorField.RepeatUntil => RepeatUntilField,
            EditorField.SaveTarget => SaveTargetCombo,
            EditorField.Invite => InviteBox,
            _ => null,
        };
        if (target is null) return;

        target.Focus();
        if (target == InviteBox)
        {
            // Just the bad address, so typing the correction leaves the others alone.
            var at = EntryStart(InviteBox.Text, _vm.InvalidInviteEntry);
            if (at >= 0)
                InviteBox.Select(at, _vm.InvalidInviteEntry.Length);
            else
                InviteBox.CaretIndex = InviteBox.Text.Length;
        }
        else if (target is TextBox box)
        {
            box.SelectAll();
        }
    }

    /// <summary>
    /// Where <paramref name="entry"/> stands as a whole entry of the Invite text — bounded by the
    /// start or end, a separator or a space — so "bob" is not found inside "bob.lee@example.com".
    /// -1 when it is not there.
    /// </summary>
    private static int EntryStart(string text, string entry)
    {
        if (entry.Length == 0) return -1;
        static bool Edge(char c) => c is ';' or ',' or ' ';
        for (var at = text.IndexOf(entry, System.StringComparison.Ordinal); at >= 0;
             at = text.IndexOf(entry, at + 1, System.StringComparison.Ordinal))
        {
            var end = at + entry.Length;
            if ((at == 0 || Edge(text[at - 1])) && (end == text.Length || Edge(text[end])))
                return at;
        }
        return -1;
    }

    /// <summary>Cycles focus across the editor's logical stops: Title → Start → Invite → Notes → Save.</summary>
    private void CycleFocus(bool forward)
    {
        Control[] stops = { TitleBox, StartDateField, InviteBox, NotesBox, SaveButton };
        var current = System.Array.FindIndex(stops, c => c.IsKeyboardFocusWithin);
        if (current < 0) current = 0;
        var next = forward
            ? (current + 1) % stops.Length
            : (current - 1 + stops.Length) % stops.Length;
        stops[next].Focus();
    }
}

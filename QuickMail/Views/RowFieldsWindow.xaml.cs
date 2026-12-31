using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;
using QuickMail.ViewModels;

namespace QuickMail.Views;

/// <summary>
/// Lets the user choose which fields each kind of message list row speaks, and in what order.
///
/// <para>Modeless (see the modal-dialog rules in CLAUDE.md): it is opened over the main window's
/// live WebView2, so a nested modal message loop is not safe here. That costs the automatic
/// Escape/IsCancel behaviour, which is wired explicitly below.</para>
///
/// <para>There is no OK/Cancel: every change saves immediately, which is also what re-speaks the
/// rows behind this window — the user can leave it open, reorder, and hear the result by arrowing
/// the list.</para>
/// </summary>
public partial class RowFieldsWindow : Window
{
    private readonly RowFieldsViewModel _vm;
    private readonly CommandRegistry _localRegistry = new();

    public RowFieldsWindow(RowFieldsViewModel vm)
    {
        _vm = vm;
        InitializeComponent();
        DataContext = vm;

        RegisterLocalCommands();

        _vm.AnnouncementRequested += OnAnnouncement;

        CloseButton.Click += (_, _) => Close();
        FieldList.PreviewKeyDown += FieldList_PreviewKeyDown;
        WordBox.GotKeyboardFocus += WordBox_GotKeyboardFocus;
        // A word still waiting out its typing pause goes to the field it was typed for before
        // focus can move to the list and select another one.
        WordBox.LostKeyboardFocus      += FlushWord;
        FalseWordBox.LostKeyboardFocus += FlushWord;

        Loaded += (_, _) =>
        {
            FocusPane(FieldList);
            // Only the non-obvious gesture. Space on a check box is standard and the platform
            // reports the result, so saying so here would be telling the user what they know.
            AccessibilityHelper.Announce(this,
                Strings.RowFields_ReorderHint,
                interrupt: false, category: AnnouncementCategory.Hint);
        };
    }

    /// <summary>
    /// Results interrupt; hints do not. A hint here rides on a selection change — the field note
    /// fires as the user arrows the list — so interrupting would replace the field name the
    /// platform is speaking with the note about it, which is the wrong half to lose.
    /// </summary>
    private void OnAnnouncement(string text, AnnouncementCategory category) =>
        AccessibilityHelper.Announce(this, text,
            interrupt: category != AnnouncementCategory.Hint, category: category);

    private void RegisterLocalCommands()
    {
        _localRegistry.Register(new CommandDefinition(
            "rowfields.moveup", Strings.Commands_CategoryView, Strings.RowFields_CmdMoveUp,
            () => _vm.MoveUpCommand.Execute(null),
            isAvailable: () => _vm.CanMoveUp));
        _localRegistry.Register(new CommandDefinition(
            "rowfields.movedown", Strings.Commands_CategoryView, Strings.RowFields_CmdMoveDown,
            () => _vm.MoveDownCommand.Execute(null),
            isAvailable: () => _vm.CanMoveDown));
        _localRegistry.Register(new CommandDefinition(
            "rowfields.toggle", Strings.Commands_CategoryView, Strings.RowFields_CmdToggle,
            ToggleSelectedField,
            isAvailable: () => _vm.HasSelection));
        _localRegistry.Register(new CommandDefinition(
            "rowfields.reset", Strings.Commands_CategoryView, Strings.RowFields_CmdReset,
            () => _vm.ResetDefaultsCommand.Execute(null)));
        _localRegistry.Register(new CommandDefinition(
            "rowfields.labels", Strings.Commands_CategoryView, Strings.RowFields_CmdLabels,
            () => _vm.ShowFieldLabels = !_vm.ShowFieldLabels));
        _localRegistry.Register(new CommandDefinition(
            "rowfields.defaultword", Strings.Commands_CategoryView, Strings.RowFields_CmdDefaultWord,
            () => _vm.RestoreDefaultWordCommand.Execute(null),
            isAvailable: () => _vm.HasSelection));
        // The Between fields choices (#802), so the palette offers everything the window does.
        _localRegistry.Register(new CommandDefinition(
            "rowfields.separator.period", Strings.Commands_CategoryView, Strings.RowFields_CmdSeparatorPeriod,
            () => ChooseSeparator(RowFieldSeparator.Period)));
        _localRegistry.Register(new CommandDefinition(
            "rowfields.separator.comma", Strings.Commands_CategoryView, Strings.RowFields_CmdSeparatorComma,
            () => ChooseSeparator(RowFieldSeparator.Comma)));
        _localRegistry.Register(new CommandDefinition(
            "rowfields.separator.space", Strings.Commands_CategoryView, Strings.RowFields_CmdSeparatorSpace,
            () => ChooseSeparator(RowFieldSeparator.Space)));
        _localRegistry.Register(new CommandDefinition(
            "rowfields.close", Strings.Commands_CategoryView, Strings.RowFields_CmdClose,
            Close));
    }

    /// <summary>
    /// True while either drop-down is open. Escape then belongs to the drop-down, and closing the
    /// window on it instead was the first bug in #802's Between fields list.
    /// </summary>
    internal bool IsAnyDropDownOpen => RowTypeList.IsDropDownOpen || SeparatorList.IsDropDownOpen;

    private void ChooseSeparator(RowFieldSeparator separator) =>
        _vm.SelectedSeparator = _vm.Separators.First(s => s.Value == separator);

    private void ToggleSelectedField()
    {
        if (_vm.SelectedField is { } field) field.Enabled = !field.Enabled;
    }

    /// <summary>
    /// The rows are real check boxes, so keyboard focus lands on the check box rather than on the
    /// ListBoxItem. Selection has to follow it, because Move Up/Down act on the selected field.
    /// </summary>
    private void FieldCheckBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: RowFieldRow row })
            _vm.SelectedField = row;
    }

    private void FieldList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Space is deliberately NOT handled here: the check box toggles itself, and the platform
        // reports that state change. Intercepting it would mean re-announcing what is already said.

        // Reorder without leaving the list.
        if (Keyboard.Modifiers == ModifierKeys.Alt && e.SystemKey is Key.Up or Key.Down)
        {
            if (e.SystemKey == Key.Up) _vm.MoveUpCommand.Execute(null);
            else                       _vm.MoveDownCommand.Execute(null);
            FocusSelectedFieldContainer();
            e.Handled = true;
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled) return;

        if (e.Key == Key.F6)
        {
            CycleFocus(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
            e.Handled = true;
            return;
        }

        if (e.Key == Key.P && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            OpenCommandPalette();
            e.Handled = true;
            return;
        }

        // Modeless windows get no IsCancel handling, so Escape is wired by hand. Guarded so it
        // does not steal Escape from an open ComboBox dropdown — either one: this is a tunnelling
        // handler, so it runs before the dropdown sees the key.
        if (e.Key == Key.Escape)
        {
            if (IsAnyDropDownOpen) return;
            Close();
            e.Handled = true;
        }
    }

    private void CycleFocus(bool reverse)
    {
        UIElement[] panes = [RowTypeList, FieldList, OptionsPanel, PreviewBox, ButtonBar];
        int current = -1;
        for (int i = 0; i < panes.Length; i++)
        {
            if (panes[i].IsKeyboardFocusWithin) { current = i; break; }
        }
        int next = reverse
            ? (current <= 0 ? panes.Length - 1 : current - 1)
            : (current >= panes.Length - 1 ? 0 : current + 1);
        FocusPane(panes[next]);
    }

    private void FocusPane(UIElement pane)
    {
        if (ReferenceEquals(pane, FieldList))
        {
            FocusFieldRow(SelectedFieldIndex());
            return;
        }
        pane.Focus();
        if (pane is ComboBox or TextBox) return;   // focusable in their own right
        pane.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }

    /// <summary>Index of the field the move commands act on, or 0 when nothing is selected yet.</summary>
    private int SelectedFieldIndex()
    {
        var idx = _vm.SelectedField is { } f ? _vm.Fields.IndexOf(f) : -1;
        return idx >= 0 ? idx : 0;
    }

    private void FocusFieldRow(int index) => FieldList.FocusRow(index);

    /// <summary>
    /// After a move the container the user was on has been regenerated at a new index; re-focus the
    /// selected row so keyboard focus follows the field rather than staying at the old position.
    /// </summary>
    private void FocusSelectedFieldContainer() =>
        Dispatcher.InvokeAsync(() => FocusFieldRow(SelectedFieldIndex()),
            System.Windows.Threading.DispatcherPriority.Input);

    private void OpenCommandPalette()
    {
        var prev = Keyboard.FocusedElement as IInputElement;
        var palette = new CommandPaletteWindow(_localRegistry) { Owner = this };
        palette.ShowDialog();
        // FieldList.Focus() lands on a row rather than on the list container (#464). It is only
        // the fallback: `prev` normally wins, and a command that rebuilds the field list (Reset)
        // leaves `prev` detached, which this does not repair.
        (prev ?? FieldList).Focus();
    }

    private void WordBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) =>
        _vm.ExplainLabelWordIfSilent();

    private static void FlushWord(object sender, KeyboardFocusChangedEventArgs e) =>
        (sender as TextBox)?.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();

    /// <summary>
    /// The word boxes save after a short pause in typing (Binding.Delay), so a change typed just
    /// before Escape or Close would otherwise be lost: push it through first (#807).
    /// </summary>
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        WordBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        FalseWordBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _vm.AnnouncementRequested -= OnAnnouncement;
        FieldList.PreviewKeyDown  -= FieldList_PreviewKeyDown;
        WordBox.GotKeyboardFocus  -= WordBox_GotKeyboardFocus;
        WordBox.LostKeyboardFocus      -= FlushWord;
        FalseWordBox.LostKeyboardFocus -= FlushWord;
        base.OnClosed(e);
    }
}

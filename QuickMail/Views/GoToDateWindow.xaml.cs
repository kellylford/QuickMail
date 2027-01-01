using System.Windows;
using System.Windows.Input;
using QuickMail.Controls;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;
using QuickMail.ViewModels;

namespace QuickMail.Views;

/// <summary>
/// Modeless picker for jumping the calendar to a date. Modeless per the CLAUDE.md modal rules —
/// an editable-field dialog opened over the main window's live WebView2 reading pane must not use
/// <c>ShowDialog()</c>. Escape / Cancel / Enter and the command palette are wired explicitly
/// because a modeless window has no <c>DialogResult</c>.
/// </summary>
public partial class GoToDateWindow : Window
{
    private readonly GoToDateViewModel _vm;
    private readonly CommandRegistry _registry = new();

    /// <summary>The commands of this window, for tests.</summary>
    internal CommandRegistry Commands => _registry;

    public GoToDateWindow(GoToDateViewModel vm)
    {
        _vm = vm;
        DataContext = vm;
        InitializeComponent();

        _vm.Saved += _ => Close();
        _vm.Cancelled += Close;
        _vm.AnnouncementRequested += (text, category) =>
            AccessibilityHelper.Announce(this, text, category: category);

        RegisterPaletteCommands();

        Loaded += (_, _) =>
        {
            DateField.Focus();
            AccessibilityHelper.Announce(this, Strings.GoToDate_Hint,
                category: AnnouncementCategory.Hint);
        };
    }

    private void RegisterPaletteCommands()
    {
        _registry.Register(new CommandDefinition(
            id: "gotodate.confirm", category: Strings.Commands_CategoryCalendar, title: Strings.GoToDate_CommandGo,
            execute: Go,
            defaultKey: Key.Enter, defaultModifiers: ModifierKeys.Control));
        _registry.Register(new CommandDefinition(
            id: "gotodate.cancel", category: Strings.Commands_CategoryCalendar, title: Strings.Common_Cancel,
            execute: () => _vm.CancelCommand.Execute(null),
            defaultKey: Key.Escape, defaultModifiers: ModifierKeys.None));
    }

    /// <summary>Every way of going comes here, so that a date still being typed is used (#1600).</summary>
    private void Go()
    {
        if (DateTimeField.CommitFocused(this)) _vm.ConfirmCommand.Execute(null);
    }

    private void Go_Click(object sender, RoutedEventArgs e) => Go();

    // A click would take focus out of the field first, which refuses the entry, and then go on all the same. So
    // would the second click of a double-click.
    private void Go_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e) =>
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

        // F6 / Shift+F6 — cycle the logical stops (framework-level, like the palette).
        if (e.Key == Key.F6)
        {
            e.Handled = true;
            CycleFocus(forward: Keyboard.Modifiers != ModifierKeys.Shift);
            return;
        }

        // The DatePicker drop-down Escape guard that used to live here is gone with the picker
        // itself: the date field is a plain editable field with no popup to consume Escape.

        // Registry dispatch (ComposeWindow pattern) — so gotodate.confirm / gotodate.cancel
        // rebindings in the keyboard customizations dialog actually take effect.
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var cmd = _registry.FindByGesture(key, Keyboard.Modifiers);
        if (cmd != null && (cmd.IsAvailable?.Invoke() ?? true))
        {
            e.Handled = true;
            // Once for a key held down: a save that was just refused would go through on the repeat (#1600).
            if (!e.IsRepeat) cmd.Execute();
        }
    }

    /// <summary>Cycles focus across the picker's logical stops: Date → Go.</summary>
    private void CycleFocus(bool forward)
    {
        System.Windows.Controls.Control[] stops = { DateField, GoButton };
        var current = System.Array.FindIndex(stops, c => c.IsKeyboardFocusWithin);
        if (current < 0) current = 0;
        var next = forward
            ? (current + 1) % stops.Length
            : (current - 1 + stops.Length) % stops.Length;
        stops[next].Focus();
    }
}

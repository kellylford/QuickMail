using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;
using QuickMail.ViewModels;

namespace QuickMail.Views;

/// <summary>
/// The unified single-list rules manager (spec §20.7): one account picker over all accounts, one list
/// of the account's server + client rules, driven by <see cref="UnifiedRulesViewModel"/>. Modeless —
/// the editor it launches contains editable text over the reading pane, which must not run under a
/// nested modal loop (the GrabAddresses rule).
/// </summary>
public partial class UnifiedRulesWindow : Window
{
    private readonly UnifiedRulesViewModel _vm;
    private readonly IEnumerable<AccountModel> _accounts;
    private readonly IReadOnlyDictionary<Guid, List<MailFolderModel>> _cachedFolders;

    // Window-scoped command palette (Ctrl+Shift+P) — New Window Checklist. Every window action lives
    // here so it's discoverable, including ones with no default hotkey.
    private readonly CommandRegistry _registry = new();

    private readonly MailRule? _prefillTemplate;

    // Passed straight through to the rule editor, whose folder picker is the one that offers to
    // create a folder (issue #645). This window opens no picker of its own.
    private readonly FolderCreationSupport? _folderCreation;

    // Announces the messages of rule editors that have closed while this window is open (#701).
    private readonly ClosedEditorAnnouncements _closedEditors;

    public UnifiedRulesWindow(
        UnifiedRulesViewModel vm,
        IEnumerable<AccountModel> accounts,
        IReadOnlyDictionary<Guid, List<MailFolderModel>> cachedFolders,
        MailRule? prefillTemplate = null,
        FolderCreationSupport? folderCreation = null)
    {
        InitializeComponent();
        _vm = vm;
        _accounts = accounts;
        _cachedFolders = cachedFolders;
        _prefillTemplate = prefillTemplate;
        _folderCreation = folderCreation;
        DataContext = vm;

        vm.EditorRequested += OnEditorRequested;
        vm.ConfirmDeleteRequested += OnConfirmDelete;
        vm.AnnouncementRequested += OnAnnouncement;
        vm.FocusSelectedRuleRequested += OnFocusSelectedRule;
        _closedEditors = new ClosedEditorAnnouncements(OnAnnouncement);

        RegisterCommands();

        Loaded += async (_, _) =>
        {
            await vm.RefreshCommand.ExecuteAsync(null);
            FocusInitialControl();
            // Prefill after the window is shown — the editor it opens takes this as its Owner, and WPF
            // forbids an Owner that hasn't been shown yet.
            if (_prefillTemplate != null) PrefillFromTemplate(_prefillTemplate);
        };
    }

    // Window-scoped actions for the command palette. Gated actions carry an availability check so the
    // palette shows them disabled when the selected rule doesn't support them; each execute re-checks
    // CanExecute so invoking a disabled one is a no-op.
    private void RegisterCommands()
    {
        void Run(System.Windows.Input.ICommand c) { if (c.CanExecute(null)) c.Execute(null); }

        _registry.Register(new CommandDefinition(
            id: "rules.new", category: Strings.Commands_CategoryRules, title: Strings.Rules_CmdNewRule,
            execute: () => Run(_vm.NewRuleCommand),
            defaultKey: Key.N, defaultModifiers: ModifierKeys.Control));
        _registry.Register(new CommandDefinition(
            id: "rules.edit", category: Strings.Commands_CategoryRules, title: Strings.Rules_CmdEditRule,
            execute: () => Run(_vm.EditRuleCommand), isAvailable: () => _vm.CanEditSelected));
        _registry.Register(new CommandDefinition(
            id: "rules.delete", category: Strings.Commands_CategoryRules, title: Strings.Rules_CmdDeleteRule,
            execute: () => Run(_vm.DeleteRuleCommand), isAvailable: () => _vm.CanModifySelected));
        _registry.Register(new CommandDefinition(
            id: "rules.toggle", category: Strings.Commands_CategoryRules, title: Strings.Rules_CmdToggle,
            execute: () => Run(_vm.ToggleEnabledCommand), isAvailable: () => _vm.CanModifySelected));
        _registry.Register(new CommandDefinition(
            id: "rules.moveUp", category: Strings.Commands_CategoryRules, title: Strings.Rules_CmdMoveUp,
            execute: () => Run(_vm.MoveUpCommand), isAvailable: () => _vm.CanMoveUp));
        _registry.Register(new CommandDefinition(
            id: "rules.moveDown", category: Strings.Commands_CategoryRules, title: Strings.Rules_CmdMoveDown,
            execute: () => Run(_vm.MoveDownCommand), isAvailable: () => _vm.CanMoveDown));
        _registry.Register(new CommandDefinition(
            id: "rules.test", category: Strings.Commands_CategoryRules, title: Strings.Rules_CmdTest,
            execute: () => Run(_vm.TestRuleCommand), isAvailable: () => _vm.CanTestSelected));
        _registry.Register(new CommandDefinition(
            id: "rules.runOnExisting", category: Strings.Commands_CategoryRules, title: Strings.Rules_CmdRunOnExisting,
            execute: () => Run(_vm.RunOnExistingCommand), isAvailable: () => _vm.CanRunOnExisting));
        _registry.Register(new CommandDefinition(
            id: "rules.close", category: Strings.Commands_CategoryRules, title: Strings.Rules_CmdClose,
            execute: Close, defaultKey: Key.Escape, defaultModifiers: ModifierKeys.None));
    }

    private void OpenCommandPalette()
    {
        var previousFocus = Keyboard.FocusedElement as IInputElement;
        new CommandPaletteWindow(_registry) { Owner = this }.ShowDialog();
        (previousFocus ?? RulesListBox).Focus();
    }

    // The account picker is the intended first landing spot (spec §20.7) — land there when it's shown
    // (more than one account); otherwise there's no choice to make, so land on the rule list.
    private void FocusInitialControl()
    {
        if (AccountPicker.Visibility == Visibility.Visible)
        {
            AccountCombo.Focus();
            Keyboard.Focus(AccountCombo);
        }
        else
        {
            FocusFirstRule();
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>Open the New-rule editor prefilled from the current message (Ctrl+Shift+T). Called by
    /// MainWindow, including when this already-open window is brought forward.</summary>
    public void PrefillFromTemplate(MailRule template) => _vm.NewRuleFromTemplate(template);

    private void OnEditorRequested(ServerRuleEditorViewModel editorVm)
    {
        // The list is account-scoped, so the editor's folder picker scopes to the account the editor opened
        // on. Captured, not read live: the editor is modeless, so the Account list stays usable while it is
        // open, and the save uses the account the editor opened on too (#683).
        var accountId = editorVm.AccountId ?? _vm.SelectedAccount?.Id;
        var editor = new ServerRuleEditorWindow(
            editorVm, _accounts, _cachedFolders, () => accountId, _folderCreation) { Owner = this };
        // A folder renamed while the editor is open (#1083) is followed in the rule being edited, so
        // saving it cannot write the old name back. Paired with the -= below.
        // Only renames in the editor's own account: another account's "Projects" is another folder,
        // and an editor for a new rule may not carry its account yet.
        Action<FolderRename> followRename = rename =>
        {
            if (accountId is null || accountId == rename.AccountId) editorVm.ApplyFolderRename(rename);
        };
        _vm.FolderRenamed += followRename;
        // Once the editor has closed, its messages are this window's to say (#701): see ClosedEditorAnnouncements.
        editor.Closed += (_, _) => _closedEditors.EditorClosed(editorVm);
        editor.Closed += (_, _) => _vm.FolderRenamed -= followRename;
        editor.Show();
        editor.Activate();
    }

    private bool OnConfirmDelete(string message, string title)
        => MessageBox.Show(this, message, title, MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;

    private void OnAnnouncement(string text, AnnouncementCategory category)
        // Results are action outcomes the user should hear promptly, so they interrupt. Status and Hints
        // queue instead, so they can't cut off the platform's own announcement of whatever just changed:
        // an account's rule count is a Status said as the Account list moves (#734), and interrupting
        // would cut off the account name the list itself is saying. Nothing in this window raises a Hint
        // today, but the policy is per-category, not per-call-site, so it stays correct for the next one.
        => AccessibilityHelper.Announce(this, text, interrupt: category == AnnouncementCategory.Result, category: category);

    // Enter = edit, Space = enable/disable, Delete = delete. Each honours the command's CanExecute, so
    // a key does nothing where the button/menu item is disabled (e.g. Move on a client rule).
    // Space toggles the selected rule. It is taken on PreviewKeyDown because the ListBox handles Space
    // itself (to select the focused item) and can mark it handled before a bubbling KeyDown handler on
    // the same element sees it. Plain Space only, and only when there is a rule it can toggle; otherwise
    // the list keeps its normal behaviour.
    private void RulesListBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space || Keyboard.Modifiers != ModifierKeys.None) return;
        if (!_vm.ToggleEnabledCommand.CanExecute(null)) return;
        _vm.ToggleEnabledCommand.Execute(null);
        e.Handled = true;
    }

    private void RulesListBox_KeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter: Invoke(_vm.EditRuleCommand); e.Handled = true; break;
            case Key.Delete: Invoke(_vm.DeleteRuleCommand); e.Handled = true; break;
        }

        static void Invoke(System.Windows.Input.ICommand cmd)
        {
            if (cmd.CanExecute(null)) cmd.Execute(null);
        }
    }

    // Return focus to the selected rule after a write, so the screen reader re-reads the row (with its
    // new state/position) and arrow keys stay in the list. Deferred + container-based (see the notes
    // that shaped the server-section version).
    private void OnFocusSelectedRule()
        => Dispatcher.BeginInvoke(new Action(FocusSelectedRuleNow), DispatcherPriority.Input);

    private void FocusSelectedRuleNow()
    {
        if (_vm.SelectedRule is not { } rule) return;
        var index = RulesListBox.Items.IndexOf(rule);
        if (index < 0) return;
        RulesListBox.ScrollIntoView(rule);
        RulesListBox.UpdateLayout();
        if (RulesListBox.ItemContainerGenerator.ContainerFromIndex(index) is ListBoxItem item)
        {
            item.Focus();
            Keyboard.Focus(item);
        }
    }

    private void FocusFirstRule()
    {
        if (RulesListBox.Items.Count == 0)
        {
            RulesListBox.Focus();
            return;
        }
        if (RulesListBox.SelectedIndex < 0) RulesListBox.SelectedIndex = 0;
        RulesListBox.UpdateLayout();
        if (RulesListBox.ItemContainerGenerator.ContainerFromIndex(RulesListBox.SelectedIndex) is ListBoxItem item)
            item.Focus();
        else
            RulesListBox.Focus();
    }

    /// <summary>F6 / Shift+F6 cycle the panes: account picker (when shown) → list → detail → status.</summary>
    private void CyclePane(bool forward)
    {
        var stops = new List<UIElement>();
        if (AccountPicker.Visibility == Visibility.Visible) stops.Add(AccountCombo);
        stops.Add(RulesListBox);
        stops.Add(DetailBox);
        stops.Add(StatusText);

        var current = -1;
        for (var node = Keyboard.FocusedElement as DependencyObject; node is not null; node = VisualTreeHelper.GetParent(node))
            if (node is UIElement el && (current = stops.IndexOf(el)) >= 0) break;

        var next = current < 0 ? 0 : (current + (forward ? 1 : stops.Count - 1)) % stops.Count;
        stops[next].Focus();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled) return;

        // Ctrl+Shift+P opens the window's command palette (framework-level — can't dispatch through
        // the palette itself, so it stays a direct binding per CLAUDE.md).
        if (e.Key == Key.P && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            OpenCommandPalette();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.F6)
        {
            CyclePane(forward: (Keyboard.Modifiers & ModifierKeys.Shift) == 0);
            e.Handled = true;
            return;
        }

        // Modeless window: no DialogResult, so wire Escape to Close — but step aside for the open
        // account-combo dropdown that needs Escape to dismiss itself. Checking the named combo
        // directly (not Keyboard.FocusedElement) matches the other modeless windows and doesn't
        // depend on where focus sits when the dropdown is open.
        if (e.Key == Key.Escape && !AccountCombo.IsDropDownOpen)
        {
            Close();
            e.Handled = true;
        }
    }

    // Ctrl+N opens a new rule (window-scoped, same pattern as the other dialogs).
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.N && Keyboard.Modifiers == ModifierKeys.Control)
        {
            if (_vm.NewRuleCommand.CanExecute(null)) _vm.NewRuleCommand.Execute(null);
            e.Handled = true;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        // Cancel any in-flight load so a slow Graph fetch can't complete into a closed window.
        _vm.CancelPendingLoad();
        _vm.EditorRequested -= OnEditorRequested;
        _vm.ConfirmDeleteRequested -= OnConfirmDelete;
        _vm.AnnouncementRequested -= OnAnnouncement;
        _vm.FocusSelectedRuleRequested -= OnFocusSelectedRule;
        _closedEditors.Stop();
        base.OnClosed(e);
    }
}

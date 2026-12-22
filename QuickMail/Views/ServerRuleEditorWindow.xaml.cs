using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.ViewModels;

namespace QuickMail.Views;

/// <summary>
/// Create/edit form for a server (Exchange/Graph) rule. Modeless (CLAUDE.md: editable text over the
/// live WebView2 reading pane must not run under a nested modal loop), so Escape/Cancel close it
/// explicitly. The owning <see cref="ServerRuleEditorViewModel"/> raises the save/close/folder-pick
/// requests as events; persistence is wired by the list VM that created the editor.
/// <para>
/// No F6 ring or Ctrl+Shift+P command palette here, and that is deliberate (#333, confirmed with the
/// screen-reader user): this is a single compact form — Name → conditions → action → Save/Cancel is
/// one linear Tab group with no distinct panes to cycle between, so F6 has nothing to jump to and a
/// palette would only duplicate the two visible buttons. The New Window Checklist's F6/palette items
/// apply to multi-pane windows; a leaf editor form is the documented exception.
/// </para>
/// </summary>
public partial class ServerRuleEditorWindow : Window
{
    private readonly ServerRuleEditorViewModel _vm;
    private readonly IEnumerable<AccountModel> _accounts;
    private readonly IReadOnlyDictionary<Guid, List<MailFolderModel>> _cachedFolders;

    // The account whose rule this is. The folder picker scopes to it: a rule files mail within one
    // mailbox, so another account's "Archive" is the wrong folder, not a second option.
    // The owner captures that account when it opens the editor (#683): this window is modeless and the
    // list behind it stays usable, so the list's selection can move while the editor is open, but the
    // rule still belongs to — and is saved to — the account it was opened on.
    private readonly Func<Guid?>? _ruleAccountId;

    // How the folder picker creates a folder without this window reaching a mail service itself
    // (issue #645). Null hides the picker's New Folder button.
    private readonly FolderCreationSupport? _folderCreation;

    public ServerRuleEditorWindow(
        ServerRuleEditorViewModel vm,
        IEnumerable<AccountModel> accounts,
        IReadOnlyDictionary<Guid, List<MailFolderModel>> cachedFolders,
        Func<Guid?>? ruleAccountId = null,
        FolderCreationSupport? folderCreation = null)
    {
        _vm = vm;
        _accounts = accounts;
        _cachedFolders = cachedFolders;
        _ruleAccountId = ruleAccountId;
        _folderCreation = folderCreation;
        InitializeComponent();
        DataContext = vm;

        vm.PickFolderRequested += OnPickFolderRequested;
        vm.CloseRequested += OnCloseRequested;
        vm.AnnouncementRequested += OnAnnouncementRequested;
        vm.PickSoundFileRequested = PickSoundFile;

        Loaded += (_, _) =>
        {
            NameBox.Focus();
            Keyboard.Focus(NameBox);
        };
    }

    private string? PickSoundFile()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = Strings.MainWindow_ChooseSoundFileTitle,
            Filter = $"{Strings.MainWindow_SoundFilesType} (*.wav;*.mp3)|*.wav;*.mp3",
        };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    private void ChooseRuleSoundButton_Click(object sender, RoutedEventArgs e)
    {
        // On success, the Sound box, so its value, the new file, is read (#932). Otherwise back here:
        // the file dialog gives focus back on its own only some of the time.
        if (_vm.TryChooseRuleSoundFile()) RuleSoundCombo.Focus();
        else ChooseRuleSoundButton.Focus();
    }

    private (string Id, string Name)? OnPickFolderRequested(string? currentFolderId)
    {
        var picker = FolderPickerWindow.ForRuleTarget(
            _accounts, _cachedFolders, _ruleAccountId?.Invoke(), currentFolderId, title: Strings.ServerRule_ChooseFolderTitle,
            folderCreator: _folderCreation?.CreateAsync,
            folderRenamer: _folderCreation?.Rename);
        picker.Owner = this;

        (string Id, string Name)? chosen = null;
        if (picker.ShowDialog() == true && picker.SelectedFolder is MailFolderModel folder)
            chosen = (folder.FullName, folder.ShownName);   // the name is display only; the id is what's kept

        // Apply a folder created or renamed inside the picker, even on Cancel (a no-op otherwise): it
        // is done on the server whichever button closed the picker, and the main window's folder tree
        // could not be rebuilt while that modal loop was running. A rename also reaches this editor
        // then (#1083), through the Rules window, so the rule's own folder follows it.
        _folderCreation?.PickerClosed();
        return chosen;
    }

    private void OnCloseRequested() => Close();

    private void OnAnnouncementRequested(string text, AnnouncementCategory category)
        => AccessibilityHelper.Announce(this, text, category: category);

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled) return;

        // Modeless window: no DialogResult, so IsCancel doesn't auto-close on Escape. Wire it, but
        // step aside when a ComboBox dropdown is open so it can consume Escape itself.
        if (e.Key == Key.Escape && Keyboard.FocusedElement is not System.Windows.Controls.ComboBox { IsDropDownOpen: true })
        {
            Close();
            e.Handled = true;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _vm.PickFolderRequested -= OnPickFolderRequested;
        _vm.CloseRequested -= OnCloseRequested;
        _vm.AnnouncementRequested -= OnAnnouncementRequested;
        _vm.PickSoundFileRequested = null;
        _vm.StopSounds();   // A preview shouldn't play on over speech once the editor has gone.

        // Hand foreground back to the Rules Manager (our owner), not the main window. This window is
        // the active foreground window as it closes, so it may pass foreground to its owner — a
        // background window calling Activate() on itself would hit Windows' foreground lock and fail.
        // Without this the main window grabs activation and Tab operates there instead of the list.
        Owner?.Activate();

        base.OnClosed(e);
    }
}

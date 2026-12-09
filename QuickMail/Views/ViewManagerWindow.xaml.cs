using System;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using QuickMail.ViewModels;

namespace QuickMail.Views;

public partial class ViewManagerWindow : Window
{
    private readonly ViewManagerViewModel _vm;

    private void DayLimitBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        // Block any keystroke that isn't a digit.
        if (!e.Text.All(char.IsDigit))
            e.Handled = true;
    }

    private void DayLimitBox_Pasting(object sender, DataObjectPastingEventArgs e)
    {
        if (e.DataObject.GetDataPresent(typeof(string)))
        {
            var pasted = (string)e.DataObject.GetData(typeof(string))!;
            if (!pasted.All(char.IsDigit))
                e.CancelCommand();
        }
        else
        {
            e.CancelCommand();
        }
    }

    /// <summary>True when opened via Save View… (create-new flow) rather than Manage Views…</summary>
    private readonly bool _createMode;

    /// <summary>Set to true after a successful Save so that OnClosing knows not to delete.</summary>
    private bool _savedInCreateMode;

    public ViewManagerWindow(ViewManagerViewModel vm, bool createMode = false)
    {
        _vm         = vm;
        _createMode = createMode;
        AskYesNo    = (question, title) => SafeModal.MessageBox(this, question, title,
            MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
        InitializeComponent();
        DataContext = vm;

        DataObject.AddPastingHandler(DayLimitBox, DayLimitBox_Pasting);

        vm.FolderConflictDetected += OnFolderConflict;
        vm.SetHotkeyRequested     += OnSetHotkeyRequested;
        vm.EditModeEntered        += OnEditModeEntered;
        vm.PropertyChanged        += OnVmPropertyChanged;
        vm.ConfirmDeleteRequested  = ConfirmDelete;
        vm.ViewDeleted            += OnViewDeleted;
        vm.CloseRequested         += (_, _) => Close();

        if (createMode)
            Loaded += OnLoadedCreateMode;
        else
            Loaded += OnLoadedManageMode;
    }

    // ── Manage-mode setup ─────────────────────────────────────────────────────────

    private void OnLoadedManageMode(object sender, RoutedEventArgs e)
    {
        // Land focus in the views list so the user can arrow-key through saved views immediately.
        ViewsList.Focus();
    }

    // ── Create-mode setup ─────────────────────────────────────────────────────────

    private void OnLoadedCreateMode(object sender, RoutedEventArgs e)
    {
        // Retitle the window.
        Title = "Save View";

        // Collapse the saved-views list and splitter so the editing panel fills the dialog.
        ListColumn.Width     = new System.Windows.GridLength(0);
        SplitterColumn.Width = new System.Windows.GridLength(0);
        // A zero-width column hides the list but leaves it in the Tab order: Tab reached an
        // invisible "Saved views" list holding the view being made (#1102, found in the VM).
        ViewsList.Visibility = Visibility.Collapsed;

        // Swap the bottom button: show "Save View", change "Close" to "Cancel".
        SaveViewAndCloseButton.Visibility = Visibility.Visible;
        CloseButton.Content = "Cancel";

        // Create a new view from the current app state and select it.
        // SaveAsNew() fires EditModeEntered, which schedules the NameBox focus via
        // OnEditModeEntered at DispatcherPriority.Input — after the visibility update settles.
        _vm.SaveAsNewCommand.Execute(null);
    }

    // ── Edit-mode focus ───────────────────────────────────────────────────────────

    /// <summary>
    /// Save View (create mode) opens straight into the edit panel: focus starts on Set…, the first
    /// Tab stop, so the user walks shortcut, day limit, name, Save View in order. This is where the
    /// dialog starts, not focus being put back; in Manage Views, entering edit mode collapses the
    /// button that did it, and <see cref="PlaceFocus"/> takes it from there.
    /// </summary>
    private void OnEditModeEntered(object? sender, EventArgs e)
    {
        if (!_createMode) return;
        Dispatcher.InvokeAsync(() => SetHotkeyButton.Focus(), DispatcherPriority.Input);
    }

    // ── Focus when the control holding it goes away (#1102) ────────────────────────

    /// <summary>Why focus may need placing.</summary>
    internal enum FocusReason
    {
        /// <summary>Edit mode or the selected view changed; acts only if the focused control went with it.</summary>
        StateChanged,
        /// <summary>Delete removed a view.</summary>
        ViewDeleted,
        /// <summary>The user said No to Delete's question.</summary>
        DeleteDeclined,
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ViewManagerViewModel.IsEditMode) or nameof(ViewManagerViewModel.SelectedView))
            QueueFocus(FocusReason.StateChanged);
    }

    private void OnViewDeleted(object? sender, EventArgs e) => QueueFocus(FocusReason.ViewDeleted);

    // Input priority: after the bindings have collapsed or shown the panels (DataBind) and after
    // layout (Render), so what is visible is settled.
    private void QueueFocus(FocusReason why) =>
        Dispatcher.InvokeAsync(() => PlaceFocus(why), DispatcherPriority.Input);

    /// <summary>
    /// The one place this window decides where focus goes when a state change takes the focused
    /// control away. Every path that used to put focus back by itself (Save, Cancel, Edit, Save As
    /// New, Delete, No to Delete) comes through here. On a state change it does nothing while the
    /// focused control is still on screen: arrowing to another view in the list leaves focus there.
    /// </summary>
    private void PlaceFocus(FocusReason why)
    {
        if (_createMode) return;
        if (why == FocusReason.StateChanged && FocusedControl() is UIElement { IsVisible: true, IsEnabled: true }) return;
        if (FocusTarget(why) is not UIElement target) return;
        target.Focus();
        if (ReferenceEquals(target, NameBox)) NameBox.SelectAll();
    }

    // Keyboard focus when it is in this window, else the window's logical focus: a collapsed
    // control can keep logical focus after keyboard focus has left it.
    private IInputElement? FocusedControl() =>
        Keyboard.FocusedElement is DependencyObject d && d != this && GetWindow(d) == this
            ? Keyboard.FocusedElement
            : FocusManager.GetFocusedElement(this) is { } logical && !ReferenceEquals(logical, this) ? logical : null;

    /// <summary>
    /// Where focus goes, by state:
    /// <list type="bullet">
    ///   <item>No to Delete: Delete.</item>
    ///   <item>No view left: Create New View from Current State.</item>
    ///   <item>After Delete: the view that took the deleted one's place, in the list.</item>
    ///   <item>No view selected (views remain): the list.</item>
    ///   <item>A view selected, editing: the name box.</item>
    ///   <item>A view selected, read-only: Edit.</item>
    /// </list>
    /// </summary>
    internal IInputElement? FocusTarget(FocusReason why)
    {
        if (why == FocusReason.DeleteDeclined) return DeleteViewButton;
        if (_vm.SelectedView is not { } selected)
            return _vm.SavedViews.Count == 0 ? CreateNewViewButton : ViewsList;
        if (why == FocusReason.ViewDeleted)
        {
            ViewsList.UpdateLayout();
            return ViewsList.ItemContainerGenerator.ContainerFromItem(selected) as IInputElement ?? ViewsList;
        }
        return _vm.IsEditMode ? NameBox : EditViewButton;
    }

    // ── Save View button (create mode only) ───────────────────────────────────────

    private void SaveViewAndCloseButton_Click(object sender, RoutedEventArgs e)
    {
        _vm.SaveCommand.Execute(null);
        _savedInCreateMode = true;
        Close();
    }

    /// <summary>
    /// If the user dismisses the dialog in create mode without saving (Escape, ✕, Cancel),
    /// remove the view that was auto-created so we don't leave a half-named phantom entry.
    /// Uses <see cref="ViewManagerViewModel.CancelCreate"/> rather than DeleteCommand so
    /// no ViewsChanged event fires mid-close — that would trigger re-entrant UI updates
    /// on the parent window (menu rebuild, folder-tree sync) while the dialog's message
    /// loop is still unwinding, producing a COM apartment violation and crashing the app.
    /// </summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_createMode && !_savedInCreateMode && _vm.SelectedView != null)
            _vm.CancelCreate();
    }

    /// <summary>
    /// Shows the Yes/No box; true for Yes. Replaced by tests, which cannot answer a real modal box,
    /// so the focus that follows each answer can still be checked.
    /// </summary>
    internal Func<string, string, bool> AskYesNo { get; set; }

    /// <summary>
    /// Asks before Delete, the question the folder tree asks (#1102). Yes: the view goes, and
    /// <see cref="PlaceFocus"/> lands on the view that takes its place. No: back to Delete.
    /// </summary>
    private bool ConfirmDelete(string question, string title)
    {
        var yes = AskYesNo(question, title);
        if (!yes) QueueFocus(FocusReason.DeleteDeclined);
        return yes;
    }

    // ── Folder conflict prompt ────────────────────────────────────────────────────

    private void OnFolderConflict(object? sender, FolderConflictEventArgs e)
    {
        // A view of a combined folder (All Inboxes, …) is asked a different question, whose No is
        // "save a new view" rather than "add" (#1102); the args carry both.
        // A saved search offers no Replace at all: OK saves a new view, Cancel does nothing.
        var result = SafeModal.MessageBox(this, e.Question, "Folder Changed",
            e.OffersReplace ? MessageBoxButton.YesNoCancel : MessageBoxButton.OKCancel, MessageBoxImage.Question);

        var resolution = result switch
        {
            MessageBoxResult.Yes    => FolderConflictResolution.Replace,
            MessageBoxResult.No     => e.NoMeans,
            MessageBoxResult.OK     => FolderConflictResolution.SaveAsNew,
            _                       => FolderConflictResolution.Cancel,
        };

        _vm.ResolveConflict(resolution);
    }

    // ── Hotkey capture ────────────────────────────────────────────────────────────

    private void OnSetHotkeyRequested(object? sender, EventArgs e)
    {
        var dlg = new KeyCaptureDialog
        {
            Owner = this,
            ConflictChecker = (key, modifiers) =>
            {
                var gesture = Helpers.GestureHelper.Format(key, modifiers);
                var conflict = _vm.SavedViews.FirstOrDefault(v =>
                    v != _vm.SelectedView &&
                    !string.IsNullOrEmpty(v.Hotkey) &&
                    string.Equals(v.Hotkey, gesture, StringComparison.OrdinalIgnoreCase));
                return conflict != null ? $"view \"{conflict.Name}\"" : null;
            },
        };

        if (dlg.ShowDialog() != true) return;

        var key       = dlg.CapturedKey;
        var modifiers = dlg.CapturedModifiers;
        var gesture   = Helpers.GestureHelper.Format(key, modifiers);

        // If the user accepted despite a conflict, clear the conflicting view's hotkey first.
        if (dlg.HasConflict)
        {
            var conflict = _vm.SavedViews.FirstOrDefault(v =>
                v != _vm.SelectedView &&
                !string.IsNullOrEmpty(v.Hotkey) &&
                string.Equals(v.Hotkey, gesture, StringComparison.OrdinalIgnoreCase));
            if (conflict != null)
                conflict.Hotkey = null;
        }

        _vm.ApplyHotkey(key, modifiers);
    }

    // ── Close ─────────────────────────────────────────────────────────────────────

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}

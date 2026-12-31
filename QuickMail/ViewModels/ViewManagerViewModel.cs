using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;

namespace QuickMail.ViewModels;

/// <summary>
/// Drives the View Manager dialog. Created fresh each time the dialog opens so it
/// always reflects the live application state.
/// </summary>
public partial class ViewManagerViewModel : ObservableObject
{
    private readonly IViewService     _viewService;
    private readonly IConfigService   _configService;
    private readonly ICommandRegistry _registry;

    // ── Current app state (snapshot when dialog opens) ───────────────────────────

    public MailFolderModel?  CurrentFolder  { get; }
    public AccountModel?     CurrentAccount { get; }
    public ViewMode          CurrentViewMode  { get; }
    public MessageFilter     CurrentFilter    { get; }
    public MessageSort       CurrentSort      { get; }

    /// <summary>
    /// An account's folders as the folder tree has them, or null when they aren't loaded
    /// (<see cref="MainViewModel.FoldersOf(Guid)"/>). A view's folders are shown by the name the tree
    /// gives them, so a special folder reads in the UI language; without it they keep their stored
    /// names, but for the Inbox.
    /// </summary>
    public Func<Guid, IReadOnlyList<MailFolderModel>?>? FoldersOf { get; init; }

    private string ShownFolderName(ViewFolder f) =>
        FolderPaths.Shown(f.FolderFullName, f.FolderDisplayName, FoldersOf?.Invoke(f.AccountId));

    // ── Saved views list ──────────────────────────────────────────────────────────

    public ObservableCollection<SavedView> SavedViews { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedView))]
    [NotifyPropertyChangedFor(nameof(HasNoSelectedView))]
    [NotifyPropertyChangedFor(nameof(SelectedFoldersSummary))]
    [NotifyPropertyChangedFor(nameof(SelectedModeSummary))]
    [NotifyPropertyChangedFor(nameof(CanSave))]
    [NotifyPropertyChangedFor(nameof(ShowReadOnly))]
    [NotifyPropertyChangedFor(nameof(ShowEditPanel))]
    [NotifyCanExecuteChangedFor(nameof(ApplySelectedViewCommand))]
    // Edit and Save are bound through their commands, and a RelayCommand asks CanExecute only when
    // told to. Without these two the dialog opened with nothing selected, both commands answered
    // false, and Edit and Save stayed disabled, out of the Tab order, for good (#1102).
    [NotifyCanExecuteChangedFor(nameof(StartEditCommand))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private SavedView? _selectedView;

    public bool HasSelectedView   => SelectedView != null;
    public bool HasNoSelectedView => SelectedView == null;

    // ── Edit mode ─────────────────────────────────────────────────────────────────

    private readonly bool _isCreateMode;
    public bool IsCreateMode => _isCreateMode;
    public bool IsManageMode => !_isCreateMode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowReadOnly))]
    [NotifyPropertyChangedFor(nameof(ShowEditPanel))]
    private bool _isEditMode;

    /// <summary>True when a view is selected and we are NOT in edit mode — show read-only summary + Edit/Delete buttons.</summary>
    public bool ShowReadOnly  => HasSelectedView && !IsEditMode;

    /// <summary>True when a view is selected and we ARE in edit mode — show the editing fields.</summary>
    public bool ShowEditPanel => HasSelectedView && IsEditMode;

    /// <summary>Fired when edit mode is entered so the code-behind can land focus on the first edit field.</summary>
    public event EventHandler? EditModeEntered;

    // ── Edit fields ───────────────────────────────────────────────────────────────

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSave))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string _editName = string.Empty;

    /// <summary>The view's shortcut in its stored, English form ("Ctrl+Space"), as saved.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EditHotkeyDisplay))]
    private string _editHotkey = string.Empty;

    /// <summary>The view's shortcut as shown ("Ctrl+Spatie" in Dutch). Display only; never saved.</summary>
    public string EditHotkeyDisplay => GestureHelper.ToDisplay(EditHotkey);

    // EditIsDefault (and SavedView.IsDefault behind it) was removed in #516. A startup folder is a
    // folder, set from the folder tree or Settings > Startup — not a flag on a saved view the user
    // had to create first.

    /// <summary>Bound to the day-limit TextBox. Empty string means no limit.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSave))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string _editDaysOfMail = string.Empty;

    /// <summary>True when the view should show all mail with no day limit.
    /// When true, the day-limit textbox is disabled and ignored on save.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDayLimitFieldEnabled))]
    [NotifyPropertyChangedFor(nameof(CanSave))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private bool _editUnlimitedDays = true;

    /// <summary>The day-limit textbox is enabled only when the "show all" checkbox is off.</summary>
    public bool IsDayLimitFieldEnabled => !EditUnlimitedDays;

    // ── Auto-name tracking (create mode only) ─────────────────────────────────────

    /// <summary>True while EditName still holds the auto-generated suggestion (not user-edited).</summary>
    private bool _isAutoName;

    /// <summary>Guard that prevents OnEditNameChanged from clearing _isAutoName during a
    /// programmatic update triggered by a day-limit change.</summary>
    private bool _updatingAutoName;

    // ── Derived display for the selected view's saved state ───────────────────────

    public string SelectedFoldersSummary =>
        SelectedView == null ? string.Empty
        : SelectedView.Folders.Count > 0
            ? string.Join(" + ", SelectedView.Folders.Select(f => StringsHelper.Format(Strings.ViewManagerVm_AccountFolder, f.AccountDisplayName, ShownFolderName(f))))
        : !string.IsNullOrEmpty(SelectedView.VirtualFolderKey)
            ? Capitalized(VirtualFolderDisplayName(SelectedView.VirtualFolderKey))
        : Strings.ViewManagerVm_NoFolders;

    /// <summary>
    /// What a view shows instead of a list of folders (All Inboxes, a saved search, …), worded to
    /// sit inside a sentence, or null for a view of folders. A view with neither opens All Mail
    /// (ApplyViewAsync), so it is named that.
    /// </summary>
    internal string? CombinedFolderName(SavedView view) =>
        view.Folders.Count > 0 ? null : VirtualFolderDisplayName(view.VirtualFolderKey ?? "AllMail");

    /// <summary>True for a view of Advanced Search's results, which a folder must not replace (#1102).</summary>
    internal static bool IsSavedSearch(SavedView view) =>
        view.Folders.Count == 0 && view.VirtualFolderKey is { } key &&
        MainViewModel.TryGetSearchResultsFromSentinel("\u0000" + key, out _, out _);

    /// <summary>
    /// The words for a virtual folder key (stored without its leading NUL), worded to sit inside a
    /// sentence: "All Inboxes", "search results for 'invoice'", "All Mail for Work". The
    /// parameterized keys used to read "Virtual folder" or "Account Mail" (#1102).
    /// </summary>
    internal string VirtualFolderDisplayName(string key)
    {
        var sentinel = "\u0000" + key;
        if (MainViewModel.TryGetSearchResultsFromSentinel(sentinel, out var query, out _))
            return StringsHelper.Format(Strings.ViewManagerVm_SearchResultsFor, query);
        if (MainViewModel.TryGetContactMailFromSentinel(sentinel, out var address, out var direction))
            return StringsHelper.Format(direction == MainViewModel.ContactMailDirection.To ? Strings.ViewManagerVm_MailTo : Strings.ViewManagerVm_MailFrom, address);
        if (key.StartsWith("AccountMail:", StringComparison.Ordinal))
            return Guid.TryParse(key.AsSpan("AccountMail:".Length), out var accountId) &&
                   _accounts.FirstOrDefault(a => a.Id == accountId) is { } account
                ? StringsHelper.Format(Strings.ViewManagerVm_AllMailFor, account.AccountLabel)
                : Strings.ViewManagerVm_AllMailForOneAccount;
        if (MainViewModel.TryGetViewIdFromSentinel(sentinel, out var viewId) ||
            MainViewModel.TryGetViewAllIdFromSentinel(sentinel, out viewId))
            return SavedViews.FirstOrDefault(v => v.Id == viewId) is { } other
                ? StringsHelper.Format(Strings.ViewManagerVm_TheView, other.Name)
                : Strings.ViewManagerVm_AnotherSavedView;
        return key switch
        {
            "AllMail"    => Strings.MainVm_AllMail,
            "AllInboxes" => Strings.MainVm_AllInboxes,
            "AllDrafts"  => Strings.MainVm_AllDrafts,
            "AllSent"    => Strings.MainVm_AllSent,
            "AllArchive" => Strings.MainVm_AllArchive,
            "AllTrash"   => Strings.MainVm_AllTrash,
            "AllFlagged" => Strings.MainVm_AllFlagged,
            "AllWatched" => Strings.MainVm_WatchedConversations,
            _            => Strings.ViewManagerVm_SeveralFolders,
        };
    }

    private static string Capitalized(string text) =>
        text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    public string SelectedModeSummary
    {
        get
        {
            if (SelectedView == null) return string.Empty;
            var s = $"{ModeLabel(SelectedView.ViewMode)}  ·  {FilterLabel(SelectedView.Filter)}  ·  {SortLabel(SelectedView.Sort)}";
            if (SelectedView.DaysOfMail is { } days)
                s += "  ·  " + StringsHelper.Count(days, Strings.ViewManagerVm_LastDaysCapital_One, Strings.ViewManagerVm_LastDaysCapital_Other);
            return s;
        }
    }

    public bool CanSave =>
        HasSelectedView &&
        !string.IsNullOrWhiteSpace(EditName) &&
        (EditUnlimitedDays || IsValidDayLimit(EditDaysOfMail));

    private static bool IsValidDayLimit(string text) =>
        int.TryParse(text?.Trim() ?? string.Empty, out var n) && n > 0;

    /// <summary>Strip any non-digit characters to keep the field numeric-only.
    /// Also triggers a name refresh so the auto-generated suggestion stays in sync.</summary>
    partial void OnEditDaysOfMailChanged(string value)
    {
        if (string.IsNullOrEmpty(value)) return;
        var digits = new string(value.Where(char.IsDigit).ToArray());
        if (digits != value)
        {
            EditDaysOfMail = digits;   // re-enters this method once; no further change
            return;
        }
        UpdateAutoName();
    }

    /// <summary>When toggling unlimited, clear the textbox or seed it with a sensible default.
    /// Also refreshes the auto-generated name so it reflects the new day scope.</summary>
    partial void OnEditUnlimitedDaysChanged(bool value)
    {
        if (value)
        {
            EditDaysOfMail = string.Empty;
        }
        else if (string.IsNullOrWhiteSpace(EditDaysOfMail))
        {
            EditDaysOfMail = (CurrentDayLimit ?? 30).ToString();
        }
        UpdateAutoName();
    }

    /// <summary>Once the user edits the Name field manually, stop auto-updating it.</summary>
    partial void OnEditNameChanged(string value)
    {
        if (!_updatingAutoName)
            _isAutoName = false;
    }

    // ── Current-state summary shown at the top of the dialog ─────────────────────

    public string CurrentStateSummary
    {
        get
        {
            var sb = new StringBuilder();
            if (CurrentAccount != null)
                sb.Append(CurrentAccount.AccountLabel).Append(' ');
            if (CurrentFolder != null)
                sb.Append(CurrentFolder.ShownName);
            var extras = new System.Collections.Generic.List<string>();
            if (CurrentViewMode != ViewMode.Messages)
                extras.Add(ModeLabel(CurrentViewMode.ToString().ToLowerInvariant()));
            if (CurrentFilter != MessageFilter.All)
                // Through FilterKey, not ToString().ToLowerInvariant(): the enum name and the
                // stored key are not the same string for every value. WithAttachments lowercases
                // to "withattachments", which FilterLabel has no arm for, so a view using the With
                // Attachments filter described itself as "All".
                extras.Add(FilterLabel(FilterKey(CurrentFilter)));
            if (CurrentSort != MessageSort.DateDescending)
                extras.Add(SortLabel(CurrentSort.ToString()));
            if (CurrentDayLimit is { } limit)
                extras.Add(LastDays(limit));
            if (extras.Count > 0)
                sb.Append(", ").Append(string.Join(" ", extras));
            return sb.ToString();
        }
    }

    /// <summary>
    /// True when the dialog's current state folder differs from the selected view's folder(s),
    /// which means a Save will trigger a Replace/Add prompt.
    /// Only meaningful when the current folder is a real IMAP folder (not a virtual sentinel).
    /// </summary>
    public bool CurrentFolderDiffersFromSelected
    {
        get
        {
            if (SelectedView == null || !IsRealImapFolder(CurrentFolder)) return false;
            return !SelectedView.Folders.Any(vf =>
                vf.AccountId == CurrentFolder!.AccountId &&
                string.Equals(vf.FolderFullName, CurrentFolder.FullName, StringComparison.OrdinalIgnoreCase));
        }
    }

    // ── Events raised so the code-behind can open auxiliary dialogs ───────────────

    /// <summary>
    /// Raised when the user clicks Set Hotkey. Args contains the captured gesture (or null on cancel).
    /// Code-behind opens <see cref="Views.KeyCaptureDialog"/> and calls <see cref="ApplyHotkey"/>.
    /// </summary>
    public event EventHandler? SetHotkeyRequested;

    /// <summary>Raised when the folder differs from the selected view and Save is clicked.</summary>
    public event EventHandler<FolderConflictEventArgs>? FolderConflictDetected;

    /// <summary>Raised whenever views are created, updated, or deleted so the VM caller can refresh.</summary>
    public event EventHandler? ViewsChanged;

    /// <summary>
    /// Set by the View to ask a Yes/No question before Delete (#1102): message, title; true for Yes.
    /// The box has closed by the time it returns, so nothing Delete raises afterwards runs inside
    /// its message loop. Unset (as in tests that do not care), Delete goes ahead.
    /// </summary>
    public Func<string, string, bool>? ConfirmDeleteRequested { get; set; }

    /// <summary>
    /// The question Delete asks, here and in the folder tree (MainViewModel.DeleteSavedViewAsync),
    /// so the two say the same thing.
    /// </summary>
    public static string DeleteViewQuestion(string viewName) =>
        StringsHelper.Format(Strings.ViewManagerVm_DeleteViewQuestion, viewName);

    public static string DeleteViewTitle => Strings.ViewManagerVm_DeleteViewTitle;

    /// <summary>
    /// Set when the user presses "Apply View". The caller reads this after ShowDialog() returns
    /// and applies the view. Never set from inside an active event handler so there is no
    /// re-entrant parent-window mutation while the dialog loop is still running.
    /// </summary>
    public SavedView? ViewRequestedToApply { get; private set; }

    /// <summary>Raised to ask the dialog to close itself (see Apply View).</summary>
    public event EventHandler? CloseRequested;

    // ── Constructor ───────────────────────────────────────────────────────────────

    // ── Current day limit (snapshot when dialog opens) ───────────────────────────

    public int? CurrentDayLimit { get; }

    /// <summary>Named-flag sub-filter id from the main VM, captured into saved views.</summary>
    private readonly string? _activeFlagFilterId;

    /// <summary>The accounts, to name the account a view of one account's All Mail belongs to.</summary>
    private readonly List<AccountModel> _accounts;

    public ViewManagerViewModel(
        IViewService     viewService,
        IConfigService   configService,
        ICommandRegistry registry,
        IEnumerable<SavedView>  savedViews,
        MailFolderModel? currentFolder,
        AccountModel?    currentAccount,
        ViewMode         currentViewMode,
        MessageFilter    currentFilter,
        MessageSort      currentSort,
        int?             currentDayLimit = null,
        bool             isCreateMode    = false,
        string?          activeFlagFilterId = null,
        IEnumerable<AccountModel>? accounts = null)
    {
        _accounts      = accounts?.ToList() ?? [];
        _viewService   = viewService;
        _configService = configService;
        _registry      = registry;
        _isCreateMode  = isCreateMode;

        CurrentFolder    = currentFolder;
        CurrentAccount   = currentAccount;
        CurrentViewMode  = currentViewMode;
        CurrentFilter    = currentFilter;
        CurrentSort      = currentSort;
        CurrentDayLimit  = currentDayLimit;
        _activeFlagFilterId = activeFlagFilterId;

        SavedViews = new ObservableCollection<SavedView>(savedViews);
    }

    // ── Commands ──────────────────────────────────────────────────────────────────

    /// <summary>
    /// Returns true only for real IMAP folders — not virtual sentinels (All Inboxes, All Mail,
    /// view sentinels, account-mail sentinels, etc.) which all start with the NUL character.
    /// </summary>
    private static bool IsRealImapFolder(MailFolderModel? folder) =>
        folder != null &&
        !folder.IsHeader &&
        folder.AccountId != Guid.Empty &&
        !folder.FullName.StartsWith('\x00');

    [RelayCommand]
    private void SaveAsNew()
    {
        var view = new SavedView
        {
            Name         = GenerateName(),
            ViewMode     = CurrentViewMode.ToString().ToLowerInvariant(),
            Filter       = FilterKey(CurrentFilter),
            Sort         = SortKey(CurrentSort),
            DaysOfMail   = CurrentDayLimit,
            FlagFilterId = _activeFlagFilterId,
        };

        if (IsRealImapFolder(CurrentFolder) && CurrentAccount != null)
        {
            view.Folders.Add(new ViewFolder
            {
                AccountId          = CurrentAccount.Id,
                FolderFullName     = CurrentFolder!.FullName,
                AccountDisplayName = CurrentAccount.AccountLabel,
                FolderDisplayName  = CurrentFolder.DisplayName,
            });
        }
        else if (CurrentFolder != null &&
                 CurrentFolder.FullName.StartsWith('\x00'))
        {
            // Strip the NUL sentinel prefix — storing it causes JSON serialization
            // edge cases. ApplyViewAsync prepends it again when looking up the folder.
            view.VirtualFolderKey = CurrentFolder.FullName.Substring(1);
        }

        SavedViews.Add(view);
        SelectedView   = view;
        EditName       = view.Name;
        EditHotkey     = string.Empty;
        EditUnlimitedDays = !CurrentDayLimit.HasValue;
        EditDaysOfMail = CurrentDayLimit.HasValue ? CurrentDayLimit.Value.ToString() : string.Empty;

        // Mark the name as auto-generated so it updates live when the user changes the day limit
        // before confirming (OnEditNameChanged will clear this once the user types).
        _isAutoName = _isCreateMode;

        // Enter edit mode so the user can configure and name the new view.
        IsEditMode = true;
        EditModeEntered?.Invoke(this, EventArgs.Empty);

        Persist();
        ViewsChanged?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private void Save()
    {
        if (SelectedView == null) return;

        if (CurrentFolderDiffersFromSelected && CurrentFolder != null && CurrentAccount != null)
        {
            FolderConflictDetected?.Invoke(this, new FolderConflictEventArgs(
                CurrentFolder.ShownName,
                SelectedView.Folders.Select(ShownFolderName).ToList(),
                CombinedFolderName(SelectedView),
                offersReplace: !IsSavedSearch(SelectedView)));
            // The code-behind calls ResolveConflict after the user responds.
            return;
        }

        CommitEdits();
        Persist();
        ViewsChanged?.Invoke(this, EventArgs.Empty);
        // In manage mode, return to read-only view after saving.
        if (IsManageMode) IsEditMode = false;
    }

    /// <summary>Called by the code-behind after the user answers the folder-conflict prompt.</summary>
    public void ResolveConflict(FolderConflictResolution resolution)
    {
        if (SelectedView == null || CurrentFolder == null || !IsRealImapFolder(CurrentFolder) || CurrentAccount == null) return;

        // A view of a combined folder (#1102) has no folder list to add to: adding would quietly turn
        // it into a view of the one new folder. Its choices are replacing, or a new view.
        var combined = CombinedFolderName(SelectedView) != null;
        if (combined && resolution == FolderConflictResolution.Add) return;
        // A saved search is never replaced by a folder: the search would be lost for good.
        if (IsSavedSearch(SelectedView) && resolution == FolderConflictResolution.Replace) return;
        if (resolution == FolderConflictResolution.SaveAsNew)
        {
            SaveEditsAsNewView();
            return;
        }

        if (resolution == FolderConflictResolution.Replace)
        {
            SelectedView.Folders.Clear();
            // Its folders are now the list; the combined folder it used to show is gone.
            SelectedView.VirtualFolderKey = null;
        }

        if (resolution != FolderConflictResolution.Cancel)
        {
            if (!SelectedView.Folders.Any(vf =>
                    vf.AccountId == CurrentAccount.Id &&
                    string.Equals(vf.FolderFullName, CurrentFolder.FullName, StringComparison.OrdinalIgnoreCase)))
            {
                SelectedView.Folders.Add(new ViewFolder
                {
                    AccountId          = CurrentAccount.Id,
                    FolderFullName     = CurrentFolder.FullName,
                    AccountDisplayName = CurrentAccount.AccountLabel,
                    FolderDisplayName  = CurrentFolder.DisplayName,
                });
            }
            CommitEdits();
            Persist();
            ViewsChanged?.Invoke(this, EventArgs.Empty);
            OnPropertyChanged(nameof(SelectedFoldersSummary));
            // Saved, as Save without a folder question is: back to the summary, which now lists
            // the folder just added (#1102). Left in edit mode, nothing showed the save had happened.
            if (IsManageMode) IsEditMode = false;
        }
    }

    /// <summary>
    /// The folder question's "save a new view" (#1102). The view being edited keeps what it had,
    /// and the new view takes what the user typed in the edit panel: the day limit, and the name if
    /// they changed it (an unchanged name would only copy the old view's, so the new one gets its
    /// own suggestion). The key is not carried: it belongs to the old view, and two views cannot
    /// share one.
    /// </summary>
    private void SaveEditsAsNewView()
    {
        var original      = SelectedView!;
        var typedName     = EditName.Trim();
        var nameChanged   = typedName.Length > 0 && !string.Equals(typedName, original.Name, StringComparison.Ordinal);
        var unlimitedDays = EditUnlimitedDays;
        var days          = EditDaysOfMail;

        CancelEdit();                   // the view being edited keeps what it had
        SaveAsNew();                    // selects the new view, in edit mode

        if (nameChanged) EditName = typedName;
        EditUnlimitedDays = unlimitedDays;
        EditDaysOfMail    = unlimitedDays ? string.Empty : days;
        CommitEdits();
        Persist();
    }

    [RelayCommand]
    private void Delete()
    {
        if (SelectedView == null) return;
        var view = SelectedView;        // capture before Remove() fires CollectionChanged,
                                        // which nulls SelectedView via the ListBox binding
        if (ConfirmDeleteRequested is { } confirm && !confirm(DeleteViewQuestion(view.Name), DeleteViewTitle))
            return;
        var index = SavedViews.IndexOf(view);
        SavedViews.Remove(view);
        RemoveViewHotkey(view.Id);
        // The next view takes its place, or the one before it at the end of the list (#1102), as
        // in a Windows list; OnSelectedViewChanged loads its fields, or clears them when none is left.
        SelectedView = SavedViews.Count == 0 ? null : SavedViews[Math.Min(index, SavedViews.Count - 1)];
        Persist();
        ViewsChanged?.Invoke(this, EventArgs.Empty);
        ViewDeleted?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Raised after Delete has removed a view, for the View to place focus.</summary>
    public event EventHandler? ViewDeleted;

    /// <summary>
    /// Removes the auto-created phantom view when the Save View dialog is dismissed
    /// without saving (Escape, ✕, Cancel).
    /// <para>
    /// Unlike <see cref="Delete"/>, this method deliberately does <b>not</b> fire
    /// <see cref="ViewsChanged"/>.  Firing it from inside <c>OnClosing</c> causes
    /// a re-entrant UI update on the parent window (menu rebuild, folder-tree sync)
    /// while the dialog's message loop is still unwinding, which results in a COM
    /// apartment violation and an application crash.  The caller
    /// (<c>OpenViewManager</c>) calls <c>UpdateSavedViews()</c> on the main VM after
    /// <c>ShowDialog()</c> returns, which is the safe point to do that work.
    /// </para>
    /// </summary>
    internal void CancelCreate()
    {
        if (SelectedView == null) return;
        var view = SelectedView;        // capture before collection change can null it
        SavedViews.Remove(view);
        RemoveViewHotkey(view.Id);
        Persist();
        // Do NOT fire ViewsChanged here.
    }

    /// <summary>Enter edit mode for the selected view.</summary>
    [RelayCommand(CanExecute = nameof(HasSelectedView))]
    private void StartEdit()
    {
        IsEditMode = true;
        EditModeEntered?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Leave edit mode, restoring the edit fields to the saved view state.</summary>
    [RelayCommand]
    private void CancelEdit()
    {
        if (SelectedView != null)
        {
            EditName       = SelectedView.Name;
            EditHotkey     = GetEffectiveHotkey(SelectedView);
            EditUnlimitedDays = !SelectedView.DaysOfMail.HasValue;
            EditDaysOfMail = SelectedView.DaysOfMail.HasValue ? SelectedView.DaysOfMail.Value.ToString() : string.Empty;
        }
        IsEditMode = false;
    }

    /// <summary>
    /// Stores the selected view as the one to apply and asks the dialog to close.
    /// The actual ApplyViewAsync call happens in OpenViewManager after ShowDialog() returns,
    /// so the dialog's message loop is fully dead before the parent window is mutated.
    /// </summary>
    [RelayCommand(CanExecute = nameof(HasSelectedView))]
    private void ApplySelectedView()
    {
        ViewRequestedToApply = SelectedView;
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void RequestSetHotkey() => SetHotkeyRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>Called by code-behind after KeyCaptureDialog returns a gesture.</summary>
    public void ApplyHotkey(Key key, ModifierKeys modifiers)
    {
        EditHotkey = GestureHelper.Format(key, modifiers);
    }

    [RelayCommand]
    private void ClearHotkey() => EditHotkey = string.Empty;

    // ── Selection sync ────────────────────────────────────────────────────────────

    partial void OnSelectedViewChanged(SavedView? value)
    {
        // Always leave edit mode when the selection changes.
        IsEditMode = false;

        if (value == null)
        {
            EditName          = string.Empty;
            EditHotkey        = string.Empty;
            EditUnlimitedDays = true;
            EditDaysOfMail    = string.Empty;
        }
        else
        {
            EditName          = value.Name;
            EditHotkey        = GetEffectiveHotkey(value);
            EditUnlimitedDays = !value.DaysOfMail.HasValue;
            EditDaysOfMail    = value.DaysOfMail.HasValue ? value.DaysOfMail.Value.ToString() : string.Empty;
        }
    }

    // ── Name generation ───────────────────────────────────────────────────────────

    /// <summary>Generates the initial suggested name using the app's current day limit snapshot.</summary>
    public string GenerateName() => BuildName(CurrentDayLimit);

    /// <summary>
    /// Regenerates the suggested name using the current edit-panel day limit values.
    /// Called while the user is still filling in the create-mode form so the name
    /// stays in sync as they change the day scope.
    /// </summary>
    private string GenerateNameWithEditedDays()
    {
        if (EditUnlimitedDays) return BuildName(null);
        if (IsValidDayLimit(EditDaysOfMail) && int.TryParse(EditDaysOfMail.Trim(), out var d))
            return BuildName(d);
        return BuildName(null);
    }

    /// <summary>
    /// If the name is still the auto-generated suggestion (not manually edited) and we are
    /// in create mode, refresh it to reflect the current day-limit edit state.
    /// </summary>
    private void UpdateAutoName()
    {
        if (!_isAutoName || !_isCreateMode) return;
        _updatingAutoName = true;
        EditName = GenerateNameWithEditedDays();
        _updatingAutoName = false;
    }

    /// <summary>Builds a suggested view name using the supplied day limit (or null for unlimited).</summary>
    private string BuildName(int? dayLimit)
    {
        var sb = new StringBuilder();

        // Only prefix the account name for real IMAP folders.
        // Virtual folders (All Mail, All Inboxes, All Drafts, etc.) span multiple
        // accounts, so prefixing one account name is misleading.
        if (CurrentAccount != null && IsRealImapFolder(CurrentFolder))
        {
            // Use first word of account display name if multi-word.
            var words = CurrentAccount.AccountLabel.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            sb.Append(words[0]);
            if (words.Length > 1) sb.Append(' ').Append(words[1]); // e.g. "The Idea" from "The Idea Place"
            sb.Append(' ');
        }

        sb.Append(CurrentFolder?.ShownName ?? Strings.ViewManagerVm_DefaultFolderName);

        var extras = new System.Collections.Generic.List<string>();
        if (CurrentViewMode != ViewMode.Messages)
            extras.Add(ModeLabel(CurrentViewMode.ToString().ToLowerInvariant()));
        if (CurrentFilter != MessageFilter.All)
            // Through FilterKey — see the matching call in SelectedStateSummary.
            extras.Add(FilterLabel(FilterKey(CurrentFilter)));
        if (CurrentSort != MessageSort.DateDescending)
            extras.Add(SortLabel(CurrentSort.ToString()));
        extras.Add(dayLimit is { } days ? LastDays(days) : Strings.ViewManagerVm_AllDays);

        if (extras.Count > 0)
            sb.Append(", ").Append(string.Join(" ", extras));

        return sb.ToString();
    }

    // ── Private helpers ───────────────────────────────────────────────────────────

    private void CommitEdits()
    {
        if (SelectedView == null) return;

        // Update name
        SelectedView.Name = string.IsNullOrWhiteSpace(EditName) ? SelectedView.Name : EditName.Trim();

        // Update hotkey — save to view and to hotkeys.json
        var oldHotkey = SelectedView.Hotkey;
        SelectedView.Hotkey = string.IsNullOrWhiteSpace(EditHotkey) ? null : EditHotkey;

        if (SelectedView.Hotkey != oldHotkey)
            PersistHotkey(SelectedView);

        // Update day limit — "unlimited" checkbox wins; otherwise parse the text box
        SelectedView.DaysOfMail = EditUnlimitedDays
            ? null
            : (int.TryParse(EditDaysOfMail.Trim(), out var days) && days > 0 ? days : null);
    }

    private void Persist()
    {
        _viewService.Save(SavedViews.ToList());
    }

    /// <summary>
    /// Saves the view's hotkey as a user override in hotkeys.json so it appears in
    /// Settings → Keyboard Shortcuts and is picked up by FindByGesture at runtime.
    /// </summary>
    private void PersistHotkey(SavedView view)
    {
        var commandId = $"view.saved.{view.Id}";
        var cfg = _configService.Load();

        // Remove any existing binding for this view command.
        cfg.CustomHotkeys.RemoveAll(h => h.CommandId == commandId);

        // Add the new binding if a hotkey was set. Also remove any *other* binding that
        // claims the same gesture — without this, an orphan binding for a deleted view
        // (matching the same key combo) would win the FindByGesture iteration and silently
        // suppress this new binding. We can't reach those orphans through the SavedViews
        // conflict check in the dialog because the corresponding views no longer exist.
        if (!string.IsNullOrEmpty(view.Hotkey))
        {
            cfg.CustomHotkeys.RemoveAll(h =>
                string.Equals(h.Gesture, view.Hotkey, StringComparison.OrdinalIgnoreCase));
            cfg.CustomHotkeys.Add(new HotkeyBinding
            {
                CommandId = commandId,
                Gesture   = view.Hotkey,
            });
        }

        _configService.Save(cfg);

        // Refresh the registry so the new binding takes effect immediately.
        _registry.ApplyUserOverrides(cfg.CustomHotkeys);
    }

    private void RemoveViewHotkey(Guid viewId)
    {
        var commandId = $"view.saved.{viewId}";
        var cfg = _configService.Load();
        cfg.CustomHotkeys.RemoveAll(h => h.CommandId == commandId);
        _configService.Save(cfg);
        _registry.ApplyUserOverrides(cfg.CustomHotkeys);
    }

    /// <summary>Returns the effective hotkey: user override if present, otherwise the view's stored hotkey.</summary>
    private string GetEffectiveHotkey(SavedView view)
    {
        var commandId = $"view.saved.{view.Id}";
        var cfg       = _configService.Load();
        var binding   = cfg.CustomHotkeys.FirstOrDefault(h => h.CommandId == commandId);
        if (binding?.IsNoKey == true) return string.Empty;   // its key was given to another command (#1044)
        return binding?.Gesture ?? view.Hotkey ?? string.Empty;
    }

    // ── Label helpers (keep in sync with existing label patterns) ─────────────────

    /// <summary>"last 30 days", to sit inside a view's summary or suggested name.</summary>
    private static string LastDays(int days) =>
        StringsHelper.Count(days, Strings.ViewManagerVm_LastDays_One, Strings.ViewManagerVm_LastDays_Other);

    private static string ModeLabel(string mode) => mode switch
    {
        "conversations" => Strings.MainVm_ModeConversations,
        "from"          => Strings.MainVm_ModeFrom,
        "to"            => Strings.MainVm_ModeTo,
        _               => Strings.MainVm_ModeMessages,
    };

    private static string FilterLabel(string filter) => filter switch
    {
        "unread"      => Strings.MainVm_FilterUnread,
        "read"        => Strings.MainVm_FilterRead,
        "attachments" => Strings.MainVm_FilterWithAttachments,
        "replied"     => Strings.MainVm_FilterReplied,
        "forwarded"   => Strings.MainVm_FilterForwarded,
        // "tome" was missing until the enum-coverage test in WatchedConversationsPhase2Tests went
        // looking: FilterKey has always written it, so a saved view using the To Me filter
        // described itself as "All" in the View Manager. Every key FilterKey can produce needs an
        // arm here — that test now enforces it.
        "tome"        => Strings.MainVm_FilterToMe,
        "flagged"     => Strings.MainVm_FilterFlagged,
        "watched"     => Strings.MainVm_FilterWatched,
        _             => Strings.ViewManagerVm_FilterAll,
    };

    private static string SortLabel(string sort) => sort switch
    {
        "dateAsc"   or nameof(MessageSort.DateAscending)   => Strings.MainVm_SortOldestFirst,
        "alphaAsc"  or nameof(MessageSort.AlphaAscending)  => Strings.MainVm_SortAToZ,
        "alphaDesc" or nameof(MessageSort.AlphaDescending) => Strings.MainVm_SortZToA,
        "countDesc" or nameof(MessageSort.CountDescending) => Strings.MainVm_SortMostMessages,
        "countAsc"  or nameof(MessageSort.CountAscending)  => Strings.MainVm_SortFewestMessages,
        _                                                   => Strings.ViewManagerVm_SortNewestFirst,
    };

    // These were local copies of the ConfigModel mappings and they drifted: SortKey had no
    // FlaggedFirst arm, so saving a view while "Flagged First" was active silently stored
    // "dateDesc" — even though ParseSort has always understood "flaggedFirst".
    private static string FilterKey(MessageFilter f) => ConfigModel.ToConfigString(f);

    private static string SortKey(MessageSort s) => ConfigModel.ToConfigString(s);
}

// ── Event args ────────────────────────────────────────────────────────────────────

public class FolderConflictEventArgs(string newFolder, IReadOnlyList<string> existingFolders, string? combinedFolder = null,
                                     bool offersReplace = true) : EventArgs
{
    /// <summary>
    /// False for a saved search (#1102): a folder must not replace it, so the question is OK (save a
    /// new view of the folder) or Cancel, and Yes/No/Cancel is not offered.
    /// </summary>
    public bool OffersReplace { get; } = offersReplace;

    public string NewFolder { get; } = newFolder;
    public IReadOnlyList<string> ExistingFolders { get; } = existingFolders;

    /// <summary>
    /// Set when the view shows a combined folder (All Inboxes, …) rather than a list of folders. Then
    /// nothing can be added to it: the choices are <see cref="FolderConflictResolution.Replace"/> and
    /// <see cref="FolderConflictResolution.SaveAsNew"/> (#1102).
    /// </summary>
    public string? CombinedFolder { get; } = combinedFolder;

    /// <summary>The question to ask, and what Yes and No do, in the words the user reads.</summary>
    public string Question
    {
        get
        {
            // The question, a blank line, then one line per button. Each line is its own string:
            // a line break inside a resource would break the pseudo-language check.
            var (question, choices) =
                !OffersReplace
                ? (StringsHelper.Format(Strings.ViewManagerVm_ConflictSearch, CombinedFolder, NewFolder),
                   new[] { StringsHelper.Format(Strings.ViewManagerVm_ConflictOkSaveNew, NewFolder) })
                : CombinedFolder is { } combined
                ? (StringsHelper.Format(Strings.ViewManagerVm_ConflictCombined, combined, NewFolder),
                   new[]
                   {
                       StringsHelper.Format(Strings.ViewManagerVm_ConflictYesReplaceCombined, combined, NewFolder),
                       StringsHelper.Format(Strings.ViewManagerVm_ConflictNoSaveNew, NewFolder),
                   })
                : (StringsHelper.Format(Strings.ViewManagerVm_ConflictNotInView, NewFolder, string.Join(", ", ExistingFolders)),
                   new[]
                   {
                       StringsHelper.Count(ExistingFolders.Count, Strings.ViewManagerVm_ConflictYesReplace_One, Strings.ViewManagerVm_ConflictYesReplace_Other, NewFolder),
                       StringsHelper.Count(ExistingFolders.Count, Strings.ViewManagerVm_ConflictNoAdd_One, Strings.ViewManagerVm_ConflictNoAdd_Other, NewFolder),
                   });
            return question + "\n\n" + string.Join("\n", choices.Append(Strings.ViewManagerVm_ConflictCancel));
        }
    }

    /// <summary>What No means for this question.</summary>
    public FolderConflictResolution NoMeans =>
        CombinedFolder != null ? FolderConflictResolution.SaveAsNew : FolderConflictResolution.Add;
}

public enum FolderConflictResolution { Replace, Add, Cancel, SaveAsNew }

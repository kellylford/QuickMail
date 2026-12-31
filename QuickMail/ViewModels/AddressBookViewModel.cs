using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;

namespace QuickMail.ViewModels;

/// <summary>
/// Backs the Address Book window. Owns the contacts list, the groups list,
/// and the To/Cc/Bcc insert actions. Keeps all business logic out of the
/// view code-behind — view code only handles focus, dialogs, and key wiring.
/// </summary>
public partial class AddressBookViewModel : ObservableObject
{
    private readonly IContactService _contactService;
    private readonly IContactSyncService? _contactSync;
    private readonly IAccountService? _accountService;
    private readonly Dictionary<Guid, string> _accountLabels = [];
    private readonly bool _showFieldLabels;
    private List<ContactModel> _allContacts = [];

    // True when the address went in; false when it could not (the host already said why).
    private Func<ContactModel, bool>? _toInsertAction;
    private Func<ContactModel, bool>? _ccInsertAction;
    private Func<ContactModel, bool>? _bccInsertAction;

    private Action<ContactModel>? _searchFromAction;
    private Action<ContactModel>? _searchToAction;

    /// <summary>
    /// Raised by destructive operations (e.g. delete group) so the View can
    /// show a MessageBox and return the user's choice. The VM never touches
    /// System.Windows types directly.
    /// </summary>
    public event Func<string, string, Task<bool>>? ConfirmRequested;

    /// <summary>
    /// Raised for screen-reader announcements. The View subscribes and calls
    /// <see cref="QuickMail.Views.AccessibilityHelper.Announce"/> so the VM
    /// stays free of System.Windows types. Every call passes a category
    /// argument per the announcement rules in CLAUDE.md.
    /// </summary>
    public event Action<string, AnnouncementCategory>? AnnouncementRequested;

    private void Announce(string text, AnnouncementCategory category) =>
        AnnouncementRequested?.Invoke(text, category);

    // ── Focus after a delete (issue #265) ─────────────────────────────────────
    // Deleting a contact or group used to clear the selection, so keyboard focus was left on a
    // row that no longer existed and the next arrow key started again from the top. The delete
    // now selects the neighbouring row and asks the View to focus it BEFORE the deleted rows are
    // taken out of the list — the same ordering the message list uses (issue #667), so the row
    // that holds focus is never the one being removed. Focus itself is the View's business; these
    // events only say when and where.

    /// <summary>
    /// Raised just before contacts are removed from <see cref="FilteredContacts"/>, after
    /// <see cref="SelectedContact"/> has been moved to the surviving neighbour. The View focuses that
    /// row synchronously and returns whether keyboard focus actually reached it.
    /// </summary>
    public event Func<bool>? ContactListFocusNowRequested;

    /// <summary>
    /// Raised after a contact delete when <see cref="ContactListFocusNowRequested"/> could not land
    /// focus — including when the list is now empty. The View queues a focus move onto the selected
    /// contact, or onto the list itself when nothing is left to select.
    /// </summary>
    public event Action? ContactListFocusRequested;

    /// <summary>The <see cref="ContactListFocusNowRequested"/> counterpart for the Groups list.</summary>
    public event Func<bool>? GroupsListFocusNowRequested;

    /// <summary>The <see cref="ContactListFocusRequested"/> counterpart for the Groups list.</summary>
    public event Action? GroupsListFocusRequested;

    /// <summary>
    /// Raised just before a member is removed from <see cref="SelectedGroupMembers"/>, with the
    /// member to land on. The members list's selection is the View's own, so the View selects that
    /// member, focuses its row synchronously, and returns whether keyboard focus reached it.
    /// </summary>
    public event Func<ContactModel, bool>? GroupMemberFocusNowRequested;

    /// <summary>
    /// Raised after a member removal when <see cref="GroupMemberFocusNowRequested"/> could not land
    /// focus, including when the group is now empty.
    /// </summary>
    public event Action? GroupMembersListFocusRequested;

    /// <summary>
    /// The row selection should land on when <paramref name="leaving"/> are removed from
    /// <paramref name="items"/>: the first survivor after the first leaving row, else the last
    /// survivor before it. Null when none of <paramref name="leaving"/> is in the list, or when
    /// every row is leaving.
    /// </summary>
    internal static T? FindLandingRow<T>(IList<T> items, IReadOnlyCollection<T> leaving) where T : class
    {
        var doomed = new HashSet<T>(leaving, ReferenceEqualityComparer.Instance);
        var first = -1;
        for (var i = 0; i < items.Count; i++)
            if (doomed.Contains(items[i])) { first = i; break; }
        if (first < 0) return null;

        for (var i = first + 1; i < items.Count; i++)
            if (!doomed.Contains(items[i])) return items[i];
        for (var i = first - 1; i >= 0; i--)
            if (!doomed.Contains(items[i])) return items[i];
        return null;
    }

    public bool HasInsertActions => _toInsertAction != null;

    public void SetInsertActions(
        Action<ContactModel> toAction,
        Action<ContactModel> ccAction,
        Action<ContactModel> bccAction) =>
        SetInsertActionsThatMayFail(
            c => { toAction(c); return true; },
            c => { ccAction(c); return true; },
            c => { bccAction(c); return true; });

    /// <summary>
    /// Insert actions that can fail, returning false once they have told the user why (#1123: the
    /// standalone address book opens a compose window on the first insert, and that can fail). A group
    /// insert stops at the first failure, so it is reported once and no count is announced.
    /// </summary>
    public void SetInsertActionsThatMayFail(
        Func<ContactModel, bool> toAction,
        Func<ContactModel, bool> ccAction,
        Func<ContactModel, bool> bccAction)
    {
        _toInsertAction = toAction;
        _ccInsertAction = ccAction;
        _bccInsertAction = bccAction;
        OnPropertyChanged(nameof(HasInsertActions));
        SentTo?.SetInsertActions(c => toAction(c), c => ccAction(c), c => bccAction(c));
    }

    /// <summary>
    /// True when the host window can show mail for a contact (issue #370). Only the main
    /// window sets these — the address book opened from a compose window has no message list
    /// to show results in, so it hides the two "Find mail…" actions entirely.
    /// </summary>
    public bool HasSearchActions => _searchFromAction != null && _searchToAction != null;

    /// <summary>
    /// Supplies the "find mail from / to this contact" actions. The host decides what a search
    /// means and when to run it — the address book only reports which contact was chosen.
    /// </summary>
    public void SetSearchActions(
        Action<ContactModel> searchFromAction,
        Action<ContactModel> searchToAction)
    {
        _searchFromAction = searchFromAction;
        _searchToAction   = searchToAction;
        OnPropertyChanged(nameof(HasSearchActions));
    }

    public AddressBookViewModel(
        IContactService contactService,
        IContactSyncService? contactSync = null,
        IAccountService? accountService = null,
        IConfigService? configService = null,
        IRecipientHistory? recipientHistory = null)
    {
        _contactService = contactService;
        _contactSync    = contactSync;
        // Exposed so dialogs (e.g. GroupManagerWindow) opened from this address book
        // can re-use the same IContactService instance.
        ContactService = contactService;

        // Map owning-account id → label so synced contacts can show which account they came
        // from (issue #256) and so the Filter menu can name them. Re-read on every load, not
        // just at construction, so an account added or removed while the address book is
        // open is picked up by the next refresh.
        _accountService = accountService;
        RefreshAccountLabels();

        _showFieldLabels = configService?.Load().ContactListShowFieldLabels ?? false;

        if (recipientHistory is not null)
        {
            SentTo = new PeopleSentToViewModel(recipientHistory, contactService,
                () => configService?.Load().RememberRecipients ?? false, _showFieldLabels);
            SentTo.ContactsChanged += ReloadContactsAsync;
        }
    }

    private void RefreshAccountLabels()
    {
        if (_accountService is null) return;
        _accountLabels.Clear();
        foreach (var a in _accountService.LoadAccounts())
            _accountLabels[a.Id] = a.AccountLabel;
    }

    /// <summary>True when contact sync is wired up, enabling the "Sync Contacts Now" affordance.</summary>
    public bool CanSyncContacts => _contactSync != null;

    /// <summary>
    /// The IContactService the VM was constructed with. Exposed so dialogs opened
    /// from the address book (e.g. <c>GroupManagerWindow</c>) can share the same
    /// instance — important because the single <c>_loadLock</c> must be shared to
    /// avoid the deadlock risk described in the spec.
    /// </summary>
    public IContactService ContactService { get; }

    public ObservableCollection<ContactModel> FilteredContacts { get; } = [];

    // ── Account filter ───────────────────────────────────────────────────────
    // The contact list can be narrowed to one account (or to the local address
    // book) from the "Filter" button next to the search box. The options are
    // rebuilt on every load so an account added or removed while the address
    // book is open is reflected the next time contacts are refreshed.

    /// <summary>
    /// Choices for the Filter menu: "All accounts" first, then "Local address book",
    /// then one entry per account, alphabetically.
    /// </summary>
    public ObservableCollection<AccountFilterOption> AccountFilterOptions { get; } = [];

    private AccountFilterOption _selectedAccountFilter = new(AccountFilterKind.All, Strings.AddressBookVm_AllAccounts);

    /// <summary>The filter currently in effect. Never null — it starts on "All accounts".</summary>
    public AccountFilterOption SelectedAccountFilter
    {
        get => _selectedAccountFilter;
        private set
        {
            if (ReferenceEquals(_selectedAccountFilter, value)) return;
            _selectedAccountFilter = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(AccountFilterButtonName));
        }
    }

    /// <summary>
    /// Accessible name for the Filter button — a short label that also carries the active
    /// filter, so tabbing to the button reports what the list is currently showing. The
    /// visible button text is this string with an access key added by the View (see
    /// <c>AccessKeyLabelConverter</c>); the VM stays free of WPF markup conventions.
    /// </summary>
    public string AccountFilterButtonName => StringsHelper.Format(Strings.AddressBookVm_FilterName, SelectedAccountFilter.Name);

    /// <summary>
    /// Applies a filter chosen from the menu. Always refreshes every option's check state,
    /// even when the choice did not change, because activating a menu item clears its own
    /// check mark before this runs.
    /// </summary>
    [RelayCommand]
    public void SelectAccountFilter(AccountFilterOption? option)
    {
        if (option is null) return;
        ApplyAccountFilter(option, announce: true);
    }

    private void ApplyAccountFilter(AccountFilterOption option, bool announce)
    {
        SelectedAccountFilter = option;
        foreach (var o in AccountFilterOptions)
        {
            o.IsSelected = ReferenceEquals(o, option);
            o.RefreshIsSelected();
        }
        ApplyFilter(SearchText);
        if (!announce) return;
        Announce(
            StringsHelper.Count(FilteredContacts.Count,
                Strings.AddressBookVm_FilterResult_One, Strings.AddressBookVm_FilterResult_Other, option.Name),
            AnnouncementCategory.Result);
    }

    /// <summary>
    /// Rebuilds the filter menu from the configured accounts. Only accounts we have a name
    /// for are offered: an account we cannot name would appear as a second, indistinguishable
    /// "Synced contact" entry, which is unusable by ear. Contacts owned by an account that is
    /// no longer configured stay reachable under "All accounts". The active filter is carried
    /// across the rebuild by kind and account id; if its account has gone away the filter
    /// falls back to "All accounts".
    /// </summary>
    private void RebuildAccountFilterOptions()
    {
        var previous = SelectedAccountFilter;
        var accounts = _accountLabels;

        AccountFilterOptions.Clear();
        AccountFilterOptions.Add(new AccountFilterOption(AccountFilterKind.All, Strings.AddressBookVm_AllAccounts));
        AccountFilterOptions.Add(new AccountFilterOption(AccountFilterKind.Local, Strings.AddressBookVm_LocalAddressBook));
        foreach (var (id, label) in accounts.OrderBy(a => a.Value, StringComparer.CurrentCultureIgnoreCase))
            AccountFilterOptions.Add(new AccountFilterOption(AccountFilterKind.Account, label, id));

        var restored = AccountFilterOptions.FirstOrDefault(o =>
                           o.Kind == previous.Kind && o.AccountId == previous.AccountId)
                       ?? AccountFilterOptions[0];
        SelectedAccountFilter = restored;
        foreach (var o in AccountFilterOptions)
            o.IsSelected = ReferenceEquals(o, restored);
    }

    // ── Group state ──────────────────────────────────────────────────────────

    /// <summary>All groups, sorted by LastUsedTicks descending.</summary>
    public ObservableCollection<GroupModel> Groups { get; } = [];

    /// <summary>
    /// Members of the currently selected group, resolved against the live
    /// contact list. Rebuilt whenever SelectedGroup changes (or contacts
    /// change) so the right pane always shows what would actually be inserted.
    /// </summary>
    public ObservableCollection<ContactModel> SelectedGroupMembers { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedContact))]
    [NotifyPropertyChangedFor(nameof(CanEditContact))]
    [NotifyPropertyChangedFor(nameof(CanDeleteContact))]
    [NotifyPropertyChangedFor(nameof(CanFindMailForContact))]
    private ContactModel? _selectedContact;

    public bool HasSelectedContact => SelectedContact != null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedGroup))]
    private GroupModel? _selectedGroup;

    public bool HasSelectedGroup => SelectedGroup is not null;

    [ObservableProperty]
    private string _searchText = string.Empty;

    // ── Contact editing ──────────────────────────────────────────────────────

    [ObservableProperty]
    private string _editName = string.Empty;

    [ObservableProperty]
    private string _editEmail = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsContactReadOnly))]
    [NotifyPropertyChangedFor(nameof(CanEditContact))]
    [NotifyPropertyChangedFor(nameof(CanDeleteContact))]
    private bool _isEditingContact;

    private enum ContactEditMode { None, Adding, Editing }
    private ContactEditMode _contactEditMode = ContactEditMode.None;
    private int _editingContactId;

    public bool IsContactReadOnly => !IsEditingContact;
    // Synced contacts (issue #256) are read-only: they're owned by the server, so Edit/Delete are
    // disabled for them. A local contact with the same address can still be added and edited.
    public bool CanEditContact    => HasSelectedContact && !IsEditingContact && SelectedContact!.IsLocal;
    // Delete acts on the whole selection, so it is available when ANY selected contact is local
    // (issue #827): with a mixed selection it deletes the local ones and leaves the synced ones.
    // While a delete is under way the answer is held at true: the Delete button may hold keyboard
    // focus, and a focused button that goes disabled has WPF move focus somewhere of its own choosing
    // before the delete can put it on the neighbouring row. A second press meanwhile is ignored by
    // DeleteSelectedContactsAsync itself.
    public bool CanDeleteContact  =>
        _deleteInProgress || (!IsEditingContact && ContactsToDelete().Any(c => c.IsLocal));

    private bool _deleteInProgress;

    // The contact list is multi-select, and a ListView's SelectedItems cannot be bound, so the View
    // pushes it here on every selection change (SetSelectedContacts).
    private IReadOnlyList<ContactModel> _selectedContacts = [];

    /// <summary>
    /// Tells the ViewModel which contacts are selected in the list. Called by the View whenever the
    /// list's selection changes, since multi-selection has no bindable property.
    /// </summary>
    public void SetSelectedContacts(IEnumerable<ContactModel> contacts)
    {
        _selectedContacts = contacts.ToList();
        OnPropertyChanged(nameof(CanDeleteContact));
    }

    /// <summary>
    /// The contacts a Delete acts on: the list's selection, or just <see cref="SelectedContact"/>
    /// when the pushed selection does not include it (it was set without going through the list).
    /// </summary>
    private IReadOnlyList<ContactModel> ContactsToDelete()
    {
        if (SelectedContact is not { } current) return _selectedContacts;
        return _selectedContacts.Contains(current) ? _selectedContacts : [current];
    }

    [ObservableProperty]
    private string _contactError = string.Empty;

    partial void OnSelectedContactChanged(ContactModel? value)
    {
        if (!IsEditingContact)
        {
            EditName     = value?.DisplayName  ?? string.Empty;
            EditEmail    = value?.EmailAddress ?? string.Empty;
            ContactError = string.Empty;
        }
    }

    // ── Group editing ────────────────────────────────────────────────────────

    /// <summary>
    /// Name typed into the "New group" textbox at the bottom of the Groups
    /// tab. Cleared after a successful create or rename.
    /// </summary>
    [ObservableProperty]
    private string _newGroupName = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyFilter(value);

    partial void OnSelectedGroupChanged(GroupModel? value)
    {
        if (!_suppressMemberRebuild) RebuildSelectedGroupMembers();
    }

    // Set only for the synchronous stretch in which RemoveContactFromGroupAsync refreshes Groups.
    // Refilling Groups makes the Groups list's binding drop and restore SelectedGroup, which would
    // otherwise clear and rebuild the members list — including the row that just took focus.
    private bool _suppressMemberRebuild;

    [RelayCommand]
    public async Task LoadAsync()
    {
        await ReloadContactsAsync();
        await ReloadGroupsAsync();
        RebuildSelectedGroupMembers();
        // Not People I've Sent To: this runs after Sync Now, the Group Manager and other actions that
        // can happen while focus is on that tab's list, and refilling it would destroy the focused row.
        // The window fills it when it opens and each time the tab is arrived at.
    }

    /// <summary>
    /// Refills the Contacts tab only. Used after People I've Sent To saves someone as a contact (#1039):
    /// reloading that tab as well would rebuild the row keyboard focus just landed on.
    /// </summary>
    private async Task ReloadContactsAsync()
    {
        RefreshAccountLabels();
        _allContacts = await _contactService.LoadAllContactsAsync();
        foreach (var c in _allContacts)
            StampDisplay(c);
        // Options depend on the stamped SourceLabel, so rebuild after stamping
        // and before the filter runs.
        RebuildAccountFilterOptions();
        ApplyFilter(SearchText);
    }

    // ── People I've Sent To (#1039) ──────────────────────────────────────────

    /// <summary>The People I've Sent To tab, or null where there is no store of remembered people (tests).</summary>
    public PeopleSentToViewModel? SentTo { get; }

    public bool HasSentTo => SentTo is not null;

    /// <summary>
    /// Stamps the Account-column label and the composed accessible name onto a contact row
    /// (issue #256). Local contacts read as "Local address book"; synced contacts read as the
    /// owning account's name. The accessible name is concise field data by default, or labeled
    /// when the ContactListShowFieldLabels setting is on.
    /// </summary>
    private void StampDisplay(ContactModel c)
    {
        c.SourceLabel = c.IsLocal
            ? Strings.AddressBookVm_LocalAddressBook
            : (c.OwnerAccountId is { } id && _accountLabels.TryGetValue(id, out var label) ? label : Strings.AddressBookVm_SyncedContact);

        var name  = c.DisplayName?.Trim() ?? string.Empty;
        var email = c.EmailAddress;
        if (_showFieldLabels)
        {
            c.AccessibleName = string.IsNullOrEmpty(name)
                ? StringsHelper.Format(Strings.AddressBookVm_RowLabeledNoName, email, c.SourceLabel)
                : StringsHelper.Format(Strings.AddressBookVm_RowLabeled, name, email, c.SourceLabel);
        }
        else
        {
            c.AccessibleName = string.IsNullOrEmpty(name)
                ? StringsHelper.Format(Strings.AddressBookVm_RowNoName, email, c.SourceLabel)
                : StringsHelper.Format(Strings.AddressBookVm_Row, name, email, c.SourceLabel);
        }
    }

    [RelayCommand]
    private async Task SyncContactsNowAsync()
    {
        if (_contactSync is null) return;
        Announce(Strings.AddressBookVm_SyncingContacts, AnnouncementCategory.Status);
        var result = await _contactSync.SyncAllAsync();
        await LoadAsync();
        var message = result.Error is not null
            ? StringsHelper.Format(Strings.AddressBookVm_SyncFailed, result.Error)
            : result.AccountsSynced == 0
                ? Strings.AddressBookVm_NoSyncAccounts
                : StringsHelper.Count(result.ContactsFetched,
                    Strings.AddressBookVm_ContactsSynced_One, Strings.AddressBookVm_ContactsSynced_Other);
        Announce(message, AnnouncementCategory.Result);
    }

    [RelayCommand]
    private void BeginAddContact()
    {
        EditName           = string.Empty;
        EditEmail          = string.Empty;
        ContactError       = string.Empty;
        IsEditingContact   = true;
        _contactEditMode   = ContactEditMode.Adding;
        Announce(Strings.AddressBookVm_AddContact, AnnouncementCategory.Result);
    }

    [RelayCommand]
    private void BeginEditContact()
    {
        if (SelectedContact is not { } c) return;
        _editingContactId = c.Id;
        IsEditingContact  = true;
        _contactEditMode  = ContactEditMode.Editing;
        ContactError      = string.Empty;
        Announce(StringsHelper.Format(Strings.AddressBookVm_EditContact, c.DisplayName), AnnouncementCategory.Result);
    }

    [RelayCommand]
    private void CancelEdit()
    {
        IsEditingContact = false;
        _contactEditMode = ContactEditMode.None;
        if (SelectedContact is { } c)
        {
            EditName  = c.DisplayName;
            EditEmail = c.EmailAddress;
        }
        else
        {
            EditName  = string.Empty;
            EditEmail = string.Empty;
        }
        ContactError = string.Empty;
        Announce(Strings.AddressBookVm_EditCancelled, AnnouncementCategory.Result);
    }

    [RelayCommand]
    private async Task SaveContactAsync()
    {
        if (string.IsNullOrWhiteSpace(EditEmail))
        {
            ContactError = Strings.AddressBookVm_EmailRequired;
            return;
        }

        if (_contactEditMode == ContactEditMode.Adding)
        {
            await _contactService.UpsertContactAsync(new ContactModel
            {
                DisplayName   = EditName.Trim(),
                EmailAddress  = EditEmail.Trim(),
                LastUsedTicks = DateTimeOffset.UtcNow.UtcTicks,
            });
            var addedName = EditName.Trim();
            IsEditingContact = false;
            _contactEditMode = ContactEditMode.None;
            await LoadAsync();
            // Select the newly added contact by email
            var added = _allContacts.FirstOrDefault(c =>
                c.EmailAddress.Equals(EditEmail.Trim(), StringComparison.OrdinalIgnoreCase));
            // A new contact is local, so an account filter set earlier would hide it — the
            // user would be told it was added and see nothing appear. Drop back to
            // "All accounts" rather than saving into an invisible row, and say so.
            var filterReset = false;
            if (added is not null && !SelectedAccountFilter.Matches(added))
            {
                // announce: false — the single "added, filter reset" message below covers it.
                ApplyAccountFilter(AccountFilterOptions[0], announce: false);
                filterReset = true;
            }
            if (added is not null) SelectedContact = added;
            Announce(
                filterReset
                    ? StringsHelper.Format(Strings.AddressBookVm_AddedFilterReset, addedName)
                    : StringsHelper.Format(Strings.AddressBookVm_Added, addedName),
                AnnouncementCategory.Result);
        }
        else if (_contactEditMode == ContactEditMode.Editing)
        {
            var success = await _contactService.UpdateContactAsync(
                _editingContactId,
                EditName.Trim(),
                EditEmail.Trim());

            if (!success)
            {
                ContactError = Strings.AddressBookVm_EmailInUse;
                Announce(Strings.AddressBookVm_EmailInUse, AnnouncementCategory.Result);
                return;
            }

            var updatedName = EditName.Trim();
            IsEditingContact = false;
            _contactEditMode = ContactEditMode.None;
            await LoadAsync();
            // Restore selection by id
            SelectedContact = _allContacts.FirstOrDefault(c => c.Id == _editingContactId);
            Announce(StringsHelper.Format(Strings.AddressBookVm_Updated, updatedName), AnnouncementCategory.Result);
        }
    }

    [RelayCommand]
    private void AddToTo() { if (SelectedContact is { } c) _toInsertAction?.Invoke(c); }

    [RelayCommand]
    private void AddToCc() { if (SelectedContact is { } c) _ccInsertAction?.Invoke(c); }

    [RelayCommand]
    private void AddToBcc() { if (SelectedContact is { } c) _bccInsertAction?.Invoke(c); }

    // ── Find mail for a contact (issue #370) ─────────────────────────────────
    // A contact with no address cannot be searched for, so both commands no-op on one
    // rather than handing the host an empty string to search with.

    [RelayCommand]
    private void FindMailFromContact()
    {
        if (SelectedContact is { } c && !string.IsNullOrWhiteSpace(c.EmailAddress))
            _searchFromAction?.Invoke(c);
    }

    [RelayCommand]
    private void FindMailToContact()
    {
        if (SelectedContact is { } c && !string.IsNullOrWhiteSpace(c.EmailAddress))
            _searchToAction?.Invoke(c);
    }

    /// <summary>
    /// True when the two "Find mail…" actions are usable: the host wired them up and the
    /// selected contact has an address to search for.
    /// </summary>
    public bool CanFindMailForContact =>
        HasSearchActions && SelectedContact is { } c && !string.IsNullOrWhiteSpace(c.EmailAddress);

    // ── Group commands ───────────────────────────────────────────────────────

    /// <summary>
    /// Raised when the name box is done with: the group is created or renamed and selected, or there was
    /// nothing to change. Not raised for a name already in use, which leaves the text to be corrected.
    /// Comes before the result is announced, so the group's row being read does not cut it off.
    /// </summary>
    public event Action? GroupNameFinished;

    /// <summary>
    /// The group whose name is being edited in the name box, or null. An edit belongs to the group it
    /// was started on, whatever is selected by the time Enter is pressed. With none set, Rename acts on
    /// the selected group.
    /// </summary>
    public int? RenamingGroupId { get; set; }

    [RelayCommand]
    private async Task CreateGroupAsync()
    {
        var name = NewGroupName?.Trim();
        if (string.IsNullOrEmpty(name)) { GroupNameFinished?.Invoke(); return; }
        int id;
        try
        {
            id = await _contactService.CreateGroupAsync(name);
        }
        catch (DuplicateGroupNameException)
        {
            Announce(StringsHelper.Format(Strings.Groups_NameExists, name), AnnouncementCategory.Result);
            return;
        }
        catch (ArgumentException)
        {
            // Empty / whitespace name. The "New group" text box already
            // prevents this on Enter, but be defensive in case the command
            // is invoked programmatically.
            return;
        }
        NewGroupName = string.Empty;
        await ReloadGroupsAsync();
        var created = Groups.FirstOrDefault(g => g.Id == id);
        if (created is not null) SelectedGroup = created;
        GroupNameFinished?.Invoke();
        Announce(
            StringsHelper.Format(Strings.Groups_Created, name),
            AnnouncementCategory.Result);
    }

    [RelayCommand]
    private async Task DeleteGroupAsync()
    {
        if (SelectedGroup is not { } g) return;
        var confirmed = await RequestConfirmAsync(Strings.Groups_ConfirmTitle, g.DeleteQuestion);
        if (!confirmed) return;
        await DeleteGroupConfirmedAsync(g);
    }

    /// <summary>
    /// Deletes <paramref name="g"/> once the user has confirmed, leaving selection and keyboard
    /// focus on the neighbouring group (issue #265). Public, like <see cref="DeleteConfirmedAsync"/>,
    /// so the window-level focus tests can reach the deletion without the window's confirmation box.
    /// </summary>
    public async Task DeleteGroupConfirmedAsync(GroupModel g)
    {
        await _contactService.DeleteGroupAsync(g.Id);
        var deletedName = g.Name;

        // Land on the neighbouring group before this one leaves the list, then remove just this
        // row. A full ReloadGroupsAsync would clear and refill Groups, regenerating every row —
        // the one that had just received focus included — and nothing else about the other groups
        // changes when a group is deleted (issue #265).
        var row = Groups.FirstOrDefault(x => x.Id == g.Id);
        var landing = row is null ? null : FindLandingRow(Groups, [row]);
        var landed = false;
        SelectedGroup = landing;
        if (landing is not null)
            landed = GroupsListFocusNowRequested?.Invoke() == true;
        if (row is not null)
            Groups.Remove(row);
        else
            await ReloadGroupsAsync();   // the selection was stale; resync from disk
        if (!landed)
            GroupsListFocusRequested?.Invoke();

        // When focus landed on the next group, that group being read IS the confirmation; an
        // announcement here would only cut its reading off (the #667 reasoning). Spoken when there
        // was nowhere to land, where it is the only sign the delete happened.
        if (!landed)
            Announce(
                StringsHelper.Format(Strings.AddressBookVm_GroupDeleted, deletedName),
                AnnouncementCategory.Result);
    }

    [RelayCommand]
    private async Task RenameGroupAsync()
    {
        var g = RenamingGroupId is int id ? Groups.FirstOrDefault(x => x.Id == id) : SelectedGroup;
        if (g is null)
        {
            // Gone since the edit started: nothing left to rename.
            if (RenamingGroupId is not null) GroupNameFinished?.Invoke();
            return;
        }
        var newName = NewGroupName?.Trim();
        if (string.IsNullOrEmpty(newName) || newName == g.Name) { GroupNameFinished?.Invoke(); return; }
        try
        {
            await _contactService.RenameGroupAsync(g.Id, newName);
        }
        catch (DuplicateGroupNameException)
        {
            Announce(StringsHelper.Format(Strings.Groups_NameExists, newName), AnnouncementCategory.Result);
            return;
        }
        NewGroupName = string.Empty;
        await ReloadGroupsAsync();
        var renamed = Groups.FirstOrDefault(x => x.Id == g.Id);
        if (renamed is not null) SelectedGroup = renamed;
        GroupNameFinished?.Invoke();
        Announce(
            StringsHelper.Format(Strings.Groups_Renamed, newName),
            AnnouncementCategory.Result);
    }

    [RelayCommand]
    public async Task AddContactToGroupAsync(GroupModel? targetGroup)
    {
        if (SelectedContact is not { } c || targetGroup is null) return;
        await _contactService.AddMemberAsync(targetGroup.Id, c.Id);
        await ReloadGroupsAsync();
        // If the user is adding to the group they currently have selected,
        // refresh the members pane so they see the new member appear.
        if (SelectedGroup?.Id == targetGroup.Id)
        {
            SelectedGroup = Groups.FirstOrDefault(x => x.Id == targetGroup.Id);
            RebuildSelectedGroupMembers();
        }
        Announce(
            StringsHelper.Format(Strings.Groups_AddedMember, c.Display, targetGroup.Name),
            AnnouncementCategory.Result);
    }

    [RelayCommand]
    public async Task RemoveContactFromGroupAsync(ContactModel? contact)
    {
        if (SelectedGroup is not { } g || contact is null) return;
        await _contactService.RemoveMemberAsync(g.Id, contact.Id);
        var groups = await _contactService.LoadAllGroupsAsync();

        // Everything from here is synchronous, so nothing can change the selection in between.
        // Land on the neighbouring member before this one leaves the list, then remove only its row
        // (issue #265) — rebuilding the list would regenerate every row, the focused one included.
        var row = SelectedGroupMembers.FirstOrDefault(m => m.Id == contact.Id);
        var landing = row is null ? null : FindLandingRow(SelectedGroupMembers, [row]);
        var landed = landing is not null && GroupMemberFocusNowRequested?.Invoke(landing) == true;
        if (row is not null)
            SelectedGroupMembers.Remove(row);

        // Refresh the groups for the new member count, keeping the members list as it now is.
        _suppressMemberRebuild = true;
        try
        {
            ReplaceGroups(groups);
            SelectedGroup = Groups.FirstOrDefault(x => x.Id == g.Id);
        }
        finally { _suppressMemberRebuild = false; }
        if (row is null || SelectedGroup?.Id != g.Id)
            RebuildSelectedGroupMembers();

        if (!landed)
            GroupMembersListFocusRequested?.Invoke();

        // As for a group delete: once focus has landed on the next member, that is the feedback.
        if (!landed)
            Announce(
                StringsHelper.Format(Strings.Groups_RemovedMember, contact.Display, g.Name),
                AnnouncementCategory.Result);
    }

    /// <summary>
    /// Inserts all members of the selected group into the chosen field. The
    /// actual insert happens through the <c>Action&lt;ContactModel&gt;</c>
    /// set by the Compose window via <see cref="SetInsertActions"/>; this
    /// command just iterates the resolved members and calls the action for
    /// each one. The screen reader is told the final count, including any
    /// missing members that were silently skipped.
    /// </summary>
    private void InsertGroup(Func<ContactModel, bool> inserter)
    {
        if (SelectedGroup is not { } g) return;
        var ordered = SelectedGroupMembers
            .OrderByDescending(c => c.LastUsedTicks)
            .ThenBy(c => c.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
        // A failed insert has been reported by the host; going on would report it again for every
        // member, and the count below would claim addresses that never went in (#1123).
        foreach (var c in ordered)
            if (!inserter(c)) return;
        // Fire-and-forget: touch the group so it sorts to the top next time.
        _ = _contactService.TouchGroupAsync(g.Id);
        Announce(
            StringsHelper.Count(ordered.Count,
                Strings.AddressBookVm_InsertedFromGroup_One, Strings.AddressBookVm_InsertedFromGroup_Other, g.Name),
            AnnouncementCategory.Result);
    }

    [RelayCommand] private void AddGroupToTo()  => InsertGroup(c => _toInsertAction?.Invoke(c) ?? false);
    [RelayCommand] private void AddGroupToCc()  => InsertGroup(c => _ccInsertAction?.Invoke(c) ?? false);
    [RelayCommand] private void AddGroupToBcc() => InsertGroup(c => _bccInsertAction?.Invoke(c) ?? false);

    // ── Bulk contact ops ─────────────────────────────────────────────────────

    public Task DeleteConfirmedAsync() =>
        SelectedContact is { } contact ? DeleteMultipleAsync([contact]) : Task.CompletedTask;

    /// <summary>
    /// What the Delete key in the contact list and the Delete button both run (issue #827): one
    /// path, so they cannot disagree about what may be deleted. Synced contacts are read-only
    /// (issue #256) — a delete here could not reach the account and the contact would come back on
    /// the next sync — so they are never deleted. A selection of nothing but synced contacts is
    /// refused and left as it was; a mixed selection deletes the local contacts after a
    /// confirmation that says the synced ones will stay, and shows that again once it is done.
    /// A press while a delete is still running (the confirmation, or the store write) is ignored.
    /// </summary>
    public async Task DeleteSelectedContactsAsync()
    {
        if (_deleteInProgress || IsEditingContact) return;
        var selected = ContactsToDelete();
        if (selected.Count == 0) return;

        _deleteInProgress = true;
        try
        {
            await DeleteSelectedContactsCoreAsync(selected);
        }
        finally
        {
            _deleteInProgress = false;
            OnPropertyChanged(nameof(CanDeleteContact));
        }
    }

    private async Task DeleteSelectedContactsCoreAsync(IReadOnlyList<ContactModel> selected)
    {
        var local = selected.Where(c => c.IsLocal).ToList();
        var readOnly = selected.Count - local.Count;

        if (local.Count == 0)
        {
            // Nothing changes, so keyboard focus stays on the row it was on and the announcement
            // interrupts nothing.
            ContactError = StringsHelper.Count(readOnly,
                Strings.AddressBookVm_SyncedCannotDelete_One, Strings.AddressBookVm_SyncedCannotDelete_Other,
                string.IsNullOrWhiteSpace(selected[0].DisplayName) ? selected[0].EmailAddress : selected[0].DisplayName);
            Announce(ContactError, AnnouncementCategory.Result);
            return;
        }

        var prompt = StringsHelper.Count(local.Count,
            Strings.AddressBookVm_DeleteContacts_One, Strings.AddressBookVm_DeleteContacts_Other, local[0].Display);
        if (readOnly > 0)
            prompt = StringsHelper.Format(Strings.MainVm_TwoSentences, prompt, StringsHelper.Count(readOnly,
                Strings.AddressBookVm_DeleteKeepsSynced_One, Strings.AddressBookVm_DeleteKeepsSynced_Other));
        if (!await RequestConfirmAsync(Strings.AddressBookVm_ConfirmDeleteTitle, prompt)) return;

        var landed = await DeleteMultipleAsync(local);

        if (readOnly > 0)
        {
            // Always shown under the contact details. Spoken only when focus did not land on a row:
            // when it did, that row is being read, and an announcement would cut it off — the rule
            // the group delete and member removal follow (#265, #667). The confirmation already
            // said the synced contacts would be kept.
            ContactError = StringsHelper.Count(readOnly,
                Strings.AddressBookVm_SyncedNotDeleted_One, Strings.AddressBookVm_SyncedNotDeleted_Other);
            if (!landed)
                Announce(ContactError, AnnouncementCategory.Result);
        }
    }

    /// <summary>
    /// Deletes <paramref name="contacts"/> and leaves selection and keyboard focus on the contact
    /// that followed them in the visible list (the one before, when the last rows went; the list
    /// itself, when it is now empty) — issue #265. Returns whether keyboard focus landed on a row
    /// before the deleted ones were removed, so a caller knows whether anything is being read.
    /// </summary>
    public async Task<bool> DeleteMultipleAsync(IReadOnlyList<ContactModel> contacts)
    {
        if (contacts.Count == 0) return false;
        foreach (var contact in contacts)
            await _contactService.DeleteContactAsync(contact.Id);

        // Land on the survivor BEFORE the rows go, so the row holding keyboard focus is never one
        // being removed (see the "Focus after a delete" block above). A selected contact that is
        // not being deleted keeps the selection; otherwise its visible neighbour takes it.
        var leaving = new HashSet<ContactModel>(contacts, ReferenceEqualityComparer.Instance);
        var selectionLeaving = SelectedContact is null || leaving.Contains(SelectedContact);
        var landing = selectionLeaving
            ? FindLandingRow(FilteredContacts, leaving)
            : SelectedContact;
        var landed = false;
        if (landing is not null)
        {
            SelectedContact = landing;
            landed = ContactListFocusNowRequested?.Invoke() == true;
        }

        foreach (var contact in contacts)
        {
            _allContacts.Remove(contact);
            FilteredContacts.Remove(contact);
        }
        if (SelectedContact is { } s && leaving.Contains(s))
            SelectedContact = null;

        // Only when focus did not already land: a second, queued focus move would arrive after the
        // removal and read the row out a second time (the #667 reasoning).
        if (!landed)
            ContactListFocusRequested?.Invoke();

        // A deleted contact may have been a member of groups. The group
        // MemberContactIds are intentionally left intact on disk (see
        // ContactService.DeleteContactAsync rationale), but the visible
        // ResolvedMemberCount on the right pane needs to drop. Re-fetch.
        await ReloadGroupsAsync();
        return landed;
    }

    // ── Internals ────────────────────────────────────────────────────────────

    private async Task ReloadGroupsAsync() =>
        ReplaceGroups(await _contactService.LoadAllGroupsAsync());

    private void ReplaceGroups(IEnumerable<GroupModel> groups)
    {
        // Use SetProperty via the field directly (CommunityToolkit's MVVMTK0034
        // warning) so the OnSelectedGroupChanged rebuild is suppressed — we'll
        // call RebuildSelectedGroupMembers() explicitly at the end to avoid
        // building the member list twice when Groups are merely refreshed.
        var selectedId = SelectedGroup?.Id;
        Groups.Clear();
        foreach (var g in groups)
            Groups.Add(g);
        // Restore selection if the group still exists.
        GroupModel? match = null;
        if (selectedId is int id)
            match = Groups.FirstOrDefault(g => g.Id == id);
        if (!ReferenceEquals(SelectedGroup, match))
            SelectedGroup = match;
    }

    private void RebuildSelectedGroupMembers()
    {
        SelectedGroupMembers.Clear();
        if (SelectedGroup is not { } g) return;
        var byId = _allContacts.ToDictionary(c => c.Id);
        // Stable order: by display name for predictability (LastUsedTicks
        // ordering happens at insert time, not display time, so the list
        // doesn't shuffle as the user clicks).
        var members = g.MemberContactIds
            .Where(id => byId.ContainsKey(id))
            .Select(id => byId[id])
            .OrderBy(c => c.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
        foreach (var m in members) SelectedGroupMembers.Add(m);

        if (g.MissingContactCount > 0)
        {
            Announce(
                StringsHelper.Format(Strings.MainVm_TwoSentences,
                    StringsHelper.Count(g.ResolvedMemberCount,
                        Strings.AddressBookVm_GroupMemberCount_One, Strings.AddressBookVm_GroupMemberCount_Other, g.Name),
                    StringsHelper.Count(g.MissingContactCount,
                        Strings.AddressBookVm_MissingSkipped_One, Strings.AddressBookVm_MissingSkipped_Other)),
                AnnouncementCategory.Status);
        }
    }

    private void ApplyFilter(string query)
    {
        FilteredContacts.Clear();
        var q = query.Trim();
        var filter = SelectedAccountFilter;
        var matches = _allContacts.Where(filter.Matches);
        if (!string.IsNullOrEmpty(q))
            matches = matches.Where(c =>
                c.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                c.EmailAddress.Contains(q, StringComparison.OrdinalIgnoreCase));
        foreach (var c in matches)
            FilteredContacts.Add(c);

        // A contact filtered out of view must not stay selected — Edit and Delete
        // would otherwise act on a row the user can no longer see.
        if (SelectedContact is { } selected && !FilteredContacts.Contains(selected))
            SelectedContact = null;
    }

    private Task<bool> RequestConfirmAsync(string title, string body) =>
        ConfirmRequested?.Invoke(title, body) ?? Task.FromResult(false);

    /// <summary>
    /// Raised when a Properties dialog should be shown. The View subscribes and
    /// calls new PropertiesWindow(vm).ShowDialog().
    /// </summary>
    public event Action<PropertiesViewModel>? PropertiesRequested;

    [RelayCommand]
    private async Task ShowPropertiesAsync()
    {
        if (SelectedContact is { } contact)
        {
            var groupIds   = await _contactService.ListGroupsForContactAsync(contact.Id);
            var allGroups  = await _contactService.LoadAllGroupsAsync();
            var groupNames = allGroups
                .Where(g => groupIds.Contains(g.Id))
                .Select(g => g.Name)
                .ToList();
            var (title, sections) = ContactPropertiesBuilder.Build(contact, groupNames);
            PropertiesRequested?.Invoke(new PropertiesViewModel(title, sections));
        }
        else if (SelectedGroup is { } group)
        {
            var members   = SelectedGroupMembers.ToList();
            var (title, sections) = GroupPropertiesBuilder.Build(group, members);
            PropertiesRequested?.Invoke(new PropertiesViewModel(title, sections));
        }
    }
}

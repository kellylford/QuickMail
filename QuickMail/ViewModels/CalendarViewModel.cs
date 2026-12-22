using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;

namespace QuickMail.ViewModels;

/// <summary>
/// ViewModel for the calendar pane. Owns the event list, today filter, refresh,
/// and open-source-message command. Announcements are surfaced via
/// <see cref="AnnouncementRequested"/>; the View subscribes and calls
/// <c>AccessibilityHelper.Announce</c>.
/// </summary>
public partial class CalendarViewModel : ObservableObject
{
    private readonly ICalendarService _calendarService;
    private readonly bool _onlineMode;
    private readonly bool _showDeclinedEvents;
    private bool _showFieldLabels;

    // Server calendar push (save-target picker + edit/delete write-back). Both optional: null in
    // tests and when the app has no server-backed (Microsoft or Google) accounts — the editor then
    // offers only the local calendar. The provider is a deferred lookup because the account list
    // loads after this VM is constructed.
    private readonly IGraphCalendarSyncService? _graphSync;
    private readonly Func<IReadOnlyList<AccountModel>>? _graphAccountsProvider;

    /// <summary>
    /// Raised when a screen reader announcement is needed.
    /// The View subscribes and calls <c>AccessibilityHelper.Announce(text, category)</c>.
    /// </summary>
    public event Action<string, AnnouncementCategory>? AnnouncementRequested;

    /// <summary>
    /// Raised when the user activates an event (Enter) to open the source invite.
    /// The View subscribes, constructs a <see cref="MailMessageSummary"/> from the args,
    /// and routes through the existing <c>SelectMessageCommand</c> so
    /// <see cref="MessageOpenMode"/> is honored.
    /// </summary>
    public event Action<Guid, string, string>? OpenSourceMessageRequested;

    /// <summary>
    /// Raised when the user opens the appointment editor (New or Edit). The View opens a
    /// modeless <c>EventEditorWindow</c> for the supplied editor VM and restores focus on close.
    /// </summary>
    public event Action<EventEditorViewModel>? EditorRequested;

    /// <summary>
    /// Raised to confirm deleting a locally-created appointment. The View shows a confirmation
    /// and invokes the supplied callback only if the user confirms.
    /// </summary>
    public event Action<CalendarEvent, Action>? DeleteConfirmRequested;

    /// <summary>
    /// Raised to confirm deleting from a repeating series: the View offers "just this occurrence"
    /// (first callback), "the whole series" (second), or cancel.
    /// </summary>
    public event Action<CalendarEvent, Action, Action>? RecurringDeleteConfirmRequested;

    /// <summary>
    /// Raised after a create/edit/delete has persisted and the list rebuilt, so the View can
    /// place focus on the correct (new/neighbouring) row. Fires after the async save completes,
    /// which the editor window's synchronous Closed handler cannot wait for.
    /// </summary>
    public event Action? ListFocusRequested;

    /// <summary>
    /// Raised to save an event as a .ics file. The View shows a Save dialog for the suggested
    /// file name and writes the supplied file body.
    /// </summary>
    public event Action<string, string>? ExportRequested;

    /// <summary>
    /// Raised to import .ics files (issue #762). The View shows an Open dialog, reads the chosen
    /// files, and hands their text to <see cref="ImportFilesAsync"/>.
    /// </summary>
    public event Action? ImportRequested;

    [ObservableProperty]
    private BatchObservableCollection<CalendarEvent> _events = [];

    /// <summary>All events after filtering (today filter + declined filter), sorted by start time.</summary>
    public IReadOnlyList<CalendarEvent> VisibleEvents => _filteredEvents;
    private List<CalendarEvent> _filteredEvents = [];

    [ObservableProperty]
    private bool _isTodayFilter;

    /// <summary>Which slice of the calendar the list shows (Agenda / Day / Week).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PeriodLabel))]
    [NotifyPropertyChangedFor(nameof(IsAgendaView))]
    [NotifyPropertyChangedFor(nameof(IsDayView))]
    [NotifyPropertyChangedFor(nameof(IsWeekView))]
    [NotifyPropertyChangedFor(nameof(IsMonthView))]
    [NotifyPropertyChangedFor(nameof(IsListView))]
    private CalendarViewMode _viewMode = CalendarViewMode.Agenda;

    /// <summary>
    /// Which slice is in effect. IsMonthView also drives the Month grid's visibility and the focus
    /// routing that goes with it. The four are bound two-way to the calendar's view radio buttons:
    /// setting one true chooses that view (<see cref="ChooseView"/>), and false is ignored, since
    /// WPF clears the other buttons of the group as one is checked.
    /// </summary>
    public bool IsAgendaView { get => ViewMode == CalendarViewMode.Agenda; set { if (value) ChooseView(CalendarViewMode.Agenda); } }
    public bool IsDayView { get => ViewMode == CalendarViewMode.Day; set { if (value) ChooseView(CalendarViewMode.Day); } }
    public bool IsWeekView { get => ViewMode == CalendarViewMode.Week; set { if (value) ChooseView(CalendarViewMode.Week); } }
    public bool IsMonthView { get => ViewMode == CalendarViewMode.Month; set { if (value) ChooseView(CalendarViewMode.Month); } }

    /// <summary>True for the list-based views (Agenda/Day/Week); false when the Month grid shows.</summary>
    public bool IsListView => ViewMode != CalendarViewMode.Month;

    /// <summary>The date Day/Week views are centred on. Ignored in Agenda.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PeriodLabel))]
    private DateTime _referenceDate = DateTime.Today;

    /// <summary>Human-readable label for the current view + period, shown above the list.</summary>
    public string PeriodLabel => ViewMode switch
    {
        CalendarViewMode.Day   => StringsHelper.Format(Strings.CalendarVm_PeriodDay, RegionalDates.LongDate(ReferenceDate)),
        CalendarViewMode.Week  => StringsHelper.Format(Strings.CalendarVm_PeriodWeek,
                                      RegionalDates.MonthDay(WeekStart(ReferenceDate)),
                                      RegionalDates.MonthDay(WeekStart(ReferenceDate).AddDays(6))),
        CalendarViewMode.Month => RegionalDates.YearMonth(ReferenceDate),
        _                      => IsTodayFilter ? Strings.CalendarVm_PeriodAgendaToday : Strings.CalendarVm_PeriodAgendaAll,
    };

    /// <summary>Day cells for the Month grid (leading/trailing days pad to full weeks).</summary>
    public BatchObservableCollection<MonthCell> MonthCells { get; } = [];

    [ObservableProperty]
    private MonthCell? _selectedMonthCell;

    partial void OnSelectedMonthCellChanged(MonthCell? value)
        => OnPropertyChanged(nameof(SelectedEventDetail));

    private static DateTime WeekStart(DateTime date)
    {
        var first = System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
        var diff = (7 + (date.DayOfWeek - first)) % 7;
        return date.Date.AddDays(-diff);
    }

    [ObservableProperty]
    private CalendarEvent? _selectedEvent;

    /// <summary>
    /// Multi-line details for the Details pane: the selected event's fields, or in Month view
    /// the selected day's event list.
    /// </summary>
    public string SelectedEventDetail => ViewMode == CalendarViewMode.Month
        ? SelectedMonthCell?.DayDetail ?? string.Empty
        : SelectedEvent?.DetailText ?? string.Empty;

    /// <summary>True when the selected event is a locally-created appointment (editable/deletable).</summary>
    public bool CanEditSelected => SelectedEvent?.IsUserCreated == true;

    partial void OnSelectedEventChanged(CalendarEvent? value)
    {
        OnPropertyChanged(nameof(SelectedEventDetail));
        OnPropertyChanged(nameof(CanEditSelected));
    }

    /// <summary>True when the calendar pane is unavailable (--online mode).</summary>
    [ObservableProperty]
    private bool _isUnavailable;

    /// <summary>True while the calendar search box is shown. Bound to its visibility.</summary>
    [ObservableProperty]
    private bool _isSearchActive;

    /// <summary>
    /// Live filter text: matches summary, location, and notes (case-insensitive).
    /// Empty = no filtering. Reapplies the list on every change.
    /// </summary>
    [ObservableProperty]
    private string _searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyFilters();

    /// <summary>
    /// Which calendar source(s) the views show: null = all sources merged; otherwise the
    /// <see cref="MainViewModel.CalendarFilter"/> chosen from the selected tree node (an account, one
    /// of its calendars, or the local calendar). Set by MainViewModel before LoadAsync.
    /// </summary>
    private MainViewModel.CalendarFilter? _sourceFilter;
    public MainViewModel.CalendarFilter? SourceFilter
    {
        get => _sourceFilter;
        set
        {
            if (_sourceFilter == value) return;
            _sourceFilter = value;
            ApplyFilters();
        }
    }

    /// <summary>
    /// The calendar new appointments are created on by default (issue #497), chosen from the folder
    /// tree's calendar context menu. Null means no preference — the editor opens on the local
    /// calendar. Set by MainViewModel from <c>DefaultCalendarSource</c> in config.ini. This only
    /// preselects the editor's Calendar picker; the user is free to change it before saving.
    /// </summary>
    public MainViewModel.CalendarFilter? DefaultCalendar { get; set; }

    /// <summary>Clears and hides search, restoring the unfiltered view.</summary>
    public void ClearSearch()
    {
        SearchText = string.Empty;   // triggers ApplyFilters
        IsSearchActive = false;
    }

    // Resolves EVERY account's label for the "Calendar" column (the graph-accounts provider above is
    // push-capable accounts only, so it omits iCloud). Null in tests.
    private readonly Func<IReadOnlyList<AccountModel>>? _allAccountsProvider;

    // Discovered calendar sources (AccountId, CalendarId, CalendarName) — used to offer one save
    // target per iCloud calendar (Home / Family). Null in tests and until sync has discovered any.
    private readonly Func<IReadOnlyList<CalendarSourceInfo>>? _calendarSourcesProvider;

    public CalendarViewModel(ICalendarService calendarService, bool onlineMode, bool showDeclinedEvents,
                             bool showFieldLabels = false,
                             IGraphCalendarSyncService? graphSync = null,
                             Func<IReadOnlyList<AccountModel>>? graphAccountsProvider = null,
                             Func<IReadOnlyList<AccountModel>>? allAccountsProvider = null,
                             Func<IReadOnlyList<CalendarSourceInfo>>? calendarSourcesProvider = null,
                             ICalendarInvitationService? invitations = null)
    {
        _calendarService = calendarService;
        _onlineMode = onlineMode;
        _showDeclinedEvents = showDeclinedEvents;
        _showFieldLabels = showFieldLabels;
        _graphSync = graphSync;
        _graphAccountsProvider = graphAccountsProvider;
        _allAccountsProvider = allAccountsProvider;
        _calendarSourcesProvider = calendarSourcesProvider;
        _invitations = invitations;
    }

    private readonly ICalendarInvitationService? _invitations;

    /// <summary>What happened to a meeting's invitations after a save (issue #866). Never throws.
    /// The service bounds its own wait on the mail server, so the announcement is never held long.</summary>
    private Task<InvitationOutcome> InvitationsAfterSaveAsync(AccountModel account, CalendarEvent saved, bool isNew)
        => _invitations?.AfterSaveAsync(account, saved, isNew) ?? Task.FromResult(InvitationOutcome.None);

    /// <summary>
    /// The sentence the save or delete announcement ends with when a meeting's invitations went
    /// somewhere: who was invited, updated or told it is cancelled, or why they were not. Empty
    /// for an appointment nobody is invited to.
    /// </summary>
    internal static string DescribeInvitations(InvitationOutcome outcome)
    {
        if (outcome.IsNone) return string.Empty;
        if (outcome.Error is { } error)
        {
            // Name what was lost: a delete loses its cancellation, a first save its invitations.
            var notSent = outcome is { Invited: 0, Updated: 0 } ? Strings.CalendarVm_CancellationNotSent
                        : outcome is { Updated: 0, Cancelled: 0 } ? Strings.CalendarVm_InvitationsNotSent
                        : Strings.CalendarVm_UpdateNotSent;
            return " " + StringsHelper.Format(notSent, error);
        }
        // Each is a sentence of its own, so the sentences only need a space between them.
        var parts = new List<string>();
        if (outcome.Invited > 0)
            parts.Add(StringsHelper.Count(outcome.Invited, Strings.CalendarVm_InvitationSent_One, Strings.CalendarVm_InvitationSent_Other));
        if (outcome.Updated > 0)
            parts.Add(StringsHelper.Count(outcome.Updated, Strings.CalendarVm_UpdateSent_One, Strings.CalendarVm_UpdateSent_Other));
        if (outcome.Cancelled > 0)
            parts.Add(StringsHelper.Count(outcome.Cancelled, Strings.CalendarVm_CancellationSent_One, Strings.CalendarVm_CancellationSent_Other));
        return " " + string.Join(" ", parts);
    }

    /// <summary>
    /// Every provider now saves per-calendar, but iCloud is the one that CANNOT fall back to an
    /// account-level target: a CalDAV PUT needs a collection URL, where Microsoft and Google will
    /// file into the account's default calendar when no calendar is named. Detected by IMAP host,
    /// matching the sync service's eligibility.
    /// </summary>
    private static bool IsICloudAccount(AccountModel a)
        => ProviderCatalog.IsICloud(a);

    /// <summary>
    /// Builds the "Calendar" source label for a row: <c>Calendar_SourceLocal</c> ("Local") for
    /// locally-authored appointments, <c>Calendar_SourceAccountAndCalendar</c> ("Apple: Family") for
    /// a tagged server calendar, or the account label alone when the row has no specific calendar
    /// (e.g. a harvested invitation). An account with no label reads as <c>Calendar_SourceAccount</c>.
    /// Display text only: nothing compares or stores it.
    /// </summary>
    internal static string SourceLabelFor(CalendarEvent e, Dictionary<Guid, string> labels)
    {
        if (e.AccountId == CalendarEvent.LocalAccountId) return Resources.Strings.Calendar_SourceLocal;
        var acct = labels.TryGetValue(e.AccountId, out var label) && !string.IsNullOrWhiteSpace(label)
            ? label : Resources.Strings.Calendar_SourceAccount;
        return string.IsNullOrWhiteSpace(e.CalendarName)
            ? acct
            : Resources.StringsHelper.Format(Resources.Strings.Calendar_SourceAccountAndCalendar, acct, e.CalendarName.Trim());
    }

    /// <summary>
    /// When true, each event row's accessible name uses field labels ("Subject …, when …"); when
    /// false, concise data only. Mirrors the address book's ContactListShowFieldLabels. Updated live
    /// from <c>MainViewModel.ApplySettings</c> when the setting changes.
    /// </summary>
    public bool ShowFieldLabels
    {
        get => _showFieldLabels;
        set
        {
            if (_showFieldLabels == value) return;
            _showFieldLabels = value;
            ApplyFilters();
        }
    }

    /// <summary>Loads events from the service and applies filters. Call on pane open.</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        if (_onlineMode)
        {
            IsUnavailable = true;
            Announce(Strings.CalendarVm_UnavailableNeedsCache,
                     AnnouncementCategory.Hint);
            return;
        }

        IsUnavailable = false;
        await _calendarService.RefreshAsync(ct);
        ApplyFilters();
        SelectStartingEvent();
        AnnounceOpenHint();
    }

    /// <summary>
    /// Chooses the row the list opens on. Agenda-all holds past appointments as well as future
    /// ones, so opening on index 0 landed the user weeks in the past and left them arrowing down
    /// to reach today (issue #567): open on the first event that starts on or after today instead.
    /// When every dated event is already past, open on the last of them — the one nearest today —
    /// which is still closer to what the user wants than the top of the list. Day/Week/Month are
    /// already windowed on <see cref="ReferenceDate"/>, so they keep opening on their first row.
    /// </summary>
    private void SelectStartingEvent()
    {
        if (_filteredEvents.Count == 0) { SelectedEvent = null; return; }

        if (ViewMode != CalendarViewMode.Agenda || IsTodayFilter)
        {
            SelectedEvent = _filteredEvents[0];
            return;
        }

        var today = DateTime.Today;
        var index = _filteredEvents.FindIndex(e => e.StartTime.HasValue && e.StartTime.Value.Date >= today);
        if (index < 0) index = _filteredEvents.FindLastIndex(e => e.StartTime.HasValue);
        SelectedEvent = _filteredEvents[index < 0 ? 0 : index];
    }

    /// <summary>Re-harvests from the cache and reloads. Bound to F5.</summary>
    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (_onlineMode) return;
        Announce(Strings.CalendarVm_Refreshing, AnnouncementCategory.Status);
        await _calendarService.RefreshAsync();
        ApplyFilters();
        Announce(StringsHelper.Count(VisibleEvents.Count, Strings.CalendarVm_Updated_One, Strings.CalendarVm_Updated_Other),
                 AnnouncementCategory.Result);
    }

    /// <summary>
    /// Bound to T. In Agenda, toggles the Today filter. In Day/Week, jumps the reference date to
    /// today (the natural "go to today" action for those views).
    /// </summary>
    [RelayCommand]
    private void ToggleTodayFilter()
    {
        if (ViewMode == CalendarViewMode.Agenda)
        {
            IsTodayFilter = !IsTodayFilter;
            OnPropertyChanged(nameof(PeriodLabel));
            ApplyFilters();
            Announce(IsTodayFilter
                    ? StringsHelper.Count(VisibleEvents.Count, Strings.CalendarVm_TodayCount_One, Strings.CalendarVm_TodayCount_Other)
                    : StringsHelper.Count(VisibleEvents.Count, Strings.CalendarVm_AllEventsCount_One, Strings.CalendarVm_AllEventsCount_Other),
                AnnouncementCategory.Result);
        }
        else
        {
            ReferenceDate = DateTime.Today;
            ApplyFilters();
            AnnouncePeriod();
        }
    }

    /// <summary>Switches to Agenda view. Bound to A.</summary>
    [RelayCommand] private void ShowAgenda() => SwitchView(CalendarViewMode.Agenda);

    /// <summary>Switches to Day view. Bound to D.</summary>
    [RelayCommand] private void ShowDay() => SwitchView(CalendarViewMode.Day);

    /// <summary>Switches to Week view. Bound to W.</summary>
    [RelayCommand] private void ShowWeek() => SwitchView(CalendarViewMode.Week);

    /// <summary>Switches to Month view. Bound to M.</summary>
    [RelayCommand] private void ShowMonth() => SwitchView(CalendarViewMode.Month);

    /// <summary>Enter on a month cell: drill into that day's Day view.</summary>
    [RelayCommand]
    private void DrillIntoDay(MonthCell? cell)
    {
        cell ??= SelectedMonthCell;
        if (cell == null) return;
        ReferenceDate = cell.Date;
        SwitchView(CalendarViewMode.Day);
    }

    /// <summary>
    /// Chooses a view from the view radio buttons. Unlike the A, D, W and M keys
    /// (<see cref="SwitchView"/>), focus stays on the radio button and nothing is announced: arrowing
    /// through the group chooses each view in turn, the way a native radio group does, and the
    /// screen reader already reports the button that is now checked.
    /// </summary>
    private void ChooseView(CalendarViewMode mode)
    {
        if (ViewMode == mode) return;
        ViewMode = mode;
        ApplyFilters();
        SelectStartingEvent();
    }

    private void SwitchView(CalendarViewMode mode)
    {
        ViewMode = mode;
        ApplyFilters();
        SelectStartingEvent();
        AnnouncePeriod();
        // Move keyboard focus to the control the new view shows (the Month grid, or the event list).
        // Switching views swaps which control is visible; without this, focus is stranded on the
        // now-hidden control and arrow keys do nothing until the user tabs away and back. The View's
        // FocusCalendarList routes focus to the grid in Month view and the list otherwise.
        ListFocusRequested?.Invoke();
    }

    /// <summary>Moves to the previous day/week. Bound to Ctrl+Left. No-op in Agenda.</summary>
    [RelayCommand] private void PreviousPeriod() => Page(-1);

    /// <summary>Moves to the next day/week. Bound to Ctrl+Right. No-op in Agenda.</summary>
    [RelayCommand] private void NextPeriod() => Page(+1);

    private void Page(int direction)
    {
        switch (ViewMode)
        {
            case CalendarViewMode.Day:   ReferenceDate = ReferenceDate.AddDays(direction); break;
            case CalendarViewMode.Week:  ReferenceDate = ReferenceDate.AddDays(7 * direction); break;
            case CalendarViewMode.Month: ReferenceDate = ReferenceDate.AddMonths(direction); break;
            default: return; // Agenda doesn't page
        }
        ApplyFilters();
        SelectedEvent = Events.Count > 0 ? Events[0] : null;
        AnnouncePeriod();
    }

    private void AnnouncePeriod()
        => Announce(StringsHelper.Count(VisibleEvents.Count, Strings.CalendarVm_PeriodCount_One, Strings.CalendarVm_PeriodCount_Other, PeriodLabel),
                    AnnouncementCategory.Status);

    /// <summary>Raised to open the Go To Date picker, seeded with the current reference date.</summary>
    public event Action<DateTime>? GoToDateRequested;

    /// <summary>
    /// Bound to Ctrl+G (calendar.goToDate). Opens the Go To Date picker so the user can jump the
    /// calendar to any date. Seeds the picker with the current reference date (today in Agenda,
    /// which ignores it).
    /// </summary>
    [RelayCommand]
    private void RequestGoToDate()
    {
        if (_onlineMode)
        {
            Announce(Strings.CalendarVm_Unavailable, AnnouncementCategory.Result);
            return;
        }
        var seed = ViewMode == CalendarViewMode.Agenda ? DateTime.Today : ReferenceDate;
        GoToDateRequested?.Invoke(seed);
    }

    /// <summary>
    /// Jumps the calendar to <paramref name="date"/>. Day/Week/Month keep their view mode and
    /// recentre on the date; Agenda (which ignores ReferenceDate) switches to Day view so the
    /// chosen date is actually shown. Called by the View when the Go To Date picker confirms.
    /// </summary>
    public void GoToDate(DateTime date)
    {
        ReferenceDate = date.Date;
        if (ViewMode == CalendarViewMode.Agenda)
        {
            SwitchView(CalendarViewMode.Day); // applies filters, reselects, announces the day
            return;
        }
        ApplyFilters();
        SelectedEvent = Events.Count > 0 ? Events[0] : null;
        AnnouncePeriod();
    }

    /// <summary>Opens the appointment editor to create a new local event. Bound to N / Ctrl+Shift+N.</summary>
    [RelayCommand]
    private void NewEvent()
    {
        if (_onlineMode) { Announce(Strings.CalendarVm_Unavailable, AnnouncementCategory.Result); return; }

        // Save targets: the local calendar (always, default; added by the editor), then every
        // calendar the user can write to, on every server-backed account — "Apple: Family",
        // "Work: Team" — so an appointment can be filed where it belongs rather than always
        // landing on the account's default calendar.
        //
        // Read-only calendars are left out. A holidays feed or a colleague's shared calendar is
        // worth reading, and keeps its node in the folder tree, but offering it here could only
        // produce a save that fails and falls back to the local calendar.
        var sources = _calendarSourcesProvider?.Invoke() ?? [];
        var accountTargets = new List<CalendarSaveTarget>();
        foreach (var a in _graphAccountsProvider?.Invoke() ?? [])
        {
            var calendars = sources.Where(s => s.AccountId == a.Id).ToList();

            // "Wherever this account normally files things" comes first, and stays on offer even
            // once the individual calendars are known. Three things need it:
            //
            //  - A default calendar set on the ACCOUNT node (#497) means exactly this, and it is
            //    the only default a Microsoft account could have had while its calendars went
            //    undiscovered. It has to keep resolving to something the user would recognise —
            //    matching it against the first per-calendar target instead would silently open the
            //    editor on whichever calendar happened to sort first.
            //  - An account whose calendars are all read-only would otherwise contribute nothing,
            //    and the picker would vanish with no explanation.
            //  - An account that has never synced has no calendars to list at all.
            //
            // Only Microsoft and Google: they file into the account's default when the write names
            // no calendar. A CalDAV PUT needs a collection URL, so iCloud cannot, and offers
            // nothing until its collections are discovered — exactly as before.
            if (!IsICloudAccount(a))
                accountTargets.Add(new CalendarSaveTarget(Resources.StringsHelper.Format(Resources.Strings.EventEditor_DefaultCalendarTarget, a.AccountLabel), a.Id));

            foreach (var cal in calendars.Where(c => c.CanWrite))
                accountTargets.Add(new CalendarSaveTarget(
                    cal.LabelUnder(a.AccountLabel), a.Id, cal.CalendarId, cal.CalendarName));
        }
        var editor = new EventEditorViewModel(DateTime.Now, accountTargets);
        // Preselect the user's default calendar (#497). Left alone the picker opens on Local, which
        // is what an unset default should keep doing — so only a set default touches it.
        if (DefaultCalendar is { Account: { } defaultAccount })
            editor.SelectTarget(defaultAccount, DefaultCalendar.CalendarId);
        editor.Saved += evt => _ = SaveNewEventAsync(evt);
        EditorRequested?.Invoke(editor);
    }

    /// <summary>
    /// Persists a NEW appointment to its chosen calendar: local save, or a server create push
    /// (Microsoft or Google) for an account target. A failed push falls back to a local save so
    /// the user's data is never lost, announced as such.
    /// </summary>
    internal async Task SaveNewEventAsync(CalendarEvent evt)
    {
        var account = evt.AccountId == CalendarEvent.LocalAccountId
            ? null
            : _graphAccountsProvider?.Invoke().FirstOrDefault(a => a.Id == evt.AccountId);

        if (account is null || _graphSync is null)
        {
            // Local target — or an account target we can no longer resolve (account removed
            // between opening the editor and saving): keep the data rather than fail. Drop any
            // server calendar tag so the row reads as a clean local appointment.
            evt.AccountId = CalendarEvent.LocalAccountId;
            evt.CalendarId = string.Empty;
            evt.CalendarName = string.Empty;
            await SaveEditedEventAsync(evt, isNew: true);
            return;
        }

        try
        {
            var created = await _graphSync.CreateEventAsync(account, evt);
            // The editor's copy, not the server's: it is the one that knows who the user invited
            // (an iCloud create returns this same object; Microsoft and Google return their own).
            var invitations = await InvitationsAfterSaveAsync(account, evt, isNew: true);
            await _calendarService.RefreshAsync(); // reload the in-memory list from the store
            ApplyFilters();
            SelectedEvent = Events.FirstOrDefault(e => e.Uid == created.Uid && e.AccountId == created.AccountId);
            var when = created.StartTime is { } createdStart
                ? RegionalDates.DateAtTimeShown(RegionalDates.ShortWeekdayMonthDay(createdStart), RegionalDates.ShortTime(createdStart))
                : Strings.CalendarVm_NoDate;
            Announce(StringsHelper.Format(Strings.CalendarVm_CreatedOn, account.AccountLabel, created.Summary, when)
                     + DescribeInvitations(invitations),
                     AnnouncementCategory.Result);
            ListFocusRequested?.Invoke();
        }
        catch (Exception ex)
        {
            LogService.Log($"Graph calendar create failed for {account.AccountLabel}", ex);
            evt.AccountId = CalendarEvent.LocalAccountId;
            evt.CalendarId = string.Empty;
            evt.CalendarName = string.Empty;
            // Local Calendar cannot invite anyone (there is no server to send from), so the copy kept
            // here is a plain appointment — and the announcement has to say nobody was invited.
            var hadAttendees = evt.HasAttendees;
            evt.Attendees = [];
            evt.Organizer = string.Empty;
            evt.OrganizerName = string.Empty;
            await _calendarService.UpsertEventAsync(evt);
            ApplyFilters();
            SelectedEvent = Events.FirstOrDefault(e => e.Uid == evt.Uid && e.AccountId == evt.AccountId);
            Announce(StringsHelper.Format(hadAttendees ? Strings.CalendarVm_SavedLocallyNobodyInvited : Strings.CalendarVm_SavedLocally,
                                          account.AccountLabel),
                     AnnouncementCategory.Result);
            ListFocusRequested?.Invoke();
        }
    }

    /// <summary>Opens the appointment editor to edit the selected local event. Bound to E / Enter on a local event.</summary>
    [RelayCommand]
    private void EditEvent(CalendarEvent? evt)
    {
        evt ??= SelectedEvent;
        if (evt == null) return;
        if (!evt.IsUserCreated)
        {
            // Server-synced single events on a Microsoft or Google account are editable
            // (write-back); everything else server-side (CalDAV rows, recurring server
            // occurrences, harvested invites) stays read-only.
            var pushAccount = ServerAccountFor(evt);
            if (pushAccount != null)
            {
                // A calendar the provider says is read-only (shared read-only, or subscribed) could
                // only fail — say so now rather than after the user has made an edit (#326).
                if (ReadOnlyCalendarReason(evt, delete: false) is { } readOnly)
                {
                    Announce(readOnly, AnnouncementCategory.Result);
                    return;
                }
                if (evt.IsRecurring)
                {
                    Announce(Strings.CalendarVm_RepeatingCantBeEdited,
                             AnnouncementCategory.Result);
                    return;
                }
                // Only the organizer changes who is invited (#866); on someone else's meeting the
                // Invite field shows the list read-only.
                var serverEditor = new EventEditorViewModel(evt,
                    userOrganizes: evt.IsOrganizedBy(pushAccount.Username, pushAccount.AuthUsername));
                serverEditor.Saved += updated => _ = ServerUpdateAsync(pushAccount, evt, updated);
                EditorRequested?.Invoke(serverEditor);
                return;
            }
            Announce(evt.IsGraph
                    ? Strings.CalendarVm_SyncedCantBeEdited
                    : Strings.CalendarVm_OnlyYoursCanBeEdited,
                AnnouncementCategory.Result);
            return;
        }

        // A recurring occurrence opens on its own date/time with the This event / All events
        // scope choice; anything else opens the stored master directly.
        var source = evt.OccurrenceStart.HasValue
            ? evt
            : _calendarService.Events.FirstOrDefault(x => x.Uid == evt.Uid && x.AccountId == evt.AccountId) ?? evt;
        // A Local appointment cannot send invitations, so a guest list it carries (an imported
        // meeting) is shown read-only rather than offered for editing that could only be refused.
        var editor = new EventEditorViewModel(source, userOrganizes: !source.HasAttendees);
        editor.Saved += updated => _ = editor.IsDetachSave && editor.OccurrenceStart.HasValue
            ? DetachOccurrenceAsync(source, editor.OccurrenceStart.Value, updated)
            : source.OccurrenceStart.HasValue
                ? SaveWholeSeriesAsync(source, updated)
                : SaveEditedEventAsync(updated, isNew: false);
        EditorRequested?.Invoke(editor);
    }

    /// <summary>Exports the selected event as a .ics file (any event, local or invite-sourced).</summary>
    [RelayCommand]
    private void ExportEvent(CalendarEvent? evt)
    {
        evt ??= SelectedEvent;
        if (evt == null) return;

        // For a recurring occurrence, export the series master so the RRULE and true start go out.
        var master = _calendarService.Events.FirstOrDefault(x => x.Uid == evt.Uid && x.AccountId == evt.AccountId) ?? evt;
        var ics = IcsModel.ExportEvent(master);

        var baseName = string.IsNullOrWhiteSpace(master.Summary) ? Strings.CalendarVm_ExportFileName : master.Summary;
        foreach (var c in System.IO.Path.GetInvalidFileNameChars())
            baseName = baseName.Replace(c, '_');
        ExportRequested?.Invoke(baseName + ".ics", ics);
    }

    /// <summary>Starts an import of .ics files into the Local Calendar (issue #762).</summary>
    [RelayCommand]
    private void ImportIcs()
    {
        if (_onlineMode) { Announce(Strings.CalendarVm_Unavailable, AnnouncementCategory.Result); return; }
        ImportRequested?.Invoke();
    }

    /// <summary>
    /// Imports the text of one or more .ics files into the Local Calendar: stores every event in
    /// one batch, rebuilds the list once, selects the first imported appointment, announces the
    /// counts, and asks for list focus. Returns an error message naming each file that held no
    /// usable event (for the View to show), or null when every file contributed something.
    /// </summary>
    /// <param name="beforeStore">Run once something importable was found, before it is stored —
    /// the View uses it to bring the calendar into view when the import started elsewhere (the
    /// File menu), so a file with nothing in it does not move the user.</param>
    internal async Task<string?> ImportFilesAsync(IReadOnlyList<(string FileName, string Text)> files,
                                                  Func<Task>? beforeStore = null)
    {
        if (_onlineMode || files.Count == 0) return null;

        var existingLocalUids = _calendarService.Events
            .Where(e => e.AccountId == CalendarEvent.LocalAccountId)
            .Select(e => e.Uid)
            .ToHashSet(StringComparer.Ordinal);

        var pending = new Dictionary<string, CalendarEvent>(StringComparer.Ordinal);
        var emptyFiles = new List<string>();
        var skipped = 0;
        foreach (var (fileName, text) in files)
        {
            // Earlier files in the same import count as "already there", so a series in one file
            // and its moved occurrence in another still meet.
            var plan = CalendarIcsImporter.Plan(text, _calendarService.Events
                .Where(e => !pending.ContainsKey(e.Uid) || e.AccountId != CalendarEvent.LocalAccountId)
                .Concat(pending.Values));
            skipped += plan.Skipped;
            if (plan.IsEmpty) { emptyFiles.Add(fileName); continue; }
            foreach (var evt in plan.Events)
                pending[evt.Uid] = evt;
        }

        string? error = emptyFiles.Count switch
        {
            0 => null,
            1 => StringsHelper.Format(Strings.CalendarVm_NoEventsInFile, emptyFiles[0]),
            // The heading and each file on a line of its own; a line break can't go in a resource.
            _ => Strings.CalendarVm_NoEventsInFiles + "\n" + string.Join("\n", emptyFiles),
        };
        if (pending.Count == 0) return error;

        if (beforeStore != null) await beforeStore();
        try
        {
            await _calendarService.UpsertEventsAsync(pending.Values.ToList());
        }
        catch (Exception ex)
        {
            LogService.Log("Calendar .ics import", ex);
            return Strings.CalendarVm_ImportNotSaved;
        }

        ApplyFilters();
        SelectedEvent = Events.FirstOrDefault(e => e.AccountId == CalendarEvent.LocalAccountId
                                                   && pending.ContainsKey(e.Uid))
                        ?? SelectedEvent;

        var updated = pending.Keys.Count(existingLocalUids.Contains);
        var added = pending.Count - updated;
        Announce(ImportSummary(added, updated, skipped), AnnouncementCategory.Result);
        ListFocusRequested?.Invoke();
        return error;
    }

    /// <summary>The Result announcement for an import: "Imported 12 appointments to Local Calendar. 1 skipped."</summary>
    internal static string ImportSummary(int added, int updated, int skipped)
    {
        var text = (added, updated) switch
        {
            (> 0, 0) => StringsHelper.Count(added, Strings.CalendarVm_Imported_One, Strings.CalendarVm_Imported_Other),
            (0, > 0) => StringsHelper.Count(updated, Strings.CalendarVm_ImportUpdated_One, Strings.CalendarVm_ImportUpdated_Other),
            _        => StringsHelper.Count(added, Strings.CalendarVm_ImportedAndUpdated_One, Strings.CalendarVm_ImportedAndUpdated_Other,
                            StringsHelper.Count(updated, Strings.CalendarVm_ImportUpdatedTally_One, Strings.CalendarVm_ImportUpdatedTally_Other)),
        };
        return skipped > 0
            ? StringsHelper.Count(skipped, Strings.CalendarVm_ImportSkipped_One, Strings.CalendarVm_ImportSkipped_Other, text)
            : text;
    }

    /// <summary>Deletes the selected local event (with confirmation). Bound to Delete.</summary>
    [RelayCommand]
    private void DeleteEvent(CalendarEvent? evt)
    {
        evt ??= SelectedEvent;
        if (evt == null) return;
        if (!evt.IsUserCreated)
        {
            var pushAccount = ServerAccountFor(evt);
            if (pushAccount != null && ReadOnlyCalendarReason(evt, delete: true) is { } readOnly)
            {
                Announce(readOnly, AnnouncementCategory.Result);
                return;
            }
            if (pushAccount != null && !evt.IsRecurring)
            {
                var serverTarget = evt;
                DeleteConfirmRequested?.Invoke(serverTarget, () => _ = ServerDeleteAsync(pushAccount, serverTarget));
                return;
            }
            Announce(evt.IsGraph
                    ? Strings.CalendarVm_SyncedCantBeDeleted
                    : Strings.CalendarVm_OnlyYoursCanBeDeleted,
                AnnouncementCategory.Result);
            return;
        }

        var target = evt;
        if (target.IsRecurring && target.OccurrenceStart.HasValue)
        {
            RecurringDeleteConfirmRequested?.Invoke(target,
                () => _ = DeleteOccurrenceAsync(target),
                () => _ = ConfirmDeleteAsync(target));
        }
        else
        {
            DeleteConfirmRequested?.Invoke(target, () => _ = ConfirmDeleteAsync(target));
        }
    }

    /// <summary>
    /// The question the delete confirmation asks. For a meeting the user organized it also says
    /// who will be told (issue #866): deleting it is what sends the cancellations, so the user
    /// should know that before answering, not learn it from the announcement afterwards.
    /// </summary>
    public string DeletePrompt(CalendarEvent evt)
    {
        var question = evt.IsRecurring
            ? StringsHelper.Format(Strings.CalendarVm_DeleteRepeatingQuestion, evt.Summary)
            : StringsHelper.Format(Strings.CalendarVm_DeleteQuestion, evt.Summary);
        var account = ServerAccountFor(evt);
        if (account is null || !evt.HasAttendees || !evt.IsOrganizedBy(account.Username, account.AuthUsername))
            return question;
        var people = EventAttendees.People(evt.Attendees);
        if (people.Count == 0) return question;
        // The two sentences are kept apart by a blank line, which a resource can't hold.
        var told = StringsHelper.Count(people.Count, Strings.CalendarVm_CancellationWillGo_One,
                                       Strings.CalendarVm_CancellationWillGo_Other, people[0].DisplayName);
        return $"{question}\n\n{told}";
    }

    /// <summary>
    /// The server-backed account (Microsoft or Google) a synced row can write back to, or null
    /// when the row is not writable from here (local rows, CalDAV rows, no sync service wired).
    /// </summary>
    private AccountModel? ServerAccountFor(CalendarEvent evt)
        => evt.IsGraph && _graphSync != null
            ? _graphAccountsProvider?.Invoke().FirstOrDefault(a => a.Id == evt.AccountId)
            : null;

    /// <summary>Why the provider will not let this event be changed at all, or null (#326).</summary>
    private string? ReadOnlyCalendarReason(CalendarEvent evt, bool delete)
        => CalendarChangeRefusal.ReadOnlyCalendarReason(evt, _calendarSourcesProvider?.Invoke() ?? [], delete);

    /// <summary>
    /// The provider's name as the user knows it, for a refusal message. Brand names, the same in every
    /// language, so they stay out of Strings.resx.
    /// </summary>
    private static string ProviderName(AccountModel account)
        => account.AuthType == AuthType.OAuth2Google ? "Google"
         : IsICloudAccount(account) ? "iCloud"
         : "Microsoft";

    /// <summary>Pushes an edit of a server-synced event to its calendar; local state only changes on success.</summary>
    private async Task ServerUpdateAsync(AccountModel account, CalendarEvent original, CalendarEvent edited)
    {
        try
        {
            // Keep the server identity: same Uid and account, is_graph flag preserved by the
            // sync service when it stores the server's returned copy. Carry the original's calendar
            // tag too — an iCloud update PUTs back to the collection the event lives on (Microsoft
            // and Google ignore it).
            edited.Uid = original.Uid;
            edited.AccountId = account.Id;
            edited.CalendarId = original.CalendarId;
            edited.CalendarName = original.CalendarName;
            // Where the server keeps it. Without this an iCloud event made on an iPhone (stored
            // under a random name, not its UID) was PUT to {uid}.ics — a second copy, or a refusal.
            if (string.IsNullOrEmpty(edited.ResourceUrl))
                edited.ResourceUrl = original.ResourceUrl;
            var updated = await _graphSync!.UpdateEventAsync(account, edited);
            var invitations = await InvitationsAfterSaveAsync(account, edited, isNew: false);
            await _calendarService.RefreshAsync();
            ApplyFilters();
            SelectedEvent = Events.FirstOrDefault(e => e.Uid == updated.Uid && e.AccountId == account.Id);
            Announce(StringsHelper.Format(Strings.CalendarVm_UpdatedOnline, updated.Summary)
                     + DescribeInvitations(invitations),
                     AnnouncementCategory.Result);
        }
        catch (Exception ex)
        {
            LogService.Log("Calendar server update", ex);
            Announce(CalendarChangeRefusal.DescribeFailure(ex, original, ProviderName(account)),
                     AnnouncementCategory.Result);
        }
        ListFocusRequested?.Invoke();
    }

    /// <summary>Deletes a server-synced event on its calendar; local state only changes on success.</summary>
    private async Task ServerDeleteAsync(AccountModel account, CalendarEvent evt)
    {
        try
        {
            var index = _filteredEvents.FindIndex(e => e.Uid == evt.Uid && e.StartTimeTicks == evt.StartTimeTicks);
            await _graphSync!.DeleteEventAsync(account, evt);
            var invitations = _invitations is null
                ? InvitationOutcome.None
                : await _invitations.AfterDeleteAsync(account, evt);
            await _calendarService.RefreshAsync();
            ApplyFilters();
            SelectedEvent = VisibleEvents.Count > 0
                ? Events[Math.Min(Math.Max(index, 0), VisibleEvents.Count - 1)]
                : null;
            Announce(StringsHelper.Format(Strings.CalendarVm_DeletedOnline, evt.Summary)
                     + DescribeInvitations(invitations),
                     AnnouncementCategory.Result);
        }
        catch (Exception ex)
        {
            LogService.Log("Calendar server delete", ex);
            Announce(CalendarChangeRefusal.DescribeFailure(ex, evt, ProviderName(account)),
                     AnnouncementCategory.Result);
        }
        ListFocusRequested?.Invoke();
    }

    /// <summary>
    /// "All events" save on a recurring occurrence: applies the edited fields to the series
    /// master while preserving what the editor doesn't show — the excluded occurrences and the
    /// series' original start DATE (the edited time-of-day and duration are applied to it).
    /// Without this, saving a series edit resurrected deleted occurrences and re-anchored the
    /// series on the edited occurrence's date.
    /// </summary>
    private async Task SaveWholeSeriesAsync(CalendarEvent occurrence, CalendarEvent updated)
    {
        var master = _calendarService.Events.FirstOrDefault(
            x => x.Uid == occurrence.Uid && x.AccountId == occurrence.AccountId);
        if (master != null)
        {
            updated.ExDates = master.ExDates;
            if (master.StartTime.HasValue && updated.StartTime.HasValue && updated.EndTime.HasValue)
            {
                var duration = updated.EndTime.Value - updated.StartTime.Value;
                var newStart = master.StartTime.Value.Date + updated.StartTime.Value.TimeOfDay;
                updated.StartTimeTicks = newStart.ToUniversalTime().Ticks;
                updated.EndTimeTicks   = (newStart + duration).ToUniversalTime().Ticks;
            }
        }
        await SaveEditedEventAsync(updated, isNew: false);
    }

    /// <summary>
    /// "This event only" save on a recurring occurrence: excludes the occurrence from the series
    /// (EXDATE on the master) and inserts the edited copy as an independent appointment.
    /// </summary>
    private async Task DetachOccurrenceAsync(CalendarEvent occurrence, DateTime occurrenceStart, CalendarEvent standalone)
    {
        var master = _calendarService.Events.FirstOrDefault(
            x => x.Uid == occurrence.Uid && x.AccountId == occurrence.AccountId);
        if (master == null) return;

        master.AddExDate(occurrenceStart);
        await _calendarService.UpsertEventAsync(master);
        await _calendarService.UpsertEventAsync(standalone);
        ApplyFilters();
        SelectedEvent = Events.FirstOrDefault(e => e.Uid == standalone.Uid);
        Announce(StringsHelper.Format(Strings.CalendarVm_OccurrenceUpdated, standalone.Summary, standalone.WhenText),
                 AnnouncementCategory.Result);
        ListFocusRequested?.Invoke();
    }

    /// <summary>Deletes a single occurrence of a repeating series (EXDATE on the master).</summary>
    private async Task DeleteOccurrenceAsync(CalendarEvent occurrence)
    {
        var master = _calendarService.Events.FirstOrDefault(
            x => x.Uid == occurrence.Uid && x.AccountId == occurrence.AccountId);
        if (master == null || !occurrence.OccurrenceStart.HasValue) return;

        var index = _filteredEvents.FindIndex(e => ReferenceEquals(e, occurrence));
        master.AddExDate(occurrence.OccurrenceStart.Value);
        await _calendarService.UpsertEventAsync(master);
        ApplyFilters();
        if (VisibleEvents.Count > 0)
        {
            var next = Math.Min(Math.Max(index, 0), VisibleEvents.Count - 1);
            SelectedEvent = Events[next];
        }
        else
        {
            SelectedEvent = null;
        }
        Announce(StringsHelper.Format(Strings.CalendarVm_OccurrenceDeleted, occurrence.Summary),
                 AnnouncementCategory.Result);
        ListFocusRequested?.Invoke();
    }

    /// <summary>Persists a created/edited event, reloads, reselects it, and announces the result.</summary>
    private async Task SaveEditedEventAsync(CalendarEvent evt, bool isNew)
    {
        await _calendarService.UpsertEventAsync(evt);
        ApplyFilters();
        SelectedEvent = Events.FirstOrDefault(e => e.Uid == evt.Uid && e.AccountId == evt.AccountId);
        var when = evt.WhenText;
        Announce(StringsHelper.Format(isNew ? Strings.CalendarVm_AppointmentCreated : Strings.CalendarVm_AppointmentUpdated, evt.Summary, when),
                 AnnouncementCategory.Result);
        ListFocusRequested?.Invoke();
    }

    private async Task ConfirmDeleteAsync(CalendarEvent evt)
    {
        var index = _filteredEvents.FindIndex(e => e.Uid == evt.Uid && e.AccountId == evt.AccountId);
        await _calendarService.DeleteEventAsync(evt.Uid, evt.AccountId);
        ApplyFilters();
        // Move selection to the neighbouring event so focus is never stranded.
        if (VisibleEvents.Count > 0)
        {
            var next = Math.Min(index, VisibleEvents.Count - 1);
            SelectedEvent = next >= 0 ? Events[next] : null;
        }
        else
        {
            SelectedEvent = null;
        }
        Announce(StringsHelper.Format(Strings.CalendarVm_AppointmentDeleted, evt.Summary), AnnouncementCategory.Result);
        ListFocusRequested?.Invoke();
    }

    /// <summary>Opens the source invite message. Bound to Enter.</summary>
    [RelayCommand]
    private void OpenSourceMessage(CalendarEvent? evt)
    {
        if (evt == null) return;
        if (evt.IsGraph)
        {
            // Server-synced rows (Microsoft or Google) never had a source invite email; the
            // stale-cache message would be wrong and confusing for them.
            Announce(Strings.CalendarVm_SyncsFromOnline, AnnouncementCategory.Result);
            return;
        }
        if (string.IsNullOrEmpty(evt.SourceMessageId))
        {
            Announce(Strings.CalendarVm_InvitationNotCached,
                     AnnouncementCategory.Result);
            return;
        }
        Announce(StringsHelper.Format(Strings.CalendarVm_OpeningMessage, evt.Summary), AnnouncementCategory.Status);
        OpenSourceMessageRequested?.Invoke(evt.AccountId, evt.SourceFolder, evt.SourceMessageId);
    }

    /// <summary>Updates the response status for an event (called after accept/decline/tentative).</summary>
    public async Task UpdateResponseStatusAsync(string uid, Guid accountId, CalendarResponseStatus status)
    {
        await _calendarService.SetResponseStatusAsync(uid, accountId, status);
        ApplyFilters();
    }

    /// <summary>
    /// Rebuilds the visible list after something outside the calendar changed the events under it —
    /// a status update, or a server pull landing while the user is reading the list — and puts the
    /// selection back on the appointment it was on.
    ///
    /// <para>
    /// Restoring the selection is the whole reason this is not a bare <c>ApplyFilters</c>. A pull
    /// reloads every row from the store as a fresh object, so the one the list was sitting on stops
    /// existing and the selection has nothing to bind to: the list drops to the top and takes
    /// keyboard focus with it, in the middle of someone reading. Matching on identity rather than
    /// reference puts them back where they were. A selection that genuinely went away — the
    /// appointment was deleted on the server — is left as it was, which is what happened before.
    /// </para>
    /// </summary>
    public void ApplyFiltersFromExternalUpdate()
    {
        var previousEvent = SelectedEvent;
        var previousDay = SelectedMonthCell?.Date;

        ApplyFilters();

        if (previousEvent != null)
        {
            var again = _filteredEvents.FirstOrDefault(
                e => e.Uid == previousEvent.Uid
                     && e.AccountId == previousEvent.AccountId
                     && e.StartTimeTicks == previousEvent.StartTimeTicks);
            if (again != null) SelectedEvent = again;
        }

        // The Month grid needs its own restore, and needs it more: RebuildMonthCells reassigns
        // SelectedMonthCell to the reference date's cell every time it runs, so a pull landing
        // would move the user from the day they had arrowed to back onto today. Restoring the
        // event alone does not cover it — in Month view SelectedEventDetail reads the CELL's
        // DayDetail, so the day is what the user is actually on.
        if (previousDay is { } day)
        {
            var cellAgain = MonthCells.FirstOrDefault(c => c.Date == day);
            if (cellAgain != null) SelectedMonthCell = cellAgain;
        }
    }

    /// <summary>
    /// Rebuilds the visible list for the current view: applies declined/cancelled filters, windows
    /// one-off events to the view's date range, and expands recurring masters into per-date
    /// occurrences within that window.
    /// </summary>
    private void ApplyFilters()
    {
        var baseEvents = _calendarService.Events
            .Where(e => (_sourceFilter?.Account is not Guid a || e.AccountId == a)
                        && (_sourceFilter?.CalendarId is not string c || e.CalendarId == c))
            .Where(e => _showDeclinedEvents || e.ResponseStatus != CalendarResponseStatus.Declined)
            .Where(e => e.ResponseStatus != CalendarResponseStatus.Cancelled)
            .ToList();

        // The date window for the current view. Null = Agenda "all" (one-offs are not date-bounded).
        var monthGridStart = WeekStart(new DateTime(ReferenceDate.Year, ReferenceDate.Month, 1));
        (DateTime Start, DateTime End)? window = ViewMode switch
        {
            CalendarViewMode.Day   => (ReferenceDate.Date, ReferenceDate.Date.AddDays(1)),
            CalendarViewMode.Week  => (WeekStart(ReferenceDate), WeekStart(ReferenceDate).AddDays(7)),
            CalendarViewMode.Month => (monthGridStart, monthGridStart.AddDays(42)),
            _ => IsTodayFilter
                    ? (DateTime.Today, DateTime.Today.AddDays(1))
                    : ((DateTime Start, DateTime End)?)null,
        };

        // Recurring series are unbounded, so they always expand within a bounded window: the view's
        // window, or (Agenda-all) a look-ahead from a week ago through 12 months out.
        var recStart = window?.Start ?? DateTime.Today.AddDays(-7);
        var recEnd   = window?.End   ?? DateTime.Today.AddMonths(12);

        var result = new List<CalendarEvent>();
        foreach (var e in baseEvents)
        {
            var rule = e.IsRecurring ? RecurrenceRule.Parse(e.RecurrenceRule) : null;
            if (rule != null && e.StartTime.HasValue)
            {
                var excluded = new HashSet<DateTime>(e.GetExDates());
                foreach (var occStart in RecurrenceExpander.Expand(e.StartTime.Value, rule, recStart, recEnd))
                    if (!excluded.Contains(occStart))
                        result.Add(CloneOccurrence(e, occStart));
            }
            else if (window is { } w)
            {
                // Overlap, not start-in-window: a multi-day or in-progress event must appear on
                // every day it spans, not just its first.
                if (e.StartTime.HasValue
                    && e.StartTime.Value < w.End
                    && (e.EndTime ?? e.StartTime.Value) >= w.Start)
                    result.Add(e);
            }
            else
            {
                result.Add(e); // Agenda, no today filter: every one-off event
            }
        }

        // Search filter — matches summary, location, or notes, case-insensitive.
        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            var q = SearchText.Trim();
            result = result.Where(e =>
                    e.Summary.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || e.Location.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || e.Description.Contains(q, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        _filteredEvents = result.OrderBy(e => e.StartTimeTicks ?? long.MaxValue).ToList();

        // Stamp each row's accessible name (per the field-labels setting, mirroring the address book)
        // plus the "Calendar" source column, which also gets spoken so screen-reader users hear which
        // calendar a row belongs to (#1). Build the account-label map once.
        var accountLabels = (_allAccountsProvider?.Invoke() ?? [])
            .GroupBy(a => a.Id).ToDictionary(g => g.Key, g => g.First().AccountLabel);
        foreach (var evt in _filteredEvents)
        {
            var source = SourceLabelFor(evt, accountLabels);
            evt.CalendarSourceLabel = source;
            // Field labels on: "…, calendar Apple: Family". Field labels off (concise): append the
            // source as a bare value with no "calendar" label word — the whole row is label-free.
            var baseName = _showFieldLabels ? evt.LabeledLine : evt.DisplayLine;
            evt.AccessibleName = string.IsNullOrEmpty(source)
                ? baseName
                : _showFieldLabels ? StringsHelper.Format(Strings.CalendarVm_RowWithCalendarLabeled, baseName, source) : string.Join(Strings.CalendarEvent_FieldSeparator, baseName, source);
        }

        using (Events.BeginBatchScope())
        {
            Events.Clear();
            foreach (var evt in _filteredEvents)
                Events.Add(evt);
        }

        if (ViewMode == CalendarViewMode.Month)
            RebuildMonthCells(monthGridStart);
    }

    /// <summary>Builds the 42 day cells (6 full weeks) for the Month grid.</summary>
    private void RebuildMonthCells(DateTime gridStart)
    {
        var byDate = _filteredEvents
            .Where(e => e.StartTime.HasValue)
            .GroupBy(e => e.StartTime!.Value.Date)
            .ToDictionary(g => g.Key, g => g.ToList());

        using (MonthCells.BeginBatchScope())
        {
            MonthCells.Clear();
            for (var i = 0; i < 42; i++)
            {
                var date = gridStart.AddDays(i);
                byDate.TryGetValue(date, out var dayEvents);
                MonthCells.Add(new MonthCell(date, ReferenceDate.Month, dayEvents ?? []));
            }
        }
        SelectedMonthCell = MonthCells.FirstOrDefault(c => c.Date == ReferenceDate.Date)
                            ?? MonthCells.FirstOrDefault(c => c.IsInMonth);
    }

    /// <summary>Builds a display-only occurrence of a recurring master at the given local start.</summary>
    private static CalendarEvent CloneOccurrence(CalendarEvent master, DateTime occStart)
    {
        var durTicks = master.StartTimeTicks.HasValue && master.EndTimeTicks.HasValue
            ? master.EndTimeTicks.Value - master.StartTimeTicks.Value
            : TimeSpan.FromMinutes(30).Ticks;
        var startUtcTicks = occStart.ToUniversalTime().Ticks;
        return new CalendarEvent
        {
            Uid             = master.Uid,          // shared Uid → edit/delete act on the series
            AccountId       = master.AccountId,
            Summary         = master.Summary,
            Description     = master.Description,
            Location        = master.Location,
            Organizer       = master.Organizer,
            OrganizerName   = master.OrganizerName,
            StartTimeTicks  = startUtcTicks,
            EndTimeTicks    = startUtcTicks + durTicks,
            Sequence        = master.Sequence,
            Method          = master.Method,
            SourceMessageId = master.SourceMessageId,
            SourceFolder    = master.SourceFolder,
            ResponseStatus  = master.ResponseStatus,
            IsAllDay        = master.IsAllDay,
            IsGraph         = master.IsGraph,
            // Carry the calendar tag so an expanded occurrence of a recurring server calendar
            // (e.g. a CalDAV series) still filters under its own calendar node.
            CalendarId      = master.CalendarId,
            CalendarName    = master.CalendarName,
            RecurrenceRule  = master.RecurrenceRule,
            ExDates         = master.ExDates,
            ResourceUrl     = master.ResourceUrl,
            // Each occurrence is the same meeting: the same people, and the same organizer.
            Attendees       = master.Attendees,
            UserIsOrganizer = master.UserIsOrganizer,
            OccurrenceStart = occStart,
        };
    }

    private void AnnounceOpenHint()
    {
        var count = VisibleEvents.Count;
        if (count == 0)
        {
            Announce(Strings.CalendarVm_OpenHintNoEvents,
                     AnnouncementCategory.Hint);
        }
        else
        {
            Announce(StringsHelper.Count(count, Strings.CalendarVm_OpenHint_One, Strings.CalendarVm_OpenHint_Other),
                     AnnouncementCategory.Hint);
        }
    }

    private void Announce(string text, AnnouncementCategory category)
        => AnnouncementRequested?.Invoke(text, category);
}
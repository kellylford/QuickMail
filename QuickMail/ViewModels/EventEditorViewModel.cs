using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QuickMail.Models;
using QuickMail.Resources;

namespace QuickMail.ViewModels;

/// <summary>
/// One place an appointment can be saved, as the editor's Calendar picker lists it.
///
/// <paramref name="CalendarId"/> names a specific calendar: a CalDAV collection URL for iCloud, the
/// provider's calendar id for Microsoft and Google. It is null for the local calendar, and for an
/// account's "(default calendar)" entry — the one that means "wherever this account normally files
/// things", which is what a write that names no calendar does.
/// </summary>
public sealed record CalendarSaveTarget(string Label, Guid AccountId,
                                        string? CalendarId = null, string? CalendarName = null);

/// <summary>Which field a refused save blames, so the View can move focus to it.</summary>
public enum EditorField
{
    None,
    Title,
    Start,
    End,
    Repeat,
    RepeatInterval,
    RepeatUntil,
    SaveTarget,
    Invite,
}

/// <summary>
/// Authoring ViewModel for a single calendar appointment. Holds the editable fields (title,
/// start and end instants, location, notes, recurrence), validates them, and produces a
/// <see cref="CalendarEvent"/> on save. Pure VM: no View types, no window references. The View
/// subscribes to <see cref="Saved"/> / <see cref="Cancelled"/> to close and persist, to
/// <see cref="FieldFocusRequested"/> to put focus on a rejected field, and to
/// <see cref="AnnouncementRequested"/> for spoken feedback.
///
/// The start and the end are each a single <see cref="DateTime"/> rather than a date part plus a
/// time part. The editor's date field and time field bind to the SAME property and differ only in
/// how they format it and how far they step it. That is what lets a time stepped up from 23:50
/// land on 00:05 tomorrow instead of wrapping back to the same morning, and it is why there is no
/// nullable "no date yet" state to validate against.
///
/// The two are linked by <see cref="_duration"/>: moving the start moves the end with it, so the
/// appointment keeps its length and the user is not sent back to fix a field they never touched.
/// </summary>
public partial class EventEditorViewModel : ObservableObject
{
    private readonly string _uid;
    private readonly List<CalendarSaveTarget> _saveTargets;
    private readonly int? _masterRepeatCount;
    private readonly Guid _editAccountId = CalendarEvent.LocalAccountId;

    /// <summary>True when editing an existing event; false when creating a new one.</summary>
    public bool IsEdit { get; }

    /// <summary>
    /// Labels for the "Calendar" save-target picker. Index 0 is always the local calendar; then,
    /// per connected account, its "(default calendar)" entry followed by each calendar the user can
    /// write to. Plain strings so the ComboBox items announce correctly (Selector accessibility
    /// rule).
    /// </summary>
    public IReadOnlyList<string> SaveTargetLabels { get; }

    /// <summary>Selected save target. Defaults to 0 (the local calendar).</summary>
    [ObservableProperty] private int _selectedTargetIndex;

    /// <summary>The account id the appointment will save to (resolved from the picker).</summary>
    public Guid SelectedTargetAccountId => SelectedTarget?.AccountId ?? CalendarEvent.LocalAccountId;

    /// <summary>
    /// The chosen target's calendar and display name — a CalDAV collection URL for iCloud, the
    /// provider's calendar id for Microsoft and Google — which the save uses to tag and route the
    /// event. Null for Local, and for an account's "(default calendar)" entry, where naming no
    /// calendar is what makes the server file into its default.
    /// </summary>
    public string? SelectedTargetCalendarId => SelectedTarget?.CalendarId;
    public string? SelectedTargetCalendarName => SelectedTarget?.CalendarName;

    private CalendarSaveTarget? SelectedTarget =>
        SelectedTargetIndex >= 0 && SelectedTargetIndex < _saveTargets.Count
            ? _saveTargets[SelectedTargetIndex]
            : null;

    /// <summary>
    /// True when the View should show the save-target picker: only for NEW appointments (an
    /// appointment cannot move calendars in v1) and only when there is a real choice to make.
    /// </summary>
    public bool ShowSaveTarget => !IsEdit && _saveTargets.Count > 1;

    /// <summary>
    /// Which calendar the appointment being edited lives on ("Apple: Family", "Local", …), shown
    /// read-only in the editor (editing can't move an appointment between calendars in v1). Empty
    /// for a new appointment (which uses the save-target picker instead).
    /// </summary>
    public string EditCalendarLabel { get; } = string.Empty;

    /// <summary>True when the read-only "Calendar" line should show — i.e. editing a tagged event.</summary>
    public bool ShowEditCalendar => IsEdit && !string.IsNullOrEmpty(EditCalendarLabel);

    /// <summary>Window title text ("New appointment" / "Edit appointment").</summary>
    public string WindowTitle => IsEdit ? Strings.EventEditorVm_TitleEdit : Strings.EventEditorVm_TitleNew;

    [ObservableProperty] private string _title = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTimes))]
    private bool _isAllDay;

    /// <summary>
    /// When the appointment starts. The Start date field and the Start time field both bind here.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RepeatUntilSeed))]
    private DateTime _start;

    /// <summary>
    /// When the appointment ends. For an all-day appointment this is the INCLUSIVE last day at
    /// midnight; <see cref="TryBuildEvent"/> converts it to 23:59:59 on that day when saving.
    /// </summary>
    [ObservableProperty] private DateTime _end;

    [ObservableProperty] private string _location = string.Empty;
    [ObservableProperty] private string _notes = string.Empty;

    /// <summary>
    /// The Invite field (issue #866): the people to send the meeting to, as addresses separated by
    /// semicolons or commas, each optionally <c>Name &lt;address&gt;</c>. Read back with
    /// <see cref="EventAttendees.TryParse"/> on save.
    /// </summary>
    [ObservableProperty] private string _inviteText = string.Empty;

    partial void OnInviteTextChanged(string value) => Revalidate();

    // Inviting from the local calendar is refused, so choosing it after typing addresses has to
    // revalidate too — or the refusal would only appear on the next Save.
    partial void OnSelectedTargetIndexChanged(int value) => Revalidate();

    /// <summary>
    /// True on a meeting someone else organized: the field shows who is invited but cannot change
    /// it, because the guest list is the organizer's.
    /// </summary>
    public bool IsInviteReadOnly { get; }

    /// <summary>What the Invite field is for, given to screen readers as help text.</summary>
    /// <summary>
    /// The Invite entry a refused save blamed, so the View can select just that one: selecting the
    /// whole field, as the other fields do, would let the correction overwrite every good address
    /// typed beside it. Empty when Invite is fine.
    /// </summary>
    public string InvalidInviteEntry { get; private set; } = string.Empty;

    public string InviteHelpText => IsInviteReadOnly
        ? Strings.EventEditorVm_InviteHelpReadOnly
        : Strings.EventEditorVm_InviteHelp;

    // What an edit must carry through from the stored appointment that the editor does not show:
    // who was invited before (so removed people get a cancellation), who organizes it, its
    // version, and where a CalDAV server keeps it.
    private readonly List<EventAttendee> _originalAttendees = [];
    // Rooms and equipment the meeting books. Not shown in Invite (they are not people to invite)
    // but written back with it, so changing the guest list does not release a booking.
    private readonly List<EventAttendee> _resources = [];
    private readonly string _organizer = string.Empty;
    private readonly string _organizerName = string.Empty;
    private readonly string? _sequence;
    private readonly string _resourceUrl = string.Empty;
    private readonly bool? _userIsOrganizer;

    /// <summary>
    /// How long the appointment lasts. Preserved when the start moves; re-derived whenever the end
    /// is edited directly. Never stored negative — an end briefly dragged behind the start would
    /// otherwise make the next start edit push the end even further into the past.
    /// </summary>
    private TimeSpan _duration = TimeSpan.FromMinutes(30);

    /// <summary>
    /// Set while one changed-handler is writing its sibling, so the sibling treats that write as
    /// propagation rather than as a fresh edit. A single bool is enough: propagation runs exactly
    /// one level deep (Start to End, never the reverse) and a VM is only ever touched on the UI
    /// thread.
    /// </summary>
    private bool _syncing;

    /// <summary>Time of day and length remembered across an All day round trip.</summary>
    private TimeSpan _savedTimeOfDay = TimeSpan.FromHours(9);
    private TimeSpan _savedDuration = TimeSpan.FromMinutes(30);

    partial void OnStartChanged(DateTime value)
    {
        if (_syncing) { Revalidate(); return; }

        _syncing = true;
        try { End = value + _duration; }
        finally { _syncing = false; }
        Revalidate();
    }

    partial void OnEndChanged(DateTime value)
    {
        // A direct edit of the end redefines the length. When it came from OnStartChanged the
        // length is already correct and re-deriving it here would just recompute what produced it.
        if (!_syncing)
        {
            var length = value - Start;
            _duration = length > TimeSpan.Zero ? length : TimeSpan.Zero;
        }
        Revalidate();
    }

    partial void OnTitleChanged(string value) => Revalidate();

    partial void OnRepeatUntilChanged(DateTime? value) => Revalidate();

    partial void OnRepeatIntervalChanged(int value) => Revalidate();

    partial void OnIsAllDayChanged(bool value)
    {
        _syncing = true;   // both endpoints are rewritten below; neither write is a user edit
        try
        {
            if (value)
            {
                _savedTimeOfDay = Start.TimeOfDay;
                _savedDuration = _duration;

                // Day count comes from the DATES, not from the length: an appointment running
                // 23:45 to 00:15 touches two calendar dates but is one all-day event. Math.Max
                // absorbs the transient end-before-start state described on _duration.
                var days = Math.Max(0, (End.Date - Start.Date).Days);
                Start = Start.Date;
                End = Start.Date.AddDays(days);
                _duration = End - Start;
            }
            else
            {
                Start = Start.Date + _savedTimeOfDay;
                _duration = _savedDuration > TimeSpan.Zero ? _savedDuration : TimeSpan.FromMinutes(30);
                End = Start + _duration;
            }
        }
        finally { _syncing = false; }
        Revalidate();
    }

    // Recurrence — 0 = Does not repeat, 1 = Daily, 2 = Weekly, 3 = Monthly, 4 = Yearly.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRepeat))]
    [NotifyPropertyChangedFor(nameof(RepeatUnitLabel))]
    [NotifyPropertyChangedFor(nameof(IsWeekly))]
    private int _repeatIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RepeatUnitLabel))]
    private int _repeatInterval = 1;

    /// <summary>
    /// When the series stops, or null for "repeat forever". Unlike the start and the end this one
    /// keeps its nullable form, because an empty repeat-until is a real and common answer rather
    /// than a field the user has not reached yet.
    /// </summary>
    [ObservableProperty] private DateTime? _repeatUntil;

    /// <summary>
    /// What the empty repeat-until field should adopt the first time it is stepped, so the control
    /// does not have to invent a date of its own.
    /// </summary>
    public DateTime RepeatUntilSeed => Start.Date.AddMonths(1);

    // Weekly only: which days the appointment repeats on. All unchecked = the start date's weekday.
    [ObservableProperty] private bool _repeatOnSunday;
    [ObservableProperty] private bool _repeatOnMonday;
    [ObservableProperty] private bool _repeatOnTuesday;
    [ObservableProperty] private bool _repeatOnWednesday;
    [ObservableProperty] private bool _repeatOnThursday;
    [ObservableProperty] private bool _repeatOnFriday;
    [ObservableProperty] private bool _repeatOnSaturday;

    /// <summary>True when Weekly is selected — the View shows the day-of-week checkboxes.</summary>
    public bool IsWeekly => RepeatIndex == 2;

    /// <summary>
    /// True when editing one occurrence of a repeating series — the View shows the edit-scope
    /// radio group (This event / All events).
    /// </summary>
    public bool IsRecurringEdit { get; }

    /// <summary>The occurrence's original start (local), for excluding it when detaching.</summary>
    public DateTime? OccurrenceStart { get; }

    /// <summary>Edit scope: true = only this occurrence (default), false = the whole series.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EditWholeSeries))]
    [NotifyPropertyChangedFor(nameof(CanEditRepeat))]
    private bool _editThisEventOnly = true;

    /// <summary>Inverse radio binding for the "All events" option.</summary>
    public bool EditWholeSeries
    {
        get => !EditThisEventOnly;
        set => EditThisEventOnly = !value;
    }

    /// <summary>The Repeat controls only make sense when the edit applies to the series.</summary>
    public bool CanEditRepeat => !(IsRecurringEdit && EditThisEventOnly);

    /// <summary>
    /// True when the save should detach this occurrence: caller must EXDATE the master at
    /// <see cref="OccurrenceStart"/> and insert the returned standalone event.
    /// </summary>
    public bool IsDetachSave => IsRecurringEdit && EditThisEventOnly;

    /// <summary>False when the appointment is all-day — the View disables the time fields.</summary>
    public bool HasTimes => !IsAllDay;

    /// <summary>True when a repeat frequency is selected — the View shows interval/until controls.</summary>
    public bool HasRepeat => RepeatIndex > 0;

    /// <summary>
    /// Unit word for the "every N ___" interval control. Chosen by N, because a translation may need
    /// a singular after 1; English keeps "days" there, as it always has.
    /// </summary>
    public string RepeatUnitLabel => RepeatIndex switch
    {
        1 => StringsHelper.Count(RepeatInterval, Strings.EventEditorVm_UnitDays_One, Strings.EventEditorVm_UnitDays_Other),
        2 => StringsHelper.Count(RepeatInterval, Strings.EventEditorVm_UnitWeeks_One, Strings.EventEditorVm_UnitWeeks_Other),
        3 => StringsHelper.Count(RepeatInterval, Strings.EventEditorVm_UnitMonths_One, Strings.EventEditorVm_UnitMonths_Other),
        4 => StringsHelper.Count(RepeatInterval, Strings.EventEditorVm_UnitYears_One, Strings.EventEditorVm_UnitYears_Other),
        _ => "",
    };

    /// <summary>
    /// Why the last save was refused, or empty when the fields are valid. Shown on a permanent
    /// error line in the editor, so the reason survives every announcement setting being switched
    /// off — the old code announced the message and nothing else, which made Save look dead to
    /// anyone who had turned result announcements off.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string _errorText = string.Empty;

    public bool HasError => !string.IsNullOrEmpty(ErrorText);

    /// <summary>
    /// Raised after a refused save so the View can move focus to the field at fault. Focus
    /// movement is the other half of the feedback: a screen reader announces it as ordinary
    /// navigation, with no programmatic notification to be filtered out by a config setting.
    /// </summary>
    public event Action<EditorField>? FieldFocusRequested;

    /// <summary>
    /// Whether Save has been pressed yet. Validation stays silent until it has: flagging an
    /// incomplete appointment while the user is still filling it in is nagging, but going quiet
    /// after the first refusal — so the user has to press Save again to learn whether their fix
    /// worked — is worse.
    /// </summary>
    private bool _saveAttempted;

    private void Revalidate()
    {
        if (!_saveAttempted) return;
        ErrorText = TryBuildEvent(out _, out var error, out _) ? string.Empty : error;
    }

    /// <summary>Raised with the built event when the user saves and validation passes.</summary>
    public event Action<CalendarEvent>? Saved;

    /// <summary>Raised when the user cancels.</summary>
    public event Action? Cancelled;

    /// <summary>Raised for screen-reader feedback (validation errors). View calls AccessibilityHelper.Announce.</summary>
    public event Action<string, AnnouncementCategory>? AnnouncementRequested;

    /// <summary>
    /// Creates an editor for a new appointment defaulting to the given start (usually now,
    /// rounded). <paramref name="accountTargets"/> lists the server-backed accounts the
    /// appointment may alternatively be saved to; the local calendar is always offered first
    /// and is the default.
    /// </summary>
    public EventEditorViewModel(DateTime defaultStart, IReadOnlyList<CalendarSaveTarget>? accountTargets = null)
    {
        _uid = "local-" + Guid.NewGuid().ToString("N");
        IsEdit = false;
        _saveTargets = BuildSaveTargets(accountTargets);
        SaveTargetLabels = _saveTargets.ConvertAll(t => t.Label);
        // Backing fields, not the properties: the changed-handlers would run duration propagation
        // and All day bookkeeping before anything is subscribed, and there is nothing for them to
        // do here anyway.
        //
        // The end is derived from the start instant plus the length, so 23:45 + 30 minutes is
        // 00:15 the next day. The old code pinned the end to the start's DATE, which put the end
        // before the start and made the editor reject its own untouched defaults late in the
        // evening (#378). With one instant per endpoint that failure mode no longer exists.
        _start = RoundUpToQuarterHour(defaultStart);
        _duration = TimeSpan.FromMinutes(30);
        _end = _start + _duration;
    }

    /// <summary>
    /// Preselects the save target matching the user's default calendar (issue #497), and reports
    /// whether one was found.
    ///
    /// <para>
    /// Prefers the exact calendar. A default set on the ACCOUNT rather than on one of its calendars
    /// carries no calendar id, and matches the account's "(default calendar)" target — the entry
    /// that means the same thing — because <see cref="CalendarSaveTarget.CalendarId"/> is null
    /// there too. The fall back to any target on the same account is for a default naming a
    /// calendar that is no longer offered: unsubscribed, or gone read-only.
    /// </para>
    ///
    /// <para>
    /// An unmatched default (the account was removed) leaves the picker on the local calendar
    /// rather than guessing.
    /// </para>
    /// </summary>
    public bool SelectTarget(Guid accountId, string? calendarId)
    {
        var index = _saveTargets.FindIndex(t => t.AccountId == accountId
            && string.Equals(t.CalendarId ?? string.Empty, calendarId ?? string.Empty, StringComparison.Ordinal));
        if (index < 0) index = _saveTargets.FindIndex(t => t.AccountId == accountId);
        if (index < 0) return false;
        SelectedTargetIndex = index;
        return true;
    }

    private static List<CalendarSaveTarget> BuildSaveTargets(IReadOnlyList<CalendarSaveTarget>? accountTargets)
    {
        var targets = new List<CalendarSaveTarget>
        {
            new(Strings.EventEditorVm_LocalCalendarTarget, CalendarEvent.LocalAccountId),
        };
        if (accountTargets != null)
            foreach (var t in accountTargets)
                if (t.AccountId != CalendarEvent.LocalAccountId)
                    targets.Add(t);
        return targets;
    }

    /// <summary>
    /// Creates an editor populated from an existing locally-created event. For an expanded
    /// occurrence of a repeating series (OccurrenceStart set), the editor opens on the
    /// occurrence's own date/time and offers the This event / All events scope choice.
    /// <paramref name="userOrganizes"/> is false for a meeting someone else invited the user to,
    /// whose Invite field is then read-only.
    /// </summary>
    public EventEditorViewModel(CalendarEvent existing, bool userOrganizes = true)
    {
        IsInviteReadOnly = !userOrganizes;
        _originalAttendees = existing.Attendees.ToList();
        _organizer = existing.Organizer;
        _organizerName = existing.OrganizerName;
        _sequence = existing.Sequence;
        _resourceUrl = existing.ResourceUrl;
        _userIsOrganizer = existing.UserIsOrganizer;
        _resources = existing.Attendees.Where(a => a.IsResource).ToList();
        _inviteText = EventAttendees.Format(EventAttendees.People(existing.Attendees));
        _uid = existing.Uid;
        IsEdit = true;
        _editAccountId = existing.AccountId;   // server rows keep their account; the
                                               // recurring-stays-local rule can then fire on edits too
        // Show which calendar this appointment lives on (read-only). CalendarSourceLabel is stamped
        // by CalendarViewModel for every list row ("Apple: Family" / "Local"); fall back to "Local"
        // for a locally-authored row that wasn't stamped.
        EditCalendarLabel = !string.IsNullOrEmpty(existing.CalendarSourceLabel)
            ? existing.CalendarSourceLabel
            : existing.AccountId == CalendarEvent.LocalAccountId ? Strings.EventEditorVm_LocalCalendar : string.Empty;
        // Editing never moves an appointment between calendars (v1) — no picker.
        _saveTargets = BuildSaveTargets(null);
        SaveTargetLabels = _saveTargets.ConvertAll(t => t.Label);
        IsRecurringEdit = existing.IsRecurring && existing.OccurrenceStart.HasValue;
        OccurrenceStart = existing.OccurrenceStart;
        Title = existing.Summary;
        Location = existing.Location;
        Notes = existing.Description;

        // Backing fields throughout, so setting All day does not run the collapse-to-dates
        // bookkeeping over values that were already stored in all-day form.
        _isAllDay = existing.IsAllDay;
        _start = existing.StartTime ?? DateTime.Now;
        var end = existing.EndTime ?? _start.AddMinutes(30);
        // A stored all-day event ends at 23:59:59 on its last day; the editor holds that day at
        // midnight, which is the inclusive form TryBuildEvent converts back on save.
        _end = _isAllDay ? end.Date : end;
        _duration = _end - _start;
        if (_duration < TimeSpan.Zero) _duration = TimeSpan.Zero;

        var rule = Models.RecurrenceRule.Parse(existing.RecurrenceRule);
        if (rule != null)
        {
            RepeatIndex = rule.Frequency switch
            {
                RecurrenceFrequency.Daily => 1,
                RecurrenceFrequency.Weekly => 2,
                RecurrenceFrequency.Monthly => 3,
                RecurrenceFrequency.Yearly => 4,
                _ => 0,
            };
            RepeatInterval = rule.Interval;
            RepeatUntil = rule.Until;
            _masterRepeatCount = rule.Count;   // preserved through a whole-series save (no UI yet)
            foreach (var day in rule.ByDay)
                SetRepeatDay(day, true);
        }
    }

    [RelayCommand]
    private void Save()
    {
        _saveAttempted = true;
        if (!TryBuildEvent(out var evt, out var error, out var field))
        {
            // Cleared before it is set so an identical message notifies again. ErrorText is an
            // [ObservableProperty], which suppresses an equal assignment — without this, pressing
            // Save a second time on a field the user has not fixed would change nothing anywhere,
            // which is the "the button does nothing" symptom this whole surface exists to remove.
            ErrorText = string.Empty;
            ErrorText = error;
            FieldFocusRequested?.Invoke(field);
            AnnouncementRequested?.Invoke(error, AnnouncementCategory.Result);
            return;
        }
        ErrorText = string.Empty;
        Saved?.Invoke(evt);
    }

    [RelayCommand]
    private void Cancel() => Cancelled?.Invoke();

    /// <summary>
    /// Validates the fields and, on success, produces the persisted <see cref="CalendarEvent"/>.
    /// Returns false with a spoken-friendly <paramref name="error"/> message on failure.
    /// </summary>
    public bool TryBuildEvent(out CalendarEvent evt, out string error)
        => TryBuildEvent(out evt, out error, out _);

    /// <summary>
    /// As above, and additionally reports which <paramref name="field"/> was rejected so the
    /// caller can put focus there.
    /// </summary>
    public bool TryBuildEvent(out CalendarEvent evt, out string error, out EditorField field)
    {
        evt = null!;
        error = string.Empty;
        field = EditorField.None;

        if (string.IsNullOrWhiteSpace(Title))
        {
            error = Strings.EventEditorVm_TitleRequired;
            field = EditorField.Title;
            return false;
        }

        DateTime start, end;

        if (IsAllDay)
        {
            // All-day spans whole days: start at 00:00 and end at 23:59:59 on the last day.
            start = Start.Date;
            if (End.Date < start)
            {
                error = Strings.EventEditorVm_EndDateBeforeStart;
                field = EditorField.End;
                return false;
            }
            end = End.Date.AddDays(1).AddSeconds(-1);
        }
        else
        {
            // Both endpoints are real instants by construction — the fields cannot hold text that
            // failed to parse, and duration linking keeps the end ahead of the start whenever the
            // start moves. This branch is now only reachable by editing the END backwards on
            // purpose, which is why it stays.
            start = Start;
            end = End;
            if (end < start)
            {
                error = Strings.EventEditorVm_EndTimeBeforeStart;
                field = EditorField.End;
                return false;
            }
        }

        string? rrule = null;
        if (IsDetachSave)
        {
            // Detached occurrence becomes an independent one-off appointment.
        }
        else if (RepeatIndex > 0)
        {
            if (RepeatInterval < 1)
            {
                error = Strings.EventEditorVm_IntervalTooSmall;
                field = EditorField.RepeatInterval;
                return false;
            }
            if (RepeatUntil is DateTime u && u.Date < start.Date)
            {
                error = Strings.EventEditorVm_RepeatEndBeforeStart;
                field = EditorField.RepeatUntil;
                return false;
            }
            var rule = new RecurrenceRule
            {
                Frequency = RepeatIndex switch
                {
                    1 => RecurrenceFrequency.Daily,
                    2 => RecurrenceFrequency.Weekly,
                    3 => RecurrenceFrequency.Monthly,
                    _ => RecurrenceFrequency.Yearly,
                },
                Interval = RepeatInterval,
                Until = RepeatUntil,
                // A COUNT-limited series must stay COUNT-limited across an edit even though the
                // editor has no count field yet — dropping it made the series infinite.
                Count = RepeatUntil is null ? _masterRepeatCount : null,
            };
            if (RepeatIndex == 2)
                rule.ByDay.AddRange(CheckedRepeatDays());
            rrule = rule.ToRRule();
        }

        // v1 calendar push handles single events only — a repeating appointment must stay local.
        var targetAccountId = IsDetachSave ? CalendarEvent.LocalAccountId
            : IsEdit ? _editAccountId
            : SelectedTargetAccountId;
        if (targetAccountId != CalendarEvent.LocalAccountId && rrule != null)
        {
            // Fires for new appointments targeting an account AND for edits of server-synced
            // events that try to add a repeat — previously the edit path skipped this and the
            // whole edit was discarded post-close by the push's NotSupportedException.
            error = Strings.EventEditorVm_RepeatingLocalOnly;
            field = IsEdit ? EditorField.Repeat : EditorField.SaveTarget;
            return false;
        }

        // Who is invited. A meeting someone else organized keeps its list as it was: the field is
        // read-only there, and its text is only the display of that list.
        List<EventAttendee> attendees;
        InvalidInviteEntry = string.Empty;
        if (IsInviteReadOnly)
        {
            attendees = _originalAttendees.ToList();
        }
        else if (!EventAttendees.TryParse(InviteText, _originalAttendees, out attendees, out var invalid))
        {
            InvalidInviteEntry = invalid;
            error = StringsHelper.Format(Strings.EventEditorVm_NotAnAddress, invalid);
            field = EditorField.Invite;
            return false;
        }
        else
        {
            attendees.AddRange(_resources);
        }
        var attendeesChanged = !IsInviteReadOnly && !EventAttendees.SameAddresses(attendees, _originalAttendees);
        // Refused only when the user is inviting someone: a guest list a Local appointment already
        // carries (a meeting imported from a .ics file) is not something it will send.
        if (attendeesChanged && attendees.Count > 0 && targetAccountId == CalendarEvent.LocalAccountId)
        {
            // Local Calendar lives on this computer only: there is no server to send from, and no
            // account to be the organizer that replies come back to.
            error = IsDetachSave
                ? Strings.EventEditorVm_InviteWholeSeriesOnly
                : Strings.EventEditorVm_InviteNeedsOnlineCalendar;
            field = IsEdit || !ShowSaveTarget ? EditorField.Invite : EditorField.SaveTarget;
            return false;
        }
        // A repeating meeting needs no check of its own: repeating appointments are already held
        // to Local Calendar above, where inviting is refused.

        evt = new CalendarEvent
        {
            Uid            = IsDetachSave ? "local-" + Guid.NewGuid().ToString("N") : _uid,
            AccountId      = targetAccountId,
            // Tag with the chosen calendar for a new iCloud target (empty for Local / Microsoft /
            // Google / detach). An edit keeps its stored calendar via the caller (ServerUpdate),
            // and the edit editor offers only the local target, so this resolves to empty there.
            CalendarId     = SelectedTargetCalendarId ?? string.Empty,
            CalendarName   = SelectedTargetCalendarName ?? string.Empty,
            Summary        = Title.Trim(),
            Location       = Location.Trim(),
            Description    = Notes.Trim(),
            StartTimeTicks = start.ToUniversalTime().Ticks,
            EndTimeTicks   = end.ToUniversalTime().Ticks,
            IsAllDay       = IsAllDay,
            RecurrenceRule = rrule,
            ResponseStatus = CalendarResponseStatus.Accepted,
            Attendees         = attendees,
            AttendeesChanged  = attendeesChanged,
            PreviousAttendees = _originalAttendees.ToList(),
            // An edit is the same appointment: same organizer, same version to build on, same place
            // on the server. A detached occurrence is a new appointment and starts clean.
            Organizer      = IsDetachSave ? string.Empty : _organizer,
            OrganizerName  = IsDetachSave ? string.Empty : _organizerName,
            Sequence       = IsDetachSave ? null : _sequence,
            ResourceUrl    = IsDetachSave ? string.Empty : _resourceUrl,
            UserIsOrganizer = IsDetachSave ? null : _userIsOrganizer,
        };
        return true;
    }

    private void SetRepeatDay(DayOfWeek day, bool value)
    {
        switch (day)
        {
            case DayOfWeek.Sunday: RepeatOnSunday = value; break;
            case DayOfWeek.Monday: RepeatOnMonday = value; break;
            case DayOfWeek.Tuesday: RepeatOnTuesday = value; break;
            case DayOfWeek.Wednesday: RepeatOnWednesday = value; break;
            case DayOfWeek.Thursday: RepeatOnThursday = value; break;
            case DayOfWeek.Friday: RepeatOnFriday = value; break;
            case DayOfWeek.Saturday: RepeatOnSaturday = value; break;
        }
    }

    private IEnumerable<DayOfWeek> CheckedRepeatDays()
    {
        if (RepeatOnSunday) yield return DayOfWeek.Sunday;
        if (RepeatOnMonday) yield return DayOfWeek.Monday;
        if (RepeatOnTuesday) yield return DayOfWeek.Tuesday;
        if (RepeatOnWednesday) yield return DayOfWeek.Wednesday;
        if (RepeatOnThursday) yield return DayOfWeek.Thursday;
        if (RepeatOnFriday) yield return DayOfWeek.Friday;
        if (RepeatOnSaturday) yield return DayOfWeek.Saturday;
    }

    private static DateTime RoundUpToQuarterHour(DateTime dt)
    {
        var minutes = (dt.Minute / 15 + 1) * 15;
        return dt.Date.AddHours(dt.Hour).AddMinutes(minutes);
    }
}

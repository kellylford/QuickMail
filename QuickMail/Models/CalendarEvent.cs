using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using QuickMail.Helpers;
using QuickMail.Resources;

namespace QuickMail.Models;

/// <summary>
/// A calendar event harvested from a cached message that contained a
/// <c>text/calendar</c> MIME part. One row per unique (Uid, AccountId).
/// Persisted in the <c>CalendarEvent</c> SQLite table.
/// </summary>
public partial class CalendarEvent : ObservableObject
{
    /// <summary>
    /// Sentinel account id for locally-authored events (not harvested from an email invite).
    /// Real accounts always have a non-empty <see cref="Guid"/>, so <see cref="Guid.Empty"/> is
    /// a safe "local calendar" marker that needs no schema change.
    /// </summary>
    public static readonly Guid LocalAccountId = Guid.Empty;

    /// <summary>ICS VEVENT UID — the stable identity of the event across updates.</summary>
    public string Uid { get; set; } = string.Empty;

    /// <summary>Account that received the invite. Events from all accounts merge into one calendar.</summary>
    public Guid AccountId { get; set; }

    /// <summary>
    /// True when the user created this event locally in QuickMail (vs. harvested from an email
    /// invite). Locally-authored events are editable and deletable; invite-sourced events are not.
    /// </summary>
    public bool IsUserCreated => AccountId == LocalAccountId;

    /// <summary>True for an all-day appointment (no meaningful start/end time of day).</summary>
    public bool IsAllDay { get; set; }

    /// <summary>
    /// True when this row is a SERVER-SYNCED calendar row — pulled from the account's online
    /// calendar (Microsoft via Graph, or Google via the Calendar API) by
    /// <see cref="Services.GraphCalendarSyncService"/> — rather than harvested from an email
    /// invite or authored locally. The column name <c>is_graph</c> predates the Google path but
    /// means exactly this for both providers. Server-synced rows are read-only in the UI (the
    /// server is the source of truth; v1 sync is read-down only) and are replaced wholesale on
    /// each sync, so the invite harvest and orphan cleanup must never touch them.
    /// </summary>
    public bool IsGraph { get; set; }

    /// <summary>
    /// Provider identifier of the specific calendar this server-synced row belongs to (Graph calendar
    /// id, Google calendarList id, or CalDAV collection href). Empty for locally-authored and
    /// invite-harvested rows, which have no distinct server calendar. Lets one account's calendars
    /// (Home, Work, Family) show as separate selectable tree nodes.
    /// </summary>
    public string CalendarId { get; set; } = string.Empty;

    /// <summary>Human-readable name of the calendar in <see cref="CalendarId"/> (the tree node label). Empty when untagged.</summary>
    public string CalendarName { get; set; } = string.Empty;

    /// <summary>
    /// The CalDAV resource href (absolute URL) this row lives at on the server — captured during
    /// read-sync. Apple stores an event created on iPhone / iCloud-web at a RANDOM filename that is
    /// not the UID, so edit/delete must target this real href rather than the reconstructed
    /// <c>{collection}/{uid}.ics</c>. Empty for Graph/Google/local/invite rows, and empty for a
    /// QuickMail-created iCloud row that has not yet been re-synced (edit/delete falls back to
    /// <see cref="Services.CalDavCalendarClient.EventResourceUrl"/> in that case).
    /// </summary>
    public string ResourceUrl { get; set; } = string.Empty;

    /// <summary>
    /// The provider's own kind for a server-synced event when it is anything other than an
    /// ordinary appointment — Google's <c>eventType</c>: "birthday", "outOfOffice",
    /// "workingLocation", "focusTime" or "fromGmail" (issue #326). Google manages these itself and
    /// restricts what other programs may change on them, so this is what lets QuickMail name the
    /// reason when Google refuses an edit or delete. Empty for ordinary events and for every
    /// non-Google row (Microsoft and CalDAV report no such per-event kind).
    /// </summary>
    public string ProviderEventType { get; set; } = string.Empty;

    /// <summary>
    /// iCalendar RRULE string for a repeating appointment (e.g. "FREQ=WEEKLY;BYDAY=TU"), or null/empty
    /// for a one-off. Parse with <see cref="Models.RecurrenceRule.Parse"/>.
    /// </summary>
    public string? RecurrenceRule { get; set; }

    /// <summary>True when this event repeats.</summary>
    public bool IsRecurring => !string.IsNullOrWhiteSpace(RecurrenceRule);

    /// <summary>
    /// Excluded occurrence starts for a recurring master, serialized as comma-separated local
    /// "yyyyMMddTHHmmss" values. Occurrences at these starts are skipped ("delete/detach just
    /// this one"). Null/empty for one-offs and untouched series.
    /// </summary>
    public string? ExDates { get; set; }

    /// <summary>Parses <see cref="ExDates"/> into local DateTimes (invalid entries skipped).</summary>
    public IReadOnlyList<DateTime> GetExDates()
    {
        if (string.IsNullOrWhiteSpace(ExDates)) return Array.Empty<DateTime>();
        var list = new List<DateTime>();
        foreach (var part in ExDates.Split(',', StringSplitOptions.RemoveEmptyEntries))
            if (DateTime.TryParseExact(part.Trim(), "yyyyMMdd'T'HHmmss",
                    System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var dt))
                list.Add(dt);
        return list;
    }

    /// <summary>Appends an occurrence start (local) to <see cref="ExDates"/>.</summary>
    public void AddExDate(DateTime occurrenceStartLocal)
    {
        var token = occurrenceStartLocal.ToString("yyyyMMdd'T'HHmmss",
            System.Globalization.CultureInfo.InvariantCulture);
        ExDates = string.IsNullOrWhiteSpace(ExDates) ? token : ExDates + "," + token;
    }

    /// <summary>
    /// For an expanded occurrence of a recurring series, the occurrence's own start (local); null for
    /// a master or a one-off. Set by the ViewModel when expanding; not persisted.
    /// </summary>
    public DateTime? OccurrenceStart { get; set; }

    public string Summary { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Location { get; set; } = string.Empty;
    public string Organizer { get; set; } = string.Empty;
    public string OrganizerName { get; set; } = string.Empty;

    /// <summary>
    /// The people invited to this appointment, other than its organizer (issue #866). Read from
    /// the provider on sync (CalDAV ATTENDEE, Google and Graph <c>attendees</c>) and written back
    /// on save. Persisted as JSON in <c>attendees_json</c>.
    /// </summary>
    public List<EventAttendee> Attendees { get; set; } = [];

    /// <summary>True when anyone is invited.</summary>
    public bool HasAttendees => Attendees.Count > 0;

    /// <summary>
    /// Set by the editor when the user changed who is invited — added, removed or both — so the
    /// write sends the new list rather than leaving the provider's alone. Not persisted.
    /// <see cref="PreviousAttendees"/> holds the list before the edit, which is who an update or a
    /// cancellation also has to reach.
    /// </summary>
    public bool AttendeesChanged { get; set; }

    /// <summary>Who was invited before this edit (see <see cref="AttendeesChanged"/>). Not persisted.</summary>
    public List<EventAttendee> PreviousAttendees { get; set; } = [];

    /// <summary>
    /// True when the user, at one of <paramref name="ownAddresses"/>, is the one who sends this
    /// appointment's invitations: there is no organizer yet (nobody has been invited, or it is a
    /// new appointment), or the organizer is that address, or it is the calendar the appointment
    /// is on (Google names a secondary calendar's own events as organized by the calendar). False
    /// for a meeting someone else invited the user to, whose attendee list is theirs to change.
    /// </summary>
    /// <remarks>
    /// Takes several addresses because an account can organize under more than one: an iCloud
    /// account's mail address and its Apple ID can differ, and either can be the organizer.
    /// </remarks>
    public bool IsOrganizedBy(params string?[] ownAddresses)
        => UserIsOrganizer
           ?? (string.IsNullOrWhiteSpace(Organizer)
               || ownAddresses.Any(a => SameAddress(Organizer, a))
               || SameAddress(Organizer, CalendarId));

    /// <summary>
    /// What the provider itself says about who organizes this appointment, when it says: Microsoft's
    /// <c>isOrganizer</c>, Google's <c>organizer.self</c>, and for iCloud whether the organizer is
    /// one of the addresses the server knows the user by. Null when nobody has said, and then
    /// <see cref="IsOrganizedBy"/> compares addresses. The provider's answer wins because the user
    /// can organize under an address QuickMail does not know — a Microsoft account that signs in
    /// with a Gmail address organizes as an outlook.com alias. Persisted in <c>user_organizes</c>.
    /// </summary>
    public bool? UserIsOrganizer { get; set; }

    private static bool SameAddress(string a, string? b)
        => !string.IsNullOrWhiteSpace(b)
           && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>Event start (UTC ticks). Null if the ICS had no DTSTART.</summary>
    public long? StartTimeTicks { get; set; }

    /// <summary>Event end (UTC ticks). Null if the ICS had no DTEND.</summary>
    public long? EndTimeTicks { get; set; }

    /// <summary>ICS SEQUENCE number — bumped by the organizer on updates.</summary>
    public string? Sequence { get; set; }

    /// <summary>ICS METHOD (REQUEST, CANCEL, REPLY, etc.).</summary>
    public string? Method { get; set; }

    /// <summary>MessageId (per-folder storage key) of the source invite email.</summary>
    public string SourceMessageId { get; set; } = string.Empty;

    /// <summary>Folder name of the source invite email.</summary>
    public string SourceFolder { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayLine))]
    private CalendarResponseStatus _responseStatus = CalendarResponseStatus.Pending;

    /// <summary>True when the organizer cancelled the event (ICS METHOD:CANCEL).</summary>
    public bool IsCancelled => ResponseStatus == CalendarResponseStatus.Cancelled;

    /// <summary>
    /// True when this is a harvested email invitation the user has not yet responded to — a pending
    /// RSVP: not user-authored, not a server-synced row, still <see cref="CalendarResponseStatus.Pending"/>.
    /// Enter on such a row opens the Accept / Tentative / Decline response menu instead of the source email.
    /// </summary>
    public bool IsPendingInvite =>
        !IsUserCreated && !IsGraph && ResponseStatus == CalendarResponseStatus.Pending;

    /// <summary>Start time as a nullable DateTime (local), for display and sorting.</summary>
    public DateTime? StartTime => StartTimeTicks.HasValue
        ? new DateTime(StartTimeTicks.Value, DateTimeKind.Utc).ToLocalTime()
        : null;

    /// <summary>End time as a nullable DateTime (local), for display.</summary>
    public DateTime? EndTime => EndTimeTicks.HasValue
        ? new DateTime(EndTimeTicks.Value, DateTimeKind.Utc).ToLocalTime()
        : null;

    /// <summary>
    /// Human-readable, screen-reader-friendly one-line summary for the calendar list, carrying NO
    /// field labels (that's the labeled variant's job) — just the values, comma-separated. Example:
    /// "Team standup, today 10:00 to 10:30, Accepted, Zoom".
    /// </summary>
    public string DisplayLine
    {
        get
        {
            var parts = new List<string> { string.IsNullOrWhiteSpace(Summary) ? Strings.CalendarEvent_Untitled : Summary };

            if (StartTime.HasValue)
            {
                var now = DateTime.Now;
                var start = StartTime.Value;
                var datePart = start.Date == now.Date ? Strings.CalendarEvent_RowToday
                    : start.Date == now.Date.AddDays(1) ? Strings.CalendarEvent_RowTomorrow
                    : start.Date == now.Date.AddDays(-1) ? Strings.CalendarEvent_RowYesterday
                    : RegionalDates.ShortWeekdayMonthDay(start);
                if (IsAllDay)
                    parts.Add(StringsHelper.Format(Strings.CalendarEvent_RowAllDay, datePart));
                else if (EndTime.HasValue && EndTime.Value.TimeOfDay != start.TimeOfDay)
                    parts.Add(StringsHelper.Format(Strings.CalendarEvent_RowTimeRange, datePart, start.ToString("t"), EndTime.Value.ToString("t")));
                else
                    parts.Add(StringsHelper.Format(Strings.CalendarEvent_RowTime, datePart, start.ToString("t")));
            }

            // Local appointments are the user's own; a "Pending/Accepted" RSVP word is
            // meaningless for them, so only invite-sourced events announce a response status.
            if (!IsUserCreated)
                parts.Add(StatusName(ResponseStatus));
            // Concise mode carries no field labels (that's what the labeled variant is for) — just
            // the values, comma-separated. Location/organizer are appended without a "Location:" /
            // "Organizer:" prefix.
            if (!string.IsNullOrWhiteSpace(Location))
                parts.Add(Location);
            if (!string.IsNullOrWhiteSpace(OrganizerName))
                parts.Add(OrganizerName);
            else if (!string.IsNullOrWhiteSpace(Organizer))
                parts.Add(Organizer);

            return string.Join(Strings.CalendarEvent_FieldSeparator, parts);
        }
    }

    /// <summary>
    /// "Fields and data" variant of <see cref="DisplayLine"/> — each value prefixed with its field
    /// name ("Subject …, when …, status …"). Used for the row's accessible name when the
    /// CalendarListShowFieldLabels setting is on.
    /// </summary>
    public string LabeledLine
    {
        get
        {
            var parts = new List<string>
            {
                StringsHelper.Format(Strings.CalendarEvent_LabeledSubject,
                    string.IsNullOrWhiteSpace(Summary) ? Strings.CalendarEvent_LabeledNoTitle : Summary),
                StringsHelper.Format(Strings.CalendarEvent_LabeledWhen, WhenText),
            };
            if (!IsUserCreated)
                parts.Add(StringsHelper.Format(Strings.CalendarEvent_LabeledStatus, StatusName(ResponseStatus)));
            if (!string.IsNullOrWhiteSpace(Location))
                parts.Add(StringsHelper.Format(Strings.CalendarEvent_LabeledLocation, Location));
            var org = !string.IsNullOrWhiteSpace(OrganizerName) ? OrganizerName
                    : !string.IsNullOrWhiteSpace(Organizer) ? Organizer : null;
            if (!IsUserCreated && org != null)
                parts.Add(StringsHelper.Format(Strings.CalendarEvent_LabeledOrganizer, org));
            return string.Join(Strings.CalendarEvent_FieldSeparator, parts);
        }
    }

    /// <summary>
    /// What a response status is called in the list, the Status column and the details pane, in the UI
    /// language. The enum value is what is stored; this is only ever shown.
    /// </summary>
    public static string StatusName(CalendarResponseStatus status) => status switch
    {
        CalendarResponseStatus.Accepted  => Strings.CalendarEvent_StatusAccepted,
        CalendarResponseStatus.Tentative => Strings.CalendarEvent_StatusTentative,
        CalendarResponseStatus.Declined  => Strings.CalendarEvent_StatusDeclined,
        CalendarResponseStatus.Cancelled => Strings.CalendarEvent_StatusCancelled,
        _                                => Strings.CalendarEvent_StatusPending,
    };

    /// <summary>
    /// The composed accessible name for the row, stamped by <see cref="ViewModels.CalendarViewModel"/>
    /// per the CalendarListShowFieldLabels setting (labeled vs data-only). Falls back to
    /// <see cref="DisplayLine"/> when not stamped, so the row is never announced empty.
    /// </summary>
    private string _accessibleName = string.Empty;
    public string AccessibleName
    {
        get => string.IsNullOrEmpty(_accessibleName) ? DisplayLine : _accessibleName;
        set => _accessibleName = value;
    }

    /// <summary>
    /// Column text for the "Calendar" grid column — which calendar this appointment belongs to,
    /// as "AccountLabel: CalendarName" (e.g. "Apple: Family"), the account label alone for events
    /// with no specific calendar (invites), or "Local" for locally-authored appointments, in the UI
    /// language (Calendar_Source* in Strings.resx). Stamped by
    /// <see cref="ViewModels.CalendarViewModel"/>, which has the account labels; empty otherwise.
    /// </summary>
    private string _calendarSourceLabel = string.Empty;
    public string CalendarSourceLabel
    {
        get => _calendarSourceLabel;
        set => _calendarSourceLabel = value;
    }

    /// <summary>Column text for the "When" grid column — a friendly date/time range.</summary>
    public string WhenText
    {
        get
        {
            if (!StartTime.HasValue) return Strings.CalendarEvent_NoDate;
            var start = StartTime.Value;
            var now = DateTime.Now;
            var dayWord = start.Date == now.Date ? Strings.CalendarEvent_WhenToday
                : start.Date == now.Date.AddDays(1) ? Strings.CalendarEvent_WhenTomorrow
                : start.Date == now.Date.AddDays(-1) ? Strings.CalendarEvent_WhenYesterday
                : RegionalDates.ShortWeekdayMonthDay(start);
            if (IsAllDay)
                return StringsHelper.Format(Strings.CalendarEvent_WhenAllDay, dayWord);
            if (EndTime.HasValue && EndTime.Value.TimeOfDay != start.TimeOfDay)
                return StringsHelper.Format(Strings.CalendarEvent_WhenTimeRange, dayWord, start.ToString("t"), EndTime.Value.ToString("t"));
            return StringsHelper.Format(Strings.CalendarEvent_WhenTime, dayWord, start.ToString("t"));
        }
    }

    /// <summary>Column text for the "Status" grid column. Local events show "Appointment".</summary>
    public string StatusText => IsUserCreated ? Strings.CalendarEvent_StatusAppointment : StatusName(ResponseStatus);

    /// <summary>
    /// Multi-line detail block shown in the master/detail Details pane, one field per line.
    /// Read by both sighted users and, verbatim, by a screen reader on the read-only text box.
    /// </summary>
    public string DetailText
    {
        get
        {
            // One field per line; the line breaks are added here because a resource can't hold one.
            var lines = new List<string> { string.IsNullOrWhiteSpace(Summary) ? Strings.CalendarEvent_DetailNoTitle : Summary };

            if (StartTime.HasValue && IsAllDay)
            {
                var day = RegionalDates.LongDate(StartTime.Value);
                lines.Add(EndTime.HasValue && EndTime.Value.Date > StartTime.Value.Date
                    ? StringsHelper.Format(Strings.CalendarEvent_DetailWhenAllDayRange, day, RegionalDates.LongDate(EndTime.Value))
                    : StringsHelper.Format(Strings.CalendarEvent_DetailWhenAllDay, day));
            }
            else if (StartTime.HasValue)
            {
                var from = RegionalDates.LongDateAndTimeShown(StartTime.Value);
                lines.Add(EndTime.HasValue
                    ? StringsHelper.Format(Strings.CalendarEvent_DetailWhenRange, from,
                        EndTime.Value.Date == StartTime.Value.Date
                            ? RegionalDates.ShortTime(EndTime.Value)
                            : RegionalDates.LongDateAndTimeShown(EndTime.Value))
                    : StringsHelper.Format(Strings.CalendarEvent_DetailWhen, from));
            }
            else
            {
                lines.Add(Strings.CalendarEvent_DetailNoDate);
            }

            if (IsRecurring)
            {
                var r = global::QuickMail.Models.RecurrenceRule.Parse(RecurrenceRule);
                if (r != null) lines.Add(StringsHelper.Format(Strings.CalendarEvent_DetailRepeats, r.Describe()));
            }

            if (!string.IsNullOrWhiteSpace(Location))
                lines.Add(StringsHelper.Format(Strings.CalendarEvent_DetailLocation, Location));

            if (!IsUserCreated)
            {
                lines.Add(StringsHelper.Format(Strings.CalendarEvent_DetailStatus, StatusName(ResponseStatus)));
                var org = !string.IsNullOrWhiteSpace(OrganizerName) ? OrganizerName
                        : !string.IsNullOrWhiteSpace(Organizer) ? Organizer : null;
                if (org != null)
                    lines.Add(StringsHelper.Format(Strings.CalendarEvent_DetailOrganizer, org));
            }

            if (HasAttendees)
                lines.Add(StringsHelper.Format(Strings.CalendarEvent_DetailInvited,
                    string.Join(Strings.CalendarEvent_FieldSeparator, Attendees)));

            var text = string.Join('\n', lines);
            if (!string.IsNullOrWhiteSpace(Description))
                text += "\n\n" + Description;
            return text.TrimEnd('\n');
        }
    }
}

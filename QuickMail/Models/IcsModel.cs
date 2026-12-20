using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using QuickMail.Resources;

namespace QuickMail.Models;

/// <summary>
/// Parsed representation of an ICS calendar invite (meeting request).
/// Extracted from text/calendar MIME parts in incoming messages.
/// </summary>
public class IcsModel
{
    public string? Organizer { get; set; }
    public string? OrganizerName { get; set; }
    public string? Summary { get; set; }
    public string? Description { get; set; }
    public string? Location { get; set; }
    public DateTime? StartTime { get; set; }
    public DateTime? EndTime { get; set; }
    public string? Uid { get; set; }
    public string? Sequence { get; set; }
    public string? Method { get; set; } // REQUEST, CANCEL, REPLY, etc.

    /// <summary>True when DTSTART was a date-only value (VALUE=DATE) — an all-day event.
    /// For all-day events <see cref="EndTime"/> keeps the ICS DTEND semantics: EXCLUSIVE
    /// (midnight of the day after the last day), per RFC 5545.</summary>
    public bool IsAllDay { get; set; }

    /// <summary>Raw RRULE value for a recurring series master (e.g. "FREQ=WEEKLY;BYDAY=TU"),
    /// or null for a one-off. Parse with <see cref="RecurrenceRule.Parse"/>.</summary>
    public string? RecurrenceRule { get; set; }

    /// <summary>Raw RECURRENCE-ID value when this VEVENT is an overridden instance of a
    /// recurring series (not the series master). Null for masters and one-offs.</summary>
    public string? RecurrenceId { get; set; }

    /// <summary>The RECURRENCE-ID parsed honoring its TZID, normalized to machine-local
    /// wall-clock like <see cref="ExDates"/> — the start of the series occurrence this
    /// VEVENT replaces. Null for masters, one-offs, and unparseable values.</summary>
    public DateTime? RecurrenceIdTime { get; set; }

    /// <summary>ICS STATUS value (CONFIRMED, TENTATIVE, CANCELLED), or null when absent.</summary>
    public string? Status { get; set; }

    /// <summary>Excluded occurrence starts (EXDATE), normalized to machine-local wall-clock —
    /// the same shape <see cref="CalendarEvent.AddExDate"/> expects. Empty for one-offs and
    /// untouched series.</summary>
    public List<DateTime> ExDates { get; } = [];

    /// <summary>The VEVENT's ATTENDEE properties, in order (issue #866). May include the organizer
    /// — Apple lists the organizer as an accepted attendee; <see cref="ToCalendarEvent"/> drops it.</summary>
    public List<EventAttendee> Attendees { get; } = [];

    /// <summary>
    /// Human-readable summary for screen reader announcement and display.
    /// </summary>
    public string DisplaySummary
    {
        get
        {
            var sb = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(Summary))
                sb.AppendLine(StringsHelper.Format(Strings.EventCard_SummaryEvent, Summary));
            if (!string.IsNullOrWhiteSpace(OrganizerName))
                sb.AppendLine(StringsHelper.Format(Strings.EventCard_SummaryOrganizer, OrganizerName));
            else if (!string.IsNullOrWhiteSpace(Organizer))
                sb.AppendLine(StringsHelper.Format(Strings.EventCard_SummaryOrganizer, Organizer));
            if (StartTime.HasValue)
            {
                // The formats stay here, so a translation can't drop the date from the time.
                var start = StartTime.Value.ToLocalTime().ToString("f", CultureInfo.CurrentCulture);
                sb.AppendLine(EndTime.HasValue
                    ? StringsHelper.Format(Strings.EventCard_SummaryWhenUntil, start,
                          EndTime.Value.ToLocalTime().ToString("t", CultureInfo.CurrentCulture))
                    : StringsHelper.Format(Strings.EventCard_SummaryWhen, start));
            }
            if (!string.IsNullOrWhiteSpace(Location))
                sb.AppendLine(StringsHelper.Format(Strings.EventCard_SummaryLocation, Location));
            if (!string.IsNullOrWhiteSpace(Description))
            {
                sb.AppendLine();
                sb.AppendLine(Description);
            }
            return sb.ToString().TrimEnd();
        }
    }

    /// <summary>
    /// Brief one-line summary for the message list / status bar.
    /// </summary>
    public string BriefSummary
    {
        get
        {
            var title = Summary ?? Strings.Ics_UntitledEvent;
            if (StartTime.HasValue)
                return StringsHelper.Format(Strings.Ics_BriefSummary, title, StartTime.Value.ToLocalTime().ToString("f", CultureInfo.CurrentCulture));
            return title;
        }
    }

    /// <summary>
    /// Parses an ICS file from raw text content. Multi-VEVENT calendars yield the FIRST
    /// meaningful VEVENT (invite emails carry a single VEVENT, so this matters only for
    /// pathological input). Returns null if the content is not a valid meeting request.
    /// </summary>
    public static IcsModel? Parse(string icsContent)
    {
        var events = ParseAllEvents(icsContent);
        return events.Count > 0 ? events[0] : null;
    }

    /// <summary>
    /// Parses EVERY VEVENT in an ICS calendar body — the CalDAV sync path, where one
    /// calendar-data body can carry a recurring series master plus overridden instances
    /// (RECURRENCE-ID). Each VEVENT becomes its own model with the same per-property
    /// handling as <see cref="Parse"/> (TZID-aware date-times, escaping, folding), plus
    /// RRULE / EXDATE / RECURRENCE-ID / STATUS / all-day capture. The VCALENDAR-level
    /// METHOD is applied to every event that did not carry its own. Events with neither
    /// a start time nor a summary are dropped. Never throws; malformed input yields [].
    /// </summary>
    public static List<IcsModel> ParseAllEvents(string icsContent)
    {
        var result = new List<IcsModel>();
        if (string.IsNullOrWhiteSpace(icsContent)) return result;

        try
        {
            var lines = UnfoldLines(icsContent);
            string? calendarMethod = null;
            IcsModel? current = null;
            // Depth of sub-components (VALARM) inside the current VEVENT. Their properties are the
            // alarm's, not the event's: a Google export's "DESCRIPTION:This is an event reminder"
            // must not replace the appointment's own description.
            var nestedDepth = 0;

            void FlushCurrent()
            {
                // Only keep meaningful events (same criterion Parse always used).
                if (current != null &&
                    (current.StartTime.HasValue || !string.IsNullOrWhiteSpace(current.Summary)))
                    result.Add(current);
                current = null;
            }

            foreach (var rawLine in lines)
            {
                var line = rawLine.Trim();
                if (string.IsNullOrEmpty(line)) continue;

                if (line.StartsWith("BEGIN:VEVENT", StringComparison.OrdinalIgnoreCase))
                {
                    FlushCurrent(); // defensive: unterminated previous VEVENT
                    current = new IcsModel();
                    nestedDepth = 0;
                    continue;
                }
                if (line.StartsWith("END:VEVENT", StringComparison.OrdinalIgnoreCase))
                {
                    FlushCurrent();
                    nestedDepth = 0;
                    continue;
                }
                if (current != null && line.StartsWith("BEGIN:", StringComparison.OrdinalIgnoreCase))
                {
                    nestedDepth++;
                    continue;
                }
                if (current != null && nestedDepth > 0)
                {
                    if (line.StartsWith("END:", StringComparison.OrdinalIgnoreCase))
                        nestedDepth--;
                    continue;
                }
                if (current == null)
                {
                    // METHOD is at the VCALENDAR level, not inside VEVENT
                    if (line.StartsWith("METHOD:", StringComparison.OrdinalIgnoreCase))
                        calendarMethod = line[7..];
                    continue;
                }

                ParseVEventLine(current, line);
            }
            FlushCurrent(); // defensive: truncated input missing END:VEVENT

            foreach (var evt in result)
                evt.Method ??= calendarMethod;

            return result;
        }
        catch
        {
            return [];
        }
    }

    /// <summary>Applies one unfolded content line to the VEVENT being built.</summary>
    private static void ParseVEventLine(IcsModel model, string line)
    {
        // The name part ends at the first colon outside a quoted parameter value: a CN such as
        // "Team: Ops" carries a colon of its own, and splitting there read the rest of the
        // parameters back as the address.
        var colonIdx = IndexOutsideQuotes(line, ':');
        if (colonIdx < 0) return;

        var prop = line[..colonIdx];
        var value = line[(colonIdx + 1)..];

        // Handle property parameters (e.g. "DTSTART;TZID=America/Chicago:20260101T120000")
        var semicolonIdx = IndexOutsideQuotes(prop, ';');
        var propName = semicolonIdx >= 0 ? prop[..semicolonIdx] : prop;

        switch (propName.ToUpperInvariant())
        {
            case "ORGANIZER":
                model.OrganizerName = ExtractCnParam(prop);
                model.Organizer = CalendarUserAddress(prop, value);
                if (string.IsNullOrWhiteSpace(model.OrganizerName))
                    model.OrganizerName = model.Organizer;
                break;
            case "ATTENDEE":
                var attendeeEmail = CalendarUserAddress(prop, value);
                if (!string.IsNullOrWhiteSpace(attendeeEmail)
                    && !model.Attendees.Any(a => a.IsSameAddress(attendeeEmail)))
                    model.Attendees.Add(new EventAttendee
                    {
                        Email = attendeeEmail,
                        Name = ExtractCnParam(prop)?.Trim() ?? string.Empty,
                        Response = ParsePartStat(ExtractParam(prop, "PARTSTAT")),
                        Kind = KindOf(ExtractParam(prop, "CUTYPE"), ExtractParam(prop, "ROLE")),
                    });
                break;
            case "SUMMARY":
                model.Summary = UnescapeIcsText(value);
                break;
            case "DESCRIPTION":
                model.Description = UnescapeIcsText(value);
                break;
            case "LOCATION":
                model.Location = UnescapeIcsText(value);
                break;
            case "DTSTART":
                model.StartTime = ParseIcsDateTime(value, ExtractTzidParam(prop));
                model.IsAllDay = IsDateOnly(prop, value);
                break;
            case "DTEND":
                model.EndTime = ParseIcsDateTime(value, ExtractTzidParam(prop));
                break;
            case "UID":
                model.Uid = value;
                break;
            case "SEQUENCE":
                model.Sequence = value;
                break;
            case "METHOD":
                model.Method = value;
                break;
            case "RRULE":
                model.RecurrenceRule = value;
                break;
            case "RECURRENCE-ID":
                model.RecurrenceId = value;
                var rid = ParseIcsDateTime(value, ExtractTzidParam(prop));
                model.RecurrenceIdTime = rid.HasValue && rid.Value.Kind == DateTimeKind.Utc
                    ? rid.Value.ToLocalTime()
                    : rid;
                break;
            case "STATUS":
                model.Status = value.Trim();
                break;
            case "EXDATE":
                // EXDATE can carry multiple comma-separated values, each honoring the
                // property's TZID. Normalize to machine-local wall-clock, matching what
                // CalendarEvent.AddExDate stores and RecurrenceExpander compares against.
                var tzid = ExtractTzidParam(prop);
                foreach (var part in value.Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    var parsed = ParseIcsDateTime(part.Trim(), tzid);
                    if (parsed.HasValue)
                        model.ExDates.Add(parsed.Value.Kind == DateTimeKind.Utc
                            ? parsed.Value.ToLocalTime()
                            : parsed.Value);
                }
                break;
        }
    }

    /// <summary>True when a DTSTART property is date-only: explicit VALUE=DATE parameter,
    /// or a bare 8-digit yyyyMMdd value.</summary>
    private static bool IsDateOnly(string propWithParams, string value)
    {
        foreach (var part in propWithParams.Split(';'))
            if (string.Equals(part.Trim(), "VALUE=DATE", StringComparison.OrdinalIgnoreCase))
                return true;
        return value.Trim().Length == 8;
    }

    /// <summary>
    /// Generates an ICS reply (accept/decline/tentative) for sending back to the organizer.
    /// </summary>
    public string GenerateReply(string attendeeEmail, string attendeeName, string partStat)
    {
        var now = DateTime.UtcNow;
        var sb = new StringBuilder();
        sb.AppendLine("BEGIN:VCALENDAR");
        sb.AppendLine("VERSION:2.0");
        sb.AppendLine("PRODID:-//QuickMail//EN");
        sb.AppendLine("METHOD:REPLY");
        sb.AppendLine("BEGIN:VEVENT");
        if (!string.IsNullOrWhiteSpace(Uid))
            sb.AppendLine($"UID:{Uid}");
        if (StartTime.HasValue)
            sb.AppendLine($"DTSTART:{StartTime.Value.ToUniversalTime():yyyyMMddTHHmmssZ}");
        if (EndTime.HasValue)
            sb.AppendLine($"DTEND:{EndTime.Value.ToUniversalTime():yyyyMMddTHHmmssZ}");
        if (!string.IsNullOrWhiteSpace(Summary))
            sb.AppendLine($"SUMMARY:{EscapeIcsText(Summary)}");
        if (!string.IsNullOrWhiteSpace(Organizer))
            sb.AppendLine($"ORGANIZER:{Organizer}");
        sb.AppendLine($"DTSTAMP:{now:yyyyMMddTHHmmssZ}");
        sb.AppendLine($"ATTENDEE;CN={EscapeIcsText(attendeeName)};PARTSTAT={partStat}:mailto:{attendeeEmail}");
        sb.AppendLine("END:VEVENT");
        sb.AppendLine("END:VCALENDAR");
        return sb.ToString();
    }

    /// <summary>
    /// Serializes a calendar event to a standalone .ics VCALENDAR body. All-day events use DATE
    /// values; timed events use UTC; a recurrence rule is carried through as RRULE.
    /// <paramref name="includeMethod"/> controls the <c>METHOD:PUBLISH</c> property: true (the
    /// default) for a file exported to disk / imported elsewhere; false for a CalDAV PUT, because
    /// RFC 4791 §4.1 says a stored calendar object resource must NOT contain a METHOD (iCloud and
    /// other CalDAV servers can reject a PUT that carries one).
    /// </summary>
    public static string ExportEvent(CalendarEvent evt, bool includeMethod = true)
    {
        var sb = new StringBuilder();
        sb.AppendLine("BEGIN:VCALENDAR");
        sb.AppendLine("VERSION:2.0");
        sb.AppendLine("PRODID:-//QuickMail//EN");
        if (includeMethod)
            sb.AppendLine("METHOD:PUBLISH");
        AppendEvent(sb, evt);
        sb.AppendLine("END:VCALENDAR");
        return sb.ToString();
    }

    /// <summary>
    /// Builds an iMIP scheduling message (RFC 6047 / RFC 5546) for the people invited to
    /// <paramref name="evt"/>, which QuickMail emails itself when the calendar server does not
    /// (issue #866). <paramref name="method"/> is <c>REQUEST</c> for a new or updated invitation
    /// and <c>CANCEL</c> to withdraw it. A CANCEL names only <paramref name="recipients"/> — the
    /// people it is going to — and a REQUEST lists everyone invited, as every attendee's copy of
    /// the meeting should. <paramref name="wholeEvent"/> marks a CANCEL of the meeting itself with
    /// <c>STATUS:CANCELLED</c>; uninviting some people from a meeting that goes ahead must not
    /// carry it (RFC 5546 §3.2.5).
    /// </summary>
    public static string ExportScheduling(CalendarEvent evt, string method, IReadOnlyList<EventAttendee> recipients,
                                          bool wholeEvent = false)
    {
        var cancel = string.Equals(method, "CANCEL", StringComparison.OrdinalIgnoreCase);
        var sb = new StringBuilder();
        sb.AppendLine("BEGIN:VCALENDAR");
        sb.AppendLine("VERSION:2.0");
        sb.AppendLine("PRODID:-//QuickMail//EN");
        sb.AppendLine($"METHOD:{(cancel ? "CANCEL" : "REQUEST")}");
        AppendEvent(sb, evt, cancel ? recipients : evt.Attendees, cancelling: cancel, eventCancelled: cancel && wholeEvent);
        sb.AppendLine("END:VCALENDAR");
        return sb.ToString();
    }

    /// <summary>The next SEQUENCE after <paramref name="sequence"/> (an absent or unreadable one
    /// counts as 0), as an organizer bumps it for every change attendees must see (RFC 5546 §2.1.4).</summary>
    public static string NextSequence(string? sequence)
        => (int.TryParse(sequence, System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out var n) && n >= 0 ? n + 1 : 1)
            .ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// Serializes several events into one VCALENDAR: the Local Calendar in a settings file (issue
    /// #507). Read back by <see cref="Services.CalendarIcsImporter"/>, which updates an appointment
    /// with the same UID rather than duplicating it.
    /// </summary>
    public static string ExportCalendar(IEnumerable<CalendarEvent> events)
    {
        var sb = new StringBuilder();
        sb.AppendLine("BEGIN:VCALENDAR");
        sb.AppendLine("VERSION:2.0");
        sb.AppendLine("PRODID:-//QuickMail//EN");
        sb.AppendLine("METHOD:PUBLISH");
        foreach (var evt in events)
            AppendEvent(sb, evt);
        sb.AppendLine("END:VCALENDAR");
        return sb.ToString();
    }

    private static void AppendEvent(StringBuilder sb, CalendarEvent evt,
                                    IReadOnlyList<EventAttendee>? attendees = null,
                                    bool cancelling = false, bool eventCancelled = false)
    {
        attendees ??= evt.Attendees;
        sb.AppendLine("BEGIN:VEVENT");
        sb.AppendLine($"UID:{(string.IsNullOrWhiteSpace(evt.Uid) ? Guid.NewGuid().ToString("N") : evt.Uid)}");
        sb.AppendLine($"DTSTAMP:{DateTime.UtcNow:yyyyMMdd'T'HHmmss'Z'}");
        if (!string.IsNullOrWhiteSpace(evt.Sequence)
            && int.TryParse(evt.Sequence, System.Globalization.NumberStyles.Integer,
                            System.Globalization.CultureInfo.InvariantCulture, out var sequence))
            sb.AppendLine($"SEQUENCE:{sequence.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
        if (eventCancelled)
            sb.AppendLine("STATUS:CANCELLED");

        // A meeting: who sends it and who it goes to. Only when someone is invited — an
        // ORGANIZER on an appointment with no attendees would turn it into a meeting of one, which
        // some servers then try to schedule.
        if (attendees.Count > 0 && !string.IsNullOrWhiteSpace(evt.Organizer))
        {
            AppendFolded(sb, $"ORGANIZER{CnParam(evt.OrganizerName)}:mailto:{evt.Organizer.Trim()}");
            foreach (var a in attendees)
                AppendFolded(sb, $"ATTENDEE{CnParam(a.Name)}"
                                 + (a.IsResource ? ";CUTYPE=ROOM;ROLE=NON-PARTICIPANT"
                                    : a.Kind == AttendeeKind.Optional ? ";CUTYPE=INDIVIDUAL;ROLE=OPT-PARTICIPANT"
                                    : ";CUTYPE=INDIVIDUAL;ROLE=REQ-PARTICIPANT")
                                 + $";PARTSTAT={PartStatOf(a.Response)}"
                                 + (a.Response == AttendeeResponse.NoReply && !cancelling ? ";RSVP=TRUE" : string.Empty)
                                 + $":mailto:{a.Email.Trim()}");
        }

        if (evt.StartTime.HasValue)
        {
            if (evt.IsAllDay)
            {
                // All-day: DATE values; DTEND is exclusive per RFC 5545, so day after the last day.
                var startDay = evt.StartTime.Value.Date;
                var endDayExclusive = (evt.EndTime ?? evt.StartTime.Value).Date.AddDays(1);
                sb.AppendLine($"DTSTART;VALUE=DATE:{startDay:yyyyMMdd}");
                sb.AppendLine($"DTEND;VALUE=DATE:{endDayExclusive:yyyyMMdd}");
            }
            else
            {
                sb.AppendLine($"DTSTART:{evt.StartTime.Value.ToUniversalTime():yyyyMMdd'T'HHmmss'Z'}");
                if (evt.EndTime.HasValue)
                    sb.AppendLine($"DTEND:{evt.EndTime.Value.ToUniversalTime():yyyyMMdd'T'HHmmss'Z'}");
            }
        }

        if (!string.IsNullOrWhiteSpace(evt.RecurrenceRule))
        {
            sb.AppendLine($"RRULE:{evt.RecurrenceRule}");
            // Deleted occurrences, in DTSTART's value type (RFC 5545): a date for an all-day series,
            // whose occurrences are days; otherwise the local wall-clock start written as UTC, which
            // the parser turns back into the same local time.
            foreach (var exDate in evt.GetExDates())
                sb.AppendLine(evt.IsAllDay
                    ? $"EXDATE;VALUE=DATE:{exDate:yyyyMMdd}"
                    : $"EXDATE:{DateTime.SpecifyKind(exDate, DateTimeKind.Local).ToUniversalTime():yyyyMMdd'T'HHmmss'Z'}");
        }
        if (!string.IsNullOrWhiteSpace(evt.Summary))
            sb.AppendLine($"SUMMARY:{EscapeIcsText(evt.Summary)}");
        else if (attendees.Count > 0)
            sb.AppendLine("SUMMARY:"); // RFC 5546 requires a SUMMARY on a REQUEST, even an empty one
        if (!string.IsNullOrWhiteSpace(evt.Location))
            sb.AppendLine($"LOCATION:{EscapeIcsText(evt.Location)}");
        if (!string.IsNullOrWhiteSpace(evt.Description))
            sb.AppendLine($"DESCRIPTION:{EscapeIcsText(evt.Description)}");

        sb.AppendLine("END:VEVENT");
    }

    /// <summary>
    /// Converts this parsed VEVENT to a calendar row for <paramref name="accountId"/> — the one
    /// copy of the ICS → <see cref="CalendarEvent"/> mapping, shared by CalDAV sync and .ics
    /// import (issue #762). Carries times, text fields, RRULE and EXDATE. The caller owns
    /// identity and tagging: a missing UID is left empty, and <see cref="CalendarEvent.IsGraph"/>,
    /// calendar and resource tags are not set.
    /// </summary>
    public CalendarEvent ToCalendarEvent(Guid accountId)
    {
        long? startTicks, endTicks;
        if (IsAllDay)
        {
            // ICS all-day: date values with an EXCLUSIVE DTEND. Re-anchor at LOCAL midnight /
            // 23:59:59 of the last day, matching Graph, Google, and locally-authored all-day rows.
            var startDay = StartTime?.Date;
            var endDay   = EndTime?.Date.AddDays(-1) ?? startDay;
            if (endDay.HasValue && startDay.HasValue && endDay.Value < startDay.Value)
                endDay = startDay;
            startTicks = startDay.HasValue
                ? DateTime.SpecifyKind(startDay.Value, DateTimeKind.Local).ToUniversalTime().Ticks
                : null;
            endTicks = endDay.HasValue
                ? DateTime.SpecifyKind(endDay.Value.AddDays(1).AddSeconds(-1), DateTimeKind.Local).ToUniversalTime().Ticks
                : null;
        }
        else
        {
            // Start/end are Kind-carrying (Utc for Z stamps, Local otherwise); ToUniversalTime
            // handles both.
            startTicks = StartTime?.ToUniversalTime().Ticks;
            endTicks   = EndTime?.ToUniversalTime().Ticks;
        }

        var evt = new CalendarEvent
        {
            Uid             = Uid?.Trim() ?? string.Empty,
            AccountId       = accountId,
            Summary         = Summary?.Trim() ?? string.Empty,
            Description     = Description?.Trim() ?? string.Empty,
            Location        = Location?.Trim() ?? string.Empty,
            Organizer       = Organizer?.Trim() ?? string.Empty,
            OrganizerName   = OrganizerName?.Trim() ?? string.Empty,
            StartTimeTicks  = startTicks,
            EndTimeTicks    = endTicks,
            IsAllDay        = IsAllDay,
            ResponseStatus  = CalendarResponseStatus.Accepted,
            SourceMessageId = string.Empty,
            SourceFolder    = string.Empty,
            Sequence        = Sequence,
            RecurrenceRule  = string.IsNullOrWhiteSpace(RecurrenceRule) ? null : RecurrenceRule,
        };
        foreach (var exDate in ExDates)
            evt.AddExDate(exDate);
        // The organizer is not one of the people it invited, even where the server lists them.
        evt.Attendees = Attendees.Where(a => !a.IsSameAddress(Organizer)).ToList();
        return evt;
    }

    // ── Parsing helpers ────────────────────────────────────────────────────────

    /// <summary>ICS lines can be folded (continued on next line with a leading space/tab).</summary>
    private static List<string> UnfoldLines(string content)
    {
        var result = new List<string>();
        var current = new StringBuilder();
        foreach (var line in content.Split('\n'))
        {
            var trimmed = line.TrimEnd('\r');
            if (trimmed.Length > 0 && (trimmed[0] == ' ' || trimmed[0] == '\t'))
            {
                // Continuation of previous line
                current.Append(trimmed[1..]);
            }
            else
            {
                if (current.Length > 0)
                    result.Add(current.ToString());
                current.Clear();
                current.Append(trimmed);
            }
        }
        if (current.Length > 0)
            result.Add(current.ToString());
        return result;
    }

    /// <summary>Extracts the CN parameter from a property like "ORGANIZER;CN=John Doe:mailto:john@example.com".</summary>
    private static string? ExtractCnParam(string prop)
    {
        var cn = ExtractParam(prop, "CN");
        return string.IsNullOrEmpty(cn) ? null : cn;
    }

    /// <summary>
    /// The value of one named parameter (e.g. PARTSTAT) in a property's name part, or null.
    /// Parameters are separated by semicolons outside quotes, and a quoted value keeps whatever
    /// it quotes: "Doe; Jane" is one name, not "Doe".
    /// </summary>
    private static string? ExtractParam(string prop, string name)
    {
        var start = IndexOutsideQuotes(prop, ';');
        while (start >= 0)
        {
            var rest = prop[(start + 1)..];
            var end = IndexOutsideQuotes(rest, ';');
            var part = end < 0 ? rest : rest[..end];
            var eq = part.IndexOf('=');
            if (eq > 0 && string.Equals(part[..eq].Trim(), name, StringComparison.OrdinalIgnoreCase))
                return part[(eq + 1)..].Trim().Trim('"');
            start = end < 0 ? -1 : start + 1 + end;
        }
        return null;
    }

    /// <summary>The first <paramref name="c"/> in <paramref name="text"/> outside double quotes, or -1.</summary>
    private static int IndexOutsideQuotes(string text, char c)
    {
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '"') quoted = !quoted;
            else if (text[i] == c && !quoted) return i;
        }
        return -1;
    }

    /// <summary>
    /// The email address of an ORGANIZER or ATTENDEE: its <c>mailto:</c> value, else its
    /// <c>EMAIL</c> parameter (servers in Apple's family can name a calendar user by a
    /// <c>urn:uuid:</c> or a principal path), else a bare address. Null when none of those is an
    /// address, so a URN is never stored, shown, or written back as one.
    /// </summary>
    private static string? CalendarUserAddress(string prop, string value)
    {
        var v = value.Trim();
        if (v.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
            return v[7..].Trim();
        var email = ExtractParam(prop, "EMAIL");
        if (!string.IsNullOrWhiteSpace(email)) return email.Trim();
        return v.Contains('@') && !v.Contains(':') ? v : null;
    }

    /// <summary>A room or resource (CUTYPE), an optional guest (ROLE), or else a required one.</summary>
    private static AttendeeKind KindOf(string? cuType, string? role)
        => cuType?.ToUpperInvariant() is "ROOM" or "RESOURCE"
            ? AttendeeKind.Resource
            : role?.ToUpperInvariant() is "OPT-PARTICIPANT" or "NON-PARTICIPANT"
                ? AttendeeKind.Optional
                : AttendeeKind.Required;

    private static AttendeeResponse ParsePartStat(string? partStat) => partStat?.ToUpperInvariant() switch
    {
        "ACCEPTED"  => AttendeeResponse.Accepted,
        "TENTATIVE" => AttendeeResponse.Tentative,
        "DECLINED"  => AttendeeResponse.Declined,
        _           => AttendeeResponse.NoReply,
    };

    private static string PartStatOf(AttendeeResponse response) => response switch
    {
        AttendeeResponse.Accepted  => "ACCEPTED",
        AttendeeResponse.Tentative => "TENTATIVE",
        AttendeeResponse.Declined  => "DECLINED",
        _                          => "NEEDS-ACTION",
    };

    /// <summary>
    /// <c>;CN="name"</c>, or nothing for a blank name. Always quoted, because a name with a comma,
    /// semicolon or colon in it must be (RFC 5545 §3.2), and a quote cannot appear inside one.
    /// </summary>
    private static string CnParam(string? name)
    {
        var clean = name?.Replace("\"", string.Empty).Replace("\r", string.Empty).Replace("\n", string.Empty).Trim();
        return string.IsNullOrEmpty(clean) ? string.Empty : $";CN=\"{clean}\"";
    }

    /// <summary>
    /// Appends a content line folded at 75 octets (RFC 5545 §3.1): continuation lines start with a
    /// single space, and a UTF-8 sequence is never split. ATTENDEE lines with a name and an
    /// address routinely pass 75, and strict servers reject unfolded ones.
    /// </summary>
    internal static void AppendFolded(StringBuilder sb, string line)
    {
        const int limit = 75;
        var octets = 0;
        var first = true;
        var current = new StringBuilder();
        var i = 0;
        while (i < line.Length)
        {
            // One whole code point at a time, so a surrogate pair stays together.
            var len = char.IsHighSurrogate(line[i]) && i + 1 < line.Length ? 2 : 1;
            var size = Encoding.UTF8.GetByteCount(line.AsSpan(i, len));
            var room = first ? limit : limit - 1; // a continuation line spends one octet on its space
            if (octets + size > room)
            {
                sb.Append(first ? string.Empty : " ").AppendLine(current.ToString());
                current.Clear();
                octets = 0;
                first = false;
            }
            current.Append(line, i, len);
            octets += size;
            i += len;
        }
        sb.Append(first ? string.Empty : " ").AppendLine(current.ToString());
    }

    /// <summary>
    /// Parses an ICS datetime value, honoring a TZID parameter when present. A value ending in
    /// 'Z' is UTC. A value with a resolvable <paramref name="tzid"/> is interpreted in that zone
    /// and converted to machine-local time, so a 10:00 Eastern meeting displays correctly for a
    /// Pacific user. A value with no TZID (or an unresolvable one) falls back to the historical
    /// behavior: treated as machine-local time.
    /// </summary>
    private static DateTime? ParseIcsDateTime(string value, string? tzid = null)
    {
        // Formats: 20260101T120000Z, 20260101T120000, 20260101
        value = value.Trim();
        if (value.Length >= 15 && value[8] == 'T')
        {
            var isUtc = value.EndsWith('Z');
            var datePart = value[..8];
            var timePart = value.Substring(9, 6);

            if (isUtc)
            {
                if (DateTime.TryParseExact($"{datePart}{timePart}", "yyyyMMddHHmmss",
                        System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal,
                        out var utc))
                    return utc;
                return null;
            }

            if (DateTime.TryParseExact($"{datePart}{timePart}", "yyyyMMddHHmmss",
                    System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None,
                    out var naive))
            {
                // TZID present and resolvable: the naive time is wall-clock in that zone.
                // .NET resolves both IANA ids ("America/New_York") and Windows ids
                // ("Eastern Standard Time") on Windows 10+ via ICU.
                if (!string.IsNullOrWhiteSpace(tzid)
                    && TimeZoneInfo.TryFindSystemTimeZoneById(tzid, out var zone))
                {
                    var utcTime = TimeZoneInfo.ConvertTimeToUtc(
                        DateTime.SpecifyKind(naive, DateTimeKind.Unspecified), zone);
                    return utcTime.ToLocalTime();
                }
                // No/unknown TZID: historical behavior — assume machine-local.
                return DateTime.SpecifyKind(naive, DateTimeKind.Local);
            }
        }
        if (value.Length >= 8 && DateTime.TryParseExact(value[..8], "yyyyMMdd",
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeLocal,
                out var dateOnly))
            return dateOnly;
        return null;
    }

    /// <summary>
    /// Extracts the TZID parameter from a property name with parameters, e.g.
    /// "DTSTART;TZID=America/Chicago" or "DTSTART;VALUE=DATE-TIME;TZID=\"Europe/Paris\"".
    /// Returns null when absent. Quotes are stripped.
    /// </summary>
    internal static string? ExtractTzidParam(string propWithParams)
    {
        foreach (var part in propWithParams.Split(';'))
        {
            var trimmed = part.Trim();
            if (trimmed.StartsWith("TZID=", StringComparison.OrdinalIgnoreCase))
            {
                var v = trimmed[5..].Trim().Trim('"');
                return v.Length > 0 ? v : null;
            }
        }
        return null;
    }

    private static string UnescapeIcsText(string text)
    {
        return text
            .Replace("\\n", "\n")
            .Replace("\\N", "\n")
            .Replace("\\,", ",")
            .Replace("\\;", ";")
            .Replace("\\\\", "\\");
    }

    private static string EscapeIcsText(string text)
    {
        return text
            .Replace("\\", "\\\\")
            .Replace(",", "\\,")
            .Replace(";", "\\;")
            .Replace("\r\n", "\\n")
            .Replace("\n", "\\n");
    }
}

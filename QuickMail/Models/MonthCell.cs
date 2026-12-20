using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using QuickMail.Resources;

namespace QuickMail.Models;

/// <summary>
/// One day cell in the calendar's Month grid. Immutable snapshot built by the ViewModel:
/// the date, that day's events, and the spoken/visual labels.
/// </summary>
public sealed class MonthCell
{
    public DateTime Date { get; }

    /// <summary>True when the cell belongs to the displayed month (not a leading/trailing pad day).</summary>
    public bool IsInMonth { get; }

    public IReadOnlyList<CalendarEvent> DayEvents { get; }

    public int EventCount => DayEvents.Count;

    /// <summary>Visual cell text, e.g. "9" or "9 •2" when the day has 2 events.</summary>
    public string CellText => EventCount == 0 ? Date.Day.ToString() : $"{Date.Day} •{EventCount}";

    /// <summary>
    /// Spoken name, e.g. "Tuesday June 9, 3 events" (adds "today" and the month for pad days).
    /// </summary>
    public string AccessibleName
    {
        get
        {
            var day = StringsHelper.Format(Strings.MonthCell_Day, Date.ToString("dddd"), Helpers.RegionalDates.MonthDay(Date));
            var events = EventCount == 0 ? Strings.MonthCell_NoEvents
                : StringsHelper.Count(EventCount, Strings.MonthCell_Events_One, Strings.MonthCell_Events_Other);
            return StringsHelper.Format(Date == DateTime.Today ? Strings.MonthCell_NameToday : Strings.MonthCell_Name, day, events);
        }
    }

    /// <summary>Details-pane text: the day's events, one per line.</summary>
    public string DayDetail
    {
        get
        {
            // The date and each event on a line of its own; a resource can't hold a line break.
            if (EventCount == 0)
                return Helpers.RegionalDates.LongDate(Date) + "\n" + Strings.MonthCell_DetailNoEvents;
            var sb = new StringBuilder(Helpers.RegionalDates.LongDate(Date));
            foreach (var e in DayEvents.OrderBy(e => e.StartTimeTicks ?? long.MaxValue))
                sb.Append('\n').Append(e.DisplayLine);
            return sb.ToString();
        }
    }

    public MonthCell(DateTime date, int displayedMonth, IReadOnlyList<CalendarEvent> dayEvents)
    {
        Date = date.Date;
        IsInMonth = date.Month == displayedMonth;
        DayEvents = dayEvents;
    }

    /// <summary>
    /// Selector-bound items are announced via ToString (see the accessibility checklist) —
    /// must match <see cref="AccessibleName"/>.
    /// </summary>
    public override string ToString() => AccessibleName;
}

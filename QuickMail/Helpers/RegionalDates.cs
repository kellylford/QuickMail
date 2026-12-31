using System;
using System.Globalization;
using System.Text;

namespace QuickMail.Helpers;

/// <summary>
/// Dates and times shown to the user, in the user's Windows regional format (#1110).
/// </summary>
/// <remarks>
/// <para>Every method formats with the culture it is given, and with
/// <see cref="CultureInfo.CurrentCulture"/> when given none. On Windows, .NET builds the current
/// culture from the user's "Regional format" with user overrides on, so a short date pattern the
/// user has customized in Windows' settings is what <c>"d"</c> produces. It is read when QuickMail
/// starts: a change to the region while QuickMail runs shows the next time it starts.</para>
/// <para>Never write a fixed pattern such as <c>"M/d/yyyy"</c> or <c>"dddd, MMMM d, yyyy"</c> for
/// text a person reads: the order of day and month is the user's choice, and those patterns put the
/// month first for everyone. A WPF binding's <c>StringFormat</c> is no better, since it formats in
/// the element's Language (en-US unless the app overrides it), not the user's culture: format in
/// code with these helpers and bind the string.</para>
/// <para>In a custom pattern a lone <c>t</c> is the first letter of AM/PM, not the short time, so
/// <c>"dddd 'at' t"</c> reads "at P". Use <see cref="LongDateAndTime"/> rather than writing one.</para>
/// <para>Protocol and storage formats (IMAP search, ICS, file names, logs) are not display text and
/// stay invariant.</para>
/// </remarks>
public static class RegionalDates
{
    private static CultureInfo Use(CultureInfo? culture) => culture ?? CultureInfo.CurrentCulture;

    /// <summary>The short date: "26/11/2026" in Australia, "11/26/2026" in the US.</summary>
    public static string ShortDate(DateTime value, CultureInfo? culture = null) =>
        value.ToString("d", Use(culture));

    /// <summary>The short time: "2:04 pm" in Australia, "2:04 PM" in the US, "14:04" in Germany.</summary>
    public static string ShortTime(DateTime value, CultureInfo? culture = null) =>
        value.ToString("t", Use(culture));

    /// <summary>The long time, with seconds: "2:04:09 pm" in Australia, "2:04:09 PM" in the US, "14:04:09" in Germany.</summary>
    public static string LongTime(DateTime value, CultureInfo? culture = null) =>
        value.ToString("T", Use(culture));

    /// <summary>The long date:"Thursday, 26 November 2026" in Australia, "Thursday, November 26, 2026" in the US.</summary>
    public static string LongDate(DateTime value, CultureInfo? culture = null) =>
        value.ToString("D", Use(culture));

    /// <summary>
    /// The long date and the short time joined by the English "at", for text that leaves QuickMail
    /// (an invitation's subject and body), which stays English whatever the UI language (#1313).
    /// Text shown in QuickMail uses <see cref="LongDateAndTimeShown"/>.
    /// </summary>
    public static string LongDateAndTime(DateTime value, CultureInfo? culture = null) =>
        LongDate(value, culture) + " at " + ShortTime(value, culture);

    /// <summary>The long date and the short time joined by "at" in the UI language.</summary>
    public static string LongDateAndTimeShown(DateTime value, CultureInfo? culture = null) =>
        DateAtTimeShown(LongDate(value, culture), ShortTime(value, culture));

    /// <summary>A date and a time, already formatted, joined by "at" in the UI language.</summary>
    public static string DateAtTimeShown(string date, string time) =>
        Resources.StringsHelper.Format(Resources.Strings.RegionalDates_DateAtTime, date, time);

    /// <summary>Month and day: "26 November" in Australia, "November 26" in the US.</summary>
    public static string MonthDay(DateTime value, CultureInfo? culture = null) =>
        value.ToString("M", Use(culture));

    /// <summary>Month and year: "November 2026" in both Australia and the US.</summary>
    public static string YearMonth(DateTime value, CultureInfo? culture = null) =>
        value.ToString("Y", Use(culture));

    /// <summary>
    /// A short weekday with the culture's month and day, the month abbreviated: "Thu, 26 Nov" in
    /// Australia, "Thu, Nov 26" in the US. There is no standard pattern for this, so it is built from
    /// the culture's own month-day pattern.
    /// </summary>
    public static string ShortWeekdayMonthDay(DateTime value, CultureInfo? culture = null)
    {
        var c = Use(culture);
        return value.ToString("ddd, " + AbbreviateMonth(c.DateTimeFormat.MonthDayPattern), c);
    }

    /// <summary>
    /// <paramref name="pattern"/> with each full month name (MMMM) made abbreviated (MMM), leaving
    /// quoted and escaped literals alone.
    /// </summary>
    internal static string AbbreviateMonth(string pattern)
    {
        var sb = new StringBuilder(pattern.Length);
        char? quote = null;
        for (var i = 0; i < pattern.Length; i++)
        {
            var ch = pattern[i];
            if (quote != null)
            {
                sb.Append(ch);
                if (ch == quote) quote = null;
                continue;
            }
            if (ch == '\\' && i + 1 < pattern.Length)
            {
                sb.Append(ch).Append(pattern[++i]);
                continue;
            }
            if (ch is '\'' or '"')
            {
                quote = ch;
                sb.Append(ch);
                continue;
            }
            if (ch == 'M' && string.CompareOrdinal(pattern, i, "MMMM", 0, 4) == 0)
            {
                var run = 4;
                while (i + run < pattern.Length && pattern[i + run] == 'M') run++;
                sb.Append("MMM");
                i += run - 1;
                continue;
            }
            sb.Append(ch);
        }
        return sb.ToString();
    }
}

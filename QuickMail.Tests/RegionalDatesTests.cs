using System;
using System.Globalization;
using System.Text.RegularExpressions;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Services;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Dates shown to the user follow the user's regional format (#1110): the message list read
/// 11/26/2026 to someone in Australia, whose dates are 26/11/2026, because it used a fixed
/// "M/d/yyyy".
/// <para>The cultures are fixed (<see cref="CultureInfo.GetCultureInfo(string)"/>, which carries no
/// user overrides), so the results do not depend on the machine. The patterns allow for what
/// differs between ICU versions (a two- or four-digit year, a leading zero on the month, the space
/// before AM/PM being a narrow no-break space) but never for the order of day and month.</para>
/// </summary>
public class RegionalDatesTests
{
    private static readonly CultureInfo Australia = CultureInfo.GetCultureInfo("en-AU");
    private static readonly CultureInfo UnitedStates = CultureInfo.GetCultureInfo("en-US");
    private static readonly CultureInfo Germany = CultureInfo.GetCultureInfo("de-DE");

    // Thursday, 26 November 2026, 2:04 in the afternoon, local time.
    private static readonly DateTime Afternoon = new(2026, 11, 26, 14, 4, 0, DateTimeKind.Local);
    private static DateTimeOffset AfternoonOffset => new(Afternoon);
    private static DateTimeOffset SameDayEvening => new(Afternoon.Date.AddHours(20));
    private static DateTimeOffset NextWeek => new(Afternoon.AddDays(7));

    // ── The message list (MailMessageSummary.DateDisplay) ───────────────────────

    [Theory]
    [InlineData("en-AU", @"^26/0?11/(20)?26$")]
    [InlineData("en-US", @"^11/26/(20)?26$")]
    [InlineData("de-DE", @"^26\.11\.(20)?26$")]
    public void ListDate_NotToday_IsTheCulturesShortDate(string culture, string pattern)
    {
        var text = MailMessageSummary.FormatListDate(AfternoonOffset, NextWeek, CultureInfo.GetCultureInfo(culture));

        Assert.Matches(pattern, text);
    }

    [Theory]
    [InlineData("en-AU", @"^2:04\s?pm$")]
    [InlineData("en-US", @"^2:04\s?PM$")]
    [InlineData("de-DE", @"^14:04$")]
    public void ListDate_Today_IsTheCulturesShortTime(string culture, string pattern)
    {
        var text = MailMessageSummary.FormatListDate(AfternoonOffset, SameDayEvening, CultureInfo.GetCultureInfo(culture));

        Assert.Matches(new Regex(pattern, RegexOptions.IgnoreCase), text);
    }

    [Fact]
    public void ListDate_AustraliaPutsTheDayFirst()
    {
        // The report itself: the 26th of November, not November the 26th.
        var text = MailMessageSummary.FormatListDate(AfternoonOffset, NextWeek, Australia);

        Assert.StartsWith("26/", text);
        Assert.NotEqual(MailMessageSummary.FormatListDate(AfternoonOffset, NextWeek, UnitedStates), text);
    }

    [Fact]
    public void ListDate_FollowsACustomizedShortDatePattern()
    {
        // What a user who has changed "Short date" in Windows' regional settings gets: the current
        // culture carries their pattern (UseUserOverride), and the list must use it as it is.
        var custom = (CultureInfo)Australia.Clone();
        custom.DateTimeFormat.ShortDatePattern = "yyyy-MM-dd";
        custom.DateTimeFormat.ShortTimePattern = "HH.mm";

        Assert.Equal("2026-11-26", MailMessageSummary.FormatListDate(AfternoonOffset, NextWeek, custom));
        Assert.Equal("14.04", MailMessageSummary.FormatListDate(AfternoonOffset, SameDayEvening, custom));
    }

    [Fact]
    public void DateDisplay_UsesTheCurrentCulture()
    {
        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = Australia;
            var message = new MailMessageSummary { Date = AfternoonOffset };

            Assert.Equal(Afternoon.ToString("d", Australia), message.DateDisplay);
            Assert.StartsWith("26/", message.DateDisplay);
        }
        finally { CultureInfo.CurrentCulture = saved; }
    }

    [Fact]
    public void DateDisplay_AgreesWithTheHeaderDay_InAustralia()
    {
        // The list and the reading pane header both follow the culture, so they name the same day.
        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = Australia;
            var message = new MailMessageSummary { Date = AfternoonOffset };

            var listDay = DateTime.ParseExact(message.DateDisplay, "d", Australia);
            var headerDay = DateTime.ParseExact(message.DateFullDisplay, "f", Australia).Date;
            Assert.Equal(listDay, headerDay);
        }
        finally { CultureInfo.CurrentCulture = saved; }
    }

    // ── The other shapes ───────────────────────────────────────────────────────

    [Fact]
    public void LongDate_PutsTheDayWhereTheCultureDoes()
    {
        var au = RegionalDates.LongDate(Afternoon, Australia);
        var us = RegionalDates.LongDate(Afternoon, UnitedStates);
        var de = RegionalDates.LongDate(Afternoon, Germany);

        Assert.True(au.IndexOf("26", StringComparison.Ordinal) < au.IndexOf("November", StringComparison.Ordinal), au);
        Assert.True(us.IndexOf("November", StringComparison.Ordinal) < us.IndexOf("26", StringComparison.Ordinal), us);
        Assert.Contains("26. November 2026", de);
    }

    [Fact]
    public void LongDateAndTime_EndsWithTheShortTime_NotAnAmPmLetter()
    {
        // A custom pattern ending in 'at' t gave "at P": a lone t is the AM/PM letter.
        foreach (var culture in new[] { Australia, UnitedStates, Germany })
        {
            var text = RegionalDates.LongDateAndTime(Afternoon, culture);

            Assert.Equal(RegionalDates.LongDate(Afternoon, culture) + " at " + Afternoon.ToString("t", culture), text);
            Assert.Contains(":04", text);
        }
    }

    [Theory]
    [InlineData("en-US", "Thu, Nov 26")]
    [InlineData("en-AU", "Thu, 26 Nov")]
    public void ShortWeekdayMonthDay_FollowsTheCulturesMonthDayOrder(string culture, string expected)
    {
        Assert.Equal(expected, RegionalDates.ShortWeekdayMonthDay(Afternoon, CultureInfo.GetCultureInfo(culture)));
    }

    [Fact]
    public void ShortWeekdayMonthDay_Germany_HasTheDayBeforeTheMonth()
    {
        var text = RegionalDates.ShortWeekdayMonthDay(Afternoon, Germany);
        var month = Germany.DateTimeFormat.GetAbbreviatedMonthName(11);

        Assert.Contains("26.", text);
        Assert.True(text.IndexOf("26", StringComparison.Ordinal) < text.IndexOf(month, StringComparison.Ordinal), text);
    }

    [Theory]
    [InlineData("en-AU", "26 November")]
    [InlineData("en-US", "November 26")]
    [InlineData("de-DE", "26. November")]
    public void MonthDay_IsTheCulturesMonthDay(string culture, string expected)
    {
        Assert.Equal(expected, RegionalDates.MonthDay(Afternoon, CultureInfo.GetCultureInfo(culture)));
    }

    [Theory]
    [InlineData("MMMM d", "MMM d")]
    [InlineData("d MMMM", "d MMM")]
    [InlineData("d. MMMM", "d. MMM")]
    [InlineData("MMM d", "MMM d")]
    [InlineData("'MMMM' d MMMM", "'MMMM' d MMM")]
    [InlineData("\\MMMMM d", "\\MMMM d")]
    public void AbbreviateMonth_ShortensOnlyTheFullMonthName(string pattern, string expected)
    {
        Assert.Equal(expected, RegionalDates.AbbreviateMonth(pattern));
    }

    // ── Calendar text ──────────────────────────────────────────────────────────

    [Fact]
    public void InvitationSubject_SaysTheTime_InTheCulturesOrder()
    {
        var evt = new CalendarEvent
        {
            Uid = "e1",
            Summary = "Planning",
            StartTimeTicks = Afternoon.ToUniversalTime().Ticks,
        };
        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = Australia;
            var text = CalendarInvitationService.Describe(evt);

            Assert.Equal("Planning, " + RegionalDates.LongDate(Afternoon, Australia) + " at "
                         + Afternoon.ToString("t", Australia), text);
            Assert.DoesNotMatch(@" at [AP]$", text);
        }
        finally { CultureInfo.CurrentCulture = saved; }
    }

    [Fact]
    public void RepeatUntil_UsesTheCulturesLongDate()
    {
        // The repeat line sits in an appointment's details beside its long date; both follow the culture.
        var rule = new RecurrenceRule { Frequency = RecurrenceFrequency.Daily, Until = Afternoon.Date };
        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = Australia;

            Assert.Equal("Daily, until " + Afternoon.ToString("D", Australia), rule.Describe());
            Assert.Contains("26 November 2026", rule.Describe());
        }
        finally { CultureInfo.CurrentCulture = saved; }
    }

    [Theory]
    [InlineData("en-AU", @"^2:04:09\s?pm$")]
    [InlineData("en-US", @"^2:04:09\s?PM$")]
    [InlineData("de-DE", @"^14:04:09$")]
    public void LongTime_IsTheCulturesLongTime(string culture, string pattern)
    {
        var text = RegionalDates.LongTime(Afternoon.AddSeconds(9), CultureInfo.GetCultureInfo(culture));

        Assert.Matches(new Regex(pattern, RegexOptions.IgnoreCase), text);
    }

    [Fact]
    public void LastSent_IsTheShortDate_LikeTheMessageList()
    {
        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = Australia;
            var person = new RememberedPerson("Jane", "jane@example.com", Afternoon.ToUniversalTime().Ticks);

            Assert.Equal(MailMessageSummary.FormatListDate(AfternoonOffset, NextWeek, Australia), person.LastSentText);
            Assert.StartsWith("26/", person.LastSentText);
        }
        finally { CultureInfo.CurrentCulture = saved; }
    }

    [Fact]
    public void MonthCellDayDetail_UsesTheCulturesLongDate()
    {
        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = Australia;
            var cell = new MonthCell(Afternoon.Date, Afternoon.Month, Array.Empty<CalendarEvent>());

            Assert.StartsWith(Afternoon.ToString("D", Australia), cell.DayDetail);
        }
        finally { CultureInfo.CurrentCulture = saved; }
    }
}

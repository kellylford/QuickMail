using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The text shared code builds from Strings.resx (#1313): the calendar pane and its appointments,
/// sound events, sounds and schemes, built-in theme names and theme file errors, and the refusals the
/// mail backends raise for the UI to show. Each sentence used to be composed inline in English;
/// these pin the English word for word, for one and for several where a count is involved, and check
/// that under the pseudo-language none of it is left in English. Windowless: models, view models,
/// services and the resources themselves.
/// </summary>
public class SharedCodeTextTests
{
    private static readonly string[] PseudoRules = ["FREQ=DAILY", "FREQ=DAILY;INTERVAL=2;COUNT=3", "FREQ=MONTHLY;COUNT=1", "FREQ=YEARLY;INTERVAL=4"];
    private static readonly bool[] TrueAndFalse = [false, true];

    private static T English<T>(Func<T> body) => AccountsTextTests.English(body);

    private static T Pseudo<T>(Func<T> body) => AccountsTextTests.With(UiLanguage.PseudoLocale, body);

    // A date well away from today, so no row says "today", "tomorrow" or "yesterday".
    private static readonly DateTime Far = new(2031, 3, 4, 14, 30, 0, DateTimeKind.Local);

    private static CalendarEvent Invite(string summary = "Planning", DateTime? start = null, TimeSpan? length = null,
                                        CalendarResponseStatus status = CalendarResponseStatus.Accepted) =>
        new()
        {
            Uid = "uid-" + summary,
            AccountId = Guid.NewGuid(),
            Summary = summary,
            StartTimeTicks = (start ?? Far).ToUniversalTime().Ticks,
            EndTimeTicks = ((start ?? Far) + (length ?? TimeSpan.FromHours(1))).ToUniversalTime().Ticks,
            ResponseStatus = status,
            Location = "Room 4",
            OrganizerName = "Pat",
        };

    private static CalendarEvent Local(string summary, DateTime start, bool allDay = false) => new()
    {
        Uid = "local-" + summary,
        AccountId = CalendarEvent.LocalAccountId,
        Summary = summary,
        StartTimeTicks = start.ToUniversalTime().Ticks,
        EndTimeTicks = (allDay ? start.AddDays(1) : start.AddMinutes(30)).ToUniversalTime().Ticks,
        IsAllDay = allDay,
    };

    // ── Calendar pane ────────────────────────────────────────────────────────

    [Theory]
    [InlineData(1, 0, 0, null, " Invitation sent to 1 person.")]
    [InlineData(3, 0, 0, null, " Invitation sent to 3 people.")]
    [InlineData(0, 1, 2, null, " Update sent to 1 person. Cancellation sent to 2 people.")]
    [InlineData(2, 2, 1, null, " Invitation sent to 2 people. Update sent to 2 people. Cancellation sent to 1 person.")]
    [InlineData(0, 0, 2, "no route.", " The cancellation was not sent: no route.")]
    [InlineData(2, 0, 0, "no route.", " The invitations were not sent: no route.")]
    [InlineData(1, 1, 0, "no route.", " The update was not sent: no route.")]
    public void TheInvitationSentenceReadsAsBefore(int invited, int updated, int cancelled, string? error, string expected)
    {
        Assert.Equal(expected, English(() => CalendarViewModel.DescribeInvitations(new InvitationOutcome(invited, updated, cancelled, error))));
        Assert.Equal(string.Empty, English(() => CalendarViewModel.DescribeInvitations(InvitationOutcome.None)));
    }

    [Theory]
    [InlineData(1, 0, 0, "Imported 1 appointment to Local Calendar.")]
    [InlineData(12, 0, 1, "Imported 12 appointments to Local Calendar. 1 skipped.")]
    [InlineData(0, 1, 0, "Updated 1 appointment in Local Calendar.")]
    [InlineData(0, 4, 3, "Updated 4 appointments in Local Calendar. 3 skipped.")]
    [InlineData(1, 1, 0, "Imported 1 appointment to Local Calendar and updated 1.")]
    [InlineData(5, 2, 0, "Imported 5 appointments to Local Calendar and updated 2.")]
    public void TheImportSummaryReadsAsBefore(int added, int updated, int skipped, string expected) =>
        Assert.Equal(expected, English(() => CalendarViewModel.ImportSummary(added, updated, skipped)));

    [Fact]
    public void TheHeadingsAndAnnouncementsReadAsBefore()
    {
        English(() =>
        {
            var vm = new CalendarViewModel(new StubCalendarService(), onlineMode: false, showDeclinedEvents: false);
            Assert.Equal("Agenda: all appointments", vm.PeriodLabel);
            vm.IsTodayFilter = true;
            Assert.Equal("Agenda: today", vm.PeriodLabel);
            vm.ViewMode = CalendarViewMode.Day;
            vm.ReferenceDate = Far.Date;
            Assert.Equal("Day: " + RegionalDates.LongDate(Far.Date), vm.PeriodLabel);
            vm.ViewMode = CalendarViewMode.Week;
            Assert.StartsWith("Week of ", vm.PeriodLabel, StringComparison.Ordinal);
            Assert.Contains(" to ", vm.PeriodLabel, StringComparison.Ordinal);

            var said = new List<string>();
            var online = new CalendarViewModel(new StubCalendarService(), onlineMode: true, showDeclinedEvents: false);
            online.AnnouncementRequested += (text, _) => said.Add(text);
            online.LoadAsync(CancellationToken.None).GetAwaiter().GetResult();
            online.RequestGoToDateCommand.Execute(null);
            Assert.Equal(["Calendar is unavailable in online mode. It requires the local message cache.",
                          "Calendar is unavailable in online mode."], said);

            said.Clear();
            var empty = new CalendarViewModel(new StubCalendarService(), onlineMode: false, showDeclinedEvents: false);
            empty.AnnouncementRequested += (text, _) => said.Add(text);
            empty.LoadAsync(CancellationToken.None).GetAwaiter().GetResult();
            empty.ToggleTodayFilterCommand.Execute(null);
            empty.ToggleTodayFilterCommand.Execute(null);
            Assert.Equal(["Calendar. No events. Press N to create an appointment.", "Today. 0 events.", "All events. 0 events."], said);

            said.Clear();
            var one = new CalendarViewModel(new StubCalendarService { StoredEvents = [Local("Dentist", Far)] }, onlineMode: false, showDeclinedEvents: false);
            one.AnnouncementRequested += (text, _) => said.Add(text);
            one.LoadAsync(CancellationToken.None).GetAwaiter().GetResult();
            Assert.Equal("Calendar. 1 upcoming event. Use Up and Down arrows to browse. Press Enter to open. Press N for a new appointment, "
                + "E to edit, Delete to remove. Press A for agenda, D for day, W for week; "
                + "Control plus Left or Right to move between days or weeks. Press Escape to return to the folder list.", said[0]);
            one.RefreshCommand.ExecuteAsync(null).GetAwaiter().GetResult();
            Assert.Equal(["Refreshing calendar.", "Calendar updated. 1 event."], said.Skip(1));
            return 0;
        });
    }

    [Fact]
    public void TheDeleteQuestionReadsAsBefore()
    {
        English(() =>
        {
            var vm = new CalendarViewModel(new StubCalendarService(), onlineMode: false, showDeclinedEvents: false);
            Assert.Equal("Delete the appointment “Dentist”?", vm.DeletePrompt(Local("Dentist", Far)));
            var series = Local("Standup", Far);
            series.RecurrenceRule = "FREQ=DAILY";
            Assert.Equal("Delete the repeating appointment “Standup” and all its occurrences?", vm.DeletePrompt(series));
            Assert.Equal("Pat will be sent a cancellation.",
                StringsHelper.Count(1, Strings.CalendarVm_CancellationWillGo_One, Strings.CalendarVm_CancellationWillGo_Other, "Pat"));
            Assert.Equal("The 3 people invited will be sent a cancellation.",
                StringsHelper.Count(3, Strings.CalendarVm_CancellationWillGo_One, Strings.CalendarVm_CancellationWillGo_Other, "Pat"));
            return 0;
        });
    }

    // ── One appointment ──────────────────────────────────────────────────────

    [Fact]
    public void AnInvitationsRowColumnsAndDetailsReadAsBefore()
    {
        English(() =>
        {
            var e = Invite();
            e.Attendees = [new EventAttendee { Name = "Sam", Email = "sam@example.com", Response = AttendeeResponse.Accepted },
                           new EventAttendee { Email = "lee@example.com", Kind = AttendeeKind.Optional },
                           new EventAttendee { Name = "Room 4", Email = "room4@example.com", Kind = AttendeeKind.Resource, Response = AttendeeResponse.Declined }];
            var day = RegionalDates.ShortWeekdayMonthDay(Far);
            var from = Far.ToString("t");
            var to = Far.AddHours(1).ToString("t");
            Assert.Equal($"Planning, {day} {from} to {to}, Accepted, Room 4, Pat", e.DisplayLine);
            Assert.Equal($"Subject Planning, when {day} {from}–{to}, status Accepted, location Room 4, organizer Pat", e.LabeledLine);
            Assert.Equal($"{day} {from}–{to}", e.WhenText);
            Assert.Equal("Accepted", e.StatusText);
            Assert.Equal(
                "Planning\n"
                + $"When: {RegionalDates.LongDateAndTime(Far)} to {RegionalDates.ShortTime(Far.AddHours(1))}\n"
                + "Location: Room 4\nStatus: Accepted\nOrganizer: Pat\n"
                + "Invited: Sam (accepted), lee@example.com (optional, no reply), Room 4 (room, declined)",
                e.DetailText);
            return 0;
        });
    }

    [Theory]
    [InlineData(CalendarResponseStatus.Pending, "Pending")]
    [InlineData(CalendarResponseStatus.Accepted, "Accepted")]
    [InlineData(CalendarResponseStatus.Tentative, "Tentative")]
    [InlineData(CalendarResponseStatus.Declined, "Declined")]
    [InlineData(CalendarResponseStatus.Cancelled, "Cancelled")]
    public void EachResponseIsCalledWhatItsEnumWasCalled(CalendarResponseStatus status, string expected) =>
        // The enum's own name was shown before; the words are the same, from Strings now.
        Assert.Equal(expected, English(() => CalendarEvent.StatusName(status)));

    [Fact]
    public void ALocalAppointmentsRowAndDetailsReadAsBefore()
    {
        English(() =>
        {
            var today = DateTime.Today.AddHours(9);
            var e = Local("Dentist", today);
            Assert.Equal($"Dentist, today {today:t} to {today.AddMinutes(30):t}", e.DisplayLine);
            Assert.Equal($"Today {today:t}–{today.AddMinutes(30):t}", e.WhenText);
            Assert.Equal("Appointment", e.StatusText);
            Assert.Equal($"Subject Dentist, when Today {today:t}–{today.AddMinutes(30):t}", e.LabeledLine);

            var tomorrow = Local("", DateTime.Today.AddDays(1), allDay: true);
            Assert.Equal("Calendar event, tomorrow all day", tomorrow.DisplayLine);
            Assert.Equal("Tomorrow (all day)", tomorrow.WhenText);
            Assert.Equal("Subject no title, when Tomorrow (all day)", tomorrow.LabeledLine);
            Assert.StartsWith($"(no title)\nWhen: {RegionalDates.LongDate(DateTime.Today.AddDays(1))} (all day) to ", tomorrow.DetailText, StringComparison.Ordinal);

            var yesterday = Local("Gym", DateTime.Today.AddDays(-1).AddHours(7));
            Assert.StartsWith("Gym, yesterday ", yesterday.DisplayLine, StringComparison.Ordinal);
            Assert.StartsWith("Yesterday ", yesterday.WhenText, StringComparison.Ordinal);

            var undated = new CalendarEvent { Uid = "x", Summary = "Someday", Description = "Bring notes." };
            Assert.Equal("No date", undated.WhenText);
            Assert.Equal("Someday\nWhen: no date set\n\nBring notes.", undated.DetailText);

            var repeating = Local("Standup", Far);
            repeating.RecurrenceRule = "FREQ=WEEKLY;BYDAY=MO,WE;COUNT=1";
            Assert.Contains("\nRepeats: Weekly on " + System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.GetDayName(DayOfWeek.Monday)
                + ", " + System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.GetDayName(DayOfWeek.Wednesday) + ", 1 times",
                repeating.DetailText, StringComparison.Ordinal);
            return 0;
        });
    }

    [Theory]
    [InlineData("FREQ=DAILY", "Daily")]
    [InlineData("FREQ=DAILY;INTERVAL=3", "Every 3 days")]
    [InlineData("FREQ=WEEKLY;INTERVAL=2", "Every 2 weeks")]
    [InlineData("FREQ=MONTHLY", "Monthly")]
    [InlineData("FREQ=MONTHLY;INTERVAL=6;COUNT=4", "Every 6 months, 4 times")]
    [InlineData("FREQ=YEARLY", "Yearly")]
    [InlineData("FREQ=YEARLY;INTERVAL=2", "Every 2 years")]
    public void ARepeatReadsAsBefore(string rrule, string expected) =>
        Assert.Equal(expected, English(() => RecurrenceRule.Parse(rrule)!.Describe()));

    [Fact]
    public void ARepeatUntilADateReadsAsBefore()
    {
        var rule = RecurrenceRule.Parse("FREQ=DAILY;UNTIL=20310304")!;
        Assert.Equal("Daily, until " + RegionalDates.LongDate(rule.Until!.Value), English(rule.Describe));
    }

    [Fact]
    public void AMonthDayReadsAsBefore()
    {
        English(() =>
        {
            var other = new MonthCell(Far.Date, Far.Month, [Invite("A"), Invite("B")]);
            Assert.Equal($"{Far:dddd} {RegionalDates.MonthDay(Far)}, 2 events", other.AccessibleName);
            Assert.Equal(other.AccessibleName, other.ToString());
            var single = new MonthCell(Far.Date, Far.Month, [Invite("A")]);
            Assert.EndsWith(", 1 event", single.AccessibleName, StringComparison.Ordinal);
            var today = new MonthCell(DateTime.Today, DateTime.Today.Month, []);
            Assert.Equal($"{DateTime.Today:dddd} {RegionalDates.MonthDay(DateTime.Today)}, today, no events", today.AccessibleName);
            Assert.Equal(RegionalDates.LongDate(DateTime.Today) + "\nNo events.", today.DayDetail);
            return 0;
        });
    }

    [Fact]
    public void TheShownDateAtTimeIsTheEnglishOneInEnglish()
    {
        // Invitations keep LongDateAndTime's English; what QuickMail shows uses the resource, which
        // reads the same in English.
        Assert.Equal(RegionalDates.LongDateAndTime(Far), English(() => RegionalDates.LongDateAndTimeShown(Far)));
        Assert.EndsWith(" at " + RegionalDates.ShortTime(Far), Pseudo(() => RegionalDates.LongDateAndTime(Far)), StringComparison.Ordinal);
    }

    [Fact]
    public void AnInvitationsSummaryReadsAsBefore()
    {
        English(() =>
        {
            Assert.Equal("Calendar Event", new IcsModel().BriefSummary);
            var ics = new IcsModel { Summary = "Lunch", StartTime = Far };
            Assert.Equal($"Lunch — {Far:f}", ics.BriefSummary);
            return 0;
        });
    }

    // ── Calendar refusals ────────────────────────────────────────────────────

    [Theory]
    [InlineData("", false, "Your account can only read this calendar, so this event can't be edited here.")]
    [InlineData("", true, "Your account can only read this calendar, so this event can't be deleted here.")]
    [InlineData("Team", false, "Your account can only read the Team calendar, so this event can't be edited here.")]
    [InlineData("Team", true, "Your account can only read the Team calendar, so this event can't be deleted here.")]
    [InlineData("Work Calendar", false, "Your account can only read the Work Calendar, so this event can't be edited here.")]
    [InlineData("Work Calendar", true, "Your account can only read the Work Calendar, so this event can't be deleted here.")]
    public void AReadOnlyCalendarRefusalReadsAsBefore(string calendarName, bool delete, string expected)
    {
        var account = Guid.NewGuid();
        var evt = new CalendarEvent { Uid = "u", AccountId = account, IsGraph = true, CalendarId = "cal", CalendarName = calendarName };
        var sources = new[] { new CalendarSourceInfo(account, "cal", calendarName, CanWrite: false) };
        Assert.Equal(expected, English(() => CalendarChangeRefusal.ReadOnlyCalendarReason(evt, sources, delete)));
    }

    [Fact]
    public void TheOtherCalendarRefusalsReadAsBefore()
    {
        English(() =>
        {
            Assert.Equal("Could not update your online calendar.", CalendarChangeRefusal.GenericFailure);
            Assert.Equal("Google doesn't let other programs change birthday events. Change the birthday on the contact in Google Contacts.",
                CalendarChangeRefusal.GoogleKindMessage("birthday"));
            Assert.Equal("Google doesn't let other programs change this kind of event. Change it in Google Calendar.",
                CalendarChangeRefusal.GoogleKindMessage(null));
            Assert.Equal("Microsoft doesn't allow your account to change this event.",
                CalendarChangeRefusal.DescribeFailure(new System.Net.Http.HttpRequestException("no", null, System.Net.HttpStatusCode.Forbidden),
                    new CalendarEvent(), "Microsoft"));
            return 0;
        });
    }

    // ── Sounds ───────────────────────────────────────────────────────────────

    [Fact]
    public void EverySoundEventIsCalledWhatSettingsCalledIt()
    {
        string[] before =
        [
            "Message sent", "Message queued", "Send failed", "New mail", "Watched conversation mail",
            "Delete, move, archive or empty trash failed", "Connection lost", "Connection restored", "Calendar reminder",
            "Message deleted", "Message archived", "Message moved", "Trash emptied", "Reached the end of a list",
            "A rule matched", "Address suggestions appeared", "Address inserted from suggestions",
        ];
        Assert.Equal(before, English(() => SoundCatalog.Events.Select(e => e.Label).ToArray()));
        // Every event has its own words, not the fallback to the enum's name.
        Assert.All(Pseudo(() => SoundCatalog.Events.Select(e => e.Label).ToList()), l => Assert.False(UiLanguage.HasEnglishOutsideStrings(l), l));
    }

    [Fact]
    public void EveryBuiltInSoundIsCalledItsNameCapitalizedAsBefore()
    {
        English(() =>
        {
            foreach (var name in SoundCatalog.BuiltInSounds)
                Assert.Equal(char.ToUpperInvariant(name[0]) + name[1..], SoundCatalog.BuiltInLabel(name));
            // A sound a newer QuickMail added is still shown, capitalized.
            Assert.Equal("Sparkle", SoundCatalog.BuiltInLabel("sparkle"));
            Assert.Equal(["Glass", "Soft bell", "Wood"], SoundCatalog.Packs.Select(p => p.ToString()));
            Assert.Equal("someday", SoundCatalog.PackLabel("someday"));
            Assert.Equal("Arrived (Soft bell)", SoundRef.BuiltIn("arrived", "softbell").DisplayName);
            Assert.Equal("None", SoundRef.None.DisplayName);
            return 0;
        });
        Assert.All(Pseudo(() => SoundCatalog.BuiltInSounds.Select(SoundCatalog.BuiltInLabel).ToList()),
            l => Assert.False(UiLanguage.HasEnglishOutsideStrings(l), l));
    }

    [Fact]
    public void ABuiltInSchemeIsNamedInTheLanguageShownNotTheOneItWasReadIn()
    {
        // config.ini is read before the UI language is applied; the name must not be fixed then.
        var glass = English(() => SoundCatalog.BuiltInScheme("glass"));
        Assert.Equal("Glass", English(() => glass.Name));
        Assert.False(UiLanguage.HasEnglishOutsideStrings(Pseudo(() => glass.Name)));
        var own = new SoundScheme("user-1", "My calm", isBuiltIn: false);
        Assert.Equal("My calm", Pseudo(() => own.Name));
    }

    [Fact]
    public void TheSoundRowsNameAndTheSchemesCountReadAsBefore()
    {
        English(() =>
        {
            var row = new SoundEventRow(SoundCatalog.Info(SoundEvent.NewMail), new SoundChoice("builtin:arrived", "Arrived"));
            Assert.Equal("New mail: Arrived", row.AccessibleName);
            Assert.Equal("1 of 17 events have a sound",
                StringsHelper.Count(1, Strings.SettingsVm_SchemeSoundCount_One, Strings.SettingsVm_SchemeSoundCount_Other, 17));
            Assert.Equal("4 of 17 events have a sound",
                StringsHelper.Count(4, Strings.SettingsVm_SchemeSoundCount_One, Strings.SettingsVm_SchemeSoundCount_Other, 17));
            return 0;
        });
    }

    [Theory]
    [InlineData(new[] { "Rain" }, "An update is available for the Rain sound scheme. Settings, Sounds, Browse schemes.")]
    [InlineData(new[] { "Rain", "Wind" }, "Updates are available for the Rain and Wind sound schemes. Settings, Sounds, Browse schemes.")]
    [InlineData(new[] { "Rain", "Wind", "Sea" }, "Updates are available for the Rain, Wind and Sea sound schemes. Settings, Sounds, Browse schemes.")]
    public void TheSchemeUpdateNoticeReadsAsBefore(string[] names, string expected)
    {
        Assert.Equal(expected, English(() => SoundSchemeUpdateCheck.Notice(names)));
        Assert.Equal(string.Empty, English(() => SoundSchemeUpdateCheck.Notice([])));
    }

    [Fact]
    public void TheSchemeFileProblemsReadAsBefore()
    {
        English(() =>
        {
            Assert.Equal("This is a sound scheme for The Chat Place, so QuickMail can't use it.", SoundSchemeFile.ForAnotherApp("The Chat Place"));
            Assert.Equal("This sound scheme is too large to use.", SoundSchemeFile.TooLarge);
            Assert.Equal("QuickMail sound scheme (*.qmsounds)|*.qmsounds", SoundSchemeFile.FileFilter);
            Assert.Equal("This file could not be read as a sound scheme for QuickMail.",
                StringsHelper.Format(Strings.SoundSchemeFile_Unreadable, "QuickMail"));
            Assert.Equal("This sound scheme was made by a newer version of QuickMail. Update QuickMail and try again.",
                StringsHelper.Format(Strings.SoundSchemeFile_NewerVersion, "QuickMail"));
            Assert.Equal("That sound is longer than 30 seconds. Choose a shorter one.",
                StringsHelper.Format(Strings.SoundService_TooLong, "30"));
            Assert.Equal("That file is larger than 5 MB. Choose a shorter sound.",
                StringsHelper.Format(Strings.SoundService_TooLarge, 5));
            return 0;
        });
    }

    // ── Themes ───────────────────────────────────────────────────────────────

    [Fact]
    public void BuiltInThemesAreCalledWhatTheirFilesCallThem()
    {
        var dir = Path.Combine(Path.GetTempPath(), "qm-theme-text-" + Guid.NewGuid().ToString("N"));
        try
        {
            var themes = English(() => new ThemeStore(new ProfileContext(dir)).LoadBuiltIns().Select(t => (t.Id, t.Name)).ToList());
            Assert.Equal([("parchment", "Parchment"), ("dark", "Parchment Dark"), ("ember", "Ember"), ("fjord", "Fjord"), ("heather", "Heather")], themes);
            var pseudo = Pseudo(() => new ThemeStore(new ProfileContext(dir)).LoadBuiltIns().Select(t => t.Name).ToList());
            Assert.All(pseudo, n => Assert.False(UiLanguage.HasEnglishOutsideStrings(n), n));
            Assert.Equal("System", English(() => ThemeService.BuiltInThemeName("system")));
            Assert.Equal("High Contrast", English(() => ThemeService.BuiltInThemeName("high-contrast")));
            Assert.Null(ThemeService.BuiltInThemeName("my-own"));
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public void AnImportedThemeNamedLikeABuiltInOneInEnglishIsStillMarkedImported()
    {
        // In another language the built-in Ember is shown in other words; a file called "Ember" is
        // still a second Ember, so it is marked, comparing with the English its file holds.
        var dir = Path.Combine(Path.GetTempPath(), "qm-theme-text-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "ember.json");
            File.WriteAllText(file, "{\"id\":\"ember-copy\",\"name\":\"Ember\",\"base\":\"dark\"}");
            var pseudo = Pseudo(() => new ThemeService(new ThemeStore(new ProfileContext(dir))).ImportTheme(file).Name);
            Assert.StartsWith(UiLanguage.PseudoOpen.ToString(), pseudo, StringComparison.Ordinal);
            Assert.Contains("Ember", pseudo, StringComparison.Ordinal);

            var english = English(() => new ThemeService(new ThemeStore(new ProfileContext(Path.Combine(dir, "b")))).ImportTheme(file).Name);
            Assert.Equal("Ember (imported)", english);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    }

    [Theory]
    [InlineData("", "The file is empty.")]
    [InlineData("{\"name\":\"X\"}", "The theme has no \"id\". Every theme needs a short identifier, e.g. \"my-theme\".")]
    [InlineData("{\"id\":\"x\"}", "The theme has no \"name\". Give it a display name, e.g. \"My Theme\".")]
    [InlineData("{\"id\":\"x\",\"name\":\"X\",\"base\":\"grey\"}", "The \"base\" value \"grey\" is not recognized. Use \"light\" or \"dark\".")]
    [InlineData("{\"id\":\"x\",\"name\":\"X\",\"colors\":{\"accent\":\"blue\"}}", "The color \"accent\" has the value \"blue\", which is not a hex color. Use #RGB, #RRGGBB, or #AARRGGBB, e.g. \"#3D5A80\".")]
    [InlineData("{\"id\":\"a b\",\"name\":\"X\"}", "The \"id\" value \"a b\" contains an unsupported character. Use only letters, digits, '.', '_', or '-'.")]
    [InlineData("{\"formatVersion\":99,\"id\":\"x\",\"name\":\"X\"}", "This theme uses format version 99, which was created by a newer version of QuickMail. Update QuickMail to use it.")]
    public void AThemeFilesProblemReadsAsBefore(string json, string expected)
    {
        var ex = English(() => Assert.Throws<ThemeFormatException>(() => ThemeDefinition.Parse(json.Length == 0 ? "null" : json)));
        Assert.Equal(expected, ex.Message);
    }

    [Fact]
    public void ABuiltInThemeIsExportedUnderItsEnglishName()
    {
        // The file is read on other computers in other languages; the name shown here stays here.
        var dir = Path.Combine(Path.GetTempPath(), "qm-theme-text-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            foreach (var (id, english) in new[] { ("parchment", "Parchment"), ("dark", "Parchment Dark"), ("ember", "Ember"), ("fjord", "Fjord"), ("heather", "Heather") })
            {
                var file = Path.Combine(dir, id + ".json");
                var shown = Pseudo(() =>
                {
                    var service = new ThemeService(new ThemeStore(new ProfileContext(dir)));
                    service.ExportTheme(id, file);
                    return service.GetAvailableThemes().Single(t => t.Id == id).Name;
                });
                Assert.NotEqual(english, shown);
                Assert.Equal(english, ThemeDefinition.Parse(File.ReadAllText(file)).Name);
            }
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public void EveryBuiltInThemeNameComesFromOneList()
    {
        Assert.Null(ThemeService.BuiltInThemeName("my-own"));
        Assert.Null(ThemeService.BuiltInThemeEnglishName("my-own"));
        Assert.Equal("High Contrast", Pseudo(() => ThemeService.BuiltInThemeEnglishName("high-contrast")));
        Assert.Equal("Parchment Dark", Pseudo(() => ThemeService.BuiltInThemeEnglishName("DARK")));
        foreach (var id in new[] { "parchment", "dark", "ember", "fjord", "heather", "system", "high-contrast" })
        {
            Assert.Equal(ThemeService.BuiltInThemeEnglishName(id), English(() => ThemeService.BuiltInThemeName(id)));
            Assert.False(UiLanguage.HasEnglishOutsideStrings(Pseudo(() => ThemeService.BuiltInThemeName(id))!), id);
        }
    }

    [Fact]
    public void ABuiltInSchemeIsWrittenToFilesUnderItsEnglishName()
    {
        // config.ini's comment and an exported scheme carry the English; the shown name follows the UI.
        foreach (var (id, english) in new[] { ("glass", "Glass"), ("softbell", "Soft bell"), ("wood", "Wood") })
        {
            var scheme = SoundCatalog.BuiltInScheme(id);
            Assert.Equal(english, Pseudo(() => scheme.NameInFiles));
            Assert.NotEqual(english, Pseudo(() => scheme.Name));
            var config = new ConfigModel();
            config.SoundSchemes[id] = scheme.With(events: new Dictionary<string, string> { ["NewMail"] = "none" });
            var text = Pseudo(() => ConfigService.BuildFileText(config));
            Assert.Contains($"# Changes to the {english} sound scheme.", text, StringComparison.Ordinal);
        }
        var own = new SoundScheme("user-1", "My calm", isBuiltIn: false);
        Assert.Equal("My calm", Pseudo(() => own.NameInFiles));
        Assert.Equal("someday", SoundCatalog.PackEnglishLabel("someday"));
    }

    [Fact]
    public void TheSchemeFileFilterHasOneSeparatorWhateverTheTranslation()
    {
        Assert.Equal(1, Pseudo(() => SoundSchemeFile.FileFilter).Count(c => c == '|'));
        Assert.DoesNotContain("|", Strings.ResourceManager.GetString(nameof(Strings.SoundSchemeFile_FileType), System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Fact]
    public void InvitationsSentToOtherPeopleStayEnglish()
    {
        // The people invited read the message in their own language, which QuickMail can't know.
        var evt = Invite("Planning");
        evt.Attendees = [new EventAttendee { Name = "Sam", Email = "sam@example.com" }];
        var (describe, plain, cancel) = Pseudo(() => (CalendarInvitationService.Describe(evt),
            CalendarInvitationService.PlainText(evt, "REQUEST"), CalendarInvitationService.PlainText(evt, "CANCEL")));
        foreach (var text in new[] { describe, plain, cancel })
            Assert.DoesNotContain(UiLanguage.PseudoOpen.ToString(), text, StringComparison.Ordinal);
        Assert.StartsWith("Planning, ", describe, StringComparison.Ordinal);
        Assert.Contains(" at ", describe, StringComparison.Ordinal);
        Assert.StartsWith("Planning\nWhen: ", plain, StringComparison.Ordinal);
        Assert.Contains("\nLocation: Room 4\nOrganizer: Pat\nInvited: Sam\n", plain, StringComparison.Ordinal);
        Assert.StartsWith("This meeting has been cancelled.\n\nPlanning\n", cancel, StringComparison.Ordinal);
        var untitled = new CalendarEvent { Uid = "u" };
        Assert.Equal("Appointment", Pseudo(() => CalendarInvitationService.Describe(untitled)));
    }

    [Fact]
    public void TheConciseCalendarRowJoinsWithTheFieldSeparator()
    {
        var source = File.ReadAllText(Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail", "ViewModels", "CalendarViewModel.cs"));
        Assert.DoesNotContain("$\"{baseName}, {source}\"", source, StringComparison.Ordinal);
        Assert.Contains("string.Join(Strings.CalendarEvent_FieldSeparator, baseName, source)", source, StringComparison.Ordinal);
    }

    [Fact]
    public void TheThemeServicesOwnWordsReadAsBefore()
    {
        English(() =>
        {
            Assert.Equal("System, showing Parchment", StringsHelper.Format(Strings.ThemeService_SystemShowing, "Parchment"));
            Assert.Equal("The theme file is too large (90 KB). Theme files must be under 64 KB.", StringsHelper.Format(Strings.ThemeStore_TooLarge, 90, 64));
            Assert.Equal("The \"name\" is too long (1 characters). Keep it under 60.",
                StringsHelper.Count(1, Strings.ThemeDefinition_NameTooLong_One, Strings.ThemeDefinition_NameTooLong_Other, 60));
            Assert.Equal("The \"id\" is too long (80 characters). Keep it under 64.",
                StringsHelper.Count(80, Strings.ThemeDefinition_IdTooLong_One, Strings.ThemeDefinition_IdTooLong_Other, 64));
            return 0;
        });
    }

    // ── Mail backends ────────────────────────────────────────────────────────

    [Fact]
    public void TheFolderRefusalsReadAsBefore()
    {
        English(() =>
        {
            Assert.Equal("This is the account's Inbox, so it can't be deleted.", ImapMailService.InboxCannotBeDeleted);
            Assert.Equal("This is one of the account's standard folders, so it can't be deleted.", ImapMailService.StandardFolderCannotBeDeleted);
            Assert.Equal("This is one of the account's standard folders, so it can't be renamed.", ImapMailService.StandardFolderCannotBeRenamed);
            Assert.Equal("Sent is one of the four built-in folders of a POP3 account, so it cannot be renamed or moved.",
                StringsHelper.Format(Strings.Pop3_BuiltInCannotBeRenamed, "Sent"));
            Assert.Equal("Sent is one of the four built-in folders of a POP3 account, so it cannot be deleted.",
                StringsHelper.Format(Strings.Pop3_BuiltInCannotBeDeleted, "Sent"));
            Assert.Equal("A folder needs a name.", Assert.Throws<ArgumentException>(() => Pop3MailService.ValidateName(" ", null, [], null)).Message);
            Assert.Equal("A folder name cannot contain a slash (/).", Assert.Throws<ArgumentException>(() => Pop3MailService.ValidateName("a/b", null, [], null)).Message);
            Assert.Equal("There is already a folder named 'Lists' there.", Assert.Throws<InvalidOperationException>(() =>
                Pop3MailService.ValidateName("Lists", null, [new Pop3LocalFolder("folder-1", "lists", null)], null)).Message);
            Assert.Equal("The message is no longer on the server. It may have been moved or deleted from another device.", Strings.MailService_MessageGone);
            Assert.Equal("No trash folder found.", new TrashFolderNotFoundException().Message);
            Assert.Equal("Account is not connected.", new AccountNotConnectedException().Message);
            return 0;
        });
    }

    [Fact]
    public void TheStandardFolderRefusalIsTypedSoNothingReadsItsWords()
    {
        // MainViewModel catches the type; the words are in the UI language and compare with nothing.
        InvalidOperationException ex = new StandardFolderRefusedException(ImapMailService.StandardFolderCannotBeDeleted);
        Assert.IsType<StandardFolderRefusedException>(ex);
        var source = File.ReadAllText(Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail", "ViewModels", "MainViewModel.cs"));
        Assert.DoesNotContain("ex.Message == ImapMailService", source, StringComparison.Ordinal);
        Assert.Contains("catch (StandardFolderRefusedException)", source, StringComparison.Ordinal);
    }

    [Fact]
    public void ANoSubjectMessageIsStoredInEnglishAndShownInTheUiLanguage()
    {
        // The cache already holds "(no subject)" in rows written before #1313, so it stays the stored value.
        Assert.Equal("(no subject)", SubjectText.NoSubjectStored);
        Assert.True(SubjectText.IsNone(null));
        Assert.True(SubjectText.IsNone("  "));
        Assert.True(SubjectText.IsNone("(no subject)"));
        Assert.False(SubjectText.IsNone("Lunch"));
        Assert.Equal("(no subject)", English(() => SubjectText.Shown("(no subject)")));
        Assert.Equal("(no subject)", English(() => SubjectText.Shown("")));
        Assert.Equal("Lunch", Pseudo(() => SubjectText.Shown("Lunch")));
        Assert.False(UiLanguage.HasEnglishOutsideStrings(Pseudo(() => SubjectText.Shown("(no subject)"))));
        Assert.False(UiLanguage.HasEnglishOutsideStrings(Pseudo(() => SubjectText.Shown(null))));
    }

    [Fact]
    public void EveryBackendStoresTheEnglishStandInNotATranslatedOne()
    {
        // A literal or a translated string in any of them would split the cache in two.
        string[] files =
        [
            "Services/ImapMailService.cs", "Services/GraphMailService.cs", "Services/Pop3MailService.cs",
            "Services/LocalStoreService.cs", "Services/WindowsToastNotificationService.cs", "ViewModels/MainViewModel.cs",
        ];
        var uses = 0;
        foreach (var file in files)
        {
            var source = string.Join('\n', File.ReadAllLines(Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail", file))
                .Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));
            Assert.DoesNotContain("\"(no subject)\"", source, StringComparison.Ordinal);
            uses += Regex.Count(source, @"SubjectText\.(NoSubjectStored|Shown)");
        }
        Assert.True(uses >= 9, $"Only {uses} uses of SubjectText were found; the scan is not seeing the backends.");
    }

    // ── Under the pseudo-language ────────────────────────────────────────────

    [Fact]
    public void TheCalendarsTextComesFromStrings()
    {
        var texts = Pseudo(() =>
        {
            var list = new List<string>();
            var vm = new CalendarViewModel(new StubCalendarService { StoredEvents = [Local("Dentist", Far)] }, onlineMode: false, showDeclinedEvents: false);
            vm.AnnouncementRequested += (text, _) => list.Add(text);
            vm.LoadAsync(CancellationToken.None).GetAwaiter().GetResult();
            vm.ToggleTodayFilterCommand.Execute(null);
            vm.ToggleTodayFilterCommand.Execute(null);
            vm.RefreshCommand.ExecuteAsync(null).GetAwaiter().GetResult();
            foreach (var mode in new[] { CalendarViewMode.Day, CalendarViewMode.Week, CalendarViewMode.Agenda })
            {
                vm.ViewMode = mode;
                list.Add(vm.PeriodLabel);
            }
            foreach (var outcome in new[] { new InvitationOutcome(1, 2, 3), new InvitationOutcome(0, 0, 2, "x"), new InvitationOutcome(2, 0, 0, "x"), new InvitationOutcome(1, 1, 0, "x") })
                list.Add(CalendarViewModel.DescribeInvitations(outcome).Replace(" x", string.Empty, StringComparison.Ordinal));
            foreach (var (a, u, s) in new[] { (1, 0, 1), (2, 0, 3), (0, 1, 0), (0, 2, 0), (1, 1, 0), (3, 2, 2) })
                list.Add(CalendarViewModel.ImportSummary(a, u, s));
            list.Add(vm.DeletePrompt(Local("Dentist", Far)).Replace("Dentist", string.Empty, StringComparison.Ordinal));

            var invite = Invite("", length: TimeSpan.FromHours(2));
            invite.Summary = string.Empty;
            invite.Location = string.Empty;
            invite.OrganizerName = string.Empty;
            invite.RecurrenceRule = "FREQ=WEEKLY;INTERVAL=2;BYDAY=MO;UNTIL=20311231";
            invite.Attendees = [new EventAttendee { Email = "", Kind = AttendeeKind.Optional }, new EventAttendee { Email = "", Kind = AttendeeKind.Resource }];
            list.AddRange([invite.DisplayLine, invite.LabeledLine, invite.WhenText, invite.StatusText, invite.DetailText]);
            var local = Local("", DateTime.Today, allDay: true);
            list.AddRange([local.DisplayLine, local.WhenText, local.StatusText, local.DetailText, new CalendarEvent().WhenText, new CalendarEvent().DetailText]);
            foreach (CalendarResponseStatus status in Enum.GetValues<CalendarResponseStatus>())
                list.Add(CalendarEvent.StatusName(status));
            foreach (var rrule in PseudoRules)
                list.Add(RecurrenceRule.Parse(rrule)!.Describe());
            list.Add(new MonthCell(DateTime.Today, DateTime.Today.Month, []).AccessibleName);
            list.Add(new MonthCell(Far.Date, Far.Month, [Invite("")]).AccessibleName);
            list.Add(new MonthCell(Far.Date, Far.Month, []).DayDetail.Split('\n')[1]); // the first line is the date
            list.Add(new IcsModel().BriefSummary);
            list.Add(RegionalDates.LongDateAndTimeShown(Far));
            var account = Guid.NewGuid();
            foreach (var del in TrueAndFalse)
            {
                list.Add(CalendarChangeRefusal.ReadOnlyCalendarReason(new CalendarEvent { AccountId = account, IsGraph = true, CalendarId = "c" },
                    [new CalendarSourceInfo(account, "c", "", false)], del)!);
            }
            foreach (var kind in new[] { "birthday", "outofoffice", "focustime", "workinglocation", "fromgmail", null })
                list.Add(CalendarChangeRefusal.GoogleKindMessage(kind).Replace("Google", string.Empty, StringComparison.Ordinal)
                    .Replace("Gmail", string.Empty, StringComparison.Ordinal));
            list.Add(CalendarChangeRefusal.GenericFailure);
            return list;
        });
        foreach (var text in texts)
            Assert.False(UiLanguage.HasEnglishOutsideStrings(text), text);
    }

    [Fact]
    public void TheSoundThemeAndMailTextComesFromStrings()
    {
        var texts = Pseudo(() => new List<string>
        {
            SoundSchemeUpdateCheck.Notice(["Rain"]).Replace("Rain", string.Empty, StringComparison.Ordinal),
            SoundSchemeUpdateCheck.Notice(["Rain", "Wind", "Sea"]).Replace("Rain", "", StringComparison.Ordinal).Replace("Wind", "", StringComparison.Ordinal).Replace("Sea", "", StringComparison.Ordinal),
            SoundSchemeFile.TooLarge, SoundRef.None.DisplayName, SoundRef.BuiltIn("arrived", "wood").DisplayName,
            new SoundEventRow(SoundCatalog.Info(SoundEvent.NewMail), new SoundChoice("none", Strings.SettingsVm_SoundNone)).AccessibleName,
            ThemeService.BuiltInThemeName("system")!, ThemeService.BuiltInThemeName("high-contrast")!,
            ImapMailService.InboxCannotBeDeleted, ImapMailService.StandardFolderCannotBeDeleted, ImapMailService.StandardFolderCannotBeRenamed,
            new TrashFolderNotFoundException().Message, new AccountNotConnectedException().Message,
            Strings.MailService_MessageGone, Strings.Pop3_OnlineMode, Strings.Pop3_OriginalNotKept, Strings.Outbox_OnlineMode,
            Assert.Throws<ArgumentException>(() => Pop3MailService.ValidateName("", null, [], null)).Message,
        });
        foreach (var text in texts)
            Assert.False(UiLanguage.HasEnglishOutsideStrings(text), text);
    }

    // ── Source scans ─────────────────────────────────────────────────────────

    [Fact]
    public void TheCalendarViewModelTypesNoEnglishIntoAnnouncements()
    {
        var source = File.ReadAllText(Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail", "ViewModels", "CalendarViewModel.cs"));
        var literal = Regex.Matches(source, @"Announce\(\s*[$@]*""").Select(m => m.Value).ToList();
        Assert.True(literal.Count == 0, "English typed into an announcement: " + string.Join(", ", literal));
        var fromStrings = Regex.Count(source, @"Announce\(\s*(Strings\.|StringsHelper\.)");
        Assert.True(fromStrings >= 20, $"Only {fromStrings} announcements from Strings were found; the scan is not seeing them.");
        // No hand-made plural is left.
        Assert.DoesNotContain("== 1 ? \"\" : \"s\"", source, StringComparison.Ordinal);
    }

    [Fact]
    public void TheModelsAndServicesTypeNoEnglishIntoWhatTheyShow()
    {
        // The words each file used to type in, which must now come from Strings.
        (string File, string[] Gone, string Present, int AtLeast)[] scans =
        [
            ("Models/CalendarEvent.cs", ["\"Calendar event\"", "\"today\"", "\"Today\"", "\"Appointment\"", "\"When: ", "ResponseStatus.ToString()"], @"Strings\.CalendarEvent_", 30),
            ("Models/SoundCatalog.cs", ["\"Message sent\"", "\"Soft bell\"", "\"A rule matched\""], @"Strings\.SoundCatalog_", 37),
            ("Services/ThemeService.cs", ["\"System\"", "\"High Contrast\"", "\" (imported)\"", "\"System, showing"], @"Strings\.ThemeService_", 12),
            ("Models/ThemeDefinition.cs", ["\"The file is empty.\"", "is not a hex color"], @"Strings\.ThemeDefinition_", 15),
            ("Services/SoundService.cs", ["\"QuickMail can play WAV", "Choose a shorter", "SoundService_CustomSoundFileName"], @"Strings\.SoundService_", 6),
            ("Services/Pop3MailService.cs", ["\"A folder needs a name.\"", "--online mode runs without"], @"Strings\.Pop3_", 15),
            ("Services/ImapMailService.cs", ["so it can't be deleted.\"", "no longer on the server"], @"Strings\.(Imap|MailService)_", 14),
            ("Services/CalendarChangeRefusal.cs", ["\"Could not update", "doesn't let other programs"], @"Strings\.CalendarRefusal_", 13),
        ];
        foreach (var (file, gone, present, atLeast) in scans)
        {
            // Comments may quote the English they describe; only code is scanned.
            var source = string.Join('\n', File.ReadAllLines(Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail", file))
                .Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));
            foreach (var g in gone)
                Assert.False(source.Contains(g, StringComparison.Ordinal), $"{file} still types {g}.");
            var count = Regex.Count(source, present);
            Assert.True(count >= atLeast, $"{file}: only {count} uses of {present} were found; the scan is not seeing them.");
        }
    }
}

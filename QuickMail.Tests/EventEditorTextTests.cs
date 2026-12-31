using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The appointment editor's text, now from Strings.resx (#1313, phase 2). Pins the English word for
/// word, reads it under the pseudo-language so none of it can go back to being fixed in English, and
/// scans the window's code for a literal palette title or announcement. Windowless: only the view
/// model, a static helper of the window and the source file are used.
/// </summary>
public class EventEditorTextTests
{
    // Runs code in a UI language with US English formats, then puts both cultures back. They are per
    // thread (async-local), so parallel tests are unaffected.
    private static T With<T>(string uiCulture, Func<T> body)
    {
        var (ui, fmt) = (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture);
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(uiCulture);
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        try { return body(); }
        finally { (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture) = (ui, fmt); }
    }

    private static T English<T>(Func<T> body) => With("en-US", body);

    private static readonly DateTime Start = new(2026, 9, 21, 10, 0, 0);

    private static EventEditorViewModel New(string title = "Planning") => new(Start) { Title = title };

    private static EventEditorViewModel WithAccount()
    {
        var vm = new EventEditorViewModel(Start, [new CalendarSaveTarget("Work (default calendar)", Guid.NewGuid())])
        {
            Title = "Planning",
        };
        vm.SelectedTargetIndex = 1;
        return vm;
    }

    private static CalendarEvent Stored(string? rule = null, DateTime? occurrence = null) => new()
    {
        Uid = "local-1",
        AccountId = CalendarEvent.LocalAccountId,
        Summary = "Planning",
        StartTimeTicks = Start.ToUniversalTime().Ticks,
        EndTimeTicks = Start.AddHours(1).ToUniversalTime().Ticks,
        RecurrenceRule = rule,
        OccurrenceStart = occurrence,
    };

    private static string Error(EventEditorViewModel vm)
    {
        Assert.False(vm.TryBuildEvent(out _, out var error));
        return error;
    }

    [Fact]
    public void TheWindowTitleSaysNewOrEdit()
    {
        Assert.Equal("New appointment", English(() => New().WindowTitle));
        Assert.Equal("Edit appointment", English(() => new EventEditorViewModel(Stored()).WindowTitle));
    }

    [Fact]
    public void TheCalendarFieldsKeepTheirEnglish()
    {
        Assert.Equal("Local Calendar (this computer)", English(() => New().SaveTargetLabels[0]));
        Assert.Equal("Local", English(() => new EventEditorViewModel(Stored()).EditCalendarLabel));
        Assert.Equal("Work (default calendar)",
            English(() => StringsHelper.Format(Strings.EventEditor_DefaultCalendarTarget, "Work")));
    }

    private static readonly Guid Work = Guid.NewGuid();

    private static CalendarEvent On(Guid account, string calendarName = "") => new()
    {
        Uid = "x", AccountId = account, CalendarName = calendarName,
    };

    [Fact]
    public void TheCalendarListAndTheEditorNameTheSameCalendarsInEnglish()
    {
        var labels = new Dictionary<Guid, string> { [Work] = "Apple" };
        Assert.Equal("Local", English(() => CalendarViewModel.SourceLabelFor(On(CalendarEvent.LocalAccountId), labels)));
        Assert.Equal("Apple", English(() => CalendarViewModel.SourceLabelFor(On(Work), labels)));
        Assert.Equal("Apple: Family", English(() => CalendarViewModel.SourceLabelFor(On(Work, " Family "), labels)));
        Assert.Equal("Account: Family", English(() => CalendarViewModel.SourceLabelFor(On(Guid.NewGuid(), "Family"), labels)));
        // The editor's fallback for an unstamped local appointment is the list's own word.
        Assert.Equal(English(() => CalendarViewModel.SourceLabelFor(On(CalendarEvent.LocalAccountId), labels)),
            English(() => new EventEditorViewModel(Stored()).EditCalendarLabel));
    }

    [Fact]
    public void TheInviteHelpTextDependsOnWhoOrganizes()
    {
        Assert.Equal("Email addresses of the people to invite, separated by semicolons.",
            English(() => new EventEditorViewModel(Stored()).InviteHelpText));
        Assert.Equal("The people invited by the organizer. Only the organizer can change who is invited.",
            English(() => new EventEditorViewModel(Stored(), userOrganizes: false).InviteHelpText));
    }

    [Theory]
    [InlineData(1, 1, "days")]
    [InlineData(1, 2, "days")]
    [InlineData(2, 1, "weeks")]
    [InlineData(2, 3, "weeks")]
    [InlineData(3, 1, "months")]
    [InlineData(3, 6, "months")]
    [InlineData(4, 1, "years")]
    [InlineData(4, 2, "years")]
    [InlineData(0, 1, "")]
    public void TheRepeatUnitIsTheSameEnglishWordForOneAndForMore(int repeatIndex, int interval, string expected) =>
        Assert.Equal(expected, English(() => new EventEditorViewModel(Start) { RepeatIndex = repeatIndex, RepeatInterval = interval }.RepeatUnitLabel));

    [Fact]
    public void ChangingTheIntervalTellsTheUnitToReadAgain()
    {
        var vm = new EventEditorViewModel(Start) { RepeatIndex = 1 };
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        vm.RepeatInterval = 2;
        Assert.Contains(nameof(EventEditorViewModel.RepeatUnitLabel), changed);
    }

    [Fact]
    public void EachRefusedSaveSaysWhyInItsEnglish()
    {
        Assert.Equal("Title is required.", English(() => Error(New("  "))));

        Assert.Equal("The end time is before the start time.", English(() =>
        {
            var vm = New();
            vm.End = Start.AddHours(-1);
            return Error(vm);
        }));

        Assert.Equal("The end date is before the start date.", English(() =>
        {
            var vm = New();
            vm.IsAllDay = true;
            vm.End = Start.Date.AddDays(-1);
            return Error(vm);
        }));

        Assert.Equal("Repeat interval must be at least 1.", English(() =>
        {
            var vm = New();
            vm.RepeatIndex = 1;
            vm.RepeatInterval = 0;
            return Error(vm);
        }));

        Assert.Equal("The repeat end date is before the start date.", English(() =>
        {
            var vm = New();
            vm.RepeatIndex = 1;
            vm.RepeatUntil = Start.AddDays(-2);
            return Error(vm);
        }));

        Assert.Equal("Repeating appointments can only be saved to Local Calendar for now.", English(() =>
        {
            var vm = WithAccount();
            vm.RepeatIndex = 1;
            return Error(vm);
        }));

        Assert.Equal("bob is not an email address. Separate addresses with semicolons.", English(() =>
        {
            var vm = WithAccount();
            vm.InviteText = "bob";
            return Error(vm);
        }));

        Assert.Equal("To invite people, save the appointment to an online calendar (iCloud, Google or Microsoft), not Local Calendar.",
            English(() =>
            {
                var vm = New();
                vm.InviteText = "ann@example.com";
                return Error(vm);
            }));

        Assert.Equal("Only the whole meeting can have people invited. Remove the people from Invite, or change all events in the series.",
            English(() =>
            {
                var vm = new EventEditorViewModel(Stored("FREQ=DAILY", Start));
                Assert.True(vm.IsDetachSave);
                vm.InviteText = "ann@example.com";
                return Error(vm);
            }));
    }

    [Fact]
    public void TheOpeningTipIsOneWholePassageForEachKindOfEdit()
    {
        const string common = "Tab through the fields. In a date or time field, use the up and down arrows to change " +
                              "the value, or type one. Press Control plus Enter to save, Escape to cancel.";
        Assert.Equal(common, English(() => EventEditorWindow.OpeningHint(recurringEdit: false)));
        Assert.Equal("This is a repeating event. Choose what to change: this event only, or all events in the series. " + common,
            English(() => EventEditorWindow.OpeningHint(recurringEdit: true)));
    }

    [Fact]
    public void TheTextIsReadInTheUiLanguage()
    {
        var texts = With(UiLanguage.PseudoLocale, () => new[]
        {
            New().WindowTitle,
            New().SaveTargetLabels[0],
            new EventEditorViewModel(Stored()).EditCalendarLabel,
            new EventEditorViewModel(Stored()).InviteHelpText,
            new EventEditorViewModel(Start) { RepeatIndex = 3, RepeatInterval = 2 }.RepeatUnitLabel,
            Error(New(" ")),
            EventEditorWindow.OpeningHint(recurringEdit: true),
            CalendarViewModel.SourceLabelFor(On(CalendarEvent.LocalAccountId), []),
            CalendarViewModel.SourceLabelFor(On(Guid.NewGuid(), "1"), []),
            StringsHelper.Format(Strings.EventEditor_DefaultCalendarTarget, "1"),
        });

        foreach (var text in texts)
            Assert.False(UiLanguage.HasEnglishOutsideStrings(text), text);
    }

    [Fact]
    public void TheWindowsCodeTypesNoEnglishIntoTitlesDescriptionsOrAnnouncements()
    {
        // The palette titles and the announcements come from Strings.resx; a string literal in any
        // of them would be English in every language.
        var source = File.ReadAllText(Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail", "Views", "EventEditorWindow.xaml.cs"));
        var literal = new Regex(@"(?:title:|description:|Announce\(this,)\s*[$@]*""");
        var found = literal.Matches(source).Select(m => m.Value).ToList();
        Assert.True(found.Count == 0, "English typed into EventEditorWindow.xaml.cs: " + string.Join(", ", found));
        Assert.True(Regex.Count(source, @"title:\s*Strings\.") >= 2, "The scan is not seeing the command registrations.");
        Assert.DoesNotContain("TextBoxAddressEntry(InviteBox, \"", source);
    }
}

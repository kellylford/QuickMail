using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The text of Export Settings, Import Settings and Settings Imported, now from Strings.resx (#1313,
/// phase 2): the rebuilt sentences and their plural choices word for word in English, the report's
/// "in place of" lines (once made by editing the preview's text), the pseudo-language reading, and a
/// scan of the three windows' code. Windowless: view models, the importer and source files only.
/// </summary>
public sealed class SettingsTransferTextTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "qm-transfer-text-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private string NewDir(string name) => Directory.CreateDirectory(Path.Combine(_root, name)).FullName;

    private static T With<T>(string uiCulture, Func<T> body)
    {
        var (ui, fmt) = (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture);
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(uiCulture);
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        try { return body(); }
        finally { (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture) = (ui, fmt); }
    }

    private static T English<T>(Func<T> body) => With("en-US", body);

    private ExportSettingsViewModel Exporter(string? profile = null) =>
        new(profile ?? NewDir("p" + Guid.NewGuid().ToString("N")), () => Task.FromResult<IReadOnlyList<CalendarEvent>?>(null),
            new Dictionary<Guid, IReadOnlyDictionary<string, string>>(), "0.8.84", "DESKTOP", () => new DateTime(2026, 12, 20));

    private const string Never = " It never contains passwords or sign-ins. Mail is not included: it comes back from your mail servers, "
                               + "apart from POP3 mail that is not left on the server, and unsent mail in the Outbox.";

    [Fact]
    public void TheExportSummaryKeepsItsEnglish()
    {
        var vm = Exporter();
        Assert.Equal("8 of 8 selected. The file will contain email addresses, server names and signatures, your address book and your Local Calendar." + Never,
            English(() => vm.Summary));

        foreach (var c in vm.Categories) c.IsChecked = c.Info.Category == SettingsCategory.AddressBook;
        Assert.Equal("1 of 8 selected. The file will contain your address book." + Never, English(() => vm.Summary));

        foreach (var c in vm.Categories) c.IsChecked = c.Info.Category is SettingsCategory.Accounts or SettingsCategory.LocalCalendar;
        Assert.Equal("2 of 8 selected. The file will contain email addresses, server names and signatures and your Local Calendar." + Never,
            English(() => vm.Summary));

        foreach (var c in vm.Categories) c.IsChecked = c.Info.Category == SettingsCategory.Keyboard;
        Assert.Equal("1 of 8 selected." + Never, English(() => vm.Summary));
    }

    [Fact]
    public void TheCategoryNamesKeepTheirEnglishAndFollowTheLanguage()
    {
        Assert.Equal(
            ["Accounts and signatures", "Rules, saved views, flags and watched conversations", "Address book", "Message templates",
             "Keyboard shortcuts", "Themes and message list layout", "Local Calendar", "Preferences and custom dictionary"],
            English(() => SettingsCategoryInfo.All.Select(c => c.ToString()).ToList()));
        // The list is made once; its names must still be read in the language on screen.
        Assert.All(With(UiLanguage.PseudoLocale, () => SettingsCategoryInfo.All.Select(c => c.Name).ToList()),
            name => Assert.False(UiLanguage.HasEnglishOutsideStrings(name), name));
    }

    [Theory]
    [InlineData(1, false, "Settings exported. 1 category, ")]
    [InlineData(2, false, "Settings exported. 2 categories, ")]
    [InlineData(2, true, "Settings exported. 2 categories, ")]
    public async Task TheExportReportCountsCategoriesAndSize(int categories, bool calendar, string start)
    {
        var vm = Exporter();
        var wanted = calendar ? new[] { SettingsCategory.Keyboard, SettingsCategory.LocalCalendar }
                              : new[] { SettingsCategory.Keyboard, SettingsCategory.Templates }.Take(categories).ToArray();
        foreach (var c in vm.Categories) c.IsChecked = wanted.Contains(c.Info.Category);
        var (ui, fmt) = (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture);
        CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        string said;
        try { said = await vm.ExportAsync(Path.Combine(NewDir("out" + Guid.NewGuid().ToString("N")), "s.qmsettings")); }
        finally { (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture) = (ui, fmt); }

        Assert.Matches("^" + Regex.Escape(start) + @"\d+ kilobytes\." +
                       (calendar ? Regex.Escape(" The Local Calendar could not be read here and was not included.") : "") + "$", said);
    }

    private static SettingsBundleAccount Source(string name) => new() { Id = Guid.NewGuid(), Username = name + "@example.com", DisplayName = name };

    [Fact]
    public void EachAccountRowSaysWhatWillHappenInItsEnglish()
    {
        string Row(ImportAccountOutcome outcome, ImportAccountReason why = ImportAccountReason.None) =>
            English(() => new ImportAccountRow { Source = Source("Work"), Outcome = outcome, Why = why }.ToString());
        Assert.Equal("Work, already on this computer, settings will be updated", Row(ImportAccountOutcome.Matched));
        Assert.Equal("Work, will be added", Row(ImportAccountOutcome.Added));
        Assert.Equal("Work, will be added; this computer also has this address as a different kind of account",
            Row(ImportAccountOutcome.Added, ImportAccountReason.OtherKind));
        Assert.Equal("Work, not on this computer and not in the file", Row(ImportAccountOutcome.NotInFile));
        Assert.Equal("Work, skipped: it matches more than one account on this computer",
            Row(ImportAccountOutcome.Skipped, ImportAccountReason.Ambiguous));
        Assert.Equal("Work, skipped: the account it belongs to is not being imported",
            Row(ImportAccountOutcome.Skipped, ImportAccountReason.ParentNotImported));
    }

    private static SettingsImportPlan Plan(string device, DateTime exported, bool accounts, int added, int matched) => new()
    {
        Manifest = new SettingsBundleManifest
        {
            DeviceName = device, ExportedUtc = exported,
            Categories = accounts ? [SettingsCategory.Accounts] : [SettingsCategory.Keyboard],
        },
        Accounts = Enumerable.Range(0, added).Select(_ => new ImportAccountRow { Source = Source("A"), Outcome = ImportAccountOutcome.Added })
            .Concat(Enumerable.Range(0, matched).Select(_ => new ImportAccountRow { Source = Source("M"), Outcome = ImportAccountOutcome.Matched }))
            .ToList(),
        IdMap = new Dictionary<Guid, Guid>(),
    };

    private const string Replaces = " Importing replaces the other settings listed with the ones in the file. "
                                  + "A copy of your current settings is kept, and QuickMail restarts to finish.";

    [Theory]
    [InlineData(1, 0, "1 account will be added and 0 accounts updated; no account is removed.")]
    [InlineData(2, 1, "2 accounts will be added and 1 account updated; no account is removed.")]
    public void ThePreviewSummaryCountsAccounts(int added, int matched, string accounts) =>
        Assert.Equal("Settings from DESKTOP. " + accounts + Replaces,
            English(() => Plan("DESKTOP", default, accounts: true, added, matched).Summary));

    [Fact]
    public void ThePreviewSummarySaysWhereAndWhen()
    {
        Assert.Equal("Settings from another computer." + Replaces, English(() => Plan("", default, accounts: false, 0, 0).Summary));
        var saved = English(() => Plan("DESKTOP", new DateTime(2026, 10, 12, 12, 0, 0, DateTimeKind.Utc), accounts: false, 0, 0).Summary);
        Assert.StartsWith("Settings from DESKTOP, saved ", saved, StringComparison.Ordinal);
        Assert.EndsWith("2026." + Replaces, saved, StringComparison.Ordinal);
    }

    [Fact]
    public void TheImportedWindowsTitleAndFirstLineKeepTheirEnglish()
    {
        English(() =>
        {
            var ok = new SettingsImportResult { Succeeded = true, DeviceName = "", Lines = ["x"] };
            Assert.Equal("Settings Imported", ok.Title);
            Assert.Equal("Settings imported from another computer." + Environment.NewLine + "x", ok.Report);
            var failed = new SettingsImportResult { Succeeded = false, Lines = ["why"] };
            Assert.Equal("Settings Not Imported", failed.Title);
            Assert.StartsWith("Settings were not imported.", failed.Report, StringComparison.Ordinal);
            var calendar = new SettingsImportResult { Succeeded = true, CalendarOnly = true };
            Assert.Equal("Local Calendar Imported", calendar.Title);
            Assert.Equal("The Local Calendar from your imported settings.", calendar.Report);
            return 0;
        });
    }

    [Theory]
    [InlineData(0, 0, "Custom sounds: 0 sounds added.")]
    [InlineData(1, 0, "Custom sounds: 1 sound added.")]
    [InlineData(2, 1, "Custom sounds: 2 sounds added, 1 already here kept.")]
    [InlineData(1, 3, "Custom sounds: 1 sound added, 3 already here kept.")]
    public void TheSoundsLineCountsAddedAndKept(int added, int kept, string expected)
    {
        var sounds = English(() => StringsHelper.Count(added, Strings.ImportSettingsVm_Sounds_One, Strings.ImportSettingsVm_Sounds_Other));
        Assert.Equal(expected, English(() => kept > 0
            ? StringsHelper.Count(kept, Strings.SettingsImportedVm_SoundsAddedKept_One, Strings.SettingsImportedVm_SoundsAddedKept_Other, sounds)
            : StringsHelper.Format(Strings.SettingsImportedVm_SoundsAdded, sounds)));
    }

    [Theory]
    [InlineData(1, "Turned off a rule for an account that is not on this computer: A.", "Removed folders of an account that is not on this computer from the saved view: A.", "1 group member synced from a server could not be found here and was left out.")]
    [InlineData(2, "Turned off rules for an account that is not on this computer: A.", "Removed folders of an account that is not on this computer from the saved views: A.", "2 group members synced from a server could not be found here and were left out.")]
    public void TheReportsCountedLinesChooseTheirWords(int n, string rules, string views, string members)
    {
        English(() =>
        {
            Assert.Equal(rules, StringsHelper.Count(n, Strings.SettingsImportedVm_RulesTurnedOff_One, Strings.SettingsImportedVm_RulesTurnedOff_Other, "A"));
            Assert.Equal(views, StringsHelper.Count(n, Strings.SettingsImportedVm_ViewFoldersRemoved_One, Strings.SettingsImportedVm_ViewFoldersRemoved_Other, "A"));
            Assert.Equal(members, StringsHelper.Count(n, Strings.SettingsImportedVm_MembersLeftOut_One, Strings.SettingsImportedVm_MembersLeftOut_Other));
            return 0;
        });
    }

    /// <summary>A file with templates, rules and saved views, imported into a profile that has some of each.</summary>
    private (SettingsImportPlan Plan, SettingsImportResult Result) ImportTemplatesRulesAndViews()
    {
        var desktop = NewDir("desktop");
        File.WriteAllText(Path.Combine(desktop, "templates.json"), "[{\"Title\":\"Thanks\"}]");
        File.WriteAllText(Path.Combine(desktop, "rules.json"), "[{\"Name\":\"A\"},{\"Name\":\"B\"}]");
        File.WriteAllText(Path.Combine(desktop, "views.json"), "[]");
        var bundlePath = Path.Combine(_root, "t.qmsettings");
        using (var stream = File.Create(bundlePath))
            SettingsBundle.Write(new SettingsBundle.ExportInputs
            {
                ProfileDir = desktop,
                Categories = [SettingsCategory.RulesAndViews, SettingsCategory.Templates],
                DeviceName = "DESKTOP",
            }, stream);

        var laptop = NewDir("laptop");
        File.WriteAllText(Path.Combine(laptop, "templates.json"), "[{\"Title\":\"One\"},{\"Title\":\"Two\"}]");
        File.WriteAllText(Path.Combine(laptop, "rules.json"), "[{\"Name\":\"C\"}]");
        return English(() => (SettingsImporter.Plan(SettingsBundle.Open(bundlePath), laptop),
                              SettingsImporter.Apply(SettingsBundle.Open(bundlePath), laptop, new DateTime(2026, 12, 20, 9, 0, 0))));
    }

    [Fact]
    public void ThePreviewSaysReplacingAndTheReportSaysInPlaceOf()
    {
        var (plan, result) = ImportTemplatesRulesAndViews();
        Assert.Equal(
            ["Rules, saved views, flags and watched conversations: 2 rules and 0 saved views, replacing the 1 and 0 here",
             "Message templates: 1 template, replacing the 2 here"],
            plan.CategoryLines);
        var lines = English(() => result.ReportLines);
        Assert.Contains("Rules, saved views, flags and watched conversations: 2 rules and 0 saved views, in place of the 1 and 0 here", lines);
        Assert.Contains("Message templates: 1 template, in place of the 2 here", lines);
        Assert.StartsWith("A copy of your previous settings is in the folder backup-", lines[^1], StringComparison.Ordinal);
    }

    [Fact]
    public void TheTextIsReadInTheUiLanguage()
    {
        var texts = With(UiLanguage.PseudoLocale, () =>
        {
            var vm = Exporter();
            var list = new List<string>
            {
                vm.Summary,
                Plan("1", default, accounts: true, 2, 1).Summary,
                new ImportAccountRow { Source = Source("1"), Outcome = ImportAccountOutcome.Matched }.ToString(),
                new SettingsImportResult { Succeeded = true, DeviceName = "1" }.Report,
                new SettingsImportResult { Succeeded = false }.Title,
                Strings.SettingsImported_SignInHint,
            };
            return list;
        });
        foreach (var text in texts)
            Assert.False(UiLanguage.HasEnglishOutsideStrings(text), text);
    }

    [Fact]
    public void ThePreviewAndReportLinesAreReadInTheUiLanguage()
    {
        var desktop = NewDir("d2");
        File.WriteAllText(Path.Combine(desktop, "templates.json"), "[{\"Title\":\"Thanks\"}]");
        var bundlePath = Path.Combine(_root, "t2.qmsettings");
        using (var stream = File.Create(bundlePath))
            SettingsBundle.Write(new SettingsBundle.ExportInputs { ProfileDir = desktop, Categories = [SettingsCategory.Templates] }, stream);
        var laptop = NewDir("l2");
        var lines = With(UiLanguage.PseudoLocale, () =>
            SettingsImporter.Plan(SettingsBundle.Open(bundlePath), laptop).CategoryLines
                .Concat(SettingsImporter.Apply(SettingsBundle.Open(bundlePath), laptop, new DateTime(2026, 12, 20)).ReportLines)
                .ToList());
        Assert.NotEmpty(lines);
        foreach (var text in lines)
            Assert.False(UiLanguage.HasEnglishOutsideStrings(text), text);
    }

    /// <summary>A plan with every category and some sounds, from counts, as Plan makes it.</summary>
    private static SettingsImportPlan EveryCategory() => new()
    {
        Manifest = new SettingsBundleManifest { Categories = [.. SettingsCategoryInfo.All.Select(c => c.Category)] },
        Accounts = [],
        IdMap = new Dictionary<Guid, Guid>(),
        Categories =
        [
            new(SettingsCategory.Accounts, [2]),
            new(SettingsCategory.RulesAndViews, [1, 2, 3, 0]),
            new(SettingsCategory.AddressBook, [1, 2, 0, 1]),
            new(SettingsCategory.Templates, [0, 1]),
            new(SettingsCategory.Keyboard, [1, 0]),
            new(SettingsCategory.Appearance, [2, 1]),
            new(SettingsCategory.LocalCalendar, [1]),
            new(SettingsCategory.Preferences, []),
        ],
        SoundsToAdd = 3,
    };

    // Word for word what the preview said before its text moved to Strings.resx.
    [Fact]
    public void ThePreviewLinesForEveryCategoryKeepTheirEnglish() =>
        Assert.Equal(
            ["Accounts and signatures: 2 accounts, none removed",
             "Rules, saved views, flags and watched conversations: 1 rule and 2 saved views, replacing the 3 and 0 here",
             "Address book: 1 contact and 2 groups, replacing the 0 and 1 here; synced contacts are kept",
             "Message templates: 0 templates, replacing the 1 here",
             "Keyboard shortcuts: 1 customized shortcut, replacing the 0 here",
             "Themes and message list layout: 2 custom themes, replacing the 1 here",
             "Local Calendar: 1 appointment, added or updated, never removed",
             "Preferences and custom dictionary: replaced, including every sound scheme here, apart from settings that belong to this computer",
             "Custom sounds: 3 sounds, added; any with the same name as one here keeps the one here"],
            English(() => EveryCategory().CategoryLines));

    // The report says the categories that replace something as done, from the same counts.
    [Fact]
    public void TheDoneLinesKeepTheirEnglish()
    {
        var plan = EveryCategory();
        string Done(SettingsCategory category) => English(() => new ImportReportLine
        {
            Kind = ImportReportKind.Category, Category = category,
            Counts = [.. plan.Categories.Single(c => c.Category == category).Counts],
        }.ToText());
        Assert.Equal("Rules, saved views, flags and watched conversations: 1 rule and 2 saved views, in place of the 3 and 0 here", Done(SettingsCategory.RulesAndViews));
        Assert.Equal("Message templates: 0 templates, in place of the 1 here", Done(SettingsCategory.Templates));
        Assert.Equal("Keyboard shortcuts: 1 customized shortcut, in place of the 0 here", Done(SettingsCategory.Keyboard));
        Assert.Equal("Themes and message list layout: 2 custom themes, in place of the 1 here", Done(SettingsCategory.Appearance));
    }

    /// <summary>One line of every kind the report can hold, with the English it said before #1313.</summary>
    public static TheoryData<ImportReportLine, string> EveryReportLine() => new()
    {
        { ImportReportLine.Of(ImportReportKind.Accounts, [1, 0]), "Accounts: 1 account added, 0 accounts updated." },
        { ImportReportLine.Of(ImportReportKind.Accounts, [2, 1]), "Accounts: 2 accounts added, 1 account updated." },
        { ImportReportLine.Of(ImportReportKind.AccountNotImported, [(int)ImportAccountReason.Ambiguous], "Work"),
            "Work was not imported: it matches more than one account on this computer." },
        { ImportReportLine.Of(ImportReportKind.AccountNotImported, [(int)ImportAccountReason.ParentNotImported], "Shared"),
            "Shared was not imported: the account it belongs to is not being imported." },
        { ImportReportLine.Of(ImportReportKind.Preferences), "Preferences and custom dictionary: updated. Settings that belong to this computer were kept." },
        { ImportReportLine.Of(ImportReportKind.Sounds, [1, 0]), "Custom sounds: 1 sound added." },
        { ImportReportLine.Of(ImportReportKind.Sounds, [0, 1]), "Custom sounds: 0 sounds added, 1 already here kept." },
        { ImportReportLine.Of(ImportReportKind.RulesTurnedOff, "A"), "Turned off a rule for an account that is not on this computer: A." },
        { ImportReportLine.Of(ImportReportKind.RulesTurnedOff, "A", "B"), "Turned off rules for an account that is not on this computer: A, B." },
        { ImportReportLine.Of(ImportReportKind.ViewFoldersRemoved, "V"), "Removed folders of an account that is not on this computer from the saved view: V." },
        { ImportReportLine.Of(ImportReportKind.ViewFoldersRemoved, "V", "W"), "Removed folders of an account that is not on this computer from the saved views: V, W." },
        { ImportReportLine.Of(ImportReportKind.AccountNotImported, [99], "Work"), "Work was not imported." },
        { ImportReportLine.Of(ImportReportKind.AddressBook, [1, 2, 0]), "Address book: 1 contact, 2 groups." },
        { ImportReportLine.Of(ImportReportKind.AddressBook, [2, 1, 1]),
            "Address book: 2 contacts, 1 group. 1 group member synced from a server could not be found here and was left out." },
        { ImportReportLine.Of(ImportReportKind.Calendar, [2, 1]), "Local Calendar: 2 appointments added, 1 updated." },
        { ImportReportLine.Of(ImportReportKind.CalendarFailedKept, "pending-calendar.failed.ics"),
            "Local Calendar: the appointments could not be added. They are kept in pending-calendar.failed.ics in your QuickMail data folder; File, Import Calendar File can bring them in." },
        { ImportReportLine.Of(ImportReportKind.CalendarFailed), "Local Calendar: the appointments could not be added." },
        { ImportReportLine.Of(ImportReportKind.BackupIn, "backup-1"), "A copy of your previous settings is in the folder backup-1 in your QuickMail data folder." },
        { ImportReportLine.Of(ImportReportKind.CouldNotComplete, "Disk full."), "The import could not be completed. Disk full." },
        { ImportReportLine.Of(ImportReportKind.CouldNotReadCurrent, "Denied."),
            "Your current settings could not be read before importing, so nothing was changed. Denied." },
        { ImportReportLine.Of(ImportReportKind.CouldNotCopyCurrent, "Denied."),
            "Your current settings could not be copied before importing, so nothing was changed. Denied." },
        { ImportReportLine.Of(ImportReportKind.FailedRestored, "backup-1", "Why."),
            "The import failed and your previous settings were restored from backup-1. Why." },
        { ImportReportLine.Of(ImportReportKind.FailedNotRestored, "backup-1", "Why.", "rules.json", "views.json"),
            "The import failed, and these could not be put back: rules.json, views.json. Copy them back by hand from the folder backup-1 in your QuickMail data folder, with QuickMail closed. Why." },
        { ImportReportLine.Of(ImportReportKind.NotASettingsFile), "This file could not be read as a QuickMail settings file." },
        { ImportReportLine.Of(ImportReportKind.Damaged, "rules.json"), "This settings file is damaged: rules.json could not be read." },
        { ImportReportLine.Of(ImportReportKind.MadeByNewer, ""), "This file was made by a newer version of QuickMail. Update QuickMail and try again." },
        { ImportReportLine.Of(ImportReportKind.MadeByNewer, "9.9.9"), "This file was made by a newer version of QuickMail (9.9.9). Update QuickMail and try again." },
        { ImportReportLine.Of(ImportReportKind.CouldNotOpen, "Gone."), "The file could not be opened. Gone." },
    };

    [Theory]
    [MemberData(nameof(EveryReportLine))]
    public void EveryReportLineKeepsItsEnglish(ImportReportLine line, string english) =>
        Assert.Equal(english, English(line.ToText));

    [Theory]
    [MemberData(nameof(EveryReportLine))]
    public void EveryReportLineIsReadInTheUiLanguage(ImportReportLine line, string english)
    {
        _ = english;
        var text = With(UiLanguage.PseudoLocale, line.ToText);
        Assert.False(UiLanguage.HasEnglishOutsideStrings(text), text);
    }

    // The import runs at startup before the UI language is applied, and can change it: the result is
    // written as data and worded only when the Settings Imported window reads it.
    [Fact]
    public void AResultWrittenInOneLanguageIsReadInTheOther()
    {
        var (_, result) = ImportTemplatesRulesAndViews();
        result.Entries.Add(ImportReportLine.Of(ImportReportKind.AccountNotImported, [(int)ImportAccountReason.Ambiguous], "Work"));
        var json = English(() => JsonSerializer.Serialize(result));
        Assert.DoesNotContain("in place of", json, StringComparison.Ordinal);

        var read = JsonSerializer.Deserialize<SettingsImportResult>(json)!;
        var pseudo = With(UiLanguage.PseudoLocale, () => read.Report.Split(Environment.NewLine).Append(read.Title).ToList());
        Assert.True(pseudo.Count > 4);
        foreach (var text in pseudo)
            Assert.False(UiLanguage.HasEnglishOutsideStrings(text), text);

        var english = English(() => read.Report);
        Assert.StartsWith("Settings imported from DESKTOP." + Environment.NewLine, english, StringComparison.Ordinal);
        Assert.Contains("Work was not imported: it matches more than one account on this computer.", english, StringComparison.Ordinal);
    }

    // A file from a build before #1313 kept its lines as words: they are shown as they were.
    [Fact]
    public void AResultFromAnOlderBuildStillReads()
    {
        var old = JsonSerializer.Deserialize<SettingsImportResult>(
            """{"Succeeded":true,"DeviceName":"","BackupFolder":"b","Lines":["Old line."],"AccountsNeedingSignIn":[],"Heading":""}""")!;
        Assert.Equal("Settings imported from another computer." + Environment.NewLine + "Old line.", English(() => old.Report));
        Assert.Equal("Settings Imported", English(() => old.Title));

        var calendar = JsonSerializer.Deserialize<SettingsImportResult>(
            """{"Succeeded":true,"Lines":["Local Calendar: 1 appointment added, 0 updated."],"Heading":"The Local Calendar from your imported settings."}""")!;
        Assert.Equal("Local Calendar Imported", English(() => calendar.Title));
        Assert.Equal("The Local Calendar from your imported settings." + Environment.NewLine + "Local Calendar: 1 appointment added, 0 updated.",
            English(() => calendar.Report));
    }

    // A line kind or category this build does not know (one from a newer build) is left out; the rest
    // of the report, and the accounts to sign in, still show.
    [Fact]
    public void AResultWithAnUnknownLineKeepsTheRest()
    {
        var profile = NewDir("unknown");
        var account = Guid.NewGuid();
        File.WriteAllText(Path.Combine(profile, SettingsImporter.ResultFileName),
            "{\"Succeeded\":true,\"DeviceName\":\"DESKTOP\",\"AccountsNeedingSignIn\":[\"" + account + "\"],\"Entries\":["
            + """{"Kind":"SomethingNew","Category":"Templates","Counts":[],"Names":[]},"""
            + """{"Kind":"Category","Category":"SomethingElse","Counts":[1,2],"Names":[]},"""
            + """{"Kind":99,"Category":99,"Counts":[],"Names":[]},"""
            + """{"Kind":"Preferences","Category":"Accounts","Counts":[],"Names":[]},"""
            + """{"Kind":"BackupIn","Category":"Accounts","Counts":[],"Names":["backup-1"]}]}""");
        var result = SettingsImporter.TakeResult(profile);
        Assert.NotNull(result);
        Assert.Equal([account], result.AccountsNeedingSignIn);
        Assert.Equal(
            ["Preferences and custom dictionary: updated. Settings that belong to this computer were kept.",
             "A copy of your previous settings is in the folder backup-1 in your QuickMail data folder."],
            English(() => result.ReportLines));
    }

    // A Local Calendar line recorded after the import, into a result an older build wrote, goes before
    // the line that says where the backup is, as it did when every line was text.
    [Fact]
    public void TheCalendarLineGoesBeforeTheBackupLineInAnOlderResult()
    {
        var profile = NewDir("old-calendar");
        File.WriteAllText(Path.Combine(profile, SettingsImporter.ResultFileName),
            """{"Succeeded":true,"DeviceName":"DESKTOP","Lines":["Message templates: 1 template, in place of the 2 here","A copy of your previous settings is in the folder backup-1 in your QuickMail data folder."],"Heading":""}""");
        SettingsImporter.AppendResultLine(profile, ImportReportLine.Of(ImportReportKind.Calendar, [2, 1]));
        var result = SettingsImporter.TakeResult(profile)!;
        Assert.Equal(
            ["Message templates: 1 template, in place of the 2 here",
             "Local Calendar: 2 appointments added, 1 updated.",
             "A copy of your previous settings is in the folder backup-1 in your QuickMail data folder."],
            English(() => result.ReportLines));
    }

    [Fact]
    public void TheCalendarLineGoesBeforeTheBackupLine()
    {
        var profile = NewDir("new-calendar");
        File.WriteAllText(Path.Combine(profile, SettingsImporter.ResultFileName), JsonSerializer.Serialize(new SettingsImportResult
        {
            Succeeded = true,
            Entries = [ImportReportLine.Of(ImportReportKind.Preferences), ImportReportLine.Of(ImportReportKind.BackupIn, "backup-1")],
        }));
        SettingsImporter.AppendResultLine(profile, ImportReportLine.Of(ImportReportKind.CalendarFailed));
        var result = SettingsImporter.TakeResult(profile)!;
        Assert.Equal(
            ["Preferences and custom dictionary: updated. Settings that belong to this computer were kept.",
             "Local Calendar: the appointments could not be added.",
             "A copy of your previous settings is in the folder backup-1 in your QuickMail data folder."],
            English(() => result.ReportLines));

        // With no result waiting, the calendar's is its own.
        var alone = NewDir("calendar-alone");
        SettingsImporter.AppendResultLine(alone, ImportReportLine.Of(ImportReportKind.Calendar, [1, 0]));
        var own = SettingsImporter.TakeResult(alone)!;
        Assert.Equal("Local Calendar Imported", English(() => own.Title));
        Assert.Equal("The Local Calendar from your imported settings." + Environment.NewLine + "Local Calendar: 1 appointment added, 0 updated.",
            English(() => own.Report));
    }

    // Names are stored one by one, never joined into one string in the language of the moment.
    [Fact]
    public void ListsAreStoredAsSeparateNames()
    {
        var failed = new SettingsImportFailedException("backup-1", ["rules.json", "views.json"], new IOException("Why."));
        Assert.Equal(["backup-1", "Why.", "rules.json", "views.json"], failed.Line.Names);
        var restored = new SettingsImportFailedException("backup-1", [], new IOException("Why."));
        Assert.Equal(ImportReportKind.FailedRestored, restored.Line.Kind);
        Assert.Equal(["backup-1", "Why."], restored.Line.Names);
    }

    [Theory]
    [InlineData("ExportSettingsWindow.xaml.cs", 2)]
    [InlineData("ImportSettingsWindow.xaml.cs", 2)]
    [InlineData("SettingsImportedWindow.xaml.cs", 3)]
    public void TheWindowsCodeTypesNoEnglishIntoTitlesDescriptionsOrAnnouncements(string file, int commands)
    {
        var source = File.ReadAllText(Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail", "Views", file));
        var literal = new Regex(@"(?:title:|description:|Announce\(this,|Title = )\s*[$@]*""");
        var found = literal.Matches(source).Select(m => m.Value).ToList();
        Assert.True(found.Count == 0, $"English typed into {file}: " + string.Join(", ", found));
        Assert.True(Regex.Count(source, @"title:\s*Strings\.") >= commands, "The scan is not seeing the command registrations.");
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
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
        string Row(ImportAccountOutcome outcome, string reason = "") =>
            English(() => new ImportAccountRow { Source = Source("Work"), Outcome = outcome, Reason = reason }.ToString());
        Assert.Equal("Work, already on this computer, settings will be updated", Row(ImportAccountOutcome.Matched));
        Assert.Equal("Work, will be added", Row(ImportAccountOutcome.Added));
        Assert.Equal("Work, will be added; this computer also has this address as a different kind of account",
            Row(ImportAccountOutcome.Added, English(() => Strings.ImportSettingsVm_ReasonOtherKind)));
        Assert.Equal("Work, not on this computer and not in the file", Row(ImportAccountOutcome.NotInFile));
        Assert.Equal("Work, skipped: it matches more than one account on this computer",
            Row(ImportAccountOutcome.Skipped, English(() => Strings.ImportSettingsVm_ReasonAmbiguous)));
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
        CategoryLines = [],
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
            var calendar = new SettingsImportResult { Succeeded = true, Heading = "h" };
            Assert.Equal("Local Calendar Imported", calendar.Title);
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
        Assert.Contains("Rules, saved views, flags and watched conversations: 2 rules and 0 saved views, in place of the 1 and 0 here", result.Lines);
        Assert.Contains("Message templates: 1 template, in place of the 2 here", result.Lines);
        Assert.StartsWith("A copy of your previous settings is in the folder backup-", result.Lines[^1], StringComparison.Ordinal);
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
                .Concat(SettingsImporter.Apply(SettingsBundle.Open(bundlePath), laptop, new DateTime(2026, 12, 20)).Lines)
                .ToList());
        Assert.NotEmpty(lines);
        foreach (var text in lines)
            Assert.False(UiLanguage.HasEnglishOutsideStrings(text), text);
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

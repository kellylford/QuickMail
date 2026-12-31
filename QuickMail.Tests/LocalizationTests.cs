using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Localization groundwork (#1313, phase 1): the UILanguage setting, how it resolves at startup,
/// the Strings resources and StringsHelper. Nothing here may change what an English user sees or
/// hears.
/// </summary>
public class LocalizationTests
{
    private static ProfileContext TempProfile() =>
        new(Path.Combine(Path.GetTempPath(), $"QM-Localization-{Guid.NewGuid():N}"));

    // Runs code with this thread's UI culture set, then puts it back. CurrentUICulture is per
    // thread (async-local), so parallel tests are unaffected.
    private static T WithUiCulture<T>(string name, Func<T> body)
    {
        var saved = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(name);
        try { return body(); }
        finally { CultureInfo.CurrentUICulture = saved; }
    }

    // ── The setting ──────────────────────────────────────────────────────────

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("   ", "")]
    [InlineData("en", "en")]
    [InlineData(" EN ", "en")]
    [InlineData("nl", "")]      // not offered until a Dutch translation is reviewed
    [InlineData("xx-bogus", "")]
    public void NormalizeKeepsOnlyOfferedLanguages(string? value, string expected) =>
        Assert.Equal(expected, UiLanguage.Normalize(value, ["en"]));

    [Fact]
    public void NormalizeStoresTheTagAsListed()
    {
        Assert.Equal("nl", UiLanguage.Normalize("NL", ["en", "nl"]));
        Assert.Equal("pt-BR", UiLanguage.Normalize("pt-br", ["en", "pt-BR"]));
    }

    [Fact]
    public void ResolveFollowingWindowsLeavesTheCultureAlone()
    {
        Assert.Null(UiLanguage.Resolve(UiLanguage.FollowWindows, UiLanguage.Available));
        Assert.Null(UiLanguage.Resolve(null, UiLanguage.Available));
        // A language that is no longer offered also follows Windows, rather than failing startup.
        Assert.Null(UiLanguage.Resolve("nl", ["en"]));
    }

    [Fact]
    public void ResolveAChosenLanguageGivesItsCulture()
    {
        Assert.Equal("en", UiLanguage.Resolve("en", ["en"])!.Name);
        Assert.Equal("nl", UiLanguage.Resolve("nl", ["en", "nl"])!.Name);
    }

    [Fact]
    public void FollowingADutchWindowsShowsDutchWhenDutchIsOffered()
    {
        Assert.Null(UiLanguage.FollowingWindows(CultureInfo.GetCultureInfo("nl-NL"), ["en", "nl"]));
        Assert.Null(UiLanguage.FollowingWindows(CultureInfo.GetCultureInfo("nl-BE"), ["en", "nl"]));
        Assert.Equal("Annuleren", WithUiCulture("nl-NL", () => Strings.Common_Cancel));
    }

    [Fact]
    public void FollowingAWindowsLanguageWithNoTranslationShowsEnglish()
    {
        var pinned = UiLanguage.FollowingWindows(CultureInfo.GetCultureInfo("de-DE"), ["en", "nl"]);
        Assert.Equal("en", pinned!.Name);
        Assert.Null(UiLanguage.FollowingWindows(CultureInfo.GetCultureInfo("en-GB"), ["en", "nl"]));
        // The developers' pseudo-locale display language still shows the pseudo-language.
        Assert.Null(UiLanguage.FollowingWindows(CultureInfo.GetCultureInfo(UiLanguage.PseudoLocale), ["en", "nl"]));
    }

    [Fact]
    public void ATranslationBuiltInButNotOfferedIsNotShownWhenFollowingWindows()
    {
        // Strings.nl.resx is built into the app; with Dutch not offered, Dutch Windows shows English.
        Assert.Equal("Annuleren", Strings.ResourceManager.GetString(nameof(Strings.Common_Cancel), CultureInfo.GetCultureInfo("nl-NL")));
        var pinned = UiLanguage.FollowingWindows(CultureInfo.GetCultureInfo("nl-NL"), ["en"]);
        Assert.Equal("en", pinned!.Name);
        Assert.Equal("Cancel", Strings.ResourceManager.GetString(nameof(Strings.Common_Cancel), pinned));
    }

    [Fact]
    public void ContentFollowsWindowsWhenTheUiWasPinnedToEnglish()
    {
        // German Windows, no German offered: the UI is English, but sent HTML is still tagged German.
        var german = CultureInfo.GetCultureInfo("de-DE");
        Assert.Equal(german, UiLanguage.ContentCultureFor(isPseudo: false, pinned: true, german, CultureInfo.GetCultureInfo("en")));
    }

    [Fact]
    public void ContentFollowsWindowsUnderThePseudoLanguage()
    {
        var english = CultureInfo.GetCultureInfo("en-US");
        Assert.Equal(english, UiLanguage.ContentCultureFor(isPseudo: true, pinned: false, english, CultureInfo.GetCultureInfo(UiLanguage.PseudoLocale)));
    }

    [Fact]
    public void ContentFollowsALanguageChosenInSettings()
    {
        // Dutch chosen on English Windows: sent HTML is tagged Dutch, the language shown.
        var dutch = CultureInfo.GetCultureInfo("nl");
        Assert.Equal(dutch, UiLanguage.ContentCultureFor(isPseudo: false, pinned: false, CultureInfo.GetCultureInfo("en-US"), dutch));
    }

    [Fact]
    public void ApplyFollowingWindowsChangesNothing()
    {
        // On a Windows language QuickMail offers (English on the test machines). Another language
        // is pinned to English; FollowingAWindowsLanguageWithNoTranslationShowsEnglish covers that.
        if (UiLanguage.FollowingWindows(CultureInfo.CurrentUICulture, UiLanguage.Available) != null) return;
        var before = CultureInfo.CurrentUICulture;
        var beforeDefault = CultureInfo.DefaultThreadCurrentUICulture;
        UiLanguage.Apply(UiLanguage.FollowWindows);
        Assert.Same(before, CultureInfo.CurrentUICulture);
        Assert.Same(beforeDefault, CultureInfo.DefaultThreadCurrentUICulture);
    }

    [Fact]
    public void EnglishIsOfferedAndListedFirst()
    {
        Assert.Equal("en", UiLanguage.Available[0]);
        Assert.Equal("English", UiLanguage.NativeName("en"));
        Assert.Equal("Nederlands", UiLanguage.NativeName("nl"));
    }

    // The Language box lists a language by its own name and, unless it is the language shown, by
    // its name in the language shown too, as Windows' language settings do.
    [Theory]
    [InlineData("nl", "en-US", "Nederlands (Dutch)")]
    [InlineData("en", "en-US", "English")]
    [InlineData("en", "nl-NL", "English (Engels)")]
    [InlineData("nl", "nl-BE", "Nederlands")]
    [InlineData("nl", "de-DE", "Nederlands (Niederländisch)")]
    public void ALanguageIsListedByItsOwnNameAndTheShownLanguagesName(string tag, string ui, string expected)
    {
        var before = CultureInfo.CurrentUICulture;
        Assert.Equal(expected, UiLanguage.ListedName(tag, CultureInfo.GetCultureInfo(ui)));
        Assert.Same(before, CultureInfo.CurrentUICulture);   // put back as it was
    }

    [Fact]
    public void ConfigIniRoundTripsTheLanguageAndDropsAnUnknownOne()
    {
        var profile = TempProfile();
        var service = new ConfigService(profile);
        var config = service.Load();
        Assert.Equal(UiLanguage.FollowWindows, config.UILanguage);   // the default follows Windows

        config.UILanguage = "en";
        service.Save(config);
        Assert.Equal("en", new ConfigService(profile).Load().UILanguage);

        File.WriteAllText(Path.Combine(profile.ProfileDir, "config.ini"), "[global]\r\nUILanguage = klingon\r\n");
        Assert.Equal(UiLanguage.FollowWindows, new ConfigService(profile).Load().UILanguage);
    }

    // ── Settings ─────────────────────────────────────────────────────────────

    [Fact]
    public void SettingsOffersSameAsWindowsThenEachLanguageByItsOwnAndEnglishName()
    {
        var options = SettingsViewModel.BuildLanguageOptions(["en", "nl"], CultureInfo.GetCultureInfo("en"));
        Assert.Equal(["Same as Windows", "English", "Nederlands (Dutch)"], options.Select(o => o.Name));
        Assert.Equal(["", "en", "nl"], options.Select(o => o.Tag));
        // A screen reader reads a bound item's name from ToString().
        Assert.Equal("Nederlands (Dutch)", options[2].ToString());
    }

    [Fact]
    public void SettingsHidesTheLanguageBoxUntilThereIsALanguageBesidesEnglish()
    {
        // English alone: a box offering only "Same as Windows" and "English" stays hidden.
        Assert.False(SettingsViewModel.ShowsLanguageSetting(SettingsViewModel.BuildLanguageOptions(["en"], CultureInfo.GetCultureInfo("en"))));
        Assert.True(SettingsViewModel.ShowsLanguageSetting(SettingsViewModel.BuildLanguageOptions(["en", "nl"], CultureInfo.GetCultureInfo("en"))));
    }

    [Fact]
    public void SettingsOffersDutchNowThatItHasATranslation()
    {
        var vm = WithUiCulture("en-US", () => new SettingsViewModel(new StubConfigService(), new StubCommandRegistry()));
        Assert.Equal(["Same as Windows", "English", "Nederlands (Dutch)"], vm.LanguageOptions.Select(o => o.Name));
        Assert.True(vm.ShowLanguageSetting);

        // In Dutch, English is named in Dutch too, and Dutch only by its own name.
        var dutch = WithUiCulture("nl-NL", () => new SettingsViewModel(new StubConfigService(), new StubCommandRegistry()));
        Assert.Equal(["English (Engels)", "Nederlands"], dutch.LanguageOptions.Skip(1).Select(o => o.Name));
        Assert.Equal("nl", UiLanguage.Normalize("nl", UiLanguage.Available));
    }

    [Fact]
    public void SettingsRoundTripsTheLanguage()
    {
        var config = new StubConfigService();
        config.Save(new ConfigModel { UILanguage = "en" });
        var vm = new SettingsViewModel(config, new StubCommandRegistry());
        Assert.Equal("en", vm.SelectedLanguage);

        vm.SelectedLanguage = UiLanguage.FollowWindows;
        vm.SaveCommand.Execute(null);
        Assert.Equal(UiLanguage.FollowWindows, config.Load().UILanguage);
    }

    // ── Strings and StringsHelper ────────────────────────────────────────────

    [Theory]
    [InlineData("en", 0, false)]
    [InlineData("en", 1, true)]
    [InlineData("en", 2, false)]
    [InlineData("nl", 1, true)]
    [InlineData("nl", 0, false)]
    [InlineData("fr", 0, true)]
    [InlineData("fr", 1, true)]
    [InlineData("fr", 2, false)]
    public void IsOneFollowsTheLanguagesPluralRule(string language, long count, bool one) =>
        Assert.Equal(one, StringsHelper.IsOne(count, language));

    [Theory]
    [InlineData("en-US", "en")]
    [InlineData("fr-FR", "en")]     // no French translation: the text shown is English
    [InlineData("nl-NL", "nl")]     // nl is offered: its parent matches
    [InlineData("nl-BE", "nl")]
    [InlineData("de-DE", "en")]
    public void ShownLanguageIsTheClosestOfferedTranslation(string uiCulture, string expected) =>
        Assert.Equal(expected, StringsHelper.ShownLanguage(CultureInfo.GetCultureInfo(uiCulture), ["en", "nl"]));

    [Fact]
    public void ZeroOnFrenchWindowsWithNoFrenchTranslationUsesTheEnglishPlural()
    {
        // The plural rule follows the language on screen, not the Windows language (review of #1316).
        var text = WithUiCulture("fr-FR", () =>
            StringsHelper.Count(0, Strings.MainVm_ClosedTab_One, Strings.MainVm_ClosedTab_Other, "Lunch"));
        Assert.Equal("Closed tab: Lunch. 0 tabs remaining.", text);
    }

    [Fact]
    public void TheClosedTabAnnouncementIsWordForWordWhatItWas()
    {
        // Before #1313: $"Closed tab: {title}. {n} tab{(n == 1 ? "" : "s")} remaining."
        string Say(int n) =>
            StringsHelper.Count(n, Strings.MainVm_ClosedTab_One, Strings.MainVm_ClosedTab_Other, "Lunch on Friday");

        WithUiCulture("en-US", () =>
        {
            Assert.Equal("Closed tab: Lunch on Friday. 1 tab remaining.", Say(1));
            Assert.Equal("Closed tab: Lunch on Friday. 2 tabs remaining.", Say(2));
            return 0;
        });
    }

    [Fact]
    public void CountPutsTheCountFirstAndFurtherValuesAfterIt()
    {
        var text = WithUiCulture("en-US", () => StringsHelper.Count(3, "{0} of {1}", "{0} in {1}", "Inbox"));
        Assert.Equal("3 in Inbox", text);
    }

    // ── The pseudo-language ──────────────────────────────────────────────────

    [Fact]
    public void ThePseudoLanguageWrapsEveryStringKeepingPlaceholdersAndAccessKeys()
    {
        var pseudo = CultureInfo.GetCultureInfo(UiLanguage.PseudoLocale);
        var resx = XDocument.Load(Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail", "Resources", "Strings.resx"));
        foreach (var data in resx.Root!.Elements("data"))
        {
            var name = (string)data.Attribute("name")!;
            var english = (string)data.Element("value")!;
            // An Alt letter is a key, not text, and stays unwrapped so the shortcut still works.
            var expected = name.EndsWith("Letter", StringComparison.Ordinal) ? english : $"⟦{english}⟧";
            Assert.Equal(expected, Strings.ResourceManager.GetString(name, pseudo));
        }

        // A placeholder still fills in, and the access key underscore is still there.
        var label = Strings.ResourceManager.GetString(nameof(Strings.Settings_LanguageLabel), pseudo)!;
        Assert.Contains("_g", label, StringComparison.Ordinal);
        var count = string.Format(CultureInfo.InvariantCulture, Strings.ResourceManager.GetString(nameof(Strings.Groups_MemberCount_Other), pseudo)!, 3);
        Assert.Equal("⟦3 members⟧", count);
    }

    [Theory]
    [InlineData("⟦Opened tab: Lunch. ⟦2 tabs open.⟧⟧", false)]  // all through Strings, data formatted in
    [InlineData("Opened tab: Lunch. 2 tabs open.", true)]
    [InlineData("⟦Opened tab: Lunch.⟧ 3 messages", true)]      // half moved: the rest is still English
    [InlineData("⟦3 messages⟧ 42", false)]                      // a bare number is no language
    [InlineData("", false)]
    public void HasEnglishOutsideStringsFindsWordsOutsideEveryBracketPair(string text, bool expected) =>
        Assert.Equal(expected, UiLanguage.HasEnglishOutsideStrings(text));

    [Fact]
    public void ReportEnglishWithoutAPseudoRunWritesNothing()
    {
        // Outside a pseudo-language run there is no findings file to write to; it must not throw.
        if (UiLanguage.IsPseudo) return;
        UiLanguage.ReportEnglish("Speech, Result", "anything");
    }

    [Fact]
    public void ALanguageWithNoTranslationFallsBackToEnglish()
    {
        // No Strings.sv.resx: Swedish must read the English text, not a blank or a key name.
        var swedish = Strings.ResourceManager.GetString(nameof(Strings.Settings_LanguageFollowWindows), CultureInfo.GetCultureInfo("sv"));
        Assert.Equal("Same as Windows", swedish);
    }

    // The AI translations are built into the app like the Dutch, and every culture test above and
    // in LocalizedAccessKeyTests reads them. Being built in doesn't offer them: that is
    // UiLanguage.Available.
    [Theory]
    [InlineData("es-ES", "Cancelar")]
    [InlineData("es-MX", "Cancelar")]
    [InlineData("de-DE", "Abbrechen")]
    [InlineData("de-AT", "Abbrechen")]
    public void SpanishAndGermanAreBuiltIn(string culture, string cancel) =>
        Assert.Equal(cancel, Strings.ResourceManager.GetString(nameof(Strings.Common_Cancel), CultureInfo.GetCultureInfo(culture)));

    [Fact]
    public void ADutchStringReadsInDutchAndOneDutchLacksFallsBackToEnglish()
    {
        var nl = CultureInfo.GetCultureInfo("nl");
        Assert.Equal("Annuleren", Strings.ResourceManager.GetString(nameof(Strings.Common_Cancel), nl));
        // A language QuickMail has no translation for reads the English.
        var fr = CultureInfo.GetCultureInfo("fr");
        Assert.Equal(Strings.ResourceManager.GetString(nameof(Strings.Common_Cancel), CultureInfo.InvariantCulture),
            Strings.ResourceManager.GetString(nameof(Strings.Common_Cancel), fr));
        // A key not in Strings.nl.resx reads the English, not a blank or a key name. Almost every
        // key has Dutch since 2026-12-21; when none is left untranslated, the check above (a
        // language with no translation) covers the same fallback.
        var dir = Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail", "Resources");
        var translated = XDocument.Load(Path.Combine(dir, "Strings.nl.resx"))
            .Root!.Elements("data").Select(d => (string)d.Attribute("name")!).ToHashSet();
        var untranslated = XDocument.Load(Path.Combine(dir, "Strings.resx")).Root!.Elements("data")
            .FirstOrDefault(d => !translated.Contains((string)d.Attribute("name")!));
        if (untranslated is not null)
        {
            Assert.Equal((string)untranslated.Element("value")!,
                Strings.ResourceManager.GetString((string)untranslated.Attribute("name")!, nl));
        }
    }

    // Each translated string records the English it was translated from ("Translates: …"). When
    // the English changes, as a sync from main can do, the translation no longer says what the
    // app now says, and this fails: drop the string so it shows the new English, or have the
    // translator redo it and update the comment. The record is the comment's first line; a
    // translator's own note can follow on later lines. A key removed from the English fails
    // EveryTranslationKeepsThePlaceholdersAndPluralPairsOfTheEnglish instead.
    [Fact]
    public void EveryTranslatedStringStillTranslatesTheCurrentEnglish()
    {
        var dir = Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail", "Resources");
        var english = XDocument.Load(Path.Combine(dir, "Strings.resx")).Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string?)d.Element("value") ?? "");
        var files = Directory.GetFiles(dir, "Strings.*.resx");
        Assert.NotEmpty(files);

        var stale = new List<string>();
        var checkedCount = 0;
        foreach (var file in files)
            foreach (var d in XDocument.Load(file).Root!.Elements("data"))
            {
                var key = (string)d.Attribute("name")!;
                var comment = ((string?)d.Element("comment") ?? "").Split('\n')[0].TrimEnd('\r');
                const string prefix = "Translates: ";
                if (!comment.StartsWith(prefix, StringComparison.Ordinal))
                    stale.Add($"{Path.GetFileName(file)} {key}: its comment must start with \"{prefix}\" and the English it translates, on a line of its own");
                else if (english.TryGetValue(key, out var now) && comment[prefix.Length..] != now)
                    stale.Add($"{Path.GetFileName(file)} {key}: translated from \"{comment[prefix.Length..]}\", the English is now \"{now}\"");
                checkedCount++;
            }

        Assert.True(checkedCount > 500, $"Only {checkedCount} translated strings were found.");
        Assert.True(stale.Count == 0, string.Join(Environment.NewLine, stale));
    }

    [Fact]
    public void EveryTranslationTranslatesAControlsLabelAndNameTogether()
    {
        // Every string one control shows or reports (its visible text, its screen reader name, its
        // help text, the heading that labels it) is translated together or not at all; one
        // translated without the rest gives a control that speaks one language and shows another.
        // The localized XAML pairs them where it sets them (XamlLabelNamePairs). A string set from
        // code, such as a button's text from the view model, is paired by its comment: "The visible
        // text is X", "Use the same words as X", "Its heading is X", "HelpText for the control
        // labeled X" or, for strings code puts together into one name or one box (the words of a
        // list row, the paragraphs of a message box), "Translate it together with X", where X is
        // one key or a list ("X, Y and Z", "X or Y").
        var dir = Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail", "Resources");
        var (fromComments, unknown) = CommentPairs();
        // A key misspelled in a comment would pair nothing and pass; say so instead.
        Assert.True(unknown.Count == 0, "These pairing comments name keys that are not in Strings.resx:\n" + string.Join("\n", unknown));
        Assert.True(fromComments.Count > 50, $"Only {fromComments.Count} label/name pairs were found in the comments.");
        var fromXaml = LocalizedXamlPaths.SelectMany(XamlLabelNamePairs).ToList();
        Assert.True(fromXaml.Count > 100, $"Only {fromXaml.Count} label/name pairs were found in the localized XAML.");
        var pairs = fromComments.Concat(fromXaml).Distinct().ToList();

        // Pairs each kind of source must find; if one goes missing, that source has stopped reading.
        (string, string)[] known =
        [
            (nameof(Strings.MainWindow_OpenRulesManagerHelp), nameof(Strings.MainVm_RulesStatus)),           // HelpText comment, a list
            (nameof(Strings.MainWindow_OpenRulesManagerHelp), nameof(Strings.MainVm_RulesStatusNotRun)),     // the list's last key
            (nameof(Strings.MainWindow_FolderListName), nameof(Strings.MainWindow_Folders)),                // heading comment
            (nameof(Strings.MainWindow_SyncRangeName), nameof(Strings.MainVm_SyncAll)),                     // visible text comment, last of a list
            (nameof(Strings.MainWindow_SearchMessagesName), nameof(Strings.MainWindow_SearchTheMessagesInThisFolderTip)), // XAML plain ToolTip
            (nameof(Strings.MainWindow_DeleteMessageName), nameof(Strings.MainWindow_DeleteTip)),            // XAML CommandShortcut.ToolTip
            (nameof(Strings.RowField_WordUnread), nameof(Strings.RowSpeech_Messages_Other)),                // "together with" comment
            (nameof(Strings.Settings_ReadingPaneName), nameof(Strings.Settings_OpensMessagesInTheReadingPaneHelp)), // XAML HelpText
        ];
        foreach (var pair in known)
            Assert.True(pairs.Contains(pair), $"The pair {pair} was not found.");

        var files = Directory.GetFiles(dir, "Strings.*.resx");
        Assert.NotEmpty(files);
        var failures = new System.Collections.Generic.List<string>();
        foreach (var file in files)
        {
            var translated = XDocument.Load(file).Root!.Elements("data").Select(d => (string)d.Attribute("name")!).ToHashSet();
            foreach (var (name, label) in pairs)
                if (translated.Contains(name) != translated.Contains(label))
                    failures.Add($"{Path.GetFileName(file)}: {(translated.Contains(name) ? name : label)} is translated but {(translated.Contains(name) ? label : name)} is not.");
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    // A key in a pairing comment: a word with an underscore (every Strings key has one), so the
    // ordinary words after a list ("…, set from code") are never read as part of it.
    private const string CommentKey = @"[A-Za-z0-9]+_\w+";

    private static readonly System.Text.RegularExpressions.Regex PairingComment = new(
        $@"(?:same words as|visible text is|heading is|HelpText for the control labeled|together with) ({CommentKey}(?:(?:,? and |,? or |, ){CommentKey})*)",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    // The pairs the English comments name, and every key they name that Strings.resx lacks.
    internal static (System.Collections.Generic.List<(string Name, string Label)> Pairs, System.Collections.Generic.List<string> Unknown) CommentPairs()
    {
        var resx = Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail", "Resources", "Strings.resx");
        var english = XDocument.Load(resx).Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string?)d.Element("comment") ?? "");
        var pairs = new System.Collections.Generic.List<(string, string)>();
        var unknown = new System.Collections.Generic.List<string>();
        foreach (var (name, comment) in english)
            foreach (System.Text.RegularExpressions.Match m in PairingComment.Matches(comment))
                foreach (var key in System.Text.RegularExpressions.Regex.Split(m.Groups[1].Value, @",? and |,? or |, "))
                {
                    if (!english.ContainsKey(key)) unknown.Add($"{name}: {key}");
                    else if (key != name) pairs.Add((name, key));
                }
        return (pairs, unknown);
    }

    // Elements that show one part of themselves from a binding and another from a Strings key, and
    // why the bound part needs no pairing comment. Anything else of that kind must have its static
    // key named in a pairing comment, so the strings code puts in the binding are paired with it.
    private static readonly System.Collections.Generic.Dictionary<(string File, string Key), string> BoundTextWithoutPairing = new()
    {
        // Text boxes: the bound text is what the user typed or the message's own content, not a label.
        [("AddressBookWindow.xaml", nameof(Strings.AddressBook_SearchContactsName))] = "the search text the user types",
        [("CommandPaletteWindow.xaml", nameof(Strings.CommandPalette_FilterName))] = "the filter text the user types",
        [("ComposeWindow.xaml", nameof(Strings.Compose_BodyName))] = "the message the user writes",
        [("FlagManagerWindow.xaml", nameof(Strings.FlagManager_FlagNameName))] = "the flag name the user types",
        [("GroupManagerWindow.xaml", nameof(Strings.GroupManager_NewGroupNameBoxName))] = "the group name the user types",
        [("GroupManagerWindow.xaml", nameof(Strings.GroupManager_SearchToAddName))] = "the search text the user types",
        [("MainWindow.xaml", nameof(Strings.MainWindow_SubjectName))] = "the message's subject",
        [("MainWindow.xaml", nameof(Strings.MainWindow_FromName))] = "the message's sender",
        [("MainWindow.xaml", nameof(Strings.MainWindow_ToName))] = "the message's recipients",
        [("MainWindow.xaml", nameof(Strings.MainWindow_CcName))] = "the message's Cc recipients",
        [("MainWindow.xaml", nameof(Strings.MainWindow_DateName))] = "the message's date",
        [("MainWindow.xaml", nameof(Strings.MainWindow_SearchMessagesName))] = "the search text the user types",
        [("MainWindow.xaml", nameof(Strings.MainWindow_SearchAppointmentsName))] = "the search text the user types",
        [("MainWindow.xaml", nameof(Strings.MainWindow_AppointmentDetailsName))] = "the appointment's details",
        [("MessageWindow.xaml", nameof(Strings.MainWindow_SubjectName))] = "the message's subject",
        [("MessageWindow.xaml", nameof(Strings.MainWindow_FromName))] = "the message's sender",
        [("MessageWindow.xaml", nameof(Strings.MainWindow_ToName))] = "the message's recipients",
        [("MessageWindow.xaml", nameof(Strings.MainWindow_CcName))] = "the message's Cc recipients",
        [("MessageWindow.xaml", nameof(Strings.MainWindow_DateName))] = "the message's date",
        [("ReportBugWindow.xaml", nameof(Strings.ReportBug_SummaryName))] = "the summary the user types",
        [("ReportBugWindow.xaml", nameof(Strings.ReportBug_WhatHappenedName))] = "the text the user types",
        [("ReportBugWindow.xaml", nameof(Strings.ReportBug_WhatExpectedName))] = "the text the user types",
        [("ReportBugWindow.xaml", nameof(Strings.ReportBug_StepsName))] = "the text the user types",
        [("ReportBugWindow.xaml", nameof(Strings.ReportBugVm_PublicNotice))] = "the preview's text, the report built from the fields, sent in English",
        [("RowFieldsWindow.xaml", nameof(Strings.RowFields_SpokenPreview))] = "the sample row as it would be spoken, the box's value",
        [("RowFieldsWindow.xaml", nameof(Strings.RowFields_AboutFieldName))] = "the selected field's description, the box's value",
        [("ServerRuleEditorWindow.xaml", nameof(Strings.ServerRule_RuleName))] = "the rule name the user types",
        [("ServerRuleEditorWindow.xaml", nameof(Strings.ServerRule_SenderContains))] = "the text the user types",
        [("ServerRuleEditorWindow.xaml", nameof(Strings.ServerRule_SubjectContains))] = "the text the user types",
        [("ServerRuleEditorWindow.xaml", nameof(Strings.ServerRule_BodyOrSubjectContains))] = "the text the user types",
        [("ServerRuleEditorWindow.xaml", nameof(Strings.ServerRule_BodyContains))] = "the text the user types",
        [("TemplatePickerWindow.xaml", nameof(Strings.TemplatePicker_SearchName))] = "the search text the user types",
        [("UnifiedRulesWindow.xaml", nameof(Strings.Rules_DetailName))] = "the selected rule's description, the box's value",
        [("ExportSettingsWindow.xaml", nameof(Strings.ExportSettings_SummaryName))] = "the summary of what will be exported, the read-only box's value",
        [("ImportSettingsWindow.xaml", nameof(Strings.ImportSettings_PreviewName))] = "the summary of the settings file, the read-only box's value",
        [("SettingsImportedWindow.xaml", nameof(Strings.SettingsImported_ReportName))] = "the import report, the read-only box's value",
        [("ViewManagerWindow.xaml", nameof(Strings.ViewManager_AssignedShortcutName))] = "the view's keyboard shortcut, the read-only box's value",
        [("SoundGalleryWindow.xaml", nameof(Strings.SoundGallery_DetailsName))] = "the selected scheme's description and credit, the box's value",
        // Status and error lines: the name labels the line; the bound text is the message it shows,
        // the value of the control, which follows the UI language on its own.
        [("AccountManagerDialog.xaml", nameof(Strings.AddAccount_StatusName))] = "a status line's message",
        [("AddAccountDialog.xaml", nameof(Strings.AddAccount_StatusName))] = "a status line's message",
        [("ComposeWindow.xaml", nameof(Strings.Compose_SendStatusName))] = "a status line's message",
        [("EventEditorWindow.xaml", nameof(Strings.EventEditor_ErrorName))] = "an error line's message",
    };

    [Fact]
    public void EveryControlMixingBoundAndResourceTextHasItsPairsNamed()
    {
        // A control whose text, name or help text comes from a binding and whose other text is a
        // Strings key can't be paired from the XAML alone: the bound strings are set in code. The
        // static key must appear in a pairing comment ("The visible text is X", "HelpText for the
        // control labeled X", ...) or be listed in BoundTextWithoutPairing with the reason.
        // A comment that only pairs the element's own keys with each other (its name with its
        // text, say) says nothing about the bound strings, so it doesn't count.
        var (pairs, _) = CommentPairs();
        var missing = new System.Collections.Generic.List<string>();
        var seen = new System.Collections.Generic.HashSet<(string, string)>();
        foreach (var path in LocalizedXamlPaths)
        {
            var file = Path.GetFileName(path);
            var xaml = XDocument.Load(Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail", path));
            foreach (var element in xaml.Descendants())
            {
                var parts = element.Attributes().Where(a => BoundOrStaticAttributes.Contains(a.Name.LocalName)).ToList();
                if (!parts.Any(a => BindingParts.Contains(a.Name.LocalName) && a.Value.StartsWith("{Binding", StringComparison.Ordinal)))
                    continue;
                var keys = parts.Select(a => StaticString.Match(a.Value)).Where(m => m.Success)
                    .Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
                if (keys.Count == 0) continue;
                var allowed = keys.Where(k => BoundTextWithoutPairing.ContainsKey((file, k))).ToList();
                foreach (var k in allowed) seen.Add((file, k));
                if (allowed.Count > 0) continue;
                if (pairs.Any(p => keys.Contains(p.Name) != keys.Contains(p.Label)))
                    continue;
                missing.Add($"{file}: <{element.Name.LocalName}> shows {string.Join(", ", keys)} beside a binding; name the bound strings in a pairing comment, or list it in BoundTextWithoutPairing with the reason.");
            }
        }
        foreach (var entry in BoundTextWithoutPairing.Keys.Where(k => !seen.Contains(k)))
            missing.Add($"BoundTextWithoutPairing lists {entry}, which no longer sits beside a binding.");
        Assert.True(missing.Count == 0, string.Join("\n", missing));
    }

    // The parts of a control a binding can supply.
    private static readonly string[] BindingParts =
        ["Content", "Text", "Header", "AutomationProperties.Name", "AutomationProperties.HelpText"];

    // Those parts and the tooltips, which a Strings key can supply beside them.
    private static readonly System.Collections.Generic.HashSet<string> BoundOrStaticAttributes =
        [.. BindingParts, "ToolTip", "CommandShortcut.ToolTip"];

    private static bool Formats(string text, object[] args)
    {
        try { _ = string.Format(CultureInfo.InvariantCulture, text, args); return true; }
        catch (FormatException) { return false; }
    }

    [Fact]
    public void EveryTranslationKeepsThePlaceholdersAndPluralPairsOfTheEnglish()
    {
        // A translation must fill in what the English fills in ({0}, {1}, {0:N0}), or string.Format
        // throws or drops a value; and a count's _One and _Other come together or not at all.
        var placeholder = new System.Text.RegularExpressions.Regex(@"\{\d+(?:[,:][^{}]*)?\}");
        var dir = Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail", "Resources");
        var english = XDocument.Load(Path.Combine(dir, "Strings.resx")).Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string)d.Element("value")!);
        var files = Directory.GetFiles(dir, "Strings.*.resx");
        Assert.NotEmpty(files);
        foreach (var file in files)
        {
            var translated = XDocument.Load(file).Root!.Elements("data")
                .ToDictionary(d => (string)d.Attribute("name")!, d => (string)d.Element("value")!);
            foreach (var (key, text) in translated)
            {
                Assert.True(english.ContainsKey(key), $"{Path.GetFileName(file)}: {key} is not in Strings.resx.");
                var want = placeholder.Matches(english[key]).Select(m => m.Value).ToHashSet();
                var have = placeholder.Matches(text).Select(m => m.Value).ToHashSet();
                Assert.True(want.SetEquals(have), $"{Path.GetFileName(file)}: {key} has {string.Join(" ", have)}; the English has {string.Join(" ", want)}.");
                // Stray braces make string.Format throw. Format with values the English accepts
                // (numbers, or dates for a placeholder such as {0:d}); the translation must accept them too.
                object[][] tries = [[1, 2, 3, 4, 5, 6], [DateTime.Now, DateTime.Now, DateTime.Now, DateTime.Now, DateTime.Now, DateTime.Now], ["a", "b", "c", "d", "e", "f"]];
                var args = tries.FirstOrDefault(a => Formats(english[key], a));
                if (args != null)
                    Assert.True(Formats(text, args), $"{Path.GetFileName(file)}: {key} does not format: {text}");
            }
            foreach (var key in translated.Keys.Where(k => k.EndsWith("_One", StringComparison.Ordinal) || k.EndsWith("_Other", StringComparison.Ordinal)))
            {
                var twin = key.EndsWith("_One", StringComparison.Ordinal) ? key[..^4] + "_Other" : key[..^6] + "_One";
                if (english.ContainsKey(twin))
                    Assert.True(translated.ContainsKey(twin), $"{Path.GetFileName(file)}: {key} is translated but {twin} is not.");
            }
        }
    }

    [Fact]
    public void EveryStringInTheResxIsInTheStringsClassAndPluralsComeInPairs()
    {
        // Strings.Designer.cs is generated from the .resx on every build; a stale copy checked in
        // without building would miss a key here.
        var resx = XDocument.Load(Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail", "Resources", "Strings.resx"));
        var names = resx.Root!.Elements("data").Select(d => (string)d.Attribute("name")!).ToList();
        Assert.NotEmpty(names);
        foreach (var name in names)
            Assert.True(typeof(Strings).GetProperty(name) != null, $"Strings has no property {name}; build QuickMail to regenerate Strings.Designer.cs.");
        foreach (var one in names.Where(n => n.EndsWith("_One", StringComparison.Ordinal)))
            Assert.Contains(one[..^"_One".Length] + "_Other", names);
    }

    [Fact]
    public void EveryCommandPaletteCategoryUsesTheSharedKey()
    {
        // One category word in every window's palette, translated once: a literal, or a per-window
        // key for the same word, would show two groups of the same commands in the palette in a
        // partly translated build.
        // A string literal only: Announce also takes a "category:" argument, an AnnouncementCategory.
        var named = new System.Text.RegularExpressions.Regex(@"category:\s*[$@]*""");
        // Any first argument (a literal, an interpolated id, a variable) unless it is named.
        var positional = new System.Text.RegularExpressions.Regex(@"new\s+CommandDefinition\((?>\s*)(?!\w+:)[^,()]+,\s*(?!Strings\.Commands_Category)\S");
        var root = Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail");
        var found = 0;
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
                     .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                              && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)))
        {
            var text = File.ReadAllText(file);
            found += System.Text.RegularExpressions.Regex.Matches(text, @"Strings\.Commands_Category").Count;
            Assert.False(named.IsMatch(text), $"{Path.GetFileName(file)} gives a command a category that isn't a Strings.Commands_Category* key.");
            Assert.False(positional.IsMatch(text), $"{Path.GetFileName(file)} gives a command a category that isn't a Strings.Commands_Category* key.");
        }
        Assert.True(found > 200, $"Only {found} uses of the shared category keys were found; the scan is not seeing the registrations.");
    }

    [Fact]
    public void TheRunReportVerbsAreTheOnesTheReportSays()
    {
        // RulesVm_RunReportVerbs is a hand-kept copy of the verb in each run-report string; a rule name
        // holding one is quoted so it can't blur into the report. A translation that changes a verb in
        // one place and not the other would quote the wrong names. Checked in English and in every
        // translation, as each shows it (its own string, or the English it falls back to).
        var dir = Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail", "Resources");
        var cultures = new System.Collections.Generic.List<CultureInfo> { CultureInfo.InvariantCulture };
        cultures.AddRange(Directory.GetFiles(dir, "Strings.*.resx")
            .Select(f => CultureInfo.GetCultureInfo(Path.GetFileNameWithoutExtension(f)["Strings.".Length..])));
        string[] verbs = ["Moved", "Deleted", "Failed"];
        foreach (var culture in cultures)
        {
            var entries = Strings.ResourceManager.GetString(nameof(Strings.RulesVm_RunReportVerbs), culture)!
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            Assert.True(entries.Length == verbs.Length, $"{culture.Name}: RulesVm_RunReportVerbs has {entries.Length} entries, not {verbs.Length}.");
            for (var i = 0; i < verbs.Length; i++)
                foreach (var key in new[] { $"RulesVm_Run{verbs[i]}_One", $"RulesVm_Run{verbs[i]}_Other", $"RulesVm_Run{verbs[i]}Messages_One", $"RulesVm_Run{verbs[i]}Messages_Other" })
                {
                    var text = Strings.ResourceManager.GetString(key, culture)!;
                    Assert.True(text.Contains(entries[i], StringComparison.OrdinalIgnoreCase),
                        $"{culture.Name}: {key} (\"{text}\") does not contain \"{entries[i]}\" from RulesVm_RunReportVerbs.");
                }
        }
    }

    // Windows whose text has all moved to Strings.resx (#1313, phase 2). Add each window here as it
    // is done, so English typed straight into its XAML later fails the build instead of shipping.
    internal static readonly string[] LocalizedXamlPaths =
    [
        "Controls/TokenizedAddressBox.xaml",
        "Views/AboutDialog.xaml",
        "Views/AccountManagerDialog.xaml",
        "Views/AddAccountDialog.xaml",
        "Views/AddSharedMailboxWindow.xaml",
        "Views/AddressBookWindow.xaml",
        "Views/AdminConsentWindow.xaml",
        "Views/AdvancedSearchWindow.xaml",
        "Views/CommandPaletteWindow.xaml",
        "Views/ComposeWindow.xaml",
        "Views/ConnectionDiagnosticsWindow.xaml",
        "Views/EventEditorWindow.xaml",
        "Views/ExportSettingsWindow.xaml",
        "Views/FlagManagerWindow.xaml",
        "Views/FlagPickerWindow.xaml",
        "Views/FolderPickerWindow.xaml",
        "Views/FormattingListWindow.xaml",
        "Views/ForwardAttachmentDialogWindow.xaml",
        "Views/GoToDateWindow.xaml",
        "Views/GrabAddressesDialog.xaml",
        "Views/GroupManagerWindow.xaml",
        "Views/ImageDescriptionDialog.xaml",
        "Views/ImportSettingsWindow.xaml",
        "Views/InsertLinkDialog.xaml",
        "Views/KeyCaptureDialog.xaml",
        "Views/MainWindow.xaml",
        "Views/MarkdownPreviewWindow.xaml",
        "Views/MessageWindow.xaml",
        "Views/NewFolderDialog.xaml",
        "Views/PropertiesWindow.xaml",
        "Views/RenameFolderWindow.xaml",
        "Views/ReportBugWindow.xaml",
        "Views/RowFieldsWindow.xaml",
        "Views/ServerRuleEditorWindow.xaml",
        "Views/SettingsDialog.xaml",
        "Views/SettingsImportedWindow.xaml",
        "Views/SoundGalleryWindow.xaml",
        "Views/SoundSchemeNameDialog.xaml",
        "Views/SoundSchemeUpdateDialog.xaml",
        "Views/SoundTutorialWindow.xaml",
        "Views/SpellCheckDialog.xaml",
        "Views/TabListWindow.xaml",
        "Views/TemplatePickerWindow.xaml",
        "Views/ThemeManagerWindow.xaml",
        "Views/TutorialOverlay.xaml",
        "Views/UnifiedRulesWindow.xaml",
        "Views/UpdateDialog.xaml",
        "Views/UpdateInstalledDialog.xaml",
        "Views/ViewManagerWindow.xaml",
        "Views/WatchedConversationsWindow.xaml",
        "Styles/ThemedControls.xaml",
    ];

    public static TheoryData<string> LocalizedXaml => new(LocalizedXamlPaths);

    private static readonly System.Text.RegularExpressions.Regex StaticString =
        new(@"^\{x:Static res:Strings\.(\w+)\}$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static readonly System.Text.RegularExpressions.Regex ElementNameBinding =
        new(@"^\{Binding ElementName=(\w+)\}$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static readonly string[] VisibleTextAttributes = ["Content", "Header", "Text"];

    private static string? StringKey(XElement element, string attribute)
    {
        var value = (string?)element.Attribute(attribute);
        if (value == null) return null;
        var match = StaticString.Match(value);
        return match.Success ? match.Groups[1].Value : null;
    }

    // The pairs a localized window shows together: an element's Content, Header or Text with its
    // own AutomationProperties.Name, a Label's Content with the AutomationProperties.Name of its
    // Target, and an element's name with its help text and its tooltips: AutomationProperties.HelpText,
    // a plain ToolTip (WPF reports its text as the help text when there is none) and
    // sc:CommandShortcut.ToolTip (shown, not reported, but still the control's own words). Both keys
    // must be Strings keys, and different ones.
    internal static System.Collections.Generic.IEnumerable<(string Name, string Label)> XamlLabelNamePairs(string relativePath)
    {
        var xaml = XDocument.Load(Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail", relativePath));
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var named = new System.Collections.Generic.Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var element in xaml.Descendants())
        {
            var name = StringKey(element, "AutomationProperties.Name");
            var shown = VisibleTextAttributes.Select(a => StringKey(element, a)).Where(k => k != null).Cast<string>().ToList();
            if (name != null)
            {
                if ((string?)element.Attribute(x + "Name") is { } id) named[id] = name;
                foreach (var visible in shown)
                    if (visible != name)
                        yield return (name, visible);
            }
            // With no name of its own, the control is named by its text.
            var own = name ?? shown.FirstOrDefault();
            if (own == null) continue;
            foreach (var attribute in element.Attributes().Where(a => HelpAndTipAttributes.Contains(a.Name.LocalName)))
                if (StaticString.Match(attribute.Value) is { Success: true } help && help.Groups[1].Value != own)
                    yield return (own, help.Groups[1].Value);
        }
        foreach (var label in xaml.Descendants().Where(e => e.Name.LocalName == "Label"))
        {
            var target = ElementNameBinding.Match((string?)label.Attribute("Target") ?? "");
            var visible = StringKey(label, "Content");
            if (target.Success && visible != null && named.TryGetValue(target.Groups[1].Value, out var name) && name != visible)
                yield return (name, visible);
        }
    }

    // Matched by local name: sc:CommandShortcut.ToolTip carries the helper's XML namespace.
    private static readonly string[] HelpAndTipAttributes =
        ["AutomationProperties.HelpText", "ToolTip", "CommandShortcut.ToolTip"];

    private static readonly string[] TextAttributes =
    [
        "Title", "Content", "Header", "Text", "ToolTip", "ToolTipService.ToolTip",
        "ContentStringFormat", "HeaderStringFormat", "StringFormat",
        "AutomationProperties.Name", "AutomationProperties.HelpText", "AutomationProperties.ItemStatus",
        "AutomationProperties.AcceleratorKey", "AutomationProperties.AccessKey",
        "AutomationProperties.ItemType", "AutomationProperties.LocalizedControlType",
        "CommandShortcut.ToolTip", "InputGestureText",
    ];

    // Format placeholders such as {0} or {0:N0}; their letters are format codes, not words.
    private static readonly System.Text.RegularExpressions.Regex Placeholder =
        new(@"\{\d+[^{}]*\}", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    // Binding properties that can carry text inside a markup extension.
    internal static readonly string[] TextBindingProperties = ["StringFormat=", "FallbackValue=", "TargetNullValue="];

    // English inside a markup extension, as in {Binding N, StringFormat={}{0} messages} or
    // {Binding Name, FallbackValue='No folder selected'}.
    private static bool HasEnglishBindingText(string value)
    {
        foreach (var property in TextBindingProperties)
        {
            var at = value.IndexOf(property, StringComparison.Ordinal);
            if (at < 0) continue;
            var rest = value[(at + property.Length)..];
            var quoted = rest.StartsWith('\'');
            var text = quoted ? rest[1..] : rest;
            if (text.StartsWith("{x:Static res:Strings.", StringComparison.Ordinal)) continue;
            var escaped = text.StartsWith("{}", StringComparison.Ordinal);
            if (escaped) text = text[2..];
            if (property == "StringFormat=") text = Placeholder.Replace(text, string.Empty);
            var end = text.IndexOfAny(quoted ? ['\''] : [',', '}']);
            if (end >= 0) text = text[..end];
            if (!text.Any(char.IsLetter)) continue;
            // A fallback that is one bare word (FallbackValue=Collapsed) is an enum value, not text.
            if (property != "StringFormat=" && !quoted && !escaped && !text.Contains(' ')) continue;
            return true;
        }
        return false;
    }

    // A value no translation can reach: plain text, or text escaped with {} so it is not read as
    // markup. Bindings and {x:Static res:Strings.…} are fine unless they carry English text.
    internal static bool IsEnglishXamlValue(string value)
    {
        if (!value.Any(char.IsLetter)) return false;
        if (value.StartsWith("{}", StringComparison.Ordinal)) return true;
        if (!value.StartsWith('{')) return true;
        return HasEnglishBindingText(value);
    }

    [Theory]
    [InlineData("Cancel", true)]
    [InlineData("{}Cancel", true)]
    [InlineData("{Binding Count, StringFormat={}{0} messages}", true)]
    [InlineData("{Binding Count, StringFormat='{}{0} messages'}", true)]
    [InlineData("{x:Static res:Strings.Common_Cancel}", false)]
    [InlineData("{Binding StatusText}", false)]
    [InlineData("{Binding Count, StringFormat={x:Static res:Strings.MainWindow_FoundCount}}", false)]
    [InlineData("{Binding Count, StringFormat={}{0:N0}}", false)]
    [InlineData("{Binding Folder.Name, FallbackValue='No folder selected'}", true)]
    [InlineData("{Binding Folder.Name, TargetNullValue='None'}", true)]
    [InlineData("{Binding Folder.Name, FallbackValue={x:Static res:Strings.MainWindow_NoFolderSelected}}", false)]
    [InlineData("{Binding Subject, FallbackValue='', Mode=OneWay}", false)]
    [InlineData("{Binding IsBusy, Converter={StaticResource BoolToVisibility}, FallbackValue=Collapsed}", false)]
    [InlineData("12", false)]
    public void TheXamlScanKnowsEnglishFromAReference(string value, bool english) =>
        Assert.Equal(english, IsEnglishXamlValue(value));

    [Theory]
    [MemberData(nameof(LocalizedXaml))]
    public void ALocalizedWindowHasNoEnglishTypedIntoItsXaml(string relativePath)
    {
        var path = Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail", relativePath);
        var xaml = XDocument.Load(path);
        var found = new System.Collections.Generic.List<string>();

        foreach (var element in xaml.Descendants())
        {
            foreach (var attribute in element.Attributes())
            {
                var isText = TextAttributes.Contains(attribute.Name.LocalName)
                    // A style's <Setter Property="Header" Value="…"/> sets text too.
                    || (element.Name.LocalName == "Setter" && attribute.Name.LocalName == "Value"
                        && TextAttributes.Contains((string?)element.Attribute("Property") ?? ""));
                if (!isText && !TextBindingProperties.Any(p => attribute.Value.Contains(p, StringComparison.Ordinal))) continue;
                if (!IsEnglishXamlValue(attribute.Value)) continue;
                found.Add($"{element.Name.LocalName} {attribute.Name.LocalName}=\"{attribute.Value}\"");
            }

            // Element content, as in <ComboBoxItem>Password</ComboBoxItem>.
            foreach (var text in element.Nodes().OfType<XText>())
                if (text.Value.Any(char.IsLetter))
                    found.Add($"{element.Name.LocalName} content \"{text.Value.Trim()}\"");
        }

        Assert.True(found.Count == 0, $"{relativePath} has English outside Strings.resx:\n" + string.Join("\n", found));
    }

    [Fact]
    public void AccountHintsAndMessagesAreReadInTheUiLanguage()
    {
        // Constants would have been fixed at compile time in English. Read under the pseudo-language,
        // each must come back wrapped.
        var texts = WithUiCulture(UiLanguage.PseudoLocale, () => new[]
        {
            AccountFieldHints.AccountName,
            AccountFieldHints.Password,
            AccountFieldHints.LoginUsername,
            AccountFieldHints.SyncCalendar,
            AccountFieldHints.SmtpImplicitSsl,
            AccountFieldHints.Pop3LeaveOnServer,
            AccountFieldHints.Signature,
            AccountSignInMessages.IdentityMismatchPrompt("a@example.com", "b@example.com", isMicrosoftSignIn: true),
        });

        foreach (var text in texts)
            Assert.False(UiLanguage.HasEnglishOutsideStrings(text), text);
    }
}

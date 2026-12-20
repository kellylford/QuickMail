using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The text the Sound Scheme Gallery, the sound scheme name window, Update Sound Scheme and the Sound
/// Tutorial build from Strings.resx (#1313, phase 2). Each sentence used to be composed inline in
/// English; these pin the English word for word, for one and for several where a count is involved,
/// and check that under the pseudo-language none of it is left in English. Windowless: view models,
/// services and the resources themselves.
/// </summary>
public class SoundWindowsTextTests
{
    private static T English<T>(Func<T> body) => AccountsTextTests.English(body);

    private static T Pseudo<T>(Func<T> body) => AccountsTextTests.With(UiLanguage.PseudoLocale, body);

    private static SoundGalleryEntry Entry(string description = "Soft drops.", int? withSound = 3) =>
        new("rain", "Rain", "Pat", description, "CC-BY-4.0", "rain.qmsounds", 10, new string('0', 64), withSound);

    private static SoundSchemeUpdatePlan Plan(int updated, int added, int kept, SoundSchemeUpdateMode mode = SoundSchemeUpdateMode.KeepChanges, int silenced = 0) =>
        new(new Dictionary<string, string>(), updated, added, kept, mode, silenced);

    private sealed class FakeGallery(IReadOnlyList<SoundGalleryEntry> entries) : ISoundGalleryService
    {
        public Task<IReadOnlyList<SoundGalleryEntry>> LoadAsync(CancellationToken ct) => Task.FromResult(entries);

        public Task<string> DownloadAsync(SoundGalleryEntry entry, CancellationToken ct) => Task.FromResult(entry.File);
    }

    // ── Sound Scheme Gallery ─────────────────────────────────────────────────

    [Fact]
    public void AGalleryRowReadsAsBeforeForOneAndForSeveral()
    {
        var events = SoundCatalog.Events.Count;
        English(() =>
        {
            Assert.Equal($"Rain, by Pat. 1 of {events} events have a sound.", Entry(withSound: 1).AccessibleName);
            Assert.Equal($"Rain, by Pat. 3 of {events} events have a sound.", Entry().AccessibleName);
            Assert.Equal("Rain, by Pat.", Entry(withSound: null).AccessibleName);
            Assert.Equal($"Rain, by Pat. 3 of {events} events have a sound. Added.", new SoundGalleryRow(Entry(), SoundGalleryState.Added).AccessibleName);
            Assert.Equal($"Rain, by Pat. 3 of {events} events have a sound. Update available.", new SoundGalleryRow(Entry(), SoundGalleryState.UpdateAvailable).ToString());
            Assert.Equal($"Rain, by Pat. 3 of {events} events have a sound.", new SoundGalleryRow(Entry(), SoundGalleryState.New).ToString());
            Assert.Equal("Soft drops. Licence: CC-BY-4.0.", Entry().HelpText);
            Assert.Equal("Licence: CC-BY-4.0.", Entry(description: "").HelpText);
            return 0;
        });
    }

    [Fact]
    public void TheGalleryButtonAndDetailsReadAsBefore()
    {
        var vm = new SoundGalleryViewModel(new FakeGallery([]));
        English(() =>
        {
            Assert.Equal("_Add", vm.AddLabel);
            Assert.Equal("Add", vm.AddName);
            vm.SelectedEntry = new SoundGalleryRow(Entry(), SoundGalleryState.UpdateAvailable);
            Assert.Equal("_Update", vm.AddLabel);
            Assert.Equal("Update", vm.AddName);
            Assert.Equal("Soft drops. By Pat. Licence: CC-BY-4.0.", vm.Details);
            vm.SelectedEntry = new SoundGalleryRow(Entry(description: ""), SoundGalleryState.New);
            Assert.Equal("_Add", vm.AddLabel);
            Assert.Equal("By Pat. Licence: CC-BY-4.0.", vm.Details);
            return 0;
        });
    }

    [Fact]
    public void TheGalleryStatusAndAnnouncementsReadAsBefore()
    {
        English(() =>
        {
            var vm = new SoundGalleryViewModel(new FakeGallery([]));
            var said = new List<string>();
            vm.AnnouncementRequested += (text, _) => said.Add(text);
            vm.LoadAsync(CancellationToken.None).GetAwaiter().GetResult();
            Assert.Equal("The gallery has no schemes yet.", vm.Status);
            Assert.Equal(["Loading the sound scheme gallery…", "The gallery has no schemes yet."], said);

            vm.SelectedEntry = new SoundGalleryRow(Entry(), SoundGalleryState.Added);
            Assert.True(vm.SayAlreadyAdded());
            Assert.Equal("You've already added Rain.", said[^1]);

            vm.SelectedEntry = new SoundGalleryRow(Entry(), SoundGalleryState.New);
            Assert.Equal("rain.qmsounds", vm.DownloadSelectedAsync(CancellationToken.None).GetAwaiter().GetResult());
            Assert.Equal("Downloading Rain…", said[^1]);
            return 0;
        });
    }

    [Fact]
    public void TheGalleryProblemsReadAsBefore()
    {
        English(() =>
        {
            Assert.Equal("The gallery could not be reached. Check your connection, then choose Reload.", SoundGalleryService.Unreachable);
            Assert.Equal("The gallery's list could not be checked, so it was not used. Try again later.", SoundGalleryService.NotTrusted);
            Assert.Equal("The gallery needs a newer version of QuickMail. Update QuickMail and try again.", SoundGalleryService.NeedsUpdate);
            Assert.Equal("That scheme's listing is not valid.", Strings.SoundGalleryVm_ListingNotValid);
            Assert.Equal("The download of Rain was not the file the gallery lists, so it was not used. Try again later.",
                StringsHelper.Format(Strings.SoundGalleryVm_NotTheListedFile, "Rain"));
            Assert.Equal("The scheme could not be saved to a temporary folder. Disk full.",
                StringsHelper.Format(Strings.SoundGalleryVm_NotSaved, "Disk full."));
            // The problem names the Reload button by the words it is read with.
            Assert.Contains(Strings.SoundGallery_ReloadName, SoundGalleryService.Unreachable, StringComparison.Ordinal);
            return 0;
        });
    }

    // ── Update Sound Scheme ──────────────────────────────────────────────────

    [Theory]
    [InlineData(1, 0, 0, 0, 0, "1 event gets the new version's sound.")]
    [InlineData(4, 0, 0, 0, 0, "4 events get the new version's sounds.")]
    [InlineData(0, 1, 0, 0, 0, "1 new event is added.")]
    [InlineData(0, 2, 0, 0, 0, "2 new events are added.")]
    [InlineData(0, 0, 0, 1, 0, "1 event the new version no longer has goes silent.")]
    [InlineData(0, 0, 0, 2, 0, "2 events the new version no longer has go silent.")]
    [InlineData(0, 0, 1, 0, 0, "1 event you changed is kept.")]
    [InlineData(0, 0, 5, 0, 0, "5 events you changed are kept.")]
    [InlineData(1, 1, 1, 1, 0, "1 event gets the new version's sound, 1 new event is added, 1 event the new version no longer has goes silent, 1 event you changed is kept.")]
    [InlineData(0, 0, 0, 0, 0, "Your copy already has the new version's sounds, so none of them change.")]
    [InlineData(2, 0, 0, 0, 1, "2 events get the new version's sounds. 1 sound file the new version doesn't use is deleted when you save.")]
    [InlineData(2, 0, 0, 0, 3, "2 events get the new version's sounds. 3 sound files the new version doesn't use are deleted when you save.")]
    public void TheTrackedQuestionReadsAsBefore(int updated, int added, int kept, int silenced, int files, string middle)
    {
        var question = English(() => SoundSchemeUpdate.Question("Rain", Plan(updated, added, kept, silenced: silenced), files));
        Assert.Equal($"Update Rain with the gallery's newer version? {middle} Nothing changes until you save Settings.", question.Text);
        Assert.Equal("Update Sound Scheme", English(() => question.Title));
        Assert.False(question.OffersReplaceEverything);
    }

    [Theory]
    [InlineData(0, 0, "Add only what's missing: nothing is missing from your copy, so none of its sounds change. Replace everything: every event gets the new version's sound, so any changes you made are lost.")]
    [InlineData(1, 1, "Add only what's missing: 1 event your copy doesn't have gets a sound, and nothing else changes. Replace everything: every event gets the new version's sound, so any changes you made are lost. 1 sound file it doesn't use is deleted when you save.")]
    [InlineData(3, 2, "Add only what's missing: 3 events your copy doesn't have get a sound, and nothing else changes. Replace everything: every event gets the new version's sound, so any changes you made are lost. 2 sound files it doesn't use are deleted when you save.")]
    public void TheUntrackedQuestionReadsAsBefore(int added, int replacedFiles, string middle)
    {
        var question = English(() => SoundSchemeUpdate.Question("Rain", Plan(0, added, 4, SoundSchemeUpdateMode.AddMissingOnly), 0, replacedFiles));
        Assert.Equal(
            "Update Rain with the gallery's newer version? You added it before QuickMail kept track of the changes you make, so it can't tell yours from the gallery's. "
            + middle + " Cancel leaves your copy as it is. Nothing changes until you save Settings.",
            question.Text);
        Assert.True(question.OffersReplaceEverything);
    }

    [Fact]
    public void TheUntrackedQuestionQuotesTheButtonsByTheirNames()
    {
        English(() =>
        {
            Assert.StartsWith(Strings.SoundSchemeUpdate_AddMissingName + ":", Strings.SoundSchemeUpdate_AddMissingNothing, StringComparison.Ordinal);
            Assert.StartsWith(Strings.SoundSchemeUpdate_AddMissingName + ":", Strings.SoundSchemeUpdate_AddMissingEvents_One, StringComparison.Ordinal);
            Assert.StartsWith(Strings.SoundSchemeUpdate_AddMissingName + ":", Strings.SoundSchemeUpdate_AddMissingEvents_Other, StringComparison.Ordinal);
            Assert.StartsWith(Strings.SoundSchemeUpdate_ReplaceName + ":", Strings.SoundSchemeUpdate_ReplaceEverythingLoses, StringComparison.Ordinal);
            Assert.StartsWith(Strings.Common_Cancel + " ", Strings.SoundSchemeUpdate_CancelLeaves, StringComparison.Ordinal);
            return 0;
        });
    }

    // ── Sound Tutorial ───────────────────────────────────────────────────────

    [Theory]
    [InlineData("Glass", "Glass")]
    [InlineData("My calm scheme", "My calm")]
    [InlineData("Calm Scheme ", "Calm")]
    [InlineData("Schemes", "Schemes")]
    public void TheTutorialIntroReadsAsBeforeAndSaysSchemeOnce(string schemeName, string said)
    {
        var intro = English(() => SoundTutorialViewModel.IntroFor(new SoundScheme("user-1", schemeName, isBuiltIn: false)));
        Assert.Equal($"Arrow to an event and press Space to hear it in the {said} scheme. Change sounds in Settings, Sounds.", intro);
    }

    [Fact]
    public void TheTutorialNotesReadAsBefore()
    {
        English(() =>
        {
            Assert.Equal("No sound.", Strings.SoundTutorialVm_NoSound);
            Assert.Equal("Its sound file is missing, so the built-in sound plays.", Strings.SoundTutorialVm_FileMissing);
            // The word the intro drops from a name ending with it is the word the intro adds.
            Assert.Contains("{0} " + Strings.SoundTutorialVm_SchemeWord, Strings.SoundTutorialVm_Intro, StringComparison.Ordinal);
            return 0;
        });
    }

    // ── Under the pseudo-language ────────────────────────────────────────────

    [Fact]
    public void TheWindowsTextComesFromStrings()
    {
        var texts = Pseudo(() =>
        {
            var vm = new SoundGalleryViewModel(new FakeGallery([]));
            var said = new List<string>();
            vm.AnnouncementRequested += (text, _) => said.Add(text);
            vm.LoadAsync(CancellationToken.None).GetAwaiter().GetResult();
            var list = new List<string>(said) { vm.Status, vm.AddLabel, vm.AddName };
            vm.SelectedEntry = new SoundGalleryRow(Entry(), SoundGalleryState.Added);
            vm.SayAlreadyAdded();
            list.AddRange([said[^1], vm.Details, vm.SelectedEntry.AccessibleName, vm.SelectedEntry.HelpText]);
            vm.SelectedEntry = new SoundGalleryRow(Entry(description: "", withSound: null), SoundGalleryState.UpdateAvailable);
            list.AddRange([vm.Details, vm.SelectedEntry.AccessibleName, vm.SelectedEntry.HelpText, vm.AddLabel, vm.AddName]);
            vm.SelectedEntry = new SoundGalleryRow(Entry(withSound: 1), SoundGalleryState.New);
            vm.DownloadSelectedAsync(CancellationToken.None).GetAwaiter().GetResult();
            list.AddRange([said[^1], vm.SelectedEntry.AccessibleName]);
            list.AddRange([SoundGalleryService.Unreachable, SoundGalleryService.NotTrusted, SoundGalleryService.NeedsUpdate]);
            foreach (var plan in new[] { Plan(1, 1, 1, silenced: 1), Plan(2, 2, 2, silenced: 2), Plan(0, 0, 0) })
            {
                list.Add(SoundSchemeUpdate.Question("Rain", plan, 1).Text);
                list.Add(SoundSchemeUpdate.Question("Rain", plan, 3).Text);
            }
            foreach (var added in new[] { 0, 1, 3 })
                list.Add(SoundSchemeUpdate.Question("Rain", Plan(0, added, 0, SoundSchemeUpdateMode.AddMissingOnly), 0, added).Text);
            list.Add(SoundSchemeUpdate.Title);
            list.Add(SoundTutorialViewModel.IntroFor(new SoundScheme("user-1", "Glass", isBuiltIn: false)));
            return list;
        });
        foreach (var text in texts)
            Assert.False(UiLanguage.HasEnglishOutsideStrings(text), text);
    }

    // ── The code-behind ──────────────────────────────────────────────────────

    [Fact]
    public void TheWindowsCodeTypesNoEnglishIntoTitlesDescriptionsOrAnnouncements()
    {
        // Palette titles and announcements come from Strings.resx; a string literal in any of them
        // would be English in every language.
        string[] files =
        [
            "Views/SoundGalleryWindow.xaml.cs",
            "Views/SoundSchemeNameDialog.xaml.cs",
            "Views/SoundSchemeUpdateDialog.xaml.cs",
            "Views/SoundTutorialWindow.xaml.cs",
        ];
        var literal = new Regex(@"(?:title:|description:|Announce\(\s*this,|new CommandDefinition\(""[\w.]+"",\s*Strings\.\w+,)\s*[$@]*""");
        var registrations = 0;
        foreach (var file in files)
        {
            var source = File.ReadAllText(Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail", file));
            var found = literal.Matches(source).Select(m => m.Value).ToList();
            Assert.True(found.Count == 0, $"English typed into {file}: " + string.Join(", ", found));
            registrations += Regex.Count(source, @"new CommandDefinition\(""[\w.]+"",\s*Strings\.Commands_Category\w+,\s*Strings\.");
        }
        Assert.True(registrations >= 5, $"Only {registrations} command titles from Strings were found; the scan is not seeing the registrations.");
    }
}

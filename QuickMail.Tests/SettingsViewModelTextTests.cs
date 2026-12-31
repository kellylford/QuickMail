using System;
using System.Globalization;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The sentences the Settings view models build from Strings.resx (#1313, phase 2). Each one used to
/// be composed inline in English, from pieces or with an inline plural; these pin the English word for
/// word, one and several, so a resource that drifts or a placeholder in the wrong place fails here.
/// The last test reads the former constants under the pseudo-language, so none of them can go back to
/// text captured once. Windowless: only static members and a plain row object are used.
/// </summary>
public class SettingsViewModelTextTests
{
    // Runs code in US English, or another UI language, then puts both cultures back. They are per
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

    [Theory]
    [InlineData(false, 0, 0, "Added the sound scheme Wood. Save to keep it.")]
    [InlineData(false, 1, 0, "Added the sound scheme Wood, with 1 sound file. Save to keep it.")]
    [InlineData(false, 3, 0, "Added the sound scheme Wood, with 3 sound files. Save to keep it.")]
    [InlineData(false, 0, 1, "Added the sound scheme Wood. 1 event had a sound file that was missing or could not be played, and now has no sound. Save to keep it.")]
    [InlineData(false, 2, 4, "Added the sound scheme Wood, with 2 sound files. 4 events had a sound file that was missing or could not be played, and now have no sound. Save to keep it.")]
    [InlineData(true, 0, 0, "Updated Wood. Save to keep it.")]
    [InlineData(true, 1, 1, "Updated Wood, with 1 sound file. 1 event had a sound file that was missing or could not be played, and now has no sound. Save to keep it.")]
    [InlineData(true, 5, 2, "Updated Wood, with 5 sound files. 2 events had a sound file that was missing or could not be played, and now have no sound. Save to keep it.")]
    public void AddingOrUpdatingASchemeSaysWhatCameWithIt(bool updated, int added, int dropped, string expected) =>
        Assert.Equal(expected, English(() => SettingsViewModel.ImportMessage(updated, "Wood", added, dropped)));

    [Theory]
    [InlineData(0, "Saved the sound scheme Glass to Glass.qmsounds.")]
    [InlineData(1, "Saved the sound scheme Glass to Glass.qmsounds. 1 event has no sound in it, because its sound file is missing, or could not be made into a WAV file of 5 MB and 30 seconds or less.")]
    [InlineData(3, "Saved the sound scheme Glass to Glass.qmsounds. 3 events have no sound in it, because their sound files are missing, or could not be made into a WAV file of 5 MB and 30 seconds or less.")]
    public void SavingASchemeToAFileSaysWhatWasLeftOut(int leftOut, string expected) =>
        Assert.Equal(expected, English(() => SettingsViewModel.ExportMessage("Glass", "Glass.qmsounds", leftOut)));

    [Theory]
    [InlineData(false, "Reset Glass to how it ships? Every event goes back to the sound it ships with.")]
    [InlineData(true, "Reset Glass to how it ships? Every event goes back to the sound it ships with. The sound files you added to it are deleted when you save, unless an event still uses them.")]
    public void ResetAsksAboutAddedFilesOnlyWhenThereAreAny(bool hasAddedFiles, string expected) =>
        Assert.Equal(expected, English(() => SettingsViewModel.ResetSchemeQuestion("Glass", hasAddedFiles)));

    [Theory]
    [InlineData(0, "Remove the sound file Ding.wav from the sound scheme Wood? No event uses it. The file is deleted now, even if you then cancel Settings.")]
    [InlineData(1, "Remove the sound file Ding.wav from the sound scheme Wood? 1 event still uses it, and will play a built-in sound instead. The file is deleted now, even if you then cancel Settings.")]
    [InlineData(2, "Remove the sound file Ding.wav from the sound scheme Wood? 2 events still use it, and will play a built-in sound instead. The file is deleted now, even if you then cancel Settings.")]
    public void RemoveFileSaysHowManyEventsUseIt(int uses, string expected) =>
        Assert.Equal(expected, English(() => SettingsViewModel.RemoveSoundFileQuestion("Ding.wav", "Wood", uses)));

    [Theory]
    [InlineData(1, "Forget the 1 person QuickMail remembered sending to? Your address book is not changed.", "Forgot 1 person.")]
    [InlineData(7, "Forget all 7 people QuickMail remembered sending to? Your address book is not changed.", "Forgot 7 people.")]
    public void ForgetSaysHowManyPeople(int count, string question, string done)
    {
        Assert.Equal(question, English(() => SettingsViewModel.ForgetRecipientsQuestion(count)));
        Assert.Equal(done, English(() => SettingsViewModel.ForgotRecipientsText(count)));
    }

    [Fact]
    public void TheClearRecentFoldersQuestionIsOneValue() =>
        Assert.Equal(
            "Clear the recent folders from the Move to Folder and Copy to Folder menus, for every account? Your folders and messages are not changed.",
            English(() => Strings.SettingsVm_ClearRecentFoldersQuestion));

    [Fact]
    public void AnAccountToSignInSaysWhetherItStillNeedsTo()
    {
        using var row = new SettingsImportedViewModel.SignInRow(new AccountModel { AccountName = "Work" });
        Assert.Equal("Work, needs sign-in", English(() => row.AccessibleName));
        row.SignedIn = true;
        Assert.Equal("Work, signed in", English(() => row.AccessibleName));
    }

    [Theory]
    [InlineData(new[] { "A", "B" }, "A and B")]
    [InlineData(new[] { "A", "B", "C" }, "A, B and C")]
    public void ConflictingCommandsAreJoinedWithAnd(string[] titles, string expected) =>
        Assert.Equal(expected, English(() => SettingsViewModel.JoinTitles(titles)));

    [Fact]
    public void SmallPiecesKeepTheirEnglish()
    {
        Assert.Equal("50%", English(() => new SoundVolumeOption(50).Label));
        Assert.Equal("Gone.wav (missing)", English(() => SoundChoiceList.Missing(SoundRef.Custom("Gone.wav")).Label));
    }

    [Fact]
    public void TheFormerConstantsAreReadInTheUiLanguage()
    {
        // These were const English, fixed at compile time. Read under the pseudo-language, each must
        // come back wrapped.
        var texts = With(UiLanguage.PseudoLocale, () => new[]
        {
            SettingsViewModel.ThemeDefaultFontLabel,
            SoundChoiceList.DefaultRuleSoundLabel,
            SoundChoiceList.ForRules()[0].Label,
        });

        foreach (var text in texts)
            Assert.False(UiLanguage.HasEnglishOutsideStrings(text), text);
    }
}

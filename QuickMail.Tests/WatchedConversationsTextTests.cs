using System;
using System.Linq;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The Watched Conversations window's text, now from Strings.resx (#1313, phase 2): the English word
/// for word, the plural choices, the hard-coded Alt letters read from resources, the pseudo-language
/// reading, and a scan of the window's code. Windowless: only the view model, its rows, the strings
/// and the source file are used.
/// </summary>
public class WatchedConversationsTextTests
{
    private static WatchRow Row(int? count) =>
        new(new WatchedConversation { NormalizedSubject = "budget", Label = "Budget", CreatedUtc = DateTimeOffset.UtcNow }) { MessageCount = count };

    [Fact]
    public void TheWindowKeepsItsEnglish()
    {
        var texts = WindowSourceScan.InUiCulture("en-US", () => new[]
        {
            Row(1).CountText,
            Row(5).CountText,
            Row(null).CountText,
            Row(2).DisplayText,
            Row(2).DetailText,
            new WatchedConversationsViewModel(new StubWatchService(), new StubLocalStoreService()).Status,
            StringsHelper.Count(1, Strings.WatchedConversationsVm_Count_One, Strings.WatchedConversationsVm_Count_Other),
            StringsHelper.Count(3, Strings.WatchedConversationsVm_Count_One, Strings.WatchedConversationsVm_Count_Other),
        });
        var since = Row(2).WatchedSince;
        Assert.Equal(
        [
            "1 message",
            "5 messages",
            "count unavailable",
            $"Budget, 2 messages, watched {since}",
            $"2 messages · watched {since}",
            "No watched conversations. Press Ctrl+Shift+W on a message to watch its conversation.",
            "1 watched conversation.",
            "3 watched conversations.",
        ], texts);
    }

    [Fact]
    public void TheAltLettersComeFromTheStrings()
    {
        var keys = WindowSourceScan.InUiCulture("en-US", () => new[]
        {
            AltLetters.KeyFor(Strings.WatchedConversations_GoToLetter),
            AltLetters.KeyFor(Strings.WatchedConversations_RenameLetter),
            AltLetters.KeyFor(Strings.WatchedConversations_StopLetter),
            AltLetters.KeyFor(Strings.WatchedConversations_CloseLetter),
        });
        Assert.Equal([System.Windows.Input.Key.G, System.Windows.Input.Key.R, System.Windows.Input.Key.S, System.Windows.Input.Key.C], keys);
    }

    /// <summary>
    /// Every Alt letter written in Strings, in every language QuickMail offers and the pseudo-language,
    /// is one A–Z letter, and no two in the same window share it: anything else matches no key, or
    /// the wrong button.
    /// </summary>
    [Fact]
    public void EveryLanguagesAltLettersAreSingleDistinctLetters()
    {
        var windows = new (string Window, Func<string>[] Letters)[]
        {
            ("Watched Conversations",
            [
                () => Strings.WatchedConversations_GoToLetter, () => Strings.WatchedConversations_RenameLetter,
                () => Strings.WatchedConversations_StopLetter, () => Strings.WatchedConversations_CloseLetter,
            ]),
            ("Folder Picker",
            [
                () => Strings.FolderPicker_NewFolderLetter, () => Strings.FolderPicker_OpenLetter,
                () => Strings.FolderPicker_CancelLetter,
            ]),
        };
        foreach (var culture in UiLanguage.Available.Append(UiLanguage.PseudoLocale))
            foreach (var (window, letters) in windows)
            {
                var values = WindowSourceScan.InUiCulture(culture, () => letters.Select(l => l()).ToArray());
                foreach (var value in values)
                    Assert.True(value.Length == 1 && value[0] is >= 'A' and <= 'Z', $"{culture} {window}: \"{value}\" is not one letter A–Z.");
                Assert.True(values.Distinct().Count() == values.Length, $"{culture} {window}: letters repeat: {string.Join(", ", values)}");
            }
    }

    [Fact]
    public void TheTextIsReadInTheUiLanguage()
    {
        var texts = WindowSourceScan.InUiCulture(UiLanguage.PseudoLocale, () => new[]
        {
            Row(1).CountText,
            Row(null).CountText,
            new WatchedConversationsViewModel(new StubWatchService(), new StubLocalStoreService()).Status,
            StringsHelper.Count(4, Strings.WatchedConversationsVm_Count_One, Strings.WatchedConversationsVm_Count_Other),
            Strings.WatchedConversations_Title,
            Strings.WatchedConversations_Hint,
            Strings.WatchedConversationsVm_NoCachedMessages,
        });
        foreach (var text in texts)
            Assert.False(UiLanguage.HasEnglishOutsideStrings(text), text);
    }

    [Fact]
    public void TheWindowsCodeTypesNoEnglishIntoTitlesOrAnnouncements() =>
        WindowSourceScan.AssertNoTypedEnglish("WatchedConversationsWindow.xaml.cs", minimumCommands: 4, minimumAnnouncements: 2);
}

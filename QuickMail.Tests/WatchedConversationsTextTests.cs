using System;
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
            FolderPickerWindow.LetterKey(Strings.WatchedConversations_GoToLetter),
            FolderPickerWindow.LetterKey(Strings.WatchedConversations_RenameLetter),
            FolderPickerWindow.LetterKey(Strings.WatchedConversations_StopLetter),
            FolderPickerWindow.LetterKey(Strings.WatchedConversations_CloseLetter),
        });
        Assert.Equal([System.Windows.Input.Key.G, System.Windows.Input.Key.R, System.Windows.Input.Key.S, System.Windows.Input.Key.C], keys);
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

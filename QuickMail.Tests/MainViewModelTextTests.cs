using System;
using System.Globalization;
using QuickMail.Helpers;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The sentences MainViewModel builds from Strings.resx (#1313, phase 2). Each one used to be
/// composed inline in English; these pin the English word for word, one and several, so a
/// resource that drifts or a placeholder in the wrong place fails here. The last test reads the
/// former constants under the pseudo-language, so none of them can go back to text captured once.
/// Windowless: only static members are used.
/// </summary>
public class MainViewModelTextTests
{
    // Runs code in US English, or another UI language, then puts both cultures back. They are per
    // thread (async-local), so parallel tests are unaffected.
    private static T With<T>(string uiCulture, Func<T> body)
    {
        // The virtual folder names are read once, when MainViewModel's type loads. Load it in English
        // first, so a test here never leaves other tests with names in another language.
        _ = MainViewModel.AllMailFolder;
        var (ui, fmt) = (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture);
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(uiCulture);
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        try { return body(); }
        finally { (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture) = (ui, fmt); }
    }

    private static T English<T>(Func<T> body) => With("en-US", body);

    [Theory]
    [InlineData("ACCEPTED", "Calendar response sent: accepted — Budget review.",
                "You accepted this meeting. It's been added to your calendar, and your reply was sent to the organizer.")]
    [InlineData("TENTATIVE", "Calendar response sent: tentatively accepted — Budget review.",
                "You tentatively accepted this meeting. It's been added to your calendar, and your reply was sent to the organizer.")]
    [InlineData("DECLINED", "Calendar response sent: declined — Budget review.",
                "You declined this meeting. Your reply was sent to the organizer.")]
    public void InvitationRepliesSayWhatTheyDid(string partStat, string sent, string card)
    {
        Assert.Equal(sent, English(() => MainViewModel.InviteResponseSentText(partStat, "Budget review")));
        Assert.Equal(card, English(() => MainViewModel.InviteResponseCardText(partStat)));
    }

    [Fact]
    public void AReplyQuickMailDoesNotSend_HasNoWords()
    {
        // The words are chosen by PARTSTAT, and QuickMail sends only the three above.
        Assert.Throws<ArgumentOutOfRangeException>(() => MainViewModel.InviteResponseSentText("DELEGATED", "Budget review"));
        Assert.Throws<ArgumentOutOfRangeException>(() => MainViewModel.InviteResponseCardText("DELEGATED"));
    }

    [Theory]
    [InlineData(0, null, "Client-side rules: 3 active, 1 disabled — Last run: not yet run")]
    [InlineData(0, "9:15 AM", "Client-side rules: 3 active, 1 disabled — Last run: 9:15 AM")]
    [InlineData(4, null, "Client-side rules: 3 active, 1 disabled — Last run: 4 matched (not yet run)")]
    [InlineData(4, "9:15 AM", "Client-side rules: 3 active, 1 disabled — Last run: 4 matched (9:15 AM)")]
    public void TheRulesSummaryHasFourForms(int matched, string? lastRun, string expected) =>
        Assert.Equal(expected, English(() => MainViewModel.RulesSummaryText(3, 1, matched, lastRun)));

    [Theory]
    [InlineData(null, null, "Inbox - Work - QuickMail")]
    [InlineData("budget", null, "Inbox - Work — Search: budget - QuickMail")]
    [InlineData(null, "Unread", "Inbox - Work — Unread - QuickMail")]
    [InlineData("budget", "Unread", "Inbox - Work — Search: budget - QuickMail")]
    public void TheWindowTitleNamesThePlaceThenTheSearchOrFilter(string? search, string? filter, string expected) =>
        Assert.Equal(expected, English(() => MainViewModel.WindowTitleText("Inbox - Work", search, filter)));

    [Theory]
    [InlineData(1, 1, new[] { "Home" }, "1 message deleted. 1 message was not deleted, because Home has no Trash folder.")]
    [InlineData(3, 2, new[] { "Home" }, "3 messages deleted. 2 messages were not deleted, because Home has no Trash folder.")]
    [InlineData(1, 1, new[] { "Home", "Club" }, "1 message deleted. 1 message was not deleted, because Home, Club have no Trash folder.")]
    [InlineData(2, 5, new[] { "Home", "Club" }, "2 messages deleted. 5 messages were not deleted, because Home, Club have no Trash folder.")]
    public void KeptForWantOfATrashFolderSaysWhatWentAndWhatStayed(int deleted, int kept, string[] accounts, string expected) =>
        Assert.Equal(expected, English(() => MainViewModel.KeptForNoTrashText(deleted, kept, accounts)));

    [Fact]
    public void RemindersSayHowLongAndWhen()
    {
        var start = new DateTime(2026, 12, 18, 15, 30, 0);
        // The short time as US English writes it on this machine (ICU puts a narrow space before PM).
        var at = start.ToString("t", CultureInfo.GetCultureInfo("en-US"));

        var one = English(() => MainViewModel.ReminderTexts("Standup", null, 1, start));
        Assert.Equal(("Standup", $"In 1 minute, at {at}", $"Reminder. Standup in 1 minute, at {at}."), one);

        var many = English(() => MainViewModel.ReminderTexts("  ", "Room 4", 15, start));
        Assert.Equal(("Appointment", $"In 15 minutes, at {at}. Room 4", $"Reminder. Appointment in 15 minutes, at {at}."), many);
    }

    [Theory]
    [InlineData(1, "Marked message as read.")]
    [InlineData(4, "Marked 4 messages as read.")]
    public void MarkedReadSaysHowMany(int count, string expected) =>
        Assert.Equal(expected, English(() => MainViewModel.MarkedReadText(count)));

    [Theory]
    [InlineData(1, 1, "Downloading 1 of 1 attachment…")]
    [InlineData(2, 3, "Downloading 2 of 3 attachments…")]
    public void DownloadingAttachmentsSaysWhichOfHowMany(int position, int total, string expected) =>
        Assert.Equal(expected, English(() => MainViewModel.DownloadingAttachmentText(position, total)));

    [Fact]
    public void TheFormerConstantsAreReadInTheUiLanguage()
    {
        // These were const or static readonly English, fixed before the UI language was applied.
        // Read under the pseudo-language, each must come back wrapped.
        var texts = With(UiLanguage.PseudoLocale, () => new[]
        {
            MainViewModel.TrashDeleteQuestion(1, 1),
            MainViewModel.TrashDeleteQuestion(1, 3),
            MainViewModel.EmptyTrashQuestion([("Work", 3)]),
            MainViewModel.EmptyTrashQuestion([("Work", 3), ("Home", 0)]),
            MainViewModel.NoArchiveFolderText,
            MainViewModel.AlreadyArchivedText,
            MainViewModel.DeleteFolderTitle,
            MainViewModel.TrashDeleteTitle,
            MainViewModel.EmptyTrashNoScope,
            MainViewModel.EmptyTrashWhileSearching,
            MainViewModel.SharedMailboxRulesStatus,
            MainViewModel.NoUpdateText,
        });

        foreach (var text in texts)
            Assert.False(UiLanguage.HasEnglishOutsideStrings(text), text);
    }
}

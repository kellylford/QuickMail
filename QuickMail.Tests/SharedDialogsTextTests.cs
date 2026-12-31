using System;
using System.Collections.Generic;
using System.Globalization;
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
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The shared text that isn't one window's (#1313): failure reports, the startup boxes (--help, a bad
/// --profileDir, a missing WebView2 Runtime, a failed start), an email file that won't open, the
/// message body's link menu and link reports, the recent-folder submenus, and what a folder rename or a
/// folder remap says. Each used to be English typed into the code; these pin the English word for word,
/// for one and for several where a count is involved, and check that under the pseudo-language none of
/// it is left in English. Windowless: static helpers, records and the resources themselves.
/// </summary>
public class SharedDialogsTextTests
{
    private static T English<T>(Func<T> body) => AccountsTextTests.English(body);

    private static T Pseudo<T>(Func<T> body) => AccountsTextTests.With(UiLanguage.PseudoLocale, body);

    // ── Failure reports ──────────────────────────────────────────────────────

    [Theory]
    [InlineData(nameof(ReportedWindow.Message), "message")]
    [InlineData(nameof(ReportedWindow.CommandPalette), "command palette")]
    [InlineData(nameof(ReportedWindow.SoundTutorial), "sound tutorial")]
    [InlineData(nameof(ReportedWindow.RulesManager), "Rules Manager")]
    [InlineData(nameof(ReportedWindow.NewMessage), "new message window")]
    [InlineData(nameof(ReportedWindow.Reply), "reply window")]
    [InlineData(nameof(ReportedWindow.Forward), "forward window")]
    [InlineData(nameof(ReportedWindow.Draft), "draft window")]
    [InlineData(nameof(ReportedWindow.Template), "template window")]
    public void AFailureReportNamesEachWindowAsBefore(string windowName, string name)
    {
        var window = Enum.Parse<ReportedWindow>(windowName);
        English(() =>
        {
            Assert.Equal($"QuickMail couldn't open the {name}.", FailureReport.WindowFailed(window));
            Assert.Equal($"The {name} opened, but something went wrong while it was opening.", FailureReport.WindowOpenedWithError(window));
            return 0;
        });
        // The log keeps its English whatever the UI language.
        Assert.Equal(name, Pseudo(() => FailureReport.LogName(window)));
    }

    [Fact]
    public void EveryReportedWindowHasItsOwnSentences()
    {
        var windows = Enum.GetValues<ReportedWindow>();
        English(() =>
        {
            Assert.Equal(windows.Length, windows.Select(FailureReport.WindowFailed).Distinct().Count());
            Assert.Equal(windows.Length, windows.Select(FailureReport.WindowOpenedWithError).Distinct().Count());
            return 0;
        });
        // The log tells them apart too.
        Assert.Equal(windows.Length, windows.Select(FailureReport.LogName).Distinct().Count());
    }

    [Fact]
    public void ACommandFailureAndTheReportsTextReadAsBefore()
    {
        English(() =>
        {
            Assert.Equal("QuickMail couldn't finish that command.", FailureReport.CommandFailed);
            var text = FailureReport.Text(FailureReport.WindowFailed(ReportedWindow.Reply), new InvalidOperationException("outer", new FormatException("inner")));
            Assert.StartsWith("QuickMail couldn't open the reply window." + Environment.NewLine + Environment.NewLine + "FormatException: inner", text, StringComparison.Ordinal);
            Assert.Equal("The details are in this file:", Strings.FailureReport_DetailsInFile);
            return 0;
        });
    }

    // ── Startup ──────────────────────────────────────────────────────────────

    // The --help text as it was, but for two descriptions whose line breaks now come from wrapping
    // (--updateFeed and --startup): their words are unchanged.
    private const string Usage =
        "Usage: QuickMail.exe [options] [file.eml]\n\n" +
        "  file.eml              Open this email file in its own window. If QuickMail\n" +
        "                        is already running, it opens there. A file marked\n" +
        "                        X-Unsent: 1 opens as a new message to edit and send.\n\n" +
        "Options:\n" +
        "  --profileDir <path>   Store all data in <path> instead of the default\n" +
        "                        %AppData%\\QuickMail directory. The directory is\n" +
        "                        created if it does not already exist.\n\n" +
        "  --online              Run in fully online mode: fetch everything live from\n" +
        "                        IMAP on every folder selection. Nothing is read from\n" +
        "                        or written to the local SQLite cache.\n\n" +
        "  --soundGallery <path> Browse sound schemes in <path> (a folder or https URL)\n" +
        "                        instead of the published gallery. It must be signed\n" +
        "                        with the gallery's key.\n\n" +
        "  --updateFeed <path>   Check for updates in <path> (a folder or URL of\n" +
        "                        Velopack packages) instead of GitHub Releases. For\n" +
        "                        testing update delivery.\n\n" +
        "  --pseudoLocale        Show and speak every translatable string in brackets,\n" +
        "                        to find text that is still hard-coded in English.\n" +
        "                        Findings go to l10n-english.log in the profile. Use a\n" +
        "                        test profile, and don't send real mail.\n\n" +
        "  --startup             Passed by Windows when it starts QuickMail as you sign\n" +
        "                        in (Settings > Startup). Starts minimized if that\n" +
        "                        option is on.\n\n" +
        "  --help                Show this message and exit.\n\n" +
        "  /debug                Write verbose debug output to quickmail.log.";

    [Fact]
    public void TheHelpTextReadsAsBefore() => Assert.Equal(Usage, English(App.UsageText));

    [Fact]
    public void AHelpEntryWrapsBesideItsNameAndALongNameHasALineOfItsOwn()
    {
        Assert.Equal("  --x                   one two", App.HelpEntry("--x", "one  two"));
        var longName = App.HelpEntry("--aVeryLongOptionName <path>", "Text.");
        Assert.Equal("  --aVeryLongOptionName <path>\n                        Text.", longName);
        var word = new string('w', 70);
        var wrapped = App.HelpEntry("--y", "a " + word + " b").Split('\n');
        Assert.Equal(["  --y                   a", "                        " + word, "                        b"], wrapped);
    }

    [Fact]
    public void TheProfileAndStartupBoxesReadAsBefore()
    {
        English(() =>
        {
            Assert.Equal("Cannot use profile directory:\n  X:\\p\n\nThe path exists as a file, not a directory.\n\nCheck the --profileDir argument and try again.",
                App.ProfileErrorText(@"X:\p", Strings.Profile_PathIsFile));
            Assert.Equal("QuickMail — Invalid Profile Directory", Strings.App_ProfileDirCaption);
            Assert.Equal("The path is not valid: Bad.", StringsHelper.Format(Strings.Profile_PathNotValid, "Bad."));
            Assert.Equal("Could not create the directory: Bad.", StringsHelper.Format(Strings.Profile_CouldNotCreate, "Bad."));
            Assert.Equal("The directory is not writable: Bad.", StringsHelper.Format(Strings.Profile_NotWritable, "Bad."));
            Assert.Equal("QuickMail could not start.", Strings.App_CouldNotStart);
            // The box says the details are in the log only when the log was written (#1288).
            Assert.Equal("An unexpected error occurred.", App.UnexpectedErrorText(logged: false));
            Assert.Equal("An unexpected error occurred. The details are in the log.", App.UnexpectedErrorText(logged: true));
            Assert.Equal(
                "QuickMail needs the Microsoft Edge WebView2 Runtime to show messages, and it is not installed on this PC.\n\n" +
                "It is free from Microsoft. On Microsoft's page, choose Download WebView2, run the file it downloads, " +
                "then start QuickMail again. The page is:\n" + WebView2Runtime.DownloadUrl + "\n\n" +
                "Open the page now? QuickMail will close either way.",
                WebView2Runtime.MissingMessage);
            return 0;
        });
    }

    [Fact]
    public void AProfileThatIsAFileGivesTheReasonInTheUiLanguage()
    {
        var file = Path.GetTempFileName();
        try
        {
            English(() =>
            {
                Assert.Null(ProfileContext.TryCreate(file, out var error));
                Assert.Equal("The path exists as a file, not a directory.", error);
                return 0;
            });
            Pseudo(() =>
            {
                ProfileContext.TryCreate(file, out var error);
                Assert.False(UiLanguage.HasEnglishOutsideStrings(error!), error);
                return 0;
            });
        }
        finally { File.Delete(file); }
    }

    /// <summary>
    /// Before UiLanguage.Apply the UI culture is Windows' as it is. Text worded then goes through the
    /// gate Apply uses when following Windows, so a translation that is built in but not offered never
    /// shows, and the thread's culture is as it was afterwards, for Apply to record.
    /// </summary>
    [Theory]
    [MemberData(nameof(GateCases))]
    public void TextWordedBeforeApplyGoesThroughTheLanguageGate(string windows, string used)
    {
        var (seen, after) = AccountsTextTests.With(windows, () =>
            (UiLanguage.BeforeApply(() => CultureInfo.CurrentUICulture.Name), CultureInfo.CurrentUICulture.Name));
        Assert.Equal(used, seen, ignoreCase: true);
        Assert.Equal(windows, after, ignoreCase: true);
    }

    /// <summary>
    /// Windows languages and the culture text is worded in before Apply: one with no offered
    /// translation is shown in English, as Apply would pin it; each offered translation, English in
    /// another region and the pseudo-language are left alone.
    /// </summary>
    public static TheoryData<string, string> GateCases()
    {
        var cases = new TheoryData<string, string> { { "de-DE", "en" }, { "en-GB", "en-GB" }, { UiLanguage.PseudoLocale, UiLanguage.PseudoLocale } };
        Assert.DoesNotContain("de", UiLanguage.Available);   // the first case needs a language not offered
        foreach (var tag in UiLanguage.Available.Where(t => t != "en"))
            cases.Add(tag, tag);
        return cases;
    }

    [Fact]
    public void TextThatFailsBeforeApplyLeavesTheCultureAsItWas()
    {
        var after = AccountsTextTests.With("de-DE", () =>
        {
            Assert.Throws<InvalidOperationException>(() =>
                UiLanguage.BeforeApply<string>(() => throw new InvalidOperationException("worded badly")));
            return CultureInfo.CurrentUICulture.Name;
        });
        Assert.Equal("de-DE", after);
    }

    // ── An email file that won't open ────────────────────────────────────────

    [Fact]
    public void AnEmailFileFailureReadsAsBefore()
    {
        English(() =>
        {
            Assert.Equal("QuickMail couldn't open x.eml. The file could not be found.",
                new EmailFileOpenFailure(@"C:\mail\x.eml", EmailFileOpenFailure.ReasonFor(new FileNotFoundException())).Message);
            Assert.Equal("Access to the file was denied.", EmailFileOpenFailure.ReasonFor(new UnauthorizedAccessException()));
            Assert.Equal("The file is in use by another program.", EmailFileOpenFailure.ReasonFor(new IOException("x", unchecked((int)0x80070020))));
            Assert.Equal("The file name is not valid.", EmailFileOpenFailure.ReasonFor(new ArgumentException()));
            Assert.Equal("The file could not be read.", EmailFileOpenFailure.ReasonFor(new IOException()));
            Assert.Equal("The file could not be opened.", EmailFileOpenFailure.UnexpectedReason);
            return 0;
        });
    }

    // ── Links in a message body ──────────────────────────────────────────────

    private sealed class FailingClipboard : IClipboardService
    {
        public bool SetText(string text) => false;
        public string GetText() => string.Empty;
    }

    private static List<string> CopyFailures(string href, string text)
    {
        var said = new List<string>();
        foreach (var item in LinkContextMenuSupport.ItemsFor(new LinkContextMenuSupport.Link(href, text)).Skip(1).Take(2))
            item.Run(new LinkContextMenuSupport.MenuContext(new FailingClipboard(), said.Add, _ => true));
        return said;
    }

    [Fact]
    public void TheLinkMenuAndItsReportsReadAsBefore()
    {
        English(() =>
        {
            Assert.Equal(["Open", "Copy Address", "Copy Text", "New Message to This Address"],
                LinkContextMenuSupport.ItemsFor(new LinkContextMenuSupport.Link("mailto:a@example.com", "Write to us")).Select(i => i.Label));
            Assert.Equal(["Could not copy the link address.", "Could not copy the link text."], CopyFailures("https://example.com/", "Example"));
            Assert.Equal("Could not open the link.", MailtoLink.CouldNotOpenText);
            Assert.Contains("\"QuickMail: Could not open the link.\"", LinkContextMenuSupport.TextScript(MailtoLink.CouldNotOpenText), StringComparison.Ordinal);
            return 0;
        });
        // The message window's and the preview's link failures are one sentence.
        Assert.Equal(Strings.MarkdownPreview_CouldNotOpenLink, MailtoLink.CouldNotOpenText);
    }

    [Fact]
    public void TheRecentFolderSubmenuReadsAsBefore()
    {
        English(() =>
        {
            Assert.Equal("_Other Folder…", RecentFolderMenu.OtherFolderHeader);
            Assert.Equal("Other Folder", Strings.RecentFolderMenu_OtherFolderName);
            return 0;
        });
    }

    // ── Folder rename and remap ──────────────────────────────────────────────

    private static FolderRenameReferences.Report RenameReport(int rules, int views, bool startup)
    {
        var r = new FolderRenameReferences.Report { StartupFolderUpdated = startup };
        r.UpdatedRules.AddRange(Enumerable.Range(1, rules).Select(i => $"Rule {i}"));
        r.UpdatedViews.AddRange(Enumerable.Range(1, views).Select(i => $"View {i}"));
        return r;
    }

    [Theory]
    [InlineData(0, 0, false, "")]
    [InlineData(1, 0, false, "1 rule updated.")]
    [InlineData(3, 0, false, "3 rules updated.")]
    [InlineData(0, 1, false, "1 saved view updated.")]
    [InlineData(0, 2, false, "2 saved views updated.")]
    [InlineData(0, 0, true, "The startup folder updated.")]
    [InlineData(1, 1, false, "1 rule and 1 saved view updated.")]
    [InlineData(2, 0, true, "2 rules and the startup folder updated.")]
    [InlineData(2, 3, true, "2 rules, 3 saved views and the startup folder updated.")]
    public void WhatARenameUpdatedReadsAsBefore(int rules, int views, bool startup, string expected)
        => Assert.Equal(expected, English(() => RenameReport(rules, views, startup).Summary()));

    [Fact]
    public void TheListJoinReadsAsBefore()
    {
        English(() =>
        {
            Assert.Equal("", FolderRenameReferences.JoinWithAnd([]));
            Assert.Equal("a", FolderRenameReferences.JoinWithAnd(["a"]));
            Assert.Equal("a and b", FolderRenameReferences.JoinWithAnd(["a", "b"]));
            Assert.Equal("a, b and c", FolderRenameReferences.JoinWithAnd(["a", "b", "c"]));
            return 0;
        });
    }

    private static readonly Guid Account = Guid.NewGuid();

    private static MailFolderModel Folder(string fullName, string display) =>
        new() { AccountId = Account, FullName = fullName, DisplayName = display };

    [Fact]
    public void TheRenameChecksReadAsBefore()
    {
        List<MailFolderModel> folders = [Folder("INBOX", "Inbox"), Folder("Projects", "Projects"), Folder("Notes", "Notes")];
        string? Check(string proposed, BackendKind backend = BackendKind.ImapSmtp) =>
            FolderRenameReferences.ValidateName(folders[1], proposed, folders, backend).Error;
        English(() =>
        {
            Assert.Equal("Type a name for the folder.", Check(" "));
            Assert.Equal("Projects already has that name.", Check("Projects"));
            Assert.Equal($"A folder name can be at most {FolderRenameReferences.MaxNameLength} characters.", Check(new string('x', FolderRenameReferences.MaxNameLength + 1)));
            Assert.Equal("A folder name cannot contain control characters.", Check("a\tb"));
            Assert.Equal("A folder name on this account cannot contain *.", Check("a*b"));
            Assert.Equal("A folder name on this account cannot contain /.", Check("a/b", BackendKind.Pop3Smtp));
            Assert.Equal("There is already a folder named notes there.", Check("notes"));
            Assert.Equal("A folder name can be at most 1 character.", StringsHelper.Count(1, Strings.FolderRename_TooLong_One, Strings.FolderRename_TooLong_Other));
            return 0;
        });
    }

    private static FolderReferenceRemapper.Report RemapReport(int rules, int views, bool startup, string disabled = "")
    {
        var r = new FolderReferenceRemapper.Report { StartupFolderChanged = startup };
        r.RemappedRules.AddRange(Enumerable.Range(1, rules).Select(i => $"Rule {i}"));
        r.AffectedViews.AddRange(Enumerable.Range(1, views).Select(i => $"View {i}"));
        r.DisabledRules.AddRange(disabled.Split('|', StringSplitOptions.RemoveEmptyEntries));
        return r;
    }

    [Theory]
    [InlineData(0, 0, false, "", "")]
    [InlineData(1, 0, false, "", "1 rule updated")]
    [InlineData(2, 1, false, "", "2 rules updated, 1 view updated")]
    [InlineData(0, 3, true, "", "3 views updated, startup folder updated")]
    [InlineData(0, 0, false, "Broken", "Turned off rule whose folder could not be matched — set a folder to re-enable: Broken")]
    [InlineData(1, 0, false, "A|B", "1 rule updated. Turned off rules whose folder could not be matched — set a folder to re-enable: A, B")]
    public void WhatARemapChangedReadsAsBefore(int rules, int views, bool startup, string disabled, string expected)
        => Assert.Equal(expected, English(() => RemapReport(rules, views, startup, disabled).Summary()));

    // ── Under the pseudo-language ────────────────────────────────────────────

    [Fact]
    public void TheSharedTextComesFromStrings()
    {
        var texts = Pseudo(() =>
        {
            var list = new List<string> { FailureReport.CommandFailed, Strings.FailureReport_DetailsInFile };
            foreach (var window in Enum.GetValues<ReportedWindow>())
                list.AddRange([FailureReport.WindowFailed(window), FailureReport.WindowOpenedWithError(window)]);
            list.AddRange([Strings.App_HelpUsage, Strings.App_HelpFile, Strings.App_HelpOptions, Strings.App_HelpProfileDir,
                Strings.App_HelpOnline, Strings.App_HelpSoundGallery, Strings.App_HelpUpdateFeed, Strings.App_HelpPseudoLocale,
                Strings.App_HelpStartup, Strings.App_HelpHelp, Strings.App_HelpDebug]);
            list.AddRange([Strings.App_ProfileDirCannotUse, Strings.App_ProfileDirCheck, Strings.App_ProfileDirCaption,
                Strings.App_CouldNotStart, Strings.App_UnexpectedError, Strings.App_UnexpectedErrorLogged,
                Strings.WebView2_Missing, Strings.WebView2_MissingHowTo, Strings.WebView2_MissingOpenPage]);
            list.Add(EmailFileOpenFailure.ReasonFor(new FileNotFoundException()));
            list.Add(EmailFileOpenFailure.UnexpectedReason);
            list.AddRange(LinkContextMenuSupport.ItemsFor(new LinkContextMenuSupport.Link("mailto:a@example.com", "Write to us")).Select(i => i.Label));
            list.AddRange(CopyFailures("https://example.com/", "Example"));
            list.Add(StringsHelper.Format(Strings.LinkMenu_StatusLine, MailtoLink.CouldNotOpenText));
            list.AddRange([RecentFolderMenu.OtherFolderHeader, Strings.RecentFolderMenu_OtherFolderName]);
            list.Add(RenameReport(1, 2, true).Summary());
            list.Add(RenameReport(2, 1, false).Summary());
            list.Add(RemapReport(1, 2, true).Summary());
            list.Add(RemapReport(2, 1, false).Summary());
            list.Add(StringsHelper.Count(1, Strings.FolderRemap_TurnedOff_One, Strings.FolderRemap_TurnedOff_Other, ""));
            list.Add(StringsHelper.Count(2, Strings.FolderRemap_TurnedOff_One, Strings.FolderRemap_TurnedOff_Other, ""));
            List<MailFolderModel> folders = [Folder("Projects", "Projects")];
            foreach (var proposed in new[] { "", new string('x', 300), "a\tb", "a*b" })
                list.Add(FolderRenameReferences.ValidateName(folders[0], proposed, folders, BackendKind.ImapSmtp).Error!);
            return list;
        });
        foreach (var text in texts)
            Assert.False(UiLanguage.HasEnglishOutsideStrings(text), text);
    }

    // ── The source ───────────────────────────────────────────────────────────

    private static string Source(string relative) =>
        File.ReadAllText(Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail", relative));

    /// <summary>
    /// No failure report names a window by an English fragment again: each call passes a
    /// <see cref="ReportedWindow"/>. The count proves the scan still sees the calls.
    /// </summary>
    [Fact]
    public void NoFailureReportIsGivenAnEnglishWindowName()
    {
        var fragment = new Regex(@"(?:WindowFailed|WindowOpenedWithError|ReportWindowOpenFailure|DeferWindowOpen)\(\s*[$@]*""|ReportOpenFailureAsync\([^;]*?,\s*[$@]*""\w");
        var reported = 0;
        foreach (var file in new[] { "Views/MainWindow.xaml.cs", "Views/MessageWindow.xaml.cs", "Views/MarkdownPreviewWindow.xaml.cs" })
        {
            var source = Source(file);
            var found = fragment.Matches(source).Select(m => m.Value).ToList();
            Assert.True(found.Count == 0, $"English window name typed into {file}: " + string.Join(", ", found));
            reported += Regex.Count(source, @"ReportedWindow\.\w+");
        }
        Assert.True(reported >= 12, $"Only {reported} ReportedWindow values were found; the scan is not seeing the calls.");
    }

    /// <summary>
    /// The files of this package type no English into a box, a palette title or description, or an
    /// announcement. The count of boxes proves the scan sees App's.
    /// </summary>
    [Fact]
    public void TheSharedCodeTypesNoEnglishIntoBoxesTitlesOrAnnouncements()
    {
        string[] files =
        [
            "App.xaml.cs", "Views/FailureReport.cs", "Views/LinkContextMenuSupport.cs", "Helpers/RecentFolderMenu.cs",
            "Helpers/MailtoLink.cs", "ViewModels/EmailFileOpenFailure.cs", "Services/FolderRenameReferences.cs",
            "Services/FolderReferenceRemapper.cs", "Services/ProfileContext.cs",
        ];
        var literal = new Regex(@"(?:title:|description:|Announce\(\s*this,|SafeModal\.MessageBox\(|\bnew\(|SetName\(\s*\w+,|error = |return \(null,)\s*[$@]*""");
        var boxes = 0;
        foreach (var file in files)
        {
            var source = Source(file);
            var found = literal.Matches(source).Select(m => m.Value).ToList();
            Assert.True(found.Count == 0, $"English typed into {file}: " + string.Join(", ", found));
            boxes += Regex.Count(source, @"SafeModal\.MessageBox\(");
        }
        Assert.True(boxes >= 5, $"Only {boxes} message boxes were found; the scan is not seeing them.");
    }
}

/// <summary>Runs on its own: it changes <see cref="CultureInfo.DefaultThreadCurrentUICulture"/>, which every thread reads.</summary>
[CollectionDefinition(nameof(BeforeApplyCultureFlowTests), DisableParallelization = true)]
public sealed class BeforeApplyCultureFlowCollection;

/// <summary>
/// <see cref="UiLanguage.BeforeApply{T}"/> leaves no culture of its own behind. Setting the culture
/// back by hand would leave an explicit value in the execution context, so work queued after it
/// would keep the Windows language rather than follow the default Apply sets.
/// </summary>
[Collection(nameof(BeforeApplyCultureFlowTests))]
public class BeforeApplyCultureFlowTests
{
    [Fact]
    public void WorkAfterBeforeApplyFollowsTheDefaultApplySets()
    {
        var savedDefault = CultureInfo.DefaultThreadCurrentUICulture;
        string? worded = null, here = null, queued = null;
        Exception? failure = null;
        try
        {
            // Windows' language, with no translation offered, and no culture set on the thread: as at startup.
            CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
            Thread thread;
            using (ExecutionContext.SuppressFlow())   // the test's own culture must not flow in
                thread = new Thread(() =>
                {
                    try
                    {
                        worded = UiLanguage.BeforeApply(() => CultureInfo.CurrentUICulture.Name);
                        // What Apply does next, when a language is chosen.
                        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("nl-NL");
                        here = CultureInfo.CurrentUICulture.Name;
                        queued = Task.Run(() => CultureInfo.CurrentUICulture.Name).GetAwaiter().GetResult();
                    }
                    catch (Exception ex) { failure = ex; }
                }) { IsBackground = true };
            thread.Start();
            Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The probe thread did not finish.");
        }
        finally { CultureInfo.DefaultThreadCurrentUICulture = savedDefault; }

        Assert.Null(failure);
        Assert.Equal("en", worded);
        Assert.Equal("nl-NL", here);
        Assert.Equal("nl-NL", queued);
    }
}

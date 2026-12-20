using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using QuickMail.Helpers;
using QuickMail.Resources;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The text of the About, Update, Update Installed and Report a Bug windows and the keyboard
/// tutorial, now from Strings.resx (#1313, phase 2): the rebuilt sentences word for word in English,
/// the pseudo-language reading, and a scan of the code for literal palette titles and
/// announcements. Windowless: only view models, the strings and source files are used. Send is
/// driven with a fake service; Copy report is not run, since it opens a browser.
/// </summary>
public class AboutUpdateTextTests
{
    private static T With<T>(string uiCulture, Func<T> body)
    {
        var (ui, fmt) = (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture);
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(uiCulture);
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        try { return body(); }
        finally { (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture) = (ui, fmt); }
    }

    private static T English<T>(Func<T> body) => With("en-US", body);

    [Fact]
    public void TheVersionAndUpdateSentencesAreWordForWordWhatTheyWere()
    {
        Assert.Equal("Version 0.8.84", English(() => StringsHelper.Format(Strings.About_Version, "0.8.84")));
        Assert.Equal(
            "Version 0.8.84 of QuickMail is available and will be installed automatically the next time QuickMail starts.",
            English(() => StringsHelper.Format(Strings.Update_Message, "0.8.84")));
        Assert.Equal("QuickMail was updated to version 0.8.84.",
            English(() => StringsHelper.Format(Strings.UpdateInstalled_Message, "0.8.84")));
    }

    [Theory]
    [InlineData(1, 1, "Step 1 of 1")]
    [InlineData(1, 6, "Step 1 of 6")]
    [InlineData(4, 6, "Step 4 of 6")]
    public void TheStepCounterReadsAsItDid(int step, int total, string expected) =>
        Assert.Equal(expected, English(() => TutorialViewModel.StepCounter(step, total)));

    [Fact]
    public void TheTutorialFollowsItsStepsInTheCounterAndInstructions()
    {
        var (first, second, instructions, spoken) = English(() =>
        {
            var vm = new TutorialViewModel();
            vm.Start();
            var a = vm.StepCounterText;
            var said = StringsHelper.Format(Strings.Tutorial_StepAnnouncement, vm.CurrentStep!.InstructionText);
            vm.CheckKeyPress(System.Windows.Input.Key.F6, System.Windows.Input.ModifierKeys.None);
            return (a, vm.StepCounterText, vm.Steps.Select(s => s.InstructionText).ToArray(), said);
        });
        Assert.Equal("Step 1 of 6", first);
        Assert.Equal("Step 2 of 6", second);
        Assert.Equal("Press F6 to cycle focus through all panes. Press Escape to skip.", spoken);
        Assert.Equal(
        [
            "Press F6 to cycle focus through all panes.",
            "Press Ctrl+1 to focus the account list.",
            "Press Ctrl+2 to focus the folder tree.",
            "Press Ctrl+3 to focus the message list.",
            "Press Ctrl+Shift+P to open the Command Palette.",
            "Press Escape to close the reading pane or dismiss dialogs.",
        ], instructions);
    }

    [Fact]
    public void TheCounterIsRaisedOnStartAndOnEachStep()
    {
        var vm = new TutorialViewModel();
        var raised = 0;
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(TutorialViewModel.StepCounterText)) raised++; };
        vm.Start();
        Assert.Equal(1, raised);
        vm.CheckKeyPress(System.Windows.Input.Key.F6, System.Windows.Input.ModifierKeys.None);
        Assert.Equal(2, raised);
    }

    [Fact]
    public async Task ASentReportSaysWhereTheIssueIs()
    {
        var ui = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
        try
        {
            using var vm = new ReportBugViewModel(new FakeBugReportService()) { Summary = "Crash" };
            await vm.SendCommand.ExecuteAsync(null);
            Assert.Equal("Report sent. Issue created: https://github.com/kellylford/QuickMail/issues/1.", vm.StatusMessage);
            Assert.Equal("Close", vm.CancelButtonLabel);

            using var failing = new ReportBugViewModel(new StubBugReportService()) { Summary = "Crash" };
            await failing.SendCommand.ExecuteAsync(null);
            Assert.Equal("Could not send the report automatically. Your report is ready to copy.", failing.StatusMessage);
            Assert.Equal("Cancel", failing.CancelButtonLabel);
        }
        finally { CultureInfo.CurrentUICulture = ui; }
    }

    [Fact]
    public void TheReportBugTextIsWordForWordWhatItWas()
    {
        Assert.Equal(
            "Reports are filed as public issues on GitHub that anyone can read, whether you send one here or submit it on GitHub yourself. Don't include email addresses, names or message content.",
            English(() => ReportBugViewModel.PublicNotice));
        Assert.Equal("Report copied. Opening GitHub in your browser.", English(() => Strings.ReportBugVm_Copied));
        Assert.Equal("Sending report…", English(() => Strings.ReportBugVm_Sending));
    }

    [Fact]
    public void TheTextIsReadInTheUiLanguage()
    {
        // Read under the pseudo-language each comes back wrapped: none was captured once in English.
        var texts = With(UiLanguage.PseudoLocale, () =>
        {
            var vm = new TutorialViewModel();
            vm.Start();
            using var bug = new ReportBugViewModel(new StubBugReportService());
            return new[]
            {
                ReportBugViewModel.PublicNotice,
                bug.CancelButtonLabel,
                vm.StepCounterText,
                vm.CurrentStep!.InstructionText,
                StringsHelper.Format(Strings.Tutorial_StepAnnouncement, vm.CurrentStep!.InstructionText),
            };
        });
        foreach (var text in texts)
            Assert.False(UiLanguage.HasEnglishOutsideStrings(text), text);
    }

    [Fact]
    public void TheCodeTypesNoEnglishIntoTitlesDescriptionsOrAnnouncements()
    {
        // Palette titles and announcements come from Strings.resx; a string literal in any of them
        // would be English in every language.
        string[] files =
        [
            "Views/AboutDialog.xaml.cs",
            "Views/ReportBugWindow.xaml.cs",
            "Views/TutorialOverlay.xaml.cs",
            "Views/UpdateDialog.xaml.cs",
            "Views/UpdateInstalledDialog.xaml.cs",
            "ViewModels/ReportBugViewModel.cs",
        ];
        var literal = new Regex(@"(?:title:|description:|Announce\(\s*this,|AnnouncementRequested\?\.Invoke\(|StatusMessage\s*=)\s*[$@]*""");
        var titles = 0;
        var announcements = 0;
        foreach (var file in files)
        {
            var source = File.ReadAllText(Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail", file));
            var found = literal.Matches(source).Select(m => m.Value).ToList();
            Assert.True(found.Count == 0, $"English typed into {file}: " + string.Join(", ", found));
            titles += Regex.Count(source, @"title:\s*Strings\.");
            announcements += Regex.Count(source, @"(?:Announce\(\s*this,\s*text|AnnouncementRequested\?\.Invoke\(\s*(?:Strings\.|StatusMessage))");
        }
        Assert.True(titles >= 3, $"Only {titles} command titles from Strings were found; the scan is not seeing the registrations.");
        Assert.True(announcements >= 6, $"Only {announcements} announcements were found; the scan is not seeing them.");
    }
}

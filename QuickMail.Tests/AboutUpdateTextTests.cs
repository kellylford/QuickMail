using System;
using System.Globalization;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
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
                StringsHelper.Format(Strings.Tutorial_StepAnnouncement, vm.CurrentStep!.InstructionText),
            }.Concat(vm.Steps.Select(s => s.InstructionText)).ToArray();
        });
        Assert.Equal(10, texts.Length);
        foreach (var text in texts)
            Assert.False(UiLanguage.HasEnglishOutsideStrings(text), text);
    }

    private sealed class Accounts(params AccountModel[] accounts) : IAccountService
    {
        public List<AccountModel> LoadAccounts() => [.. accounts];
        public void SaveAccounts(List<AccountModel> a) { }
        public void SetDefaultAccount(Guid accountId) { }
    }

    [Fact]
    public void TheBugReportStaysEnglishUnderThePseudoLanguage()
    {
        // The report is read by the developer, so it is built in English whatever the UI language:
        // the preview, as the window shows it, from the real service and the context the main
        // window captures. Under the pseudo-language a translated line would come back wrapped.
        var (preview, context) = With(UiLanguage.PseudoLocale, () =>
        {
            var main = new MainViewModel(
                new StubImapMailService(),
                new Accounts(
                    new AccountModel { Id = Guid.NewGuid(), BackendKind = BackendKind.ImapSmtp },
                    new AccountModel { Id = Guid.NewGuid(), BackendKind = BackendKind.MicrosoftGraph, IsShared = true }),
                new StubCredentialService(), new StubLocalStoreService(), new StubOAuthService(),
                new StubSyncService(), new StubConfigService(), new StubCommandRegistry(), new StubViewService(),
                new StubRuleService(), new StubSmtpService());
            main.LoadAccountList();
            var ctx = main.CaptureBugReportContext();
            using var service = new BugReportService(new FakeCredentialService(),
                new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)),
                "https://relay.example.test/report", "relay-key");
            using var vm = new ReportBugViewModel(service, ctx)
            {
                Summary = "Crash",
                WhatHappened = "It stopped.",
                WhatExpected = "It keeps going.",
                StepsToReproduce = "Open it.",
            };
            return (vm.PreviewText, ctx);
        });

        Assert.DoesNotContain(UiLanguage.PseudoOpen, preview);
        foreach (var value in new[] { context.Theme, context.View, context.Sort, context.MessageOpenMode, context.Accounts })
            Assert.DoesNotContain(UiLanguage.PseudoOpen, value);
        var lines = preview.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        foreach (var heading in new[] { "### What happened", "### What you expected", "### Steps to reproduce", "### Environment" })
            Assert.Contains(heading, lines);
        Assert.Contains("- Accounts: " + context.Accounts, lines);
        Assert.EndsWith(", plus 1 shared mailbox", context.Accounts, StringComparison.Ordinal);
        Assert.Contains(lines, l => l.StartsWith("- View: ", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.StartsWith("- Sort: ", StringComparison.Ordinal));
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
            "ViewModels/TutorialViewModel.cs",
        ];
        // Also a literal joined to anything with +, the way sentences were built from pieces.
        var literal = new Regex(@"(?:(?:title:|description:|Announce\(\s*this,|AnnouncementRequested\?\.Invoke\(|StatusMessage\s*=|InstructionText\s*=|\+)\s*[$@]*""|""\s*\+)");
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

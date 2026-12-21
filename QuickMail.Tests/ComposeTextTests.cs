using System;
using System.Globalization;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The sentences the compose window builds from Strings.resx (#1313, phase 2). Each one used to be
/// composed inline in English, from pieces or with an inline plural; these pin the English word for
/// word, one and several, so a resource that drifts or a placeholder in the wrong place fails here.
/// Windowless: only static members, a view model and plain objects are used; no window is made.
/// </summary>
public class ComposeTextTests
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

    private static ComposeViewModel MakeVm() => new(
        new StubSmtpService(),
        new StubAccountService(),
        new StubCredentialService(),
        new StubImapMailService(),
        new StubTemplateService());

    // Before #1313: $"{total} address{(total == 1 ? "" : "es")} checked. {invalid} unrecognized." and so on.
    [Theory]
    [InlineData(1, 0, 0, "1 address checked. All valid.")]
    [InlineData(3, 0, 0, "3 addresses checked. All valid.")]
    [InlineData(1, 1, 0, "1 address checked. 1 resolved from contacts.")]
    [InlineData(4, 2, 0, "4 addresses checked. 2 resolved from contacts.")]
    [InlineData(1, 0, 1, "1 address checked. 1 unrecognized.")]
    [InlineData(5, 2, 3, "5 addresses checked. 3 unrecognized.")]
    public void CheckAddressesSaysHowManyAndWhatItFound(int total, int resolved, int invalid, string expected) =>
        Assert.Equal(expected, English(() => ComposeWindow.AddressCheckSummary(total, resolved, invalid)));

    [Theory]
    [InlineData(false, "numbered", "Misspelling: teh.")]
    [InlineData(true, "justSuggestions", "Misspelling: teh. the, ten.")]
    [InlineData(true, "numbered", "Misspelling: teh. 1: the, 2: ten.")]
    public void AMisspellingIsSaidWithItsSuggestionsAsSettingsAsk(bool withSuggestions, string verbosity, string expected) =>
        Assert.Equal(expected, English(() => ComposeWindow.SpellingAnnouncement("teh", ["the", "ten"], withSuggestions, verbosity)));

    [Fact]
    public void AMisspellingWithNoSuggestionsIsJustTheWord() =>
        Assert.Equal("Misspelling: qzx.", English(() => ComposeWindow.SpellingAnnouncement("qzx", [], true, "numbered")));

    [Fact]
    public void TheWindowTitleNamesTheMessageAndTheMode()
    {
        using var vm = MakeVm();
        Assert.Equal("New Message - Plain Text - QuickMail", English(() => vm.WindowTitle));
        vm.SetMode(ComposeMode.Markdown);
        Assert.Equal("New Message - Markdown - QuickMail", English(() => vm.WindowTitle));
        Assert.Equal("Mode: Markdown", English(() => vm.ModeDisplay));
        vm.Subject = "Lunch";
        Assert.Equal("Lunch - Markdown - QuickMail", English(() => vm.WindowTitle));
    }

    [Theory]
    [InlineData(new long[] { 2048 }, "1 file, 2 KB of 25 MB limit")]
    [InlineData(new long[] { 1024, 1024 }, "2 files, 2 KB of 25 MB limit")]
    [InlineData(new long[] { 1_572_864, 1_048_576 }, "2 files, 2.5 MB of 25 MB limit")]
    public void TheAttachmentSummaryCountsFilesAndSize(long[] sizes, string expected)
    {
        using var vm = MakeVm();
        foreach (var size in sizes)
            vm.Attachments.Add(new AttachmentModel { FileName = "a.txt", FileSize = size });
        Assert.Equal(expected, English(() => vm.AttachmentSummaryText));
    }

    [Fact]
    public void ASharedMailboxQueueSaysWhichMailbox() =>
        Assert.Equal("Message queued. It will be sent when Team is connected again.",
            English(() => ComposeViewModel.SharedMailboxQueuedMessage(new AccountModel { AccountName = "Team" })));

    [Theory]
    [InlineData(1, "Formatting will be lost when switching to Plain Text, and 1 picture will be removed from the message. Continue?")]
    [InlineData(2, "Formatting will be lost when switching to Plain Text, and 2 pictures will be removed from the message. Continue?")]
    public void SwitchingToPlainTextSaysHowManyPicturesGo(int pictures, string expected) =>
        Assert.Equal(expected, English(() => StringsHelper.Count(pictures,
            Strings.ComposeVm_FormattingAndPicturesLost_One, Strings.ComposeVm_FormattingAndPicturesLost_Other)));

    [Theory]
    [InlineData("Normal text", 0, "Normal text")]
    [InlineData("Normal text", 1, "Quote")]
    [InlineData("Normal text", 2, "Quote, level 2")]
    [InlineData("Heading 2", 1, "Heading 2, quote")]
    [InlineData("Bullet list item", 3, "Bullet list item, quote level 3")]
    public void ABlockInAQuoteIsNamedAsBefore(string label, int depth, string expected) =>
        Assert.Equal(expected, English(() => BlockLabels.WithQuote(label, depth, plainParagraph: label == "Normal text")));

    [Fact]
    public void MarkdownFormattingIsDescribedAsBefore()
    {
        var parts = English(() => MarkdownEditing.DescribeFormattingParts("## a **bold** word", 10));
        Assert.Equal(["Heading 2", "Bold on", "Italic off", "Underline off", "Strikethrough off", "Code off"], parts);
        Assert.Equal("Numbered list item, quote. Bold off, Italic off, Underline off, Strikethrough off, Code off.",
            English(() => MarkdownEditing.DescribeFormatting("> 1. one", 7)));
    }

    // The Paragraph Style menu's check mark was read from the spoken label ("Heading 3"), which is now
    // in the UI language; it is read from the Markdown instead, with the same results.
    // Caret -1 means the end of the text.
    [Theory]
    [InlineData("plain line", -1, 0)]
    [InlineData("", -1, 0)]
    [InlineData("### Title", -1, 3)]
    [InlineData("a\r\n## b", -1, 2)]
    [InlineData("> ### Title", -1, 3)]
    [InlineData("> quoted", -1, 7)]
    [InlineData("> > deeper", -1, 7)]
    [InlineData("- item", -1, -1)]
    [InlineData("> - item", -1, -1)]
    [InlineData("```\ncode\n```", 5, -1)]     // inside the code
    [InlineData("```\ncode\n```", -1, -1)]    // on the closing fence
    [InlineData("```\ncode\n```", 0, 0)]      // on the opening fence: read as a plain line, as before
    [InlineData("Title\n=====", 2, 0)]         // a setext heading is not recognized: a plain line, as before
    [InlineData("Title\n=====", -1, 0)]
    public void TheParagraphStyleAtTheCaretComesFromTheMarkdown(string text, int caret, int expected)
    {
        if (caret < 0) caret = text.Length;
        Assert.Equal(expected, MarkdownEditing.ParagraphStyleAt(text, caret));
        Assert.Equal(expected, With(UiLanguage.PseudoLocale, () => MarkdownEditing.ParagraphStyleAt(text, caret)));
    }

    // Alt+U and Alt+M were handled as fixed keys while the Subject and From labels' letters became
    // translatable. The window now takes both keys, and the boxes' AcceleratorKey, from the labels.
    [Fact]
    public void TheSubjectAndFromKeysAreTheLabelsAccessKeys()
    {
        Assert.Equal(System.Windows.Input.Key.U, English(() => LabelAccessKey.KeyOf(Strings.Compose_SubjectLabel)));
        Assert.Equal(System.Windows.Input.Key.M, English(() => LabelAccessKey.KeyOf(Strings.Compose_FromLabel)));
        Assert.Equal("Alt+U", English(() => LabelAccessKey.GestureOf(Strings.Compose_SubjectLabel)));
        Assert.Equal("Alt+M", English(() => LabelAccessKey.GestureOf(Strings.Compose_FromLabel)));

        // The pseudo-locale keeps the underscore and the letter inside its brackets.
        Assert.Equal(System.Windows.Input.Key.U, With(UiLanguage.PseudoLocale, () => LabelAccessKey.KeyOf(Strings.Compose_SubjectLabel)));
        Assert.Equal(System.Windows.Input.Key.M, With(UiLanguage.PseudoLocale, () => LabelAccessKey.KeyOf(Strings.Compose_FromLabel)));
    }

    [Theory]
    [InlineData("_Onderwerp:", System.Windows.Input.Key.O, "Alt+O")]
    [InlineData("Afzen_der:", System.Windows.Input.Key.D, "Alt+D")]
    [InlineData("Veld _2:", System.Windows.Input.Key.D2, "Alt+2")]
    public void ATranslatedLabelMovesTheKeyWithIt(string label, System.Windows.Input.Key key, string gesture)
    {
        Assert.Equal(key, LabelAccessKey.KeyOf(label));
        Assert.Equal(gesture, LabelAccessKey.GestureOf(label));
    }

    [Theory]
    [InlineData("Van:")]          // no access key
    [InlineData("a__b")]          // a doubled underscore is a literal one
    [InlineData("")]
    [InlineData(null)]
    public void ALabelWithoutAUsableAccessKeyHandlesNoKey(string? label)
    {
        Assert.Null(LabelAccessKey.KeyOf(label));
        Assert.Null(LabelAccessKey.GestureOf(label));
    }

    // A letter with no key of its own is left to WPF's access key handling, which still moves focus
    // to the label's box; the box still reports the key.
    [Fact]
    public void AnAccentedAccessKeyIsReportedButNotHandledHere()
    {
        Assert.Null(LabelAccessKey.KeyOf("_\u00DCber:"));
        Assert.Equal("Alt+\u00DC", LabelAccessKey.GestureOf("_\u00FCber:"));
    }

    [Fact]
    public void TheComposeWindowNoLongerHardCodesTheSubjectAndFromKeys()
    {
        var code = System.IO.File.ReadAllText(System.IO.Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail", "Views", "ComposeWindow.xaml.cs"));
        Assert.DoesNotContain("e.SystemKey == Key.U", code, StringComparison.Ordinal);
        Assert.DoesNotContain("e.SystemKey == Key.M", code, StringComparison.Ordinal);
        Assert.Contains("LabelAccessKey.KeyOf(subject)", code, StringComparison.Ordinal);
        Assert.Contains("LabelAccessKey.KeyOf(from)", code, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1, "1 member — group", "Team, group, 1 member")]
    [InlineData(4, "4 members — group", "Team, group, 4 members")]
    public void AGroupSuggestionSaysHowManyMembers(int members, string secondLine, string name)
    {
        var suggestion = new AddressSuggestion(new GroupModel { Name = "Team", ResolvedMemberCount = members });
        Assert.Equal(secondLine, English(() => suggestion.SecondaryText));
        Assert.Equal(name, English(() => suggestion.Display));
    }

    [Fact]
    public void ARememberedPersonSaysTheyWereSentToBefore()
    {
        var suggestion = new AddressSuggestion(new ContactModel { EmailAddress = "ann@example.com" }, isRecent: true);
        Assert.Equal("ann@example.com — sent to before", English(() => suggestion.SecondaryText));
    }

    [Theory]
    [InlineData(1, "1 address from group 'Team' added in Cc field")]
    [InlineData(3, "3 addresses from group 'Team' added in Cc field")]
    public void AGroupAddedToAFieldSaysHowManyAddresses(int count, string expected)
    {
        Assert.Equal(expected, English(() => AddressSuggestionController.GroupInsertedAnnouncement(count, "Team", "Cc")));
        Assert.Equal("ann@example.com added in To field",
            English(() => AddressSuggestionController.InsertedAnnouncement(" ann@example.com ", Strings.Compose_ToField)));
    }

    [Fact]
    public void PicturesAreNamedInTheUiLanguage()
    {
        Assert.Equal("Image with no description", English(() => new ComposeImage("cid:a", null).AccessibleName));
        Assert.Equal("Decorative image", English(() => new ComposeImage("cid:a", "").AccessibleName));
        var pseudo = With(UiLanguage.PseudoLocale, () => new ComposeImage("cid:a", null).AccessibleName);
        Assert.False(UiLanguage.HasEnglishOutsideStrings(pseudo), pseudo);
    }

    [Fact]
    public void TheFormattingWordsAreReadInTheUiLanguage()
    {
        // Labels that were English literals, now built in the UI language: under the pseudo-language
        // each must come back with no English outside the brackets.
        var texts = With(UiLanguage.PseudoLocale, () => new[]
        {
            BlockLabels.WithQuote(StringsHelper.Format(Strings.ComposeFormat_Heading, 2), 2, plainParagraph: false),
            BlockLabels.WithQuote(Strings.ComposeFormat_NormalText, 2, plainParagraph: true),
            string.Join(" ", MarkdownEditing.DescribeFormattingParts("> - item", 4)),
            ComposeWindow.AddressCheckSummary(2, 0, 1),
            ComposeWindow.SpellingAnnouncement("teh", ["the"], true, "numbered"),
        });
        foreach (var text in texts)
            Assert.False(UiLanguage.HasEnglishOutsideStrings(text), text);
    }
}

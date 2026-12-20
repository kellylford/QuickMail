using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The text of the dialogs a new message opens (Formatting, Include Attachments, Add to Address Book,
/// Image Description, Insert Link, the message preview and Insert Template), now from Strings.resx
/// (#1313, phase 2). Pins the English word for word, the plural choices, the pseudo-language reading,
/// and scans the code-behind for a literal palette title or announcement. Windowless: only static
/// text builders and the template picker's view model run; no window is created.
/// </summary>
public class ComposeDialogsTextTests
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

    private sealed class Templates(List<MessageTemplate> all) : QuickMail.Services.ITemplateService
    {
        public Task<List<MessageTemplate>> LoadAllAsync() => Task.FromResult(all.ToList());
        public Task<MessageTemplate> AddAsync(MessageTemplate item) => Task.FromResult(item);
        public Task UpdateAsync(MessageTemplate item) => Task.CompletedTask;
        public Task DeleteAsync(int id) => Task.CompletedTask;
    }

    private static async Task<TemplatePickerViewModel> Picker(int templates, string search)
    {
        var all = Enumerable.Range(0, templates).Select(i => new MessageTemplate { Title = $"Meeting {i}" }).ToList();
        var vm = new TemplatePickerViewModel(new Templates(all));
        await vm.LoadAsync();
        vm.SearchText = search;
        return vm;
    }

    // ── Insert Template ──────────────────────────────────────────────────────

    [Theory]
    [InlineData(0, "", "0 templates")]
    [InlineData(1, "", "1 template")]
    [InlineData(2, "", "2 templates")]
    [InlineData(1, "meeting", "1 template matching 'meeting'")]
    [InlineData(3, "meeting", "3 templates matching 'meeting'")]
    [InlineData(2, "lunch", "0 templates matching 'lunch'")]
    public async Task TheTemplateCountIsWordForWordWhatItWas(int templates, string search, string expected)
    {
        // Before #1313: $"{count} template{(count == 1 ? "" : "s")}" and "… matching '{q}'".
        var vm = await Picker(templates, search);
        Assert.Equal(expected, English(() => vm.MatchCountText));
    }

    // ── Image Description ────────────────────────────────────────────────────

    [Fact]
    public void TheShrinkLabelNamesTheLimitAndThePicturesWidth() =>
        // Before #1313: $"_Shrink to {ImageProcessing.ShrinkThreshold} pixels wide (it is {width})".
        Assert.Equal("_Shrink to 1600 pixels wide (it is 4032)", English(() => ImageDescriptionDialog.ShrinkLabel(4032)));

    // ── Include Attachments ──────────────────────────────────────────────────

    [Fact]
    public void TheAttachmentPropertiesAreThreeLinesAsBefore()
    {
        var attachment = new AttachmentModel { FileName = "report.pdf", FileSize = 2048, ContentType = "application/pdf" };
        Assert.Equal("File name: report.pdf\nSize: 2 KB\nType: application/pdf",
            English(() => ForwardAttachmentDialogWindow.PropertiesText(attachment)));
    }

    // ── Add to Address Book ──────────────────────────────────────────────────

    [Fact]
    public void ADuplicateGroupNameIsQuotedInTheSentence() =>
        Assert.Equal("A group named \"Family\" already exists. Enter a different name, or pick the existing group from the list.",
            English(() => StringsHelper.Format(Strings.GrabAddresses_GroupExists, "Family")));

    // ── Message preview ──────────────────────────────────────────────────────

    [Theory]
    [InlineData(null, "Compose — Preview — QuickMail")]
    [InlineData("   ", "Compose — Preview — QuickMail")]
    [InlineData(" Lunch on Friday ", "Lunch on Friday — Preview — QuickMail")]
    public void ThePreviewTitleIsWordForWordWhatItWas(string? subject, string expected) =>
        Assert.Equal(expected, English(() => MarkdownPreviewWindow.WindowTitle(subject)));

    [Fact]
    public void AnEmptyPreviewSaysSoAndThePageTitleIsEncodedOnce()
    {
        var html = English(() => MarkdownPreviewWindow.BuildHtml("Tom & Jerry", "", null));
        Assert.Contains(">No content to preview.</p>", html, StringComparison.Ordinal);
        Assert.Contains("<title>Preview — Tom &amp; Jerry</title>", html, StringComparison.Ordinal);

        var untitled = English(() => MarkdownPreviewWindow.BuildHtml(null, "<p>Hi</p>", null));
        Assert.Contains("<title>Preview</title>", untitled, StringComparison.Ordinal);
        Assert.DoesNotContain("No content to preview.", untitled, StringComparison.Ordinal);
    }

    [Fact]
    public void TheEmptyMessageLineIsEncodedOnce()
    {
        // A translation may hold & or <; it must reach the page as text, encoded exactly once.
        var line = MarkdownPreviewWindow.EmptyBodyHtml("Niets & <niks> \"hier\"");
        Assert.Contains(">Niets &amp; &lt;niks&gt; &quot;hier&quot;</p>", line, StringComparison.Ordinal);
        Assert.DoesNotContain("<niks>", line, StringComparison.Ordinal);
        Assert.DoesNotContain("&amp;amp;", line, StringComparison.Ordinal);

        // And the page uses that line, under any UI language.
        foreach (var culture in new[] { "en-US", UiLanguage.PseudoLocale })
        {
            var (html, expected) = With(culture, () => (MarkdownPreviewWindow.BuildHtml("x", "", null),
                MarkdownPreviewWindow.EmptyBodyHtml(Strings.MarkdownPreview_NoContent)));
            Assert.Contains(expected, html, StringComparison.Ordinal);
        }
    }

    // ── Every window ─────────────────────────────────────────────────────────

    [Fact]
    public async Task TheTextIsReadInTheUiLanguage()
    {
        var all = await Picker(2, "");
        var found = await Picker(1, "Meeting");
        var attachment = new AttachmentModel { FileName = "report.pdf", FileSize = 2048, ContentType = "application/pdf" };
        var texts = With(UiLanguage.PseudoLocale, () => new[]
        {
            all.MatchCountText,
            // The search text is the user's; only what surrounds it is checked.
            found.MatchCountText.Replace("Meeting", "1", StringComparison.Ordinal),
            ImageDescriptionDialog.ShrinkLabel(4032),
            MarkdownPreviewWindow.WindowTitle(null),
            MarkdownPreviewWindow.WindowTitle("1"),
            // The file's name, size and type are data.
            ForwardAttachmentDialogWindow.PropertiesText(attachment)
                .Replace("report.pdf", "1", StringComparison.Ordinal)
                .Replace("2 KB", "1", StringComparison.Ordinal)
                .Replace("application/pdf", "1", StringComparison.Ordinal),
            StringsHelper.Format(Strings.GrabAddresses_GroupExists, "1"),
        });

        foreach (var text in texts.SelectMany(t => t.Split('\n')))
            Assert.False(UiLanguage.HasEnglishOutsideStrings(text), text);
    }

    public static TheoryData<string, int> CodeBehind => new()
    {
        // File, and how many texts it words straight from Strings at least.
        { "FormattingListWindow.xaml.cs", 0 },
        { "ForwardAttachmentDialogWindow.xaml.cs", 0 },
        { "GrabAddressesDialog.xaml.cs", 3 },     // three announcements
        { "ImageDescriptionDialog.xaml.cs", 1 },  // the Image Properties title
        { "InsertLinkDialog.xaml.cs", 0 },
        { "MarkdownPreviewWindow.xaml.cs", 3 },   // two palette titles and the link box
        { "TemplatePickerWindow.xaml.cs", 0 },
    };

    // Where text goes: a palette title or description, an announcement, a Title, Content or Text
    // set in code, and the text of a message box.
    private const string TextSite =
        @"(?:\btitle:|\bdescription:|Announce\(this,|\b(?:Title|Content|Text)\s*=(?!=)|(?:SafeModal\.MessageBox|MessageBox\.Show)\(\s*this,)\s*";

    private static readonly Regex Literal = new(TextSite + @"[$@]*""");

    [Theory]
    [InlineData("title: \"Close\"", true)]
    [InlineData("Announce(this, $\"{n} saved\"", true)]
    [InlineData("Title = \"Image Properties\";", true)]
    [InlineData("ShrinkBox.Content = $\"_Shrink to {w}\";", true)]
    [InlineData("FileText.Text = @\"x\";", true)]
    [InlineData("SafeModal.MessageBox(this, \"Could not open the link.\", \"QuickMail\"", true)]
    [InlineData("MessageBox.Show(\r\n            this,\r\n            \"File name\"", true)]
    [InlineData("Title = Strings.ImageDescription_PropertiesTitle;", false)]
    [InlineData("if (Title == \"x\")", false)]
    [InlineData("ContentType = \"application/pdf\"", false)]
    [InlineData("SafeModal.MessageBox(this, Strings.MarkdownPreview_CouldNotOpenLink, \"QuickMail\"", false)]
    public void TheScanFindsEnglishAtEachTextSite(string code, bool english) =>
        Assert.Equal(english, Literal.IsMatch(code));

    [Theory]
    [MemberData(nameof(CodeBehind))]
    public void TheWindowsCodeTypesNoEnglishWhereTextGoes(string file, int fromStrings)
    {
        var source = File.ReadAllText(Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail", "Views", file));
        var found = Literal.Matches(source).Select(m => m.Value).ToList();
        Assert.True(found.Count == 0, $"English typed into {file}: " + string.Join(", ", found));
        var worded = Regex.Count(source, TextSite + @"(?:Strings\.|StringsHelper\.)");
        Assert.True(worded >= fromStrings, $"The scan is not seeing {file}'s text ({worded} found).");
    }
}

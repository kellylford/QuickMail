using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The text the message window builds from Strings.resx (#1313, phase 2), and the message body and
/// invitation card it shares with the reading pane. Each was English typed into the code; these pin
/// the English word for word, and read the text under the pseudo-language, the built message documents
/// included, so none of it can go back to being fixed in English. A scan of the window's code catches a
/// literal title, description or announcement. Windowless: only the view model, a model, static
/// builders and the source file are used.
/// </summary>
public class MessageWindowTextTests
{
    // Runs code in a UI language with US English formats, then puts both cultures back. They are per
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

    private static MessageWindowViewModel ListOf(int count, int selected)
    {
        var vm = new MessageWindowViewModel();
        for (var i = 0; i < count; i++)
            vm.MessageList.Add(new MailMessageSummary { MessageId = i.ToString(CultureInfo.InvariantCulture), Subject = $"S{i}" });
        if (selected >= 0) vm.SelectedMessage = vm.MessageList[selected];
        return vm;
    }

    [Theory]
    [InlineData(1, 0, "Message 1 of 1")]
    [InlineData(5, 1, "Message 2 of 5")]
    [InlineData(12, 11, "Message 12 of 12")]
    public void ThePositionSaysWhereTheMessageIsInItsList(int count, int selected, string expected) =>
        Assert.Equal(expected, English(() => ListOf(count, selected).PositionText));

    [Fact]
    public void ThePositionIsEmptyWithNoMessageSelected() =>
        Assert.Equal(string.Empty, English(() => ListOf(3, -1).PositionText));

    private static IcsModel Invite(string method = "REQUEST") => new()
    {
        Summary = "Planning", OrganizerName = "Ann", Location = "Room 4", Method = method,
        StartTime = new DateTime(2026, 9, 20, 10, 0, 0), EndTime = new DateTime(2026, 9, 20, 11, 0, 0),
    };

    [Fact]
    public void TheCardsNameListsTheMeetingLineByLine()
    {
        var invite = Invite();
        var (summary, start, end) = English(() => (invite.DisplaySummary,
            invite.StartTime!.Value.ToLocalTime().ToString("f", CultureInfo.CurrentCulture),
            invite.EndTime!.Value.ToLocalTime().ToString("t", CultureInfo.CurrentCulture)));
        Assert.Equal(string.Join(Environment.NewLine,
            "Event: Planning", "Organizer: Ann", $"When: {start} - {end}", "Location: Room 4"), summary);
    }

    [Fact]
    public void TheCardsNameGivesOnlyTheStartWhenThereIsNoEnd()
    {
        var invite = new IcsModel { StartTime = new DateTime(2026, 9, 20, 10, 0, 0) };
        var (summary, start) = English(() => (invite.DisplaySummary,
            invite.StartTime!.Value.ToLocalTime().ToString("f", CultureInfo.CurrentCulture)));
        Assert.Equal($"When: {start}", summary);
    }

    [Fact]
    public void TheCardKeepsItsEnglishLabelsAndButtons()
    {
        var card = English(() => EventCardHtmlBuilder.Build(Invite(), themeService: null));
        Assert.Contains(">Event Invitation</div>", card);
        foreach (var label in new[] { "Event:", "Organizer:", "When:", "Location:" })
            Assert.Contains($"<strong>{label}</strong> ", card);
        Assert.Contains("aria-label=\"Accept invitation\"", card);
        Assert.Contains(">Accept</a>", card);
        Assert.Contains("aria-label=\"Tentatively accept invitation\"", card);
        Assert.Contains(">Tentative</a>", card);
        Assert.Contains("aria-label=\"Decline invitation\"", card);
        Assert.Contains(">Decline</a>", card);
    }

    [Fact]
    public void ACancelledMeetingSaysSoAndOffersNoButtons()
    {
        var card = English(() => EventCardHtmlBuilder.Build(Invite("CANCEL"), themeService: null));
        Assert.Contains(">This event has been cancelled by the organizer.</div>", card);
        Assert.DoesNotContain("aria-label=\"Accept invitation\"", card);
    }

    [Fact]
    public void ALongBodyEndsWithTheTruncationNote() =>
        Assert.Equal("abc\n\n[Message truncated for display.]", English(() => MessageBodyHtmlBuilder.Truncate("abcdef", 3)));

    [Fact]
    public void TheWebPicturesNoticeKeepsItsEnglish() =>
        Assert.Equal("Pictures from the web are not shown.", English(() => MessageBodyHtmlBuilder.WebPicturesNoticeText));

    [Fact]
    public void TheTextIsReadInTheUiLanguage()
    {
        // The notice was a const, fixed in English at compile time; the rest was English typed into
        // the code. Under the pseudo-language each must come back wrapped.
        var invite = Invite();
        var texts = With(UiLanguage.PseudoLocale, () => new[]
        {
            MessageBodyHtmlBuilder.WebPicturesNoticeText,
            MessageBodyFocus.Label("Lunch"),
            ListOf(2, 0).PositionText,
            invite.DisplaySummary.Split(Environment.NewLine)[0],
        });

        foreach (var text in texts)
            Assert.False(UiLanguage.HasEnglishOutsideStrings(text), text);
    }

    // What a reader meets in a message document: the text of its body, scripts and styles left out,
    // and every aria-label in it. The messages below hold digits only, so any letter outside the
    // pseudo-language's brackets is QuickMail's own English.
    private static IEnumerable<string> ReadableText(string html)
    {
        foreach (Match label in Regex.Matches(html, "aria-label=\"([^\"]*)\""))
            yield return WebUtility.HtmlDecode(label.Groups[1].Value);
        var start = html.IndexOf("<body", StringComparison.OrdinalIgnoreCase);
        var end = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        var body = start >= 0 && end > start ? html[start..end] : html;
        body = Regex.Replace(body, "<(script|style)\\b.*?</\\1>", " ", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        yield return WebUtility.HtmlDecode(Regex.Replace(body, "<[^>]*>", " "));
    }

    private static void AssertNoEnglish(string what, string html)
    {
        var texts = ReadableText(html).ToList();
        // Something of ours is in the page, wrapped: the check below is not passing on an empty page.
        Assert.Contains(UiLanguage.PseudoOpen, texts[^1]);
        foreach (var text in texts)
            Assert.False(UiLanguage.HasEnglishOutsideStrings(text), $"{what}: {text}");
    }

    private static MailMessageDetail Detail(string html, IcsModel? invite = null) =>
        new() { Subject = "1", HtmlBody = html, CalendarInvite = invite };

    [Fact]
    public void TheInvitationCardIsReadInTheUiLanguage() =>
        With(UiLanguage.PseudoLocale, () =>
        {
            // No times: a formatted date has words of its own, outside any string of ours.
            IcsModel Card(string method) => new() { Summary = "12", OrganizerName = "34", Location = "56", Method = method };
            AssertNoEnglish("invitation", MessageBodyHtmlBuilder.BuildMessageDocument(
                Detail("<p>1</p>", Card("REQUEST")), null, false, null, PictureSources.None).Html);
            AssertNoEnglish("cancellation", EventCardHtmlBuilder.Build(Card("CANCEL"), themeService: null));
            return 0;
        });

    [Fact]
    public void TheBodyNotesAreReadInTheUiLanguage() =>
        With(UiLanguage.PseudoLocale, () =>
        {
            var tables = string.Concat(Enumerable.Repeat("<table><tr><td>1</td></tr></table>",
                MessageBodyHtmlBuilder.MaxRichHtmlTableCount + 1));
            var simplified = MessageBodyHtmlBuilder.BuildMessageDocument(Detail(tables), null, false, null, PictureSources.None).Html;
            Assert.Contains("class=\"note\"", simplified);
            AssertNoEnglish("simplified body", simplified);

            var plainText = MessageBodyHtmlBuilder.BuildMessageDocument(Detail("<p>1</p>"), null, true, null, PictureSources.None).Html;
            Assert.Contains("class=\"note\"", plainText);
            AssertNoEnglish("plain text view", plainText);

            var blocked = MessageBodyHtmlBuilder.BuildMessageDocument(
                Detail("<p>1<img src=\"https://pictures.invalid/a.png\"></p>"), null, false, null,
                new PictureSources(null, null, true));
            Assert.Equal(1, blocked.BlockedWebPictures);
            Assert.Contains(QuickMailLinks.Build(MessageBodyHtmlBuilder.LoadPicturesAction), blocked.Html);
            AssertNoEnglish("pictures notice and Load pictures", blocked.Html);

            var truncated = MessageBodyHtmlBuilder.Truncate("1234", 2);
            Assert.False(UiLanguage.HasEnglishOutsideStrings(truncated), truncated);
            return 0;
        });

    [Fact]
    public void TheWindowsCodeTypesNoEnglishIntoTitlesDescriptionsOrAnnouncements()
    {
        // The palette titles, their descriptions and the announcements come from Strings.resx; a
        // string literal in any of them would be English in every language.
        var source = File.ReadAllText(Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail", "Views", "MessageWindow.xaml.cs"));
        var literal = new Regex(@"(?:title:|description:|Announce\(this,)\s*[$@]*""");
        var found = literal.Matches(source).Select(m => m.Value).ToList();
        Assert.True(found.Count == 0, "English typed into MessageWindow.xaml.cs: " + string.Join(", ", found));
        Assert.True(Regex.Count(source, @"title:\s*Strings\.") >= 26, "The scan is not seeing the command registrations.");
    }
}

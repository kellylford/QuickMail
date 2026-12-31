using System;
using System.Globalization;
using System.Net;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The lines above the original in a reply or forward follow the app's language (#1313), English reads as it always
/// did, and spell check finds them in every offered language.
/// </summary>
public class QuotedOriginalTextTests
{
    private static MailMessageDetail Detail(string html = "") => new()
    {
        From = "Zoë <zoe@example.com>", To = "me@example.com", Subject = "Lunch", PlainTextBody = "Noon?", HtmlBody = html,
        Date = new DateTimeOffset(2026, 7, 16, 9, 15, 0, TimeSpan.Zero),
    };

    private static T In<T>(string ui, Func<T> body)
    {
        var (oldUi, oldFormat) = (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture);
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(ui);
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        try { return body(); }
        finally { (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture) = (oldUi, oldFormat); }
    }

    [Fact]
    public void EnglishIsWordForWordWhatItWas()
    {
        var detail = Detail("<p>Noon?</p>");
        var date = detail.Date.ToLocalTime().ToString("f", CultureInfo.GetCultureInfo("en-US"));

        In("en-US", () =>
        {
            var reply = ComposeViewModel.CreateReply(detail, Guid.Empty);
            Assert.Equal($"\n\nOn {date}, Zoë <zoe@example.com> wrote:\n> Noon?", reply.Body);
            Assert.Contains($"<p>On {date}, Zo&#235; &lt;zoe@example.com&gt; wrote:</p>", reply.HtmlBody, StringComparison.Ordinal);

            var forward = ComposeViewModel.CreateForward(detail, Guid.Empty);
            Assert.Equal($"\n\n---------- Forwarded message ----------\nFrom: Zoë <zoe@example.com>\nDate: {date}\n" +
                         "Subject: Lunch\nTo: me@example.com\n\nNoon?", forward.Body);
            Assert.Contains("<p>---------- Forwarded message ----------<br />", forward.HtmlBody, StringComparison.Ordinal);
            Assert.Contains("From: Zo&#235; &lt;zoe@example.com&gt;<br />", forward.HtmlBody, StringComparison.Ordinal);
            Assert.Contains("To: me@example.com</p>", forward.HtmlBody, StringComparison.Ordinal);
            return 0;
        });
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("nl-NL")]
    public void SpellCheckStopsAtTheOriginalInEveryLanguage(string ui)
    {
        var (reply, forward) = In(ui, () => (ComposeViewModel.CreateReply(Detail(), Guid.Empty).Body,
                                             ComposeViewModel.CreateForward(Detail(), Guid.Empty).Body));

        // Opened again, as a draft, in English.
        Assert.Equal("Mine".Length + 2, In("en-US", () => SpellScan.QuoteBoundaryIndex("Mine" + reply)));
        Assert.Equal("Mine".Length + 2, In("en-US", () => SpellScan.QuoteBoundaryIndex("Mine" + forward)));
    }

    // The pseudo-language has a value for every string, so text that isn't marked was typed into the code.
    [Fact]
    public void EveryLineComesFromTheTranslatedStrings()
    {
        var detail = Detail("<p>Noon?</p>");
        var (reply, forward) = In(UiLanguage.PseudoLocale, () => (ComposeViewModel.CreateReply(detail, Guid.Empty),
                                                                 ComposeViewModel.CreateForward(detail, Guid.Empty)));
        var pseudo = CultureInfo.GetCultureInfo(UiLanguage.PseudoLocale);
        string Marked(string key) => QuickMail.Resources.Strings.ResourceManager.GetString(key, pseudo)!;
        var date = detail.Date.ToLocalTime().ToString("f", CultureInfo.GetCultureInfo("en-US"));
        string Filled(string key, params object[] values) =>
            QuickMail.Resources.StringsHelper.Format(Marked(key), values);

        AssertBoth(reply, Filled("QuotedOriginal_Attribution", date, detail.From));
        AssertBoth(forward, $"---------- {Marked("QuotedOriginal_ForwardedMessage")} ----------");
        AssertBoth(forward, Filled("QuotedOriginal_From", detail.From));
        AssertBoth(forward, Filled("QuotedOriginal_Date", date));
        AssertBoth(forward, Filled("QuotedOriginal_Subject", detail.Subject));
        AssertBoth(forward, Filled("QuotedOriginal_To", detail.To));

        static void AssertBoth(ComposeModel model, string line)
        {
            Assert.Contains(UiLanguage.PseudoOpen, line);
            Assert.Contains(line, model.Body, StringComparison.Ordinal);
            Assert.Contains(WebUtility.HtmlEncode(line), model.HtmlBody, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("nl-BE", "en,nl", "nl-BE")]
    [InlineData("nl-NL", "en", "en")]      // built in, but not offered
    [InlineData("de-DE", "en,nl", "en")]
    [InlineData("en-GB", "en,nl", "en-GB")]
    public void OnlyAnOfferedLanguageIsSent(string content, string offered, string expected) =>
        Assert.Equal(expected, QuotedOriginalText.LanguageFor(CultureInfo.GetCultureInfo(content), offered.Split(',')).Name);

    [Fact]
    public void SpellCheckFindsTheOriginalWhenThereIsNoSender()
    {
        var detail = Detail();
        detail.From = "";
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("nl-NL");   // a date with no comma in it
        try
        {
            var body = ComposeViewModel.CreateReply(detail, Guid.Empty).Body;
            Assert.Equal(2, SpellScan.QuoteBoundaryIndex(body));
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    // Not a real language: the sender comes first, and the text has characters a pattern would read as its own.
    private static readonly (string Attribution, string Forwarded) TwoLanguages = QuotedOriginalText.PatternsFor(
        [("On {0}, {1} wrote:", "Forwarded message"), ("{1} (+) {0} ->", "Sent [on]")]);

    [Theory]
    [InlineData("Hi\n\nSam (+) May 4 ->\n> one", 4)]
    [InlineData("Hi\n\nOn May 4, Sam wrote:\r\n> one", 4)]
    [InlineData("Hi\n\n---------- Sent [on] ----------\nx", 4)]
    [InlineData("Sam (+) May 4 ->\nno quote follows", -1)]
    [InlineData("On May 4, Sam wrote:\nno quote follows", -1)]
    public void TheMarkerIsFoundWhateverTheWordOrder(string text, int at)
    {
        var match = QuotedOriginalText.PlainMarkerFor(TwoLanguages).Match(text);
        Assert.Equal(at, match.Success ? match.Index : -1);
    }

    [Fact]
    public void ANonBreakingSpaceInATranslationMatchesAnOrdinaryOne()
    {
        var pattern = QuotedOriginalText.HtmlMarkerFor(QuotedOriginalText.PatternsFor([("{0}, {1}\u00A0(x)\u00A0:", "Sent\u00A0on")]));
        Assert.Matches(pattern, "May 4, Sam (x) :");
        Assert.Matches(pattern, "---------- Sent on ----------");
    }

    [Theory]
    [InlineData("Sam (+) May 4 ->", true)]
    [InlineData("On May 4, Sam wrote: ", true)]
    [InlineData("On May 4, Sam wrote:\r\n> one", true)]
    [InlineData("I saw what Sam (+) May 4 -> and it was good", false)]
    [InlineData("I saw what Sam (+) the forum ->", false)]
    [InlineData("On May 4, Sam wrote: it was good", false)]
    [InlineData("---------- Sent [on] ----------", true)]
    [InlineData("I said Sam wrote: one", false)]
    public void AParagraphStartsTheOriginalInEitherLanguage(string text, bool starts) =>
        Assert.Equal(starts, QuotedOriginalText.HtmlMarkerFor(TwoLanguages).IsMatch(text));
}

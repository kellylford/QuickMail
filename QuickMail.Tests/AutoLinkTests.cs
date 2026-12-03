using System;
using System.Text.RegularExpressions;
using QuickMail.Helpers;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Links found in a plain-text body. They used to be found in text that was already HTML-escaped,
/// so "&lt;" and "&gt;" around a link — the usual way plain-text mail writes one — had become
/// "&amp;lt;" and "&amp;gt;", made of characters a link may contain. The link ran on through
/// "&amp;gt", which the page read back as "&gt;", and the browser was sent ".../Ew%3E".
/// </summary>
public class AutoLinkTests
{
    private const string Zoom = "https://docs.zoom.us/public/doc/W2rK7LoZRLSRY_9XS3_3Ew";

    private static readonly Regex Anchor = new(
        "<a href=\"(?<href>[^\"]*)\"[^>]*>(?<text>.*?)</a>", RegexOptions.Singleline);

    /// <summary>The one link in <paramref name="html"/>: its href and its text, as the page reads them.</summary>
    private static (string Href, string Text) OnlyLink(string html)
    {
        var matches = Anchor.Matches(html);
        Assert.Single(matches);
        return (System.Net.WebUtility.HtmlDecode(matches[0].Groups["href"].Value),
                System.Net.WebUtility.HtmlDecode(matches[0].Groups["text"].Value));
    }

    [Fact]
    public void LinkInAngleBrackets_StopsAtTheBracket()
    {
        var html = MessageBodyHtmlBuilder.LinkifyPlainText($"Join here: <{Zoom}>\nThanks");

        var (href, text) = OnlyLink(html);
        Assert.Equal(Zoom, href);
        Assert.Equal(Zoom, text);
        Assert.DoesNotContain("%3E", html);
        // The brackets are still shown, as text around the link.
        Assert.Contains("&lt;<a href=", html);
        Assert.Contains("</a>&gt;", html);
    }

    [Fact]
    public void LinkInDoubleQuotes_StopsAtTheQuote()
    {
        var (href, text) = OnlyLink(MessageBodyHtmlBuilder.LinkifyPlainText($"See \"{Zoom}\" for details"));
        Assert.Equal(Zoom, href);
        Assert.Equal(Zoom, text);
    }

    [Fact]
    public void LinkInSingleQuotes_StopsAtTheQuote()
    {
        var (href, text) = OnlyLink(MessageBodyHtmlBuilder.LinkifyPlainText($"See '{Zoom}' for details"));
        Assert.Equal(Zoom, href);
        Assert.Equal(Zoom, text);
    }

    [Fact]
    public void AmpersandInQuery_IsKept_AndEscapedInTheMarkup()
    {
        const string url = "https://example.com/search?a=1&b=2";
        var html = MessageBodyHtmlBuilder.LinkifyPlainText($"Go to {url} now");

        var (href, text) = OnlyLink(html);
        Assert.Equal(url, href);
        Assert.Equal(url, text);
        Assert.Contains("href=\"https://example.com/search?a=1&amp;b=2\"", html);
    }

    [Theory]
    [InlineData(".")]
    [InlineData(",")]
    [InlineData("!")]
    [InlineData("?")]
    [InlineData(";")]
    [InlineData(":")]
    public void TrailingPunctuation_IsLeftOutOfTheLink(string punct)
    {
        var html = MessageBodyHtmlBuilder.LinkifyPlainText($"Read {Zoom}{punct} Then reply");

        Assert.Equal(Zoom, OnlyLink(html).Href);
        Assert.Contains("</a>" + System.Net.WebUtility.HtmlEncode(punct) + " Then reply", html);
    }

    [Fact]
    public void LinkInParentheses_LeavesTheClosingParenthesisOut()
    {
        var html = MessageBodyHtmlBuilder.LinkifyPlainText($"(see {Zoom})");
        Assert.Equal(Zoom, OnlyLink(html).Href);
        Assert.Contains("</a>)", html);
    }

    [Fact]
    public void ParenthesesThatBelongToTheLink_AreKept()
    {
        const string url = "https://en.wikipedia.org/wiki/Mercury_(planet)";
        var html = MessageBodyHtmlBuilder.LinkifyPlainText($"Read {url}.");
        Assert.Equal(url, OnlyLink(html).Href);
        Assert.Contains("</a>.", html);
    }

    [Theory]
    [InlineData("https://en.wikipedia.org/wiki/Schrodinger's_cat")]
    [InlineData("https://example.com/search?q=o'brien&page=2")]
    public void ApostropheInsideTheLink_IsKept(string url)
    {
        var (href, text) = OnlyLink(MessageBodyHtmlBuilder.LinkifyPlainText($"See {url} for more"));
        Assert.Equal(url, href);
        Assert.Equal(url, text);
    }

    [Theory]
    [InlineData("See '", "', then reply")]
    [InlineData("(see '", "')")]
    [InlineData("See \"", "\".")]
    public void QuotedLinkFollowedByPunctuation_StopsAtTheQuote(string before, string after)
    {
        var html = MessageBodyHtmlBuilder.LinkifyPlainText(before + Zoom + after);
        Assert.Equal(Zoom, OnlyLink(html).Href);
        Assert.EndsWith("</a>" + System.Net.WebUtility.HtmlEncode(after), html);
    }

    [Theory]
    [InlineData("https://example.com/a_(b)", ")")]
    [InlineData("https://example.com/a[1]", "].")]
    [InlineData("https://example.com/{id}", "},")]
    public void OnlyTheBracketTheLinkDidNotOpen_IsLeftOut(string url, string after)
    {
        var html = MessageBodyHtmlBuilder.LinkifyPlainText(url + after);
        Assert.Equal(url, OnlyLink(html).Href);
        Assert.EndsWith("</a>" + after, html);
    }

    [Fact]
    public void ALongRunOfClosingBrackets_IsLeftOutOfTheLink()
    {
        // Trimming used to rescan the whole address for every bracket. No time limit here, which would
        // fail at random on a busy machine; this pins the result.
        var run = new string(')', MessageBodyHtmlBuilder.MaxReaderTextChars - 100);
        var html = MessageBodyHtmlBuilder.LinkifyPlainText("https://example.com/a" + run);
        Assert.Equal("https://example.com/a", OnlyLink(html).Href);
        Assert.EndsWith("</a>" + run, html);
    }

    [Theory]
    [InlineData("['https://a.com/x','https://b.com/y']")]
    [InlineData("'https://a.com/x'--'https://b.com/y'")]
    public void AddressesInSingleQuotes_WithNoSpaceBetween_AreSeparateLinks(string body)
    {
        var html = MessageBodyHtmlBuilder.LinkifyPlainText(body);

        Assert.Equal(2, Anchor.Matches(html).Count);
        Assert.Contains("href=\"https://a.com/x\"", html);
        Assert.Contains("href=\"https://b.com/y\"", html);
    }

    [Theory]
    [InlineData("\u201C", "\u201D")]
    [InlineData("\u2018", "\u2019.")]
    [InlineData("\u201E", "\u201C,")]
    [InlineData("\u00AB", "\u00BB")]
    public void LinkInCurlyOrAngledQuotes_StopsAtTheQuote(string open, string close)
    {
        Assert.Equal(Zoom, OnlyLink(MessageBodyHtmlBuilder.LinkifyPlainText($"See {open}{Zoom}{close} now")).Href);
    }

    [Theory]
    [InlineData("use https:) ok")]
    [InlineData("use https:// ok")]
    [InlineData("write to mailto:.")]
    public void ASchemeWithNoAddress_IsNotLinked(string body) =>
        Assert.Equal(System.Net.WebUtility.HtmlEncode(body), MessageBodyHtmlBuilder.LinkifyPlainText(body));

    [Theory]
    [InlineData("https://example.com/caf\u00E9", " then")]
    [InlineData("https://example.com/\U0001F600", ", then")]
    [InlineData("https://example.com/a", "\u00A0then")]
    public void CharactersThatEscapingRewrites_DoNotDisturbTheLink(string url, string after)
    {
        var html = MessageBodyHtmlBuilder.LinkifyPlainText(url + after);
        Assert.Equal(url, OnlyLink(html).Href);
        Assert.EndsWith("</a>" + System.Net.WebUtility.HtmlEncode(after), html);
    }

    [Fact]
    public void MailtoLink_IsLinked()
    {
        var (href, _) = OnlyLink(MessageBodyHtmlBuilder.LinkifyPlainText("Write to <mailto:jane@example.com>."));
        Assert.Equal("mailto:jane@example.com", href);
    }

    [Fact]
    public void TextAroundLinks_IsEscaped()
    {
        var html = MessageBodyHtmlBuilder.LinkifyPlainText($"<b>bold</b> & {Zoom} <script>x</script>");

        Assert.StartsWith("&lt;b&gt;bold&lt;/b&gt; &amp; <a href=", html);
        Assert.EndsWith("</a> &lt;script&gt;x&lt;/script&gt;", html);
    }

    [Fact]
    public void TextWithNoLinks_IsOnlyEscaped()
    {
        const string text = "Fish & chips <today>, \"quoted\" and 'single'.";
        Assert.Equal(System.Net.WebUtility.HtmlEncode(text), MessageBodyHtmlBuilder.LinkifyPlainText(text));
    }

    [Fact]
    public void LinkCannotBreakOutOfItsAttribute()
    {
        // Nothing the sender writes in a link can end the href early or open a tag of its own.
        var quoted = MessageBodyHtmlBuilder.LinkifyPlainText("https://example.com/a\"onmouseover=x");
        Assert.Equal("https://example.com/a", OnlyLink(quoted).Href);
        Assert.EndsWith("</a>&quot;onmouseover=x", quoted);

        // An entity written as text stays text: it is part of the address, escaped, never decoded.
        var entity = MessageBodyHtmlBuilder.LinkifyPlainText("https://example.com/a&quot;onmouseover=x");
        Assert.Equal("https://example.com/a&quot;onmouseover=x", OnlyLink(entity).Href);
        Assert.Matches("^<a href=\"[^\"<>]*\" rel=\"nofollow noreferrer\">", entity);
    }

    [Fact]
    public void PlainTextDocument_LinksTheAngleBracketedAddressCorrectly()
    {
        var doc = MessageBodyHtmlBuilder.BuildPlainTextHtmlDocument("Zoom", $"Join: <{Zoom}>", note: null);
        Assert.Contains($"href=\"{Zoom}\"", doc);
        Assert.DoesNotContain("&gt\"", doc);
        Assert.DoesNotContain("%3E", doc);
    }

    [Fact]
    public void SavedWebPage_LinksTheAngleBracketedAddressCorrectly()
    {
        var detail = new QuickMail.Models.MailMessageDetail
        {
            MessageId = "1",
            AccountId = Guid.NewGuid(),
            FolderName = "INBOX",
            Subject = "Zoom",
            From = "Jane <jane@example.com>",
            To = "Kelly <kelly@example.com>",
            Date = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero),
            PlainTextBody = $"Join: <{Zoom}>",
            HtmlBody = "",
        };
        var context = new MessageSaveContext(
            "Kelly (kelly@example.com)", "Inbox", null, new DateTimeOffset(2026, 12, 2, 9, 0, 0, TimeSpan.Zero));

        var html = MessageExport.BuildHtmlDocument(detail, context);

        Assert.Contains($"&lt;<a href=\"{Zoom}\"", html);
        Assert.DoesNotContain("&gt\"", html);
        // Escaped once, not twice: the brackets read as brackets, not as "&lt;".
        Assert.DoesNotContain("&amp;lt;", html);
    }
}

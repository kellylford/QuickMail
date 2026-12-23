using System;
using System.Diagnostics;
using System.Linq;
using QuickMail.Helpers;
using Xunit;

namespace QuickMail.Tests;

/// <summary>A message's lines keep their sender's spacing when shown and copied (#1458, #1464).</summary>
public class MessageLinesTests
{
    private const string Line = "<div role=\"paragraph\"";

    private static string Page(string html)
    {
        Assert.True(MessageBodyHtmlBuilder.TryBuildSanitizedHtmlDocument("s", html, out var page));
        int body = page.IndexOf("<body", StringComparison.Ordinal);
        return page[(page.IndexOf('>', body) + 1)..page.LastIndexOf("</body>", StringComparison.Ordinal)];
    }

    [Fact]
    public void WhatQuickMailSends_IsShownAsLines() =>
        Assert.Equal(
            $"{Line}>First.</div>\n{Line}><br /></div>\n{Line}>Second <strong>bold</strong>.</div>",
            Page("<p style=\"margin: 0;\">First.</p>\n<p style=\"margin: 0;\"><br /></p>\n<p style=\"margin: 0;\">Second <strong>bold</strong>.</p>"));

    [Fact]
    public void ParagraphsWithSpace_StayParagraphs()
    {
        const string html = "<p>One</p><p>Two</p><p></p>";
        Assert.Equal(html, Page(html));
    }

    [Theory]
    [InlineData("<br>")]
    [InlineData("&nbsp;")]
    [InlineData("<span><br/></span>")]
    [InlineData("<o:p>&nbsp;</o:p>")]
    public void AnEmptyLineBetweenSpacedParagraphs_IsALine(string content)
    {
        var page = Page($"<p>One</p><p>{content}</p><p>Two</p>");
        Assert.StartsWith($"<p>One</p>{Line}>", page);
        Assert.EndsWith("</div><p>Two</p>", page);
    }

    [Theory]
    [InlineData("margin:0", true)]
    [InlineData("margin: 0in 0in 0.0pt", true)]
    [InlineData("margin-top:0;margin-bottom:0px !important", true)]
    [InlineData("margin:1em;margin:0", true)]
    [InlineData("margin:0;margin-bottom:10px", false)]
    [InlineData("margin:0 0 1em", false)]
    [InlineData("margin:10px 0 0", false)]
    [InlineData("margin:0;padding-bottom:16px", false)]
    [InlineData("margin:0in;mso-margin-bottom-alt:auto", false)]
    [InlineData("margin-bottom:0", false)]
    [InlineData("margin:0.5em", false)]
    [InlineData("margin:var(--x)", false)]
    [InlineData("color:red", false)]
    [InlineData("", false)]
    public void OnlyAStyleWithNoSpaceAboveOrBelow_Counts(string style, bool expected) =>
        Assert.Equal(expected, MessageLines.HasNoSpace(style));

    [Theory]
    [InlineData("margin:0in;margin-bottom:.0001pt;", "", true)]
    [InlineData("margin:0in;font-size:11.0pt", "", true)]
    [InlineData("margin:0in;margin-bottom:8.0pt", "", false)]
    [InlineData("margin:0in", " style='margin-bottom:12.0pt'", false)]
    [InlineData("margin-bottom:8.0pt", " style='margin:0in'", true)]
    public void OutlookLines_FollowTheMessagesOwnRule(string rule, string inline, bool line)
    {
        var page = Page($"<style>p.MsoNormal, li.MsoNormal, div.MsoNormal\n\t{{{rule}}}</style><p class=MsoNormal{inline}>Hi</p>");
        Assert.Equal(line, page.Contains(Line, StringComparison.Ordinal));
    }

    [Fact]
    public void AnOutlookClassWithNoRule_StaysAParagraph() =>
        Assert.DoesNotContain(Line, Page("<p class=MsoNormal>Hi</p>"));

    [Theory]
    [InlineData("<div><p style=\"margin:0\">a</div><div>b</div>")]                 // no end tag
    [InlineData("<p style=\"margin:0\">a<p>b</p>")]                               // closed by the next one
    [InlineData("<p style=\"margin:0\">a<table><tr><td>b</td></tr></table></p>")] // closed by a table
    [InlineData("<pre style=\"margin:0\">a</pre>")]
    public void AParagraphThatCannotBeSafelyRewritten_IsLeftAlone(string html) =>
        Assert.Equal(html, MessageLines.Keep(html));

    [Fact]
    public void AParagraphsOtherAttributesAreKept_AndHiddenOnesStayHidden()
    {
        Assert.Equal($"{Line} dir=\"rtl\" align=\"right\">a</div>", Page("<p dir=\"rtl\" style=\"margin:0\" align=\"right\">a</p>"));
        Assert.Equal("b", Page("<p style=\"margin:0;display:none\">secret</p>b"));
        // The sender's own role comes second, so a browser ignores it.
        Assert.StartsWith($"{Line} role=\"button\"", Page("<p style=\"margin:0\" role=\"button\">a</p>"));
    }

    [Theory]
    [InlineData("<p style=\"margin:0\" onclick=\"x()\">a<script>alert(1)</script></p>")]
    [InlineData("<p/style=\"margin:0\"onclick=\"x()\">a</p>")]
    [InlineData("<scr<p style=\"margin:0\">ipt>alert(1)</p></script>")]
    public void ThePassesStillRunOnWhatItWrites(string html)
    {
        var page = Page(html);
        Assert.DoesNotContain("onclick", page, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<script", page, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("<p style=\"margin:0\">a", 20_000)]
    [InlineData("<p \"", 100_000)]
    [InlineData("<p style='", 50_000)]
    [InlineData("p.MsoNormal ", 50_000)]
    [InlineData("<p class=MsoNormal><b><i>", 20_000)]
    public void AwkwardHtml_DoesNotHoldUpTheMessage(string piece, int times)
    {
        var html = string.Concat(Enumerable.Repeat(piece, times));
        var clock = Stopwatch.StartNew();
        MessageLines.Keep(html);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), clock.Elapsed.ToString());
    }
}

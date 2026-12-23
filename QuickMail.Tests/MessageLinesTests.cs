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

    [Theory]
    [InlineData("P {margin-top:0;margin-bottom:0;}", "<p>")]
    [InlineData("p.p1 {margin: 0.0px 0.0px 0.0px 0.0px; font: 12.0px Helvetica}", "<p class=\"p1\">")]
    [InlineData("<!-- /* Style Definitions */ p.MsoNormal, p.x_MsoNoSpacing {margin:0in} -->", "<p class=\"x_MsoNoSpacing\">")]
    [InlineData(".tight{margin:0}", "<p class='big tight'>")]
    public void OtherSendersRules_AreFollowedToo(string css, string start) =>
        Assert.Equal(2, Page($"<style type=\"text/css\">{css}</style>{start}One</p>{start}Two</p>").Split(Line).Length - 1);

    [Theory]
    [InlineData("@media print {p{margin:0}}")]
    [InlineData("div p{margin:0}")]
    [InlineData("p:first-child{margin:0}")]
    [InlineData("/* p{margin:0} */")]
    [InlineData("p{margin:0} p{margin-bottom:1em}")]
    [InlineData("p{margin:0} .body p{margin:0 0 1em}")]
    [InlineData("p{margin:0} #x{padding-bottom:9px}")]
    [InlineData("p{margin:0} @media screen{p{margin:0 0 1em}}")]
    [InlineData("p{margin:0} p:nth-child(n + 2){margin-top:1em}")]
    [InlineData("p{margin:0} p[title='a b']{margin-block-end:1em}")]
    public void RulesThatDoNotSettleIt_AreNotUsed(string css) =>
        Assert.DoesNotContain(Line, Page($"<style>{css}</style><p>One</p><p>Two</p>"));

    [Theory]
    [InlineData("<!--[if mso]><style>p{margin:0}</style><![endif]--><p>One</p><p>Two</p>", false)]
    [InlineData("<!--[if !mso]><!--><style>p{margin:0}</style><!--<![endif]--><p>One</p><p>Two</p>", true)]
    [InlineData("<style media=print>p{margin:0}</style><p>One</p><p>Two</p>", false)]
    [InlineData("<style media=\"screen and (max-width:600px)\">p{margin:0}</style><p>One</p><p>Two</p>", false)]
    [InlineData("<style>p{margin:0}</style><p style=margin-bottom:1em>One</p><p style=margin-bottom:1em>Two</p>", false)]
    [InlineData("<style>p{margin:0} @page Section1{margin:1in} @media screen{td{padding:1em}}</style><p>One</p><p>Two</p>", true)]
    [InlineData("<style media=\"screen\">p{margin:0}</style><p>One</p><p>Two</p>", true)]
    [InlineData("<style>p{margin:1em 0 !important}</style><p style=\"margin:0\">One</p><p style=\"margin:0\">Two</p>", false)]
    [InlineData("<style>p{margin:0} td.x{padding:9px}</style><p>One</p><p>Two</p>", true)]
    [InlineData("<style>.a{margin:0}.b{margin:1em}</style><p class=\"a b\">One</p><p class=\"a b\">Two</p>", false)]
    public void OnlyRulesThatApply_Count(string html, bool lines) =>
        Assert.Equal(lines, Page(html).Contains(Line, StringComparison.Ordinal));

    /// <summary>Each once took over fifteen seconds, and gigabytes, for a message of a few hundred KB.</summary>
    [Fact]
    public void AMessageBuiltToMakeStyleRulesSlow_OpensAtOnce()
    {
        string rule = new('x', 200_000);
        string[] messages =
        [
            "<style>" + string.Concat(Enumerable.Repeat("p,", 900)) + "p{a:" + rule + "}</style><p>a</p>",
            "<style>.a{a:" + rule + "}</style><p class='" + string.Concat(Enumerable.Repeat("a ", 900)) + "'>a</p>",
            "<style>" + string.Concat(Enumerable.Repeat("p{a:b}", 120_000)) + "</style><p>a</p>",
            "<style>" + string.Concat(Enumerable.Repeat("p{a:b}", 40_000)) + "</style><p>a</p>",
            string.Concat(Enumerable.Repeat(string.Concat(Enumerable.Repeat("<!--", 500)) + "<style></style>", 450)),
        ];
        foreach (var html in messages)
        {
            var clock = Stopwatch.StartNew();
            long before = GC.GetAllocatedBytesForCurrentThread();
            MessageLines.Mark(html);
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3), clock.Elapsed.ToString());
            Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 200_000_000);
        }
    }

    [Fact]
    public void AMarkerInATitle_IsNotLeftThere() =>
        Assert.DoesNotContain("qm-line", Page("<a href=\"https://example.com/\" title=\"<p style='margin:0'>tip</p>\">x</a>"));

    [Theory]
    [InlineData("<div style=\"display:none\"><p style=\"margin:0\">Pre</p><p style=\"margin:0\">SECRET</p>tail</div><p>Visible</p>", "<p>Visible</p>")]
    [InlineData("<div style=\"display:none\"><p>&nbsp;</p>SECRET</div>Visible", "Visible")]
    [InlineData("<p style=\"display:none\">hid<p style=\"margin:0\">l1</p><p style=\"margin:0\">l2</p>end", "<div role=\"paragraph\">l2</div>end")]
    public void HiddenText_StaysHidden_AndNothingElseGoes(string html, string expected) => Assert.Equal(expected, Page(html));

    [Fact]
    public void SpaceTheMessageHas_IsKept()
    {
        // Above an ordinary paragraph that follows, and in a newsletter's table cells.
        Assert.Equal("<p>Hi,</p><p>Text</p>", Page("<p style=\"margin:0\">Hi,</p><p>Text</p>"));
        Assert.Equal("<div><p>Hi,</p></div><div><p>Text</p></div>", Page("<div><p style=\"margin:0\">Hi,</p></div><div><p>Text</p></div>"));
        Assert.Equal("<table><tr><td>\n<p>One</p> </td></tr></table>",
            Page("<table><tr><td>\n<p style=\"margin:0\">One</p> </td></tr></table>"));
    }

    [Fact]
    public void ASavedMessage_HasTheSameLines()
    {
        Assert.True(MessageBodyHtmlBuilder.TryBuildSanitizedBodyFragment("<p style=\"margin:0\">a</p>", out var saved));
        Assert.Equal($"{Line}>a</div>", saved);
    }

    [Fact]
    public void AnOutlookClassWithNoRule_StaysAParagraph() =>
        Assert.DoesNotContain(Line, Page("<p class=MsoNormal>Hi</p>"));

    [Theory]
    [InlineData("<div><p style=\"margin:0\">a</div><div>b</div>")]                 // no end tag
    [InlineData("<p style=\"margin:0\">a<p>b</p>")]                               // closed by the next one
    [InlineData("<p style=\"margin:0\">a<table><tr><td>b</td></tr></table></p>")] // closed by a table
    [InlineData("<pre style=\"margin:0\">a</pre>")]
    [InlineData("<p qm-line>a</p><p>b</p>")]                                    // the marker itself, sent
    public void AParagraphThatCannotBeSafelyRewritten_IsLeftAlone(string html) =>
        Assert.Equal(html.Replace(" style=\"margin:0\"", "", StringComparison.Ordinal).Replace(" qm-line", "", StringComparison.Ordinal), Page(html));

    [Fact]
    public void AParagraphsOtherAttributesAreKept_AndHiddenOnesStayHidden()
    {
        Assert.Equal($"{Line} dir=\"rtl\" align=\"right\">a</div>", Page("<p dir=\"rtl\" style=\"margin:0\" align=\"right\">a</p>"));
        Assert.Equal("b", Page("<p style=\"margin:0;display:none\">secret</p>b"));
        // One the sender made a heading stays a heading.
        const string heading = "<p role=\"heading\" aria-level=\"2\">a</p>";
        Assert.Equal(heading, Page(heading.Replace(">a", " style=\"margin:0\">a", StringComparison.Ordinal)));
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
    [InlineData("<p qm-line>a</p>          ", 40_000)]
    [InlineData("<td>          <p qm-line>a</p>", 40_000)]
    [InlineData("<style>p{@media{", 40_000)]
    public void AwkwardHtml_DoesNotHoldUpTheMessage(string piece, int times)
    {
        var html = string.Concat(Enumerable.Repeat(piece, times));
        var clock = Stopwatch.StartNew();
        MessageLines.Write(MessageLines.Mark(html));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), clock.Elapsed.ToString());
    }
}

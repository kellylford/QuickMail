using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using QuickMail.Helpers;

using TheIdeaPlace.Editor;

namespace QuickMail.Tests;

/// <summary>
/// Where the editor's converters (<see cref="EditorHtml"/>, <see cref="EditorMarkdown"/>,
/// <see cref="EditorPlainText"/>) differ on purpose from the path they are otherwise held equal
/// to in <see cref="EditorConverterEquivalenceTests"/> (#1124): what hostile mail could do with
/// the old rules. Each test says what the old path (RichTextDocumentConverter and
/// FlowDocumentBody) gives for the same input, and where the old path comes back from that
/// input the test runs it and asserts what it gives, so the difference is on record and not
/// only described. It is not run where it never returns or ends the process (a list level
/// below zero, deep nesting, the large inputs).
/// </summary>
public class EditorConverterDepartureTests
{
    // ───────────────────────────── the old path ────────────────────────────────

    private static List<RichParagraph> OldRead(string html) => FlowDocumentBody.Flatten(RichTextDocumentConverter.FromHtml(html));

    private static string OldHtml(List<RichParagraph> body) => RichTextDocumentConverter.ToHtml(FlowDocumentBody.ToDocument(body));

    private static string OldMarkdown(List<RichParagraph> body) => RichTextDocumentConverter.ToMarkdown(FlowDocumentBody.ToDocument(body));

    /// <summary>What the editor reads from HTML holding a link inside a link, having shown that the old path throws on it.</summary>
    private static List<RichParagraph> ReadWhereTheOldPathThrows(string html)
    {
        Assert.Throws<InvalidOperationException>(() => RichTextDocumentConverter.FromHtml(html));
        return EditorHtml.Read(html);
    }

    // ───────────────────────────── a link inside a link ────────────────────────

    // The old path throws InvalidOperationException on every one of these (WPF refuses a
    // Hyperlink inside a Hyperlink), so a message holding one could not be loaded at all.

    [StaFact]
    public void ALinkInsideALink_EndsTheOuterLinkWhereTheInnerStarts()
    {
        var read = ReadWhereTheOldPathThrows("<p><a href=\"https://example.com/one\">outer <a href=\"https://example.com/two\">inner</a> rest</a> end</p>");

        Assert.Equal("\"outer \" -> https://example.com/one | \"inner\" -> https://example.com/two | \" rest end\"", Runs(read));
        Assert.Equal("<p><a href=\"https://example.com/one\">outer </a><a href=\"https://example.com/two\">inner</a> rest end</p>", EditorHtml.Write(read));
    }

    [StaFact]
    public void ALinkInsideFormattingInsideALink_KeepsTheFormatting()
    {
        var read = ReadWhereTheOldPathThrows("<p><a href=\"https://example.com/one\">outer <b><a href=\"https://example.com/two\">inner</a> bold</b> rest</a></p>");

        Assert.Equal("\"outer \" -> https://example.com/one | \"inner\" bold -> https://example.com/two | \" bold\" bold | \" rest\"", Runs(read));
    }

    [StaFact]
    public void AnUnclosedLinkFollowedByAnother_IsTwoLinks()
    {
        var read = ReadWhereTheOldPathThrows("<p><a href=\"https://example.com/one\">unclosed <a href=\"https://example.com/two\">second</a></p><p>next</p>");

        Assert.Equal("\"unclosed \" -> https://example.com/one | \"second\" -> https://example.com/two\n\"next\"", Runs(read));
    }

    [StaFact]
    public void LinksNestedThreeDeep_AreThreeLinksInARow()
    {
        var read = ReadWhereTheOldPathThrows("<p><a href=\"https://example.com/1\">a<a href=\"https://example.com/2\">b<a href=\"https://example.com/3\">c</a>d</a>e</a>f</p>");

        Assert.Equal("\"a\" -> https://example.com/1 | \"b\" -> https://example.com/2 | \"c\" -> https://example.com/3 | \"def\"", Runs(read));
    }

    /// <summary>A link cut short before it held anything shows nothing; it is not given its address as text.</summary>
    [StaFact]
    public void AnOuterLinkWithNothingBeforeTheInnerOne_LeavesNothing()
    {
        var read = ReadWhereTheOldPathThrows("<a href=\"https://example.com/one\"><a href=\"https://example.com/two\">only inner</a></a>");

        Assert.Equal("\"only inner\" -> https://example.com/two", Runs(read));
    }

    // ───────────────────────────── which addresses are kept ────────────────────

    // The old path refuses javascript:, vbscript:, data: and file: by name, after trimming
    // leading white space only. It keeps every other scheme, keeps a script address with a tab
    // or a control character in or before its scheme, and checks nothing when it writes.

    [Theory]
    [InlineData("https://example.com/a?b=1", "https://example.com/a?b=1")]
    [InlineData("http://example.com/", "http://example.com/")]
    [InlineData("HTTPS://Example.com/", "HTTPS://Example.com/")]
    [InlineData("mailto:ava@example.com", "mailto:ava@example.com")]
    [InlineData("MailTo:ava@example.com", "MailTo:ava@example.com")]
    [InlineData("/relative/path", "/relative/path")]
    [InlineData("page.html", "page.html")]
    [InlineData("#fragment", "#fragment")]
    [InlineData("?query=1", "?query=1")]
    [InlineData("//example.com/protocol-relative", "//example.com/protocol-relative")]
    [InlineData("path/with:colon", "path/with:colon")]
    [InlineData(" https://example.com/a b\tc ", "https://example.com/a%20bc")]
    [InlineData("https://contoso.example/Shared Documents/a.docx", "https://contoso.example/Shared%20Documents/a.docx")]
    [InlineData("mailto:ava@example.com?subject=Hi there", "mailto:ava@example.com?subject=Hi%20there")]
    [InlineData("https://bank.example.com\u00A0@evil.example/", "https://bank.example.com\u00A0@evil.example/")]
    [InlineData("page.html?a=1&b=2", "page.html?a=1&b=2")]
    [InlineData("javascript&#58;alert(1)", null)]
    [InlineData("javascript&colon;alert(1)", null)]
    [InlineData("a&b/page.html", null)]
    [InlineData("\\\\attacker\\share\\doc", null)]
    [InlineData("folder\\file.html", null)]
    [InlineData("sms:+15551234", "sms:+15551234")]
    [InlineData("TEL:+15551234", "TEL:+15551234")]
    [InlineData("ht\ntps://example.com/", "https://example.com/")]
    [InlineData("javascript:alert(1)", null)]
    [InlineData(" JavaScript:alert(1)", null)]
    [InlineData("java\tscript:alert(1)", null)]
    [InlineData("java\nscript:alert(1)", null)]
    [InlineData("\u0001javascript:alert(1)", null)]
    [InlineData("java\u00A0script:alert(1)", null)]
    [InlineData("vbscript:x", null)]
    [InlineData("data:text/html,x", null)]
    [InlineData("file:///c:/x.txt", null)]
    [InlineData("tel:+15551234", "tel:+15551234")]
    [InlineData("ftp://example.com/", null)]
    [InlineData("ms-word:ofe|u|https://example.com/x", null)]
    [InlineData("cid:part1", null)]
    [InlineData("c:\\windows\\x.txt", null)]
    [InlineData(":no-scheme-name", null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    public void ALinkAddress_IsKeptOnlyWhenItIsWebMailOrHasNoScheme(string? address, string? kept) =>
        Assert.Equal(kept, EditorAddress.Safe(address, AddressUse.Link));

    [Theory]
    [InlineData("cid:part1", "cid:part1")]
    [InlineData("CID:part1", "CID:part1")]
    [InlineData(" cid:spaced ", "cid:spaced")]
    [InlineData("https://example.com/my logo.png", "https://example.com/my%20logo.png")]
    [InlineData("https://example.com/p.png?a=1&b=2", "https://example.com/p.png?a=1&b=2")]
    [InlineData("http://example.com/p.png", "http://example.com/p.png")]
    [InlineData("logo.png", null)]
    [InlineData("/images/logo.png", null)]
    [InlineData("//example.com/x.png", null)]
    [InlineData("\\\\server\\share\\x.png", null)]
    [InlineData("file:///c:/x.png", null)]
    [InlineData("FILE://server/share/x.png", null)]
    [InlineData("data:image/png;base64,AAAA", null)]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("java\tscript:alert(1)", null)]
    [InlineData("mailto:ava@example.com", null)]
    [InlineData("ftp://example.com/x.png", null)]
    [InlineData("c:\\pictures\\x.png", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void APictureSource_IsKeptOnlyWhenItIsAnAttachedOrWebPicture(string? source, string? kept) =>
        Assert.Equal(kept, EditorAddress.Safe(source, AddressUse.Picture));

    /// <summary>The old path keeps all three addresses as written, so the first two stay script links.</summary>
    [StaFact]
    public void Read_DropsAScriptAddressHiddenByATabOrAControlCharacter()
    {
        const string Html = "<p><a href=\"java&#9;script:alert(1)\">tab</a> <a href=\"&#1;javascript:alert(1)\">control</a> <a href=\"java&#10;script:alert(1)\">line</a></p>";

        var read = EditorHtml.Read(Html);

        Assert.Equal("\"tab control line\"", Runs(read));
        Assert.Equal("<p>tab control line</p>", EditorHtml.Write(read));
        Assert.Equal(
            "\"tab\" -> java\tscript:alert(1) | \" \" | \"control\" -> \u0001javascript:alert(1) | \" \" | \"line\" -> java\nscript:alert(1)",
            Runs(OldRead(Html)));
    }

    /// <summary>
    /// The old path keeps ftp: and ms-word: as link targets too. A telephone link, common in a
    /// signature, is kept by both.
    /// </summary>
    [StaFact]
    public void Read_KeepsOnlyWebAndMailSchemes_WhateverTheirCase()
    {
        const string Html = "<p><a href=\"tel:+15551234\">tel</a> <a href=\"ftp://example.com/\">ftp</a> <a href=\"ms-word:ofe|u|https://example.com/x\">office</a> <a href=\"HTTPS://Example.com/\">upper</a> <a href=\"MailTo:a@example.com\">mail</a></p>";

        var read = EditorHtml.Read(Html);

        Assert.Equal("\"tel\" -> tel:+15551234 | \" ftp office \" | \"upper\" -> HTTPS://Example.com/ | \" \" | \"mail\" -> MailTo:a@example.com", Runs(read));
        Assert.Equal(
            "\"tel\" -> tel:+15551234 | \" \" | \"ftp\" -> ftp://example.com/ | \" \" | \"office\" -> ms-word:ofe|u|https://example.com/x | \" \" | \"upper\" -> HTTPS://Example.com/ | \" \" | \"mail\" -> MailTo:a@example.com",
            Runs(OldRead(Html)));
    }

    /// <summary>
    /// The old path keeps the address with its spaces and its tab as written. Here it is kept as
    /// a browser reads it: the ends trimmed, the tab gone, and the space inside written as %20,
    /// never taken out, which would make it a different address.
    /// </summary>
    [StaFact]
    public void Read_KeepsAnAddressAsABrowserReadsIt_WithItsInnerSpace()
    {
        const string Html = "<p><a href=\" https://example.com/a b&#9;c \">spaces</a></p>";

        var read = EditorHtml.Read(Html);

        Assert.Equal("\"spaces\" -> https://example.com/a%20bc", Runs(read));
        Assert.Equal("\"spaces\" ->  https://example.com/a b\tc ", Runs(OldRead(Html)));
    }

    /// <summary>
    /// The old path keeps the first five as pictures (a relative path, a protocol-relative
    /// address, a file share, a script address with a tab in it, an ftp address), with the
    /// source as written.
    /// </summary>
    [StaFact]
    public void Read_KeepsOnlyAttachedAndWebPictures()
    {
        const string Html =
            "<p><img src=\"logo.png\" alt=\"Relative\"> <img src=\"//example.com/x.png\" alt=\"Protocol relative\"> " +
            "<img src=\"\\\\server\\share\\x.png\" alt=\"Share\"> <img src=\"java&#9;script:alert(1)\" alt=\"Script\"> " +
            "<img src=\"ftp://example.com/x.png\"> <img src=\"CID:upper\" alt=\"Upper\"> <img src=\" cid:spaced \" alt=\"Spaced\"></p>";

        var read = EditorHtml.Read(Html);

        // A picture that is refused leaves its description in brackets, or nothing when it has none.
        Assert.Equal("\"[Relative] [Protocol relative] [Share] [Script]  \" | image CID:upper alt Upper | \" \" | image cid:spaced alt Spaced", Runs(read));
        Assert.Equal(
            "image logo.png alt Relative | \" \" | image //example.com/x.png alt Protocol relative | \" \" | image \\\\server\\share\\x.png alt Share | \" \" | " +
            "image java\tscript:alert(1) alt Script | \" \" | image ftp://example.com/x.png alt null | \" \" | image CID:upper alt Upper | \" \" | image  cid:spaced  alt Spaced",
            Runs(OldRead(Html)));
    }

    /// <summary>
    /// A body that did not come through the reader. The old path writes every one of these
    /// addresses: href="javascript:alert(1)", src="file:///c:/x.png", src="" and the rest.
    /// </summary>
    [StaFact]
    public void Write_WritesNoAddressTheReaderWouldRefuse()
    {
        List<RichParagraph> body =
        [
            Para(new RichRun("run", Link: "javascript:alert(1)"), new RichRun(" "), new RichRun("data", Link: "data:text/plain,x"), new RichRun(" "),
                new RichRun("tel", Link: "tel:+15551234"), new RichRun(" "), new RichRun("spaced", Link: "https://example.com/a b"), new RichRun(" "),
                new RichRun("tab", Link: "java\tscript:alert(1)")),
            Para(new RichRun("Pictures: "), Picture("file:///c:/x.png", "File"), Picture("", "Empty"), Picture("logo.png", "Relative"),
                Picture("//example.com/x.png", null), Picture("cid:ok", "Kept")),
            Para(Picture("\\\\server\\share\\x.png", "")),
        ];

        Assert.Equal(
            "<p>run data <a href=\"tel:+15551234\">tel</a> <a href=\"https://example.com/a%20b\">spaced</a> tab</p>\n" +
            "<p>Pictures: [File][Empty][Relative]<img src=\"cid:ok\" alt=\"Kept\" /></p>\n" +
            "<p><br /></p>",
            EditorHtml.Write(body));
        Assert.Equal(
            "run data [tel](tel:+15551234) [spaced](https://example.com/a%20b) tab\n\n" +
            "Pictures: [File][Empty][Relative]![Kept](cid:ok)",
            EditorMarkdown.Write(body));
        Assert.Equal(
            "run data tel (tel:+15551234) spaced (https://example.com/a%20b) tab\n" +
            "Pictures: [File][Empty][Relative][Image: Kept]\n",
            EditorPlainText.Write(body));
        Assert.Equal(
            "<p><a href=\"javascript:alert(1)\">run</a> <a href=\"data:text/plain,x\">data</a> <a href=\"tel:+15551234\">tel</a> " +
            "<a href=\"https://example.com/a b\">spaced</a> <a href=\"java\tscript:alert(1)\">tab</a></p>\n" +
            "<p>Pictures: <img src=\"file:///c:/x.png\" alt=\"File\" /><img src=\"\" alt=\"Empty\" /><img src=\"logo.png\" alt=\"Relative\" />" +
            "<img src=\"//example.com/x.png\" /><img src=\"cid:ok\" alt=\"Kept\" /></p>\n" +
            "<p><img src=\"\\\\server\\share\\x.png\" alt=\"\" /></p>",
            OldHtml(body));
    }

    // ───────────────────────────── depths below zero ───────────────────────────

    /// <summary>The old path writes "before" and drops everything from the negative paragraph on.</summary>
    [StaFact]
    public void Write_ReadsAQuoteDepthBelowZeroAsZero()
    {
        List<RichParagraph> body = [Para(new RichRun("before")), With(Para(new RichRun("negative")), p => p.QuoteDepth = -3), Para(new RichRun("after"))];

        Assert.Equal("<p>before</p>\n<p>negative</p>\n<p>after</p>", EditorHtml.Write(body));
        Assert.Equal("before\n\nnegative\n\nafter", EditorMarkdown.Write(body));
        Assert.Equal("before\nnegative\nafter", EditorPlainText.Write(body));
        Assert.Equal("<p>before</p>", OldHtml(body));
    }

    /// <summary>The old path never returns from this body: its list builder stops without taking the item, and is called again.</summary>
    [Fact]
    public void Write_ReadsAListLevelBelowZeroAsZero()
    {
        List<RichParagraph> body =
        [
            With(Para(new RichRun("negative")), p => { p.List = RichListKind.Bullet; p.ListLevel = -2; }),
            With(Para(new RichRun("zero")), p => p.List = RichListKind.Bullet),
            With(Para(new RichRun("lowest")), p => { p.List = RichListKind.Numbered; p.ListLevel = int.MinValue; }),
        ];

        Assert.Equal("<ul>\n<li>negative</li>\n<li>zero</li>\n</ul>\n<ol>\n<li>lowest</li>\n</ol>", EditorHtml.Write(body));
        Assert.Equal("- negative\n- zero\n\n1. lowest", EditorMarkdown.Write(body));
        Assert.Equal("\u2022 negative\n\u2022 zero\n1. lowest", EditorPlainText.Write(body));
    }

    // ───────────────────────────── Markdown that cannot be broken out of ───────

    /// <summary>
    /// The old path writes a link's address with only ")" percent-encoded, so "(" or a "&lt;"
    /// in one is left to end the destination early; it writes a picture's source exactly as it is.
    /// </summary>
    [StaFact]
    public void WriteMarkdown_PutsAnAddressThatCouldEndEarlyInAngleBrackets()
    {
        List<RichParagraph> body =
        [
            Para(new RichRun("parens", Link: "https://example.com/a_(b)")),
            Para(new RichRun("close", Link: "https://example.com/a)b")),
            Para(new RichRun("angles", Link: "https://example.com/?a=<b>")),
            Para(new RichRun("backslash", Link: "https://example.com/a\\b\\")),
            Para(new RichRun("plain", Link: "https://example.com/a?b=1&c=2")),
            Para(Picture("cid:a)b", "Paren"), Picture("cid:a(b", null), Picture("cid:plain", "Plain"), Picture("https://example.com/<x>.png", "")),
        ];

        Assert.Equal(
            "[parens](<https://example.com/a_(b)>)\n\n" +
            "[close](<https://example.com/a)b>)\n\n" +
            "[angles](<https://example.com/?a=%3Cb%3E>)\n\n" +
            "[backslash](<https://example.com/a%5Cb%5C>)\n\n" +
            "[plain](https://example.com/a?b=1&c=2)\n\n" +
            "![Paren](<cid:a)b>)![](<cid:a(b> \"no description\")![Plain](cid:plain)![](<https://example.com/%3Cx%3E.png>)",
            EditorMarkdown.Write(body));
        Assert.Equal(
            "[parens](https://example.com/a_(b%29)\n\n" +
            "[close](https://example.com/a%29b)\n\n" +
            "[angles](https://example.com/?a=<b>)\n\n" +
            "[backslash](https://example.com/a\\b\\)\n\n" +
            "[plain](https://example.com/a?b=1&c=2)\n\n" +
            "![Paren](cid:a)b)![](cid:a(b \"no description\")![Plain](cid:plain)![](https://example.com/<x>.png)",
            OldMarkdown(body));
        // The HTML keeps each address whole: there it is an attribute value, and escaped as one.
        Assert.StartsWith("<p><a href=\"https://example.com/a_(b)\">parens</a></p>\n<p><a href=\"https://example.com/a)b\">close</a></p>\n<p><a href=\"https://example.com/?a=&lt;b&gt;\">angles</a></p>", EditorHtml.Write(body));
    }

    /// <summary>The old path writes the language whatever it is: "```c sharp", and one with a line end in it across two lines.</summary>
    [StaFact]
    public void WriteMarkdown_LeavesOutAFenceLanguageHoldingWhiteSpaceOrABacktick()
    {
        List<RichParagraph> body =
        [
            With(Para(new RichRun("one")), p => { p.Pre = true; p.PreLanguage = "c sharp"; }),
            With(Para(new RichRun("two")), p => { p.Pre = true; p.PreLanguage = "js\nalert"; }),
            With(Para(new RichRun("three")), p => { p.Pre = true; p.PreLanguage = "a`b"; }),
            With(Para(new RichRun("four")), p => { p.Pre = true; p.PreLanguage = "python"; }),
        ];

        Assert.Equal("```\none\n```\n\n```\ntwo\n```\n\n```\nthree\n```\n\n```python\nfour\n```", EditorMarkdown.Write(body));
        Assert.Equal("```c sharp\none\n```\n\n```js\nalert\ntwo\n```\n\n```a`b\nthree\n```\n\n```python\nfour\n```", OldMarkdown(body));
    }

    // ───────────────────────────── hostile nesting and size ────────────────────

    // The old path has no limit on nesting and walks the document by calling itself once per
    // level, so mail nested many thousand deep overflows the stack, which ends the process;
    // and several of its steps take time that grows with the square of the input. None of
    // these is run through it.

    /// <summary>Generous: these take well under a second on a developer's machine, and CI is slow.</summary>
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    /// <summary>Reads the HTML, writes all three forms from what was read, and holds the lot to the time limit.</summary>
    private static List<RichParagraph> ReadAndWriteInTime(string html)
    {
        var watch = Stopwatch.StartNew();
        var read = EditorHtml.Read(html);
        var written = EditorHtml.Write(read).Length + EditorMarkdown.Write(read).Length + EditorPlainText.Write(read).Length;
        watch.Stop();
        Assert.True(watch.Elapsed < Limit, $"Reading {html.Length} characters and writing {written} took {watch.Elapsed}.");
        return read;
    }

    private static string Repeat(string text, int count) => new StringBuilder(text.Length * count).Insert(0, text, count).ToString();

    [Fact]
    public void AMegabyteOfHtml_IsReadAndWrittenInTime()
    {
        const string Chunk =
            "<p>Hello <b>bold</b> and <a href=\"https://example.com/\">a link</a><br>second line</p><ul><li>One</li><li>Two<ol><li>Nested</li></ol></li></ul>" +
            "<blockquote><p>Quoted &amp; <i>italic</i></p></blockquote><table><tr><th>H</th><td>D</td></tr></table><div>Line<br></div>\n";
        var html = Repeat(Chunk, 1 + (1024 * 1024 / Chunk.Length));
        Assert.True(html.Length >= 1024 * 1024);

        var read = ReadAndWriteInTime(html);

        Assert.True(read.Count > 10000, $"{read.Count} paragraphs.");
    }

    [Fact]
    public void AMegabyteInOneParagraph_IsReadAndWrittenInTime()
    {
        var read = ReadAndWriteInTime("<p>" + Repeat("word <b>bold</b> <i>i</i><br>", 40000) + "</p>");

        Assert.Single(read);
    }

    [Theory]
    [InlineData("span")]
    [InlineData("b")]
    [InlineData("div")]
    [InlineData("p")]
    [InlineData("h1")]
    [InlineData("pre")]
    [InlineData("blockquote")]
    [InlineData("ul><li")]
    [InlineData("ol><li")]
    [InlineData("table><tr><td")]
    [InlineData("a href=\"https://example.com/\"")]
    public void TwentyThousandNestedElements_AreReadAndWrittenInTime(string tag)
    {
        var name = tag.Split(' ', '>')[0];

        var read = ReadAndWriteInTime(Repeat("<" + tag + ">", 20000) + "deep" + Repeat("</" + name + ">", 20000) + "<p>after</p>");

        Assert.Contains(read, p => p.Text.Contains("deep", StringComparison.Ordinal));
        Assert.Contains(read, p => p.Text == "after");
        Assert.All(read, p => Assert.InRange(p.QuoteDepth, 0, EditorDocument.MaxQuoteDepth));
        Assert.All(read, p => Assert.InRange(p.ListLevel, 0, EditorDocument.MaxListLevel));
    }

    [Fact]
    public void TwentyThousandNestedSpans_KeepTheirText()
    {
        var read = ReadAndWriteInTime(Repeat("<span>", 20000) + "deep" + Repeat("</span>", 20000));

        Assert.Equal("\"deep\"", Runs(read));
    }

    [Fact]
    public void FiveThousandNestedQuotes_AreFlattenedAtTheDepthLimit_AndKeepTheirText()
    {
        var read = ReadAndWriteInTime(Repeat("<blockquote><p>level</p>", 5000));

        Assert.Equal(EditorDocument.MaxQuoteDepth, read.Max(p => p.QuoteDepth));
        // Every "level" is still there: those past the limit as lines of the deepest paragraph.
        Assert.Equal(5000, read.Sum(p => p.Runs.Count(r => r.Text == "level")));
    }

    [Fact]
    public void ThreeThousandUnclosedElementsThenAHundredThousandStrayClosingTags_AreReadInTime()
    {
        var read = ReadAndWriteInTime(Repeat("<span>", 3000) + "text" + Repeat("</i>", 100000));

        Assert.Equal("\"text\"", Runs(read));
    }

    [Fact]
    public void TwentyThousandAdjacentPiecesOfTheSameFormat_BecomeOneRunInTime()
    {
        var read = ReadAndWriteInTime("<p>" + Repeat("<b>a</b>", 20000) + "</p>");

        var run = Assert.Single(Assert.Single(read).Runs);
        Assert.True(run.Bold);
        Assert.Equal(20000, run.Text.Length);
    }

    [Theory]
    [InlineData("< ")]
    [InlineData("<a href=\"x>")]
    [InlineData("<!-- ")]
    [InlineData("<script>")]
    [InlineData("</p>")]
    [InlineData("&amp;<br>")]
    [InlineData("<li>")]
    [InlineData("<td><tr>")]
    public void AHundredThousandOfOneBrokenPiece_AreReadAndWrittenInTime(string piece) =>
        ReadAndWriteInTime(Repeat(piece, 100000));

    /// <summary>A body built by hand, deeper than any the reader gives. The old path would build a WPF element for every level.</summary>
    [Fact]
    public void Write_FlattensAQuoteDepthAndListLevelPastTheLimit()
    {
        List<RichParagraph> body =
        [
            With(Para(new RichRun("deep")), p => { p.QuoteDepth = int.MaxValue; p.List = RichListKind.Bullet; p.ListLevel = int.MaxValue; }),
            Para(new RichRun("top")),
        ];
        var watch = Stopwatch.StartNew();

        var html = EditorHtml.Write(body);
        var markdown = EditorMarkdown.Write(body);
        var plain = EditorPlainText.Write(body);

        Assert.True(watch.Elapsed < Limit, $"Writing took {watch.Elapsed}.");
        Assert.Equal(EditorDocument.MaxQuoteDepth, Count(html, "<blockquote>"));
        Assert.Equal(EditorDocument.MaxListLevel + 1, Count(html, "<ul>"));
        Assert.Contains("deep", html, StringComparison.Ordinal);
        Assert.EndsWith("<p>top</p>", html, StringComparison.Ordinal);
        Assert.Contains("deep", markdown, StringComparison.Ordinal);
        Assert.EndsWith("\ntop", plain, StringComparison.Ordinal);
    }

    // ───────────────────────────── time in line with size ──────────────────────

    // The tests above show that hostile input finishes and does not overflow. They cannot show
    // that the work is in line with the size: at their sizes, work that grew with the square
    // of the size would finish inside the limit too. These time one size and four times that
    // size. Work in line with size takes about four times as long; work that grows with the
    // square takes sixteen times. The limit between the two is wide because a CI machine is noisy.

    private const double MostGrowthForFourTimesTheSize = 10;

    private static long ReadAndWriteAll(string html)
    {
        var read = EditorHtml.Read(html);
        return EditorHtml.Write(read).Length + EditorMarkdown.Write(read).Length + EditorPlainText.Write(read).Length;
    }

    /// <summary>The quickest of three runs, which is the one least disturbed by whatever else the machine was doing.</summary>
    private static TimeSpan QuickestOfThree(string html)
    {
        var quickest = TimeSpan.MaxValue;
        for (int run = 0; run < 3; run++)
        {
            GC.Collect();
            var watch = Stopwatch.StartNew();
            ReadAndWriteAll(html);
            watch.Stop();
            if (watch.Elapsed < quickest) quickest = watch.Elapsed;
        }
        return quickest;
    }

    private static void AssertTimeGrowsInLineWithSize(Func<int, string> html, int size)
    {
        var smallHtml = html(size);
        var largeHtml = html(4 * size);
        ReadAndWriteAll(smallHtml); // once before anything is timed, so the code is compiled

        // Measured up to three times, and one measurement inside the limit is enough: a busy
        // machine can make one measurement look bad, but cannot make work that grows with the
        // square look good three times running.
        var measured = new List<string>();
        for (int attempt = 0; attempt < 3; attempt++)
        {
            var small = QuickestOfThree(smallHtml);
            var large = QuickestOfThree(largeHtml);
            if (large.TotalMilliseconds <= small.TotalMilliseconds * MostGrowthForFourTimesTheSize) return;
            measured.Add($"{small.TotalMilliseconds:F1} ms then {large.TotalMilliseconds:F1} ms ({large.TotalMilliseconds / small.TotalMilliseconds:F1} times)");
        }
        Assert.Fail($"Four times the size (from {size}) took more than {MostGrowthForFourTimesTheSize} times as long, three times running: {string.Join("; ", measured)}.");
    }

    [Fact]
    public void ADocument_TakesTimeInLineWithItsSize()
    {
        const string Chunk =
            "<p>Hello <b>bold</b> and <a href=\"https://example.com/\">a link</a><br>second line</p><ul><li>One</li><li>Two<ol><li>Nested</li></ol></li></ul>" +
            "<blockquote><p>Quoted &amp; <i>italic</i></p></blockquote><table><tr><th>H</th><td>D</td></tr></table><div>Line<br></div>\n";

        AssertTimeGrowsInLineWithSize(n => Repeat(Chunk, n), 500);
    }

    [Fact]
    public void OneLongParagraph_TakesTimeInLineWithItsSize() =>
        AssertTimeGrowsInLineWithSize(n => "<p>" + Repeat("word <b>bold</b> <i>i</i><br>", n) + "</p>", 6000);

    [Theory]
    [InlineData("span")]
    [InlineData("b")]
    [InlineData("div")]
    [InlineData("p")]
    [InlineData("h1")]
    [InlineData("pre")]
    [InlineData("blockquote")]
    [InlineData("ul><li")]
    [InlineData("ol><li")]
    [InlineData("table><tr><td")]
    [InlineData("a href=\"https://example.com/\"")]
    public void NestedElements_TakeTimeInLineWithTheirNumber(string tag)
    {
        var name = tag.Split(' ', '>')[0];

        AssertTimeGrowsInLineWithSize(n => Repeat("<" + tag + ">", n) + "deep" + Repeat("</" + name + ">", n) + "<p>after</p>", 400000);
    }

    [Fact]
    public void NestedQuotesWithTextAtEachLevel_TakeTimeInLineWithTheirNumber() =>
        AssertTimeGrowsInLineWithSize(n => Repeat("<blockquote><p>level</p>", n), 6000);

    /// <summary>
    /// Both numbers grow together: looking through every open element for each stray closing
    /// tag, as the old parser does, takes sixteen times as long for four times as many of each.
    /// </summary>
    [Fact]
    public void UnclosedElementsThenStrayClosingTags_TakeTimeInLineWithTheirNumber() =>
        AssertTimeGrowsInLineWithSize(n => Repeat("<span>", n) + "text" + Repeat("</i>", 30 * n), 40000);

    /// <summary>Joining each piece to the run before it by making a new string each time is the work that grows with the square.</summary>
    [Fact]
    public void AdjacentPiecesOfTheSameFormat_TakeTimeInLineWithTheirNumber() =>
        AssertTimeGrowsInLineWithSize(n => "<p>" + Repeat("<b>a</b>", n) + "</p>", 30000);

    [Theory]
    [InlineData("< ", 1000000)]
    [InlineData("<a href=\"x>", 500000)]
    [InlineData("</p>", 1000000)]
    [InlineData("&amp;<br>", 20000)]
    [InlineData("<li>", 1000000)]
    [InlineData("<td><tr>", 500000)]
    public void ManyOfOneBrokenPiece_TakeTimeInLineWithTheirNumber(string piece, int size) =>
        AssertTimeGrowsInLineWithSize(n => Repeat(piece, n), size);

    [Theory]
    [InlineData("<blockquote><blockquote><blockquote>", "a<br>", 12000)]
    [InlineData("<ul>", "<li>item</li>", 12000)]
    [InlineData("<ol><li>top<ul>", "<li>nested <b>item</b></li>", 12000)]
    [InlineData("<table>", "<tr><td>a</td><td>b</td></tr>", 6000)]
    // Large on purpose. At thirty thousand lines the whole job took nine milliseconds on the CI
    // machine and four times the lines took sixteen times as long, three times running, though
    // the work is in line with size (from half a million lines to two million it takes four
    // and a half times as long): at that size what fits in the processor's own memory decides.
    [InlineData("<pre>", "line\n", 400000)]
    public void ManyLinesOfOneStructure_TakeTimeInLineWithTheirNumber(string opening, string line, int size) =>
        AssertTimeGrowsInLineWithSize(n => opening + Repeat(line, n), size);

    // ───────────────────────────── size in line with size ──────────────────────

    // Hostile HTML can also ask for far more to be written than it holds. The old path has no
    // limit on any of these: it copies the text inside tables nested eighty-five deep
    // eighty-five times, and writes a line a thousand quotes deep with a thousand marks. None
    // of these is run through it.

    private const int Megabyte = 1024 * 1024;

    /// <summary>What a megabyte of HTML may become, in any form: sixty-four times its size.</summary>
    private const int MostTimesItsSize = 64;

    [Theory]
    [InlineData("tables nested 85 deep around a megabyte of words")]
    [InlineData("tables nested 85 deep around a megabyte of quote marks")]
    [InlineData("tables nested 85 deep around lines of one letter")]
    [InlineData("tables nested 85 deep, each with text, then rows")]
    [InlineData("quotes nested 300 deep around lines of one letter")]
    [InlineData("quotes nested 300 deep around paragraphs of one letter")]
    [InlineData("quotes nested 64 deep around a code block of one-letter lines")]
    [InlineData("quotes nested 64 deep around a code block of empty lines")]
    [InlineData("quotes nested 64 deep around rules")]
    [InlineData("lists nested 100 deep around items of one letter")]
    [InlineData("quotes and lists nested 64 deep around items of one letter")]
    [InlineData("a megabyte of quote marks")]
    [InlineData("a megabyte of ampersands")]
    [InlineData("a megabyte of rules")]
    public void AMegabyteOfHostileHtml_BecomesNoMoreThanSixtyFourTimesItsSize(string shape)
    {
        var html = shape switch
        {
            "tables nested 85 deep around a megabyte of words" => Repeat("<table><tr><td>", 85) + Repeat("word ", Megabyte / 5) + Repeat("</td></tr></table>", 85),
            "tables nested 85 deep around a megabyte of quote marks" => Repeat("<table><tr><td>", 85) + Repeat("\"", Megabyte),
            "tables nested 85 deep around lines of one letter" => Repeat("<table><tr><td>", 85) + Repeat("a<br>", Megabyte / 5),
            "tables nested 85 deep, each with text, then rows" => Repeat("<table><tr><td>a", 85) + Repeat("<tr><td>b", Megabyte / 9),
            "quotes nested 300 deep around lines of one letter" => Repeat("<blockquote>", 300) + Repeat("a<br>", Megabyte / 5),
            "quotes nested 300 deep around paragraphs of one letter" => Repeat("<blockquote>", 300) + Repeat("<p>a</p>", Megabyte / 8),
            "quotes nested 64 deep around a code block of one-letter lines" => Repeat("<blockquote>", 64) + "<pre>" + Repeat("a\n", Megabyte / 2),
            "quotes nested 64 deep around a code block of empty lines" => Repeat("<blockquote>", 64) + "<pre>" + Repeat("\n", Megabyte) + "end",
            "quotes nested 64 deep around rules" => Repeat("<blockquote>", 64) + Repeat("<hr>", Megabyte / 4),
            "lists nested 100 deep around items of one letter" => Repeat("<ul><li>", 100) + Repeat("<li>a</li>", Megabyte / 10),
            "quotes and lists nested 64 deep around items of one letter" => Repeat("<blockquote>", 64) + Repeat("<ul><li>", 64) + Repeat("<li>a</li>", Megabyte / 10),
            "a megabyte of quote marks" => Repeat("\"", Megabyte),
            "a megabyte of ampersands" => Repeat("&", Megabyte),
            "a megabyte of rules" => Repeat("<hr>", Megabyte / 4),
            _ => throw new ArgumentOutOfRangeException(nameof(shape), shape, "No such shape."),
        };
        Assert.InRange(html.Length, Megabyte - 16, Megabyte + 8192);
        long most = (long)MostTimesItsSize * html.Length;

        var read = ReadAndWriteInTime(html);

        Assert.True(read.Sum(p => (long)p.Text.Length) <= most, $"The text read is {read.Sum(p => (long)p.Text.Length)} characters from {html.Length}.");
        Assert.True(EditorHtml.Write(read).Length <= most, $"The HTML written is {EditorHtml.Write(read).Length} characters from {html.Length}.");
        Assert.True(EditorMarkdown.Write(read).Length <= most, $"The Markdown written is {EditorMarkdown.Write(read).Length} characters from {html.Length}.");
        Assert.True(EditorPlainText.Write(read).Length <= most, $"The plain text written is {EditorPlainText.Write(read).Length} characters from {html.Length}.");
    }

    /// <summary>
    /// A cell holds the text of the tables inside it, so the old path takes this megabyte
    /// eighty-five times. Here cells stop taking text at eight times the length of the HTML;
    /// the outermost cell is read first, so the whole text is still there.
    /// </summary>
    [Fact]
    public void TextInsideDeeplyNestedTables_IsTakenAtMostEightTimes_AndIsAllThereOnce()
    {
        var words = Repeat("word ", Megabyte / 5);
        var html = Repeat("<table><tr><td>", 85) + words + Repeat("</td></tr></table>", 85);

        var read = EditorHtml.Read(html);

        Assert.True(read.Sum(p => (long)p.Text.Length) <= 8L * html.Length);
        Assert.Equal(words, read[0].Text);
    }

    /// <summary>Tables nested a few deep, as layout tables are, are nowhere near the limit: every level has all its text.</summary>
    [Fact]
    public void TextInsideTablesNestedAFewDeep_IsAllTakenAtEveryLevel()
    {
        var words = Repeat("word ", 20000);

        var read = EditorHtml.Read(Repeat("<table><tr><td>", 5) + words + Repeat("</td></tr></table>", 5));

        Assert.Equal(5, read.Count);
        Assert.All(read, p => Assert.Equal(words, p.Text));
    }

    /// <summary>The old path writes this line with three hundred marks, and the HTML with three hundred quotes.</summary>
    [Fact]
    public void AQuoteDeeperThanTheLimit_IsReadAndWrittenAtTheLimit()
    {
        var read = EditorHtml.Read(Repeat("<blockquote>", 300) + "<p>deep</p>");

        Assert.Equal(EditorDocument.MaxQuoteDepth, Assert.Single(read).QuoteDepth);
        Assert.Equal(Repeat("> ", EditorDocument.MaxQuoteDepth) + "deep", EditorPlainText.Write(read));
        Assert.Equal(Repeat("> ", EditorDocument.MaxQuoteDepth) + "deep", EditorMarkdown.Write(read));
        Assert.Equal(EditorDocument.MaxQuoteDepth, Count(EditorHtml.Write(read), "<blockquote>"));
    }

    /// <summary>
    /// Twenty thousand one-line paragraphs fifty quotes deep would have a million levels written
    /// in front of them. The first ten thousand use up the half million a body is allowed, and
    /// keep their depth; the rest are written with none. The old path has no such limit.
    /// </summary>
    [Fact]
    public void Write_StopsNestingWhenABodyHasUsedUpItsAllowance()
    {
        Assert.Equal(500_000, EditorDocument.MaxNestingWritten);
        var body = Enumerable.Range(0, 20000).Select(n => With(Para(new RichRun("line " + n)), p => p.QuoteDepth = 50)).ToList();

        var plain = EditorPlainText.Write(body).Split('\n');
        var markdown = EditorMarkdown.Write(body);
        var html = EditorHtml.Write(body);

        Assert.Equal(20000, plain.Length);
        Assert.Equal(Repeat("> ", 50) + "line 9999", plain[9999]);
        Assert.Equal("line 10000", plain[10000]);
        Assert.Equal("line 19999", plain[19999]);
        Assert.Contains("\n" + Repeat("> ", 50) + "line 9999\n", markdown, StringComparison.Ordinal);
        Assert.EndsWith("\n\nline 19999", markdown, StringComparison.Ordinal);
        Assert.Equal(50, Count(html, "<blockquote>"));
        Assert.EndsWith("<p>line 19999</p>", html, StringComparison.Ordinal);
    }

    /// <summary>One paragraph of more lines than the allowance: every line is written, with no nesting at all.</summary>
    [Fact]
    public void Write_GivesAParagraphOfVeryManyLinesOnlyTheDepthItsLinesAllow()
    {
        var lines = Repeat("a\v", 600_000) + "a";
        List<RichParagraph> body =
        [
            With(Para(new RichRun(lines)), p => p.QuoteDepth = 64),
            With(Para(new RichRun(Repeat("b\v", 99_999) + "b")), p => { p.QuoteDepth = 64; p.List = RichListKind.Bullet; p.ListLevel = 64; }),
        ];

        var plain = EditorPlainText.Write(body).Split('\n');

        Assert.Equal(700_001, plain.Length);
        Assert.Equal("a", plain[0]);
        // The second paragraph has a hundred thousand lines, and the half million left allows five levels: all quotes.
        Assert.Equal("> > > > > • b", plain[600_001]);
        Assert.Equal("> > > > > b", plain[700_000]);
    }

    /// <summary>
    /// No HTML makes the reader throw. Tag soup from a fixed seed, so a failure can be run again:
    /// pieces of markup put together at random, read, and written all three ways.
    /// </summary>
    [Fact]
    public void Read_NeverThrows_OnTagSoup()
    {
        string[] pieces =
        [
            "<p>", "</p>", "<div>", "</div>", "<a href=\"https://example.com/\">", "<a href=\"javascript:x\">", "<a>", "</a>", "<b>", "</b>", "<i>", "</em>",
            "<ul>", "<ol>", "<li>", "</li>", "</ul>", "</ol>", "<blockquote>", "</blockquote>", "<pre>", "<code class=\"language-x\">", "</code>", "</pre>",
            "<table>", "<tr>", "<td>", "<th style=\"text-align:right\">", "</td>", "</tr>", "</table>", "<hr>", "<br>", "<h1>", "</h1>", "<h6>", "</h6>",
            "<img src=\"cid:x\" alt=\"a\">", "<img>", "<img src=\"//x\" alt=\"b\">", "text ", "&amp;", "&#0;", "&nbsp;", " ", "\n", "<", ">", "<!--", "-->", "<!",
            "<script>", "</script>", "<style>", "</style>", "<span", "\"", "'", "=", "/", "</", "<html>", "<body>", "<head>", "</root>", "<x-y>", "<1>",
        ];
        var random = new Random(1124);
        for (int document = 0; document < 2000; document++)
        {
            var html = new StringBuilder();
            int length = random.Next(1, 60);
            for (int n = 0; n < length; n++) html.Append(pieces[random.Next(pieces.Length)]);

            var exception = Record.Exception(() =>
            {
                var read = EditorHtml.Read(html.ToString());
                EditorHtml.Write(read);
                EditorMarkdown.Write(read);
                EditorPlainText.Write(read);
                // What was written must read again, too.
                EditorHtml.Read(EditorHtml.Write(read));
            });

            Assert.True(exception is null, $"Document {document} threw {exception}:\n{html}");
        }
    }

    // ───────────────────────────── helpers ─────────────────────────────────────

    private static RichParagraph Para(params RichRun[] runs)
    {
        var p = new RichParagraph();
        p.Runs.AddRange(runs);
        return p;
    }

    private static RichParagraph With(RichParagraph p, Action<RichParagraph> set)
    {
        set(p);
        return p;
    }

    private static RichRun Picture(string src, string? alt) => new(RichBody.ObjectChar, Image: new EditorImage(src, alt));

    private static int Count(string text, string piece)
    {
        int count = 0;
        for (int at = text.IndexOf(piece, StringComparison.Ordinal); at >= 0; at = text.IndexOf(piece, at + piece.Length, StringComparison.Ordinal))
            count++;
        return count;
    }

    /// <summary>Each paragraph's runs on a line: the text in quotes, "bold" when it is, and where it links to.</summary>
    private static string Runs(List<RichParagraph> paragraphs) =>
        string.Join("\n", paragraphs.Select(p => string.Join(" | ", p.Runs.Select(r =>
            (r.Image is { } image ? "image " + image.Src + " alt " + (image.Alt ?? "null") : "\"" + r.Text + "\"")
            + (r.Bold ? " bold" : string.Empty)
            + (r.Link is null ? string.Empty : " -> " + r.Link)))));
}

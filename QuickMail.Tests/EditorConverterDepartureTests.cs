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

    private static string OldPlainText(List<RichParagraph> body) => RichTextDocumentConverter.ToPlainText(FlowDocumentBody.ToDocument(body));

    /// <summary>What to do when one of the assertions about the older converter fails: said in every such failure.</summary>
    private const string TheOlderConverterChanged =
        "The older converter's output for this input has changed. If that was a deliberate fix there, " +
        "check whether what this test pins is still a departure from it, and update the editor's rule and this test together.";

    /// <summary>The older converter gives exactly this for the input. It is here so that each departure is on record as one.</summary>
    private static void AssertOldPathGives(string expected, string actual)
    {
        if (string.Equals(expected, actual, StringComparison.Ordinal)) return;
        Assert.Fail($"{TheOlderConverterChanged}\n--- it gave before ---\n{expected}\n--- it gives now ---\n{actual}\n");
    }

    /// <summary>What the editor reads from HTML holding a link inside a link, having shown that the old path throws on it.</summary>
    private static List<RichParagraph> ReadWhereTheOldPathThrows(string html)
    {
        var thrown = Record.Exception(() => RichTextDocumentConverter.FromHtml(html));
        Assert.True(thrown is InvalidOperationException,
            $"{TheOlderConverterChanged}\nIt threw InvalidOperationException on a link inside a link before; now: {(thrown is null ? "it does not throw" : thrown.GetType().FullName)}.");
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
        AssertOldPathGives(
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
        AssertOldPathGives(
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
        AssertOldPathGives("\"spaces\" ->  https://example.com/a b\tc ", Runs(OldRead(Html)));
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
        AssertOldPathGives(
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
        AssertOldPathGives(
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
        AssertOldPathGives("<p>before</p>", OldHtml(body));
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
        AssertOldPathGives(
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
        AssertOldPathGives("```c sharp\none\n```\n\n```js\nalert\ntwo\n```\n\n```a`b\nthree\n```\n\n```python\nfour\n```", OldMarkdown(body));
    }

    /// <summary>
    /// The samples of the equivalence corpus that are compared with the old path in HTML and
    /// plain text but not in Markdown, because their Markdown differs on purpose: here is
    /// exactly what the Markdown of each is. (That each still differs from the old path's is
    /// checked beside the corpus.)
    /// </summary>
    private static readonly Dictionary<string, string> MarkdownOfSamplesThatDifferInMarkdownOnly = new()
    {
        ["html: link with an address holding quotes and a parenthesis"] =
            "[odd](<https://example.com/a_(b)?q=\"x\">)",
        ["html: attribute value and address holding a greater-than sign"] =
            "Text [link](<https://example.com/?a%3Eb>)",
        ["built: link with a parenthesis and quotes in its address"] =
            "[odd](<https://example.com/a_(b)?q=\"x\"&r=%3Cy%3E>)",
        ["built: text that looks like markup, linked to an address holding angle brackets"] =
            "<p>not a paragraph</p><br /><script>x</script>\n\n[<a href=\"x\">not a link</a>](<https://example.com/?a=%3Cb%3E>)",
        ["built: picture sources holding a parenthesis or an angle bracket"] =
            "![Paren](<cid:a)b>)![](<cid:a(b> \"no description\")![](<https://example.com/%3Cx%3E.png>)",
        ["built: code block languages holding white space"] =
            "```\none\n```\n\n```\ntwo\n```\n\n```\nthree\n```",
    };

    public static TheoryData<string> SamplesThatDifferInMarkdownOnly() => new(MarkdownOfSamplesThatDifferInMarkdownOnly.Keys);

    [StaTheory]
    [MemberData(nameof(SamplesThatDifferInMarkdownOnly))]
    public void WriteMarkdown_OfASampleThatDiffersInMarkdownOnly_IsExactlyThis(string sample) =>
        Assert.Equal(MarkdownOfSamplesThatDifferInMarkdownOnly[sample], EditorMarkdown.Write(EditorConverterEquivalenceTests.ParagraphSample(sample)));

    /// <summary>Every sample left out of the Markdown theory has its Markdown pinned above: none is left out and unchecked.</summary>
    [Fact]
    public void EverySampleThatDiffersInMarkdownOnly_HasItsMarkdownPinned() =>
        Assert.Equal(
            EditorConverterEquivalenceTests.SamplesDifferentInMarkdownOnly.Order(StringComparer.Ordinal),
            MarkdownOfSamplesThatDifferInMarkdownOnly.Keys.Order(StringComparer.Ordinal));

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

    // ───────────────────────────── work in line with size ──────────────────────

    // The tests above show that hostile input finishes and does not overflow. They cannot show
    // that the work is in line with the size: at their sizes, work that grew with the square
    // of the size would finish inside the limit too. These do, and without a clock: timing
    // one size against four times that size depends on the machine (one such test failed on
    // work that was in line with size, because of what fitted in the processor's own memory
    // at one size and not the other).
    //
    // What is measured is the converters' own count of their work (EditorWork: a step for each
    // tag, node, block and line looked at, and for each character scanned past or copied). It
    // is exact: the same input gives the same count on any machine, every time. Work in line
    // with size takes four times the steps for four times the size; work that grows with the
    // square takes sixteen times.
    //
    // The two faults these were written for, in the converter the editor's are held equal to,
    // and what each would have scored (neither is in the editor's converters):
    //  - A closing tag looked through every open element for one of its name. Counting one
    //    step for each element looked at, 40,000 unclosed elements and 1,200,000 stray closing
    //    tags are 48,000,000,000 steps, and four times as many of each are sixteen times that.
    //    Here a closing tag asks a count of open names: 5,040,310 steps, then 20,160,310.
    //  - A piece of text was joined to the run before it by making a new string of both.
    //    Counting the characters copied, 30,000 one-letter pieces are 450,015,000 and 120,000
    //    are 7,200,060,000: sixteen times. Here the pieces are gathered and made into a string
    //    once: 570,049 steps in all, then 2,280,049.

    private const double MostStepsForFourTimesTheSize = 4.5;
    private const long StepsThatDoNotGrow = 1000;

    private static long ReadAndWriteAll(string html)
    {
        var read = EditorHtml.Read(html);
        return EditorHtml.Write(read).Length + EditorMarkdown.Write(read).Length + EditorPlainText.Write(read).Length;
    }

    private static long StepsFor(string html)
    {
        EditorWork.Reset();
        ReadAndWriteAll(html);
        return EditorWork.Steps;
    }

    private static void AssertStepsGrowInLineWithSize(Func<int, string> html, int size)
    {
        long small = StepsFor(html(size));
        long large = StepsFor(html(4 * size));

        Assert.True(small > size, $"Size {size} counted only {small} steps: the work is not being counted.");
        Assert.True(large <= (MostStepsForFourTimesTheSize * small) + StepsThatDoNotGrow,
            $"Size {size} took {small} steps and size {4 * size} took {large}: {(double)large / small:F2} times the steps for four times the size.");
    }

    private const string DocumentChunk =
        "<p>Hello <b>bold</b> and <a href=\"https://example.com/\">a link</a><br>second line</p><ul><li>One</li><li>Two<ol><li>Nested</li></ol></li></ul>" +
        "<blockquote><p>Quoted &amp; <i>italic</i></p></blockquote><table><tr><th>H</th><td>D</td></tr></table><div>Line<br></div>\n";

    [Fact]
    public void ADocument_TakesWorkInLineWithItsSize() =>
        AssertStepsGrowInLineWithSize(n => Repeat(DocumentChunk, n), 500);

    [Fact]
    public void OneLongParagraph_TakesWorkInLineWithItsSize() =>
        AssertStepsGrowInLineWithSize(n => "<p>" + Repeat("word <b>bold</b> <i>i</i><br>", n) + "</p>", 6000);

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
    public void NestedElements_TakeWorkInLineWithTheirNumber(string tag)
    {
        var name = tag.Split(' ', '>')[0];

        AssertStepsGrowInLineWithSize(n => Repeat("<" + tag + ">", n) + "deep" + Repeat("</" + name + ">", n) + "<p>after</p>", 400000);
    }

    [Fact]
    public void NestedQuotesWithTextAtEachLevel_TakeWorkInLineWithTheirNumber() =>
        AssertStepsGrowInLineWithSize(n => Repeat("<blockquote><p>level</p>", n), 6000);

    /// <summary>Both numbers grow together, so looking through the open elements for each closing tag would count sixteen times the steps.</summary>
    [Fact]
    public void UnclosedElementsThenStrayClosingTags_TakeWorkInLineWithTheirNumber() =>
        AssertStepsGrowInLineWithSize(n => Repeat("<span>", n) + "text" + Repeat("</i>", 30 * n), 40000);

    /// <summary>Each piece joined on counts its own characters; copying the run so far each time would count sixteen times the steps.</summary>
    [Fact]
    public void AdjacentPiecesOfTheSameFormat_TakeWorkInLineWithTheirNumber() =>
        AssertStepsGrowInLineWithSize(n => "<p>" + Repeat("<b>a</b>", n) + "</p>", 30000);

    [Theory]
    [InlineData("< ", 1000000)]
    [InlineData("<a href=\"x>", 500000)]
    [InlineData("</p>", 1000000)]
    [InlineData("&amp;<br>", 20000)]
    [InlineData("<li>", 1000000)]
    [InlineData("<td><tr>", 500000)]
    public void ManyOfOneBrokenPiece_TakeWorkInLineWithTheirNumber(string piece, int size) =>
        AssertStepsGrowInLineWithSize(n => Repeat(piece, n), size);

    [Theory]
    [InlineData("<blockquote><blockquote><blockquote>", "a<br>", 12000)]
    [InlineData("<ul>", "<li>item</li>", 12000)]
    [InlineData("<ol><li>top<ul>", "<li>nested <b>item</b></li>", 12000)]
    [InlineData("<table>", "<tr><td>a</td><td>b</td></tr>", 6000)]
    [InlineData("<pre>", "line\n", 30000)]
    public void ManyLinesOfOneStructure_TakeWorkInLineWithTheirNumber(string opening, string line, int size) =>
        AssertStepsGrowInLineWithSize(n => opening + Repeat(line, n), size);

    // Steps count what the converters look at and copy themselves. Memory is the other place
    // work that grows with the square shows (a string rebuilt for every piece added to it), so
    // where copying is the risk the memory asked for is measured too, as .NET counts it for
    // this thread. For the same input it is the same to within a few thousand bytes from run
    // to run (the runtime compiles a method again once it has been used enough, and keeps a
    // few buffers from the first use; hence the runs before measuring). It is not exact as the
    // step count is, so the limit is wide: about four times the memory is in line with size,
    // sixteen times is the square, and the limit is six.

    private const double MostMemoryForFourTimesTheSize = 6;

    private static long MemoryAskedFor(string html)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        ReadAndWriteAll(html);
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    private static void AssertMemoryGrowsInLineWithSize(Func<int, string> html, int size)
    {
        var smallHtml = html(size);
        var largeHtml = html(4 * size);
        for (int run = 0; run < 3; run++)
        {
            ReadAndWriteAll(smallHtml);
            ReadAndWriteAll(largeHtml);
        }

        long small = MemoryAskedFor(smallHtml);
        long large = MemoryAskedFor(largeHtml);

        Assert.True(large <= MostMemoryForFourTimesTheSize * small,
            $"Size {size} asked for {small} bytes and size {4 * size} for {large}: {(double)large / small:F2} times the memory for four times the size.");
    }

    [Fact]
    public void ADocument_TakesMemoryInLineWithItsSize() =>
        AssertMemoryGrowsInLineWithSize(n => Repeat(DocumentChunk, n), 500);

    [Fact]
    public void OneLongParagraph_TakesMemoryInLineWithItsSize() =>
        AssertMemoryGrowsInLineWithSize(n => "<p>" + Repeat("word <b>bold</b> <i>i</i><br>", n) + "</p>", 6000);

    /// <summary>Joining each piece on by making a new string of the run so far would ask for sixteen times the memory.</summary>
    [Fact]
    public void AdjacentPiecesOfTheSameFormat_TakeMemoryInLineWithTheirNumber() =>
        AssertMemoryGrowsInLineWithSize(n => "<p>" + Repeat("<b>a</b>", n) + "</p>", 30000);

    [Fact]
    public void NestedQuotesWithTextAtEachLevel_TakeMemoryInLineWithTheirNumber() =>
        AssertMemoryGrowsInLineWithSize(n => Repeat("<blockquote><p>level</p>", n), 6000);

    [Theory]
    [InlineData("<blockquote><blockquote><blockquote>", "a<br>", 12000)]
    [InlineData("<ul>", "<li>item</li>", 12000)]
    [InlineData("<ol><li>top<ul>", "<li>nested <b>item</b></li>", 12000)]
    [InlineData("<table>", "<tr><td>a</td><td>b</td></tr>", 6000)]
    [InlineData("<pre>", "line\n", 30000)]
    public void ManyLinesOfOneStructure_TakeMemoryInLineWithTheirNumber(string opening, string line, int size) =>
        AssertMemoryGrowsInLineWithSize(n => opening + Repeat(line, n), size);

    // Comparing one size with four times that size shows work that grows with the square. It
    // cannot show text that is copied once for every level of nesting around it: the depth
    // has a limit, so that is in line with size, only many times more of it. For that the
    // memory asked for is held to a number of bytes for each character of the HTML.
    //
    // Reading these two bodies and writing them all three ways asks for about forty bytes a
    // character, by a count of the copies made (a character is two bytes, and the text is
    // copied about twenty times on its way through four conversions). The two faults these
    // were written for asked for about eight hundred and a thousand:
    //  - Markdown indented a list item by making its finished text again, several times, at
    //    each list level around it: six copies at each of sixty-three levels.
    //  - The text of a code block was made into a new string by each element around it: two
    //    copies at each of two hundred and fifty levels.

    private const int MostBytesAskedForPerCharacter = 150;

    private static void AssertMemoryIsAFewCopiesOfTheHtml(string html)
    {
        for (int run = 0; run < 2; run++) ReadAndWriteAll(html);

        long asked = MemoryAskedFor(html);

        Assert.True(asked <= (long)MostBytesAskedForPerCharacter * html.Length,
            $"{html.Length} characters asked for {asked} bytes: {(double)asked / html.Length:F0} bytes a character.");
    }

    [Fact]
    public void LongTextInAListSixtyFourDeep_IsNotCopiedAtEveryLevel()
    {
        var html = Repeat("<ul><li>", 64) + Repeat("word ", 40000);

        AssertMemoryIsAFewCopiesOfTheHtml(html);

        // The item is where it was: sixty-three levels in, after the indent of each.
        var read = EditorHtml.Read(html);
        Assert.Equal(63, Assert.Single(read).ListLevel);
        Assert.EndsWith("\n" + new string(' ', 2 * 63) + "- " + Repeat("word ", 39999) + "word", EditorMarkdown.Write(read), StringComparison.Ordinal);
    }

    [Fact]
    public void LongTextInACodeBlockInsideTwoHundredAndFiftyElements_IsNotCopiedAtEveryLevel()
    {
        var html = "<pre>" + Repeat("<span>", 250) + Repeat("word ", 40000) + Repeat("</span>", 250) + "</pre>";

        AssertMemoryIsAFewCopiesOfTheHtml(html);

        var read = EditorHtml.Read(html);
        Assert.True(Assert.Single(read).Pre);
        Assert.Equal(Repeat("word ", 40000), read[0].Text);
    }

    /// <summary>
    /// Exactly what Markdown writes for lists inside lists, which is what it wrote before each
    /// line was indented as it is made: an item of several lines, an item holding a list after
    /// its text, a numbered list whose marker is wider, and a second list in the same item
    /// (the list under an item with no text joins the item before it), which keeps a line of
    /// indent alone between the two. Every line after an item's first is indented by the width
    /// of each marker it is under.
    /// </summary>
    [Fact]
    public void WriteMarkdown_IndentsEachLineOfANestedList_ByEveryItemItIsIn()
    {
        var read = EditorHtml.Read(
            "<ul><li>one<br>more<ol><li>first<br>again<ul><li>deep<br>deeper</li><li>deep two</li></ul></li><li>second</li></ol></li>" +
            "<li><ul><li>under nothing</li></ul></li><li>last</li></ul><p>after</p>");

        Assert.Equal(
            "- one\n" +
            "  more\n" +
            "  1. first\n" +
            "     again\n" +
            "     - deep\n" +
            "       deeper\n" +
            "     - deep two\n" +
            "  2. second\n" +
            "  \n" +
            "  - under nothing\n" +
            "- last\n" +
            "\n" +
            "after",
            EditorMarkdown.Write(read));
    }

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
    [InlineData("tables nested 85 deep around links with long addresses, each its own")]
    [InlineData("tables nested 85 deep around small pictures with a width and a height")]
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
            // The addresses differ: pieces in a row that are the same in everything become one run, and one address.
            "tables nested 85 deep around links with long addresses, each its own" =>
                InTables(Fill(n => $"<a href=\"https://example.com/{n}/{new string('a', 2000)}\">x</a>", Megabyte - (85 * 33)), 85),
            // Thirty-two characters of HTML, written back as seventy-nine.
            "tables nested 85 deep around small pictures with a width and a height" => InTables(Repeat(SmallPicture, Megabyte / SmallPicture.Length), 85),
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

    private const string SmallPicture = "<img src=cid:a width=1 height=1>";

    private static string InTables(string content, int depth) =>
        Repeat("<table><tr><td>", depth) + content + Repeat("</td></tr></table>", depth);

    /// <summary>The pieces one after another, numbered from zero, until there are at least this many characters.</summary>
    private static string Fill(Func<int, string> piece, int length)
    {
        var sb = new StringBuilder(length + 4096);
        for (int n = 0; sb.Length < length; n++) sb.Append(piece(n));
        return sb.ToString();
    }

    /// <summary>
    /// Everything a read took: its text, the source and description of its pictures, and the
    /// address of each link. A link's address is counted once for each stretch of runs in a row
    /// that go to it, which is how many times it is written.
    /// </summary>
    private static long ContentOf(IEnumerable<RichParagraph> read)
    {
        long content = 0;
        foreach (var paragraph in read)
        {
            string? link = null;
            foreach (var run in paragraph.Runs)
            {
                content += run.Image is { } image ? (long)image.Src.Length + (image.Alt?.Length ?? 0) : run.Text.Length;
                if (run.Link is not null && !string.Equals(run.Link, link, StringComparison.Ordinal)) content += run.Link.Length;
                link = run.Link;
            }
        }
        return content;
    }

    /// <summary>
    /// A cell holds the text of the tables inside it, so the old path takes this megabyte
    /// eighty-five times. Here the first copy is always taken (the outermost cell's) and the
    /// further copies stop at seven times the length of the HTML: eight times in all.
    /// </summary>
    [Fact]
    public void TextInsideDeeplyNestedTables_IsTakenAtMostEightTimes_AndIsAllThereOnce()
    {
        var words = Repeat("word ", Megabyte / 5);
        var html = InTables(words, 85);

        var read = EditorHtml.Read(html);

        Assert.True(ContentOf(read) <= 8L * html.Length, $"{ContentOf(read)} characters from {html.Length}.");
        Assert.Equal(words, read[0].Text);
    }

    /// <summary>
    /// Tables nested a few deep around text, as layout tables are, are inside the limit: every
    /// level has all its text, exactly as it has from the old path, which is run on the same input.
    /// </summary>
    [StaFact]
    public void TextInsideTablesNestedFiveDeep_IsAllTakenAtEveryLevel_AsTheOldPathTakesIt()
    {
        var words = Repeat("word ", 20000);
        var html = InTables(words, 5);

        var read = EditorHtml.Read(html);

        Assert.Equal(5, read.Count);
        Assert.All(read, p => Assert.Equal(words, p.Text));
        var old = OldRead(html);
        AssertOldPathGives("5 cells, " + (5L * words.Length) + " characters", old.Count + " cells, " + old.Sum(p => (long)p.Text.Length) + " characters");
    }

    /// <summary>
    /// Ten deep around nothing but text is where the limit is first met: the old path, run
    /// here, copies the text into the cell at every one of the ten levels; the editor takes it
    /// whole into the outermost cell and stops the copies at eight times the HTML in all.
    /// </summary>
    [StaFact]
    public void TextInsideTablesNestedTenDeep_IsTakenTenTimesByTheOldPath_AndAtMostEightHere()
    {
        var words = Repeat("word ", 20000);
        var html = InTables(words, 10);

        var read = EditorHtml.Read(html);

        Assert.Equal(10, read.Count);
        Assert.Equal(words, read[0].Text);
        Assert.True(ContentOf(read) <= 8L * html.Length, $"{ContentOf(read)} characters from {html.Length}.");
        Assert.True(ContentOf(read) > 7L * words.Length, $"Only {ContentOf(read)} characters from {html.Length}: the copies stopped early.");
        var old = OldRead(html);
        AssertOldPathGives("10 cells, " + (10L * words.Length) + " characters", old.Count + " cells, " + old.Sum(p => (long)p.Text.Length) + " characters");
    }

    /// <summary>
    /// The first copy of a piece is never what is dropped. Two outer rows, each holding tables
    /// nested deep around its own text: the copies of the first row's text use up the whole
    /// limit, and the second row's text, and a word that appears once at its end, are still
    /// read, because a first copy is not counted against the limit.
    /// </summary>
    [Fact]
    public void TheCopiesOfOneRowsText_DoNotCostAnotherRowItsOwn()
    {
        var first = Repeat("first ", Megabyte / 12);
        var second = Repeat("second ", Megabyte / 14);
        var html = "<table><tr><td>" + InTables(first, 85) + "</td></tr><tr><td>" + InTables(second, 85) + "ONLYONCE</td></tr></table>";

        var read = EditorHtml.Read(html);

        Assert.True(ContentOf(read) <= 8L * html.Length, $"{ContentOf(read)} characters from {html.Length}.");
        Assert.Contains(read, p => p.Text == first);
        Assert.Contains(read, p => p.Text == second + "ONLYONCE");
    }

    /// <summary>
    /// The limit as it is stated where it is kept: whatever a table inside a table copies, the
    /// copies all together are held, and written in each of the three forms, in no more than
    /// seven times the length of the HTML beyond what the same content is in one table, plus
    /// the rows and cells themselves. Every kind of piece is here, counted as what it is
    /// written as: text in every format, line breaks, pictures with and without a size, the
    /// description left by a picture that was refused, links, the address an empty link shows,
    /// and a link's address again for each line break inside it. Nothing in these pieces needs
    /// escaping in any form, so what is written can be compared with what was counted.
    ///
    /// <para>The pieces of a shape differ from one another where they would otherwise be read
    /// as one: pieces in a row that are the same in everything become one run with one
    /// address, which is written once and shows nothing of what a copy costs. Before every
    /// piece was counted in one place as what it is written as, a link's address was not
    /// counted at all, and a picture's size and a run's formatting were not. The last five
    /// shapes here are the ones that shows on: the links with long addresses were copied into
    /// every one of the cells, addresses and all, without reaching the limit.</para>
    /// </summary>
    [Theory]
    [InlineData("empty links with long addresses")]
    [InlineData("pictures with long sources and descriptions")]
    [InlineData("refused pictures with long descriptions")]
    [InlineData("links with long addresses, each its own")]
    [InlineData("empty links with long addresses, each its own")]
    [InlineData("small pictures with a width and a height")]
    [InlineData("links holding line breaks, each with its own address")]
    [InlineData("a letter in every format, then a letter in none")]
    public void WhatDeepTablesCopy_IsHeldAndWrittenInSevenTimesTheHtml(string shape)
    {
        Func<int, string> piece = shape switch
        {
            "empty links with long addresses" => _ => "<a href=\"https://example.com/" + new string('a', 200) + "\"></a>",
            "pictures with long sources and descriptions" => _ => "<img src=\"cid:" + new string('p', 100) + "\" alt=\"" + new string('d', 100) + "\">",
            "refused pictures with long descriptions" => _ => "<img src=\"file:///x\" alt=\"" + new string('d', 200) + "\">",
            "links with long addresses, each its own" => n => $"<a href=\"https://example.com/{n}/{new string('a', 2000)}\">x</a>",
            "empty links with long addresses, each its own" => n => $"<a href=\"https://example.com/{n}/{new string('a', 200)}\"></a>",
            "small pictures with a width and a height" => _ => SmallPicture,
            "links holding line breaks, each with its own address" => n => $"<a href=\"https://example.com/{n}/{new string('a', 500)}\">a<br>b<br>c</a>",
            "a letter in every format, then a letter in none" => _ => "<b><i><u><s><code>a</code></s></u></i></b>x",
            _ => throw new ArgumentOutOfRangeException(nameof(shape), shape, "No such shape."),
        };
        const string Tail = "<table><tr><td>TAIL</td></tr></table>";
        // Eighty tables and not eighty-five: the formatting elements inside the innermost cell
        // have to be within the depth at which elements are still read as elements (256).
        const int Depth = 80;
        var content = Fill(piece, Megabyte);
        var html = InTables(content, Depth) + Tail;
        long copies = 7L * html.Length;
        const int RowsAndCells = 4096; // seventy-nine more rows of one cell, in the form that writes most for one

        var read = EditorHtml.Read(html);
        var inOneTable = EditorHtml.Read(InTables(content, 1) + Tail);

        // A cell for each of the eighty tables, and the table after.
        Assert.Equal(Depth + 1, read.Count);
        Assert.Equal(2, inOneTable.Count);
        // The outermost cell has every piece, as it has with no table inside it: no first copy was dropped.
        Assert.True(Runs([inOneTable[0]]) == Runs([read[0]]), "The outermost cell is not what the same content is in one table.");
        Assert.Equal("TAIL", read[^1].Text);

        long held = ContentOf(read) - ContentOf(inOneTable);
        Assert.True(held <= copies, $"The copies hold {held} characters from {html.Length}: {(double)held / html.Length:F2} times.");
        AssertCopiesWritten("HTML", EditorHtml.Write(read), EditorHtml.Write(inOneTable));
        AssertCopiesWritten("Markdown", EditorMarkdown.Write(read), EditorMarkdown.Write(inOneTable));
        AssertCopiesWritten("Plain text", EditorPlainText.Write(read), EditorPlainText.Write(inOneTable));

        void AssertCopiesWritten(string form, string written, string writtenInOneTable)
        {
            long more = written.Length - writtenInOneTable.Length;
            Assert.True(more <= copies + RowsAndCells,
                $"{form}: the copies are written in {more} characters from {html.Length}: {(double)more / html.Length:F2} times.");
        }
    }

    /// <summary>
    /// A link whose address there is no room for keeps its text. Ten tables around one link
    /// with a very long address: the outermost cell and the seven copies there is room for
    /// have the link, and the two copies after them have its text with no address.
    /// </summary>
    [Fact]
    public void ALinkCopiedPastTheLimit_KeepsItsTextAndLosesItsAddress()
    {
        var address = "https://example.com/" + new string('a', 70000);
        var html = InTables("<a href=\"" + address + "\">text</a>", 10);

        var read = EditorHtml.Read(html);

        Assert.Equal(10, read.Count);
        Assert.All(read, p => Assert.Equal("text", p.Text));
        Assert.Equal(
            "link link link link link link link link text text",
            string.Join(" ", read.Select(p => Assert.Single(p.Runs).Link is null ? "text" : "link")));
        Assert.All(read.Take(8), p => Assert.Equal(address, p.Runs[0].Link));
    }

    /// <summary>
    /// The old path reads this three hundred quotes deep, writes the line with three hundred
    /// marks and the HTML with three hundred quotes; it is run here to show so.
    /// </summary>
    [StaFact]
    public void AQuoteDeeperThanTheLimit_IsReadAndWrittenAtTheLimit()
    {
        var html = Repeat("<blockquote>", 300) + "<p>deep</p>";

        var read = EditorHtml.Read(html);

        Assert.Equal(EditorDocument.MaxQuoteDepth, Assert.Single(read).QuoteDepth);
        Assert.Equal(Repeat("> ", EditorDocument.MaxQuoteDepth) + "deep", EditorPlainText.Write(read));
        Assert.Equal(Repeat("> ", EditorDocument.MaxQuoteDepth) + "deep", EditorMarkdown.Write(read));
        Assert.Equal(EditorDocument.MaxQuoteDepth, Count(EditorHtml.Write(read), "<blockquote>"));
        var old = OldRead(html);
        AssertOldPathGives("300", Assert.Single(old).QuoteDepth.ToString(System.Globalization.CultureInfo.InvariantCulture));
        AssertOldPathGives(Repeat("> ", 300) + "deep", OldPlainText(old));
        AssertOldPathGives(Repeat("> ", 300) + "deep", OldMarkdown(old));
        AssertOldPathGives("300", Count(OldHtml(old), "<blockquote>").ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// Twenty thousand one-line paragraphs fifty quotes deep would have a million levels written
    /// in front of them. In Markdown and plain text the first ten thousand use up the half
    /// million a body is allowed, and keep their depth; the rest are written with none. HTML
    /// writes an element where a quote starts and ends, not a mark on every line, and keeps
    /// every paragraph in its quote. The old path has no such limit.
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
        Assert.EndsWith("<p>line 19999</p>\n" + Repeat("</blockquote>\n", 49) + "</blockquote>", html, StringComparison.Ordinal);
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

    // ───────────────────────────── one bound on what is read ───────────────────

    // The limits above each hold one construct. These are for the bound that holds whatever
    // the construct is: every piece is charged, where the reader adds it, as what it is
    // written as, against one allowance for the whole read (ReadBudget in EditorHtml). The
    // two inputs here have nothing to do with tables inside tables, and before that bound
    // each was written in thousands of megabytes: a link's address was written again after
    // every line break inside the link, and Markdown filled every table row out to the
    // widest. The old path has no limit on either, and is not run on them.

    /// <summary>An unclosed link with a long address around lines of one letter.</summary>
    private static string LinkAroundLines(int addressLength, int lines) =>
        "<a href=\"https://x/" + new string('x', addressLength) + "\">" + Repeat("a<br>", lines);

    /// <summary>A table whose first row has many empty cells, above rows of one cell.</summary>
    private static string WideRowAboveShortRows(int cells, int rows) =>
        "<table><tr>" + Repeat("<td></td>", cells) + "</tr>" + Repeat("<tr><td>r</td></tr>", rows) + "</table>";

    /// <summary>
    /// Two bytes a character, and each character written is copied several times on its way
    /// (a builder, the string made of it, and for plain text the HTML it is made from).
    /// </summary>
    private const int MostBytesAskedForPerCharacterWritten = 32;

    /// <summary>
    /// Reads the HTML and writes it all three ways, and holds each form to the bound as
    /// EditorHtml states it (MostWritten: 64 times the HTML and 16,000,000 more), and the
    /// memory asked for to what writing that much takes.
    /// </summary>
    private static (List<RichParagraph> Read, EditorHtml.ReadCharge Charge, string Markdown) ReadAndWriteWithinTheBound(string html)
    {
        long most = EditorHtml.MostWritten(html.Length);
        Assert.Equal((64L * html.Length) + 16_000_000, most);
        long before = GC.GetAllocatedBytesForCurrentThread();

        var read = EditorHtml.Read(html, out var charge);
        long htmlWritten = EditorHtml.Write(read).Length;
        var markdown = EditorMarkdown.Write(read);
        long plainWritten = EditorPlainText.Write(read).Length;

        long asked = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(htmlWritten <= most, $"The HTML written is {htmlWritten} characters from {html.Length}; the bound is {most}.");
        Assert.True(markdown.Length <= most, $"The Markdown written is {markdown.Length} characters from {html.Length}; the bound is {most}.");
        Assert.True(plainWritten <= most, $"The plain text written is {plainWritten} characters from {html.Length}; the bound is {most}.");
        Assert.True(asked <= MostBytesAskedForPerCharacterWritten * most,
            $"{html.Length} characters asked for {asked} bytes: {(double)asked / most:F1} for each character of the bound.");
        Assert.True(charge.Charged <= charge.Allowance, $"Charged {charge.Charged} of an allowance of {charge.Allowance}.");
        Assert.Equal(EditorHtml.AllowanceForAnyHtml + ((long)EditorHtml.AllowanceForEachCharacter * html.Length), charge.Allowance);
        return (read, charge, markdown);
    }

    /// <summary>
    /// About a megabyte: an address of half a million characters around a hundred thousand
    /// lines. Written with the address on every line it is fifty thousand megabytes in each
    /// form. Here the address is on the lines the allowance has room for, and every line is
    /// still there: no word is left out, only the address.
    /// </summary>
    [Fact]
    public void AMegabyteOfLinesInsideALinkWithALongAddress_IsWrittenWithinTheBound_AndKeepsEveryLine()
    {
        const int Lines = 100_000;
        var html = LinkAroundLines(500_000, Lines);
        Assert.InRange(html.Length, 1_000_000, Megabyte);

        var (read, charge, _) = ReadAndWriteWithinTheBound(html);

        Assert.True(charge.Refused > 0, "Nothing was refused: the input did not reach the allowance.");
        var runs = Assert.Single(read).Runs;
        // Every line's letter is there, in order, with nothing else but the line breaks.
        Assert.Equal(new string('a', Lines), string.Concat(runs.Select(r => r.Text)).Replace("\v", string.Empty, StringComparison.Ordinal));
        Assert.Equal(Lines, runs.Count(r => r.Text == "a"));
        // The first lines have the address, and after the first line without it none has.
        int linked = runs.Count(r => r.Link is not null);
        Assert.InRange(linked, 1, Lines - 1);
        Assert.All(runs.Where(r => r.Text == "a").Take(linked), r => Assert.Equal(500_010, r.Link?.Length));
        Assert.All(runs.Where(r => r.Text == "a").Skip(linked), r => Assert.Null(r.Link));
        Assert.True((long)linked * 500_010 <= charge.Allowance, $"{linked} lines have the address; the allowance is {charge.Allowance}.");
        // In plain text too: a line for each, the linked ones with the address after the letter.
        var plain = EditorPlainText.Write(read).Split('\n');
        Assert.Equal(Lines, plain.Count(line => line.StartsWith('a')));
        Assert.Equal(Lines - linked, plain.Count(line => line == "a"));
    }

    /// <summary>
    /// Under a megabyte: one row of fifty thousand empty cells above twenty-five thousand rows
    /// of one cell. Markdown filled every row out to fifty thousand cells: nearly four
    /// thousand megabytes. Here the first row and the row of dashes are that wide, and each
    /// row after is written with the cell it has. Nothing is refused by the reader: this
    /// limit is the Markdown writer's own (MaxTablePaddingWritten).
    /// </summary>
    [Fact]
    public void AMegabyteOfOneWideRowAboveShortRows_IsWrittenWithinTheBound_EachRowWithItsOwnCells()
    {
        var html = WideRowAboveShortRows(50_000, 25_000);
        Assert.InRange(html.Length, 900_000, Megabyte);

        var (read, charge, markdown) = ReadAndWriteWithinTheBound(html);

        Assert.Equal(0, charge.Refused);
        Assert.Equal(75_000, read.Count);
        var lines = markdown.Split('\n');
        Assert.Equal(25_002, lines.Length);
        Assert.Equal("| " + Repeat(" | ", 49_999) + " |", lines[0]);
        Assert.Equal("| ---" + Repeat(" | ---", 49_999) + " |", lines[1]);
        Assert.All(lines.Skip(2), line => Assert.Equal("| r |", line));
        Assert.True(markdown.Length <= 2L * html.Length, $"The Markdown written is {markdown.Length} characters from {html.Length}.");
    }

    /// <summary>The address is written for no more lines than the allowance has room for, so the work does not grow with lines times address.</summary>
    [Fact]
    public void LinesInsideALinkWithALongAddress_TakeWorkInLineWithTheirSize() =>
        AssertStepsGrowInLineWithSize(n => LinkAroundLines(5 * n, n), 12_500);

    /// <summary>Counting a step for each cell written, filling every row out to the widest would count sixteen times the steps.</summary>
    [Fact]
    public void OneWideRowAboveShortRows_TakesWorkInLineWithItsSize() =>
        AssertStepsGrowInLineWithSize(n => WideRowAboveShortRows(2 * n, n), 6_250);

    [Fact]
    public void LinesInsideALinkWithALongAddress_TakeMemoryInLineWithTheirSize() =>
        AssertMemoryGrowsInLineWithSize(n => LinkAroundLines(5 * n, n), 10_000);

    [Fact]
    public void OneWideRowAboveShortRows_TakesMemoryInLineWithItsSize() =>
        AssertMemoryGrowsInLineWithSize(n => WideRowAboveShortRows(2 * n, n), 6_250);

    // What a piece there is no room for becomes, exactly. The allowance of a real read is
    // never under four million, so each of these gives the read a small one, enough for the
    // pieces before the one it is about. Every one shows the same HTML read with room, which
    // is what the old path gives too.

    /// <summary>
    /// A link's address is charged when the link starts and again at each line break inside
    /// it, since that is how many times it is written. With no room to write it again, the
    /// lines the link has keep the address and the rest of what is inside it is text.
    /// </summary>
    [Fact]
    public void ALinkWithNoRoomToBeWrittenAgainAfterALineBreak_KeepsItsAddressOnTheLinesBefore()
    {
        const string Html = "<p><a href=\"https://example.com/0123456789\">one<br>two<br>three</a> after</p>";

        // The address and its anchor are 46, a line break 17, a word its length and 16:
        // 46 + 19, then 46 + 17 + 19 for the second line, is 147. The third line's 46 does not fit.
        var read = EditorHtml.Read(Html, out var charge, allowance: 150);

        Assert.Equal(147, charge.Charged);
        Assert.True(charge.Refused > 0);
        Assert.Equal("\"one\" -> https://example.com/0123456789 | \"\v\" | \"two\" -> https://example.com/0123456789 | \"\v\" | \"three after\"", Runs(read));
        Assert.Equal(
            "<p><a href=\"https://example.com/0123456789\">one</a><br />\n<a href=\"https://example.com/0123456789\">two</a><br />\nthree after</p>",
            EditorHtml.Write(read));
        Assert.Equal("[one](https://example.com/0123456789)\n[two](https://example.com/0123456789)\nthree after", EditorMarkdown.Write(read));
        Assert.Equal("one (https://example.com/0123456789)\ntwo (https://example.com/0123456789)\nthree after", EditorPlainText.Write(read));

        var withRoom = EditorHtml.Read(Html, out var whole);
        Assert.Equal(0, whole.Refused);
        Assert.Equal(
            "<p><a href=\"https://example.com/0123456789\">one</a><br />\n<a href=\"https://example.com/0123456789\">two</a><br />\n<a href=\"https://example.com/0123456789\">three</a> after</p>",
            EditorHtml.Write(withRoom));
    }

    /// <summary>A link there is no room for when it starts keeps its text and has no address. The full stop after it, which is small, still fits.</summary>
    [Fact]
    public void ALinkWithNoRoomForItsAddress_KeepsItsText()
    {
        const string Html = "<p>See <a href=\"https://example.com/0123456789\">the site</a>.</p>";

        var read = EditorHtml.Read(Html, out var charge, allowance: 40);

        Assert.Equal(20 + 17, charge.Charged);
        Assert.True(charge.Refused > 0);
        Assert.Equal("\"See the site.\"", Runs(read));
        Assert.Equal("<p>See the site.</p>", EditorHtml.Write(read));
        Assert.Equal("<p>See <a href=\"https://example.com/0123456789\">the site</a>.</p>", EditorHtml.Write(EditorHtml.Read(Html)));
    }

    /// <summary>
    /// A picture there is no room for becomes its description in brackets, as a picture whose
    /// source is refused does; a decorative one, which has none, leaves nothing.
    /// </summary>
    [Fact]
    public void APictureWithNoRoom_BecomesItsDescription()
    {
        const string Html = "<p>Before <img src=\"cid:chart\" alt=\"Sales chart\"> <img src=\"cid:deco\" alt=\"\"> after</p>";

        var read = EditorHtml.Read(Html, out var charge, allowance: 40);

        Assert.True(charge.Refused > 0);
        Assert.Equal("\"Before [Sales chart]  after\"", Runs(read));
        Assert.Equal("<p>Before [Sales chart]  after</p>", EditorHtml.Write(read));
        Assert.Equal(
            "<p>Before <img src=\"cid:chart\" alt=\"Sales chart\" /> <img src=\"cid:deco\" alt=\"\" /> after</p>",
            EditorHtml.Write(EditorHtml.Read(Html)));
    }

    /// <summary>Text there is no room for loses its formatting and stays where it was, with every character.</summary>
    [Fact]
    public void FormattedTextWithNoRoom_KeepsItsWordsAndLosesItsFormatting()
    {
        const string Html = "<p><b>bold</b> <i>italic</i> <u>under</u> plain</p>";

        // Bold is 4 and 17, the space 1 and 16, italic 6 and 16: 60. The underlined word does not fit.
        var read = EditorHtml.Read(Html, out var charge, allowance: 60);

        Assert.Equal(60, charge.Charged);
        Assert.True(charge.Refused > 0);
        Assert.Equal("bold italic under plain", Assert.Single(read).Text);
        Assert.Equal("<p><strong>bold</strong> <em>italic</em> under plain</p>", EditorHtml.Write(read));
        Assert.Equal("**bold** *italic* under plain", EditorMarkdown.Write(read));
        Assert.Equal("<p><strong>bold</strong> <em>italic</em> <u>under</u> plain</p>", EditorHtml.Write(EditorHtml.Read(Html)));
    }

    /// <summary>A table with rows of different widths is written as it always was: every row as wide as the widest.</summary>
    [Fact]
    public void WriteMarkdown_FillsOutTheShortRowsOfATable()
    {
        var read = EditorHtml.Read("<table><tr><td>1</td><td>2</td><td>3</td></tr><tr><td>only one</td></tr><tr><td>a</td><td>b</td></tr></table>");

        Assert.Equal("| 1 | 2 | 3 |\n| --- | --- | --- |\n| only one |  |  |\n| a | b |  |", EditorMarkdown.Write(read));
    }

    /// <summary>
    /// A body may have a hundred thousand empty cells written to fill out short rows. A
    /// table that needs exactly that many is filled out; one that needs more has its first
    /// row and its row of dashes at full width and each row after with the cells it has. The
    /// old path, run here, fills out every row of both.
    /// </summary>
    [StaFact]
    public void WriteMarkdown_FillsOutShortRowsOnlyWhileTheBodyHasAllowanceForIt()
    {
        Assert.Equal(100_000, EditorDocument.MaxTablePaddingWritten);
        static string Table(int shortRows) =>
            "<table><tr>" + Repeat("<td>h</td>", 1001) + "</tr>" + Repeat("<tr><td>x</td></tr>", shortRows) + "</table>";
        var header = "| h" + Repeat(" | h", 1000) + " |";
        var dashes = "| ---" + Repeat(" | ---", 1000) + " |";
        var filledOut = "| x" + Repeat(" | ", 1000) + " |";

        var atTheAllowance = EditorMarkdown.Write(EditorHtml.Read(Table(100))).Split('\n');
        var pastIt = EditorMarkdown.Write(EditorHtml.Read(Table(101))).Split('\n');

        Assert.Equal(102, atTheAllowance.Length);
        Assert.Equal(header, atTheAllowance[0]);
        Assert.Equal(dashes, atTheAllowance[1]);
        Assert.All(atTheAllowance.Skip(2), line => Assert.Equal(filledOut, line));
        Assert.Equal(103, pastIt.Length);
        Assert.Equal(header, pastIt[0]);
        Assert.Equal(dashes, pastIt[1]);
        Assert.All(pastIt.Skip(2), line => Assert.Equal("| x |", line));
        var old = OldMarkdown(OldRead(Table(101))).Split('\n');
        AssertOldPathGives(filledOut, old.Last(line => line.Length > 0));
    }

    /// <summary>The allowance is one for the whole body: the first table uses sixty thousand of it, and the second, which needs as many, has too little left.</summary>
    [Fact]
    public void WriteMarkdown_CountsTheEmptyCellsOfEveryTableInTheBodyTogether()
    {
        var table = "<table><tr>" + Repeat("<td>h</td>", 1001) + "</tr>" + Repeat("<tr><td>x</td></tr>", 60) + "</table>";

        var lines = EditorMarkdown.Write(EditorHtml.Read(table + table)).Split('\n');

        // Each table is its first row, its dashes and sixty rows, and a blank line is between them.
        Assert.Equal(62 + 1 + 62, lines.Length);
        Assert.All(lines.Skip(2).Take(60), line => Assert.Equal("| x" + Repeat(" | ", 1000) + " |", line));
        Assert.Equal(string.Empty, lines[62]);
        Assert.All(lines.Skip(65), line => Assert.Equal("| x |", line));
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

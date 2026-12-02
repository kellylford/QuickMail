using System;
using System.Collections.Generic;
using System.Linq;
using QuickMail.Services;

using TheIdeaPlace.Editor;

namespace QuickMail.Tests;

/// <summary>
/// Plain text on its way out of the editor (#1124): as HTML (<see cref="EditorPlainText.ToHtml"/>,
/// which <c>EditorControl.GetHtml</c> uses while the Plain Text form is showing) and with its
/// line ends made one kind (<see cref="EditorPlainText.WithLineFeeds"/>, which
/// <c>GetMarkdown</c> and <c>GetPlainText</c> use).
///
/// <para>There is one reader of a plain body going to HTML. QuickMail's message window
/// (<see cref="MarkdownService.PlainTextToHtml"/>) had the rule first and the editor had a copy
/// held equal to it; now the message window calls the editor's. What it gives for each sample
/// is written out here, so a change to the rule shows as a change to mail; nothing needs a
/// window.</para>
/// </summary>
public class EditorPlainTextHtmlTests
{
    private const string Empty = "<p><br /></p>\n";
    private const string Quote = "<blockquote>\n";
    private const string EndQuote = "</blockquote>\n";

    private static string Times(string text, int count) => string.Concat(Enumerable.Repeat(text, count));

    /// <summary>Each sample, and its HTML with quote marks read.</summary>
    private static readonly (string Name, string Text, string Html)[] Corpus =
    [
        ("empty", "", ""),
        ("one line", "one line", "<p>one line</p>\n"),
        ("two lines", "one\ntwo", "<p>one</p>\n<p>two</p>\n"),
        ("a blank line between", "one\n\ntwo", "<p>one</p>\n" + Empty + "<p>two</p>\n"),
        ("three blank lines between", "one\n\n\n\ntwo", "<p>one</p>\n" + Empty + Empty + Empty + "<p>two</p>\n"),
        ("leading blank lines", "\n\none", Empty + Empty + "<p>one</p>\n"),
        ("trailing blank lines", "one\n\n", "<p>one</p>\n" + Empty + Empty),
        ("only a line end", "\n", Empty + Empty),
        ("only blank lines", "\n\n\n", Empty + Empty + Empty + Empty),
        ("a quote", "> quoted", Quote + "<p>quoted</p>\n" + EndQuote),
        ("a quote with no space after the mark", ">quoted", Quote + "<p>quoted</p>\n" + EndQuote),
        ("quotes at two, three and four levels", "> one\n> > two\n> > > three\n> > > > four",
            Quote + "<p>one</p>\n" + Quote + "<p>two</p>\n" + Quote + "<p>three</p>\n" + Quote + "<p>four</p>\n" + EndQuote + EndQuote + EndQuote + EndQuote),
        ("quote marks run together", ">>two\n>>>three\n>>>>four",
            Quote + Quote + "<p>two</p>\n" + Quote + "<p>three</p>\n" + Quote + "<p>four</p>\n" + EndQuote + EndQuote + EndQuote + EndQuote),
        ("quote marks run together, then a space", ">> two\n>>> three",
            Quote + Quote + "<p>two</p>\n" + Quote + "<p>three</p>\n" + EndQuote + EndQuote + EndQuote),
        ("a mark with two spaces after it", ">  two spaces", Quote + "<p> two spaces</p>\n" + EndQuote),
        ("a space before the mark", " > not a quote", "<p> &gt; not a quote</p>\n"),
        ("plain lines around a quote", "before\n> quoted\n> more\nafter",
            "<p>before</p>\n" + Quote + "<p>quoted</p>\n<p>more</p>\n" + EndQuote + "<p>after</p>\n"),
        ("quote, plain, quote", "> one\nplain\n> two",
            Quote + "<p>one</p>\n" + EndQuote + "<p>plain</p>\n" + Quote + "<p>two</p>\n" + EndQuote),
        ("a quote ending the text", "plain\n> last", "<p>plain</p>\n" + Quote + "<p>last</p>\n" + EndQuote),
        ("a quote starting the text", "> first\nplain", Quote + "<p>first</p>\n" + EndQuote + "<p>plain</p>\n"),
        ("a blank line inside a quote", "> one\n\n> two",
            Quote + "<p>one</p>\n" + EndQuote + Empty + Quote + "<p>two</p>\n" + EndQuote),
        ("a bare mark inside a quote", "> one\n>\n> two", Quote + "<p>one</p>\n" + Empty + "<p>two</p>\n" + EndQuote),
        ("a bare mark alone", ">", Quote + Empty + EndQuote),
        ("a deeper quote straight after plain text", "plain\n> > > deep\nplain again",
            "<p>plain</p>\n" + Quote + Quote + Quote + "<p>deep</p>\n" + EndQuote + EndQuote + EndQuote + "<p>plain again</p>\n"),
        ("depth going down by two", "> > > deep\n> shallow",
            Quote + Quote + Quote + "<p>deep</p>\n" + EndQuote + EndQuote + "<p>shallow</p>\n" + EndQuote),
        ("a quote of blank and marked lines", ">\n>\n> text\n>", Quote + Empty + Empty + "<p>text</p>\n" + Empty + EndQuote),
        ("lines of only spaces", "one\n   \ntwo\n ", "<p>one</p>\n<p>   </p>\n<p>two</p>\n<p> </p>\n"),
        ("a quoted line of only spaces", ">    \n> text", Quote + "<p>   </p>\n<p>text</p>\n" + EndQuote),
        ("tabs", "\tindented\tcolumns\n>\tquoted tab",
            "<p>\tindented\tcolumns</p>\n" + Quote + "<p>\tquoted tab</p>\n" + EndQuote),
        ("Windows line ends", "one\r\ntwo\r\n\r\nthree\r\n", "<p>one</p>\n<p>two</p>\n" + Empty + "<p>three</p>\n" + Empty),
        ("Windows line ends in a quote", "> one\r\n> two\r\nplain\r\n",
            Quote + "<p>one</p>\n<p>two</p>\n" + EndQuote + "<p>plain</p>\n" + Empty),
        ("carriage returns on their own", "one\rtwo\r\rthree", "<p>one\rtwo\r\rthree</p>\n"),
        ("a carriage return on its own in a quote", "> one\r> two", Quote + "<p>one\r&gt; two</p>\n" + EndQuote),
        ("mixed line ends", "one\r\ntwo\nthree\rfour", "<p>one</p>\n<p>two</p>\n<p>three\rfour</p>\n"),
        ("characters that need escaping", "Fish & chips <b> > \"quoted\" 'single' &amp; \u00A9 \u00A0 \U0001F600",
            "<p>Fish &amp; chips &lt;b&gt; &gt; &quot;quoted&quot; &#39;single&#39; &amp;amp; &#169; &#160; &#128512;</p>\n"),
        ("a greater-than sign inside a line", "1 > 0 and a -> b", "<p>1 &gt; 0 and a -&gt; b</p>\n"),
        ("escaping inside a quote", "> <script>alert(1)</script> & more",
            Quote + "<p>&lt;script&gt;alert(1)&lt;/script&gt; &amp; more</p>\n" + EndQuote),
        ("markdown characters", "# not a heading\n- not a list\n**not bold**",
            "<p># not a heading</p>\n<p>- not a list</p>\n<p>**not bold**</p>\n"),
        ("a very long line", new string('x', 20000) + " end", "<p>" + new string('x', 20000) + " end</p>\n"),
        ("a very long quoted line", "> " + new string('y', 20000), Quote + "<p>" + new string('y', 20000) + "</p>\n" + EndQuote),
        ("many levels", new string('>', 40) + " forty deep", Times(Quote, 40) + "<p>forty deep</p>\n" + Times(EndQuote, 40)),
        ("a reply", "Thanks, that works.\n\nOn Monday, Ava wrote:\n> Can we meet?\n>\n> On Friday, Sam wrote:\n> > Here is the plan.\n> >\n> > Sam\n>\n> Ava\n\n-- \nSam",
            "<p>Thanks, that works.</p>\n" + Empty + "<p>On Monday, Ava wrote:</p>\n"
            + Quote + "<p>Can we meet?</p>\n" + Empty + "<p>On Friday, Sam wrote:</p>\n"
            + Quote + "<p>Here is the plan.</p>\n" + Empty + "<p>Sam</p>\n" + EndQuote
            + Empty + "<p>Ava</p>\n" + EndQuote
            + Empty + "<p>-- </p>\n<p>Sam</p>\n"),
    ];

    public static TheoryData<string> Samples() => new(Corpus.Select(s => s.Name));

    private static string TextOf(string sample) => Corpus.Single(s => s.Name == sample).Text;

    private static string Visible(string text) =>
        text.Replace("\r", "\\r", StringComparison.Ordinal).Replace("\n", "\\n\n", StringComparison.Ordinal);

    [Fact]
    public void TheCorpusHasNoNameTwice() =>
        Assert.Equal(Corpus.Length, Corpus.Select(s => s.Name).Distinct().Count());

    /// <summary>
    /// With quote marks read: a paragraph for each line, a quote for each level of marks, and
    /// exactly this HTML. The message window's entry point gives the same, being the same reader.
    /// </summary>
    [Theory]
    [MemberData(nameof(Samples))]
    public void ToHtml_WithQuoteMarks_IsExactlyThis(string sample)
    {
        var (_, text, expected) = Corpus.Single(s => s.Name == sample);

        var actual = EditorPlainText.ToHtml(text, quoteMarks: true);
        var fromTheMessageWindow = new MarkdownService().PlainTextToHtml(text);

        Assert.True(string.Equals(expected, actual, StringComparison.Ordinal),
            $"Sample \"{sample}\".\n--- expected ---\n{Visible(expected)}\n--- the editor ---\n{Visible(actual)}\n");
        Assert.True(string.Equals(expected, fromTheMessageWindow, StringComparison.Ordinal),
            $"Sample \"{sample}\".\n--- expected ---\n{Visible(expected)}\n--- the message window ---\n{Visible(fromTheMessageWindow)}\n");
    }

    /// <summary>
    /// Without quote marks read: the same rule with the marks left as text. For text holding no
    /// line that begins with a mark that is the HTML with quote marks read, too.
    /// </summary>
    [Theory]
    [MemberData(nameof(Samples))]
    public void ToHtml_WithoutQuoteMarks_IsAParagraphForEachLine(string sample)
    {
        var text = TextOf(sample);
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

        var html = EditorPlainText.ToHtml(text, quoteMarks: false);

        if (text.Length == 0)
        {
            Assert.Equal(string.Empty, html);
            return;
        }
        Assert.DoesNotContain("<blockquote>", html, StringComparison.Ordinal);
        Assert.Equal(lines.Length, html.Split('\n').Length - 1); // every paragraph is followed by a line end
        Assert.Equal(
            string.Concat(lines.Select(line => (line.Length == 0 ? "<p><br /></p>" : "<p>" + System.Net.WebUtility.HtmlEncode(line) + "</p>") + "\n")),
            html);
        if (!lines.Any(line => line.StartsWith('>')))
            Assert.Equal(Corpus.Single(s => s.Name == sample).Html, html);
    }

    [Fact]
    public void ToHtml_OfNull_IsEmpty()
    {
        Assert.Equal(string.Empty, EditorPlainText.ToHtml(null, quoteMarks: true));
        Assert.Equal(string.Empty, EditorPlainText.ToHtml(null, quoteMarks: false));
    }

    /// <summary>The two rules side by side, on one body, so what the setting changes is in one place to read.</summary>
    [Fact]
    public void ToHtml_ReadsQuoteMarksOnlyWhenAsked()
    {
        const string Text = "plain\n> quoted\n>> deeper\n> back\nafter";

        Assert.Equal(
            "<p>plain</p>\n<blockquote>\n<p>quoted</p>\n<blockquote>\n<p>deeper</p>\n</blockquote>\n<p>back</p>\n</blockquote>\n<p>after</p>\n",
            EditorPlainText.ToHtml(Text, quoteMarks: true));
        Assert.Equal(
            "<p>plain</p>\n<p>&gt; quoted</p>\n<p>&gt;&gt; deeper</p>\n<p>&gt; back</p>\n<p>after</p>\n",
            EditorPlainText.ToHtml(Text, quoteMarks: false));
    }

    // GetMarkdown and GetPlainText promise lines ended by a line feed alone in every form. The
    // plain editor hands its text back with a carriage return and a line feed, and the keyboard
    // tests cannot see the difference (Editor Test shows any line end the same way in its
    // one-line status box), so the promise is kept by this method and tested here.

    [Theory]
    [InlineData("", "")]
    [InlineData("one line", "one line")]
    [InlineData("one\ntwo", "one\ntwo")]
    [InlineData("one\r\ntwo", "one\ntwo")]
    [InlineData("one\r\ntwo\r\n", "one\ntwo\n")]
    [InlineData("one\r\n\r\ntwo", "one\n\ntwo")]
    [InlineData("one\rtwo", "one\ntwo")]
    [InlineData("one\r\rtwo", "one\n\ntwo")]
    [InlineData("one\r\ntwo\nthree\rfour", "one\ntwo\nthree\nfour")]
    [InlineData("\r\n", "\n")]
    [InlineData("\r", "\n")]
    [InlineData("\n\r", "\n\n")]
    [InlineData("tab\tand space ", "tab\tand space ")]
    public void WithLineFeeds_EndsEveryLineWithALineFeedAlone(string text, string expected)
    {
        var result = EditorPlainText.WithLineFeeds(text);

        Assert.Equal(expected, result);
        Assert.DoesNotContain('\r', result);
    }

    [Fact]
    public void WithLineFeeds_OfNull_IsEmpty() => Assert.Equal(string.Empty, EditorPlainText.WithLineFeeds(null));
}

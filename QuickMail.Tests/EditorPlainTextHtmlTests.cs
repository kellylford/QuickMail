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
/// <para>The HTML rule is the one QuickMail's message window has always had for a plain body
/// (<see cref="MarkdownService.PlainTextToHtml"/>). The editor's copy is held equal to it here,
/// sample for sample, so the two cannot drift apart; nothing needs a window.</para>
/// </summary>
public class EditorPlainTextHtmlTests
{
    private static readonly (string Name, string Text)[] Corpus =
    [
        ("empty", ""),
        ("one line", "one line"),
        ("two lines", "one\ntwo"),
        ("a blank line between", "one\n\ntwo"),
        ("three blank lines between", "one\n\n\n\ntwo"),
        ("leading blank lines", "\n\none"),
        ("trailing blank lines", "one\n\n"),
        ("only a line end", "\n"),
        ("only blank lines", "\n\n\n"),
        ("a quote", "> quoted"),
        ("a quote with no space after the mark", ">quoted"),
        ("quotes at two, three and four levels", "> one\n> > two\n> > > three\n> > > > four"),
        ("quote marks run together", ">>two\n>>>three\n>>>>four"),
        ("quote marks run together, then a space", ">> two\n>>> three"),
        ("a mark with two spaces after it", ">  two spaces"),
        ("a space before the mark", " > not a quote"),
        ("plain lines around a quote", "before\n> quoted\n> more\nafter"),
        ("quote, plain, quote", "> one\nplain\n> two"),
        ("a quote ending the text", "plain\n> last"),
        ("a quote starting the text", "> first\nplain"),
        ("a blank line inside a quote", "> one\n\n> two"),
        ("a bare mark inside a quote", "> one\n>\n> two"),
        ("a bare mark alone", ">"),
        ("a deeper quote straight after plain text", "plain\n> > > deep\nplain again"),
        ("depth going down by two", "> > > deep\n> shallow"),
        ("a quote of blank and marked lines", ">\n>\n> text\n>"),
        ("lines of only spaces", "one\n   \ntwo\n "),
        ("a quoted line of only spaces", ">    \n> text"),
        ("tabs", "\tindented\tcolumns\n>\tquoted tab"),
        ("Windows line ends", "one\r\ntwo\r\n\r\nthree\r\n"),
        ("Windows line ends in a quote", "> one\r\n> two\r\nplain\r\n"),
        ("carriage returns on their own", "one\rtwo\r\rthree"),
        ("a carriage return on its own in a quote", "> one\r> two"),
        ("mixed line ends", "one\r\ntwo\nthree\rfour"),
        ("characters that need escaping", "Fish & chips <b> > \"quoted\" 'single' &amp; \u00A9 \u00A0 \U0001F600"),
        ("a greater-than sign inside a line", "1 > 0 and a -> b"),
        ("escaping inside a quote", "> <script>alert(1)</script> & more"),
        ("markdown characters", "# not a heading\n- not a list\n**not bold**"),
        ("a very long line", new string('x', 20000) + " end"),
        ("a very long quoted line", "> " + new string('y', 20000)),
        ("many levels", new string('>', 40) + " forty deep"),
        ("a reply", "Thanks, that works.\n\nOn Monday, Ava wrote:\n> Can we meet?\n>\n> On Friday, Sam wrote:\n> > Here is the plan.\n> >\n> > Sam\n>\n> Ava\n\n-- \nSam"),
    ];

    public static TheoryData<string> Samples() => new(Corpus.Select(s => s.Name));

    private static string TextOf(string sample) => Corpus.Single(s => s.Name == sample).Text;

    private static string Visible(string text) =>
        text.Replace("\r", "\\r", StringComparison.Ordinal).Replace("\n", "\\n\n", StringComparison.Ordinal);

    [Fact]
    public void TheCorpusHasNoNameTwice() =>
        Assert.Equal(Corpus.Length, Corpus.Select(s => s.Name).Distinct().Count());

    /// <summary>With quote marks read: exactly what QuickMail's message window makes of the same plain body.</summary>
    [Theory]
    [MemberData(nameof(Samples))]
    public void ToHtml_WithQuoteMarks_GivesWhatTheMessageWindowGives(string sample)
    {
        var text = TextOf(sample);
        var expected = new MarkdownService().PlainTextToHtml(text);

        var actual = EditorPlainText.ToHtml(text, quoteMarks: true);

        Assert.True(string.Equals(expected, actual, StringComparison.Ordinal),
            $"Sample \"{sample}\".\n--- the message window ---\n{Visible(expected)}\n--- the editor ---\n{Visible(actual)}\n");
    }

    /// <summary>
    /// Without quote marks read: the same rule with the marks left as text. For text holding no
    /// line that begins with a mark that is the message window's HTML too.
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
            Assert.Equal(new MarkdownService().PlainTextToHtml(text), html);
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

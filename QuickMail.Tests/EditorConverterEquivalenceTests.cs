using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using QuickMail.Helpers;

using TheIdeaPlace.Editor;

namespace QuickMail.Tests;

/// <summary>
/// The editor component's own converters (<see cref="EditorHtml"/>, <see cref="EditorMarkdown"/>,
/// <see cref="EditorPlainText"/>) against the path QuickMail used before them, and still uses
/// for its WPF editor: a WPF document built by <see cref="RichTextDocumentConverter"/> and
/// flattened by <see cref="FlowDocumentBody"/>, which now lives in this project as the measure
/// (#1124). The component cannot depend on WPF documents, so it has converters that work on the
/// editor's paragraphs; "correct" for them means the same answer as the old path, sample for
/// sample, in both directions.
///
/// <para>Nothing here may throw: a sample on which either path throws fails its test. The few
/// inputs on which the editor's converters differ from the old path on purpose (a link inside a
/// link, addresses that are not allowed, depths below zero or past the limit, Markdown that an
/// address could break out of) are not in this corpus; <see cref="EditorConverterDepartureTests"/>
/// pins what they give, and what the old path does with each. A sample that differs in its
/// Markdown alone stays in the corpus and is left out of the Markdown theory only, so its HTML
/// and plain text are still compared.</para>
///
/// <para>A failure names its sample and shows both outputs in full.</para>
/// </summary>
public class EditorConverterEquivalenceTests
{
    // ───────────────────────────── the HTML corpus ─────────────────────────────

    private const string Emoji = "\U0001F600";
    private const string Nbsp = "\u00A0";

    // Characters the editor gives a meaning of its own, which text may not carry. Made from
    // their numbers so that this file holds none of them.
    private static readonly string Nul = ((char)0).ToString();
    private static readonly string ObjectChar = ((char)0xFFFC).ToString();
    private static readonly string LineSeparator = ((char)0x2028).ToString();
    private static readonly string PrivateUse = ((char)0xE001).ToString();
    private static readonly string LoneSurrogate = ((char)0xD83D).ToString();

    private static readonly (string Name, string Html)[] HtmlCorpus =
    [
        // Plain paragraphs, empty paragraphs and blank lines.
        ("plain paragraph", "<p>Plain text.</p>"),
        ("two paragraphs", "<p>First.</p><p>Second.</p>"),
        ("two paragraphs on separate source lines", "<p>First.</p>\n<p>Second.</p>\n"),
        ("bare text with no tags", "Just some text."),
        ("empty string", ""),
        ("whitespace only", "  \n\t  "),
        ("empty paragraph", "<p></p>"),
        ("empty paragraph with a break", "<p><br /></p>"),
        ("three blank lines in a row", "<p>a</p><p><br /></p><p><br /></p><p><br /></p><p>b</p>"),
        ("three empty paragraphs in a row", "<p>a</p><p></p><p></p><p></p><p>b</p>"),
        ("leading blank lines", "<p><br /></p><p><br /></p><p>Text after two blank lines.</p>"),
        ("trailing blank lines", "<p>Text before two blank lines.</p><p><br /></p><p><br /></p>"),
        ("only blank lines", "<p><br /></p><p><br /></p>"),
        ("line breaks inside a paragraph", "<p>Line one<br />line two<br>line three</p>"),
        ("paragraph ending in a break", "<p>a<br></p>"),
        ("paragraph ending in two breaks", "<p>a<br><br></p>"),
        ("paragraph ending in three breaks", "<p>a<br><br><br></p>"),
        ("paragraph starting with a break", "<p><br>a</p>"),
        ("paragraph of two breaks", "<p><br><br></p>"),
        ("empty line in the middle of a paragraph", "<p>a<br><br>b</p>"),
        ("bare break between blocks", "<div>a</div><br><div>b</div>"),
        ("two bare breaks between blocks", "<div>a</div><br><br><div>b</div>"),
        ("break-separated lines with no blocks", "Line one<br>Line two<br><br>Line four"),
        ("break-separated lines ending in a break", "Line one<br>Line two<br>"),
        ("bare text then a paragraph", "Before <p>Inside</p> after"),
        ("non-breaking space paragraph", "<p>&nbsp;</p>"),
        ("whitespace collapses", "<p>  a   b \n c  </p>"),
        ("spaces around inline tags", "<p>a <b>b</b> c<i> d</i> <u>e </u>f</p>"),
        ("space after a break is dropped", "<p>a<br>   b<br>\n<b> c</b></p>"),

        // Character formatting, nested and adjacent.
        ("each kind of formatting", "<p>One <strong>bold</strong>, one <em>italic</em>, one <u>underlined</u>, one <del>struck</del>, one <code>code</code>.</p>"),
        ("formatting by its other tag names", "<p><b>b</b> <i>i</i> <ins>ins</ins> <s>s</s> <strike>strike</strike></p>"),
        ("bold and italic together", "<p><strong><em>Both at once</em></strong> and plain.</p>"),
        ("all five nested", "<p><strong><em><u><del><code>everything</code></del></u></em></strong></p>"),
        ("all five nested the other way round", "<p><code><del><u><em><strong>everything</strong></em></u></del></code></p>"),
        ("adjacent runs of the same formatting", "<p><b>one</b><b>two</b><strong>three</strong></p>"),
        ("adjacent runs of different formatting", "<p><b>bold</b><i>italic</i><u>under</u><del>struck</del><code>code</code>plain</p>"),
        ("italic inside part of bold", "<p><b>bold <i>bold italic</i> bold</b> plain <i>italic <b>both</b></i></p>"),
        ("underline and strike over bold", "<p><u>under <b>under bold <del>all three</del></b></u></p>"),
        ("a formatted space between words", "<p>a<b> </b>b</p>"),
        ("formatting across a line break", "<p><b>first line<br>second line</b> plain</p>"),
        ("empty formatting tags", "<p>a<b></b><i></i>b</p>"),
        ("formatted text at block level", "<b>Bold</b> and <i>italic</i> with no paragraph"),
        ("formatted trailing space at block level", "a<b> </b><br><p>b</p>"),
        ("code holding markup characters", "<p>Use <code>&lt;b&gt; &amp; &quot;x&quot;</code> here.</p>"),

        // Links.
        ("http link", "<p>See <a href=\"http://example.com/\">the site</a>.</p>"),
        ("https link with a query", "<p>A <a href=\"https://example.com/a?b=1&amp;c=2\">link</a> here.</p>"),
        ("mailto link", "<p>Mail <a href=\"mailto:someone@example.com\">someone</a>.</p>"),
        ("mailto link showing its address", "<p><a href=\"mailto:someone@example.com\">someone@example.com</a></p>"),
        ("link with formatted text inside", "<p>A <a href=\"https://example.com/\">link with <strong>bold</strong> and <em>italic</em> inside</a> and after.</p>"),
        ("formatted link", "<p><strong><a href=\"https://example.com/\">a bold link</a></strong></p>"),
        ("adjacent links", "<p><a href=\"https://example.com/one\">one</a><a href=\"https://example.com/two\">two</a></p>"),
        ("adjacent links to the same address", "<p><a href=\"https://example.com/\">one</a><a href=\"https://example.com/\">two</a></p>"),
        ("links separated by a space", "<p><a href=\"https://example.com/one\">one</a> <a href=\"https://example.com/two\">two</a></p>"),
        ("link with no href", "<p>An <a name=\"top\">anchor</a> only.</p>"),
        ("empty link with an href", "<p>Bare <a href=\"https://example.com/\"></a> link.</p>"),
        ("link whose text is its address", "<p><a href=\"https://example.com/\">https://example.com/</a></p>"),
        ("script link", "<p><a href=\"javascript:alert(1)\">run</a> and <a href=\" JavaScript:alert(2)\"></a></p>"),
        ("data and file links", "<p><a href=\"data:text/html,x\">data</a> <a href=\"file:///c:/x.txt\">file</a> <a href=\"vbscript:x\">vb</a></p>"),
        ("link text with leading and trailing spaces", "<p>a <a href=\"https://example.com/\"> spaced </a> b</p>"),
        ("link holding a line break", "<p><a href=\"https://example.com/\">first<br>second</a></p>"),
        ("link holding a picture", "<p><a href=\"https://example.com/\"><img src=\"cid:logo\" alt=\"Logo\" /></a></p>"),
        ("link holding a picture and text", "<p><a href=\"https://example.com/\"><img src=\"cid:logo\" alt=\"Logo\" /> Home</a></p>"),
        ("link in a heading", "<h2>Read <a href=\"https://example.com/\">this</a> first</h2>"),
        ("relative link", "<p><a href=\"/path/page.html\">relative</a> and <a href=\"#top\">fragment</a></p>"),
        ("link with unquoted and single-quoted attributes", "<p><a href=https://example.com/a>one</a> <a href='https://example.com/b' target=_blank>two</a></p>"),
        ("link with an address holding quotes", "<p><a href=\"https://example.com/a?q=&quot;x&quot;&amp;r='y'\">odd</a></p>"),
        ("link with an address holding quotes and a parenthesis", "<p><a href=\"https://example.com/a_(b)?q=&quot;x&quot;\">odd</a></p>"),
        ("link at block level", "See <a href=\"https://example.com/\">this</a>"),

        // Headings.
        ("headings one to six", "<h1>Heading one</h1><h2>Two</h2><h3>Three</h3><h4>Four</h4><h5>Five</h5><h6>Six</h6>"),
        ("heading followed by normal text", "<h1>Title</h1><p>Body text under the title.</p><h2>Section</h2><p>More.</p>"),
        ("heading inside a quote", "<blockquote><h2>A heading in a quote</h2><p>And text.</p></blockquote>"),
        ("heading with formatting", "<h2>A heading with <em>italic</em>, <strong>bold</strong> and <code>code</code></h2>"),
        ("empty heading", "<h3></h3><p>after</p>"),
        ("heading ending in a break", "<h2>Title<br></h2>"),
        ("heading with a line break inside", "<h2>Two<br>lines</h2>"),
        ("heading with attributes", "<h1 class=\"title\" style=\"margin: 12pt 0 0 0;\">Styled</h1>"),

        // Lists.
        ("bullet list", "<ul><li>First</li><li>Second</li></ul>"),
        ("numbered list", "<ol><li>One</li><li>Two</li><li>Three</li></ol>"),
        ("list nested to three levels", "<ul><li>Top<ul><li>Middle<ul><li>Deep one</li><li>Deep two</li></ul></li><li>Middle again</li></ul></li><li>Top again</li></ul>"),
        ("numbered list nested to three levels", "<ol><li>One<ol><li>One a<ol><li>One a i</li></ol></li></ol></li><li>Two</li></ol>"),
        ("mixed list kinds nested", "<ol><li>One<ul><li>Bullet inside a numbered item<ol><li>Number inside that</li></ol></li></ul></li><li>Two</li></ol>"),
        ("bullet list straight after a numbered one", "<ol><li>Number</li></ol><ul><li>Bullet</li></ul><ol><li>Number again</li></ol>"),
        ("list inside a quote", "<blockquote><ul><li>A list in a quote</li><li>Second<ol><li>Deeper</li></ol></li></ul></blockquote><p>After.</p>"),
        ("list items with formatting and links", "<ul><li><strong>Bold</strong> item</li><li>An <a href=\"https://example.com/\">item with a link</a></li><li><em>Italic</em> and <code>code</code> and <del>struck</del></li></ul>"),
        ("list items holding paragraphs", "<ul><li><p>First</p></li><li><p>Second</p></li></ul>"),
        ("list item holding two paragraphs", "<ul><li><p>First part</p><p>Second part</p></li><li>Next</li></ul>"),
        ("empty list item", "<ul><li></li><li>After an empty item</li><li> </li></ul>"),
        ("pretty-printed list", "<ul>\n  <li>First</li>\n  <li>Second\n    <ul>\n      <li>Nested</li>\n    </ul>\n  </li>\n</ul>\n"),
        ("list item with a line break", "<ul><li>Line one<br>line two</li><li>Ends in a break<br></li></ul>"),
        ("list with children that are not items", "<ul>stray text<li>Item</li><p>stray paragraph</p><li>Item two</li></ul>"),
        ("list with no items", "<p>before</p><ul></ul><p>after</p>"),
        ("quote inside a list item", "<ul><li>Item<blockquote><p>Quoted inside an item</p></blockquote></li><li>Next item</li></ul>"),
        ("heading inside a list item", "<ul><li><h3>Heading item</h3></li><li>Plain item</li></ul>"),
        ("list item with text after its nested list", "<ul><li>Before<ul><li>Nested</li></ul>After</li></ul>"),
        ("list between paragraphs", "<p>Before the list:</p><ol><li>One</li><li>Two</li></ol><p>After the list.</p>"),
        ("unclosed list items", "<ul><li>One<li>Two<li>Three</ul>"),

        // Quotes.
        ("quote", "<blockquote><p>Quoted.</p></blockquote>"),
        ("quotes nested to three levels", "<blockquote><p>Outer.</p><blockquote><p>Middle.</p><blockquote><p>Inner.</p></blockquote><p>Middle again.</p></blockquote><p>Outer again.</p></blockquote>"),
        ("quote holding bare text", "<blockquote>Quoted with no paragraph<br>second line</blockquote>"),
        ("empty quote", "<p>a</p><blockquote></blockquote><p>b</p>"),
        ("quote with blank lines", "<blockquote><p>One</p><p><br /></p><p>Two</p></blockquote>"),
        ("quote with attributes", "<blockquote type=\"cite\" style=\"margin: 0 0 0 0.8ex; border-left: 1px solid #ccc; padding-left: 1ex;\"><p>Styled quote.</p></blockquote>"),
        ("two quotes in a row", "<blockquote><p>First quote.</p></blockquote><blockquote><p>Second quote.</p></blockquote>"),

        // Code blocks.
        ("code block", "<pre><code>var x = 1;\nvar y = 2;\n</code></pre>"),
        ("code block with a language", "<pre><code class=\"language-csharp\">int n;\n</code></pre>"),
        ("code block with a language among other classes", "<pre><code class=\"hljs Language-python extra\">print(1)\n</code></pre>"),
        ("code block with blank lines and leading spaces", "<pre><code>if (x)\n{\n    indented();\n\n\n        deeper();\n}\n</code></pre>"),
        ("code block with no code element", "<pre>plain pre\n  two spaces\n</pre>"),
        ("code block with markup characters", "<pre><code>&lt;p class=&quot;x&quot;&gt;a &amp; b&lt;/p&gt;\n</code></pre>"),
        ("code block with breaks for lines", "<pre>one<br>two<br><br>four</pre>"),
        ("empty code block", "<pre><code></code></pre>"),
        ("code block ending in several newlines", "<pre><code>one\n\n\n</code></pre>"),
        ("code block starting with a blank line", "<pre><code>\n\nthird line\n</code></pre>"),
        ("code block with tabs", "<pre><code>\tif (x)\n\t\treturn;\n</code></pre>"),
        ("code block with Windows line ends", "<pre><code>one\r\ntwo\r\n</code></pre>"),
        ("code block inside a quote", "<blockquote><pre><code class=\"language-js\">let a = 1;\n</code></pre></blockquote>"),
        ("code block with formatting inside", "<pre><code>plain <b>bold</b> <span class=\"k\">keyword</span>\n</code></pre>"),
        ("code block between paragraphs", "<p>Run this:</p><pre><code>dotnet build\n</code></pre><p>Then that.</p>"),

        // Rules.
        ("rule between paragraphs", "<p>Before</p><hr /><p>After</p>"),
        ("rule written three ways", "<hr><hr/><HR />"),
        ("rule inside a quote", "<blockquote><p>Above</p><hr><p>Below</p></blockquote>"),
        ("rule inside a list item", "<ul><li><hr></li><li>Item<hr>after the rule</li></ul>"),
        ("rule after bare text", "Text<hr>More text"),

        // Tables.
        ("table with a header row", "<table><tr><th>Name</th><th>Size</th></tr><tr><td>One</td><td>12</td></tr><tr><td>Two</td><td>34</td></tr><tr><td>Three</td><td>56</td></tr></table>"),
        ("table with alignment", "<table><tr><th style=\"text-align: left;\">Left</th><th style=\"text-align: center;\">Center</th><th style=\"text-align: right;\">Right</th><th>None</th></tr><tr><td style=\"text-align:left\">a</td><td style=\"TEXT-ALIGN: CENTER\">b</td><td style=\"color: red; text-align: right\">c</td><td style=\"text-align: justify\">d</td></tr></table>"),
        ("table with formatted cell text", "<table><tr><td>A <strong>bold</strong> cell</td><td><a href=\"https://example.com/\">link</a></td><td><em>italic</em> <code>code</code> <del>struck</del> <u>under</u></td></tr></table>"),
        ("table inside a quote", "<blockquote><p>Quoted text.</p><table><tr><th>H</th></tr><tr><td>Quoted cell</td></tr></table></blockquote>"),
        ("table at the end of the document", "<p>Text first.</p><table><tr><td>Last</td><td>thing</td></tr></table>"),
        ("two tables in a row", "<table><tr><td>First table</td></tr></table><table><tr><td>Second table</td></tr><tr><td>Second row</td></tr></table>"),
        ("table followed by text", "<table><tr><td>Cell</td></tr></table><p>After the table.</p>"),
        ("table with head and body sections", "<table><thead><tr><th>H1</th><th>H2</th></tr></thead><tbody><tr><td>a</td><td>b</td></tr></tbody><tfoot><tr><td>f1</td><td>f2</td></tr></tfoot></table>"),
        ("table with an empty row", "<table><tr><td>one</td></tr><tr></tr><tr><td>three</td></tr></table>"),
        ("table cell with paragraphs and breaks", "<table><tr><td><p>Para one</p><p>Para two</p></td><td>Line one<br>line two<br></td></tr></table>"),
        ("table inside a table cell", "<table><tr><td>Outer<table><tr><td>Inner</td></tr></table></td><td>Outer two</td></tr></table>"),
        ("header cell with bold text", "<table><tr><th><strong>Bold header</strong> and <em>italic</em></th></tr><tr><td><strong>Bold cell</strong></td></tr></table>"),
        ("table with no rows", "<p>a</p><table></table><p>b</p>"),
        ("table with rows of different lengths", "<table><tr><td>1</td><td>2</td><td>3</td></tr><tr><td>only one</td></tr><tr><td>a</td><td>b</td></tr></table>"),
        ("table inside a list item", "<ul><li>Item<table><tr><td>Cell in an item</td></tr></table></li><li>Next</li></ul>"),
        ("table cell with a picture and an empty cell", "<table><tr><td><img src=\"cid:pic\" alt=\"Chart\" /></td><td></td><td> </td></tr></table>"),
        ("table cell with a pipe", "<table><tr><th>a | b</th></tr><tr><td>c|d</td></tr></table>"),
        ("pretty-printed table", "<table>\n  <tr>\n    <th>Name</th>\n    <th>Size</th>\n  </tr>\n  <tr>\n    <td>One</td>\n    <td>12</td>\n  </tr>\n</table>\n"),
        ("table with attributes as mail programs write them", "<table border=\"1\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\"><tr><td width=\"50%\" valign=\"top\" align=\"right\">a</td><td>b</td></tr></table>"),

        // Pictures.
        ("cid picture with alt, width and height", "<p>A picture <img src=\"cid:abc\" alt=\"A red square\" width=\"48\" height=\"32\" /> in a line.</p>"),
        ("https picture with alt", "<p><img src=\"https://example.com/logo.png\" alt=\"Company logo\"></p>"),
        ("picture with no alt", "<p><img src=\"cid:undescribed\" /></p>"),
        ("decorative picture", "<p><img src=\"cid:decorative\" alt=\"\" /></p>"),
        ("picture marked as having no description", "<p><img src=\"cid:x\" alt=\"\" title=\"no description\" /> <img src=\"cid:y\" title=\"no description\" /> <img src=\"cid:z\" alt=\"Described\" title=\"no description\" /></p>"),
        ("picture with only a width", "<p><img src=\"cid:w\" alt=\"Wide\" width=\"300\" /></p>"),
        ("picture with sizes written with units", "<p><img src=\"cid:u\" alt=\"Units\" width=\"120px\" height=\" 80 \" /> <img src=\"cid:v\" alt=\"Bad\" width=\"50%\" height=\"-4\" /> <img src=\"cid:z\" alt=\"Zero\" width=\"0\" height=\"0\" /></p>"),
        ("picture with a data address", "<p>Before <img src=\"data:image/png;base64,AAAA\" alt=\"Inline data\" /> after <img src=\"data:image/png;base64,BBBB\" /> end <b><img alt=\"No source\" /></b></p>"),
        ("picture alone at block level", "<img src=\"cid:bare\" alt=\"Bare picture\">"),
        ("picture with alt needing escapes", "<p><img src=\"cid:q\" alt=\"Tom &amp; Jerry &quot;live&quot; &lt;3 ]\" /></p>"),
        ("picture with a query in its address", "<p><img src=\"https://example.com/i.png?a=1&amp;b=2\" alt=\"Query\" /></p>"),
        ("two pictures side by side", "<p><img src=\"cid:a\" alt=\"A\" /><img src=\"cid:b\" alt=\"B\" /></p>"),
        ("picture between line breaks", "<p>Above<br><img src=\"cid:mid\" alt=\"Middle\" /><br>Below</p>"),
        ("picture in a heading and a list item", "<h2><img src=\"cid:h\" alt=\"Icon\" /> Title</h2><ul><li><img src=\"cid:l\" alt=\"Bullet picture\" /></li></ul>"),

        // Entities and characters that need escaping.
        ("ampersand, angle brackets and quotes", "<p>Fish &amp; chips &lt;b&gt; &gt; &quot;quoted&quot; &#39;single&#39; it's \"plain\"</p>"),
        ("non-breaking spaces between words", "<p>one&nbsp;two&nbsp;&nbsp;three &nbsp; four" + Nbsp + "five</p>"),
        ("numeric entities", "<p>&#169; &#xA9; &#8212; &#x2014; &#128512; &#x1F600;</p>"),
        ("astral characters", "<p>Smile " + Emoji + " and <b>" + Emoji + Emoji + "</b> done</p>"),
        ("characters above ASCII", "<p>caf\u00E9 na\u00EFve \u2014 \u201Cquoted\u201D \u00A9 \u4E2D\u6587</p>"),
        ("tabs and newlines in text", "<p>a\tb\n\tc\r\nd</p>"),
        ("unknown and unfinished entities", "<p>&foo; &amp &copy; AT&T &#; &#xZZ;</p>"),
        ("a bare less-than sign in text", "<p>1 < 2 and 3 > 2</p>"),
        ("escaped markup that must stay text", "<p>&lt;script&gt;alert(1)&lt;/script&gt; &amp;lt;</p>"),
        ("markdown characters in text", "<p>*stars* _under_ `ticks` # hash ![alt](cid:x) [text](url) a|b</p>"),

        // Realistic reply bodies.
        ("short reply", "<p>Reply text.</p><p>On Thursday, Ava wrote:</p><blockquote><p>Do you have five minutes?</p><p>Thanks,<br />Ava</p></blockquote>"),
        ("reply with a multi-level quote, lists and a signature",
            "<p>Hi Ava,</p><p><br /></p><p>Yes, <strong>Tuesday</strong> works. Two things first:</p>" +
            "<ol><li>Send the <a href=\"https://example.com/agenda\">agenda</a></li><li>Book the room</li></ol>" +
            "<p><br /></p><p>Thanks,<br />Sam</p><p>-- <br />Sam Example<br />Example Corp</p>" +
            "<p>On Mon, Nov 30, 2026 at 9:14 AM Ava Example &lt;ava@example.com&gt; wrote:</p>" +
            "<blockquote><p>Can we meet this week? I can do:</p><ul><li>Tuesday morning</li><li>Thursday after 2<ul><li>but not at 3</li></ul></li></ul>" +
            "<p>On Fri, Nov 27, 2026 Sam Example &lt;sam@example.com&gt; wrote:</p>" +
            "<blockquote><p>Here is the plan.</p><h3>Plan</h3><ol><li>Draft</li><li>Review</li></ol>" +
            "<p>On Thu, Nov 26, 2026 Ava Example wrote:</p><blockquote><p>What is the plan?</p><p>Ava</p></blockquote></blockquote>" +
            "<p>Thanks,<br />Ava</p></blockquote>"),
        ("reply written above a quoted table",
            "<p>See the numbers below.</p><blockquote><p>Results:</p><table><tr><th>Run</th><th style=\"text-align: right;\">Time</th></tr><tr><td>1</td><td style=\"text-align: right;\">12.5</td></tr></table><p>More soon.</p></blockquote><p>Sent from my phone</p>"),
        ("forwarded message", "<p>FYI</p><p><br /></p><p>---------- Forwarded message ---------<br />From: <strong>Ava Example</strong> &lt;<a href=\"mailto:ava@example.com\">ava@example.com</a>&gt;<br />Date: Mon, Nov 30, 2026<br />Subject: Plan<br />To: Sam</p><p><br /></p><p>The plan is attached.</p>"),

        // HTML as other mail programs write it.
        ("Outlook paragraphs",
            "<div class=WordSection1><p class=MsoNormal>First line<o:p></o:p></p><p class=MsoNormal><o:p>&nbsp;</o:p></p><p class=MsoNormal>Third line with <b>bold</b> and <span style='color:#1F497D'>color</span><o:p></o:p></p></div>"),
        ("Outlook reply header",
            "<div><div style='border:none;border-top:solid #E1E1E1 1.0pt;padding:3.0pt 0in 0in 0in'><p class=MsoNormal><b>From:</b> Ava Example &lt;ava@example.com&gt; <br><b>Sent:</b> Monday, November 30, 2026 9:14 AM<br><b>To:</b> Sam Example<br><b>Subject:</b> Plan<o:p></o:p></p></div></div><p class=MsoNormal><o:p>&nbsp;</o:p></p><p class=MsoNormal>Original text.<o:p></o:p></p>"),
        ("Outlook list paragraphs", "<p class=MsoListParagraph style='text-indent:-.25in;mso-list:l0 level1 lfo1'><![if !supportLists]><span style='font-family:Symbol'><span style='mso-list:Ignore'>&middot;<span style='font:7.0pt \"Times New Roman\"'>&nbsp;&nbsp;&nbsp;&nbsp;&nbsp; </span></span></span><![endif]>First item<o:p></o:p></p>"),
        ("a div for each line", "<div>Line one</div><div>Line two</div><div><br></div><div>Line four</div>"),
        ("Gmail message", "<div dir=\"ltr\">Hello,<div><br></div><div>This is <b>Gmail</b>.</div><div><br></div><div>Bye</div></div>"),
        ("Gmail reply",
            "<div dir=\"ltr\">Sounds good.<br></div><br><div class=\"gmail_quote\"><div dir=\"ltr\" class=\"gmail_attr\">On Mon, Nov 30, 2026 at 9:14 AM Ava &lt;<a href=\"mailto:ava@example.com\">ava@example.com</a>&gt; wrote:<br></div><blockquote class=\"gmail_quote\" style=\"margin:0px 0px 0px 0.8ex;border-left:1px solid rgb(204,204,204);padding-left:1ex\"><div dir=\"ltr\">Can we meet?<div><br></div><div>Ava</div></div></blockquote></div>"),
        ("Gmail signature", "<div dir=\"ltr\"><div>Text</div><div><br clear=\"all\"></div><div><span class=\"gmail_signature_prefix\">-- </span><br><div dir=\"ltr\" class=\"gmail_signature\">Sam<br>Example Corp</div></div></div>"),
        ("Thunderbird reply", "<p>My answer.<br></p><div class=\"moz-cite-prefix\">On 11/30/2026 9:14 AM, Ava wrote:<br></div><blockquote type=\"cite\" cite=\"mid:abc@example.com\"><p>The question?</p><pre class=\"moz-signature\" cols=\"72\">-- \nAva</pre></blockquote>"),
        ("Apple Mail message", "<div style=\"word-wrap: break-word; -webkit-nbsp-mode: space; line-break: after-white-space;\">Hello<div><br></div><div>Second <i>line</i></div><div><br><blockquote type=\"cite\"><div>On Nov 30, 2026, Ava wrote:</div><br class=\"Apple-interchange-newline\"><div><div>Quoted text</div></div></blockquote></div><br></div>"),
        ("inline style attributes", "<p style=\"margin: 0; color: #333; font-family: 'Segoe UI', sans-serif;\">Styled <span style=\"font-weight: bold;\">not bold here</span> and <b style=\"font-weight: normal\">bold tag</b></p>"),
        ("span soup", "<p><span><span style=\"font-size:11pt\"><span lang=\"EN-US\">Deep</span></span> <span></span><span>text</span></span><span> in </span><span><b><span>spans</span></b></span></p>"),
        ("comments", "<!-- a comment --><p>Before<!-- inside --> after</p><!--[if gte mso 9]><xml><o:OfficeDocumentSettings></o:OfficeDocumentSettings></xml><![endif]--><p>End</p>"),
        ("comment holding a greater-than sign", "<p>a<!-- x > y -->b</p>"),
        ("unknown tags", "<p><font color=\"red\" face=\"Arial\">Font</font> <center>center</center> <custom-tag>custom</custom-tag> <o:p>office</o:p> <abbr title=\"x\">abbr</abbr></p>"),
        ("unknown block tags", "<article><section><header>Header text</header><main>Main text</main></section></article><address>Address</address>"),
        ("uppercase tags", "<P>Upper <B>BOLD</B> <A HREF=\"https://example.com/\">LINK</A><BR>line two</P><UL><LI>Item</LI></UL><BLOCKQUOTE><P>Quote</P></BLOCKQUOTE><TABLE><TR><TH>H</TH></TR><TR><TD>D</TD></TR></TABLE>"),
        ("unclosed tags", "<p>First <b>bold never closed<p>Second paragraph <i>italic<div>Third"),
        ("unclosed paragraphs", "<p>One<p>Two<p>Three"),
        ("stray closing tags", "</div><p>a</b></p></p></span><p>b</p></blockquote>"),
        ("closing tag that closes several elements", "<div><p><b><i>deep</div>after"),
        ("whole document", "<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>Title text</title><style>p { color: red; }</style></head><body style=\"margin:0\"><p>Body text.</p><script>alert('x < y');</script><p>More.</p></body></html>"),
        ("style and script in the body", "<style type=\"text/css\">.a > .b { color: red }</style><p>Shown</p><script type=\"text/javascript\">if (a < b) { document.write('<p>no</p>'); }</script><p>Also shown</p>"),
        ("unclosed script", "<p>Shown</p><script>never closed <p>hidden</p>"),
        ("attribute holding a greater-than sign", "<p title=\"a > b\">Text <a title='x>y' href=\"https://example.com/?a=b\" rel=\"a>b\">link</a></p>"),
        ("attribute value and address holding a greater-than sign", "<p title=\"a > b\">Text <a title='x>y' href=\"https://example.com/?a>b\" rel=\"a>b\">link</a></p>"),
        ("tag never finished", "<p>Text</p><b unfinished"),
        ("empty and odd tags", "<p>a<>b< >c</>d<1>e</p>"),
        ("self-closed and void tags", "<p>a<br/>b<wbr>c<input type=\"text\">d<span/>e<meta name=\"x\"></p>"),
        ("div holding blocks and bare text", "<div>Bare start<p>Paragraph</p>bare middle <b>bold</b><ul><li>Item</li></ul>bare end</div>"),
        ("nested divs", "<div><div><div>Deep line</div></div><div>Second<div>Third</div></div></div>"),
        ("div inside a paragraph", "<p>Para <div>div inside</div> tail</p>"),
        ("center and font layout", "<center><font size=\"2\"><b>Notice</b><br>Line two</font></center><br><font face=\"Courier\">Mono</font>"),
        ("definition list and other blocks left as text", "<dl><dt>Term</dt><dd>Definition</dd></dl><figure><figcaption>Caption</figcaption></figure>"),
        ("newsletter fragment", "<table width=\"600\"><tr><td><h1>News</h1><p>Lead <a href=\"https://example.com/read?utm_source=mail&amp;utm_medium=email\">Read more</a></p><ul><li>One</li><li>Two</li></ul></td></tr><tr><td><img src=\"https://example.com/footer.png\" width=\"600\" height=\"40\" alt=\"\"></td></tr></table>"),

        // The parser's edges.
        ("style whose closing tag never ends", "<p>Shown</p><style>p { color: red }</style"),
        ("script whose closing tag never ends", "<p>Shown</p><script>x()</script"),
        ("comment that never ends", "<p>Shown</p><!-- never closed <p>hidden</p>"),
        ("markup declaration three characters from the end", "<p>Shown</p><!x"),
        ("markup declaration two characters from the end", "<p>Shown</p><!"),
        ("markup declaration four characters from the end", "<p>Shown</p><!xy"),
        ("quoted attribute value that never ends", "<p>Before <a href=\"x>text</a></p><p>after</p>"),
        ("spaces around the equals sign", "<p><a href = \"https://example.com/\" title= 'x' >spaced</a> <img src = cid:sp alt = \"Spaced\"></p>"),
        ("attributes with no value", "<p><img alt src=cid:x> <img src=cid:y alt> <a href>no address</a></p>"),
        ("duplicate attributes", "<p><a href=\"https://example.com/1\" href=\"https://example.com/2\">first wins</a> <img src=\"cid:1\" src=\"cid:2\" alt=\"one\" alt=\"two\"></p>"),
        ("unquoted href ending in a slash", "<p><a href=https://example.com/>this text is not in the link</a> after</p>"),
        ("headings seven and zero", "<h7>Seven</h7><h0>Zero</h0><p>after</p>"),
        ("code block with an empty language class", "<pre><code class=\"language-\">x\n</code></pre>"),
        ("picture sources that are refused", "<p>a <img src=\"vbscript:x\" alt=\"VB\"> b <img src=\"file:///c:/x.png\" alt=\"File\"> c <img src=\"  javascript:alert(1)\" alt=\"Script\"> d <img src=\"FILE://server/x.png\"> e</p>"),
        ("picture title that is entity-encoded", "<p><img src=\"cid:t\" alt=\"\" title=\"no&#32;description\"> <img src=\"cid:u\" title=\"no&nbsp;description\"> <img src=\"cid:v\" alt=\"\" title=\"No Description\"></p>"),
        ("picture sizes that are not whole numbers", "<p><img src=\"cid:a\" alt=\"a\" width=\"12.5\" height=\"10\"> <img src=\"cid:b\" alt=\"b\" width=\"+5\" height=\"5\"> <img src=\"cid:c\" alt=\"c\" width=\"99999999999\" height=\"5\"> <img src=\"cid:d\" alt=\"d\" width=\"\u0661\u0662\" height=\"\uFF11\uFF12\"> <img src=\"cid:e\" alt=\"e\" width=\"1e2\" height=\"0x10\"></p>"),
        ("cell outside a row", "<table><td>loose cell</td><tr><td>in a row</td></tr></table>"),
        ("row outside a table", "<tr><td>row with no table</td></tr><p>after</p>"),
        ("list item outside a list", "<li>loose item</li><p>after</p>"),
        ("list directly inside a list", "<ul><li>one</li><ul><li>not kept</li></ul><li>two</li></ul>"),
        ("table with cells and no row", "<p>before</p><table><td>not kept</td></table><p>after</p>"),
        ("table whose only row has no cells", "<table><tr></tr></table>"),
        ("numbered list with a start and item values", "<ol start=\"3\"><li>three</li><li value=\"5\">five</li></ol>"),
        ("entities at the edges of what is valid", "<p>a&#0;b &#x110000; &apos;apos&apos; &#xD800; &#57343; &#x10FFFF; end</p>"),
        ("reserved characters in text", "<p>a" + ObjectChar + "b" + LineSeparator + "c" + PrivateUse + "d" + Nul + "e</p><pre>x" + ObjectChar + "y" + Nul + "z</pre>"),

        // What the app's own Markdown service writes.
        ("Markdig: whole document", FromMarkdown(
            "# Report\n\nIntro with **bold**, *italic*, ***both***, ~~struck~~ and `code`.\nA second line in the same paragraph.\n\n" +
            "## Lists\n\n- First\n- Second\n  - Nested one\n  - Nested two\n    1. Deep one\n    2. Deep two\n- Third\n\n1. One\n2. Two\n   - Bullet inside\n3. Three\n\n" +
            "### Table\n\n| Name | Size | Note |\n| :--- | ---: | :---: |\n| One | 12 | **bold** |\n| Two | 34 | [link](https://example.com/) |\n\n" +
            "```csharp\nint n = 1;\n\n    indented();\n```\n\n" +
            "See https://example.com/auto and <https://example.com/angle> or mail <ava@example.com>.\n\n" +
            "![Sales chart](cid:chart) and ![](cid:decorative) and ![](cid:undescribed \"no description\")\n\n" +
            "> Quoted *text*\n> second line\n>\n> > Nested quote\n>\n> - quoted item\n\n---\n\nThanks,\nSam\n")),
        ("Markdig: nested lists", FromMarkdown("1. One\n   1. One a\n      - bullet\n      - bullet two\n   2. One b\n2. Two\n\n- loose\n\n- items\n\n  with a second paragraph\n")),
        ("Markdig: table with alignment", FromMarkdown("| Left | Center | Right | None |\n| :-- | :-: | --: | --- |\n| a | b | c | d |\n| `code` | *em* | ~~del~~ | a \\| b |\n")),
        ("Markdig: code fences", FromMarkdown("```\nplain fence\n```\n\n```python\nprint(\"<&>\")\n```\n\n    indented code\n    second line\n")),
        ("Markdig: links and pictures", FromMarkdown("[text](https://example.com/a?b=1&c=2 \"title\") www.example.com https://example.com/x. [mail](mailto:ava@example.com)\n\n![Described](https://example.com/p.png \"A title\")\n")),
        ("Markdig: quote and emphasis", FromMarkdown("> # Heading in a quote\n> **bold *bold italic* bold** and _under_ and `a < b`\n\nLine one  \nline two\\\nline three\n")),
        ("Markdig: raw HTML is text", FromMarkdown("<b>not bold</b> <script>alert(1)</script>\n\n<div>not a div</div>\n")),
    ];

    private static string FromMarkdown(string markdown) => new QuickMail.Services.MarkdownService().ToHtml(markdown);

    // ─────────────────────────── the paragraph corpus ──────────────────────────

    private static RichParagraph P(params RichRun[] runs)
    {
        var p = new RichParagraph();
        p.Runs.AddRange(runs);
        return p;
    }

    private static RichParagraph P(string text) => P(new RichRun(text));

    private static RichParagraph With(RichParagraph p, Action<RichParagraph> set)
    {
        set(p);
        return p;
    }

    private static RichParagraph Item(string text, RichListKind kind, int level, int quote = 0) =>
        With(P(text), p => { p.List = kind; p.ListLevel = level; p.QuoteDepth = quote; });

    private static RichParagraph Cell(int table, int row, string text, bool header = false, string? align = null, int quote = 0) =>
        With(P(text), p => { p.Table = table; p.Row = row; p.HeaderCell = header; p.CellAlign = align; p.QuoteDepth = quote; });

    private static RichRun Image(string src, string? alt, int? width = null, int? height = null, string? link = null) =>
        new(RichBody.ObjectChar, Link: link, Image: new EditorImage(src, alt, width, height));

    /// <summary>Bodies built by hand: what the editor can hold that reading HTML never produces.</summary>
    private static readonly (string Name, Func<List<RichParagraph>> Build)[] ParagraphCorpus =
    [
        ("no paragraphs", () => []),
        ("one empty paragraph", () => [new RichParagraph()]),
        ("paragraph of spaces", () => [P("   ")]),
        ("empty paragraphs around text", () => [new RichParagraph(), new RichParagraph(), P("text"), new RichParagraph(), new RichParagraph()]),
        ("line break inside one run", () => [P("first\vsecond\vthird")]),
        ("paragraph ending in a line break", () => [P("first\v")]),
        ("paragraph ending in a line break then a space", () => [P(new RichRun("first"), new RichRun("\v"), new RichRun(" "))]),
        ("paragraph that is one line break", () => [P("\v")]),
        ("paragraph of two line breaks", () => [P(new RichRun("\v"), new RichRun("\v"))]),
        ("empty line inside a paragraph", () => [P("first\v\vthird")]),
        ("line break inside a link", () => [P(new RichRun("one\vtwo", Link: "https://example.com/"), new RichRun("\v", Link: "https://example.com/"), new RichRun("three", Bold: true, Link: "https://example.com/"))]),
        ("paragraph ending in a line break inside a link", () => [P(new RichRun("one", Link: "https://example.com/"), new RichRun("\v", Link: "https://example.com/"))]),
        ("link with an empty address", () => [P(new RichRun("before "), new RichRun("no address", Link: ""), new RichRun(" after"))]),
        ("links in a row", () => [P(new RichRun("a", Link: "https://example.com/1"), new RichRun("b", Link: "https://example.com/2"), new RichRun("c", Italic: true, Link: "https://example.com/2"), new RichRun("d"), new RichRun("e", Link: "https://example.com/2"))]),
        ("link whose text is its address", () => [P(new RichRun("https://example.com/", Link: "https://example.com/"), new RichRun(" "), new RichRun("ava@example.com", Link: "mailto:ava@example.com"), new RichRun(" "), new RichRun("HTTPS://EXAMPLE.COM/", Link: "https://example.com/"))]),
        ("link with quotes in its address", () => [P(new RichRun("odd", Link: "https://example.com/a?q=\"x\"&r='y'"))]),
        ("link with a parenthesis and quotes in its address", () => [P(new RichRun("odd", Link: "https://example.com/a_(b)?q=\"x\"&r=<y>"))]),
        ("picture sources holding a parenthesis or an angle bracket", () => [P(Image("cid:a)b", "Paren"), Image("cid:a(b", null), Image("https://example.com/<x>.png", ""))]),
        ("code block languages holding white space", () => [With(P("one"), p => { p.Pre = true; p.PreLanguage = "c sharp"; }), With(P("two"), p => { p.Pre = true; p.PreLanguage = "js\nalert"; }), With(P("three"), p => { p.Pre = true; p.PreLanguage = "a`b"; })]),
        ("links with no scheme", () => [P(new RichRun("word", Link: "notaurl"), new RichRun("rel", Link: "/relative/path"), new RichRun("frag", Link: "#top"), new RichRun("query", Link: "?a=1"))]),
        ("every formatting combination", () =>
        [
            P(Enumerable.Range(0, 32).Select(n => new RichRun(
                "r" + n.ToString(CultureInfo.InvariantCulture) + " ",
                Bold: (n & 1) != 0, Italic: (n & 2) != 0, Underline: (n & 4) != 0, Strike: (n & 8) != 0, Code: (n & 16) != 0)).ToArray()),
        ]),
        ("formatted runs with spaces at their edges", () => [P(new RichRun("plain"), new RichRun("  bold  ", Bold: true), new RichRun(" italic", Italic: true), new RichRun("struck ", Strike: true), new RichRun("   ", Bold: true), new RichRun(" code ", Code: true), new RichRun("\tboth\t", Bold: true, Italic: true))]),
        ("formatted run with no text", () => [P(new RichRun("a"), new RichRun("", Bold: true), new RichRun("b"))]),
        ("headings with formatted runs", () =>
        [
            With(P(new RichRun("Bold run ", Bold: true), new RichRun("italic run ", Italic: true), new RichRun("both", Bold: true, Italic: true)), p => p.Heading = 1),
            With(P("Level six"), p => p.Heading = 6),
            With(new RichParagraph(), p => p.Heading = 2),
            With(P("ends in a break\v"), p => p.Heading = 3),
            P("Body"),
        ]),
        ("heading level out of range", () => [With(P(new RichRun("Seven ", Bold: true), new RichRun("plain")), p => p.Heading = 7), With(P("Minus"), p => p.Heading = -1)]),
        ("code block with a language, blank lines and leading spaces", () => [With(P(new RichRun("if (x)\v{\v    indented();\v\v\v        deeper();\v}", Code: true)), p => { p.Pre = true; p.PreLanguage = "csharp"; })]),
        ("code block with a language that needs escaping", () => [With(P(new RichRun("a < b && c > \"d\"", Code: true)), p => { p.Pre = true; p.PreLanguage = "c<\"sharp\">&"; })]),
        ("empty code block", () => [With(new RichParagraph(), p => p.Pre = true), With(new RichParagraph(), p => { p.Pre = true; p.PreLanguage = ""; })]),
        ("code block of several runs", () => [With(P(new RichRun("one ", Bold: true), new RichRun("two\v"), new RichRun("three", Link: "https://example.com/")), p => p.Pre = true)]),
        ("code block ending in line breaks", () => [With(P("one\v\v"), p => p.Pre = true), P("after")]),
        ("code block in a quote and in a list", () => [With(P("quoted code"), p => { p.Pre = true; p.QuoteDepth = 1; }), With(P("item code\vline two"), p => { p.Pre = true; p.List = RichListKind.Bullet; })]),
        ("rules", () => [P("above"), With(P(RichBody.RuleText), p => p.Rule = true), P("below"), With(new RichParagraph(), p => { p.Rule = true; p.QuoteDepth = 2; })]),
        ("rule and heading as list items", () =>
        [
            With(P(RichBody.RuleText), p => { p.Rule = true; p.List = RichListKind.Bullet; }),
            With(P(new RichRun("Heading item ", Bold: true), new RichRun("tail")), p => { p.Heading = 2; p.List = RichListKind.Bullet; }),
            With(P("Heading with a nested list"), p => { p.Heading = 3; p.List = RichListKind.Bullet; }),
            Item("nested", RichListKind.Numbered, 1),
        ]),
        ("list that starts two levels deep", () => [Item("deep first", RichListKind.Bullet, 2), Item("back to top", RichListKind.Bullet, 0)]),
        ("list levels that jump", () => [Item("top", RichListKind.Numbered, 0), Item("jumped to three", RichListKind.Bullet, 3), Item("one", RichListKind.Numbered, 1), Item("top again", RichListKind.Numbered, 0)]),
        ("mixed list kinds at one level", () => [Item("bullet", RichListKind.Bullet, 0), Item("number", RichListKind.Numbered, 0), Item("number two", RichListKind.Numbered, 0), Item("bullet again", RichListKind.Bullet, 0)]),
        ("mixed list kinds at a nested level", () => [Item("top", RichListKind.Bullet, 0), Item("nested bullet", RichListKind.Bullet, 1), Item("nested number", RichListKind.Numbered, 1), Item("top two", RichListKind.Bullet, 0)]),
        ("list items with line breaks and formatting", () =>
        [
            With(P(new RichRun("one\vtwo "), new RichRun("bold", Bold: true), new RichRun("\v")), p => p.List = RichListKind.Numbered),
            With(new RichParagraph(), p => p.List = RichListKind.Numbered),
            With(P(new RichRun("link", Link: "https://example.com/")), p => p.List = RichListKind.Numbered),
            With(P("nested with\va break"), p => { p.List = RichListKind.Bullet; p.ListLevel = 1; }),
            With(P("ten"), p => p.List = RichListKind.Numbered),
        ]),
        ("long numbered list", () => Enumerable.Range(1, 12).Select(n => Item("item " + n.ToString(CultureInfo.InvariantCulture) + "\vsecond line", RichListKind.Numbered, 0)).ToList()),
        ("lists broken by text and quotes", () =>
        [
            Item("a", RichListKind.Bullet, 0), P("between"), Item("b", RichListKind.Bullet, 0),
            Item("quoted item", RichListKind.Bullet, 0, quote: 1), Item("quoted nested", RichListKind.Numbered, 1, quote: 1),
            Item("deeper quote item", RichListKind.Numbered, 0, quote: 2), Item("c", RichListKind.Bullet, 1),
        ]),
        ("quote depths that jump", () =>
        [
            P("top"), With(P("three deep"), p => p.QuoteDepth = 3), With(P("one deep"), p => p.QuoteDepth = 1),
            With(new RichParagraph(), p => p.QuoteDepth = 1), With(P("one deep again\vsecond line"), p => p.QuoteDepth = 1),
            With(P("two deep"), p => p.QuoteDepth = 2), P("top again"),
        ]),
        ("quote of empty lines only", () => [With(new RichParagraph(), p => p.QuoteDepth = 1), With(P("\v"), p => p.QuoteDepth = 1), With(new RichParagraph(), p => p.QuoteDepth = 2)]),
        ("table with header, alignment and formatted cells", () =>
        [
            Cell(0, 0, "Name", header: true, align: "L"), Cell(0, 0, "Size", header: true, align: "R"), Cell(0, 0, "Mid", header: true, align: "C"), Cell(0, 0, "None", header: true),
            With(Cell(0, 1, ""), p => p.Runs.AddRange([new RichRun("bold", Bold: true), new RichRun(" and "), new RichRun("link", Link: "https://example.com/")])),
            Cell(0, 1, "12", align: "R"), Cell(0, 1, "a|b\vline two", align: "C"), Cell(0, 1, ""),
            With(Cell(0, 2, ""), p => p.Runs.Add(Image("cid:cell", "Cell picture"))), Cell(0, 2, "short row"),
        ]),
        ("header cells with bold runs", () =>
        [
            With(Cell(0, 0, "", header: true), p => p.Runs.AddRange([new RichRun("bold header", Bold: true), new RichRun(" italic", Italic: true)])),
            With(Cell(0, 1, "", header: true), p => p.Runs.Add(new RichRun("header cell in a later row", Bold: true))),
            With(Cell(0, 1, ""), p => p.Runs.Add(new RichRun("bold data", Bold: true))),
        ]),
        ("table with an alignment that is not one", () => [Cell(0, 0, "a", align: "X"), Cell(0, 0, "b", align: "left"), Cell(0, 0, "c", align: "R:L"), Cell(0, 0, "d", align: "")]),
        ("cells that are headings, code and rules", () =>
        [
            With(Cell(0, 0, ""), p => { p.Heading = 2; p.Runs.Add(new RichRun("heading cell", Bold: true)); }),
            With(Cell(0, 0, "code\vcell"), p => { p.Pre = true; p.PreLanguage = "x"; }),
            With(Cell(0, 0, RichBody.RuleText), p => p.Rule = true),
            With(Cell(0, 0, "list cell"), p => { p.List = RichListKind.Bullet; p.ListLevel = 1; }),
        ]),
        ("two tables in a row and one at the end", () => [Cell(0, 0, "first"), Cell(0, 0, "table"), Cell(1, 0, "second"), Cell(1, 1, "table"), P("between"), Cell(2, 0, "last")]),
        ("tables in and out of quotes", () =>
        [
            Cell(0, 0, "top cell"), Cell(0, 0, "same table, quoted", quote: 1), Cell(0, 1, "quoted row two", quote: 1),
            With(P("quoted text"), p => p.QuoteDepth = 1), Cell(1, 0, "deeper", quote: 2), Cell(0, 5, "top again, old number"),
        ]),
        ("table rows out of order", () => [Cell(0, 2, "row two first"), Cell(0, 0, "row zero"), Cell(0, 0, "row zero again"), Cell(0, 2, "row two again")]),
        ("table with one empty cell", () => [Cell(0, 0, "")]),
        ("header mark on a paragraph that is not a cell", () => [With(P(new RichRun("bold", Bold: true), new RichRun(" plain")), p => p.HeaderCell = true)]),
        ("pictures", () =>
        [
            P(new RichRun("Before "), Image("cid:one", "Described ] picture", 48, 32), new RichRun(" after")),
            P(Image("https://example.com/a.png?x=1&y=2", "Web <picture> & \"quotes\"")),
            P(Image("cid:noalt", null)),
            P(Image("cid:decorative", "")),
            P(Image("cid:wide", "Width only", 300)),
            P(Image("cid:tall", "Height only", null, 200)),
            P(Image("cid:zero", "Zero size", 0, 0)),
            P(Image("cid:linked", "Linked picture", link: "https://example.com/"), new RichRun(" caption", Link: "https://example.com/")),
            P(Image("cid:a", "A"), Image("cid:b", null), new RichRun("\v"), Image("cid:c", "")),
        ]),
        ("pictures as the only content", () => [P("above"), P(Image("cid:noalt", null)), P(Image("cid:decorative", ""), new RichRun("\v"), Image("cid:noalt2", null)), P(Image("cid:described", "Described")), P("below")]),
        ("picture in a heading, a list item and a quote", () =>
        [
            With(P(Image("cid:h", "Icon"), new RichRun(" Title")), p => p.Heading = 2),
            With(P(Image("cid:l", null)), p => p.List = RichListKind.Bullet),
            With(P(Image("cid:q", "Quoted picture")), p => p.QuoteDepth = 1),
        ]),
        ("characters that need escaping", () => [P("Fish & chips <b> > \"quoted\" 'single' &amp; &lt;"), P("nbsp" + Nbsp + "here" + Nbsp + Nbsp + "twice, tab\there, smile " + Emoji), P(new RichRun(Emoji + " bold " + Emoji, Bold: true)), P(Nbsp)]),
        ("markdown characters in text", () => [P("*stars* _under_ `ticks` # hash ![alt](cid:x) [text](url) a|b > quote - dash 1. one"), P(new RichRun("![bold](x)", Bold: true), new RichRun("![code](y)", Code: true)), P(new RichRun("![in a link](z)", Link: "https://example.com/"))]),
        ("characters above ASCII", () => [P("caf\u00E9 na\u00EFve \u2014 \u201Cquoted\u201D \u00A9 \u4E2D\u6587 \u00FF \u0100")]),
        ("text holding a line feed and a carriage return", () => [P("one\ntwo\r\nthree"), With(P("code\nwith a line feed"), p => p.Pre = true)]),
        ("text that looks like markup", () => [P("<p>not a paragraph</p><br /><script>x</script>"), P(new RichRun("<a href=\"x\">not a link</a>", Link: "https://example.com/?a=b"))]),
        ("text that looks like markup, linked to an address holding angle brackets", () => [P("<p>not a paragraph</p><br /><script>x</script>"), P(new RichRun("<a href=\"x\">not a link</a>", Link: "https://example.com/?a=<b>"))]),
        ("text that is a NUL, a lone surrogate or a control character", () => [P(Nul), P("a" + Nul + "b"), P(LoneSurrogate), P("x" + LoneSurrogate + "y"), P("a\u0001b\u001Bc\u007Fd"), P(new RichRun("\u0002", Bold: true))]),
        ("pictures with sizes below zero", () => [P(Image("cid:n", "Negative", -5, -7), Image("cid:m", "Mixed", 5, -1), Image("cid:k", "Other", -1, 5))]),
        ("picture source holding quotes", () => [P(Image("cid:a\"b'c&d", "Quotes in the source"))]),
        ("picture with an alt of spaces", () => [P(Image("cid:w", "   ")), P(new RichRun("text "), Image("cid:v", " \t "))]),
        ("picture inside a code block", () => [With(P(new RichRun("code "), Image("cid:in", "In code"), new RichRun(" more\vline two")), p => p.Pre = true)]),
        ("paragraph that is only a line break inside a link", () => [P(new RichRun("\v", Link: "https://example.com/")), P("after")]),
        ("code runs holding backticks", () => [P(new RichRun("a`b", Code: true), new RichRun(" "), new RichRun("``", Code: true), new RichRun(" plain ` tick"))]),
        ("list fifty levels deep", () => [Item("top", RichListKind.Bullet, 0), Item("fifty deep", RichListKind.Numbered, 50), Item("top again", RichListKind.Bullet, 0)]),
        ("quote fifty deep", () => [P("top"), With(P("fifty deep"), p => p.QuoteDepth = 50), Item("item at forty", RichListKind.Bullet, 2, quote: 40), P("top again")]),
        ("everything in one body", () =>
        [
            With(P("Report"), p => p.Heading = 1),
            P(new RichRun("Intro with "), new RichRun("bold", Bold: true), new RichRun(", "), new RichRun("a link", Link: "https://example.com/"), new RichRun(" and a picture "), Image("cid:pic", "Chart", 100, 50)),
            new RichParagraph(),
            Item("First", RichListKind.Numbered, 0), Item("Nested a", RichListKind.Bullet, 1), Item("Nested deep", RichListKind.Bullet, 2), Item("Second", RichListKind.Numbered, 0),
            With(P("code();\v  more();"), p => { p.Pre = true; p.PreLanguage = "js"; }),
            With(P(RichBody.RuleText), p => p.Rule = true),
            Cell(0, 0, "H1", header: true), Cell(0, 0, "H2", header: true, align: "R"), Cell(0, 1, "a"), Cell(0, 1, "b", align: "R"),
            P("On Monday, Ava wrote:"),
            With(P("Quoted"), p => p.QuoteDepth = 1), Item("quoted item", RichListKind.Bullet, 0, quote: 1),
            With(P("Deeper"), p => p.QuoteDepth = 2), Cell(1, 0, "quoted cell", quote: 2),
            With(P("Sub"), p => { p.Heading = 4; p.QuoteDepth = 1; }),
            P("Thanks,\vSam"), new RichParagraph(),
        ]),
    ];

    private static readonly Dictionary<string, string> HtmlByName = HtmlCorpus.ToDictionary(s => s.Name, s => s.Html);

    private static readonly Dictionary<string, Func<List<RichParagraph>>> ParagraphsByName = BuildParagraphSources();

    private static Dictionary<string, Func<List<RichParagraph>>> BuildParagraphSources()
    {
        var sources = new Dictionary<string, Func<List<RichParagraph>>>();
        // What the old path reads from each HTML sample, so the writers are compared on bodies
        // as they arrive in the editor, whatever the new reader makes of the same HTML.
        foreach (var (name, html) in HtmlCorpus)
            sources.Add("html: " + name, () => FlowDocumentBody.Flatten(RichTextDocumentConverter.FromHtml(html)));
        foreach (var (name, build) in ParagraphCorpus)
            sources.Add("built: " + name, build);
        return sources;
    }

    public static TheoryData<string> HtmlSamples() => new(HtmlCorpus.Select(s => s.Name));

    public static TheoryData<string> ParagraphSamples() => new(ParagraphsByName.Keys);

    /// <summary>
    /// Samples whose Markdown differs from the old path's on purpose, and nothing else about
    /// them: an address holding a parenthesis or an angle bracket (written in angle brackets),
    /// a code fence language holding white space (left out). They stay in every HTML and
    /// plain-text theory, and <see cref="EditorConverterDepartureTests"/> pins the Markdown.
    /// </summary>
    private static readonly HashSet<string> DifferentInMarkdownOnly =
    [
        "html: link with an address holding quotes and a parenthesis",
        "html: attribute value and address holding a greater-than sign",
        "built: link with a parenthesis and quotes in its address",
        "built: text that looks like markup, linked to an address holding angle brackets",
        "built: picture sources holding a parenthesis or an angle bracket",
        "built: code block languages holding white space",
    ];

    public static TheoryData<string> ParagraphSamplesEqualInMarkdown() => new(ParagraphsByName.Keys.Where(name => !DifferentInMarkdownOnly.Contains(name)));

    public static TheoryData<string> ParagraphSamplesDifferentInMarkdown() => new(DifferentInMarkdownOnly);

    // ─────────────────────────────── the proof ─────────────────────────────────

    [Fact]
    public void TheCorpusIsBroad()
    {
        Assert.True(HtmlCorpus.Length >= 60, $"The HTML corpus has {HtmlCorpus.Length} samples.");
        Assert.Equal(HtmlCorpus.Length, HtmlByName.Count);
        Assert.Equal(HtmlCorpus.Length + ParagraphCorpus.Length, ParagraphsByName.Count);
    }

    /// <summary>A sample of the paragraph corpus by its full name ("html: ..." or "built: ..."), for the tests that pin a departure on one.</summary>
    internal static List<RichParagraph> ParagraphSample(string name) => ParagraphsByName[name]();

    internal static IReadOnlyCollection<string> SamplesDifferentInMarkdownOnly => DifferentInMarkdownOnly;

    /// <summary>
    /// A guard on the list, and only that: each sample left out of the Markdown theory is in
    /// the corpus and does still differ from the old path, so one that had come to give the
    /// same Markdown would be noticed and go back into the theory. What the Markdown of each
    /// should be is asserted exactly in <see cref="EditorConverterDepartureTests"/>.
    /// </summary>
    [StaTheory]
    [MemberData(nameof(ParagraphSamplesDifferentInMarkdown))]
    public void TheSamplesLeftOutOfTheMarkdownTheory_StillDifferFromTheOldPath(string sample)
    {
        var source = ParagraphsByName[sample];

        Assert.NotEqual(
            RichTextDocumentConverter.ToMarkdown(FlowDocumentBody.ToDocument(source())),
            EditorMarkdown.Write(source()));
    }

    [StaTheory]
    [MemberData(nameof(HtmlSamples))]
    public void Read_GivesTheParagraphsTheOldPathGives(string sample)
    {
        var html = HtmlByName[sample];
        AssertSame(sample, html,
            oldPath: () => Describe(FlowDocumentBody.Flatten(RichTextDocumentConverter.FromHtml(html))),
            newPath: () => Describe(EditorHtml.Read(html)));
    }

    /// <summary>No HTML at all, which the old path reads as empty HTML.</summary>
    [StaFact]
    public void Read_OfNull_GivesTheParagraphsTheOldPathGives() =>
        AssertSame("null", "(null)",
            oldPath: () => Describe(FlowDocumentBody.Flatten(RichTextDocumentConverter.FromHtml(null!))),
            newPath: () => Describe(EditorHtml.Read(null)));

    [StaTheory]
    [MemberData(nameof(HtmlSamples))]
    public void ReadThenWrite_GivesTheHtmlTheOldPathGives(string sample)
    {
        var html = HtmlByName[sample];
        AssertSame(sample, html,
            oldPath: () => RichTextDocumentConverter.ToHtml(FlowDocumentBody.ToDocument(FlowDocumentBody.Flatten(RichTextDocumentConverter.FromHtml(html)))),
            newPath: () => EditorHtml.Write(EditorHtml.Read(html)));
    }

    [StaTheory]
    [MemberData(nameof(HtmlSamples))]
    public void ReadThenWriteThenRead_GivesTheParagraphsTheOldPathGives(string sample)
    {
        var html = HtmlByName[sample];
        AssertSame(sample, html,
            oldPath: () => Describe(FlowDocumentBody.Flatten(RichTextDocumentConverter.FromHtml(
                RichTextDocumentConverter.ToHtml(FlowDocumentBody.ToDocument(FlowDocumentBody.Flatten(RichTextDocumentConverter.FromHtml(html))))))),
            newPath: () => Describe(EditorHtml.Read(EditorHtml.Write(EditorHtml.Read(html)))));
    }

    [StaTheory]
    [MemberData(nameof(ParagraphSamples))]
    public void WriteHtml_GivesTheHtmlTheOldPathGives(string sample)
    {
        var source = ParagraphsByName[sample];
        AssertSame(sample, DescribeSource(source),
            oldPath: () => RichTextDocumentConverter.ToHtml(FlowDocumentBody.ToDocument(source())),
            newPath: () => EditorHtml.Write(source()));
    }

    [StaTheory]
    [MemberData(nameof(ParagraphSamplesEqualInMarkdown))]
    public void WriteMarkdown_GivesTheMarkdownTheOldPathGives(string sample)
    {
        var source = ParagraphsByName[sample];
        AssertSame(sample, DescribeSource(source),
            oldPath: () => RichTextDocumentConverter.ToMarkdown(FlowDocumentBody.ToDocument(source())),
            newPath: () => EditorMarkdown.Write(source()));
    }

    [StaTheory]
    [MemberData(nameof(ParagraphSamples))]
    public void WritePlainText_GivesTheTextTheOldPathGives(string sample)
    {
        var source = ParagraphsByName[sample];
        AssertSame(sample, DescribeSource(source),
            oldPath: () => RichTextDocumentConverter.ToPlainText(FlowDocumentBody.ToDocument(source())),
            newPath: () => EditorPlainText.Write(source()));
    }

    /// <summary>The HTML each path writes must also read back the same, by either reader.</summary>
    [StaTheory]
    [MemberData(nameof(ParagraphSamples))]
    public void WriteHtmlThenRead_GivesTheParagraphsTheOldPathGives(string sample)
    {
        var source = ParagraphsByName[sample];
        AssertSame(sample, DescribeSource(source),
            oldPath: () => Describe(FlowDocumentBody.Flatten(RichTextDocumentConverter.FromHtml(
                RichTextDocumentConverter.ToHtml(FlowDocumentBody.ToDocument(source()))))),
            newPath: () => Describe(EditorHtml.Read(EditorHtml.Write(source()))));
    }

    // ─────────────────────────────── comparison ────────────────────────────────

    /// <summary>
    /// Runs both paths and fails with the sample, its input and both outputs when they differ.
    /// An exception from either path is not caught, and fails the test: "both threw" is not agreement.
    /// </summary>
    private static void AssertSame(string sample, string input, Func<string> oldPath, Func<string> newPath)
    {
        var expected = oldPath();
        var actual = newPath();
        if (string.Equals(expected, actual, StringComparison.Ordinal)) return;

        int at = 0;
        while (at < expected.Length && at < actual.Length && expected[at] == actual[at]) at++;
        Assert.Fail(
            $"Sample \"{sample}\": the editor's converter and the old path differ, first at character {at}.\n" +
            $"--- input ---\n{Visible(input)}\n" +
            $"--- old path ---\n{Visible(expected)}\n" +
            $"--- editor converter ---\n{Visible(actual)}\n");
    }

    private static string DescribeSource(Func<List<RichParagraph>> source) => Describe(source());

    /// <summary>Control and non-ASCII characters as escapes, so two outputs that differ by one can be told apart in a log.</summary>
    private static string Visible(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            if (c == '\n') sb.Append("\\n\n");
            else if (c < ' ' || c > '~') sb.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
            else sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>Every field of every paragraph and run, one paragraph to a line.</summary>
    private static string Describe(List<RichParagraph> paragraphs)
    {
        var sb = new StringBuilder();
        sb.Append(paragraphs.Count.ToString(CultureInfo.InvariantCulture)).Append(" paragraphs\n");
        foreach (var p in paragraphs)
        {
            sb.Append("heading=").Append(p.Heading)
              .Append(" pre=").Append(p.Pre)
              .Append(" lang=").Append(Quoted(p.PreLanguage))
              .Append(" rule=").Append(p.Rule)
              .Append(" list=").Append(p.List)
              .Append(" level=").Append(p.ListLevel)
              .Append(" quote=").Append(p.QuoteDepth)
              .Append(" table=").Append(p.Table)
              .Append(" row=").Append(p.Row)
              .Append(" header=").Append(p.HeaderCell)
              .Append(" align=").Append(Quoted(p.CellAlign))
              .Append(" runs=").Append(p.Runs.Count);
            foreach (var r in p.Runs)
            {
                sb.Append(" {").Append(Quoted(r.Text))
                  .Append(r.Bold ? " B" : string.Empty)
                  .Append(r.Italic ? " I" : string.Empty)
                  .Append(r.Underline ? " U" : string.Empty)
                  .Append(r.Strike ? " S" : string.Empty)
                  .Append(r.Code ? " C" : string.Empty)
                  .Append(" link=").Append(Quoted(r.Link));
                if (r.Image is { } image)
                    sb.Append(" image src=").Append(Quoted(image.Src))
                      .Append(" alt=").Append(Quoted(image.Alt))
                      .Append(" width=").Append(image.Width?.ToString(CultureInfo.InvariantCulture) ?? "null")
                      .Append(" height=").Append(image.Height?.ToString(CultureInfo.InvariantCulture) ?? "null");
                sb.Append('}');
            }
            sb.Append('\n');
        }
        return sb.ToString();
    }

    private static string Quoted(string? text) =>
        text is null ? "null" : "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
}

using System;
using System.IO;
using System.Text;
using MimeKit;
using QuickMail.Helpers;
using QuickMail.Services;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Previews of HTML mail keep table cells and blocks apart (#1430): a newsletter's read "Total$88.10".
/// Every way QuickMail makes one itself gives the same spacing.
/// </summary>
public class HtmlPreviewTests
{
    public static TheoryData<string, string> Bodies() => new()
    {
        // Cells, with and without line breaks in the source, and with the optional end tags left out.
        { "<table><tr><td>Total</td><td>$88.10</td></tr></table>", "Total $88.10" },
        { "<table>\n<tr>\n<td>Total</td>\n<td>$88.10</td>\n</tr>\n</table>", "Total $88.10" },
        { "<table><tr><td>Total<td>$88.10</table>", "Total $88.10" },
        { "<table><tr><th>Item</th><th>Price</th></tr></table>", "Item Price" },
        { "<TABLE><TR><TD class=\"a\">Total</TD><TD>$88.10</TD></TR></TABLE>", "Total $88.10" },
        // Rows, line breaks and blocks.
        { "<table><tr><td>Tea</td></tr><tr><td>Milk</td></tr></table>", "Tea Milk" },
        { "one<br>two<br/>three", "one two three" },
        { "<div>one</div><div>two</div>", "one two" },
        { "<h1>Title</h1>Text", "Title Text" },
        { "<p>one</p><section>two</section>", "one two" },
        // Inline tags inside a word, and tags whose names start like a block's.
        { "<b>H</b>ello w<i>or</i>ld", "Hello world" },
        { "<td><span>Qu</span><font color=red>ick</font></td>", "Quick" },
        { "a<param>b", "ab" },
        // Never two spaces, whatever the source has.
        { "<table><tr><td> Total </td> <td>&nbsp;</td><td> $88.10 </td></tr></table>", "Total $88.10" },
    };

    [Theory]
    [MemberData(nameof(Bodies))]
    public void ThePreviewMadeFromTheStartOfAnImapBody(string body, string expected) =>
        Assert.Equal(expected, FromStart(Page(body), "utf-8"));

    [Theory]
    [MemberData(nameof(Bodies))]
    public void ThePreviewMadeFromAWholeBody(string body, string expected)
    {
        Assert.Equal(expected, ImapMailService.ExtractPreviewLines(HtmlPreview.ToText(Page(body)), 5));
        Assert.Equal(expected, MainViewModel.ExtractPreview("", Page(body), 5));
    }

    [Theory]
    [MemberData(nameof(Bodies))]
    public void ThePreviewOfAPop3Message(string body, string expected)
    {
        var message = new MimeMessage { Body = new TextPart("html") { Text = Page(body) } };
        Assert.Equal(expected, Pop3MailService.BuildSummary(Guid.NewGuid(), "u", message, "Inbox", false).Preview);
    }

    [Fact]
    public void APlainTextBodyIsStillPreferred() =>
        Assert.Equal("Plain words", MainViewModel.ExtractPreview("Plain\nwords", "<p>Other</p>", 3));

    [Theory]
    [InlineData("base64")]
    [InlineData("quoted-printable")]
    [InlineData("8bit")]
    public void TheStartOfABodyIsDecodedAsItWasSent(string encoding)
    {
        var html = Encoding.UTF8.GetBytes(Page("<td>Café</td><td>€5</td>"));
        var sent = encoding switch
        {
            "base64" => Encoding.ASCII.GetBytes(Convert.ToBase64String(html)),
            "quoted-printable" => Encoding.ASCII.GetBytes(Page("<td>Caf=C3=A9</td><td>=E2=82=AC5</td>")),
            _ => html,
        };
        Assert.Equal("Café €5", HtmlPreview.FromPartStart(HtmlType("utf-8"), encoding, new MemoryStream(sent)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void ACharacterCutShortAtTheEndLeavesTheRestAlone(int bytesOfTheEuroSign)
    {
        // The fetch stops at a byte count. With no charset label, one broken character at the end
        // would have the whole text read as windows-1252: "CafÃ©".
        var whole = Encoding.UTF8.GetBytes("<html><body><td>Café</td><td>€");
        var cut = whole[..(whole.Length - 3 + bytesOfTheEuroSign)];
        Assert.Equal("Café", HtmlPreview.FromPartStart(HtmlType(null), "8bit", new MemoryStream(cut)));
    }

    [Fact]
    public void AMislabeledWindows1252BodyReadsAsItDoesOpened()
    {
        byte[] body = [.. Encoding.ASCII.GetBytes("<html><body><td>It"), 0x92, .. Encoding.ASCII.GetBytes("s</td><td>on</td>")];
        Assert.Equal("It’s on", HtmlPreview.FromPartStart(HtmlType("iso-8859-1"), "8bit", new MemoryStream(body)));
    }

    private static string Page(string body) => "<html><head><style>td { color: red }</style></head><body>" + body + "</body></html>";

    private static ContentType HtmlType(string? charset)
    {
        var type = new ContentType("text", "html");
        if (charset != null) type.Charset = charset;
        return type;
    }

    private static string FromStart(string html, string charset) =>
        HtmlPreview.FromPartStart(HtmlType(charset), "8bit", new MemoryStream(Encoding.UTF8.GetBytes(html)));
}

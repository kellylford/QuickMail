using System;
using System.IO;
using System.Linq;
using System.Text;
using MimeKit;
using MimeKit.Text;
using QuickMail.Services;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Mail labeled iso-8859-1 or us-ascii, or unlabeled and not UTF-8, reads as windows-1252, as in browsers,
/// Thunderbird and Outlook (#1341). Other labels read as before, and nothing about the message changes.
/// </summary>
public class MimeTextTests
{
    private static MimeMessage Load(string raw)
    {
        using var stream = new MemoryStream(Encoding.ASCII.GetBytes(raw));
        return MimeMessage.Load(stream, TestContext.Current.CancellationToken);
    }

    private static string Single(string contentType, string qpBody) =>
        "From: a@example.com\r\nTo: b@example.com\r\nSubject: t\r\nMIME-Version: 1.0\r\n" +
        $"Content-Type: {contentType}\r\nContent-Transfer-Encoding: quoted-printable\r\n\r\n{qpBody}\r\n";

    [Theory]
    [InlineData("text/plain; charset=iso-8859-1")]
    [InlineData("text/plain; charset=\"ISO-8859-1\"")]
    [InlineData("text/plain; charset=latin1")]
    [InlineData("text/plain; charset=us-ascii")]
    [InlineData("text/plain")]
    [InlineData("text/plain; charset=unknown-8bit")]
    [InlineData("text/plain; charset=x-unknown")]
    [InlineData("text/plain; charset=iso88591")]
    [InlineData("text/plain; charset=ISO8859_1")]
    public void OutlooksQuotesDashesAndEuroRead(string contentType)
    {
        var detail = Pop3MailService.BuildDetail(Guid.NewGuid(), "u",
            Load(Single(contentType, "it=92s =93done=94 =96 =80")), "Inbox", isRead: true);

        Assert.Equal("it’s “done” – €", detail.PlainTextBody.TrimEnd());
    }

    [Theory]
    [InlineData("text/plain; charset=iso-8859-1", "Caf=E9 cr=E8me", "Café crème")]   // Latin-1 letters are the same in windows-1252
    [InlineData("text/plain", "Caf=C3=A9", "Café")]                                          // unlabeled UTF-8 stays UTF-8
    [InlineData("text/plain; charset=utf-8", "=E2=80=99", "’")]
    [InlineData("text/plain; charset=us-ascii", "Caf=C3=A9", "Café")]                       // mislabeled UTF-8 stays UTF-8
    [InlineData("text/plain; charset=windows-1256", "=DA=D2=ED", "عزي")]           // other legacy labels as before
    public void OtherTextReadsAsBefore(string contentType, string qp, string expected)
    {
        var detail = Pop3MailService.BuildDetail(Guid.NewGuid(), "u", Load(Single(contentType, qp)), "Inbox", isRead: true);

        Assert.Equal(expected, detail.PlainTextBody.TrimEnd());
    }

    private const string Alternative =
        "From: a@example.com\r\nTo: b@example.com\r\nSubject: t\r\nMIME-Version: 1.0\r\n" +
        "Content-Type: multipart/mixed; boundary=\"m\"\r\n\r\n" +
        "--m\r\nContent-Type: multipart/alternative; boundary=\"a\"\r\n\r\n" +
        "--a\r\nContent-Type: text/plain; charset=iso-8859-1\r\nContent-Transfer-Encoding: quoted-printable\r\n\r\nplain =93one=94\r\n" +
        "--a\r\nContent-Type: text/html; charset=iso-8859-1\r\nContent-Transfer-Encoding: quoted-printable\r\n\r\n<p>html =93two=94</p>\r\n" +
        "--a--\r\n" +
        "--m\r\nContent-Type: text/plain; charset=iso-8859-1\r\nContent-Disposition: attachment; filename=notes.txt\r\n" +
        "Content-Transfer-Encoding: quoted-printable\r\n\r\nattached =93three=94\r\n" +
        "--m--\r\n";

    [Fact]
    public void TheBodyPartsAreTheOnesMimeKitChooses()
    {
        var message = Load(Alternative);

        var plain = MimeText.Body(message, TextFormat.Plain);
        var html = MimeText.Body(message, TextFormat.Html);

        Assert.StartsWith("plain “one”", plain, StringComparison.Ordinal);
        Assert.StartsWith("<p>html “two”</p>", html, StringComparison.Ordinal);
        Assert.Equal(message.TextBody!.Replace("\u0093", "“").Replace("\u0094", "”"), plain);
    }

    [Theory]
    [InlineData("", "it=92s a flowed=20\r\nline", "it’s a flowed line")]
    [InlineData("; delsp=yes", "it=92s a flowed =20\r\nline", "it’s a flowed line")]
    public void FlowedTextIsUnflowedAsMimeKitDoes(string delsp, string qp, string expected)
    {
        var detail = Pop3MailService.BuildDetail(Guid.NewGuid(), "u",
            Load(Single("text/plain; charset=iso-8859-1; format=flowed" + delsp, qp)), "Inbox", isRead: true);

        Assert.Equal(expected, detail.PlainTextBody.TrimEnd());
    }

    [Fact]
    public void WhenTheChosenPartDiffersMimeKitsTextIsKept()
    {
        // MimeKit picks an alternative's last HTML part even when it is marked as an attachment; Find
        // doesn't, so the texts differ and MimeKit's reading stands.
        const string raw =
            "From: a@example.com\r\nTo: b@example.com\r\nSubject: t\r\nMIME-Version: 1.0\r\n" +
            "Content-Type: multipart/alternative; boundary=\"a\"\r\n\r\n" +
            "--a\r\nContent-Type: text/html; charset=iso-8859-1\r\nContent-Transfer-Encoding: quoted-printable\r\n\r\n<p>first =93one=94</p>\r\n" +
            "--a\r\nContent-Type: text/html; charset=iso-8859-1\r\nContent-Disposition: attachment; filename=x.html\r\n" +
            "Content-Transfer-Encoding: quoted-printable\r\n\r\n<p>second =93two=94</p>\r\n--a--\r\n";
        var message = Load(raw);

        Assert.Equal(message.HtmlBody, MimeText.Body(message, TextFormat.Html));
    }

    [Fact]
    public void ReadingChangesNothingInTheMessage()
    {
        var message = Load(Alternative);
        using var before = new MemoryStream();
        message.WriteTo(before, TestContext.Current.CancellationToken);

        Pop3MailService.BuildDetail(Guid.NewGuid(), "u", message, "Inbox", isRead: true);
        using var after = new MemoryStream();
        message.WriteTo(after, TestContext.Current.CancellationToken);

        Assert.Equal(before.ToArray(), after.ToArray());
        Assert.All(message.BodyParts.OfType<TextPart>(), p => Assert.Equal("iso-8859-1", p.ContentType.Charset));
    }

    [Fact]
    public void AnImapPartIsReadTheSameWay()
    {
        var part = Assert.IsType<TextPart>(Load(Single("text/plain; charset=iso-8859-1", "it=92s")).Body);

        Assert.Equal("it’s", MimeText.Read(part).TrimEnd());
    }

    [Theory]
    [InlineData("ISO-8859-1", true)]
    [InlineData("us-ascii", true)]
    [InlineData("ANSI_X3.4-1968", true)]
    [InlineData("iso88591", true)]
    [InlineData("ISO8859_1", true)]
    [InlineData("windows-1252", false)]
    [InlineData("utf-8", false)]
    [InlineData("iso-8859-15", false)]
    [InlineData(null, false)]
    public void TheLabelsReadAsWindows1252(string? charset, bool expected) =>
        Assert.Equal(expected, MimeText.ReadsAsWindows1252(charset));
}

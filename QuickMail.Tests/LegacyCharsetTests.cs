using System.IO;
using System.Text;
using MimeKit;
using QuickMail.Services;
using System;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Mail labelled with a legacy Windows code page decodes in that code page, not as Latin-1 (#1280).
/// .NET leaves those code pages out until <see cref="CodePagesEncodingProvider"/> is registered, which
/// <see cref="MimeParsing"/> does when the assembly loads.
/// </summary>
public class LegacyCharsetTests
{
    // The test message from #1280: multipart/alternative, both parts windows-1256 and quoted-printable.
    private const string Windows1256Message =
        "From: Sender <sender@example.com>\r\n" +
        "To: test@example.com\r\n" +
        "Subject: windows-1256 test\r\n" +
        "Date: Thu, 17 Dec 2026 14:00:00 +0000\r\n" +
        "MIME-Version: 1.0\r\n" +
        "Content-Type: multipart/alternative; boundary=\"=_boundary_test_1256\"\r\n" +
        "\r\n" +
        "--=_boundary_test_1256\r\n" +
        "Content-Type: text/plain; charset=\"windows-1256\"\r\n" +
        "Content-Transfer-Encoding: quoted-printable\r\n" +
        "\r\n" +
        "Dear Customer,\r\n" +
        "=DA=D2=ED=D2=ED =C7=E1=DA=E3=ED=E1=A1\r\n" +
        "Thank you for contacting us.\r\n" +
        "\r\n" +
        "--=_boundary_test_1256\r\n" +
        "Content-Type: text/html; charset=\"windows-1256\"\r\n" +
        "Content-Transfer-Encoding: quoted-printable\r\n" +
        "\r\n" +
        "<html><head><meta http-equiv=3D\"Content-Type\" content=3D\"text/html; charset=\r\n" +
        "=3Dwindows-1256\"></head><body>\r\n" +
        "<p>Dear Customer,</p>\r\n" +
        "<p dir=3D\"rtl\">=DA=D2=ED=D2=ED =C7=E1=DA=E3=ED=E1=A1</p>\r\n" +
        "</body></html>\r\n" +
        "\r\n" +
        "--=_boundary_test_1256--\r\n";

    private static MimeMessage Load(string raw)
    {
        using var stream = new MemoryStream(Encoding.ASCII.GetBytes(raw));
        return MimeMessage.Load(stream, TestContext.Current.CancellationToken);
    }

    [Fact]
    public void ArabicInWindows1256ReadsAsArabicInBothParts()
    {
        var detail = Pop3MailService.BuildDetail(Guid.NewGuid(), "u", Load(Windows1256Message), "Inbox", isRead: true);

        Assert.Contains("عزيزي العميل،", detail.PlainTextBody, StringComparison.Ordinal);
        Assert.Contains("عزيزي العميل،", detail.HtmlBody, StringComparison.Ordinal);
        Assert.DoesNotContain("ÚÒíÒí", detail.PlainTextBody, StringComparison.Ordinal);
        Assert.Contains("Dear Customer,", detail.PlainTextBody, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("windows-1251", "=CF=F0=E8=E2=E5=F2", "Привет")]   // Cyrillic
    [InlineData("windows-1255", "=F9=EC=E5=ED", "שלום")]           // Hebrew
    [InlineData("windows-1250", "=8Ailer", "Šiler")]               // Central European
    [InlineData("windows-1252", "it=92s =93done=94 =96 =80", "it’s “done” – €")] // Western: Outlook's quotes and dashes
    [InlineData("koi8-r", "=F0=D2=C9=D7=C5=D4", "Привет")]         // Russian, KOI8-R
    [InlineData("shift_jis", "=82=B1=82=F1=82=C9=82=BF=82=CD", "こんにちは")] // Japanese
    [InlineData("big5", "=A4=A4=A4=E5", "中文")]                     // Traditional Chinese
    [InlineData("ks_c_5601-1987", "=BE=C8=B3=E7", "안녕")]          // Korean, as Outlook labels it
    [InlineData("windows-874","=CA=C7=D1=CA=B4=D5", "สวัสดี")]      // Thai
    public void OtherWindowsCodePagesDecodeInTheirOwnCharset(string charset, string encoded, string expected)
    {
        var raw = "From: a@example.com\r\nTo: b@example.com\r\nSubject: t\r\nMIME-Version: 1.0\r\n" +
                  $"Content-Type: text/plain; charset=\"{charset}\"\r\n" +
                  "Content-Transfer-Encoding: quoted-printable\r\n\r\n" +
                  encoded + "\r\n";

        var detail = Pop3MailService.BuildDetail(Guid.NewGuid(), "u", Load(raw), "Inbox", isRead: true);

        Assert.Equal(expected, detail.PlainTextBody.Trim());
    }
}

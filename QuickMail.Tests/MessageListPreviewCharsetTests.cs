using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using MimeKit;
using QuickMail.Models;
using QuickMail.Services;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The message list's preview for mail labeled iso-8859-1 (#1341 follow-up). The opened body was read as
/// windows-1252, but the preview is decoded by MailKit (or by the server's IMAP PREVIEW) before QuickMail
/// sees it, as Latin-1, so the row and its accessible name held C1 control characters (U+0093 U+0094
/// U+0092 U+0096 U+0080) where the curly quotes, apostrophe, dash and euro sign belong (0.8.84 build 3
/// acceptance). Screen readers read "arent".
/// </summary>
public class MessageListPreviewCharsetTests
{
    private const string Expected8Bit = "She said “hello” and it’s 10–12 euros, about €15.";
    private const string ExpectedQp = "The “quarterly” numbers aren’t final – budget is €20k.";

    // Built from bytes, as the acceptance messages were: 0x93 0x94 0x92 0x96 0x80 in an 8bit body.
    private static MimeMessage Load(byte[] raw)
    {
        using var stream = new MemoryStream(raw);
        return MimeMessage.Load(stream, TestContext.Current.CancellationToken);
    }

    private static byte[] EightBitMessage()
    {
        var head = Encoding.ASCII.GetBytes(
            "From: a@example.com\r\nTo: b@example.com\r\nSubject: Western European test 8bit\r\nMIME-Version: 1.0\r\n" +
            "Content-Type: text/plain; charset=\"iso-8859-1\"\r\nContent-Transfer-Encoding: 8bit\r\n\r\n");
        var body = Encoding.GetEncoding(1252).GetBytes(Expected8Bit + "\r\n");
        return [.. head, .. body];
    }

    private static byte[] QuotedPrintableMessage() => Encoding.ASCII.GetBytes(
        "From: a@example.com\r\nTo: b@example.com\r\nSubject: Western European test QP\r\nMIME-Version: 1.0\r\n" +
        "Content-Type: text/plain; charset=\"iso-8859-1\"\r\nContent-Transfer-Encoding: quoted-printable\r\n\r\n" +
        "The =93quarterly=94 numbers aren=92t final =96 budget is =8020k.\r\n");

    public MessageListPreviewCharsetTests()
    {
        // QuickMail registers the legacy code pages when its assembly loads (MimeParsing, #1280), but
        // these tests build windows-1252 bytes before touching any QuickMail type.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    [Fact]
    public void AnEightBitPartDecodedAsLatin1IsRepaired()
    {
        var part = Assert.IsType<TextPart>(Load(EightBitMessage()).Body);
        // What MailKit's preview gets: MimeKit's own reading of an iso-8859-1 part, which is Latin-1.
        var latin1 = part.Text.TrimEnd();
        Assert.Contains('\u0093', latin1);   // the garbled text the row used to carry

        Assert.Equal(Expected8Bit, MimeText.RepairC1(latin1));
    }

    [Fact]
    public void AQuotedPrintablePartDecodedAsLatin1IsRepaired()
    {
        var part = Assert.IsType<TextPart>(Load(QuotedPrintableMessage()).Body);
        var latin1 = part.Text.TrimEnd();
        Assert.Contains('\u0080', latin1);

        Assert.Equal(ExpectedQp, MimeText.RepairC1(latin1));
    }

    [Fact]
    public void TheRepairedPreviewMatchesTheOpenedBody()
    {
        // The row and the reading pane read the same message the same way.
        var message = Load(EightBitMessage());
        var body = MimeText.Body(message, MimeKit.Text.TextFormat.Plain)!.TrimEnd();
        var part = Assert.IsType<TextPart>(message.Body);

        Assert.Equal(body, MimeText.RepairC1(part.Text.TrimEnd()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Plain ASCII preview")]
    [InlineData("Café crème, Straße")]                     // correct Latin-1 letters
    [InlineData("“Already” right – €5")]               // already decoded correctly
    [InlineData("日本語 Привет")] // other scripts
    public void TextWithoutC1CharactersIsReturnedUnchanged(string text)
    {
        Assert.Same(text, MimeText.RepairC1(text));
    }

    [Fact]
    public void NullGivesEmpty()
    {
        Assert.Equal(string.Empty, MimeText.RepairC1(null));
    }

    [Fact]
    public void EveryC1CharacterMapsAsWindows1252DecodesItsByte()
    {
        var c1 = new string(Enumerable.Range(0x80, 0x20).Select(i => (char)i).ToArray());
        var bytes = Enumerable.Range(0x80, 0x20).Select(i => (byte)i).ToArray();

        Assert.Equal(Encoding.GetEncoding(1252).GetString(bytes), MimeText.RepairC1(c1));
    }

    [Fact]
    public async Task ACachedPreviewFromBeforeTheFixIsRepairedWhenLoaded()
    {
        // Previews cached by 0.8.84 build 3 and earlier hold the C1 characters. They are repaired as
        // they are read, so the list is right at once, without downloading anything again.
        var tempDir = Path.Combine(Path.GetTempPath(), $"QuickMailTests-{Guid.NewGuid():N}");
        var store = new LocalStoreService(new ProfileContext(tempDir));
        store.Initialize();
        var garbled = "The \u0093quarterly\u0094 numbers aren\u0092t final \u0096 budget is \u008020k.";

        await store.UpsertSummariesAsync([new MailMessageSummary
        {
            MessageId = "1", AccountId = Guid.NewGuid(), FolderName = "Inbox",
            From = "Chris Novak", Subject = "Western European test QP",
            Date = DateTimeOffset.UtcNow, Preview = garbled,
        }]);
        var loaded = await store.LoadAllSummariesAsync();

        Assert.Equal(ExpectedQp, Assert.Single(loaded).Preview);
    }
}

using System.Diagnostics;
using MimeKit;
using QuickMail.Models;
using QuickMail.Services;

namespace QuickMail.IntegrationTests;

/// <summary>
/// Full headers in Message Properties (#1155), against a real IMAP server: <c>GetRawHeadersAsync</c>
/// returns the message's header block and nothing of its body, leaves <c>\Seen</c> unset, and says the
/// message is unavailable, rather than failing some other way, when its UID is gone.
/// </summary>
[Collection(GreenMailCollection.Name)]
public sealed class FullHeadersTests
{
    private readonly GreenMailFixture _greenMail;

    public FullHeadersTests(GreenMailFixture greenMail) => _greenMail = greenMail;

    [Fact]
    public async Task ImapReturnsTheHeaderBlock_WithoutTheBody_AndLeavesItUnread()
    {
        _greenMail.RequireServers();
        var ct = TestContext.Current.CancellationToken;
        var account = _greenMail.CreateAccount("fullheaders");

        await SendAsync(account.Username, "Full headers test", ct);

        using var imap = new ImapMailService(new NoOpOAuthService());
        await imap.ConnectAsync(account, "pw", ct);
        try
        {
            var message = Assert.Single(await WaitForMessagesAsync(imap, account.Id, 1, ct));
            Assert.False(message.IsRead);

            var headers = await imap.GetRawHeadersAsync(account.Id, "INBOX", message.MessageId, ct);

            Assert.False(headers.Truncated);
            Assert.Contains("Subject: Full headers test", headers.Raw);
            Assert.Contains("X-QuickMail-Test: full-headers", headers.Raw);
            Assert.Contains("From: seeder@example.test", headers.Raw);
            Assert.DoesNotContain("BODY-MARKER", headers.Raw);
            Assert.False(headers.Raw.EndsWith('\n'), "the blank line ending the headers is not included");

            var after = Assert.Single(await imap.GetMessageSummariesAsync(account.Id, "INBOX", 10, ct));
            Assert.False(after.IsRead, "Fetching the headers marked the message read.");
        }
        finally
        {
            await imap.DisconnectAsync(account.Id, ct);
        }
    }

    [Fact]
    public async Task ImapGoneUid_IsUnavailable()
    {
        _greenMail.RequireServers();
        var ct = TestContext.Current.CancellationToken;
        var account = _greenMail.CreateAccount("fullheadersgone");

        using var imap = new ImapMailService(new NoOpOAuthService());
        await imap.ConnectAsync(account, "pw", ct);
        try
        {
            await Assert.ThrowsAsync<MessageOriginalUnavailableException>(() =>
                imap.GetRawHeadersAsync(account.Id, "INBOX", "999999", ct));
        }
        finally
        {
            await imap.DisconnectAsync(account.Id, ct);
        }
    }

    private static async Task<List<MailMessageSummary>> WaitForMessagesAsync(
        ImapMailService imap, Guid accountId, int count, CancellationToken ct)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < TimeSpan.FromSeconds(15))
        {
            var summaries = await imap.GetMessageSummariesAsync(accountId, "INBOX", 10, ct);
            if (summaries.Count >= count)
                return summaries;
            await Task.Delay(250, ct);
        }
        throw new TimeoutException($"Expected {count} messages in the GreenMail INBOX.");
    }

    private static async Task SendAsync(string recipient, string subject, CancellationToken ct)
    {
        var message = new MimeMessage
        {
            Subject = subject,
            Body = new TextPart("plain") { Text = "BODY-MARKER: this text is in the body, not the headers." },
        };
        message.From.Add(MailboxAddress.Parse("seeder@example.test"));
        message.To.Add(MailboxAddress.Parse(recipient));
        message.Headers.Add("X-QuickMail-Test", "full-headers");

        using var smtp = new MailKit.Net.Smtp.SmtpClient();
        await smtp.ConnectAsync(GreenMailFixture.Host, GreenMailFixture.SmtpPort, MailKit.Security.SecureSocketOptions.None, ct);
        await smtp.SendAsync(new MailKit.SendRequest(message), ct);
        await smtp.DisconnectAsync(quit: true, ct);
    }
}

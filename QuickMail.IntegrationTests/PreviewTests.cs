using System.Diagnostics;
using MimeKit;
using QuickMail.Models;
using QuickMail.Services;

namespace QuickMail.IntegrationTests;

/// <summary>
/// The message list's preview of an HTML-only message from a real IMAP server without PREVIEW (#1430).
/// MailKit makes that preview from the start of the body, and <see cref="PreviewImapClient"/> makes it
/// again from the same bytes; only a real fetch shows that MailKit hands them over in the order relied on.
/// </summary>
[Collection(GreenMailCollection.Name)]
public sealed class PreviewTests(GreenMailFixture greenMail)
{
    [Fact]
    public async Task EachMessagesPreviewKeepsItsTableCellsApart()
    {
        greenMail.RequireServers();
        var ct = TestContext.Current.CancellationToken;
        var account = greenMail.CreateAccount("previews");

        await SendAsync(account.Username, "table", new TextPart("html")
            { Text = "<html><body><table><tr><td>Total</td><td>$88.10</td></tr></table></body></html>" }, ct);
        await SendAsync(account.Username, "second", new TextPart("html")
            { Text = "<html><body><div>Caf\u00e9</div><div><b>o</b>pen</div></body></html>" }, ct);
        await SendAsync(account.Username, "both", new MultipartAlternative
        {
            new TextPart("plain") { Text = "Plain part" },
            new TextPart("html") { Text = "<html><body><td>Html</td><td>part</td></body></html>" },
        }, ct);

        using var imap = new ImapMailService(new NoOpOAuthService());
        await imap.ConnectAsync(account, "pw", ct);
        try
        {
            List<MailMessageSummary> rows = [];
            var waited = Stopwatch.StartNew();
            while (rows.Count < 3)
            {
                Assert.True(waited.Elapsed < TimeSpan.FromSeconds(15), $"only {rows.Count} of 3 messages arrived");
                rows = await imap.GetMessageSummariesAsync(account.Id, "INBOX", 10, ct);
                if (rows.Count < 3) await Task.Delay(250, ct);
            }

            Assert.Equal("Total $88.10", rows.Single(r => r.Subject == "table").Preview);
            Assert.Equal("Caf\u00e9 open", rows.Single(r => r.Subject == "second").Preview);
            Assert.Equal("Plain part", rows.Single(r => r.Subject == "both").Preview.Trim());
        }
        finally
        {
            await imap.DisconnectAsync(account.Id, ct);
        }
    }

    private static async Task SendAsync(string recipient, string subject, MimeEntity body, CancellationToken ct)
    {
        using var message = new MimeMessage { Subject = subject, Body = body };
        message.From.Add(MailboxAddress.Parse("seeder@example.test"));
        message.To.Add(MailboxAddress.Parse(recipient));
        using var smtp = new MailKit.Net.Smtp.SmtpClient();
        await smtp.ConnectAsync(GreenMailFixture.Host, GreenMailFixture.SmtpPort, MailKit.Security.SecureSocketOptions.None, ct);
        await smtp.SendAsync(new MailKit.SendRequest(message), ct);
        await smtp.DisconnectAsync(quit: true, ct);
    }
}

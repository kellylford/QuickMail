using MailKit;
using MailKit.Net.Imap;
using MailKit.Security;
using MimeKit;
using QuickMail.Models;
using QuickMail.Services;

namespace QuickMail.IntegrationTests;

/// <summary>
/// "What is newer than UID n?" against a real IMAP server (#1385). The request goes out as <c>n+1:*</c>,
/// which a server answers with the folder's last message when nothing is newer.
/// </summary>
[Collection(GreenMailCollection.Name)]
public sealed class NewerThanTests
{
    private readonly GreenMailFixture _greenMail;

    public NewerThanTests(GreenMailFixture greenMail) => _greenMail = greenMail;

    [Fact]
    public async Task OnlyMessagesAboveTheUidComeBack()
    {
        _greenMail.RequireServers();
        var ct = TestContext.Current.CancellationToken;
        var account = _greenMail.CreateAccount("newerthan");

        // The last message by UID is not the newest by date, as when an older message is moved in.
        await AppendAsync(account, "newest", daysAgo: 1, ct);
        await AppendAsync(account, "last in", daysAgo: 5, ct);

        using var imap = new ImapMailService(new NoOpOAuthService());
        await imap.ConnectAsync(account, "pw", ct);
        try
        {
            var all  = await imap.GetMessagesSinceAsync(account.Id, "INBOX", "0", 10, ct);
            var last = all.Single(m => m.Subject == "last in").MessageId;
            Assert.Equal(2, all.Count);

            Assert.Empty(await imap.GetMessagesSinceAsync(account.Id, "INBOX", last, 10, ct));

            await AppendAsync(account, "delayed", daysAgo: 9, ct);
            var newer = await imap.GetMessagesSinceAsync(account.Id, "INBOX", last, 10, ct);
            Assert.Equal("delayed", Assert.Single(newer).Subject);
        }
        finally
        {
            await imap.DisconnectAsync(account.Id, ct);
        }
    }

    [Fact]
    public async Task AFolderListingGivesEveryIdAndWhichAreUnread()
    {
        _greenMail.RequireServers();
        var ct = TestContext.Current.CancellationToken;
        var account = _greenMail.CreateAccount("folderlisting");
        using var imap = new ImapMailService(new NoOpOAuthService());
        await imap.ConnectAsync(account, "pw", ct);
        try
        {
            var empty = await imap.ListFolderAsync(account.Id, "INBOX", ct);
            Assert.Empty(empty.Ids);
            Assert.NotNull(empty.UnreadIds);

            await AppendAsync(account, "read", daysAgo: 1, ct);
            await AppendAsync(account, "unread", daysAgo: 2, ct);
            var all = await imap.GetMessagesSinceAsync(account.Id, "INBOX", "0", 10, ct);
            string Id(string subject) => all.Single(m => m.Subject == subject).MessageId;
            await imap.MarkReadAsync(account.Id, "INBOX", Id("read"), ct);

            var listing = await imap.ListFolderAsync(account.Id, "INBOX", ct);

            Assert.Equal([Id("read"), Id("unread")], listing.Ids);
            Assert.Equal([Id("unread")], listing.UnreadIds!);
            await Assert.ThrowsAnyAsync<Exception>(() => imap.ListFolderAsync(account.Id, "NoSuchFolder", ct));
        }
        finally
        {
            await imap.DisconnectAsync(account.Id, ct);
        }
    }

    private static async Task AppendAsync(AccountModel account, string subject, int daysAgo, CancellationToken ct)
    {
        var date = DateTimeOffset.UtcNow.AddDays(-daysAgo);
        var message = new MimeMessage { Subject = subject, Date = date, Body = new TextPart("plain") { Text = "Seeded." } };
        message.From.Add(MailboxAddress.Parse("seeder@example.test"));
        message.To.Add(MailboxAddress.Parse(account.Username));

        using var client = new ImapClient();
        await client.ConnectAsync(GreenMailFixture.Host, GreenMailFixture.ImapPort, SecureSocketOptions.None, ct);
        await client.AuthenticateAsync(account.Username, "pw", ct);
        await client.Inbox!.AppendAsync(new AppendRequest(message, MessageFlags.None, date), ct);
        await client.DisconnectAsync(quit: true, ct);
    }
}

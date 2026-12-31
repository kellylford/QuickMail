using System;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using QuickMail.Models;
using QuickMail.Services;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Gate for tests that <b>add a root certificate to this computer's trust store</b> while they run.
/// Opt-in with <c>QUICKMAIL_RUN_TRUST_STORE_TESTS=1</c>, for a CI runner or a test VM only: never set
/// it on a computer someone uses. CI sets it, and fails if they did not run. Needs administrator rights.
/// </summary>
internal static class TrustStoreTests
{
    public const string EnvVar = "QUICKMAIL_RUN_TRUST_STORE_TESTS";

    public const string SkipReason =
        "Adds a root certificate to the computer's trust store while it runs — set QUICKMAIL_RUN_TRUST_STORE_TESTS=1 "
      + "on a CI runner or in a test VM only. CI runs it.";

    /// <summary>Read by xUnit's <c>SkipUnless</c> at execution time. Must stay public and static.</summary>
    public static bool Enabled =>
        string.Equals(Environment.GetEnvironmentVariable(EnvVar), "1", StringComparison.Ordinal);
}

/// <summary>
/// The reported failure (#1503) from end to end: the app's own IMAP, POP3 and SMTP services, unaltered,
/// against a server whose certificate comes from a root Windows trusts and gives no way to check
/// revocation. That is what an antivirus program's mail scanning is believed to present.
/// </summary>
public class CertificateRevocationTrustStoreTests
{
    [Theory(Skip = TrustStoreTests.SkipReason,
            SkipUnless = nameof(TrustStoreTests.Enabled), SkipType = typeof(TrustStoreTests))]
    [InlineData("IMAP", false)]
    [InlineData("POP3", false)]
    [InlineData("SMTP", false)]
    [InlineData("IMAP", true)]
    public async Task TheRealServicesExplainIt(string protocol, bool expired)
    {
        using var server = new TlsTestServer(expired: expired);
        using var store = new X509Store(StoreName.Root, StoreLocation.LocalMachine);
        store.Open(OpenFlags.ReadWrite);
        // A run that was killed never reached its finally.
        foreach (var left in store.Certificates.Where(c => c.Subject.StartsWith(TlsTestServer.RootSubject, StringComparison.Ordinal)))
            store.Remove(left);
        store.Add(server.Root);
        try
        {
            var account = new AccountModel
            {
                Username = "me@example.com", AuthType = AuthType.Password,
                BackendKind = protocol == "POP3" ? BackendKind.Pop3Smtp : BackendKind.ImapSmtp,
                ImapHost = TlsTestServer.Host, ImapPort = server.Port, ImapUseSsl = true,
                Pop3Host = TlsTestServer.Host, Pop3Port = server.Port, Pop3UseSsl = true,
                SmtpHost = TlsTestServer.Host, SmtpPort = server.Port, SmtpUseSsl = true,
            };

            var ex = await Record.ExceptionAsync(() => ConnectAsync(protocol, account, TestContext.Current.CancellationToken));

            Assert.NotNull(ex);
            TestContext.Current.TestOutputHelper?.WriteLine(ex.ToString());
            if (expired)
            {
                Assert.False(CertificateRevocation.IsCause(ex));
                Assert.IsType<MailKit.Security.SslHandshakeException>(ex);
                return;
            }
            Assert.Equal(CertificateRevocation.Explanation, CertificateRevocation.Message(ex));
            // The text in the report, so this is that failure and not a similar one. Windows words it in
            // its own language; the machines this runs on are English.
            Assert.Contains("The revocation function was unable to check revocation for the certificate.",
                ex.InnerException!.Message, StringComparison.Ordinal);
        }
        finally
        {
            store.Remove(server.Root);
        }
    }

    private static async Task ConnectAsync(string protocol, AccountModel account, CancellationToken ct)
    {
        switch (protocol)
        {
            case "IMAP":
                using (var imap = new ImapMailService(new StubOAuthService()))
                    await imap.ConnectAsync(account, "secret", ct);
                break;
            case "POP3":
                await new Pop3MailService(new StubLocalStoreService()).ConnectAsync(account, "secret", ct);
                break;
            default:
                await new SmtpService(new StubOAuthService(), new StubSmtpService()).VerifyAsync(account, "secret", ct);
                break;
        }
    }
}

using System;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using System.Threading.Tasks;
using MailKit.Net.Imap;
using MailKit.Net.Pop3;
using MailKit.Net.Smtp;
using MailKit.Security;
using QuickMail.Services;
using Xunit;
using static System.Security.Cryptography.X509Certificates.X509ChainStatusFlags;

namespace QuickMail.Tests;

/// <summary>
/// A certificate whose only problem is that revocation could not be checked is still refused, and is
/// explained (#1503); any other problem keeps MailKit's own message. The handshakes are real, with
/// MailKit's own clients: the test's root is trusted for that one connection, through the client's
/// chain policy, so nothing is added to this computer's certificate store.
/// <see cref="CertificateRevocationTrustStoreTests"/> does the same with a root Windows trusts.
/// </summary>
public class CertificateRevocationTests
{
    private static SslClientAuthenticationOptions Trusting(SslClientAuthenticationOptions options, X509Certificate2? root)
    {
        if (root is null) return options;
        // As SslStream builds it for CertificateRevocationCheckMode.Online, but for the trusted root.
        options.CertificateChainPolicy = new X509ChainPolicy
        {
            RevocationMode = options.CertificateRevocationCheckMode,
            RevocationFlag = X509RevocationFlag.ExcludeRoot,
            TrustMode = X509ChainTrustMode.CustomRootTrust,
            CustomTrustStore = { root },
        };
        return options;
    }

    private sealed class TrustingImap(X509Certificate2? root) : ImapClient
    {
        protected override SslClientAuthenticationOptions GetSslClientAuthenticationOptions(string host, RemoteCertificateValidationCallback callback)
            => Trusting(base.GetSslClientAuthenticationOptions(host, callback), root);
    }

    private sealed class TrustingPop3(X509Certificate2? root) : Pop3Client
    {
        protected override SslClientAuthenticationOptions GetSslClientAuthenticationOptions(string host, RemoteCertificateValidationCallback callback)
            => Trusting(base.GetSslClientAuthenticationOptions(host, callback), root);
    }

    private sealed class TrustingSmtp(X509Certificate2? root) : SmtpClient
    {
        protected override SslClientAuthenticationOptions GetSslClientAuthenticationOptions(string host, RemoteCertificateValidationCallback callback)
            => Trusting(base.GetSslClientAuthenticationOptions(host, callback), root);
    }

    private static async Task<Exception> ConnectAsync(string protocol, TlsTestServer server, bool trusted = true, bool acceptInvalid = false)
    {
        var root = trusted ? server.Root : null;
        using MailKit.MailService client = protocol switch
        {
            "IMAP" => new TrustingImap(root),
            "POP3" => new TrustingPop3(root),
            _      => new TrustingSmtp(root),
        };
        var ex = await Record.ExceptionAsync(() => CertificateRevocation.ConnectAsync(client, TlsTestServer.Host, server.Port,
            server.StartTls ? SecureSocketOptions.StartTls : SecureSocketOptions.SslOnConnect, acceptInvalid, TestContext.Current.CancellationToken));
        Assert.False(client.IsConnected);
        Assert.NotNull(ex);
        return ex;
    }

    [Theory]
    [InlineData("IMAP", false)]
    [InlineData("POP3", false)]
    [InlineData("SMTP", false)]
    [InlineData("IMAP", true)]
    [InlineData("POP3", true)]
    [InlineData("SMTP", true)]
    public async Task RevocationThatCannotBeCheckedIsRefusedAndExplained(string protocol, bool startTls)
    {
        using var server = new TlsTestServer(startTls: startTls ? protocol : null);

        var ex = await ConnectAsync(protocol, server);

        Assert.Equal(1, server.Handshakes);   // it got as far as TLS, with STARTTLS too

        Assert.IsType<RevocationNotCheckedException>(ex);
        Assert.Equal(CertificateRevocation.ShortSentence, ex.Message);
        Assert.Equal(CertificateRevocation.Explanation, CertificateRevocation.Message(ex));
        Assert.IsType<SslHandshakeException>(ex.InnerException);   // MailKit's own reasons, for the log
        Assert.True(ConnectionFailure.IsConnectionFailure(ex, TestContext.Current.CancellationToken));   // offline and retried, as before
    }

    [Theory]
    [InlineData("expired")]
    [InlineData("wrong name")]
    [InlineData("untrusted")]
    public async Task ACertificateWithAnotherProblemKeepsItsOwnMessage(string problem)
    {
        using var server = new TlsTestServer(
            certificateName: problem == "wrong name" ? "mail.example.com" : TlsTestServer.Host, expired: problem == "expired");

        var ex = await ConnectAsync("IMAP", server, trusted: problem != "untrusted");

        Assert.IsType<SslHandshakeException>(ex);   // exactly: not the derived type
        Assert.False(CertificateRevocation.IsCause(ex));
        Assert.DoesNotContain(CertificateRevocation.Explanation, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AcceptingInvalidCertificatesStillGetsPastTheHandshake()
    {
        using var server = new TlsTestServer(expired: true);

        var ex = await ConnectAsync("IMAP", server, trusted: false, acceptInvalid: true);

        Assert.IsType<ImapProtocolException>(ex);   // the server's greeting, read over the accepted connection
    }

    [Theory]
    [InlineData(RevocationStatusUnknown, true)]
    [InlineData(OfflineRevocation, true)]
    [InlineData(RevocationStatusUnknown | OfflineRevocation, true)]
    [InlineData(NoError, false)]
    [InlineData(Revoked, false)]
    [InlineData(RevocationStatusUnknown | Revoked, false)]
    [InlineData(RevocationStatusUnknown | UntrustedRoot, false)]
    [InlineData(RevocationStatusUnknown | OfflineRevocation | NotTimeValid, false)]
    [InlineData(PartialChain | RevocationStatusUnknown, false)]
    public void OnlyRevocationThatCouldNotBeCheckedCounts(X509ChainStatusFlags status, bool expected)
        => Assert.Equal(expected, CertificateRevocation.IsOnlyProblem(SslPolicyErrors.RemoteCertificateChainErrors, [status]));

    [Fact]
    public void AProblemWithAnyCertificateInTheChainCounts()
        => Assert.False(CertificateRevocation.IsOnlyProblem(SslPolicyErrors.RemoteCertificateChainErrors,
            [RevocationStatusUnknown, OfflineRevocation, Revoked]));

    [Theory]
    [InlineData(SslPolicyErrors.RemoteCertificateChainErrors | SslPolicyErrors.RemoteCertificateNameMismatch)]
    [InlineData(SslPolicyErrors.RemoteCertificateNameMismatch)]
    [InlineData(SslPolicyErrors.RemoteCertificateNotAvailable)]
    [InlineData(SslPolicyErrors.None)]
    public void AnyOtherPolicyErrorDoesNotCount(SslPolicyErrors errors)
        => Assert.False(CertificateRevocation.IsOnlyProblem(errors, [RevocationStatusUnknown]));

    [Fact]
    public void TheCauseIsFoundInsideAWrapper()
    {
        var cause = new RevocationNotCheckedException(new SslHandshakeException());
        Assert.True(CertificateRevocation.IsCause(new InvalidOperationException("wrapper", cause)));
        Assert.False(CertificateRevocation.IsCause(new SslHandshakeException()));
        Assert.False(CertificateRevocation.IsCause(null));
    }

    [Fact]
    public void ConnectionDiagnosticsGivesTheExplanationAloneAndTheChainForAnythingElse()
    {
        var cause = new RevocationNotCheckedException(new SslHandshakeException("the raw reasons"));
        Assert.Equal(CertificateRevocation.Explanation, ImapMailService.ProbeFailureDetail(cause));
        Assert.Contains("the raw reasons", LogService.FormatException(cause), StringComparison.Ordinal);   // what the log has

        var other = new SslHandshakeException("expired");
        Assert.Equal(LogService.FormatException(other), ImapMailService.ProbeFailureDetail(other));
    }

    [Fact]
    public void TheExplanationNeverSuggestsAcceptingInvalidCertificates()
        => Assert.DoesNotContain("invalid", CertificateRevocation.Explanation, StringComparison.OrdinalIgnoreCase);
}

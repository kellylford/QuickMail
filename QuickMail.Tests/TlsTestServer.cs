using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;

namespace QuickMail.Tests;

/// <summary>
/// A local server that only offers a certificate (#1503): a real TLS handshake against a certificate
/// made for the test, issued by <see cref="Root"/> and with no address at which to check revocation,
/// as an antivirus program's replacement certificate has none.
/// </summary>
internal sealed class TlsTestServer : IDisposable
{
    public const string Host = "localhost";
    /// <summary>What every test root's subject starts with, so one left in a trust store can be found.</summary>
    public const string RootSubject = "CN=QuickMail test root";

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly X509Certificate2 _certificate;

    private readonly string? _startTls;
    private int _handshakes;

    public X509Certificate2 Root { get; }
    public bool StartTls => _startTls != null;
    /// <summary>How many connections got as far as TLS.</summary>
    public int Handshakes => Volatile.Read(ref _handshakes);
    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <param name="startTls">The protocol to speak in the clear until the client asks for STARTTLS; null for TLS from the start.</param>
    public TlsTestServer(string certificateName = Host, bool expired = false, string? startTls = null)
    {
        _startTls = startTls;
        var now = DateTimeOffset.UtcNow;
        using var rootKey = RSA.Create(2048);
        var rootRequest = new CertificateRequest($"{RootSubject} {Guid.NewGuid():N}", rootKey,
            HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        rootRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        rootRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        using var root = rootRequest.CreateSelfSigned(now.AddDays(-10), now.AddDays(10));
        // Without its key: only the certificate is ever given to anything that trusts it.
        Root = X509CertificateLoader.LoadCertificate(root.RawData);

        using var key = RSA.Create(2048);
        var request = new CertificateRequest($"CN={certificateName}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(certificateName);
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        using var issued = request.Create(root, now.AddDays(-5), expired ? now.AddDays(-1) : now.AddDays(5),
            RandomNumberGenerator.GetBytes(8));
        using var withKey = issued.CopyWithPrivateKey(key);
        // Windows' TLS server needs the key in a key store, which a round trip through PKCS #12 gives it.
        _certificate = X509CertificateLoader.LoadPkcs12(withKey.Export(X509ContentType.Pkcs12), null);

        _listener.Start();
        _ = ServeAsync();
    }

    private async Task ServeAsync()
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                using var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                try
                {
                    if (StartTls && !await NegotiateStartTlsAsync(client.GetStream())) continue;
                    Interlocked.Increment(ref _handshakes);
                    using var tls = new SslStream(client.GetStream());
                    await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = _certificate }, _stop.Token);
                    // The client accepted it. Greet every protocol's client with something none of them accepts.
                    await tls.WriteAsync("goodbye\r\n"u8.ToArray(), _stop.Token);
                }
                catch (Exception ex) when (ex is IOException or System.Security.Authentication.AuthenticationException)
                {
                    // The client refused the certificate, which is what most of these tests are for.
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException) { }
    }

    /// <summary>The few lines each protocol exchanges before TLS. False if the client left instead.</summary>
    private async Task<bool> NegotiateStartTlsAsync(NetworkStream stream)
    {
        await SendAsync(_startTls switch { "IMAP" => "* OK ready", "POP3" => "+OK ready", _ => "220 localhost ready" });
        while (await ReadLineAsync() is { } line)
        {
            var tag = line.Split(' ')[0];
            var upgrade = line.EndsWith("STARTTLS", StringComparison.OrdinalIgnoreCase) || line == "STLS";
            await SendAsync((_startTls, upgrade) switch
            {
                ("IMAP", true)  => $"{tag} OK begin",
                ("IMAP", false) => $"* CAPABILITY IMAP4rev1 STARTTLS\r\n{tag} OK done",
                ("POP3", true)  => "+OK begin",
                ("POP3", false) => "+OK\r\nUSER\r\nSTLS\r\n.",
                (_, true)       => "220 begin",
                _               => "250-localhost\r\n250 STARTTLS",
            });
            if (upgrade) return true;
        }
        return false;

        Task SendAsync(string text) => stream.WriteAsync(System.Text.Encoding.ASCII.GetBytes(text + "\r\n"), _stop.Token).AsTask();

        // A byte at a time: anything read past the line would be the start of the handshake.
        async Task<string?> ReadLineAsync()
        {
            var line = new System.Text.StringBuilder();
            var one = new byte[1];
            while (await stream.ReadAsync(one, _stop.Token) == 1)
            {
                if (one[0] == '\n') return line.ToString().TrimEnd('\r');
                line.Append((char)one[0]);
            }
            return null;
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Dispose();
        _certificate.Dispose();
        Root.Dispose();
        _stop.Dispose();
    }
}

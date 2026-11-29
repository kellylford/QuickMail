// What a POP3 server's sign-in reply looks like by the time QuickMail sees it (#1137).
//
// MainViewModel.IsRefusedSignIn decides from MailKit's exception whether a server refused the password
// (stop retrying until the user acts) or answered with a transient reply ([IN-USE], [LOGIN-DELAY],
// [SYS/TEMP]: retry as usual). That needs the server's reply text, response code included. MailKit itself
// reports a refused USER/PASS as just "Authentication failed." (found by these tests), so Pop3MailService
// records the server's last line and adds it to the exception. GreenMail runs with authentication
// disabled, so it cannot refuse a password;
// these drive the real Pop3MailService and MailKit against a minimal POP3 server on loopback instead.
// The same server counts its open sessions, which shows two connects for one account take turns.

using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

public sealed class Pop3SignInRefusalTests
{
    /// <summary>
    /// Just enough POP3 for a sign-in: a greeting, CAPA advertising USER (and SASL mechanisms when
    /// <see cref="SaslMechanisms"/> is set), USER and PASS answered with <see cref="PassReply"/>, and
    /// AUTH answered with challenges and then <see cref="PassReply"/>. Records when each session was
    /// accepted and when its sign-in was answered, which shows whether two sessions ever overlapped.
    /// </summary>
    private sealed class FakePop3Server : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
        private readonly System.Collections.Generic.List<(TimeSpan Accepted, TimeSpan Answered)> _sessions = [];

        public string PassReply { get; init; } = "+OK signed in";
        /// <summary>How long the greeting is held back, so overlapping sessions would show.</summary>
        public TimeSpan GreetingDelay { get; init; }
        /// <summary>Send the sign-in reply in two pieces, with a pause between, so the client reads it in two chunks.</summary>
        public bool SplitReply { get; init; }
        /// <summary>SASL mechanisms to advertise, e.g. "PLAIN LOGIN"; none when null.</summary>
        public string? SaslMechanisms { get; init; }
        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
        /// <summary>Each session that got as far as a sign-in reply: when it was accepted and when it was answered.</summary>
        public System.Collections.Generic.List<(TimeSpan Accepted, TimeSpan Answered)> Sessions
        {
            get { lock (_sessions) return [.. _sessions]; }
        }

        public FakePop3Server()
        {
            _listener.Start();
            _ = AcceptLoopAsync();
        }

        private async Task AcceptLoopAsync()
        {
            while (!_stop.IsCancellationRequested)
            {
                TcpClient client;
                try { client = await _listener.AcceptTcpClientAsync(_stop.Token); }
                catch { return; }
                _ = ServeAsync(client);
            }
        }

        private async Task ReplyToSignInAsync(StreamWriter writer, TimeSpan accepted)
        {
            // Recorded before the reply goes out, so the client cannot have moved on yet.
            lock (_sessions) _sessions.Add((accepted, _clock.Elapsed));
            if (SplitReply && PassReply.Length > 8)
            {
                await writer.WriteAsync(PassReply[..8]);
                await Task.Delay(100, _stop.Token);
                await writer.WriteLineAsync(PassReply[8..]);
            }
            else
            {
                await writer.WriteLineAsync(PassReply);
            }
        }

        private async Task ServeAsync(TcpClient client)
        {
            var accepted = _clock.Elapsed;
            try
            {
                using (client)
                {
                    var stream = client.GetStream();
                    using var reader = new StreamReader(stream, Encoding.ASCII);
                    using var writer = new StreamWriter(stream, Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };
                    if (GreetingDelay > TimeSpan.Zero) await Task.Delay(GreetingDelay, _stop.Token);
                    await writer.WriteLineAsync("+OK test POP3 server ready");
                    string? line;
                    while ((line = await reader.ReadLineAsync(_stop.Token)) != null)
                    {
                        var parts = line.Split(' ');
                        switch (parts[0].ToUpperInvariant())
                        {
                            case "CAPA":
                                var sasl = SaslMechanisms is null ? "" : $"SASL {SaslMechanisms}\r\n";
                                await writer.WriteAsync($"+OK capabilities follow\r\nUSER\r\nUIDL\r\n{sasl}.\r\n");
                                break;
                            case "USER":
                                await writer.WriteLineAsync("+OK send PASS");
                                break;
                            case "PASS":
                                await ReplyToSignInAsync(writer, accepted);
                                break;
                            case "AUTH":
                                // Challenges until the client has sent its credentials: one for PLAIN (none
                                // if it sent them with the command), two for LOGIN (user name, password).
                                var mechanism = parts.Length > 1 ? parts[1].ToUpperInvariant() : "";
                                var challenges = mechanism == "LOGIN" ? 2 : parts.Length > 2 ? 0 : 1;
                                for (var i = 0; i < challenges; i++)
                                {
                                    await writer.WriteLineAsync(mechanism == "LOGIN"
                                        ? (i == 0 ? "+ VXNlcm5hbWU6" : "+ UGFzc3dvcmQ6")
                                        : "+ ");
                                    if (await reader.ReadLineAsync(_stop.Token) is null) return;
                                }
                                await ReplyToSignInAsync(writer, accepted);
                                break;
                            case "STAT":   // MailKit counts the messages straight after signing in
                                await writer.WriteLineAsync("+OK 0 0");
                                break;
                            case "QUIT":
                                await writer.WriteLineAsync("+OK bye");
                                return;
                            default:
                                await writer.WriteLineAsync("-ERR unknown command");
                                break;
                        }
                    }
                }
            }
            catch { /* the client closed the connection */ }
        }

        public void Dispose()
        {
            _stop.Cancel();
            _listener.Stop();
            _stop.Dispose();
        }
    }

    private static AccountModel AccountFor(FakePop3Server server) => new()
    {
        AccountName = "POP", Username = "me@example.com", BackendKind = BackendKind.Pop3Smtp,
        Pop3Host = "127.0.0.1", Pop3Port = server.Port, Pop3UseSsl = false,
    };

    private const string Password = "s3cret-Pa55word";

    private static void AssertNoSecretIn(Exception ex, AccountModel account)
    {
        var text = ex.ToString();
        Assert.DoesNotContain(Password, text, StringComparison.Ordinal);
        Assert.DoesNotContain(Convert.ToBase64String(Encoding.UTF8.GetBytes(Password)), text, StringComparison.Ordinal);
        Assert.DoesNotContain(Convert.ToBase64String(Encoding.UTF8.GetBytes($"\0{account.AuthUsername}\0{Password}")), text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("-ERR [AUTH] Invalid login or password", true)]
    [InlineData("-ERR Invalid login", true)]
    [InlineData("-ERR [IN-USE] Mailbox is locked by another session", false)]
    [InlineData("-ERR [LOGIN-DELAY] Wait before signing in again", false)]
    [InlineData("-ERR [SYS/TEMP] Try again later", false)]
    [InlineData("-ERR Unable to lock maildrop", false)]
    public async Task MailKitsSignInExceptionCarriesTheServersReply(string passReply, bool refused)
    {
        using var server = new FakePop3Server { PassReply = passReply };
        using var pop = new Pop3MailService(new StubLocalStoreService());
        var account = AccountFor(server);

        var ex = await Assert.ThrowsAnyAsync<Exception>(
            () => pop.ConnectAsync(account, Password, TestContext.Current.CancellationToken));

        Assert.True(refused == MainViewModel.IsRefusedSignIn(ex),
            $"IsRefusedSignIn should be {refused} for the reply \"{passReply}\"; MailKit threw {ex.GetType().FullName}: {ex.Message}");
        Assert.False(pop.IsConnected(account.Id));
        AssertNoSecretIn(ex, account);
    }

    [Fact]
    public async Task AReplySplitAcrossReadsKeepsItsResponseCode()
    {
        // "-ERR [I" then "N-USE] …": taking the last line of each read on its own would lose the code
        // and read a busy mailbox as a refused password.
        using var server = new FakePop3Server { PassReply = "-ERR [IN-USE] Mailbox is locked", SplitReply = true };
        using var pop = new Pop3MailService(new StubLocalStoreService());
        var account = AccountFor(server);

        var ex = await Assert.ThrowsAnyAsync<Exception>(
            () => pop.ConnectAsync(account, Password, TestContext.Current.CancellationToken));

        Assert.False(MainViewModel.IsRefusedSignIn(ex), $"MailKit threw {ex.GetType().FullName}: {ex.Message}");
        Assert.Contains("[IN-USE]", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("PLAIN")]
    [InlineData("LOGIN")]
    [InlineData("PLAIN LOGIN")]
    public async Task ASaslSignInRefusalCarriesNoPasswordOrItsBase64(string mechanisms)
    {
        // SASL sends the password base64-encoded. Neither form may reach the exception, whose message
        // goes to the log and the status bar.
        using var server = new FakePop3Server { SaslMechanisms = mechanisms, PassReply = "-ERR [AUTH] Invalid credentials" };
        using var pop = new Pop3MailService(new StubLocalStoreService());
        var account = AccountFor(server);

        var ex = await Assert.ThrowsAnyAsync<Exception>(
            () => pop.ConnectAsync(account, Password, TestContext.Current.CancellationToken));

        AssertNoSecretIn(ex, account);
        Assert.True(MainViewModel.IsRefusedSignIn(ex), $"MailKit threw {ex.GetType().FullName}: {ex.Message}");
    }

    [Fact]
    public void AServerReplyThatEchoesThePasswordHasItTakenOut()
    {
        var base64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(Password));
        var cleaned = Pop3MailService.WithoutSecret($"-ERR [AUTH] bad password {Password} ({base64})", Password);

        Assert.DoesNotContain(Password, cleaned, StringComparison.Ordinal);
        Assert.DoesNotContain(base64, cleaned, StringComparison.Ordinal);
        Assert.StartsWith("-ERR [AUTH] bad password ***", cleaned, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TwoConnectsForOneAccountNeverHoldTwoSessions()
    {
        // Connects take the maildrop lock like every other session, so a second one waits for the first
        // rather than opening a second session the server would refuse with [IN-USE].
        using var server = new FakePop3Server { GreetingDelay = TimeSpan.FromMilliseconds(200) };
        using var pop = new Pop3MailService(new StubLocalStoreService());
        var account = AccountFor(server);
        var ct = TestContext.Current.CancellationToken;

        await Task.WhenAll(pop.ConnectAsync(account, "pw", ct), pop.ConnectAsync(account, "pw", ct));

        // Serialized: the second session was not even accepted until the first had its PASS answered.
        // Overlapping, both would be accepted at once, during the first greeting's delay.
        var sessions = server.Sessions;
        Assert.Equal(2, sessions.Count);
        sessions.Sort((a, b) => a.Accepted.CompareTo(b.Accepted));
        Assert.True(sessions[1].Accepted >= sessions[0].Answered,
            $"The second session was accepted at {sessions[1].Accepted.TotalMilliseconds:F0} ms, before the first signed in at {sessions[0].Answered.TotalMilliseconds:F0} ms.");
        Assert.True(pop.IsConnected(account.Id));
    }
}

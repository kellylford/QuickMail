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
    /// Just enough POP3 for a sign-in: a greeting, CAPA advertising USER, USER, and PASS answered with
    /// <see cref="PassReply"/>. Records when each session was accepted and when its PASS was answered,
    /// which shows whether two sessions ever overlapped.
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
        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
        /// <summary>Each session that got as far as PASS: when it was accepted and when PASS was answered.</summary>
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
                        var command = line.Split(' ', 2)[0].ToUpperInvariant();
                        switch (command)
                        {
                            case "CAPA":
                                await writer.WriteAsync("+OK capabilities follow\r\nUSER\r\nUIDL\r\n.\r\n");
                                break;
                            case "USER":
                                await writer.WriteLineAsync("+OK send PASS");
                                break;
                            case "PASS":
                                // Recorded before the reply goes out, so the client cannot have moved on yet.
                                lock (_sessions) _sessions.Add((accepted, _clock.Elapsed));
                                await writer.WriteLineAsync(PassReply);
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
            () => pop.ConnectAsync(account, "wrong-password", TestContext.Current.CancellationToken));

        Assert.True(refused == MainViewModel.IsRefusedSignIn(ex),
            $"IsRefusedSignIn should be {refused} for the reply \"{passReply}\"; MailKit threw {ex.GetType().FullName}: {ex.Message}");
        Assert.False(pop.IsConnected(account.Id));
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

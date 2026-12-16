using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using QuickMail.Models;
using QuickMail.Services;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// #780: replacing an IMAP draft must save the new copy before removing the old one. The other
/// order deleted and expunged the old draft first, so an append that then failed — a dropped
/// connection mid-save — left the server with no draft at all. Driven against a scripted IMAP
/// server so the order of the commands on the wire is what is asserted.
/// </summary>
public partial class ImapDraftReplaceOrderTests
{
    private static AccountModel Account(int port) => new()
    {
        Id          = Guid.NewGuid(),
        AccountName = "Kelly",
        Username    = "kelly@example.com",
        AuthType    = AuthType.Password,
        ImapHost    = "127.0.0.1",
        ImapPort    = port,
        ImapUseSsl  = false,
    };

    private static ComposeModel Draft() => new() { To = "someone@example.com", Subject = "v2", Body = "newer text" };

    [Fact]
    public async Task ReplacingDraft_AppendsNewCopyBeforeDeletingOld()
    {
        using var server = new ScriptedImapServer(appendSucceeds: true);
        using var service = new ImapMailService(new StubOAuthService());
        var account = Account(server.Port);
        await service.ConnectAsync(account, "pw", TestContext.Current.CancellationToken);

        var newId = await service.AppendDraftAsync(account.Id, Draft(), "7", TestContext.Current.CancellationToken);

        Assert.Equal("11", newId);
        var verbs = server.Commands;
        var append = verbs.FindIndex(c => c.StartsWith("APPEND", StringComparison.Ordinal));
        var store  = verbs.FindIndex(c => c.StartsWith("UID STORE 7", StringComparison.Ordinal));
        Assert.True(append >= 0, "no APPEND sent: " + string.Join(" | ", verbs));
        Assert.True(store > append, "old draft flagged deleted before the new one was saved: " + string.Join(" | ", verbs));
        // UIDPLUS is advertised, so only the superseded draft is expunged.
        Assert.Contains(verbs, c => c.StartsWith("UID EXPUNGE 7", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FailedAppend_LeavesOldDraftUntouched()
    {
        using var server = new ScriptedImapServer(appendSucceeds: false);
        using var service = new ImapMailService(new StubOAuthService());
        var account = Account(server.Port);
        await service.ConnectAsync(account, "pw", TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<MailKit.Net.Imap.ImapCommandException>(
            () => service.AppendDraftAsync(account.Id, Draft(), "7", TestContext.Current.CancellationToken));

        var verbs = server.Commands;
        // The refusal must be the APPEND's, not an earlier failure that never reached it.
        Assert.Contains(verbs, c => c.StartsWith("APPEND", StringComparison.Ordinal));
        Assert.DoesNotContain(verbs, c => c.Contains("STORE", StringComparison.Ordinal));
        Assert.DoesNotContain(verbs, c => c.Contains("EXPUNGE", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FailedRemovalOfOldDraft_StillReturnsTheNewOne()
    {
        // The new draft is on the server once APPEND answers; failing to delete the old copy is a
        // duplicate, and must not report the save as failed and lose the new UID.
        using var server = new ScriptedImapServer(appendSucceeds: true, storeSucceeds: false);
        using var service = new ImapMailService(new StubOAuthService());
        var account = Account(server.Port);
        await service.ConnectAsync(account, "pw", TestContext.Current.CancellationToken);

        var newId = await service.AppendDraftAsync(account.Id, Draft(), "7", TestContext.Current.CancellationToken);

        Assert.Equal("11", newId);
    }

    [Fact]
    public async Task WithoutUidPlus_FallsBackToPlainExpunge()
    {
        using var server = new ScriptedImapServer(appendSucceeds: true, uidPlus: false);
        using var service = new ImapMailService(new StubOAuthService());
        var account = Account(server.Port);
        await service.ConnectAsync(account, "pw", TestContext.Current.CancellationToken);

        await service.AppendDraftAsync(account.Id, Draft(), "7", TestContext.Current.CancellationToken);

        var verbs = server.Commands;
        var append = verbs.FindIndex(c => c.StartsWith("APPEND", StringComparison.Ordinal));
        Assert.True(verbs.FindIndex(c => c.StartsWith("UID STORE 7", StringComparison.Ordinal)) > append);
        Assert.Contains(verbs, c => c == "EXPUNGE");
        Assert.DoesNotContain(verbs, c => c.StartsWith("UID EXPUNGE", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TrashMarkedOnlyInTheFolderList_IsUsedByMoveToTrash()
    {
        // Outlook.com/Hotmail: LIST marks "Deleted" as \Trash, a name the fallback does not know,
        // and MailKit's special-folder lookup finds nothing without the SPECIAL-USE capability.
        using var server = new ScriptedImapServer(appendSucceeds: true, specialUse: false);
        using var service = new ImapMailService(new StubOAuthService());
        var account = Account(server.Port);
        await service.ConnectAsync(account, "pw", TestContext.Current.CancellationToken);

        await service.MoveToTrashBatchAsync(account.Id, "INBOX", ["7"], TestContext.Current.CancellationToken);

        Assert.Contains(server.Commands, c => c.StartsWith("UID COPY 7 Deleted", StringComparison.Ordinal));
    }

    // ── #1211: finding Trash, Drafts and the rest by their LIST attributes ───────────────────────

    private static async Task<(ScriptedImapServer Server, ImapMailService Service, AccountModel Account)> ConnectedAsync(
        bool specialUse, string[] folders)
    {
        var server = new ScriptedImapServer(appendSucceeds: true, specialUse: specialUse, folders: folders);
        var service = new ImapMailService(new StubOAuthService());
        var account = Account(server.Port);
        await service.ConnectAsync(account, "pw", TestContext.Current.CancellationToken);
        return (server, service, account);
    }

    [Fact]
    public async Task NoSelectTrash_IsPassedOverForTheTrashFolderByName()
    {
        // A \Trash folder that cannot be opened is no place to move mail; the folder tree hides it too.
        var (server, service, account) = await ConnectedAsync(specialUse: false,
            ["(\\HasChildren \\NoSelect \\Trash) Deleted", "(\\HasNoChildren) Trash"]);
        using var _s = server; using var _v = service;

        await service.MoveToTrashBatchAsync(account.Id, "INBOX", ["7"], TestContext.Current.CancellationToken);

        Assert.Contains(server.Commands, c => c.StartsWith("UID COPY 7 Trash", StringComparison.Ordinal));
        Assert.DoesNotContain(server.Commands, c => c.StartsWith("UID COPY 7 Deleted", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TrashAttribute_WinsOverAFolderNamedTrash()
    {
        // The folder tree takes the \Trash attribute over a name, so Delete must agree with it.
        var (server, service, account) = await ConnectedAsync(specialUse: false,
            ["(\\HasNoChildren) Trash", "(\\HasNoChildren \\Trash) Deleted"]);
        using var _s = server; using var _v = service;

        await service.MoveToTrashBatchAsync(account.Id, "INBOX", ["7"], TestContext.Current.CancellationToken);

        Assert.Contains(server.Commands, c => c.StartsWith("UID COPY 7 Deleted", StringComparison.Ordinal));
        Assert.DoesNotContain(server.Commands, c => c.StartsWith("UID COPY 7 Trash", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SpecialUseServerThatTagsNoTrash_StillFindsTrashByName()
    {
        // MailKit answers null, not an exception, when a SPECIAL-USE server tags no \Trash. That null
        // used to end the search, so the account was told it had no Trash folder at all.
        var (server, service, account) = await ConnectedAsync(specialUse: true,
            ["(\\HasNoChildren \\Drafts) Drafts", "(\\HasNoChildren) Trash"]);
        using var _s = server; using var _v = service;

        await service.MoveToTrashBatchAsync(account.Id, "INBOX", ["7"], TestContext.Current.CancellationToken);

        Assert.Contains(server.Commands, c => c.StartsWith("UID COPY 7 Trash", StringComparison.Ordinal));
    }

    [Fact]
    public async Task NoTrashAnywhere_IsReportedAsNoTrash()
    {
        var (server, service, account) = await ConnectedAsync(specialUse: false, ["(\\HasNoChildren) Archive"]);
        using var _s = server; using var _v = service;

        await Assert.ThrowsAsync<TrashFolderNotFoundException>(() =>
            service.MoveToTrashBatchAsync(account.Id, "INBOX", ["7"], TestContext.Current.CancellationToken));
        Assert.DoesNotContain(server.Commands, c => c.Contains("COPY", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DraftsAttribute_IsUsedForADraftsFolderWithAnotherName()
    {
        var (server, service, account) = await ConnectedAsync(specialUse: false,
            ["(\\HasNoChildren \\Drafts) Concepten", "(\\HasNoChildren \\Trash) Deleted"]);
        using var _s = server; using var _v = service;

        Assert.Equal("Concepten", await service.FindDraftsFolderNameAsync(account.Id, TestContext.Current.CancellationToken));
        await service.AppendDraftAsync(account.Id, Draft(), null, TestContext.Current.CancellationToken);

        Assert.Contains(server.Commands, c => c.StartsWith("APPEND Concepten", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ListLookup_IsRememberedForTheConnection()
    {
        // Without SPECIAL-USE the lookup costs a LIST of every folder; a second Delete on the same
        // connection must not pay it again.
        var (server, service, account) = await ConnectedAsync(specialUse: false,
            ["(\\HasNoChildren \\Trash) Deleted"]);
        using var _s = server; using var _v = service;
        var ct = TestContext.Current.CancellationToken;

        await service.MoveToTrashBatchAsync(account.Id, "INBOX", ["7"], ct);
        var afterFirst = server.FullListings;
        await service.MoveToTrashBatchAsync(account.Id, "INBOX", ["8"], ct);

        Assert.True(afterFirst >= 1, "the first Delete never listed the folders: " + string.Join(" | ", server.Commands));
        Assert.Equal(afterFirst, server.FullListings);
        Assert.Contains(server.Commands, c => c.StartsWith("UID COPY 8 Deleted", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ServerWithNoTaggedFolders_IsNotListedOnEveryDelete()
    {
        // Courier-style: no attributes at all, Trash found by name. Finding nothing by attribute is
        // remembered as well, or every Delete would list every folder before trying the names.
        var (server, service, account) = await ConnectedAsync(specialUse: false, ["(\\HasNoChildren) Trash"]);
        using var _s = server; using var _v = service;
        var ct = TestContext.Current.CancellationToken;

        await service.MoveToTrashBatchAsync(account.Id, "INBOX", ["7"], ct);
        var afterFirst = server.FullListings;
        await service.MoveToTrashBatchAsync(account.Id, "INBOX", ["8"], ct);

        Assert.Equal(afterFirst, server.FullListings);
        Assert.Contains(server.Commands, c => c.StartsWith("UID COPY 8 Trash", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ChangingTheFolders_ListsThemAfresh()
    {
        var (server, service, account) = await ConnectedAsync(specialUse: false,
            ["(\\HasNoChildren \\Trash) Deleted"]);
        using var _s = server; using var _v = service;
        var ct = TestContext.Current.CancellationToken;

        await service.MoveToTrashBatchAsync(account.Id, "INBOX", ["7"], ct);
        await service.CreateFolderAsync(account.Id, null, "Projects", ct);
        var beforeSecond = server.FullListings;
        await service.MoveToTrashBatchAsync(account.Id, "INBOX", ["8"], ct);

        Assert.True(server.FullListings > beforeSecond, "the remembered Trash outlived a folder change");
    }

    /// <summary>
    /// Just enough IMAP for a login, a folder list with a \Drafts folder, SELECT, APPEND, UID STORE
    /// and UID EXPUNGE. Records each command without its tag; anything else gets a plain OK.
    /// </summary>
    private sealed partial class ScriptedImapServer : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _cts = new();
        private readonly ConcurrentQueue<string> _commands = new();
        private readonly bool _appendSucceeds;
        private readonly bool _storeSucceeds;
        private readonly string _capabilities;
        private readonly string[] _folders;

        /// <param name="folders">
        /// The LIST lines after INBOX, as "(attributes) name". Defaults to a \Drafts folder and
        /// Outlook.com's \Trash folder named "Deleted".
        /// </param>
        public ScriptedImapServer(bool appendSucceeds, bool storeSucceeds = true, bool uidPlus = true, bool specialUse = true,
            string[]? folders = null)
        {
            _appendSucceeds = appendSucceeds;
            _storeSucceeds = storeSucceeds;
            _folders = folders ?? ["(\\HasNoChildren \\Drafts) Drafts", "(\\HasNoChildren \\Trash) Deleted"];
            _capabilities = "IMAP4rev1 " + (uidPlus ? "UIDPLUS " : "") + (specialUse ? "SPECIAL-USE " : "") + "LITERAL+";
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _ = AcceptLoopAsync();
        }

        public int Port { get; }
        public List<string> Commands => _commands.ToList();

        /// <summary>LIST commands that asked for every folder, rather than one by name.</summary>
        public int FullListings => _commands.Count(c =>
            ListPattern().Match(c) is { Success: true } m && (m.Groups[1].Value.Contains('*') || m.Groups[1].Value.Contains('%')));

        private async Task AcceptLoopAsync()
        {
            try
            {
                while (!_cts.IsCancellationRequested)
                {
                    var socket = await _listener.AcceptTcpClientAsync(_cts.Token);
                    _ = ServeAsync(socket);
                }
            }
            catch (Exception) { /* listener stopped */ }
        }

        [GeneratedRegex(@"\{(\d+)\+?\}$")]
        private static partial Regex LiteralSuffix();

        // LIST "reference" "pattern" ..., or LIST (options) "reference" "pattern" ...
        [GeneratedRegex(@"^LIST (?:\([^)]*\) )?""[^""]*"" ""?([^"" ]*)""?")]
        private static partial Regex ListPattern();

        private async Task ServeAsync(TcpClient socket)
        {
            using var _ = socket;
            var stream = socket.GetStream();
            async Task Send(string line)
            {
                var bytes = Encoding.ASCII.GetBytes(line + "\r\n");
                await stream.WriteAsync(bytes, _cts.Token);
            }

            try
            {
                await Send($"* OK [CAPABILITY {_capabilities}] ready");
                while (true)
                {
                    var line = await ReadLineAsync(stream);
                    if (line == null) return;

                    // Swallow any literal (APPEND's message) so the stream stays in step.
                    var literal = LiteralSuffix().Match(line);
                    if (literal.Success)
                    {
                        if (!line.EndsWith("+}", StringComparison.Ordinal)) await Send("+ go ahead");
                        await ReadExactlyAsync(stream, int.Parse(literal.Groups[1].Value));
                        await ReadLineAsync(stream); // the CRLF that ends the command
                    }

                    var space = line.IndexOf(' ');
                    var tag = line[..space];
                    var command = line[(space + 1)..];
                    _commands.Enqueue(command);
                    var verb = command.Split(' ')[0].ToUpperInvariant();

                    switch (verb)
                    {
                        case "CAPABILITY":
                            await Send($"* CAPABILITY {_capabilities}");
                            await Send($"{tag} OK done");
                            break;
                        case "LIST":
                            // A wildcard pattern lists everything; an exact name lists only that folder,
                            // so a lookup by name finds nothing when no such folder exists.
                            var pattern = ListPattern().Match(command) is { Success: true } m ? m.Groups[1].Value : "*";
                            var wildcard = pattern.Contains('*') || pattern.Contains('%');
                            if (pattern.Length == 0)
                                await Send("* LIST (\\Noselect) \"/\" \"\""); // the hierarchy delimiter query
                            if (wildcard || pattern.Equals("INBOX", StringComparison.OrdinalIgnoreCase))
                                await Send("* LIST (\\HasNoChildren) \"/\" INBOX");
                            foreach (var folder in _folders)
                            {
                                var close = folder.IndexOf(')');
                                var name = folder[(close + 2)..];
                                if (wildcard || name == pattern)
                                    await Send($"* LIST {folder[..(close + 1)]} \"/\" {name}");
                            }
                            await Send($"{tag} OK done");
                            break;
                        case "SELECT":
                        case "EXAMINE":
                            await Send("* 2 EXISTS");
                            await Send("* 0 RECENT");
                            await Send("* OK [UIDVALIDITY 1] ok");
                            await Send("* OK [UIDNEXT 11] ok");
                            await Send("* FLAGS (\\Seen \\Deleted \\Draft)");
                            await Send($"{tag} OK [READ-WRITE] selected");
                            break;
                        case "UID" when !_storeSucceeds && command.StartsWith("UID STORE", StringComparison.Ordinal):
                            await Send($"{tag} NO store refused");
                            break;
                        case "APPEND":
                            await Send(_appendSucceeds
                                ? $"{tag} OK [APPENDUID 1 11] appended"
                                : $"{tag} NO [OVERQUOTA] append refused");
                            break;
                        case "LOGOUT":
                            await Send("* BYE bye");
                            await Send($"{tag} OK done");
                            return;
                        default:
                            await Send($"{tag} OK done");
                            break;
                    }
                }
            }
            catch (Exception) { /* client went away or server stopped */ }
        }

        private async Task<string?> ReadLineAsync(NetworkStream stream)
        {
            var sb = new StringBuilder();
            var one = new byte[1];
            while (true)
            {
                var n = await stream.ReadAsync(one, _cts.Token);
                if (n == 0) return null;
                if (one[0] == '\n')
                    return sb.ToString().TrimEnd('\r');
                sb.Append((char)one[0]);
            }
        }

        private async Task ReadExactlyAsync(NetworkStream stream, int count)
        {
            var buffer = new byte[count];
            await stream.ReadExactlyAsync(buffer, _cts.Token);
        }

        public void Dispose()
        {
            _cts.Cancel();
            _listener.Stop();
            _cts.Dispose();
        }
    }
}

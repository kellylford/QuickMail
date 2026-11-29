// Issue #1151: a .eml file marked X-Unsent: 1 opens in a compose window, and Edit as New Message.
//
// A program that wants the user to send a file writes a .eml with the file attached and X-Unsent: 1, then
// opens it in the mail program (mailto: cannot carry an attachment). Outlook, Thunderbird and Windows Mail
// open it to edit and send; QuickMail opened it read-only. Most tests use messages built here, with no
// personal content; the "reporter's own sample" tests use the exact file the reporter sent.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using MimeKit;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

public sealed class EditAsNewMessageTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "qm-unsent-test-" + Guid.NewGuid().ToString("N")[..8]);

    public EditAsNewMessageTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private static readonly Guid Work = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Home = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private const string Png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";

    /// <summary>Every byte value, so a copy that went through text anywhere would show.</summary>
    private static readonly byte[] AttachmentBytes = Enumerable.Range(0, 256).Select(i => (byte)i).Concat(Encoding.ASCII.GetBytes("note")).ToArray();

    /// <summary>
    /// An HTML message with an inline picture and an attached file, as a program writes one for the user
    /// to send: <paramref name="unsent"/> is the X-Unsent line's value (null for no line), and
    /// <paramref name="from"/> the From line (null for none, as such files usually have).
    /// </summary>
    private static byte[] HtmlEmail(string? unsent = "1", string? from = null)
    {
        var eml = new StringBuilder();
        if (unsent != null) eml.Append("X-Unsent: ").Append(unsent).Append("\r\n");
        if (from != null) eml.Append("From: ").Append(from).Append("\r\n");
        eml.Append(
            "To: Pat Example <pat@example.com>\r\n" +
            "Cc: lee@example.com\r\n" +
            "Bcc: archive@example.com\r\n" +
            "Subject: Meeting notes\r\n" +
            "MIME-Version: 1.0\r\n" +
            "Content-Type: multipart/mixed; boundary=OUTER\r\n\r\n" +
            "--OUTER\r\n" +
            "Content-Type: multipart/related; boundary=REL\r\n\r\n" +
            "--REL\r\n" +
            "Content-Type: text/html; charset=utf-8\r\n\r\n" +
            "<p>The notes are attached. <img src=\"cid:logo@x\" alt=\"Logo\"></p>\r\n" +
            "--REL\r\n" +
            "Content-Type: image/png\r\nContent-ID: <logo@x>\r\nContent-Transfer-Encoding: base64\r\n\r\n" +
            Png + "\r\n" +
            "--REL--\r\n" +
            "--OUTER\r\n" +
            "Content-Type: application/octet-stream; name=notes.bin\r\nContent-Disposition: attachment; filename=notes.bin\r\n" +
            "Content-Transfer-Encoding: base64\r\n\r\n" + Convert.ToBase64String(AttachmentBytes) + "\r\n" +
            "--OUTER--\r\n");
        return Encoding.ASCII.GetBytes(eml.ToString());
    }

    private static byte[] PlainEmail(string? unsent = "1") => Encoding.ASCII.GetBytes(
        (unsent == null ? "" : $"X-Unsent: {unsent}\r\n") +
        "To: pat@example.com\r\n" +
        "Subject: Plain note\r\n" +
        "Content-Type: text/plain; charset=utf-8\r\n\r\n" +
        "Just text.\r\n");

    // ── Recognizing a file written to be sent ────────────────────────────────────

    [Theory]
    [InlineData("1", true)]
    [InlineData(" 1 ", true)]   // the space after the colon, or trailing white space, is not part of the value
    [InlineData("0", false)]
    [InlineData("yes", false)]
    [InlineData("true", false)]
    [InlineData("2", false)]
    [InlineData("11", false)]
    [InlineData("", false)]
    [InlineData(null, false)]   // no X-Unsent line at all
    public void OnlyTheExactValueOne_CountsAsUnsent(string? value, bool expected)
    {
        using var service = new OpenedMessageService();

        service.Open(PlainEmail(value), out var unsent);

        Assert.Equal(expected, unsent);
    }

    // ── Through the view model ───────────────────────────────────────────────────

    private sealed record Fixture(MainViewModel Vm, OpenedMessageService Opened, StatusAnnouncementRecorder Announced,
                                  List<MailMessageDetail> Windows, List<ComposeModel> Composed);

    private static Fixture CreateVm(IMailService? mailbox = null, StubLocalStoreService? store = null, bool signedIn = false)
    {
        var opened = new OpenedMessageService();
        var router = new MailServiceRouter([mailbox ?? new StubImapMailService()]);
        router.RegisterAccount(OpenedMessageService.AccountId, opened);
        var vm = new MainViewModel(
            router, new StubAccountService(), new StubCredentialService(), store ?? new StubLocalStoreService(),
            new StubOAuthService(), new StubSyncService(), new StubConfigService(),
            new StubCommandRegistry(), new StubViewService(), new StubRuleService(),
            new StubSmtpService(), openedMessages: opened);
        // Signed in (OAuth) only where a test connects, so the folder list is known: nothing to prompt for.
        var auth = signedIn ? AuthType.OAuth2Microsoft : default;
        vm.Accounts.Add(new AccountModel { Id = Work, AccountName = "Work", Username = "work@example.com", AuthType = auth });
        vm.Accounts.Add(new AccountModel { Id = Home, AccountName = "Home", Username = "home@example.com", IsDefault = true, AuthType = auth });
        var windows = new List<MailMessageDetail>();
        var composed = new List<ComposeModel>();
        vm.OpenedMessageRequested += windows.Add;
        vm.ComposeRequested += composed.Add;
        return new Fixture(vm, opened, StatusAnnouncementRecorder.Watch(vm), windows, composed);
    }

    private async Task<string> WriteFileAsync(string name, byte[] bytes)
    {
        var path = Path.Combine(_dir, name);
        await File.WriteAllBytesAsync(path, bytes, TestContext.Current.CancellationToken);
        return path;
    }

    [Fact]
    public async Task AnUnsentHtmlFile_OpensInACompose_WithEverythingFilledIn()
    {
        var f = CreateVm();
        var path = await WriteFileAsync("Meeting notes.eml", HtmlEmail());

        await f.Vm.OpenEmailFileAsync(path);

        Assert.Empty(f.Windows);
        var compose = Assert.Single(f.Composed);
        Assert.Equal(ComposeKind.EditAsNew, compose.Kind);
        Assert.Contains("pat@example.com", compose.To);
        Assert.Contains("Pat Example", compose.To);
        Assert.Contains("lee@example.com", compose.Cc);
        Assert.Contains("archive@example.com", compose.Bcc);
        Assert.Equal("Meeting notes", compose.Subject);
        Assert.Equal(ComposeMode.Html, compose.Mode);
        Assert.Contains("cid:logo@x", compose.HtmlBody);

        var picture = Assert.Single(compose.InlineImages);
        Assert.Equal("logo@x", picture.ContentId);
        Assert.Equal(Convert.FromBase64String(Png), picture.Content);

        var attachment = Assert.Single(compose.Attachments);
        Assert.Equal("notes.bin", attachment.FileName);
        Assert.Equal(AttachmentBytes, attachment.Content);

        // A new message, not a draft of anything: there is no draft to replace and nothing queued.
        Assert.Null(compose.DraftMessageId);
        Assert.Null(compose.DraftFolderName);
        Assert.Null(compose.OutboxId);
        Assert.Null(compose.InReplyToMessageId);
    }

    [Fact]
    public async Task AnUnsentFile_IsNotHeldOnceTheComposeHasIt()
    {
        // No message window shows it, so nothing would ever let go of it.
        var f = CreateVm();
        var path = await WriteFileAsync("note.eml", HtmlEmail());

        await f.Vm.OpenEmailFileAsync(path);

        Assert.Single(f.Composed);
        Assert.Equal(0, f.Opened.Count);
    }

    [Fact]
    public async Task AnUnsentPlainTextFile_OpensInPlainText()
    {
        var f = CreateVm();
        var path = await WriteFileAsync("plain.eml", PlainEmail());

        await f.Vm.OpenEmailFileAsync(path);

        var compose = Assert.Single(f.Composed);
        Assert.Equal(ComposeMode.PlainText, compose.Mode);
        Assert.Null(compose.HtmlBody);
        Assert.Equal("Just text.", compose.Body.TrimEnd());
        Assert.Equal("Plain note", compose.Subject);
        Assert.Empty(compose.Attachments);
        Assert.Empty(compose.Bcc);
    }

    [Fact]
    public async Task AFileWithNoFrom_IsSentFromTheDefaultAccount()
    {
        var f = CreateVm();
        var path = await WriteFileAsync("no-from.eml", HtmlEmail(from: null));

        await f.Vm.OpenEmailFileAsync(path);

        Assert.Equal(Home, Assert.Single(f.Composed).AccountId);
    }

    [Fact]
    public async Task AFileFromOneOfTheAccounts_IsSentFromThatAccount()
    {
        var f = CreateVm();
        var path = await WriteFileAsync("from-work.eml", HtmlEmail(from: "Me <WORK@example.com>"));

        await f.Vm.OpenEmailFileAsync(path);

        Assert.Equal(Work, Assert.Single(f.Composed).AccountId);
    }

    [Fact]
    public async Task AFileFromSomeoneElse_IsSentFromTheDefaultAccount()
    {
        var f = CreateVm();
        var path = await WriteFileAsync("from-other.eml", HtmlEmail(from: "Someone <someone@example.org>"));

        await f.Vm.OpenEmailFileAsync(path);

        Assert.Equal(Home, Assert.Single(f.Composed).AccountId);
    }

    [Fact]
    public async Task TheFile_IsLeftExactlyAsItWas()
    {
        var f = CreateVm();
        var path = await WriteFileAsync("keep.eml", HtmlEmail());
        var before = SHA256.HashData(await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
        var writtenBefore = File.GetLastWriteTimeUtc(path);

        await f.Vm.OpenEmailFileAsync(path);

        Assert.Single(f.Composed);
        Assert.True(File.Exists(path));
        Assert.Equal(before, SHA256.HashData(await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken)));
        Assert.Equal(writtenBefore, File.GetLastWriteTimeUtc(path));
    }

    // ── The reporter's own sample ────────────────────────────────────────────────

    /// <summary>
    /// The sample the reporter sent, byte for byte, as A11yNotebook writes it when the user emails a note:
    /// X-Unsent: 1, a subject, no From, To or Date, a one-line text body, and the note attached as
    /// application/octet-stream with an RFC 2231 file name that has a space in it. It holds a generic
    /// sample note and nothing personal; the reporter offered it as a test case.
    /// </summary>
    private static readonly string[] ReporterSampleLines =
    [
        "X-Unsent: 1",
        "Subject: Sample note.md",
        "MIME-Version: 1.0",
        "Content-Type: multipart/mixed; boundary=\"a11y-notebook-74a20de4-b852-4ea6-9a74-41dab674af34\"",
        "",
        "--a11y-notebook-74a20de4-b852-4ea6-9a74-41dab674af34",
        "Content-Type: text/plain; charset=UTF-8",
        "Content-Transfer-Encoding: 7bit",
        "",
        "Attached: Sample note.md",
        "",
        "--a11y-notebook-74a20de4-b852-4ea6-9a74-41dab674af34",
        "Content-Type: application/octet-stream",
        "Content-Transfer-Encoding: base64",
        "Content-Disposition: attachment; filename=\"Sample note.md\"; filename*=UTF-8''Sample%20note.md",
        "",
        "IyBTYW1wbGUgbm90ZQoKVGhpcyBpcyBhIHNhbXBsZSBub3RlIGNyZWF0ZWQgdG8gdGVzdCBob3cg",
        "QTExeU5vdGVib29rJ3MgZW1haWxlZCBub3RlcyBvcGVuIGluIFF1aWNrTWFpbC4KCi0gRmlyc3Qg",
        "c2FtcGxlIGxpbmUKLSBTZWNvbmQgc2FtcGxlIGxpbmUK",
        "--a11y-notebook-74a20de4-b852-4ea6-9a74-41dab674af34--",
    ];

    private static byte[] ReporterSample() =>
        Encoding.ASCII.GetBytes(string.Join("\r\n", ReporterSampleLines) + "\r\n");

    [Fact]
    public void ReporterSample_IsTheFileTheyEmailed()
    {
        // SHA-256 of the .eml inside sample-note-for-quickmail.zip, so this fixture can't drift from it.
        Assert.Equal("e4d9abfc79fa520f4a9d2c74648e84399da985c1277c632bd39f4fe55b1ec165",
            Convert.ToHexString(SHA256.HashData(ReporterSample())).ToLowerInvariant());
    }

    [Fact]
    public async Task ReporterSample_OpensAsANewMessage_WithTheNoteAttached()
    {
        var f = CreateVm();
        var path = await WriteFileAsync("sample-note-for-quickmail.eml", ReporterSample());

        await f.Vm.OpenEmailFileAsync(path);

        Assert.Empty(f.Windows);
        var compose = Assert.Single(f.Composed);
        Assert.Equal(ComposeKind.EditAsNew, compose.Kind);
        Assert.Equal(Home, compose.AccountId);           // no From: the default account
        Assert.True(string.IsNullOrWhiteSpace(compose.To)); // the user addresses it
        Assert.Equal("Sample note.md", compose.Subject);
        Assert.Equal(ComposeMode.PlainText, compose.Mode);
        Assert.Equal("Attached: Sample note.md", compose.Body.Trim());

        var note = Assert.Single(compose.Attachments);
        Assert.Equal("Sample note.md", note.FileName);
        Assert.NotNull(note.Content);
        Assert.Equal(
            "# Sample note\n\nThis is a sample note created to test how A11yNotebook's emailed notes open in QuickMail.\n\n" +
            "- First sample line\n- Second sample line\n",
            Encoding.UTF8.GetString(note.Content));

        Assert.Null(compose.DraftMessageId);
        Assert.Equal(0, f.Opened.Count);
    }

    [Theory]
    [InlineData("0")]
    [InlineData(null)]
    public async Task AFileNotMarkedUnsent_StillOpensToRead(string? unsent)
    {
        var f = CreateVm();
        var path = await WriteFileAsync("read.eml", HtmlEmail(unsent));

        await f.Vm.OpenEmailFileAsync(path);

        Assert.Empty(f.Composed);
        Assert.Equal("Meeting notes", Assert.Single(f.Windows).Subject);
    }

    [Fact]
    public async Task AnUnsentEmailAttachedToReceivedMail_OpensToRead_NotToSend()
    {
        // Only a file opened from disk is honored as unsent. One attached to mail came from whoever sent it,
        // who must not be able to hand the user a ready-addressed message, From set to the user's own address,
        // that one press of Send would send. Edit as New Message from its window is there if it is wanted.
        var f = CreateVm();
        var outer = f.Opened.Open(Encoding.ASCII.GetBytes(
            "From: a@example.com\r\nSubject: Outer\r\nMIME-Version: 1.0\r\n" +
            "Content-Type: multipart/mixed; boundary=B\r\n\r\n" +
            "--B\r\nContent-Type: text/plain\r\n\r\nSee attached.\r\n" +
            "--B\r\nContent-Type: message/rfc822\r\nContent-Disposition: attachment; filename=\"draft.eml\"\r\n\r\n" +
            Encoding.ASCII.GetString(PlainEmail()) +
            "--B--\r\n"));
        f.Vm.MessageDetail = outer;

        await f.Vm.OpenAttachmentCommand.ExecuteAsync(outer.Attachments.Single());

        Assert.Empty(f.Composed);
        Assert.Equal("Plain note", Assert.Single(f.Windows).Subject);
    }

    // ── Edit as New Message ──────────────────────────────────────────────────────

    [Fact]
    public async Task EditAsNew_OnAnOpenedFile_CopiesItIntoANewMessage()
    {
        // A .eml opened to read; Edit as New Message from its window.
        var f = CreateVm();
        var opened = f.Opened.Open(HtmlEmail(unsent: null, from: "Someone <someone@example.org>"));

        await f.Vm.EditAsNewMessageAsync(opened);

        var compose = Assert.Single(f.Composed);
        Assert.Equal(ComposeKind.EditAsNew, compose.Kind);
        Assert.Equal(Home, compose.AccountId);
        Assert.Equal("Meeting notes", compose.Subject);
        Assert.Contains("archive@example.com", compose.Bcc);
        Assert.Equal(AttachmentBytes, Assert.Single(compose.Attachments).Content);
        Assert.Single(compose.InlineImages);
        // The window still shows it: it stays held until that window closes.
        Assert.Equal(1, f.Opened.Count);
        // The compose window's attachments are its own, not the shown message's.
        Assert.NotSame(opened.Attachments[0], compose.Attachments[0]);
    }

    [Fact]
    public async Task EditAsNew_OnAMailboxMessage_FromTheSelection()
    {
        var mailbox = new OneMessageMailbox(Work, "Sent", "7", HtmlEmail(unsent: null, from: "Me <work@example.com>"));
        var f = CreateVm(mailbox);
        var summary = mailbox.Summary;
        f.Vm.SelectedMessage = summary;

        await f.Vm.EditAsNewMessageCommand.ExecuteAsync(null);

        var compose = Assert.Single(f.Composed);
        Assert.Equal(ComposeKind.EditAsNew, compose.Kind);
        Assert.Equal(Work, compose.AccountId);   // its From is the Work account
        Assert.Equal("Meeting notes", compose.Subject);
        Assert.Contains("pat@example.com", compose.To);
        Assert.Equal(ComposeMode.Html, compose.Mode);
        Assert.Equal(AttachmentBytes, Assert.Single(compose.Attachments).Content);
        Assert.Equal("logo@x", Assert.Single(compose.InlineImages).ContentId);
        Assert.Null(compose.DraftMessageId);     // the original stays where it is
    }

    [Fact]
    public async Task EditAsNew_FromAMessageWindow_UsesTheWindowsMessage()
    {
        var mailbox = new OneMessageMailbox(Work, "INBOX", "9", HtmlEmail(unsent: null, from: "Someone <someone@example.org>"));
        var f = CreateVm(mailbox);

        await f.Vm.EditAsNewFromWindowAsync(mailbox.Summary, detail: null);

        var compose = Assert.Single(f.Composed);
        // Someone else's message goes out from the account it is in, as a forward of it would (and as in Outlook).
        Assert.Equal(Work, compose.AccountId);
        Assert.Equal(AttachmentBytes, Assert.Single(compose.Attachments).Content);
    }

    [Theory]
    [InlineData(SpecialFolderKind.Sent, true)]
    [InlineData(SpecialFolderKind.Drafts, true)]
    [InlineData(SpecialFolderKind.Outbox, true)]
    [InlineData(SpecialFolderKind.Inbox, false)]
    [InlineData(SpecialFolderKind.None, false)]
    public void SentAndDrafts_AreReadFreshFromTheServer(SpecialFolderKind kind, bool expected)
    {
        Assert.Equal(expected, MainViewModel.ReadsFreshForEditAsNew(new MailFolderModel { Kind = kind }));
        Assert.False(MainViewModel.ReadsFreshForEditAsNew(null));
    }

    [Fact]
    public async Task EditAsNew_InSent_ReadsTheServer_SoTheBccComesToo()
    {
        // The local cache keeps no Bcc; a sent message's Bcc is exactly what Edit as New should carry over.
        var mailbox = new OneMessageMailbox(Work, "Sent", "7", HtmlEmail(unsent: null, from: "Me <work@example.com>"));
        var store = new StubLocalStoreService
        {
            SeededDetail = new MailMessageDetail
            {
                AccountId = Work, FolderName = "Sent", MessageId = "7", Subject = "Cached copy",
                From = "Me <work@example.com>", To = "pat@example.com", PlainTextBody = "Stale.",
            },
        };
        var f = CreateVm(mailbox, store, signedIn: true);
        await f.Vm.ConnectAllAccountsAsync();
        f.Vm.SelectedMessage = mailbox.Summary;

        await f.Vm.EditAsNewMessageCommand.ExecuteAsync(null);

        var compose = Assert.Single(f.Composed);
        Assert.Equal("Meeting notes", compose.Subject);
        Assert.Contains("archive@example.com", compose.Bcc);
    }

    [Fact]
    public async Task EditAsNew_InTheInbox_UsesTheCopyOnThisComputer()
    {
        var mailbox = new OneMessageMailbox(Work, "INBOX", "8", HtmlEmail(unsent: null, from: "Someone <someone@example.org>"));
        var store = new StubLocalStoreService
        {
            SeededDetail = new MailMessageDetail
            {
                AccountId = Work, FolderName = "INBOX", MessageId = "8", Subject = "Cached copy",
                From = "Someone <someone@example.org>", FromEmail = "someone@example.org", PlainTextBody = "From the cache.",
            },
        };
        var f = CreateVm(mailbox, store, signedIn: true);
        await f.Vm.ConnectAllAccountsAsync();
        f.Vm.SelectedMessage = mailbox.Summary;

        await f.Vm.EditAsNewMessageCommand.ExecuteAsync(null);

        Assert.Equal("Cached copy", Assert.Single(f.Composed).Subject);
    }

    [Fact]
    public async Task EditAsNew_WhenAnAttachmentCannotBeDownloaded_SaysSoAndOpensWithTheRest()
    {
        var f = CreateVm();
        var detail = new MailMessageDetail
        {
            AccountId = Work, FolderName = "INBOX", MessageId = "1", Subject = "Two files",
            Attachments =
            [
                new AttachmentModel { FileName = "here.txt", Content = [1, 2, 3] },
                new AttachmentModel { FileName = "gone.txt", PartSpecifier = null },
            ],
        };

        await f.Vm.EditAsNewMessageAsync(detail);

        var compose = Assert.Single(f.Composed);
        Assert.Equal(["here.txt"], compose.Attachments.Select(a => a.FileName));
        Assert.Equal(("1 of 2 attachments included (1 could not be downloaded).", AnnouncementCategory.Result), f.Announced.Last);
    }

    // ── The conversion and the account ───────────────────────────────────────────

    [Theory]
    [InlineData("(no subject)", "")]
    [InlineData("Hello", "Hello")]
    public void TheNoSubjectLabel_IsNotCarriedAsASubject(string shown, string expected)
    {
        var model = MainViewModel.ComposeFromMessage(new MailMessageDetail { Subject = shown }, ComposeKind.EditAsNew, Home);
        Assert.Equal(expected, model.Subject);
    }

    [Fact]
    public void AMessageQuickMailWroteInMarkdown_StaysMarkdown()
    {
        var detail = new MailMessageDetail { PlainTextBody = "**hi**", HtmlBody = "<b>hi</b>", DraftComposeMode = ComposeMode.Markdown };

        var model = MainViewModel.ComposeFromMessage(detail, ComposeKind.EditAsNew, Home);

        Assert.Equal(ComposeMode.Markdown, model.Mode);
        Assert.Null(model.HtmlBody);
        Assert.Equal("**hi**", model.Body);
    }

    [Fact]
    public void ADraft_StillOpensInTheModeItWasSavedIn()
    {
        // The conversion is shared with reopening a draft, which must not start guessing from the HTML.
        var detail = new MailMessageDetail { PlainTextBody = "hi", HtmlBody = "<p>hi</p>", DraftComposeMode = ComposeMode.PlainText };

        var model = MainViewModel.ComposeFromMessage(detail, ComposeKind.EditDraft, Home);

        Assert.Equal(ComposeMode.PlainText, model.Mode);
        Assert.Null(model.HtmlBody);
    }

    [Fact]
    public void TheAccountMatchingFrom_IsTheOneWhoseAddressItIs_ElseNone()
    {
        var shared = new AccountModel { Id = Guid.NewGuid(), Username = "me@example.com", SharedAddress = "team@example.com" };
        var accounts = new List<AccountModel>
        {
            new() { Id = Work, Username = "work@example.com" },
            new() { Id = Home, Username = "home@example.com", IsDefault = true },
            shared,
        };

        Assert.Equal(Work, MainViewModel.AccountMatchingFrom("\"Me\" <work@example.com>", accounts)?.Id);
        Assert.Equal(shared.Id, MainViewModel.AccountMatchingFrom("team@example.com", accounts)?.Id);
        Assert.Null(MainViewModel.AccountMatchingFrom("", accounts));
        Assert.Null(MainViewModel.AccountMatchingFrom(null, accounts));
        Assert.Null(MainViewModel.AccountMatchingFrom("stranger@example.org", accounts));
        Assert.Null(MainViewModel.AccountMatchingFrom("work@example.com", []));
    }

    [Fact]
    public void ACompose_StartedFromAMessage_KeepsItsFormat_AndGetsNoSignature()
    {
        Assert.Equal(ComposeMode.Html, ComposeViewModel.ResolveInitialMode(
            ComposeKind.EditAsNew, ComposeMode.Html, hasQuotedHtml: false, reopenedFromOutbox: false,
            defaultMode: ComposeMode.PlainText, replyInOriginalFormat: false));
        Assert.Equal(ComposeMode.PlainText, ComposeViewModel.ResolveInitialMode(
            ComposeKind.EditAsNew, ComposeMode.PlainText, hasQuotedHtml: false, reopenedFromOutbox: false,
            defaultMode: ComposeMode.Html, replyInOriginalFormat: false));

        var accounts = new FixedAccounts([new AccountModel { Id = Home, Username = "home@example.com", Signature = "Sig line" }]);
        var vm = new ComposeViewModel(new StubSmtpService(), accounts, new StubCredentialService(),
            new StubImapMailService(), new StubTemplateService());

        vm.Seed(new ComposeModel { Kind = ComposeKind.EditAsNew, AccountId = Home, Body = "Already written." });

        Assert.Equal("Already written.", vm.Body);
        Assert.Equal("New Message - Plain Text - QuickMail", vm.WindowTitle);
        Assert.False(vm.IsDirty);
    }

    // ── Command registration ─────────────────────────────────────────────────────

    [Fact]
    public void EditAsNew_IsRegistered_InTheMailCategory_WithNoDefaultKey()
    {
        var registry = new CommandRegistry();
        var vm = new MainViewModel(
            new StubImapMailService(), new StubAccountService(), new StubCredentialService(), new StubLocalStoreService(),
            new StubOAuthService(), new StubSyncService(), new StubConfigService(),
            registry, new StubViewService(), new StubRuleService(), new StubSmtpService());

        var command = registry.GetAll().Single(c => c.Id == "mail.editAsNew");

        Assert.Equal("Mail", command.Category);
        Assert.Equal("Edit as New Message", command.Title);
        Assert.Equal(Key.None, command.DefaultKey);
        GC.KeepAlive(vm);
    }

    [Fact]
    public void TheMessageWindowsEditAsNew_TakesTheMainWindowsKey()
    {
        Assert.Equal("mail.editAsNew", QuickMail.Views.MessageWindow.MainCommandIds["message.editAsNew"]);
    }

    private sealed class FixedAccounts(List<AccountModel> accounts) : IAccountService
    {
        public List<AccountModel> LoadAccounts() => accounts;
        public void SaveAccounts(List<AccountModel> saved) { }
        public void SetDefaultAccount(Guid accountId) { }
    }

    /// <summary>A mailbox holding one message, served as the IMAP and POP3 backends would serve it.</summary>
    private sealed class OneMessageMailbox : StubImapMailServiceBase, IMailService
    {
        private readonly Guid _account;
        private readonly string _folder;
        private readonly string _id;
        private readonly byte[] _original;
        private readonly MimeMessage _message;

        public OneMessageMailbox(Guid account, string folder, string id, byte[] original)
        {
            (_account, _folder, _id, _original) = (account, folder, id, original);
            using var stream = new MemoryStream(original);
            _message = MimeMessage.Load(stream);
        }

        public MailMessageSummary Summary => new()
        {
            AccountId = _account, FolderName = _folder, MessageId = _id, Subject = _message.Subject,
            From = _message.From.ToString(),
        };

        public override Task<List<MailFolderModel>> GetFoldersAsync(Guid accountId, CancellationToken ct = default) =>
            Task.FromResult(accountId != _account ? new List<MailFolderModel>() :
            [
                new() { AccountId = _account, FullName = "INBOX", DisplayName = "Inbox", Kind = SpecialFolderKind.Inbox },
                new() { AccountId = _account, FullName = "Sent", DisplayName = "Sent", Kind = SpecialFolderKind.Sent },
            ]);

        public override Task<MailMessageDetail> GetMessageDetailAsync(Guid accountId, string folderName, string messageId, CancellationToken ct = default) =>
            Task.FromResult(Pop3MailService.BuildDetail(_account, _id, _message, _folder, isRead: true));

        public override Task<byte[]> DownloadAttachmentAsync(Guid accountId, string folderName, string messageId, string partSpecifier, CancellationToken ct = default) =>
            Pop3MailService.ExtractPartAsync(_message, messageId, partSpecifier, ct);

        Task IMailService.CopyOriginalMessageToAsync(Guid accountId, string folderName, string messageId, Stream destination, CancellationToken ct) =>
            destination.WriteAsync(_original, ct).AsTask();
    }
}

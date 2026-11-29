using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Full headers in Message Properties: reading the header block off the start of a message and no
/// further, listing it one row per header, and the Properties VM fetching it only when asked.
/// </summary>
public class MessageFullHeadersTests
{
    private const string Headers =
        "Received: from mx.example.com by mail.example.org;\r\n\tMon, 2 Nov 2026 10:00:00 +0000\r\n" +
        "Received: from client by mx.example.com;\r\n\tMon, 2 Nov 2026 09:59:58 +0000\r\n" +
        "From: Alice <alice@example.com>\r\n" +
        "Subject: =?utf-8?B?Q2Fmw6k=?=\r\n" +
        "X-Empty:\r\n" +
        "Message-ID: <abc@example.com>";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ── Reading the header block ─────────────────────────────────────────────

    [Fact]
    public async Task Read_StopsAtTheBlankLine_KeepingFolding()
    {
        var raw = await MessageHeaderBlock.ReadAsync(Encoding.ASCII.GetBytes(Headers + "\r\n\r\nBody text\r\n"), Ct);
        Assert.Equal(Headers, raw);
    }

    [Fact]
    public async Task Read_StopsAtABareLfBlankLine()
    {
        var raw = await MessageHeaderBlock.ReadAsync(Encoding.ASCII.GetBytes("From: a@b\nTo: c@d\n\nBody\n"), Ct);
        Assert.Equal("From: a@b\nTo: c@d", raw);
    }

    [Fact]
    public async Task Read_AMessageWithNoBody_IsAllHeaders()
    {
        var raw = await MessageHeaderBlock.ReadAsync(Encoding.ASCII.GetBytes("From: a@b\r\nTo: c@d\r\n"), Ct);
        Assert.Equal("From: a@b\r\nTo: c@d", raw);
    }

    [Fact]
    public async Task Read_DoesNotReadTheBody()
    {
        // A body that never ends: reading past the headers would never return.
        using var source = new HeadersThenEndlessBody(Encoding.ASCII.GetBytes(Headers + "\r\n\r\n"));
        var raw = await MessageHeaderBlock.ReadAsync(source, Ct);
        Assert.Equal(Headers, raw);
        Assert.True(source.BodyBytesRead <= 8192, $"read {source.BodyBytesRead} bytes of body");
    }

    [Fact]
    public async Task Read_StopsAtTheCap()
    {
        var huge = "X-Big: " + new string('a', MessageHeaderBlock.MaxBytes * 2);
        var raw = await MessageHeaderBlock.ReadAsync(Encoding.ASCII.GetBytes(huge), Ct);
        Assert.Equal(MessageHeaderBlock.MaxBytes, raw.Length);
    }

    [Fact]
    public async Task Read_Utf8HeadersAreUtf8_AndOther8BitBytesSurviveAsLatin1()
    {
        var utf8 = await MessageHeaderBlock.ReadAsync(Encoding.UTF8.GetBytes("Subject: Café\r\n\r\n"), Ct);
        Assert.Equal("Subject: Café", utf8);

        var latin1 = await MessageHeaderBlock.ReadAsync(Encoding.Latin1.GetBytes("Subject: Café\r\n\r\n"), Ct);
        Assert.Equal("Subject: Café", latin1);
    }

    // ── One row per header ───────────────────────────────────────────────────

    [Fact]
    public void ToItems_OneRowPerHeader_InOrder_UnfoldedAndDecoded()
    {
        var items = MessageHeaderBlock.ToItems(Headers);

        Assert.Equal(new[] { "Received", "Received", "From", "Subject", "X-Empty", "Message-ID" }, items.Select(i => i.Label));
        Assert.Equal("from mx.example.com by mail.example.org; Mon, 2 Nov 2026 10:00:00 +0000", items[0].Value);
        Assert.Equal("Café", items[3].Value);
        Assert.Equal("(empty)", items[4].Value);
    }

    [Fact]
    public void ToItems_NothingForNoHeaders() => Assert.Empty(MessageHeaderBlock.ToItems(""));

    // ── The Properties VM ────────────────────────────────────────────────────

    private sealed class FakeClipboard : IClipboardService
    {
        public string Text { get; private set; } = string.Empty;
        public bool SetText(string text) { Text = text; return true; }
        public string GetText() => Text;
    }

    private static PropertiesViewModel MakeVm(
        Func<CancellationToken, Task<string>>? loader, FakeClipboard? clipboard = null) =>
        new("Message Properties",
            [new PropertySection("Headers", [new PropertyItem("From", "alice@example.com")])],
            clipboard: clipboard ?? new FakeClipboard(),
            rawHeadersLoader: loader);

    [Fact]
    public void Vm_DoesNotFetchUntilAsked()
    {
        var calls = 0;
        using var vm = MakeVm(_ => { calls++; return Task.FromResult(Headers); });

        Assert.Equal(0, calls);
        Assert.True(vm.CanShowFullHeaders);
        Assert.Null(vm.RawHeaders);
        Assert.DoesNotContain(vm.Rows, r => r.SectionName == PropertiesViewModel.FullHeadersSection);
    }

    [Fact]
    public void Vm_WithoutALoader_OffersNoFullHeaders()
    {
        using var vm = MakeVm(null);
        Assert.False(vm.CanShowFullHeaders);
        Assert.False(vm.ShowFullHeadersCommand.CanExecute(null));
        Assert.False(vm.CopyRawHeadersCommand.CanExecute(null));
    }

    [Fact]
    public async Task Vm_ShowFullHeaders_ListsThemUnderTheirOwnSection_AndSaysHowMany()
    {
        using var vm = MakeVm(_ => Task.FromResult(Headers));
        string? announced = null;
        FlatRow? shown = null;
        vm.AnnouncementRequested += (text, _) => announced = text;
        vm.FullHeadersShown += row => shown = row;

        await vm.ShowFullHeadersCommand.ExecuteAsync(null);

        var section = vm.Rows.SkipWhile(r => !(r.IsHeader && r.Label == PropertiesViewModel.FullHeadersSection)).ToList();
        Assert.Same(section[0], shown);
        Assert.Equal(6, section.Count(r => !r.IsHeader));
        Assert.Equal("Full headers loaded, 6 headers", announced);
        Assert.Equal(Headers, vm.RawHeaders);
        Assert.False(vm.ShowFullHeadersCommand.CanExecute(null));   // once is enough
    }

    [Fact]
    public async Task Vm_CopyRawHeaders_FetchesIfNeeded_AndCopiesTheTextAsIs()
    {
        var clipboard = new FakeClipboard();
        using var vm = MakeVm(_ => Task.FromResult(Headers), clipboard);

        await vm.CopyRawHeadersCommand.ExecuteAsync(null);

        Assert.Equal(Headers, clipboard.Text);
        // Copying does not list them: that is Full headers' job.
        Assert.DoesNotContain(vm.Rows, r => r.SectionName == PropertiesViewModel.FullHeadersSection);
    }

    [Fact]
    public async Task Vm_WhenTheOriginalIsGone_SaysWhy_AndListsNothing()
    {
        using var vm = MakeVm(_ => Task.FromException<string>(
            new MessageOriginalUnavailableException("The message is no longer on the server.")));
        string? announced = null;
        vm.AnnouncementRequested += (text, _) => announced = text;

        await vm.ShowFullHeadersCommand.ExecuteAsync(null);

        Assert.Equal("Full headers are not available. The message is no longer on the server.", vm.HeadersStatus);
        Assert.Equal(vm.HeadersStatus, announced);
        Assert.DoesNotContain(vm.Rows, r => r.SectionName == PropertiesViewModel.FullHeadersSection);
        Assert.True(vm.ShowFullHeadersCommand.CanExecute(null));    // can try again
    }

    [Fact]
    public async Task Vm_WhenTheServerCannotBeReached_SaysSo()
    {
        using var vm = MakeVm(_ => Task.FromException<string>(new IOException("connection reset")));
        await vm.ShowFullHeadersCommand.ExecuteAsync(null);
        Assert.Equal("Full headers could not be loaded. Check the connection and try again.", vm.HeadersStatus);
    }

    [Fact]
    public async Task Vm_Dispose_CancelsAFetchInFlight_Quietly()
    {
        var started = new TaskCompletionSource();
        var vm = MakeVm(async ct =>
        {
            started.SetResult();
            await Task.Delay(Timeout.Infinite, ct);
            return Headers;
        });
        string? announced = null;
        vm.AnnouncementRequested += (text, _) => announced = text;

        var show = vm.ShowFullHeadersCommand.ExecuteAsync(null);
        await started.Task;
        vm.Dispose();
        await show;

        Assert.Null(announced);
        Assert.DoesNotContain(vm.Rows, r => r.SectionName == PropertiesViewModel.FullHeadersSection);
    }

    [Fact]
    public async Task Vm_CopyAll_IncludesTheRawHeadersOnceLoaded()
    {
        var clipboard = new FakeClipboard();
        using var vm = MakeVm(_ => Task.FromResult(Headers), clipboard);
        await vm.ShowFullHeadersCommand.ExecuteAsync(null);

        vm.CopyAllCommand.Execute(null);

        Assert.Contains("Raw headers", clipboard.Text);
        Assert.Contains("\tMon, 2 Nov 2026 10:00:00 +0000", clipboard.Text);
    }

    // ── Opened .eml messages ─────────────────────────────────────────────────

    [Fact]
    public async Task OpenedMessage_HeadersComeFromTheOpenedFile()
    {
        using var service = new OpenedMessageService();
        var detail = service.Open(Encoding.ASCII.GetBytes(Headers + "\r\n\r\nBody\r\n"));

        var raw = await service.GetRawHeadersAsync(detail.AccountId, detail.FolderName, detail.MessageId, Ct);

        Assert.Equal(Headers, raw);
    }

    [Fact]
    public async Task OpenedMessage_Closed_IsUnavailable()
    {
        using var service = new OpenedMessageService();
        var detail = service.Open(Encoding.ASCII.GetBytes(Headers + "\r\n\r\nBody\r\n"));
        service.Close(detail.MessageId);

        await Assert.ThrowsAsync<MessageOriginalUnavailableException>(() =>
            service.GetRawHeadersAsync(detail.AccountId, detail.FolderName, detail.MessageId, Ct));
    }

    [Fact]
    public async Task ABackendWithNoWayToGetThem_SaysTheyAreUnavailable()
    {
        IMailService stub = new StubImapMailService();
        await Assert.ThrowsAsync<MessageOriginalUnavailableException>(() =>
            stub.GetRawHeadersAsync(Guid.NewGuid(), "INBOX", "1", Ct));
    }

    /// <summary>The given headers, then body bytes forever, counting how many of those were read.</summary>
    private sealed class HeadersThenEndlessBody(byte[] headers) : Stream
    {
        private int _position;
        public long BodyBytesRead { get; private set; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = 0;
            while (n < count && _position < headers.Length) buffer[offset + n++] = headers[_position++];
            if (n > 0) return n;   // headers end a read, as a socket's packets would
            buffer.AsSpan(offset, count).Fill((byte)'b');
            BodyBytesRead += count;
            return count;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

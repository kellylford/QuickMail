using System;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;
using QuickMail.Views;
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
        var headers = await MessageHeaderBlock.ReadAsync(Encoding.ASCII.GetBytes(Headers + "\r\n\r\nBody text\r\n"), Ct);
        Assert.Equal(Headers, headers.Raw);
        Assert.False(headers.Truncated);
    }

    [Fact]
    public async Task Read_StopsAtABareLfBlankLine()
    {
        var headers = await MessageHeaderBlock.ReadAsync(Encoding.ASCII.GetBytes("From: a@b\nTo: c@d\n\nBody\n"), Ct);
        Assert.Equal("From: a@b\nTo: c@d", headers.Raw);
    }

    [Fact]
    public async Task Read_AMessageWithNoBody_IsAllHeaders_AndNotTruncated()
    {
        var headers = await MessageHeaderBlock.ReadAsync(Encoding.ASCII.GetBytes("From: a@b\r\nTo: c@d\r\n"), Ct);
        Assert.Equal("From: a@b\r\nTo: c@d", headers.Raw);
        Assert.False(headers.Truncated);
    }

    [Fact]
    public async Task Read_DoesNotReadTheBody()
    {
        // A body that never ends: reading past the headers would never return.
        using var source = new HeadersThenEndlessBody(Encoding.ASCII.GetBytes(Headers + "\r\n\r\n"));
        var headers = await MessageHeaderBlock.ReadAsync(source, Ct);
        Assert.Equal(Headers, headers.Raw);
        Assert.Equal(0, source.BodyBytesRead);
    }

    [Fact]
    public async Task Read_AtTheCap_CutsAtTheLastWholeLine_AndSaysSo()
    {
        var line = "X-Filler: " + new string('a', 100) + "\r\n";
        var many = string.Concat(Enumerable.Repeat(line, MessageHeaderBlock.MaxBytes / line.Length + 10));

        var headers = await MessageHeaderBlock.ReadAsync(Encoding.ASCII.GetBytes(many), Ct);

        Assert.True(headers.Truncated);
        Assert.True(headers.Raw.Length <= MessageHeaderBlock.MaxBytes);
        Assert.EndsWith(new string('a', 100), headers.Raw);          // a whole line, not part of one
        Assert.All(headers.Raw.Split("\r\n"), l => Assert.Equal(line.TrimEnd(), l));
    }

    [Fact]
    public async Task Read_ACutThatWouldSplitAUtf8Character_StillDecodesAsUtf8()
    {
        // One header longer than the cap, of two-byte characters, with the cap landing mid-character.
        var text = "Subject: " + new string('é', MessageHeaderBlock.MaxBytes);
        var bytes = Encoding.UTF8.GetBytes(text);
        Assert.True((MessageHeaderBlock.MaxBytes - "Subject: ".Length) % 2 == 1);   // the cut splits an é

        var headers = await MessageHeaderBlock.ReadAsync(bytes, Ct);

        Assert.True(headers.Truncated);
        Assert.StartsWith("Subject: ééé", headers.Raw);   // not "Ã©" from a Latin-1 fallback
        Assert.DoesNotContain('Ã', headers.Raw);
    }

    [Fact]
    public async Task Read_Utf8HeadersAreUtf8_AndOther8BitBytesSurviveAsLatin1()
    {
        var utf8 = await MessageHeaderBlock.ReadAsync(Encoding.UTF8.GetBytes("Subject: Café\r\n\r\n"), Ct);
        Assert.Equal("Subject: Café", utf8.Raw);

        var latin1 = await MessageHeaderBlock.ReadAsync(Encoding.Latin1.GetBytes("Subject: Café\r\n\r\n"), Ct);
        Assert.Equal("Subject: Café", latin1.Raw);
    }

    [Fact]
    public async Task Read_OneStray8BitByte_GarblesOnlyItsOwnLine()
    {
        // RFC 6532 UTF-8 headers either side of one Latin-1 line. Decoding the block as a whole used
        // to fall back to Latin-1 for all of it, turning every é into "Ã©".
        var bytes = Encoding.UTF8.GetBytes("Subject: Café crème\r\nFrom: José <j@example.com>\r\n")
            .Concat(Encoding.Latin1.GetBytes("X-Old: naïve\r\n"))
            .Concat(Encoding.UTF8.GetBytes("To: Zoë <z@example.com>\r\n\tfolded über\r\n\r\nBody"))
            .ToArray();

        var headers = await MessageHeaderBlock.ReadAsync(bytes, Ct);

        Assert.Equal(
            "Subject: Café crème\r\nFrom: José <j@example.com>\r\nX-Old: naïve\r\nTo: Zoë <z@example.com>\r\n\tfolded über",
            headers.Raw);
        Assert.DoesNotContain('Ã', headers.Raw);
        Assert.DoesNotContain('�', headers.Raw);
    }

    /// <summary>A header block of exactly <paramref name="size"/> bytes of whole CR LF lines, without
    /// the blank line that ends it.</summary>
    private static byte[] BlockOf(int size)
    {
        var line = "X-Filler: " + new string('a', 1000) + "\r\n";
        var whole = string.Concat(Enumerable.Repeat(line, size / line.Length - 1));
        var last = "X-Last: " + new string('z', size - whole.Length - "X-Last: ".Length - 2) + "\r\n";
        var bytes = Encoding.ASCII.GetBytes(whole + last);
        Assert.Equal(size, bytes.Length);
        return bytes;
    }

    [Theory]
    [InlineData("\r\n")]
    [InlineData("\n")]
    public async Task Read_ABlockOfExactlyTheCap_IsWhole(string blankLine)
    {
        var block = BlockOf(MessageHeaderBlock.MaxBytes);
        var message = block.Concat(Encoding.ASCII.GetBytes(blankLine + "Body\r\n")).ToArray();

        var headers = await MessageHeaderBlock.ReadAsync(message, Ct);

        Assert.False(headers.Truncated);
        Assert.Equal(Encoding.ASCII.GetString(block).TrimEnd('\r', '\n'), headers.Raw);
        Assert.EndsWith("zzz", headers.Raw);
    }

    [Fact]
    public async Task Read_ABlockOfExactlyTheCap_WithNoBody_IsWhole()
    {
        var block = BlockOf(MessageHeaderBlock.MaxBytes);
        var headers = await MessageHeaderBlock.ReadAsync(block, Ct);
        Assert.False(headers.Truncated);
        Assert.EndsWith("zzz", headers.Raw);
    }

    [Fact]
    public async Task Read_ABlockOneByteOverTheCap_IsTruncated_AtTheLineBefore()
    {
        var block = BlockOf(MessageHeaderBlock.MaxBytes + 1);
        var message = block.Concat(Encoding.ASCII.GetBytes("\r\nBody\r\n")).ToArray();

        var headers = await MessageHeaderBlock.ReadAsync(message, Ct);

        Assert.True(headers.Truncated);
        Assert.True(headers.Raw.Length <= MessageHeaderBlock.MaxBytes);
        Assert.DoesNotContain("X-Last", headers.Raw);
        Assert.EndsWith(new string('a', 1000), headers.Raw);
    }

    [Fact]
    public async Task Read_NeverReadsMoreThanMaxReadBytes()
    {
        using var source = new HeadersThenEndlessBody([]);   // no blank line, ever
        var headers = await MessageHeaderBlock.ReadAsync(source, Ct);
        Assert.True(headers.Truncated);
        Assert.Equal(MessageHeaderBlock.MaxReadBytes, source.BodyBytesRead);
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
        Func<CancellationToken, Task<MessageHeaders>>? loader, FakeClipboard? clipboard = null) =>
        new("Message Properties",
            [new PropertySection("Headers", [new PropertyItem("From", "alice@example.com")])],
            clipboard: clipboard ?? new FakeClipboard(),
            rawHeadersLoader: loader);

    private static Func<CancellationToken, Task<MessageHeaders>> Serves(string raw, bool truncated = false) =>
        _ => Task.FromResult(new MessageHeaders(raw, truncated));

    private static FlatRow[] FullHeaderRows(PropertiesViewModel vm) =>
        vm.Rows.Where(r => r.SectionName == PropertiesViewModel.FullHeadersSection && !r.IsHeader).ToArray();

    [Fact]
    public void Vm_DoesNotFetchUntilAsked()
    {
        var calls = 0;
        using var vm = MakeVm(_ => { calls++; return Task.FromResult(new MessageHeaders(Headers)); });

        Assert.Equal(0, calls);
        Assert.True(vm.CanShowFullHeaders);
        Assert.Null(vm.RawHeaders);
        Assert.Empty(FullHeaderRows(vm));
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
        using var vm = MakeVm(Serves(Headers));
        string? announced = null;
        FlatRow? shown = null;
        vm.AnnouncementRequested += (text, _) => announced = text;
        vm.FullHeadersShown += row => shown = row;

        await vm.ShowFullHeadersCommand.ExecuteAsync(null);

        var section = vm.Rows.SkipWhile(r => !(r.IsHeader && r.Label == PropertiesViewModel.FullHeadersSection)).ToList();
        Assert.Same(section[0], shown);
        Assert.Equal(6, FullHeaderRows(vm).Length);
        Assert.Equal("Full headers loaded, 6 headers", announced);
        Assert.Equal(Headers, vm.RawHeaders);
        Assert.False(vm.ShowFullHeadersCommand.CanExecute(null));   // once is enough
    }

    [Fact]
    public async Task Vm_CopyRawHeaders_ThenFullHeaders_StillListsThem()
    {
        // Review item 1: copying used to load the headers without listing them, and Full headers then
        // thought there was nothing left to do.
        var clipboard = new FakeClipboard();
        var calls = 0;
        using var vm = MakeVm(_ => { calls++; return Task.FromResult(new MessageHeaders(Headers)); }, clipboard);

        await vm.CopyRawHeadersCommand.ExecuteAsync(null);
        Assert.Equal(Headers, clipboard.Text);
        Assert.Empty(FullHeaderRows(vm));                           // copying does not list them
        Assert.True(vm.ShowFullHeadersCommand.CanExecute(null));

        await vm.ShowFullHeadersCommand.ExecuteAsync(null);

        Assert.Equal(6, FullHeaderRows(vm).Length);
        Assert.Equal(1, calls);                                     // fetched once, for both
    }

    [Fact]
    public async Task Vm_ButtonsStayEnabledWhileLoading_SoFocusIsNotDropped()
    {
        var release = new TaskCompletionSource<MessageHeaders>();
        using var vm = MakeVm(_ => release.Task);

        var show = vm.ShowFullHeadersCommand.ExecuteAsync(null);
        Assert.Equal(PropertiesViewModel.LoadingStatus, vm.HeadersStatus);
        Assert.True(vm.ShowFullHeadersCommand.CanExecute(null));
        Assert.True(vm.CopyRawHeadersCommand.CanExecute(null));

        release.SetResult(new MessageHeaders(Headers));
        await show;
        Assert.Null(vm.HeadersStatus);
    }

    [Fact]
    public async Task Vm_PressingTwiceWhileLoading_FetchesOnce_AndListsOnce()
    {
        var release = new TaskCompletionSource<MessageHeaders>();
        var calls = 0;
        using var vm = MakeVm(_ => { calls++; return release.Task; });

        var first = vm.ShowFullHeadersCommand.ExecuteAsync(null);
        var second = vm.ShowFullHeadersCommand.ExecuteAsync(null);
        release.SetResult(new MessageHeaders(Headers));
        await Task.WhenAll(first, second);

        Assert.Equal(1, calls);
        Assert.Single(vm.Rows, r => r.IsHeader && r.Label == PropertiesViewModel.FullHeadersSection);
    }

    [Fact]
    public async Task Vm_AddsTheSectionInOneBatch_AndSaysSoFirst()
    {
        using var vm = MakeVm(Serves(Headers));
        var events = new System.Collections.Generic.List<string>();
        vm.Rows.CollectionChanged += (_, e) => events.Add(e.Action.ToString());
        vm.FullHeadersAdding += () => events.Add($"adding:{FullHeaderRows(vm).Length}");
        vm.FullHeadersShown += _ => events.Add("shown");

        await vm.ShowFullHeadersCommand.ExecuteAsync(null);

        Assert.Equal(new[] { "adding:0", nameof(NotifyCollectionChangedAction.Reset), "shown" }, events);
    }

    [Fact]
    public async Task Vm_ListsAtMostAThousandHeaders_AndSaysHowManyMore()
    {
        var raw = string.Join("\r\n", Enumerable.Range(1, PropertiesViewModel.MaxHeaderRows + 250).Select(i => $"X-H{i}: {i}"));
        using var vm = MakeVm(Serves(raw));
        string? announced = null;
        vm.AnnouncementRequested += (text, _) => announced = text;

        await vm.ShowFullHeadersCommand.ExecuteAsync(null);

        // Grouped the same way as the More headers row ("1,250" in English).
        Assert.Equal($"Full headers loaded, {PropertiesViewModel.MaxHeaderRows + 250:N0} headers", announced);
        var rows = FullHeaderRows(vm);
        Assert.Equal(PropertiesViewModel.MaxHeaderRows + 1, rows.Length);
        Assert.Equal("More headers", rows[^1].Label);
        Assert.StartsWith("250 more headers not listed.", rows[^1].Value);
        Assert.Contains("Copy raw headers", rows[^1].Value);
    }

    [Fact]
    public async Task Vm_ShortensAVeryLongValue_ButCopyRawHasAllOfIt()
    {
        var huge = new string('x', 100_000);
        var clipboard = new FakeClipboard();
        using var vm = MakeVm(Serves("X-Long: " + huge), clipboard);

        await vm.ShowFullHeadersCommand.ExecuteAsync(null);
        var row = Assert.Single(FullHeaderRows(vm));
        Assert.True(row.Value.Length < 2200);
        Assert.StartsWith(new string('x', PropertiesViewModel.MaxHeaderValueLength), row.Value);
        Assert.Contains("shortened", row.Value);

        await vm.CopyRawHeadersCommand.ExecuteAsync(null);
        Assert.Contains(huge, clipboard.Text);
    }

    [Fact]
    public async Task Vm_TruncatedHeaders_AreMarked()
    {
        string? announced = null;
        using var vm = MakeVm(Serves("From: a@b", truncated: true));
        vm.AnnouncementRequested += (t, _) => announced = t;

        await vm.ShowFullHeadersCommand.ExecuteAsync(null);

        Assert.Equal("Truncated", FullHeaderRows(vm)[^1].Label);
        Assert.Equal("Full headers loaded, 1 header, truncated", announced);
    }

    [Fact]
    public async Task Vm_WhenTheOriginalIsGone_SaysWhy_ListsNothing_AndCanTryAgain()
    {
        var calls = 0;
        using var vm = MakeVm(_ => ++calls == 1
            ? Task.FromException<MessageHeaders>(new MessageOriginalUnavailableException("The message is no longer on the server."))
            : Task.FromResult(new MessageHeaders(Headers)));
        string? announced = null;
        vm.AnnouncementRequested += (text, _) => announced = text;

        await vm.ShowFullHeadersCommand.ExecuteAsync(null);

        Assert.Equal("Full headers are not available. The message is no longer on the server.", vm.HeadersStatus);
        Assert.Equal(vm.HeadersStatus, announced);
        Assert.Empty(FullHeaderRows(vm));
        Assert.True(vm.ShowFullHeadersCommand.CanExecute(null));

        await vm.ShowFullHeadersCommand.ExecuteAsync(null);
        Assert.Equal(6, FullHeaderRows(vm).Length);
        Assert.Null(vm.HeadersStatus);
    }

    [Fact]
    public async Task Vm_WhenTheServerCannotBeReached_SaysSo()
    {
        using var vm = MakeVm(_ => Task.FromException<MessageHeaders>(new IOException("connection reset")));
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
            return new MessageHeaders(Headers);
        });
        string? announced = null;
        vm.AnnouncementRequested += (text, _) => announced = text;

        var show = vm.ShowFullHeadersCommand.ExecuteAsync(null);
        await started.Task;
        vm.Dispose();
        await show;

        Assert.Null(announced);
        Assert.Empty(FullHeaderRows(vm));
    }

    [Fact]
    public async Task Vm_CopyAll_IncludesTheRawHeadersOnceLoaded_UnderFullHeaders()
    {
        var clipboard = new FakeClipboard();
        using var vm = MakeVm(Serves(Headers), clipboard);
        await vm.ShowFullHeadersCommand.ExecuteAsync(null);

        vm.CopyAllCommand.Execute(null);

        Assert.Contains("Full headers", clipboard.Text);
        Assert.DoesNotContain("Raw headers", clipboard.Text);
        Assert.Contains("\tMon, 2 Nov 2026 10:00:00 +0000", clipboard.Text);
    }

    // ── Where focus goes once they are listed ────────────────────────────────

    private static readonly FlatRow Section = new(PropertiesViewModel.FullHeadersSection, PropertiesViewModel.FullHeadersSection, "", IsHeader: true);
    private static readonly FlatRow SomeRow = new("Headers", "From", "alice@example.com");

    [Fact]
    public void Focus_OnTheFullHeadersButton_GoesToTheSection() =>
        Assert.Same(Section, HeadersFocus.Decide(new(OnFullHeadersButton: true, Nowhere: false, Row: null), Section));

    [Fact]
    public void Focus_Nowhere_GoesToTheSection() =>
        Assert.Same(Section, HeadersFocus.Decide(new(OnFullHeadersButton: false, Nowhere: true, Row: null), Section));

    [Fact]
    public void Focus_OnARow_StaysOnThatRow() =>
        Assert.Same(SomeRow, HeadersFocus.Decide(new(OnFullHeadersButton: false, Nowhere: false, Row: SomeRow), Section));

    [Fact]
    public void Focus_OnTheListItself_GoesToTheSection() =>
        Assert.Same(Section, HeadersFocus.Decide(new(OnFullHeadersButton: false, Nowhere: false, Row: null, OnList: true), Section));

    [Fact]
    public void Focus_StillOnTheRowTheWindowOpenedOn_GoesToTheSection() =>
        Assert.Same(Section, HeadersFocus.Decide(
            new(OnFullHeadersButton: false, Nowhere: false, Row: SomeRow, OnOpeningRow: true), Section));

    [Fact]
    public void Focus_BackOnTheOpeningRowAfterMoving_StaysOnThatRow() =>
        Assert.Same(SomeRow, HeadersFocus.Decide(
            new(OnFullHeadersButton: false, Nowhere: false, Row: SomeRow, OnOpeningRow: false), Section));

    [Fact]
    public void Focus_OnAnotherButton_IsLeftAlone() =>
        Assert.Null(HeadersFocus.Decide(new(OnFullHeadersButton: false, Nowhere: false, Row: null), Section));

    // ── Opened .eml messages ─────────────────────────────────────────────────

    [Fact]
    public async Task OpenedMessage_HeadersComeFromTheOpenedFile()
    {
        using var service = new OpenedMessageService();
        var detail = service.Open(Encoding.ASCII.GetBytes(Headers + "\r\n\r\nBody\r\n"));

        var headers = await service.GetRawHeadersAsync(detail.AccountId, detail.FolderName, detail.MessageId, Ct);

        Assert.Equal(Headers, headers.Raw);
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

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;

namespace QuickMail.ViewModels;

public sealed partial class PropertiesViewModel : ObservableObject, IDisposable
{
    /// <summary>The section header row the parsed full headers are listed under.</summary>
    public static string FullHeadersSection => Strings.PropertiesVm_FullHeadersSection;

    /// <summary>
    /// A row as it is copied and as a screen reader names it: a section header's name alone, a
    /// field as "Field: value" in the UI language's form.
    /// </summary>
    public static string RowText(FlatRow row) =>
        row.IsHeader ? row.Label : StringsHelper.Format(Strings.PropertiesVm_Row, row.Label, row.Value);

    /// <summary>
    /// The most headers listed. The 1 MB limit on the block caps bytes, not rows, and the list is not
    /// virtualized: a hostile message of short headers would otherwise be some 150,000 rows. Real
    /// messages carry tens. Past this, one row says how many more there are.
    /// </summary>
    public const int MaxHeaderRows = 1000;

    /// <summary>
    /// The longest value shown in a row, in characters. A row's value is its accessible name, and one
    /// header can be a megabyte long. Copy raw headers still has all of it.
    /// </summary>
    public const int MaxHeaderValueLength = 2048;

    public string Title { get; }

    /// <summary>
    /// The message's header block as the server holds it, folding intact — what Copy raw headers and
    /// Copy all put on the clipboard. Null until loaded, and always null outside a message's properties.
    /// </summary>
    [ObservableProperty]
    private string? _rawHeaders;

    /// <summary>What <see cref="HeadersStatus"/> says while the headers are being fetched.</summary>
    public static string LoadingStatus => Strings.PropertiesVm_LoadingHeaders;

    /// <summary><see cref="LoadingStatus"/>, or why they could not be loaded. Null otherwise.</summary>
    [ObservableProperty]
    private string? _headersStatus;

    /// <summary>Whether this dialog can show a message's full headers at all.</summary>
    public bool CanShowFullHeaders { get; }

    /// <summary>
    /// All rows in display order. Section headers (IsHeader = true) are interleaved
    /// with data rows so the entire list is navigable as a single focus sequence.
    /// The Full headers section is appended, in one batch, once it has loaded.
    /// </summary>
    public BatchObservableCollection<FlatRow> Rows { get; }

    private readonly IReadOnlyList<PropertySection> _sections;
    private readonly IClipboardService _clipboard;
    private readonly Func<CancellationToken, Task<MessageHeaders>>? _rawHeadersLoader;
    private readonly CancellationTokenSource _cts = new();
    private Task<MessageHeaders?>? _load;   // the one fetch, shared by both buttons; null again after a failure
    private bool _fullHeadersListed;
    private int _listingClaimed;            // 1 once a press has claimed listing the section; never twice
    private bool _truncated;
    private bool _disposed;

    /// <summary>Raised when the VM wants to announce text to the screen reader.
    /// The View subscribes and calls AccessibilityHelper.Announce.</summary>
    public event Action<string, AnnouncementCategory>? AnnouncementRequested;

    /// <summary>
    /// Raised with the Full headers section's header row once it has been added to <see cref="Rows"/>.
    /// The Full headers button is disabled from then on, so the View moves focus to the row if focus is
    /// on that button or nowhere — not if the user has gone elsewhere while the headers loaded.
    /// </summary>
    public event Action<FlatRow>? FullHeadersShown;

    /// <summary>
    /// Raised just before the Full headers section is added, so the View can note where focus is while
    /// that is still true: the rows arrive as one Reset, which can drop focus from a row the user is on,
    /// and the Full headers button is disabled as they land. <see cref="FullHeadersShown"/> follows.
    /// </summary>
    public event Action? FullHeadersAdding;

    /// <param name="clipboard">
    /// Injected so tests need no real clipboard. It defaults to the Windows one, so the many
    /// existing call sites are unaffected — but a VM must not reach into System.Windows itself
    /// (CLAUDE.md MVVM rules), and a test that used the machine-wide clipboard failed whenever any
    /// other process held it.
    /// </param>
    /// <param name="rawHeaders">The headers, already in hand; listed straight away.</param>
    /// <param name="rawHeadersLoader">
    /// Fetches the message's header block when the user asks for it, never before: opening Properties
    /// must not wait on the server. Null outside a message's properties.
    /// </param>
    public PropertiesViewModel(
        string title,
        IReadOnlyList<PropertySection> sections,
        string? rawHeaders = null,
        IClipboardService? clipboard = null,
        Func<CancellationToken, Task<MessageHeaders>>? rawHeadersLoader = null)
    {
        Title             = title;
        _sections         = sections;
        _clipboard        = clipboard ?? ClipboardService.Default;
        _rawHeadersLoader = rawHeadersLoader;
        CanShowFullHeaders = rawHeadersLoader is not null || rawHeaders is not null;

        Rows = new BatchObservableCollection<FlatRow>(sections
            .Where(s => s.Items.Count > 0)
            .SelectMany(s => Enumerable.Concat(
                [new FlatRow(s.Header, s.Header, string.Empty, IsHeader: true)],
                s.Items.Select(item => new FlatRow(s.Header, item.Label, item.Value)))));

        if (rawHeaders is not null)
        {
            _listingClaimed = 1;
            _load = Task.FromResult<MessageHeaders?>(new MessageHeaders(rawHeaders));
            RawHeaders = rawHeaders;
            ListFullHeaders(rawHeaders);
        }
    }

    [RelayCommand]
    private void CopyRow(FlatRow? row)
    {
        if (row is null) return;
        var text = RowText(row);
        _clipboard.SetText(text);
        AnnouncementRequested?.Invoke(StringsHelper.Format(Strings.PropertiesVm_Copied, text), AnnouncementCategory.Result);
    }

    [RelayCommand]
    private void CopyAll()
    {
        var sb = new StringBuilder();
        sb.AppendLine(Title);
        sb.AppendLine(new string('─', Title.Length));
        foreach (var section in _sections)
        {
            sb.AppendLine();
            sb.AppendLine(section.Header);
            foreach (var item in section.Items)
                sb.AppendLine("  " + StringsHelper.Format(Strings.PropertiesVm_Row, item.Label, item.Value));
        }
        if (RawHeaders is not null)
        {
            sb.AppendLine();
            sb.AppendLine(FullHeadersSection);
            sb.AppendLine(RawHeaders);
        }
        _clipboard.SetText(sb.ToString());
        AnnouncementRequested?.Invoke(Strings.PropertiesVm_AllCopied, AnnouncementCategory.Result);
    }

    /// <summary>
    /// Fetches the full headers and lists them, one row per header, under Full headers.
    /// <para>Concurrent executions are allowed so the button stays enabled while the fetch runs: a
    /// button disabled under keyboard focus sends focus nowhere. A second press while loading joins the
    /// same fetch. The button is disabled only once the section is listed, by which time the View has
    /// somewhere to put focus.</para>
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanListFullHeaders), AllowConcurrentExecutions = true)]
    private async Task ShowFullHeadersAsync()
    {
        if (await LoadAsync() is not { } headers) return;
        // Two presses while loading both get here. Only one lists the section, and the check must be
        // atomic: without a UI dispatcher their continuations can run on different threads.
        if (Interlocked.CompareExchange(ref _listingClaimed, 1, 0) != 0) return;

        FullHeadersAdding?.Invoke();
        var (header, count) = ListFullHeaders(headers.Raw);
        AnnouncementRequested?.Invoke(HeadersLoadedText(count, _truncated), AnnouncementCategory.Result);
        FullHeadersShown?.Invoke(header);
    }

    internal static string HeadersLoadedText(int count, bool truncated) => truncated
        ? StringsHelper.Count(count, Strings.PropertiesVm_HeadersLoadedTruncated_One, Strings.PropertiesVm_HeadersLoadedTruncated_Other)
        : StringsHelper.Count(count, Strings.PropertiesVm_HeadersLoaded_One, Strings.PropertiesVm_HeadersLoaded_Other);

    private bool CanListFullHeaders() => CanShowFullHeaders && !_fullHeadersListed;

    /// <summary>
    /// Puts the header block on the clipboard exactly as the server holds it, folding and all — what a
    /// spam report or a mail administrator asks for. Fetches it first if it has not been yet, without
    /// listing it: whether it is listed is Full headers' business. Enabled while loading, as Full
    /// headers is, so focus stays on the button.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanCopyRawHeaders), AllowConcurrentExecutions = true)]
    private async Task CopyRawHeadersAsync()
    {
        if (await LoadAsync() is not { } headers) return;
        _clipboard.SetText(headers.Raw);
        AnnouncementRequested?.Invoke(
            headers.Truncated ? Strings.PropertiesVm_RawHeadersCopiedTruncated : Strings.PropertiesVm_RawHeadersCopied,
            AnnouncementCategory.Result);
    }

    private bool CanCopyRawHeaders() => CanShowFullHeaders;

    /// <summary>The header block, fetched once and shared by both buttons; null on failure, when
    /// <see cref="HeadersStatus"/> says why and the next press tries again.</summary>
    private async Task<MessageHeaders?> LoadAsync()
    {
        if (_rawHeadersLoader is null && _load is null || _disposed) return null;
        var load = _load ??= FetchAsync(_rawHeadersLoader!);
        var headers = await load;
        // A failure is forgotten, so the next press tries again. Only this fetch's own failure: a newer
        // fetch already started by another press is left alone.
        if (headers is null && ReferenceEquals(_load, load)) _load = null;
        return headers;
    }

    private async Task<MessageHeaders?> FetchAsync(Func<CancellationToken, Task<MessageHeaders>> loader)
    {
        HeadersStatus = LoadingStatus;
        try
        {
            var headers = await loader(_cts.Token);
            HeadersStatus = null;
            RawHeaders = headers.Raw;
            _truncated = headers.Truncated;
            return headers;
        }
        catch (OperationCanceledException) when (_disposed)
        {
            return null;   // the window closed; there is no one to tell
        }
        catch (MessageOriginalUnavailableException ex)
        {
            return Fail(StringsHelper.Format(Strings.PropertiesVm_HeadersUnavailable, ex.Message));
        }
        catch (Exception ex)
        {
            LogService.Log("Properties: loading full headers failed", ex);
            return Fail(Strings.PropertiesVm_HeadersFailed);
        }
    }

    private MessageHeaders? Fail(string reason)
    {
        HeadersStatus = reason;
        AnnouncementRequested?.Invoke(reason, AnnouncementCategory.Result);
        return null;
    }

    /// <summary>
    /// Adds the Full headers section in one batch: one collection notification, not one per row, so a
    /// screen reader hears one change and a long list does not rebuild the view thousands of times.
    /// At most <see cref="MaxHeaderRows"/> headers, each value at most <see cref="MaxHeaderValueLength"/>
    /// characters; a row says what was left out and that Copy raw headers has it.
    /// </summary>
    private (FlatRow Header, int Count) ListFullHeaders(string raw)
    {
        var items = MessageHeaderBlock.ToItems(raw);
        var header = new FlatRow(FullHeadersSection, FullHeadersSection, string.Empty, IsHeader: true);

        using (Rows.BeginBatchScope())
        {
            Rows.Add(header);
            foreach (var item in items.Take(MaxHeaderRows))
                Rows.Add(new FlatRow(FullHeadersSection, item.Label, Shorten(item.Value)));

            if (items.Count > MaxHeaderRows)
            {
                var more = items.Count - MaxHeaderRows;
                Rows.Add(new FlatRow(FullHeadersSection, Strings.PropertiesVm_MoreHeaders,
                    StringsHelper.Count(more, Strings.PropertiesVm_MoreHeadersValue_One, Strings.PropertiesVm_MoreHeadersValue_Other)));
            }
            if (_truncated)
                Rows.Add(new FlatRow(FullHeadersSection, Strings.PropertiesVm_Truncated, Strings.PropertiesVm_TruncatedValue));
        }

        _fullHeadersListed = true;
        ShowFullHeadersCommand.NotifyCanExecuteChanged();
        return (header, items.Count);
    }

    private static string Shorten(string value)
    {
        if (value.Length <= MaxHeaderValueLength) return value;
        var cut = char.IsHighSurrogate(value[MaxHeaderValueLength - 1]) ? MaxHeaderValueLength - 1 : MaxHeaderValueLength;
        return StringsHelper.Format(Strings.PropertiesVm_Shortened, value[..cut]);
    }

    /// <summary>Cancels a header fetch still in flight. Called by the window when it closes.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cts.Cancel();
        _cts.Dispose();
    }
}

/// <summary>
/// A single row in the properties ListView. Section header rows (IsHeader = true) act as
/// in-list separators and are focusable but not copyable.
/// </summary>
public record FlatRow(string SectionName, string Label, string Value, bool IsHeader = false);

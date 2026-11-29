using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Services;

namespace QuickMail.ViewModels;

public sealed partial class PropertiesViewModel : ObservableObject, IDisposable
{
    /// <summary>The section header row the parsed full headers are listed under.</summary>
    public const string FullHeadersSection = "Full headers";

    public string Title { get; }

    /// <summary>
    /// The message's header block as the server holds it, folding intact — what Copy raw headers and
    /// Copy all put on the clipboard. Null until loaded, and always null outside a message's properties.
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ShowFullHeadersCommand))]
    private string? _rawHeaders;

    /// <summary>True while the headers are being fetched.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ShowFullHeadersCommand))]
    [NotifyCanExecuteChangedFor(nameof(CopyRawHeadersCommand))]
    private bool _isLoadingHeaders;

    /// <summary>"Loading full headers…", or why they could not be loaded. Null otherwise.</summary>
    [ObservableProperty]
    private string? _headersStatus;

    /// <summary>Whether this dialog can show a message's full headers at all.</summary>
    public bool CanShowFullHeaders { get; }

    /// <summary>
    /// All rows in display order. Section headers (IsHeader = true) are interleaved
    /// with data rows so the entire list is navigable as a single focus sequence.
    /// The Full headers section is appended once it has loaded.
    /// </summary>
    public ObservableCollection<FlatRow> Rows { get; }

    private readonly IReadOnlyList<PropertySection> _sections;
    private readonly IClipboardService _clipboard;
    private readonly Func<CancellationToken, Task<string>>? _rawHeadersLoader;
    private readonly CancellationTokenSource _cts = new();
    private bool _disposed;

    /// <summary>Raised when the VM wants to announce text to the screen reader.
    /// The View subscribes and calls AccessibilityHelper.Announce.</summary>
    public event Action<string, AnnouncementCategory>? AnnouncementRequested;

    /// <summary>
    /// Raised with the Full headers section's header row once it has been added to <see cref="Rows"/>,
    /// so the View can move focus to it: the button that asked for it is disabled from then on.
    /// </summary>
    public event Action<FlatRow>? FullHeadersShown;

    /// <param name="clipboard">
    /// Injected so tests need no real clipboard. It defaults to the Windows one, so the many
    /// existing call sites are unaffected — but a VM must not reach into System.Windows itself
    /// (CLAUDE.md MVVM rules), and a test that used the machine-wide clipboard failed whenever any
    /// other process held it.
    /// </param>
    /// <param name="rawHeadersLoader">
    /// Fetches the message's header block when the user asks for it, never before: opening Properties
    /// must not wait on the server. Null outside a message's properties.
    /// </param>
    public PropertiesViewModel(
        string title,
        IReadOnlyList<PropertySection> sections,
        string? rawHeaders = null,
        IClipboardService? clipboard = null,
        Func<CancellationToken, Task<string>>? rawHeadersLoader = null)
    {
        Title             = title;
        _sections         = sections;
        _clipboard        = clipboard ?? ClipboardService.Default;
        _rawHeadersLoader = rawHeadersLoader;
        CanShowFullHeaders = rawHeadersLoader is not null || rawHeaders is not null;

        Rows = new ObservableCollection<FlatRow>(sections
            .Where(s => s.Items.Count > 0)
            .SelectMany(s => Enumerable.Concat(
                [new FlatRow(s.Header, s.Header, string.Empty, IsHeader: true)],
                s.Items.Select(item => new FlatRow(s.Header, item.Label, item.Value)))));

        if (rawHeaders is not null)
            AddFullHeaders(rawHeaders);
    }

    [RelayCommand]
    private void CopyRow(FlatRow? row)
    {
        if (row is null) return;
        var text = row.IsHeader ? row.Label : $"{row.Label}: {row.Value}";
        _clipboard.SetText(text);
        AnnouncementRequested?.Invoke($"Copied: {text}", AnnouncementCategory.Result);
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
                sb.AppendLine($"  {item.Label}: {item.Value}");
        }
        if (RawHeaders is not null)
        {
            sb.AppendLine();
            sb.AppendLine("Raw headers");
            sb.AppendLine(RawHeaders);
        }
        _clipboard.SetText(sb.ToString());
        AnnouncementRequested?.Invoke("All properties copied", AnnouncementCategory.Result);
    }

    /// <summary>Fetches the full headers and lists them, one row per header, under Full headers.</summary>
    [RelayCommand(CanExecute = nameof(CanLoadFullHeaders))]
    private async Task ShowFullHeadersAsync()
    {
        if (await LoadRawHeadersAsync() is not { } raw) return;
        var header = AddFullHeaders(raw);
        var count = Rows.Count(r => r.SectionName == FullHeadersSection && !r.IsHeader);
        AnnouncementRequested?.Invoke(
            $"Full headers loaded, {count} header{(count == 1 ? "" : "s")}", AnnouncementCategory.Result);
        FullHeadersShown?.Invoke(header);
    }

    private bool CanLoadFullHeaders() => _rawHeadersLoader is not null && RawHeaders is null && !IsLoadingHeaders;

    /// <summary>
    /// Puts the header block on the clipboard exactly as the server holds it, folding and all — what a
    /// spam report or a mail administrator asks for. Fetches it first if it has not been yet.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanCopyRawHeaders))]
    private async Task CopyRawHeadersAsync()
    {
        var raw = RawHeaders ?? await LoadRawHeadersAsync();
        if (raw is null) return;
        _clipboard.SetText(raw);
        AnnouncementRequested?.Invoke("Raw headers copied", AnnouncementCategory.Result);
    }

    private bool CanCopyRawHeaders() => CanShowFullHeaders && !IsLoadingHeaders;

    /// <summary>The header block, fetched once; null, with <see cref="HeadersStatus"/> saying why, on failure.</summary>
    private async Task<string?> LoadRawHeadersAsync()
    {
        if (RawHeaders is not null) return RawHeaders;
        if (_rawHeadersLoader is null || _disposed) return null;

        IsLoadingHeaders = true;
        HeadersStatus = "Loading full headers…";
        try
        {
            var raw = await _rawHeadersLoader(_cts.Token);
            HeadersStatus = null;
            RawHeaders = raw;
            return raw;
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested)
        {
            return null;   // the window closed; there is no one to tell
        }
        catch (MessageOriginalUnavailableException ex)
        {
            return Fail($"Full headers are not available. {ex.Message}");
        }
        catch (Exception ex)
        {
            LogService.Log("Properties: loading full headers failed", ex);
            return Fail("Full headers could not be loaded. Check the connection and try again.");
        }
        finally
        {
            IsLoadingHeaders = false;
        }
    }

    private string? Fail(string reason)
    {
        HeadersStatus = reason;
        AnnouncementRequested?.Invoke(reason, AnnouncementCategory.Result);
        return null;
    }

    private FlatRow AddFullHeaders(string raw)
    {
        var header = new FlatRow(FullHeadersSection, FullHeadersSection, string.Empty, IsHeader: true);
        Rows.Add(header);
        foreach (var item in MessageHeaderBlock.ToItems(raw))
            Rows.Add(new FlatRow(FullHeadersSection, item.Label, item.Value));
        RawHeaders ??= raw;
        return header;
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

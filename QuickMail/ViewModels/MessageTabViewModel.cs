using System;
using CommunityToolkit.Mvvm.ComponentModel;
using QuickMail.Helpers;
using QuickMail.Models;

namespace QuickMail.ViewModels;

/// <summary>
/// Tab view model for an open message.
/// Tracks the message summary and (once loaded) the detail.
/// The reading pane in MainWindow re-renders whenever this tab is activated.
/// </summary>
public sealed partial class MessageTabViewModel : TabSessionViewModel
{
    private const int MaxTitleLength = 60;

    public MailMessageSummary Summary { get; }

    [ObservableProperty]
    private MailMessageDetail? _detail;

    [ObservableProperty]
    private bool _isLoaded;

    public DateTimeOffset OpenedAt { get; } = DateTimeOffset.Now;
    public string? SourceFolderName { get; init; }
    public Guid AccountId { get; init; }

    public MessageTabViewModel(MailMessageSummary summary)
        : base(new TabSessionModel
        {
            Kind       = TabKind.Message,
            ContentKey = summary.MessageId,
            Title      = TruncateTitle(summary.Subject),
            Tooltip    = TooltipFor(summary.Subject),
        })
    {
        Summary = summary;
        Title   = Model.Title;
    }

    partial void OnDetailChanged(MailMessageDetail? value)
    {
        if (value != null)
        {
            IsLoaded = true;
            Title    = TruncateTitle(value.Subject ?? Summary.Subject);
            Model.Tooltip = TooltipFor(value.Subject ?? Summary.Subject);
        }
    }

    // The subject in full; empty stays empty, and the backends' stored "(no subject)" is worded
    // in the UI language.
    internal static string TooltipFor(string? subject) =>
        string.IsNullOrWhiteSpace(subject) ? subject ?? string.Empty : SubjectText.Shown(subject);

    internal static string TruncateTitle(string? raw)
    {
        var s = string.IsNullOrWhiteSpace(raw) ? Resources.Strings.MessageTab_Untitled : SubjectText.Shown(raw).Trim();
        return s.Length > MaxTitleLength ? s[..MaxTitleLength] + "…" : s;
    }
}

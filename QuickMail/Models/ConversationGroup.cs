using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;

namespace QuickMail.Models;

/// <summary>
/// A group of messages sharing the same normalised subject, displayed as a
/// collapsible tree node in conversation view.
/// </summary>
public sealed class ConversationGroup : INotifyPropertyChanged
{
    // A backstop for a row whose RowSpeech name is empty (#928); see MailMessageSummary.ToString.
    public override string ToString() =>
        string.IsNullOrWhiteSpace(Subject) ? Resources.Strings.ConversationGroup_Fallback : Subject;

    /// <summary>The normalised subject used as the grouping key.</summary>
    public string NormalizedSubject { get; init; } = string.Empty;

    private IReadOnlyList<MailMessageSummary> _messages = [];

    /// <summary>Messages in this conversation, newest first.</summary>
    public IReadOnlyList<MailMessageSummary> Messages
    {
        get => _messages;
        init
        {
            _messages = value;
            // Subscribe to each message's PropertyChanged so flag-related
            // computed properties stay in sync when a flag is toggled.
            foreach (var m in _messages)
            {
                if (m is INotifyPropertyChanged npc)
                    npc.PropertyChanged += OnMessagePropertyChanged;
            }
        }
    }

    /// <summary>
    /// Stops listening to the messages. Rows outlive the groups built over them now that a reload keeps
    /// them, so a group that has been replaced or discarded has to let go or it stays alive with them.
    /// </summary>
    public void ReleaseMessages()
    {
        foreach (var m in _messages)
            m.PropertyChanged -= OnMessagePropertyChanged;
    }

    private void OnMessagePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MailMessageSummary.IsFlagged)
            or nameof(MailMessageSummary.FlagLabel)
            or nameof(MailMessageSummary.FlagColorHex)
            or nameof(MailMessageSummary.FlagId))
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasFlagged)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FlagLabel)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FlagColorHex)));
        }
        // The row speaks HasUnread and the unread counts (#800), so reading a message in the group
        // has to refresh the node's name — otherwise it keeps saying "Has unread" or "2 unread"
        // after that stops being true.
        else if (e.PropertyName is nameof(MailMessageSummary.Subject)
                 or nameof(MailMessageSummary.From)
                 or nameof(MailMessageSummary.Date))
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Subject)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SubjectDisplay)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(LastSenderName)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DateDisplay)));
        }
        else if (e.PropertyName is nameof(MailMessageSummary.Preview))
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Preview)));
        }
        else if (e.PropertyName is nameof(MailMessageSummary.IsRead))
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasUnread)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(UnreadCount)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(UnreadOfTotal)));
        }
    }

    // ── Computed from the newest message ─────────────────────────────────────

    /// <summary>Display subject taken from the newest message.</summary>
    public string Subject => Messages.Count > 0 ? Messages[0].Subject : NormalizedSubject;

    /// <summary>
    /// The subject as the conversation row shows and speaks it: the stored no-subject stand-in reads
    /// "(no subject)" in the UI language; a blank subject stays blank. Display only: grouping and
    /// sorting use <see cref="Subject"/>.
    /// </summary>
    public string SubjectDisplay =>
        Subject == Helpers.SubjectText.NoSubjectStored ? Helpers.SubjectText.Shown(Subject) : Subject;

    /// <summary>Sender name of the most recent (newest) message in the conversation.</summary>
    public string LastSenderName => Messages.Count > 0 ? Messages[0].From : string.Empty;

    /// <summary>Preview text taken from the newest message.</summary>
    public string Preview => Messages.Count > 0 ? Messages[0].Preview : string.Empty;

    /// <summary>Formatted date of the newest message.</summary>
    public string DateDisplay => Messages.Count > 0 ? Messages[0].DateDisplay : string.Empty;

    /// <summary>Number of messages in the conversation.</summary>
    public int Count => Messages.Count;

    /// <summary>True when at least one message in the conversation is unread.</summary>
    public bool HasUnread => Messages.Any(m => !m.IsRead);

    /// <summary>How many messages in the conversation are unread (#800).</summary>
    public int UnreadCount => Messages.Count(m => !m.IsRead);

    /// <summary>Unread messages out of all of them, spoken as "2 of 5 unread" (#800).</summary>
    public UnreadTally UnreadOfTotal => new(UnreadCount, Messages.Count);

    /// <summary>True when at least one message in the conversation is flagged.</summary>
    public bool HasFlagged => Messages.Any(m => m.IsFlagged);

    /// <summary>The flag name of the first flagged message in the group, or null if none are flagged.</summary>
    public string? FlagLabel => Messages.FirstOrDefault(m => m.IsFlagged)?.FlagLabel;

    /// <summary>The color of the first flagged message's flag, or null if none are flagged.</summary>
    public string? FlagColorHex => Messages.FirstOrDefault(m => m.IsFlagged)?.FlagColorHex;

    // The accessibility label is no longer built here. Which fields a conversation row speaks,
    // and in what order, is the user's RowKind.Conversation layout — composed by
    // Helpers.RowSpeechBuilder and bound by Views.RowSpeech. The properties above are its inputs.

    // ── IsExpanded (INotifyPropertyChanged for TwoWay binding) ───────────────

    private bool _isExpanded;

    /// <summary>
    /// Whether this conversation node is expanded in the tree.
    /// Starts collapsed; raises PropertyChanged so TwoWay bindings stay in sync.
    /// </summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded == value) return;
            _isExpanded = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsExpanded)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

using System;
using System.Globalization;
using System.Linq;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;
using QuickMail.Helpers;
using QuickMail.Resources;

namespace QuickMail.Models;

public partial class MailMessageSummary : ObservableObject
{
    // A backstop for a row whose RowSpeech name is empty (#928), which also happens if the user's
    // layout has nothing to say for this message. Without it a screen reader reads the type name.
    // It doesn't follow the user's field layout, which is acceptable for something that should
    // rarely be heard: better a sender and subject than nothing.
    public override string ToString()
    {
        var text = string.Join(". ", new[] { IsUnread ? Strings.RowField_WordUnread : null, From, Subject }
            .Where(part => !string.IsNullOrWhiteSpace(part)));
        return text.Length > 0 ? text : Strings.MailMessage_Fallback;
    }

    /// <summary>When the server was asked for this row's read state, on <c>ReadStateLedger</c>'s clock, so a
    /// mark made since is not undone by it (#1416). 0 when it did not come straight from a server.</summary>
    internal long ReadStateAskedAt { get; set; }

    public string MessageId { get; set; } = string.Empty;
    public Guid AccountId { get; set; }
    public string FolderName { get; set; } = string.Empty;

    /// <summary>Human-readable source location for the row's accessible name, populated only in
    /// aggregate/virtual views (All Mail, All Inboxes, saved views, From/To groups) so the row can say
    /// where the message lives (#423). Holds the folder alone ("Inbox"), or an account-qualified
    /// "&lt;account&gt; -- &lt;folder&gt;" when the aggregate spans more than one account. Empty in
    /// single-folder views, where the folder is implied.
    /// <para>Observable (#451): rows shown before the folder list is known (a profile with no
    /// persisted folder list yet, so the startup All Mail comes up from the message cache alone) are
    /// stamped again when the folder list arrives, and the row's accessible-name MultiBinding has to
    /// hear about it. Setting the value it already holds raises nothing, so re-stamping an
    /// already-labelled list is silent.</para></summary>
    [ObservableProperty]
    private string _folderDisplayName = string.Empty;

    /// <summary>
    /// The RFC 5322 Message-ID header, a stable identity for the *same physical message* across
    /// every folder/label it appears in (unlike <see cref="MessageId"/>, which is a per-folder
    /// IMAP UID). Used to collapse duplicate copies in aggregate views — Gmail exposes one message
    /// in many IMAP folders (INBOX, All Mail, labels…), each with a different UID but the same
    /// Message-ID. Empty when the server did not supply one; empty identities are never merged.
    /// </summary>
    public string InternetMessageId { get; set; } = string.Empty;

    /// <summary>
    /// The sender as the message list shows and speaks it: the display name where there is one,
    /// otherwise the bare address. Never carries the address alongside a name — that is
    /// <see cref="FromEmail"/>'s job.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FromWithAddress))]
    private string _from = string.Empty;

    /// <summary>
    /// The sender's bare email address(es), comma-separated in the rare case a From header names
    /// more than one mailbox. Kept apart from <see cref="From"/> so the list can say only the name
    /// while rules, Find Mail From Contact, and search still have the address to match (#803).
    /// Empty on rows cached before this field existed; matchers fall back to <see cref="From"/>.
    /// </summary>
    public string FromEmail { get; set; } = string.Empty;

    /// <summary>
    /// The sender with the address beside the name: "Name &lt;address&gt;", the shape Graph rows held in
    /// <see cref="From"/> before #801. Matchers read it, so a rule or search that matched there still does and an
    /// IMAP or POP3 row now matches on its address too (#803). Properties shows it: a message's own when no body is
    /// cached to give the full sender, and every sender of a conversation or a From view group, through
    /// <see cref="Helpers.SenderList"/> (review of #806). Never the message list, which shows <see cref="From"/>.
    /// <see cref="From"/> alone where there is no separate address — a row cached before <see cref="FromEmail"/>
    /// existed, or a sender with no name, whose From already is the address.
    /// </summary>
    /// <remarks>
    /// Not a header: the name is left unquoted, so "Ford, Kelly &lt;kelly@example.com&gt;" parses as two addresses.
    /// Where the result is replied to or written to a file, use <c>AddressListFormat.Mailbox</c> (review of #806).
    /// </remarks>
    public string FromWithAddress =>
        string.IsNullOrEmpty(FromEmail) || string.Equals(From, FromEmail, StringComparison.OrdinalIgnoreCase)
            ? From
            : string.IsNullOrEmpty(From) ? FromEmail : $"{From} <{FromEmail}>";

    // Observable because a reload keeps the row and updates it (see CopyLoadedStateFrom): the Outbox's
    // subject carries the item's state, so "Queued: Hello" has to become "Failed: Hello" on screen.
    [ObservableProperty]
    private string _to = string.Empty;

    /// <summary>
    /// The Cc line, in the same "Name &lt;address&gt;" list form as <see cref="To"/>. Read by a rule's "Sent to"
    /// condition, which matches To or Cc as Outlook's (and so a Graph server rule's) does. Empty on rows cached
    /// before this field existed whose body was never cached, until the summary is fetched again (for an IMAP message
    /// below the sync's high-water mark, when its folder or a view is opened).
    /// </summary>
    public string Cc { get; set; } = string.Empty;

    /// <summary>
    /// The subject as stored: what the backend reported, which is <see cref="SubjectText.NoSubjectStored"/>
    /// for a message with none. Sorting, searching, grouping and the cache use this; the list shows
    /// and speaks <see cref="SubjectDisplay"/>.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SubjectDisplay))]
    private string _subject = string.Empty;

    /// <summary>
    /// The subject as the message list shows and speaks it: the stand-in a backend stores for a
    /// message with no subject reads "(no subject)" in the UI language, so a row is never part
    /// English. A blank subject stays blank, as it always has.
    /// Display only: never stored, sorted or searched on.
    /// </summary>
    [JsonIgnore]
    public string SubjectDisplay => SubjectText.Display(Subject);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DateDisplay))]
    [NotifyPropertyChangedFor(nameof(DateFullDisplay))]
    private DateTimeOffset _date;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusDisplay))]
    [NotifyPropertyChangedFor(nameof(ReadStatusLabel))]
    [NotifyPropertyChangedFor(nameof(IsUnread))]
    private bool _isRead;

    /// <summary>
    /// Positive form of <see cref="IsRead"/>. The spoken "Unread" field is phrased positively so
    /// that <see cref="Models.SpeakMode.WhenTrue"/> means "say it only when the message is unread"
    /// — the common request — rather than the inverse.
    /// </summary>
    public bool IsUnread => !IsRead;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusDisplay))]
    [NotifyPropertyChangedFor(nameof(ReadStatusLabel))]
    private bool _isReplied;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusDisplay))]
    [NotifyPropertyChangedFor(nameof(ReadStatusLabel))]
    private bool _isForwarded;

    [ObservableProperty]
    private string _preview = string.Empty;

    [ObservableProperty]
    private bool _hasAttachments;

    /// <summary>
    /// Whether <see cref="HasAttachments"/> was actually decided (#931). False only for an IMAP summary the server sent
    /// without a usable BODYSTRUCTURE: its row is left unchecked for the one-time pass rather than recorded as having
    /// none. Not stored; the store keeps its own att_checked.
    /// </summary>
    public bool AttachmentsKnown { get; set; } = true;

    public bool IsMailingList { get; set; }

    // ── Flag state ────────────────────────────────────────────────────────────

    /// <summary>
    /// The Guid string of the named flag applied to this message.
    /// Null when the message is not flagged.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFlagged))]
    [NotifyPropertyChangedFor(nameof(FlagLabel))]
    [NotifyPropertyChangedFor(nameof(StatusDisplay))]
    private string? _flagId;

    /// <summary>Display name of the applied flag, denormalized for rendering. Null when unflagged.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FlagLabel))]
    private string? _flagName;

    /// <summary>Hex color of the applied flag, denormalized for rendering. Null when unflagged.</summary>
    [ObservableProperty]
    private string? _flagColorHex;

    /// <summary>True when this message has a named flag applied.</summary>
    public bool IsFlagged => FlagId is not null;

    /// <summary>
    /// Human-readable flag name for accessibility. Empty string when not flagged.
    /// </summary>
    public string FlagLabel => FlagName ?? string.Empty;

    /// <summary>
    /// Whether the IMAP server reported this message as \Flagged.
    /// Transient — used during sync reconciliation; not persisted directly.
    /// </summary>
    public bool IsServerFlagged { get; set; }

    // ── Watch state ───────────────────────────────────────────────────────────

    /// <summary>
    /// True when this message belongs to a conversation the user is watching (Ctrl+Shift+W).
    /// <para>Transient and derived: the watch list (<c>watches.json</c>) is the single source of
    /// truth, and this is stamped from it after a load and after a toggle. It has no database
    /// column and is never serialized — a persisted copy could disagree with the watch list, and a
    /// disagreement would have no correct resolution.</para>
    /// <para>Observable so that toggling refreshes the row's spoken text in place, without
    /// rebuilding the list and losing focus. Deliberately absent from
    /// <c>MainViewModel.ReconcileMessageState</c>: a freshly fetched summary has never been stamped,
    /// so copying it over an existing row would clear the flag on every aggregate merge.</para>
    /// </summary>
    [ObservableProperty]
    private bool _isWatched;

    /// <summary>
    /// Brings this row up to date from a reload of the same message, keeping the instance: the
    /// selection, the row's container and any open tab all hold on to it. The identity fields are
    /// copied too, since an aggregate view can move a row onto another folder's copy of the message.
    /// Not <see cref="IsWatched"/> or <see cref="FolderDisplayName"/>: a loaded message has had neither
    /// stamped yet, and the load stamps the row afterwards.
    /// </summary>
    public void CopyLoadedStateFrom(MailMessageSummary fresh)
    {
        MessageId         = fresh.MessageId;
        AccountId         = fresh.AccountId;
        FolderName        = fresh.FolderName;
        InternetMessageId = fresh.InternetMessageId;
        From              = fresh.From;
        FromEmail         = fresh.FromEmail;
        To                = fresh.To;
        Cc                = fresh.Cc;
        Subject           = fresh.Subject;
        Date              = fresh.Date;
        IsRead            = fresh.IsRead;
        IsReplied         = fresh.IsReplied;
        IsForwarded       = fresh.IsForwarded;
        HasAttachments    = fresh.HasAttachments;
        IsMailingList     = fresh.IsMailingList;
        IsServerFlagged   = fresh.IsServerFlagged;

        // A list from the server carries no preview for some rows and no flag names for any.
        if (!string.IsNullOrEmpty(fresh.Preview)) Preview = fresh.Preview;
        if (fresh.FlagName != null || fresh.FlagColorHex != null || fresh.FlagId != FlagId)
        {
            FlagName     = fresh.FlagName;
            FlagColorHex = fresh.FlagColorHex;
        }
        FlagId = fresh.FlagId;
    }

    // ── Computed display ──────────────────────────────────────────────────────

    /// <summary>
    /// Single-word status shown in the status column.
    /// Priority: Flag name > Replied > Fwd > New > (blank for read).
    /// </summary>
    public string StatusDisplay
    {
        get
        {
            if (IsFlagged)   return FlagLabel;
            if (IsReplied)   return Strings.MailMessage_StatusReplied;
            if (IsForwarded) return Strings.MailMessage_StatusForwarded;
            if (!IsRead)     return Strings.MailMessage_StatusNew;
            return string.Empty;
        }
    }

    /// <summary>
    /// Human-readable read/status label for accessibility announcements.
    /// Returns "replied", "forwarded", "unread", or "read".
    /// Flag status is announced separately via FlagLabel.
    /// </summary>
    public string ReadStatusLabel
    {
        get
        {
            // The same words the replied, forwarded and unread fields say, so a row reads one way.
            if (IsReplied)   return Strings.RowField_WordReplied;
            if (IsForwarded) return Strings.RowField_WordForwarded;
            if (!IsRead)     return Strings.RowField_WordUnread;
            return Strings.RowField_WordRead;
        }
    }

    /// <summary>
    /// The date the message list shows and speaks, in the user's regional format: the short time
    /// for a message from today, the short date otherwise (#1110).
    /// </summary>
    public string DateDisplay => FormatListDate(Date, DateTimeOffset.Now, CultureInfo.CurrentCulture);

    /// <summary>
    /// <see cref="DateDisplay"/> for a given moment and culture: <paramref name="date"/> in local
    /// time, as <paramref name="culture"/>'s short time when it falls on <paramref name="now"/>'s
    /// day and as its short date otherwise. It used to be a fixed "M/d/yyyy", and "h:mm" with A or
    /// P, which read 11/26/2026 to someone whose dates are 26/11/2026 (#1110).
    /// </summary>
    public static string FormatListDate(DateTimeOffset date, DateTimeOffset now, CultureInfo culture)
    {
        var local = date.ToLocalTime();
        return local.Date == now.ToLocalTime().Date
            ? RegionalDates.ShortTime(local.DateTime, culture)
            : RegionalDates.ShortDate(local.DateTime, culture);
    }

    /// <summary>
    /// The full date and time in the machine's local zone ("Saturday, November 28, 2026 2:04 PM"),
    /// for the reading pane and message window headers. Empty when the message has no date.
    /// </summary>
    /// <remarks>
    /// The headers used to bind <see cref="Date"/> with <c>StringFormat='{}{0:f}'</c>. A
    /// <see cref="DateTimeOffset"/> formats its <em>own</em> clock time, so a message whose Date
    /// header arrived as UTC (the usual case for IMAP) showed in UTC, while the message list beside
    /// it, which converts with <see cref="DateTimeOffset.ToLocalTime"/>, showed local time (#1129).
    /// Formatting here also uses the user's culture, as every other date in the app does, where a
    /// binding's StringFormat uses the element's Language (en-US unless the app overrides it).
    /// </remarks>
    public string DateFullDisplay =>
        Date == default ? string.Empty : Date.ToLocalTime().ToString("f", CultureInfo.CurrentCulture);
}

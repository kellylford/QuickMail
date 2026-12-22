using System;

namespace QuickMail.Models;

// AllMail/Important/Starred are Gmail's virtual folders (\All, \Important, \Flagged). They mirror
// content that also lives in real folders, so they are deprioritized when picking the representative
// copy for a deduplicated aggregate view (see MessageDeduplicator). They are NOT excluded from sync —
// [Gmail]/All Mail is the only home of archived mail, so excluding it would lose messages.
// Outbox is appended last: the value is persisted as an integer in the Folder table, so existing
// members must keep their positions. Only the virtual Outbox sentinel carries it (issue #637).
public enum SpecialFolderKind { None, Inbox, Sent, Drafts, Trash, Junk, AllMail, Important, Starred, Archive, Outbox }

public class MailFolderModel
{
    public Guid AccountId { get; set; }
    public bool IsHeader { get; set; }
    public string FullName { get; set; } = string.Empty;
    /// <summary>
    /// Parent folder identifier for backends that model hierarchy by parent reference rather than
    /// by a path-separated name (Microsoft Graph). Null for IMAP, where nesting is encoded in
    /// <see cref="FullName"/> via the namespace separator. When non-null on any folder in a set,
    /// <c>FolderTreeBuilder</c> builds the hierarchy from parent IDs instead of the separator.
    /// </summary>
    public string? ParentId { get; set; }
    /// <summary>
    /// The IMAP server's hierarchy separator for this folder, as the server reported it when the
    /// folders were listed; null for Microsoft 365 and POP3, and for a list read back from the cache
    /// at startup. Rename Folder (#1083) uses it to know which folders are inside a renamed one and
    /// which characters a name cannot have, rather than guessing from the names.
    /// </summary>
    public char? HierarchySeparator { get; set; }
    /// <summary>
    /// The folder's name as the backend reports it, or as QuickMail names the Inbox ("Inbox").
    /// Stored in the cache and compared by rules, imports and renames, so it stays as it is in every
    /// UI language. What a person sees or hears is <see cref="ShownName"/>.
    /// </summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>
    /// True for the Inbox that QuickMail names rather than the server: IMAP's INBOX and POP3's
    /// built-in Inbox, which the backends list with the name "Inbox". A Microsoft 365 folder's
    /// FullName is an opaque id, so its Inbox keeps the name the mailbox gives it, as every other
    /// folder does.
    /// </summary>
    public bool IsAppNamedInbox =>
        !IsHeader && ParentId is null && Helpers.FolderPaths.IsAppNamedInbox(FullName, DisplayName);

    /// <summary>
    /// The name as shown and spoken: the Inbox QuickMail names in the UI language ("Postvak IN" in
    /// Dutch), the account's own Drafts, Sent, Trash, Junk and Archive (and Gmail's All Mail,
    /// Important and Starred) in the UI language when the
    /// server names them in English (<see cref="WordedSpecialName"/>), every other folder by
    /// <see cref="DisplayName"/>. Display only: never stored or compared.
    /// </summary>
    public string ShownName => IsAppNamedInbox ? Resources.Strings.Folder_InboxName : WordedSpecialName ?? DisplayName;

    /// <summary>
    /// This folder's name in the UI language when it is one of the account's own special folders
    /// with a common English name, else null. IMAP and POP3 only (no <see cref="ParentId"/>): a
    /// Microsoft 365 folder keeps the name its mailbox gives it, as its Inbox does. A folder with a
    /// special <see cref="Kind"/> is worded when its name is a common one for that kind ("Sent
    /// Items", "[Gmail]/Sent Mail") and it is the account's own (<see cref="IsOwnStandard"/> not
    /// false, so "Clients/Archive", or a second "Deleted Messages" beside the tagged Trash, keeps its
    /// name). A folder with no kind keeps its name, whatever it is called: it may sit beside the
    /// account's real one ("Sent Items" left from a migration, next to the tagged "Sent"), and two
    /// folders must never read the same. <see cref="KeepsStoredName"/> covers what only the whole
    /// account's list can show.
    /// </summary>
    private string? WordedSpecialName => KeepsStoredName ? null : CandidateSpecialName;

    /// <summary>The word this folder would be shown by, judged on the folder alone.</summary>
    internal string? CandidateSpecialName =>
        IsHeader || ParentId is not null || IsOwnStandard == false ? null
        : Helpers.FolderPaths.WordedSpecialName(Kind, DisplayName);

    /// <summary>
    /// True when the account's folder list shows this special folder must keep its stored name, so
    /// no two folders read the same: the server tags another folder with the same use (Dovecot gives
    /// \Sent to both "Sent" and "Sent Messages"), or another folder is already called by the word it
    /// would be shown by (a "Verzonden items" made by Outlook in Dutch). Decided per account by
    /// <see cref="Helpers.FolderPaths.DecideSpecialNames"/> whenever the account's list is set.
    /// Display only; not stored.
    /// </summary>
    public bool KeepsStoredName { get; set; }

    public int UnreadCount { get; set; }
    /// <summary>Total number of messages in the folder as reported by the server at connection time.</summary>
    public int MessageCount { get; set; }
    /// <summary>True for Trash, Junk, Sent, and Drafts — excluded from the All Mail aggregate view.</summary>
    public bool ExcludeFromAllMail { get; set; }
    /// <summary>Identifies special-purpose folders for virtual aggregate views.</summary>
    public SpecialFolderKind Kind { get; set; }

    /// <summary>
    /// For a folder with a <see cref="Kind"/>: true when it is the account's own folder of that kind
    /// (the one the server tags, or the one the account uses by its name), false when it only shares
    /// a standard folder's name, such as "Clients/Archive" beside the account's Archive. Null when
    /// the backend did not decide, which counts as the account's own: a folder list cached before
    /// this was kept, POP3's four built-in folders, and Graph folders with no kind. IMAP decides
    /// for every folder it lists; the Inbox is refused by name whatever this says. Delete Folder
    /// and Rename refuse the account's own standard folders (#1281).
    /// </summary>
    public bool? IsOwnStandard { get; set; }

    /// <summary>
    /// Gmail's virtual folders — All Mail, Important, Starred — whose IMAP unread counts overlap the
    /// Inbox and labels and include old archived mail, so they don't mean "new mail." Their unread
    /// count is hidden in the folder tree and excluded from the account unread total, otherwise the
    /// tree shows a high count while the Inbox is empty and the account total double-counts (#227).
    /// </summary>
    public bool SuppressUnreadCount =>
        Kind is SpecialFolderKind.AllMail or SpecialFolderKind.Important or SpecialFolderKind.Starred;

    /// <summary>Accessibility label: headers just show the name; folders include unread count.</summary>
    public string AutomationName =>
        IsHeader ? DisplayName
        : UnreadCount > 0 ? Resources.StringsHelper.Count(UnreadCount, Resources.Strings.Folder_NameUnread_One, Resources.Strings.Folder_NameUnread_Other, ShownName)
        : ShownName;

    public override string ToString() =>
        IsHeader ? DisplayName
        : UnreadCount > 0 ? $"{ShownName} ({UnreadCount})" : ShownName;
}

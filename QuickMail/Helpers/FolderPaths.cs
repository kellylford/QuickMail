using System;
using System.Collections.Generic;
using System.Globalization;
using QuickMail.Models;
using QuickMail.Services;

namespace QuickMail.Helpers;

/// <summary>Human-readable folder paths — never a raw Graph folder id.</summary>
public static class FolderPaths
{
    /// <summary>
    /// Human-readable folder path for display. IMAP keeps its separator-delimited FullName; Graph
    /// (whose FullName is an opaque id) is reconstructed from DisplayNames up the ParentId chain,
    /// e.g. "Inbox/Projects/2026", so no one is ever shown a raw folder id.
    /// </summary>
    public static string Build(MailFolderModel folder, IReadOnlyDictionary<string, MailFolderModel> byId)
    {
        if (folder.ParentId == null)
        {
            if (folder.IsAppNamedInbox || string.IsNullOrWhiteSpace(folder.FullName)) return folder.ShownName;
            // The folder's own name as the folder tree shows it: a top-level folder is its name, and
            // a special folder worded by its kind ("[Gmail]/Sent Mail") ends its path with that word.
            // The rest of the path is worded as the folders it names are.
            var stored = folder.DisplayName;
            if (string.Equals(folder.FullName, stored, StringComparison.Ordinal)) return folder.ShownName;
            if (stored.Length > 0 && folder.FullName.Length > stored.Length + 1
                && folder.FullName.EndsWith(stored, StringComparison.Ordinal))
            {
                var prefix = folder.FullName[..^stored.Length];   // ends with the separator
                // The parent as the list has it, so each part reads as the tree shows it.
                if (byId.TryGetValue(prefix[..^1], out var parent) && parent.ParentId == null && !parent.IsHeader)
                    return Build(parent, byId) + prefix[^1] + folder.ShownName;
                return FriendlyPath(prefix, byId) + folder.ShownName;
            }
            return FriendlyPath(folder.FullName, byId);
        }

        var segments = new List<string> { folder.ShownName };
        var current = folder;
        int guard = 0;
        while (current.ParentId != null && byId.TryGetValue(current.ParentId, out var parent) && guard < 64)
        {
            segments.Add(parent.ShownName);
            current = parent;
            guard++;
        }
        // The guard only trips on a ParentId cycle (which Graph shouldn't produce). Surface it in
        // /debug so a subtly-truncated path is discoverable rather than silent.
        if (guard >= 64)
            LogService.Debug($"FolderPaths: path for '{folder.DisplayName}' hit the 64-deep guard — possible ParentId cycle.");
        segments.Reverse();
        return string.Join('/', segments);
    }

    /// <summary>
    /// The path of the folder named <paramref name="fullName"/> among <paramref name="folders"/>, with
    /// IMAP's all-capitals INBOX written as a person would ("Inbox/Receipts"). Falls back to the name
    /// itself when the folder is not in the list — except that an opaque id is never returned when
    /// a display name is known.
    /// </summary>
    public static string Describe(string fullName, IReadOnlyList<MailFolderModel>? folders, string? fallbackDisplayName = null)
    {
        if (folders is { Count: > 0 })
        {
            var byId = new Dictionary<string, MailFolderModel>(StringComparer.Ordinal);
            foreach (var f in folders) byId.TryAdd(f.FullName, f);
            if (byId.TryGetValue(fullName, out var folder))
                return FriendlyInbox(Build(folder, byId));
        }
        // The stored name is English; the Inbox QuickMail names, and the special folders, are worded
        // in the UI language.
        if (string.IsNullOrWhiteSpace(fallbackDisplayName))
            return FriendlyPath(fullName);
        return Shown(fullName, FriendlyInbox(fallbackDisplayName));
    }

    /// <summary>
    /// The name the backends give the Inbox they name themselves (IMAP's INBOX and POP3's built-in
    /// Inbox), and so the name the cache, saved views and config.ini hold for it. Data, not display
    /// text: it stays English in every UI language.
    /// </summary>
    public const string InboxStoredName = "Inbox";

    /// <summary>
    /// True for the Inbox that QuickMail names: a folder whose path is INBOX, in any letter case
    /// as IMAP allows (POP3's built-in Inbox has the path "Inbox"), listed under the name QuickMail
    /// gave it. A Microsoft 365 folder's path is an opaque id, so it never is.
    /// </summary>
    public static bool IsAppNamedInbox(string? fullName, string? storedName) =>
        string.Equals(fullName, "INBOX", StringComparison.OrdinalIgnoreCase)
        && string.Equals(storedName, InboxStoredName, StringComparison.Ordinal);

    /// <summary>
    /// <paramref name="storedName"/> as shown: the Inbox's name in the UI language when it is the
    /// Inbox QuickMail names; a top-level special folder's name in the UI language when its stored
    /// name is a common English one (see <see cref="WordedSpecialName(string?)"/>); else the stored
    /// name as it is. For names kept with saved views, the startup folder and messages, which stay
    /// English.
    /// </summary>
    public static string Shown(string? fullName, string storedName) =>
        IsAppNamedInbox(fullName, storedName) ? Resources.Strings.Folder_InboxName
        : IsTopLevelPath(fullName, storedName) && WordedSpecialName(storedName) is { } worded ? worded
        : storedName;

    // ── Special folders (Drafts, Sent, Trash, Junk, Archive) ──────────────────────────────────────
    //
    // Worded when shown, as the Inbox is, and as Thunderbird and Outlook do: a folder the server
    // names in English ("Sent Items") reads "Verzonden items" in a Dutch UI. Stored names never
    // change; rules, views, the cache and config.ini keep the server's name. Three conditions:
    //  - The UI language has a translation of the name. In English the server's own name stays, so
    //    "Sent Items" still reads "Sent Items".
    //  - The name is one of the common English names for that kind. A folder the server already
    //    names in another language ("Verzonden") keeps its name.
    //  - It is the account's own special folder, as QuickMail knows it: an IMAP or POP3 folder the
    //    backend gives that kind (MailFolderModel.ShownName), or, where only a path and a stored name
    //    are known, a top-level folder whose path is its name. A Microsoft 365 folder's path is an
    //    opaque id and its MailFolderModel has a ParentId, so its special folders keep the names the
    //    mailbox gives them, as its Inbox does.

    private static readonly (SpecialFolderKind Kind, string Key, string[] Names)[] SpecialFolderNames =
    [
        (SpecialFolderKind.Drafts,  "Folder_DraftsName",  ["Drafts"]),
        (SpecialFolderKind.Sent,    "Folder_SentName",    ["Sent", "Sent Items", "Sent Mail", "Sent Messages"]),
        (SpecialFolderKind.Trash,   "Folder_TrashName",   ["Trash", "Deleted Items", "Deleted Messages", "Bin"]),
        (SpecialFolderKind.Junk,    "Folder_JunkName",    ["Junk", "Junk E-mail", "Junk Email", "Spam"]),
        (SpecialFolderKind.Archive, "Folder_ArchiveName", ["Archive", "Archives", "Archived"]),
    ];

    /// <summary>
    /// The name in the UI language for a folder of <paramref name="kind"/> stored as
    /// <paramref name="storedName"/>, or null when it keeps its stored name: the kind is not one of
    /// Drafts, Sent, Trash, Junk and Archive, the stored name is not a common English name for it,
    /// or the UI language has no translation.
    /// </summary>
    public static string? WordedSpecialName(SpecialFolderKind kind, string? storedName)
    {
        if (string.IsNullOrWhiteSpace(storedName)) return null;
        foreach (var (k, key, names) in SpecialFolderNames)
            if (k == kind)
                return IsOneOf(storedName, names) ? Translated(key) : null;
        return null;
    }

    /// <summary>
    /// The name in the UI language for a folder stored as <paramref name="storedName"/> when that is
    /// a common English name of any special folder, else null. For sites that know a folder only by
    /// its path and name, not its kind.
    /// </summary>
    public static string? WordedSpecialName(string? storedName)
    {
        if (string.IsNullOrWhiteSpace(storedName)) return null;
        foreach (var (_, key, names) in SpecialFolderNames)
            if (IsOneOf(storedName, names))
                return Translated(key);
        return null;
    }

    private static bool IsOneOf(string name, string[] names)
    {
        foreach (var n in names)
            if (string.Equals(name, n, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    // The UI language's word, only when it has one of its own: the English (neutral) value means
    // there is no translation, and then the server's name stays.
    private static string? Translated(string key)
    {
        var rm = Resources.Strings.ResourceManager;
        var current = rm.GetString(key, Resources.Strings.Culture);
        var neutral = rm.GetString(key, CultureInfo.InvariantCulture);
        return current is null || string.Equals(current, neutral, StringComparison.Ordinal) ? null : current;
    }

    // A top-level IMAP or POP3 folder: its path is its name. Never a Microsoft 365 folder, whose
    // path is an opaque id.
    private static bool IsTopLevelPath(string? fullName, string? storedName) =>
        !string.IsNullOrEmpty(fullName) && string.Equals(fullName, storedName, StringComparison.Ordinal);

    // The Inbox in the UI language ("Postvak IN/Receipts" in Dutch). Display only: the path itself,
    // which rules, views and the cache keep, stays INBOX.
    private static string FriendlyInbox(string path)
    {
        if (path.Equals("INBOX", StringComparison.Ordinal)) return Resources.Strings.Folder_InboxName;
        // "INBOX." itself too: the start of a path under it, such as "INBOX.Sent", built in parts.
        if (path.Length >= 6 && path.StartsWith("INBOX", StringComparison.Ordinal) && !char.IsLetterOrDigit(path[5]))
            return Resources.Strings.Folder_InboxName + path[5..];
        return path;
    }

    /// <summary>
    /// An IMAP or POP3 path as shown: the Inbox in the UI language, as <see cref="FriendlyInbox"/>
    /// has it, and a top-level special folder at its start worded too ("Archief/2024" in Dutch for
    /// "Archive/2024"). Folders below it keep their own names. When the folder at the top is in
    /// <paramref name="byId"/> (keyed by path), its own <see cref="MailFolderModel.ShownName"/>
    /// decides, so a path and the folder tree always agree; the name alone decides only when the
    /// folder list isn't known. Never for a Microsoft 365 path, which is built from names the
    /// mailbox gives.
    /// </summary>
    internal static string FriendlyPath(string path, IReadOnlyDictionary<string, MailFolderModel>? byId = null)
    {
        var inbox = FriendlyInbox(path);
        if (!string.Equals(inbox, path, StringComparison.Ordinal)) return inbox;
        if (WordedSpecialName(path) is { } whole)
            return byId is not null && byId.TryGetValue(path, out var folder) ? folder.ShownName : whole;
        foreach (var (_, _, names) in SpecialFolderNames)
            foreach (var name in names)
                if (path.Length > name.Length
                    && path.StartsWith(name, StringComparison.OrdinalIgnoreCase)
                    && IsPathSeparator(path[name.Length]))
                {
                    var stored = path[..name.Length];
                    var top = byId is not null && byId.TryGetValue(stored, out var topFolder)
                        ? topFolder.ShownName
                        : WordedSpecialName(stored) ?? stored;
                    return top + path[name.Length..];
                }
        return path;
    }

    // IMAP separators are "/" and "." in practice; never a letter, digit, space or the hyphen and
    // underscore folder names use, so "Sent Items" is not "Sent" followed by a separator.
    private static bool IsPathSeparator(char c) =>
        !char.IsLetterOrDigit(c) && !char.IsWhiteSpace(c) && c != '-' && c != '_';
}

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
            // Each part as the folder tree shows it: the folder's own name last ("[Gmail]/Sent Mail"
            // ends "Verzonden items" in Dutch), and before it the nearest folder above it in the
            // list, by its own path. Parts not in the list keep their names, but for the Inbox.
            var stored = folder.DisplayName;
            if (string.Equals(folder.FullName, stored, StringComparison.Ordinal)) return folder.ShownName;
            if (stored.Length > 0 && folder.FullName.Length > stored.Length + 1
                && folder.FullName.EndsWith(stored, StringComparison.Ordinal))
            {
                var prefix = folder.FullName[..^stored.Length];   // ends with the separator
                var sep = prefix[^1];
                for (int i = prefix.Length - 1; i > 0; i--)
                    if (prefix[i] == sep && byId.TryGetValue(prefix[..i], out var above)
                        && above.ParentId == null && !above.IsHeader)
                        return Build(above, byId) + prefix[i..] + folder.ShownName;
                return FriendlyInbox(prefix) + folder.ShownName;
            }
            return FriendlyInbox(folder.FullName);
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
        // Not in the list (it hasn't loaded, or the folder is gone): only the Inbox QuickMail names is
        // worded, since a special folder can't be told from another of the same name without it.
        if (string.IsNullOrWhiteSpace(fallbackDisplayName))
            return FriendlyInbox(fullName);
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
    /// <paramref name="storedName"/> as shown when the account's folder list isn't known: the Inbox's
    /// name in the UI language when it is the Inbox QuickMail names, else the stored name as it is.
    /// A special folder can't be told from another folder of the same name without the list, so it
    /// keeps its stored name here; pass the list to word it.
    /// </summary>
    public static string Shown(string? fullName, string storedName) =>
        IsAppNamedInbox(fullName, storedName) ? Resources.Strings.Folder_InboxName : storedName;

    /// <summary>
    /// The name of the folder at <paramref name="fullName"/>, stored as <paramref name="storedName"/>
    /// with a saved view, the startup folder or a message, as the folder tree shows it: that
    /// folder's <see cref="MailFolderModel.ShownName"/> when it is in <paramref name="accountFolders"/>
    /// (the account's folders), else as <see cref="Shown(string?, string)"/> has it.
    /// </summary>
    public static string Shown(string? fullName, string storedName, IReadOnlyList<MailFolderModel>? accountFolders)
    {
        if (accountFolders is not null && !string.IsNullOrEmpty(fullName)
            && Find(accountFolders, fullName) is { } folder)
            return folder.ShownName;
        return Shown(fullName, storedName);
    }

    // The folder at a stored path, matched as the startup folder and saved views resolve it: exactly,
    // then ignoring letter case, then ignoring the edge spaces config.ini trims.
    private static MailFolderModel? Find(IReadOnlyList<MailFolderModel> folders, string fullName)
    {
        MailFolderModel? ignoringCase = null, trimmed = null;
        foreach (var f in folders)
        {
            if (f.IsHeader) continue;
            if (string.Equals(f.FullName, fullName, StringComparison.Ordinal)) return f;
            if (ignoringCase is null && string.Equals(f.FullName, fullName, StringComparison.OrdinalIgnoreCase))
                ignoringCase = f;
            else if (trimmed is null && string.Equals(f.FullName.Trim(), fullName.Trim(), StringComparison.OrdinalIgnoreCase))
                trimmed = f;
        }
        return ignoringCase ?? trimmed;
    }

    /// <summary>
    /// Decides, for one account's folder list, which special folders keep their stored names so that
    /// no two folders read the same (<see cref="MailFolderModel.KeepsStoredName"/>): each folder that
    /// is one of two or more of the account's own of a kind (a server that tags both "Sent" and
    /// "Sent Messages" \Sent), and each whose word in the UI language is already another folder's
    /// name ("Verzonden items" made by Outlook in Dutch). Run whenever an account's list is set.
    /// </summary>
    public static void DecideSpecialNames(IReadOnlyList<MailFolderModel> folders)
    {
        foreach (var f in folders) f.KeepsStoredName = false;
        var candidates = new List<(MailFolderModel Folder, string Word)>();
        foreach (var f in folders)
            if (f.CandidateSpecialName is { } word) candidates.Add((f, word));
        if (candidates.Count == 0) return;

        foreach (var (folder, word) in candidates)
        {
            var clash = false;
            foreach (var other in folders)
            {
                if (ReferenceEquals(other, folder) || other.IsHeader || other.AccountId != folder.AccountId) continue;
                if (string.Equals(other.DisplayName, word, StringComparison.OrdinalIgnoreCase)
                    || (other.Kind == folder.Kind && other.CandidateSpecialName is not null))
                {
                    clash = true;
                    break;
                }
            }
            folder.KeepsStoredName = clash;
        }
    }

    // ── Special folders (Drafts, Sent, Trash, Junk, Archive; Gmail's All Mail, Important, Starred) ─
    //
    // Worded when shown, as the Inbox is, and as Thunderbird and Outlook do: a folder the server
    // names in English ("Sent Items") reads "Verzonden items" in a Dutch UI. Stored names never
    // change; rules, views, the cache and config.ini keep the server's name. Three conditions:
    //  - The UI language has a translation of the name. In English the server's own name stays, so
    //    "Sent Items" still reads "Sent Items".
    //  - The name is one of the common English names for that kind. A folder the server already
    //    names in another language ("Verzonden") keeps its name.
    //  - It is the account's own special folder: an IMAP or POP3 folder the backend gives that kind
    //    (MailFolderModel.ShownName). A Microsoft 365 folder has a ParentId, so its special folders
    //    keep the names the mailbox gives them, as its Inbox does.
    // Only a folder model can tell, so a site that knows a folder by its path and stored name looks
    // it up in the account's folder list (Shown with the list, Describe, Build) and shows its
    // ShownName, exactly as the tree does. When the list isn't there (before it has loaded, or the
    // folder is gone) the stored name stays as it is, rather than risk wording the wrong folder.

    private static readonly (SpecialFolderKind Kind, string Key, string[] Names)[] SpecialFolderNames =
    [
        (SpecialFolderKind.Drafts,  "Folder_DraftsName",  ["Drafts"]),
        (SpecialFolderKind.Sent,    "Folder_SentName",    ["Sent", "Sent Items", "Sent Mail", "Sent Messages"]),
        (SpecialFolderKind.Trash,   "Folder_TrashName",   ["Trash", "Deleted Items", "Deleted Messages", "Bin"]),
        (SpecialFolderKind.Junk,    "Folder_JunkName",    ["Junk", "Junk E-mail", "Junk Email", "Spam"]),
        (SpecialFolderKind.Archive, "Folder_ArchiveName", ["Archive", "Archives", "Archived"]),
        // Gmail's [Gmail]/All Mail, Important and Starred (\All, \Important, \Flagged). Only
        // "Starred" for \Flagged: a server's "Flagged" (Dovecot's virtual folder) keeps its name,
        // since Gmail's word for Starred ("Met ster") is not QuickMail's word for a flag.
        (SpecialFolderKind.AllMail,   "Folder_AllMailName",   ["All Mail"]),
        (SpecialFolderKind.Important, "Folder_ImportantName", ["Important"]),
        (SpecialFolderKind.Starred,   "Folder_StarredName",   ["Starred"]),
    ];

    /// <summary>
    /// The name in the UI language for a folder of <paramref name="kind"/> stored as
    /// <paramref name="storedName"/>, or null when it keeps its stored name: the kind is not one of
    /// Drafts, Sent, Trash, Junk, Archive, All Mail, Important and Starred, the stored name is not a common English name for it,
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

    // The Inbox in the UI language ("Postvak IN/Receipts" in Dutch). Display only: the path itself,
    // which rules, views and the cache keep, stays INBOX.
    internal static string FriendlyInbox(string path)
    {
        if (path.Equals("INBOX", StringComparison.Ordinal)) return Resources.Strings.Folder_InboxName;
        // "INBOX." itself too: the start of a path under it, such as "INBOX.Sent", built in parts.
        if (path.Length >= 6 && path.StartsWith("INBOX", StringComparison.Ordinal) && !char.IsLetterOrDigit(path[5]))
            return Resources.Strings.Folder_InboxName + path[5..];
        return path;
    }
}

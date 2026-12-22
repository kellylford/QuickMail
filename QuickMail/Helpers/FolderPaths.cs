using System;
using System.Collections.Generic;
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
            return folder.IsAppNamedInbox || string.IsNullOrWhiteSpace(folder.FullName) ? folder.ShownName : FriendlyInbox(folder.FullName);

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
        // The stored name is English; the Inbox QuickMail names is worded in the UI language.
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
    /// <paramref name="storedName"/> as shown: the Inbox's name in the UI language when it is the
    /// Inbox QuickMail names, else the stored name as it is. For names kept with saved views, the
    /// startup folder and messages, which stay English.
    /// </summary>
    public static string Shown(string? fullName, string storedName) =>
        IsAppNamedInbox(fullName, storedName) ? Resources.Strings.Folder_InboxName : storedName;

    // The Inbox in the UI language ("Postvak IN/Receipts" in Dutch). Display only: the path itself,
    // which rules, views and the cache keep, stays INBOX.
    private static string FriendlyInbox(string path)
    {
        if (path.Equals("INBOX", StringComparison.Ordinal)) return Resources.Strings.Folder_InboxName;
        if (path.Length > 6 && path.StartsWith("INBOX", StringComparison.Ordinal) && !char.IsLetterOrDigit(path[5]))
            return Resources.Strings.Folder_InboxName + path[5..];
        return path;
    }
}

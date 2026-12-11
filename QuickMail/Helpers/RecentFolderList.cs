using System;
using System.Collections.Generic;
using QuickMail.Models;

namespace QuickMail.Helpers;

/// <summary>
/// Keeps one account's list of recently used destination folders: newest first, each folder once,
/// at most <see cref="ConfigModel.RecentFolderLimit"/>.
/// </summary>
public static class RecentFolderList
{
    /// <summary>Puts <paramref name="fullName"/> at the front of <paramref name="list"/>, used at <paramref name="usedUtc"/>.</summary>
    public static void Record(List<RecentFolderUse> list, string fullName, DateTime usedUtc)
    {
        list.RemoveAll(r => string.Equals(r.FullName, fullName, StringComparison.Ordinal));
        list.Insert(0, new RecentFolderUse(fullName, usedUtc));
        if (list.Count > ConfigModel.RecentFolderLimit)
            list.RemoveRange(ConfigModel.RecentFolderLimit, list.Count - ConfigModel.RecentFolderLimit);
    }

    /// <summary>
    /// The time to record a new use at: <paramref name="nowUtc"/>, or just after the newest use any
    /// account has recorded if that is not earlier. The submenus merge every account's list by time,
    /// so two uses must never tie (two quick moves, or the clock set back) or the order between them
    /// would be left to chance.
    /// </summary>
    /// <summary>
    /// True when <paramref name="fullName"/> on <paramref name="accountId"/> is already the newest use
    /// any account has recorded, so recording it again would change no menu.
    /// </summary>
    public static bool IsNewest(ConfigModel config, Guid accountId, string fullName)
    {
        if (!config.Accounts.TryGetValue(accountId, out var own) || own.RecentFolders.Count == 0) return false;
        var top = own.RecentFolders[0];
        if (!string.Equals(top.FullName, fullName, StringComparison.Ordinal)) return false;
        foreach (var ovr in config.Accounts.Values)
            foreach (var recent in ovr.RecentFolders)
                if (recent.UsedUtc > top.UsedUtc) return false;
        return true;
    }

    /// <summary>
    /// Removes every entry after the first for the same folder, keeping the first (the newest). A
    /// rename can map two entries onto one name: a folder deleted after use, and another later renamed
    /// to its old name.
    /// </summary>
    public static bool RemoveDuplicates(List<RecentFolderUse> list)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return list.RemoveAll(r => !seen.Add(r.FullName)) > 0;
    }

    public static DateTime NextUse(ConfigModel config, DateTime nowUtc)
    {
        var newest = DateTime.MinValue;
        foreach (var ovr in config.Accounts.Values)
            foreach (var recent in ovr.RecentFolders)
                if (recent.UsedUtc > newest) newest = recent.UsedUtc;
        return nowUtc > newest ? nowUtc : newest.AddTicks(1);
    }
}

/// <summary>
/// A recent folder offered on the Move to Folder or Copy to Folder submenu. <see cref="Label"/> always
/// names the account as well as the folder ("Inbox in Work"), so two accounts' Inboxes, or any two
/// folders with the same name, can be told apart.
/// </summary>
public sealed record RecentFolderChoice(MailFolderModel Folder, string Label)
{
    public override string ToString() => Label;
}

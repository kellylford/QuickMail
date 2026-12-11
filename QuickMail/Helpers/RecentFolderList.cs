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

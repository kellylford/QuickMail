using System;
using System.Collections.Generic;
using System.Linq;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;

namespace QuickMail.ViewModels;

// Recent folders on the Move to Folder and Copy to Folder submenus. Every successful move or copy
// puts its destination at the front of that account's list (RememberMessageDestination); the
// submenus offer the newest few that the messages at hand can actually be filed into.
public partial class MainViewModel
{
    /// <summary>
    /// The recent folders to offer for filing <paramref name="messages"/>, newest first, at most
    /// <see cref="ConfigModel.RecentFolderCount"/>. Empty when that setting is 0 or there is nothing to
    /// file. Offers exactly the accounts the folder picker does (the messages' own, and any account
    /// that can take messages from another), only folders that still exist, and never the folder the
    /// messages are all already in.
    /// </summary>
    public IReadOnlyList<RecentFolderChoice> RecentDestinationsFor(IReadOnlyList<MailMessageSummary> messages)
    {
        if (messages.Count == 0) return [];
        var cfg = _configService.Load();
        if (cfg.RecentFolderCount <= 0) return [];

        var sourceIds = messages.Select(m => m.AccountId).ToHashSet();
        var found = new List<(RecentFolderChoice Choice, DateTime UsedUtc)>();
        foreach (var (accountId, ovr) in cfg.Accounts)
        {
            if (ovr.RecentFolders.Count == 0) continue;
            if (!sourceIds.Contains(accountId) && !CanTakeMessagesFromOtherAccounts(accountId)) continue;
            // An account since removed, or not yet listed, has nothing to offer.
            var account = Accounts.FirstOrDefault(a => a.Id == accountId);
            if (account == null || !_cachedFolders.TryGetValue(accountId, out var folders)) continue;

            foreach (var recent in ovr.RecentFolders)
            {
                // Resolved against the folders that exist now: one deleted since is simply not offered.
                var folder = folders.FirstOrDefault(f =>
                    !f.IsHeader && string.Equals(f.FullName, recent.FullName, StringComparison.Ordinal));
                if (folder == null || IsVirtualFolder(folder) || AlreadyIn(messages, folder)) continue;

                var label = StringsHelper.Format(Strings.MainVmParts_RecentFolderInAccount, FolderPaths.Describe(folder.FullName, folders, folder.DisplayName), account.AccountLabel);
                found.Add((new RecentFolderChoice(folder, label), recent.UsedUtc));
            }
        }

        return found
            .OrderByDescending(f => f.UsedUtc)
            .Take(cfg.RecentFolderCount)
            .Select(f => f.Choice)
            .ToList();
    }
}

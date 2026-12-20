using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using QuickMail.Models;
using QuickMail.Resources;

namespace QuickMail.Services;

/// <summary>
/// Folder rename (#1083): checking a proposed name, and carrying every stored folder reference across
/// a rename that has happened. Pure — the caller loads the models, calls this, and saves what the
/// report says changed — so the whole rewrite is testable without a server, a window or a disk.
///
/// <para>On IMAP a folder's full name is its path, so a rename moves the folder and every folder
/// inside it to new names, and every setting that names one of them has to follow or it silently
/// points at nothing: rules, saved views, the startup folder, the remembered move and copy
/// destinations, hidden folders, favorites and the chosen Archive folder. Microsoft 365 and POP3 name
/// folders by id, which a rename keeps; there only the stored display names of the renamed folder
/// change.</para>
/// </summary>
public static class FolderRenameReferences
{
    /// <summary>The longest name accepted, the same limit the name boxes have.</summary>
    public const int MaxNameLength = 255;

    public sealed class Report
    {
        /// <summary>Rules whose move-to or copy-to folder was rewritten.</summary>
        public List<string> UpdatedRules { get; } = [];
        /// <summary>Saved views a folder reference was rewritten in.</summary>
        public List<string> UpdatedViews { get; } = [];
        /// <summary>The startup folder named the folder or one inside it, and now has its new name.</summary>
        public bool StartupFolderUpdated { get; set; }

        /// <summary>Something in config.ini changed: the startup folder, its label, or a remembered destination.</summary>
        public bool ConfigChanged { get; set; }
        /// <summary>Something in views.json changed, a display name included.</summary>
        public bool ViewsChanged { get; set; }
        /// <summary>Something on the account changed: hidden folders, favorites or the Archive folder.</summary>
        public bool AccountChanged { get; set; }

        /// <summary>
        /// What else the rename changed, as one short sentence, or empty when nothing needed changing.
        /// Only references that would otherwise have broken are counted: a display name that follows
        /// along is not news.
        /// </summary>
        public string Summary()
        {
            var parts = new List<string>();
            if (UpdatedRules.Count > 0)
                parts.Add(StringsHelper.Count(UpdatedRules.Count, Strings.FolderRename_Rules_One, Strings.FolderRename_Rules_Other));
            if (UpdatedViews.Count > 0)
                parts.Add(StringsHelper.Count(UpdatedViews.Count, Strings.FolderRename_SavedViews_One, Strings.FolderRename_SavedViews_Other));
            if (StartupFolderUpdated) parts.Add(Strings.FolderRename_StartupFolder);
            if (parts.Count == 0) return string.Empty;
            var sentence = StringsHelper.Format(Strings.FolderRename_Updated, JoinWithAnd(parts));
            // The list starts the sentence ("the startup folder updated." in English), so its first letter
            // is made a capital in the UI language's own way.
            return char.ToUpper(sentence[0], CultureInfo.CurrentUICulture) + sentence[1..];
        }
    }

    /// <summary>"a", "a and b", "a, b and c", in the UI language.</summary>
    internal static string JoinWithAnd(IReadOnlyList<string> parts) => parts.Count switch
    {
        0 => string.Empty,
        1 => parts[0],
        _ => StringsHelper.Format(Strings.FolderRename_ListAnd,
                 string.Join(Strings.FolderRename_ListSeparator, parts.Take(parts.Count - 1)), parts[^1]),
    };

    /// <summary>
    /// Rewrites every reference to the renamed folder, and to the folders inside it, in place.
    /// <paramref name="rules"/> may be null when rules.json could not be read; the rest are still
    /// rewritten and the caller says the rules could not be. Only this account's references are
    /// touched: another account's "Projects" is another folder.
    /// </summary>
    public static Report Apply(
        FolderRename rename,
        List<MailRule>? rules,
        List<SavedView> views,
        ConfigModel config,
        AccountModel? account)
    {
        var report = new Report();

        // Rules: the folder they move to and the folder they copy to. Rewritten whether or not the
        // action is switched on, so turning it back on later still finds the folder.
        foreach (var rule in rules?.Where(r => r.AccountId == rename.AccountId) ?? [])
        {
            var changed = false;
            if (rename.Map(rule.TargetFolder) is { } target)     { rule.TargetFolder = target;     changed = true; }
            if (rename.Map(rule.CopyTargetFolder) is { } copyTo) { rule.CopyTargetFolder = copyTo; changed = true; }
            if (changed) report.UpdatedRules.Add(rule.Name);
        }

        // Saved views (real-folder ones; a virtual-folder view names no folder of any account).
        foreach (var view in views.Where(v => string.IsNullOrEmpty(v.VirtualFolderKey)))
        {
            var renamedHere = false;
            foreach (var vf in view.Folders.Where(f => f.AccountId == rename.AccountId))
            {
                var isTheFolder = rename.IsTheFolder(vf.FolderFullName);
                if (rename.Map(vf.FolderFullName) is { } mapped)
                {
                    vf.FolderFullName = mapped;
                    renamedHere = true;
                }
                if (isTheFolder && !string.Equals(vf.FolderDisplayName, rename.NewDisplayName, StringComparison.Ordinal))
                {
                    vf.FolderDisplayName = rename.NewDisplayName;
                    report.ViewsChanged = true;
                }
            }
            if (renamedHere)
            {
                report.UpdatedViews.Add(view.Name);
                report.ViewsChanged = true;
            }
        }

        // The startup folder, when it is a real folder on this account.
        if (Guid.TryParse(config.StartupFolderAccount, out var startupAccount) &&
            startupAccount == rename.AccountId && !string.IsNullOrEmpty(config.StartupFolder))
        {
            var isTheFolder = rename.IsTheFolder(config.StartupFolder);
            if (rename.Map(config.StartupFolder) is { } mapped)
            {
                config.StartupFolder = mapped;
                report.StartupFolderUpdated = true;
                report.ConfigChanged = true;
            }
            if (isTheFolder && !string.Equals(config.StartupFolderLabel, rename.NewDisplayName, StringComparison.Ordinal))
            {
                config.StartupFolderLabel = rename.NewDisplayName;
                report.ConfigChanged = true;
            }
        }

        // Where this account's messages were last moved and copied to (#515).
        if (config.Accounts.TryGetValue(rename.AccountId, out var overrides))
        {
            if (rename.Map(overrides.LastMoveFolder) is { } move) { overrides.LastMoveFolder = move; report.ConfigChanged = true; }
            if (rename.Map(overrides.LastCopyFolder) is { } copy) { overrides.LastCopyFolder = copy; report.ConfigChanged = true; }
            // And the recent folders the Move and Copy submenus offer, which keep their place in the list.
            for (int i = 0; i < overrides.RecentFolders.Count; i++)
                if (rename.Map(overrides.RecentFolders[i].FullName) is { } recent)
                {
                    overrides.RecentFolders[i] = overrides.RecentFolders[i] with { FullName = recent };
                    report.ConfigChanged = true;
                }
            if (QuickMail.Helpers.RecentFolderList.RemoveDuplicates(overrides.RecentFolders))
                report.ConfigChanged = true;
        }

        if (account is not null && account.Id == rename.AccountId)
        {
            // Hidden folders (#963): a hidden folder stays hidden under its new name.
            for (int i = 0; i < account.HiddenFolders.Count; i++)
                if (rename.Map(account.HiddenFolders[i]) is { } hidden)
                {
                    account.HiddenFolders[i] = hidden;
                    report.AccountChanged = true;
                }

            // Favorites (#1056), each keeping when it was added and its place.
            foreach (var favorite in account.FavoriteFolders)
                if (rename.Map(favorite.FullName) is { } favored)
                {
                    favorite.FullName = favored;
                    report.AccountChanged = true;
                }

            // The folder chosen with Set as Archive Folder (#318).
            if (rename.Map(account.ArchiveFolderFullName) is { } archive)
            {
                account.ArchiveFolderFullName = archive;
                report.AccountChanged = true;
            }
        }

        return report;
    }

    // ── Checking a proposed name ─────────────────────────────────────────────

    /// <summary>
    /// The IMAP hierarchy separator for <paramref name="folder"/>'s account: the one the server
    /// reported (<see cref="MailFolderModel.HierarchySeparator"/>) when there is one. Otherwise a folder
    /// inside another says it in its own path — the character just before its name — and for a
    /// top-level folder the account's other folders are read the way the folder tree reads them.
    /// </summary>
    public static char ImapSeparator(MailFolderModel folder, IReadOnlyList<MailFolderModel> accountFolders)
    {
        // The server's own answer, recorded when the folders were listed. Guessing is only for a list
        // read back from the cache, which does not keep it: guessed from names, a top-level
        // "Projects.old" on a '/' server would read as a folder inside "Projects".
        if (folder.HierarchySeparator is { } own && own != '\0') return own;
        if (accountFolders.Select(f => f.HierarchySeparator).FirstOrDefault(s => s is { } c && c != '\0') is { } listed)
            return listed;

        var full = folder.FullName;
        var leaf = folder.DisplayName;
        if (leaf.Length > 0 && full.Length > leaf.Length + 1 && full.EndsWith(leaf, StringComparison.Ordinal))
            return full[full.Length - leaf.Length - 1];
        return FolderTreeBuilder.DetectSeparator(accountFolders);
    }

    /// <summary>
    /// Checks <paramref name="proposed"/> as a new name for <paramref name="folder"/>, and returns the
    /// name to use (trimmed) or the reason it cannot be. Each reason is a sentence the user can act
    /// on. The server has the last word; these catch what can be known without asking it, so a
    /// refusal arrives before anything changes rather than as a server error.
    /// </summary>
    public static (string? Name, string? Error) ValidateName(
        MailFolderModel folder, string? proposed, IReadOnlyList<MailFolderModel> accountFolders, BackendKind backend)
    {
        var name = (proposed ?? string.Empty).Trim();
        if (name.Length == 0)
            return (null, Strings.FolderRename_TypeAName);
        if (string.Equals(name, folder.DisplayName, StringComparison.Ordinal))
            return (null, StringsHelper.Format(Strings.FolderRename_AlreadyHasName, folder.DisplayName));
        if (name.Length > MaxNameLength)
            return (null, StringsHelper.Count(MaxNameLength, Strings.FolderRename_TooLong_One, Strings.FolderRename_TooLong_Other));
        if (name.Any(char.IsControl))
            return (null, Strings.FolderRename_ControlCharacters);

        char? separator = backend == BackendKind.ImapSmtp ? ImapSeparator(folder, accountFolders) : null;
        var forbidden = backend switch
        {
            // The separator would make the name a path. '*' and '%' are IMAP's LIST wildcards, which
            // many servers refuse in a name and the rest list unpredictably.
            BackendKind.ImapSmtp => new[] { separator!.Value, '*', '%' },
            // POP3's local folders refuse a slash themselves (Pop3MailService.ValidateName).
            BackendKind.Pop3Smtp => new[] { '/' },
            _ => [],
        };
        foreach (var c in forbidden)
            if (name.Contains(c))
                return (null, StringsHelper.Format(Strings.FolderRename_CannotContain, c));

        if (SiblingNames(folder, accountFolders, separator).Any(s => string.Equals(s, name, StringComparison.OrdinalIgnoreCase))
            && !string.Equals(name, folder.DisplayName, StringComparison.OrdinalIgnoreCase))
            return (null, StringsHelper.Format(Strings.FolderRename_AlreadyExists, name));

        return (name, null);
    }

    /// <summary>
    /// The names already taken beside <paramref name="folder"/>. Compared without regard to case by
    /// the caller: Exchange and Gmail refuse a second folder that differs only in case, POP3's local
    /// folders do too, and a server that would allow it still leaves two folders a listener cannot
    /// tell apart.
    /// </summary>
    private static IEnumerable<string> SiblingNames(
        MailFolderModel folder, IReadOnlyList<MailFolderModel> accountFolders, char? separator)
    {
        var others = accountFolders.Where(f => !f.IsHeader && !ReferenceEquals(f, folder) &&
                                               !string.Equals(f.FullName, folder.FullName, StringComparison.Ordinal));

        if (separator is not { } sep)
        {
            // Microsoft 365 and POP3 nest by parent id; a top-level POP3 folder has none.
            return others.Where(f => string.Equals(f.ParentId, folder.ParentId, StringComparison.Ordinal))
                         .Select(f => f.DisplayName);
        }

        // IMAP: a sibling shares the path up to the last separator. Its name is read from the path,
        // which is the server's: Inbox's display name is "Inbox", its path "INBOX". A path segment
        // that is not itself a folder ("Lists" in "Lists/Work") takes the name as well.
        var parent = ParentPath(folder.FullName, sep);
        var names = new List<string>();
        foreach (var f in others)
        {
            if (string.Equals(ParentPath(f.FullName, sep), parent, StringComparison.Ordinal))
                names.Add(f.FullName[parent.Length..]);
            if (f.FullName.Length > parent.Length && f.FullName.StartsWith(parent, StringComparison.Ordinal))
            {
                var rest = f.FullName[parent.Length..];
                var cut = rest.IndexOf(sep);
                if (cut > 0) names.Add(rest[..cut]);
            }
        }
        return names;
    }

    /// <summary>The path up to and including the last separator; empty for a top-level folder.</summary>
    private static string ParentPath(string fullName, char separator)
    {
        var cut = fullName.LastIndexOf(separator);
        return cut < 0 ? string.Empty : fullName[..(cut + 1)];
    }
}

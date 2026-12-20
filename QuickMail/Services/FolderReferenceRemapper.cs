using System;
using System.Collections.Generic;
using System.Linq;
using QuickMail.Models;
using QuickMail.Resources;

namespace QuickMail.Services;

/// <summary>
/// #529 step 4 (§5.2): after an account is converted from IMAP to Graph, its settings that name a folder
/// by IMAP path — move-to-folder rules, real-folder saved views, and the startup folder — no longer
/// resolve, because Graph folders are keyed by opaque id, not path. This rewrites those references to the
/// matching Graph folder, or invalidates them safely (never silently pointing at a folder that no longer
/// exists).
///
/// Matching (spec §9.3, no guessing): an exact display-name match on the full reference first, then a leaf
/// name match only when it is unique; if two Graph folders share the name, the reference is left unmatched
/// rather than retargeted to a guess. Pure — the caller loads the models, calls this, and persists them.
/// </summary>
public static class FolderReferenceRemapper
{
    public sealed class Report
    {
        /// <summary>Rules whose move-to or copy-to folder was rewritten to the matching Graph folder.</summary>
        public List<string> RemappedRules { get; } = [];
        /// <summary>Rules disabled because a folder they move or copy to could not be matched.</summary>
        public List<string> DisabledRules { get; } = [];
        /// <summary>Saved views a real-folder entry was remapped or dropped from.</summary>
        public List<string> AffectedViews { get; } = [];
        /// <summary>True when the startup folder was remapped or fell back to All Mail.</summary>
        public bool StartupFolderChanged { get; set; }
        /// <summary>True when the account's hidden-folder list was rewritten or pruned (#963). Not part of
        /// <see cref="AnythingChanged"/>: the list is on the account, which the caller saves separately.</summary>
        public bool HiddenFoldersChanged { get; set; }
        /// <summary>True when the account's favorite folders were rewritten or pruned (#1056). Like
        /// <see cref="HiddenFoldersChanged"/>, left out of <see cref="AnythingChanged"/> and the summary.</summary>
        public bool FavoriteFoldersChanged { get; set; }

        public bool AnythingChanged =>
            RemappedRules.Count > 0 || DisabledRules.Count > 0 || AffectedViews.Count > 0 || StartupFolderChanged;

        /// <summary>
        /// What changed, in English for quickmail.log, which is read with bug reports whatever the UI
        /// language: counts, the startup folder, and the names of rules turned off. Empty when nothing changed.
        /// </summary>
        public string LogText()
        {
            if (!AnythingChanged) return string.Empty;
            var text = $"rules remapped: {RemappedRules.Count}, views updated: {AffectedViews.Count}, startup folder changed: {(StartupFolderChanged ? "yes" : "no")}";
            return DisabledRules.Count > 0 ? text + $", rules turned off: {string.Join(", ", DisabledRules)}" : text;
        }

        /// <summary>A one-line human/screen-reader summary, or empty when nothing changed. The
        /// disabled-rules part is actionable — it names the rules the user must reset a folder on.</summary>
        public string Summary()
        {
            if (!AnythingChanged) return string.Empty;
            var parts = new List<string>();
            if (RemappedRules.Count > 0)
                parts.Add(StringsHelper.Count(RemappedRules.Count, Strings.FolderRemap_RulesUpdated_One, Strings.FolderRemap_RulesUpdated_Other));
            if (AffectedViews.Count > 0)
                parts.Add(StringsHelper.Count(AffectedViews.Count, Strings.FolderRemap_ViewsUpdated_One, Strings.FolderRemap_ViewsUpdated_Other));
            if (StartupFolderChanged) parts.Add(Strings.FolderRemap_StartupFolderUpdated);
            var s = string.Join(Strings.FolderRemap_Separator, parts);
            if (DisabledRules.Count > 0)
            {
                var turnedOff = StringsHelper.Count(DisabledRules.Count, Strings.FolderRemap_TurnedOff_One, Strings.FolderRemap_TurnedOff_Other,
                                                    string.Join(Strings.FolderRemap_Separator, DisabledRules));
                s = s.Length > 0 ? StringsHelper.Format(Strings.FolderRemap_TwoSentences, s, turnedOff) : turnedOff;
            }
            return s;
        }
    }

    /// <summary>
    /// Rewrites this account's folder references against the account's freshly-synced Graph folders,
    /// mutating <paramref name="allRules"/>, <paramref name="allViews"/>, and <paramref name="config"/> in
    /// place. Returns what changed. Virtual-folder views (an account-agnostic key) are untouched.
    /// </summary>
    public static Report Remap(
        Guid accountId,
        IReadOnlyList<MailFolderModel> graphFolders,
        List<MailRule> allRules,
        List<SavedView> allViews,
        ConfigModel config,
        List<string>? hiddenFolders = null,
        List<FavoriteFolder>? favoriteFolders = null)
    {
        var report = new Report();

        string? Match(string? reference)
        {
            if (string.IsNullOrWhiteSpace(reference)) return null;
            // Already a Graph folder id — an idempotent re-run (e.g. a crash between saving the rewrite and
            // clearing the marker re-runs this). Keep it as-is rather than failing to match an opaque id
            // (which would wrongly disable an already-remapped rule).
            if (graphFolders.Any(f => string.Equals(f.FullName, reference, StringComparison.Ordinal)))
                return reference;
            // Exact match on the whole reference (top-level folders whose path is just their name).
            var exact = graphFolders
                .Where(f => string.Equals(f.DisplayName, reference, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (exact.Count == 1) return exact[0].FullName;
            // Otherwise the leaf (last path segment), only if it resolves to exactly one folder. '/' is
            // the only delimiter handled, which is enough: the sole reference that reaches here came
            // from a Microsoft IMAP account, and Exchange/Outlook IMAP delimits with '/'. A '.'-delimited
            // hierarchy would fall through to unmatched — safe (the rule is disabled and named, not
            // silently retargeted), just not remapped.
            var slash = reference.LastIndexOf('/');
            var leaf = slash >= 0 ? reference[(slash + 1)..] : reference;
            var byLeaf = graphFolders
                .Where(f => string.Equals(f.DisplayName, leaf, StringComparison.OrdinalIgnoreCase))
                .ToList();
            return byLeaf.Count == 1 ? byLeaf[0].FullName : null;
        }

        // Rules for this account that name a folder: the one they move to, the one they copy to, or both (#682).
        foreach (var rule in allRules.Where(r => r.AccountId == accountId))
        {
            var unmatched = false;
            var rewritten = false;

            string? Remapped(string? reference)
            {
                var match = Match(reference);
                if (match == null) { unmatched = true; return reference; }
                // Already equal to the match is an idempotent re-run, not a rewrite — do not report one.
                if (!string.Equals(reference, match, StringComparison.Ordinal)) rewritten = true;
                return match;
            }

            if (rule.Does(RuleAction.MoveToFolder) && !string.IsNullOrEmpty(rule.TargetFolder))
                rule.TargetFolder = Remapped(rule.TargetFolder);
            if (rule.Does(RuleAction.CopyToFolder) && !string.IsNullOrEmpty(rule.CopyTargetFolder))
                rule.CopyTargetFolder = Remapped(rule.CopyTargetFolder);

            if (unmatched)
            {
                // A rule whose move folder matched but whose copy folder didn't keeps the rewrite and is still turned
                // off, and is reported only as disabled: that is the part the user has to act on.
                rule.IsEnabled = false;   // disabled, not deleted — the user can set a folder to re-enable
                report.DisabledRules.Add(rule.Name);
            }
            else if (rewritten)
            {
                report.RemappedRules.Add(rule.Name);
            }
        }

        // Real-folder saved views (skip virtual-folder views — their key is account-agnostic).
        foreach (var view in allViews.Where(v => string.IsNullOrEmpty(v.VirtualFolderKey)))
        {
            var drop = new List<ViewFolder>();
            var touched = false;
            foreach (var vf in view.Folders.Where(f => f.AccountId == accountId))
            {
                var match = Match(vf.FolderFullName);
                if (match == null) { drop.Add(vf); continue; }
                // Compare before assigning: on an idempotent re-run every reference matches the value
                // it already holds, and reporting that as "updated" makes AnythingChanged permanently
                // true — an unnecessary re-save of all three files and a spoken summary of no change.
                if (string.Equals(vf.FolderFullName, match, StringComparison.Ordinal)) continue;
                vf.FolderFullName = match;
                touched = true;
            }
            foreach (var vf in drop) view.Folders.Remove(vf);
            if (touched || drop.Count > 0) report.AffectedViews.Add(view.Name);
        }

        // Startup folder, when it names a real folder on this account.
        if (Guid.TryParse(config.StartupFolderAccount, out var sfa) && sfa == accountId
            && !string.IsNullOrEmpty(config.StartupFolder))
        {
            var match = Match(config.StartupFolder);
            if (match == null)
            {
                // Fall back to the "sync wide" / All Mail default rather than pointing at nothing.
                config.StartupFolder = string.Empty;
                config.StartupFolderAccount = string.Empty;
                config.StartupFolderLabel = string.Empty;
                report.StartupFolderChanged = true;
            }
            // Already equal to the match is an idempotent re-run, not a change: reporting one there
            // makes AnythingChanged permanently true. Same guard as the saved-view references above.
            else if (!string.Equals(config.StartupFolder, match, StringComparison.Ordinal))
            {
                config.StartupFolder = match;   // StartupFolderLabel stays; it is display text
                report.StartupFolderChanged = true;
            }
        }

        // Hidden folders (#963) live on the account, which the caller saves itself, so this is reported
        // apart from AnythingChanged and left out of the spoken summary: a folder that stays hidden is not
        // news. An entry that cannot be matched is dropped rather than kept — it would hide nothing and
        // only make Show All Hidden Folders report folders that never come back.
        if (hiddenFolders is { Count: > 0 })
        {
            var remapped = new List<string>();
            foreach (var entry in hiddenFolders)
                if (Match(entry) is { } match && !remapped.Contains(match, StringComparer.Ordinal))
                    remapped.Add(match);
            if (!remapped.SequenceEqual(hiddenFolders, StringComparer.Ordinal))
            {
                hiddenFolders.Clear();
                hiddenFolders.AddRange(remapped);
                report.HiddenFoldersChanged = true;
            }
        }

        // Favorite folders (#1056) the same way, each keeping when it was added and its place in
        // Favorites. One that cannot be matched is dropped: it would show nothing.
        if (favoriteFolders is { Count: > 0 })
        {
            var remapped = new List<FavoriteFolder>();
            foreach (var entry in favoriteFolders)
                if (Match(entry.FullName) is { } match &&
                    !remapped.Any(r => string.Equals(r.FullName, match, StringComparison.Ordinal)))
                    remapped.Add(new FavoriteFolder { FullName = match, AddedUtc = entry.AddedUtc, Order = entry.Order });
            if (!remapped.Select(r => r.FullName).SequenceEqual(favoriteFolders.Select(f => f.FullName), StringComparer.Ordinal))
            {
                favoriteFolders.Clear();
                favoriteFolders.AddRange(remapped);
                report.FavoriteFoldersChanged = true;
            }
        }

        return report;
    }
}

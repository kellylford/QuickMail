using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;

namespace QuickMail.Services;

/// <summary>What importing a settings file does to one of its accounts (issue #507, spec R2).</summary>
public enum ImportAccountOutcome
{
    /// <summary>Matches an account here, which keeps its id and sign-in and takes the file's settings.</summary>
    Matched,
    /// <summary>New here: added with its own id.</summary>
    Added,
    /// <summary>Not here, and the file does not carry accounts, so it cannot be added.</summary>
    NotInFile,
    /// <summary>Left out: an ambiguous match, or a shared mailbox whose account is missing.</summary>
    Skipped,
}

/// <summary>One account in an import preview. <see cref="ToString"/> is the list item's spoken name.</summary>
public sealed class ImportAccountRow
{
    public required SettingsBundleAccount Source { get; init; }
    public required ImportAccountOutcome Outcome { get; init; }
    public Guid? LocalId { get; init; }
    public string Reason { get; init; } = string.Empty;

    public string Label => string.IsNullOrWhiteSpace(Source.DisplayName) ? Source.Username : Source.DisplayName;

    /// <summary>The list item's accessible name, set on the item container (CLAUDE.md).</summary>
    public string AccessibleName => ToString();

    public override string ToString() => Outcome switch
    {
        ImportAccountOutcome.Matched   => StringsHelper.Format(Strings.ImportSettingsVm_RowMatched, Label),
        ImportAccountOutcome.Added     => Reason.Length > 0
                                              ? StringsHelper.Format(Strings.ImportSettingsVm_RowAddedBecause, Label, Reason)
                                              : StringsHelper.Format(Strings.ImportSettingsVm_RowAdded, Label),
        ImportAccountOutcome.NotInFile => StringsHelper.Format(Strings.ImportSettingsVm_RowNotInFile, Label),
        _                              => StringsHelper.Format(Strings.ImportSettingsVm_RowSkipped, Label, Reason),
    };
}

/// <summary>What an import will do, worked out without writing anything. Shown as the preview.</summary>
public sealed class SettingsImportPlan
{
    public required SettingsBundleManifest Manifest { get; init; }
    public required IReadOnlyList<ImportAccountRow> Accounts { get; init; }

    /// <summary>Source account id to the id it has on this computer, for every account that will be here.</summary>
    public required IReadOnlyDictionary<Guid, Guid> IdMap { get; init; }

    /// <summary>One line per category the file carries, e.g. "Rules, saved views, flags and watched conversations: 4 rules, 3 saved views".</summary>
    public required IReadOnlyList<string> CategoryLines { get; init; }

    /// <summary>
    /// The line for each category, said as done ("in place of the 3 here", not "replacing"), for the
    /// report. Worded from the same counts as <see cref="CategoryLines"/>, never by editing its text,
    /// which a translation would break.
    /// </summary>
    public IReadOnlyDictionary<SettingsCategory, string> DoneLines { get; init; } = new Dictionary<SettingsCategory, string>();

    public string Summary
    {
        get
        {
            var from = string.IsNullOrWhiteSpace(Manifest.DeviceName) ? Strings.ImportSettingsVm_AnotherComputer : Manifest.DeviceName;
            // Whole sentences, joined with a space as English joins sentences.
            var sentences = new List<string>
            {
                Manifest.ExportedUtc == default
                    ? StringsHelper.Format(Strings.ImportSettingsVm_SettingsFrom, from)
                    : StringsHelper.Format(Strings.ImportSettingsVm_SettingsFromSaved, from, RegionalDates.LongDate(Manifest.ExportedUtc.ToLocalTime())),
            };
            if (Manifest.Categories.Contains(SettingsCategory.Accounts))
            {
                var added = Accounts.Count(a => a.Outcome == ImportAccountOutcome.Added);
                var matched = Accounts.Count(a => a.Outcome == ImportAccountOutcome.Matched);
                sentences.Add(StringsHelper.Format(Strings.ImportSettingsVm_AccountsWillChange, AccountCount(added), AccountCount(matched)));
            }
            sentences.Add(Strings.ImportSettingsVm_ImportingReplaces);
            return string.Join(" ", sentences);
        }
    }

    /// <summary>"1 account", "3 accounts": a count with its noun, to sit inside a sentence.</summary>
    internal static string AccountCount(int n) =>
        StringsHelper.Count(n, Strings.ImportSettingsVm_Accounts_One, Strings.ImportSettingsVm_Accounts_Other);
}

/// <summary>How an import went, written by the restart that applied it and read by the Settings Imported window.</summary>
public sealed class SettingsImportResult
{
    public bool Succeeded { get; set; }
    public string DeviceName { get; set; } = string.Empty;
    public string BackupFolder { get; set; } = string.Empty;
    public List<string> Lines { get; set; } = [];

    /// <summary>Accounts new to this computer: these have no saved password or sign-in here yet.</summary>
    public List<Guid> AccountsNeedingSignIn { get; set; } = [];

    /// <summary>Replaces the usual first line, for a result that is only the Local Calendar's, recorded at a later start.</summary>
    public string Heading { get; set; } = string.Empty;

    /// <summary>The window title: what happened, so it is right before the report is read.</summary>
    public string Title => !Succeeded ? Strings.SettingsImportedVm_TitleNotImported
        : Heading.Length > 0 ? Strings.SettingsImportedVm_TitleCalendarImported
        : Strings.SettingsImportedVm_TitleImported;

    public string Report =>
        string.Join(Environment.NewLine, Lines.Prepend(
            Heading.Length > 0 ? Heading
            : Succeeded ? StringsHelper.Format(Strings.SettingsImportedVm_ImportedFrom,
                string.IsNullOrWhiteSpace(DeviceName) ? Strings.ImportSettingsVm_AnotherComputer : DeviceName)
            : Strings.SettingsImportedVm_NotImported));
}

/// <summary>An import that failed part-way; the profile has been put back from <see cref="BackupFolder"/>.</summary>
public sealed class SettingsImportFailedException(string backupFolder, IReadOnlyList<string> notRestored, Exception inner)
    : Exception(Describe(backupFolder, notRestored, inner), inner)
{
    public string BackupFolder { get; } = backupFolder;

    /// <summary>Files the restore could not put back; empty when everything was restored.</summary>
    public IReadOnlyList<string> NotRestored { get; } = notRestored;

    private static string Describe(string backupFolder, IReadOnlyList<string> notRestored, Exception inner) =>
        notRestored.Count == 0
            ? StringsHelper.Format(Strings.SettingsImportedVm_FailedRestored, backupFolder, inner.Message)
            : StringsHelper.Format(Strings.SettingsImportedVm_FailedNotRestored, string.Join(", ", notRestored), backupFolder, inner.Message);
}

/// <summary>
/// Applies a settings file to a profile directory (issue #507, spec Revision 2). Runs at startup,
/// before any service has loaded a file (R1); the running app only ever stages a file with
/// <see cref="Stage"/> and restarts. Every write is preceded by a copy of the files it may touch
/// (D6), and a failure part-way restores that copy.
/// </summary>
public static class SettingsImporter
{
    public const string PendingFileName = "pending-import" + SettingsBundle.FileExtension;
    public const string ResultFileName = "import-result.json";
    public const string PendingCalendarFileName = "pending-calendar.ics";

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    // In the rollback copy: the names of the custom sounds that were here before the import.
    private const string SoundsBeforeFileName = "sounds-before.txt";

    /// <summary>The profile files an import can change, which is what the rollback copy holds.</summary>
    internal static readonly string[] ProfileFiles =
        SettingsBundle.CategoryFiles.Values.SelectMany(f => f)
            .Where(f => f is not SettingsBundle.GroupMembersName and not SettingsBundle.CalendarName)
            .Append(ImportFolderHeal.FileName)
            .Append(PendingCalendarFileName)
            .ToArray();

    // ── Planning ─────────────────────────────────────────────────────────────────

    public static SettingsImportPlan Plan(SettingsBundle bundle, string profileDir)
    {
        ValidateEntries(bundle);
        var local = SettingsBundle.ReadList<AccountModel>(Path.Combine(profileDir, "accounts.json"));
        var carriesAccounts = bundle.Has(SettingsCategory.Accounts);
        var incoming = carriesAccounts ? DeserializeList<AccountModel>(bundle.GetText("accounts.json")) : [];
        var incomingIds = incoming.Select(a => a.Id).ToHashSet();

        var rows = new List<ImportAccountRow>();
        var map = new Dictionary<Guid, Guid>();
        var claimed = new HashSet<Guid>();
        var takenIds = local.Select(a => a.Id).ToHashSet();

        // Shared mailboxes last, so their parent's outcome is known when they are reached.
        foreach (var src in bundle.Manifest.Accounts.OrderBy(a => a.IsShared))
        {
            // A shared mailbox reads through its parent: with the parent left out, it cannot work here.
            if (src.IsShared && carriesAccounts
                && incoming.FirstOrDefault(a => a.Id == src.Id)?.ParentAccountId is var parent
                && (parent is null || !map.ContainsKey(parent.Value)))
            {
                rows.Add(new ImportAccountRow { Source = src, Outcome = ImportAccountOutcome.Skipped,
                    Reason = Strings.ImportSettingsVm_ReasonParentNotImported });
                continue;
            }

            var sameId = local.FirstOrDefault(l => l.Id == src.Id && SameIdentity(l, src));
            var candidates = sameId is not null && !claimed.Contains(sameId.Id)
                ? [sameId]
                : local.Where(l => !claimed.Contains(l.Id) && SameIdentity(l, src)).ToList();

            if (candidates.Count == 1)
            {
                claimed.Add(candidates[0].Id);
                map[src.Id] = candidates[0].Id;
                rows.Add(new ImportAccountRow { Source = src, Outcome = ImportAccountOutcome.Matched, LocalId = candidates[0].Id });
                continue;
            }
            if (candidates.Count > 1)
            {
                // Never guess (Principle 3): which one the rules meant is not knowable.
                rows.Add(new ImportAccountRow { Source = src, Outcome = ImportAccountOutcome.Skipped,
                    Reason = Strings.ImportSettingsVm_ReasonAmbiguous });
                continue;
            }
            if (!carriesAccounts || !incomingIds.Contains(src.Id))
            {
                rows.Add(new ImportAccountRow { Source = src, Outcome = ImportAccountOutcome.NotInFile });
                continue;
            }

            // Keep the source id unless something here already has it.
            var id = takenIds.Contains(src.Id) ? Guid.NewGuid() : src.Id;
            takenIds.Add(id);
            map[src.Id] = id;
            // The same address as another kind of account here (one converted to Microsoft 365 on one
            // computer and not the other): added as a separate account, and the preview says so.
            var otherKind = local.Any(l => l.IsShared == src.IsShared
                && string.Equals(l.Username.Trim(), src.Username.Trim(), StringComparison.OrdinalIgnoreCase));
            rows.Add(new ImportAccountRow { Source = src, Outcome = ImportAccountOutcome.Added, LocalId = id,
                Reason = otherKind ? Strings.ImportSettingsVm_ReasonOtherKind : string.Empty });
        }

        var (lines, done) = DescribeCategories(bundle, profileDir);
        return new SettingsImportPlan
        {
            Manifest = bundle.Manifest,
            Accounts = rows,
            IdMap = map,
            CategoryLines = lines,
            DoneLines = done,
        };
    }

    private static bool SameIdentity(AccountModel local, SettingsBundleAccount src) =>
        local.BackendKind == src.BackendKind
        && local.IsShared == src.IsShared
        && string.Equals(local.Username.Trim(), src.Username.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Every JSON file in the bundle must parse, so a damaged file is refused at the preview rather
    /// than found at startup, part-way through, or written out for a service to discard.
    /// </summary>
    private static void ValidateEntries(SettingsBundle bundle)
    {
        foreach (var name in bundle.Entries.Keys)
        {
            if (!name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) continue;
            // As text, which drops a byte-order mark: QuickMail writes hotkeys.json with one.
            try { using var doc = JsonDocument.Parse(bundle.GetText(name) ?? string.Empty); }
            catch (JsonException ex)
            {
                throw new SettingsBundleException(StringsHelper.Format(Strings.ImportSettingsVm_Damaged, name), ex);
            }
        }
    }

    private static (List<string> Lines, Dictionary<SettingsCategory, string> Done) DescribeCategories(SettingsBundle bundle, string profileDir)
    {
        // What each line replaces here, so the preview says what will go as well as what will come.
        int Here(string name) => CountJsonArray(ReadIfExists(Path.Combine(profileDir, name)));
        int LocalContactsHere() => SettingsBundle.ReadList<ContactModel>(Path.Combine(profileDir, "contacts.json")).Count(c => c.IsLocal);
        int ThemesHere() => Directory.Exists(Path.Combine(profileDir, "themes")) ? Directory.GetFiles(Path.Combine(profileDir, "themes"), "*.json").Length : 0;
        int InFile(string name) => CountJsonArray(bundle.GetText(name));
        static string Count(int n, string one, string other) => StringsHelper.Count(n, one, other);

        // One count of one thing, replacing what is here: the preview's wording, or the report's.
        static string ReplacingOne(bool done, string what, int here) =>
            StringsHelper.Format(done ? Strings.ImportSettingsVm_InPlaceOf : Strings.ImportSettingsVm_Replacing, what, here);
        static string ReplacingTwo(bool done, string first, string second, int firstHere, int secondHere) =>
            StringsHelper.Format(done ? Strings.ImportSettingsVm_InPlaceOfTwo : Strings.ImportSettingsVm_ReplacingTwo, first, second, firstHere, secondHere);

        string Detail(SettingsCategory category, bool done) => category switch
        {
            SettingsCategory.Accounts => StringsHelper.Format(Strings.ImportSettingsVm_AccountsDetail,
                SettingsImportPlan.AccountCount(DeserializeList<AccountModel>(bundle.GetText("accounts.json")).Count)),
            SettingsCategory.RulesAndViews => ReplacingTwo(done,
                Count(InFile("rules.json"), Strings.ImportSettingsVm_Rules_One, Strings.ImportSettingsVm_Rules_Other),
                Count(InFile("views.json"), Strings.ImportSettingsVm_SavedViews_One, Strings.ImportSettingsVm_SavedViews_Other),
                Here("rules.json"), Here("views.json")),
            SettingsCategory.AddressBook => StringsHelper.Format(Strings.ImportSettingsVm_AddressBookDetail,
                Count(InFile("contacts.json"), Strings.ImportSettingsVm_Contacts_One, Strings.ImportSettingsVm_Contacts_Other),
                Count(InFile("groups.json"), Strings.ImportSettingsVm_Groups_One, Strings.ImportSettingsVm_Groups_Other),
                LocalContactsHere(), Here("groups.json")),
            SettingsCategory.Templates => ReplacingOne(done,
                Count(InFile("templates.json"), Strings.ImportSettingsVm_Templates_One, Strings.ImportSettingsVm_Templates_Other),
                Here("templates.json")),
            SettingsCategory.Keyboard => ReplacingOne(done,
                Count(InFile("hotkeys.json"), Strings.ImportSettingsVm_Shortcuts_One, Strings.ImportSettingsVm_Shortcuts_Other),
                Here("hotkeys.json")),
            SettingsCategory.Appearance => ReplacingOne(done,
                Count(bundle.ThemeEntries.Count(), Strings.ImportSettingsVm_Themes_One, Strings.ImportSettingsVm_Themes_Other),
                ThemesHere()),
            SettingsCategory.LocalCalendar => StringsHelper.Format(Strings.ImportSettingsVm_CalendarDetail,
                Count(CountEvents(bundle.GetText(SettingsBundle.CalendarName)), Strings.ImportSettingsVm_Appointments_One, Strings.ImportSettingsVm_Appointments_Other)),
            SettingsCategory.Preferences => Strings.ImportSettingsVm_PreferencesDetail,
            _ => Strings.ImportSettingsVm_OtherDetail,
        };

        var lines = new List<string>();
        var doneLines = new Dictionary<SettingsCategory, string>();
        foreach (var category in bundle.Manifest.Categories)
        {
            var name = SettingsCategoryInfo.NameOf(category);
            lines.Add(StringsHelper.Format(Strings.ImportSettingsVm_CategoryLine, name, Detail(category, done: false)));
            doneLines.TryAdd(category, StringsHelper.Format(Strings.ImportSettingsVm_CategoryLine, name, Detail(category, done: true)));
        }
        var sounds = SoundsToAdd(bundle).Count;
        if (sounds > 0)
            lines.Add(StringsHelper.Format(Strings.ImportSettingsVm_CustomSoundsLine, SoundCount(sounds)));
        return (lines, doneLines);
    }

    /// <summary>"1 sound", "3 sounds": a count with its noun, to sit inside a sentence.</summary>
    private static string SoundCount(int n) =>
        StringsHelper.Count(n, Strings.ImportSettingsVm_Sounds_One, Strings.ImportSettingsVm_Sounds_Other);

    private static string? ReadIfExists(string path) => File.Exists(path) ? File.ReadAllText(path) : null;

    private static int CountJsonArray(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return 0;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.GetArrayLength() : 0;
        }
        catch (JsonException) { return 0; }
    }

    private static int CountEvents(string? ics)
    {
        if (string.IsNullOrEmpty(ics)) return 0;
        var count = 0;
        var at = 0;
        while ((at = ics.IndexOf("BEGIN:VEVENT", at, StringComparison.OrdinalIgnoreCase)) >= 0) { count++; at++; }
        return count;
    }

    // ── Staging and the startup apply ────────────────────────────────────────────

    /// <summary>
    /// A new install, for the Import Settings offer in Manage Accounts: no account has ever been
    /// saved in this profile. Not "no config.ini", which the first start writes whether or not the
    /// user does anything, so closing Manage Accounts and coming back later would lose the offer.
    /// Deleting every account later leaves an empty accounts.json, so that is not a new install.
    /// </summary>
    public static bool IsNewInstall(string profileDir) =>
        !File.Exists(Path.Combine(profileDir, "accounts.json"));

    /// <summary>
    /// Copies a checked settings file into the profile, for the next start to apply. The running app
    /// calls this and then restarts; it never writes the profile files itself (R1).
    /// </summary>
    public static void Stage(string bundlePath, string profileDir) => Stage(File.ReadAllBytes(bundlePath), profileDir);

    /// <summary>As <see cref="Stage(string, string)"/>, from the bytes that were checked and previewed.</summary>
    public static void Stage(byte[] bundle, string profileDir) =>
        File.WriteAllBytes(Path.Combine(profileDir, PendingFileName), bundle);

    /// <summary>
    /// At startup, before any service reads a file: applies a staged settings file, if there is one,
    /// and records how it went in <see cref="ResultFileName"/>. The staged file is removed whatever
    /// happens, so a file that cannot be applied is never retried at every launch.
    /// </summary>
    public static SettingsImportResult? ApplyPendingAtStartup(string profileDir, DateTime now)
    {
        var pending = Path.Combine(profileDir, PendingFileName);
        if (!File.Exists(pending)) return null;

        SettingsImportResult result;
        try
        {
            result = Apply(SettingsBundle.Open(pending), profileDir, now);
        }
        catch (SettingsBundleException ex)
        {
            result = Failure(ex.Message);
        }
        catch (SettingsImportFailedException ex)
        {
            LogService.Log("Settings import failed; previous settings restored", ex.InnerException ?? ex);
            result = Failure(ex.Message);
            result.BackupFolder = ex.BackupFolder;
        }
        catch (Exception ex)
        {
            LogService.Log("Settings import failed", ex);
            result = Failure(StringsHelper.Format(Strings.SettingsImportedVm_CouldNotComplete, ex.Message));
        }
        finally
        {
            try { File.Delete(pending); }
            catch (Exception ex) { LogService.Log("Settings import: could not remove the staged file", ex); }
        }

        try { AtomicFile.WriteAllText(Path.Combine(profileDir, ResultFileName), JsonSerializer.Serialize(result, Indented)); }
        catch (Exception ex) { LogService.Log("Settings import: could not record the result", ex); }
        return result;
    }

    private static SettingsImportResult Failure(string message) =>
        new() { Succeeded = false, Lines = [message] };

    /// <summary>Reads and removes the result an earlier start recorded, or null when there is none.</summary>
    public static SettingsImportResult? TakeResult(string profileDir)
    {
        var path = Path.Combine(profileDir, ResultFileName);
        if (!File.Exists(path)) return null;
        try
        {
            return JsonSerializer.Deserialize<SettingsImportResult>(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            LogService.Log("Settings import: the recorded result could not be read", ex);
            return null;
        }
        finally
        {
            try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// Applies a settings file to <paramref name="profileDir"/>. Throws
    /// <see cref="SettingsImportFailedException"/> after restoring the profile when any step fails.
    /// </summary>
    public static SettingsImportResult Apply(SettingsBundle bundle, string profileDir, DateTime now)
    {
        SettingsImportPlan plan;
        try
        {
            plan = Plan(bundle, profileDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            throw new SettingsBundleException(
                StringsHelper.Format(Strings.SettingsImportedVm_CouldNotReadCurrent, ex.Message), ex);
        }
        string backup;
        try
        {
            backup = CreateBackup(profileDir, now);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Nothing has been written yet, so nothing needs restoring: say so plainly.
            throw new SettingsBundleException(
                StringsHelper.Format(Strings.SettingsImportedVm_CouldNotCopyCurrent, ex.Message), ex);
        }
        var backupName = Path.GetFileName(backup);
        try
        {
            var result = ApplyCore(bundle, plan, profileDir);
            result.BackupFolder = backupName;
            result.Lines.Add(StringsHelper.Format(Strings.SettingsImportedVm_BackupIn, backupName));
            return result;
        }
        catch (Exception ex)
        {
            var notRestored = Restore(profileDir, backup);
            throw new SettingsImportFailedException(backupName, notRestored, ex);
        }
    }

    private static SettingsImportResult ApplyCore(SettingsBundle bundle, SettingsImportPlan plan, string profileDir)
    {
        var map = plan.IdMap;
        string Rewrite(string text) => AccountIdRewriter.Rewrite(text, map);
        var result = new SettingsImportResult { Succeeded = true, DeviceName = plan.Manifest.DeviceName };

        // ── Accounts: matched, never deleted ──
        var accountsPath = Path.Combine(profileDir, "accounts.json");
        var accounts = SettingsBundle.ReadList<AccountModel>(accountsPath);
        if (bundle.Has(SettingsCategory.Accounts))
        {
            var incoming = DeserializeList<AccountModel>(Rewrite(bundle.GetText("accounts.json") ?? string.Empty));
            var applied = new List<AccountModel>();
            foreach (var row in plan.Accounts.Where(r => r.Outcome is ImportAccountOutcome.Matched or ImportAccountOutcome.Added))
            {
                var account = incoming.FirstOrDefault(a => a.Id == row.LocalId);
                if (account is null) continue;   // matched by the manifest but not in accounts.json: nothing to update
                var at = accounts.FindIndex(a => a.Id == account.Id);
                if (at >= 0)
                {
                    // A conversion in progress is this computer's state, not a setting.
                    account.GraphConversionPending = accounts[at].GraphConversionPending;
                    // A different way of signing in than the one saved here means the saved one no longer applies.
                    if (!account.IsShared && account.AuthType != accounts[at].AuthType)
                        result.AccountsNeedingSignIn.Add(account.Id);
                    accounts[at] = account;
                }
                else
                {
                    account.GraphConversionPending = false;   // the other computer's conversion, not one here
                    accounts.Add(account);
                    if (!account.IsShared) result.AccountsNeedingSignIn.Add(account.Id);
                }
                applied.Add(account);
            }
            if (applied.Any(a => a.IsDefault))
                foreach (var other in accounts.Where(a => !applied.Contains(a)))
                    other.IsDefault = false;
            WriteJson(accountsPath, accounts);

            var added = plan.Accounts.Count(r => r.Outcome == ImportAccountOutcome.Added);
            var matched = plan.Accounts.Count(r => r.Outcome == ImportAccountOutcome.Matched);
            result.Lines.Add(StringsHelper.Format(Strings.SettingsImportedVm_AccountsLine,
                SettingsImportPlan.AccountCount(added), SettingsImportPlan.AccountCount(matched)));
        }
        foreach (var row in plan.Accounts.Where(r => r.Outcome == ImportAccountOutcome.Skipped))
            result.Lines.Add(StringsHelper.Format(Strings.SettingsImportedVm_AccountNotImported, row.Label, row.Reason));

        var accountIds = accounts.Select(a => a.Id).ToHashSet();
        var carriedIds = plan.IdMap.Values.Where(accountIds.Contains).ToHashSet();

        foreach (var category in plan.Manifest.Categories)
        {
            switch (category)
            {
                case SettingsCategory.RulesAndViews:
                    foreach (var name in SettingsBundle.CategoryFiles[category])
                        ReplaceText(bundle, profileDir, name, Rewrite);
                    DisableOrphanedRules(profileDir, accountIds, result);
                    DropOrphanedViewFolders(profileDir, accountIds, result);
                    result.Lines.Add(Done(plan, category));
                    break;
                case SettingsCategory.Templates:
                case SettingsCategory.Keyboard:
                    foreach (var name in SettingsBundle.CategoryFiles[category])
                        ReplaceText(bundle, profileDir, name, Rewrite);
                    result.Lines.Add(Done(plan, category));
                    break;
                case SettingsCategory.Appearance:
                    ReplaceText(bundle, profileDir, "rowlayout.json", Rewrite);
                    ReplaceThemes(bundle, profileDir);
                    result.Lines.Add(Done(plan, category));
                    break;
                case SettingsCategory.AddressBook:
                    ApplyAddressBook(bundle, profileDir, result);
                    break;
                case SettingsCategory.Preferences:
                    ApplyPreferences(bundle, profileDir, Rewrite, accountIds, carriedIds);
                    ReplaceBytes(bundle, profileDir, "custom.lex");
                    result.Lines.Add(Strings.SettingsImportedVm_PreferencesLine);
                    break;
                case SettingsCategory.LocalCalendar:
                    // mail.db is not open yet; the calendar is applied once it is (ApplyPendingCalendarAsync).
                    var ics = bundle.Get(SettingsBundle.CalendarName);
                    if (ics is not null)
                        File.WriteAllBytes(Path.Combine(profileDir, PendingCalendarFileName), ics);
                    break;
            }
        }

        AddSounds(bundle, profileDir, result);

        // Folder names for the heal that runs when each account's folders first load (spec R5).
        var folders = bundle.GetText(SettingsBundle.FoldersName);
        if (folders is not null)
            ImportFolderHeal.Save(profileDir, Rewrite(folders),
                accounts.Where(a => a.BackendKind == BackendKind.MicrosoftGraph).Select(a => a.Id).ToHashSet());   // only Graph ids differ between computers

        result.Lines.RemoveAll(string.IsNullOrEmpty);
        return result;
    }

    // ── Category appliers ────────────────────────────────────────────────────────

    // The preview line for a category, said as done: "in place of the 3 here", not "replacing".
    private static string Done(SettingsImportPlan plan, SettingsCategory category) =>
        plan.DoneLines.TryGetValue(category, out var line) ? line : string.Empty;

    /// <summary>Makes the profile's file match the bundle's: written when the bundle has it, removed when it does not.</summary>
    private static void ReplaceText(SettingsBundle bundle, string profileDir, string name, Func<string, string> rewrite)
    {
        var path = Path.Combine(profileDir, name);
        var text = bundle.GetText(name);
        if (text is null) { if (File.Exists(path)) File.Delete(path); return; }
        AtomicFile.WriteAllText(path, rewrite(text), new UTF8Encoding(false));
    }

    /// <summary>As <see cref="ReplaceText"/>, byte for byte: custom.lex is UTF-16 with a BOM and must stay so.</summary>
    private static void ReplaceBytes(SettingsBundle bundle, string profileDir, string name)
    {
        var path = Path.Combine(profileDir, name);
        var bytes = bundle.Get(name);
        if (bytes is null) { if (File.Exists(path)) File.Delete(path); return; }
        File.WriteAllBytes(path, bytes);
    }

    private static void ReplaceThemes(SettingsBundle bundle, string profileDir)
    {
        var dir = Path.Combine(profileDir, "themes");
        if (Directory.Exists(dir))
            foreach (var file in Directory.GetFiles(dir, "*.json"))
                File.Delete(file);
        var themes = bundle.ThemeEntries.ToList();
        if (themes.Count == 0) return;
        Directory.CreateDirectory(dir);
        foreach (var (name, bytes) in themes)
            File.WriteAllBytes(Path.Combine(dir, name[SettingsBundle.ThemesPrefix.Length..]), bytes);
    }

    /// <summary>The custom sounds this file would add: only with a category that can name one, whatever else the archive holds.</summary>
    private static List<KeyValuePair<string, byte[]>> SoundsToAdd(SettingsBundle bundle)
    {
        if (!bundle.Manifest.Categories.Any(c => c is SettingsCategory.RulesAndViews or SettingsCategory.Preferences)) return [];
        return bundle.SoundEntries
            .Where(e => e.Value.Length <= SoundCatalog.MaxCustomFileBytes)
            .Take(SoundCatalog.MaxCustomFilesInImport)
            .ToList();
    }

    // Added, never mirrored or overwritten as themes are: a sound can be in use by a category this
    // import isn't replacing, such as a rule here when only the preferences were imported. So a name
    // already here keeps the file that's here, even if the one in the settings file differs.
    private static void AddSounds(SettingsBundle bundle, string profileDir, SettingsImportResult result)
    {
        var sounds = SoundsToAdd(bundle);
        if (sounds.Count == 0) return;
        var dir = Directory.CreateDirectory(Path.Combine(profileDir, SoundCatalog.CustomFolderName)).FullName;
        var added = 0;
        var flatAdded = new List<string>();
        var flatKept = new List<string>();
        var anyInSchemeFolders = false;
        foreach (var (name, bytes) in sounds)
        {
            if (SettingsBundle.SoundEntryPath(name) is not { } relative) continue;
            var isFlat = Path.GetDirectoryName(relative) is null or "";
            anyInSchemeFolders |= !isFlat;
            var target = Path.Combine(dir, relative);
            if (File.Exists(target))
            {
                if (isFlat) flatKept.Add(relative);
                continue;
            }
            var folder = Path.GetDirectoryName(target)!;
            // A scheme folder this import makes is written down, so that if no scheme here owns it,
            // such as when the file brought sounds but not the preferences, the tidy-up after the
            // import removes it (#955). One that was already here is never written down.
            if (!isFlat && !Directory.Exists(folder))
                SoundSchemeFolderCleanup.NoteUnsaved(dir, [Path.GetFileName(folder)]);
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(target, bytes);
            if (isFlat) flatAdded.Add(relative);
            added++;
        }
        var kept = sounds.Count - added;
        result.Lines.Add(kept > 0
            ? StringsHelper.Count(kept, Strings.SettingsImportedVm_SoundsAddedKept_One, Strings.SettingsImportedVm_SoundsAddedKept_Other, SoundCount(added))
            : StringsHelper.Format(Strings.SettingsImportedVm_SoundsAdded, SoundCount(added)));

        // A file from QuickMail 0.8.69 has every sound directly under sounds/, where only the rules'
        // belong now (#948): each one it brought that a scheme uses is copied into that scheme's
        // folder too. Copied, not moved, so undoing the import never needs a file put back. A newer
        // file, with schemes' folders of its own, already has its schemes' sounds in place; its flat
        // ones are rules', and must never stand in for a file a scheme here has lost.
        if (anyInSchemeFolders) return;
        if (flatAdded.Count > 0) PlaceFlatSounds(profileDir, dir, flatAdded, onlySchemes: null);
        // A name this computer already had kept its own file, so the schemes the settings file brought
        // that use that name would otherwise play a missing sound: they get a copy of the file that's
        // here (#955). Only the file's own schemes: one that was here already was never using it.
        if (flatKept.Count > 0 && SchemesFromFile(bundle) is { Count: > 0 } fromFile)
            PlaceFlatSounds(profileDir, dir, flatKept, onlySchemes: fromFile);
    }

    /// <summary>The ids of the sound schemes a settings file brought in, or null if it brought none in.</summary>
    private static HashSet<string>? SchemesFromFile(SettingsBundle bundle)
    {
        // As in ApplyPreferences: only a file with the preferences, from a QuickMail with sounds,
        // replaces this computer's schemes with its own.
        if (!bundle.Has(SettingsCategory.Preferences) || bundle.GetText("config.ini") is not { } text
            || !text.Contains("PlayEventSounds", StringComparison.OrdinalIgnoreCase)) return null;
        return new HashSet<string>(ConfigService.ParseFile(SplitLines(text)).SoundSchemes.Keys, StringComparer.OrdinalIgnoreCase);
    }

    private static void PlaceFlatSounds(string profileDir, string soundsFolder, IReadOnlyCollection<string> names,
        HashSet<string>? onlySchemes)
    {
        try
        {
            var config = Path.Combine(profileDir, "config.ini");
            if (!File.Exists(config)) return;
            var schemes = ConfigService.ParseFile(File.ReadAllLines(config)).SoundSchemes.Values
                .Where(s => onlySchemes is null || onlySchemes.Contains(s.Id));
            SoundFolderMigration.Place(soundsFolder, schemes, [], removeFromShared: false, onlyNames: names);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogService.Log("Settings import: could not copy sounds into their schemes' folders", ex);
        }
    }

    // A rule naming an account that is not here would act on nothing; turned off and named, never deleted.
    private static void DisableOrphanedRules(string profileDir, HashSet<Guid> accountIds, SettingsImportResult result)
    {
        var path = Path.Combine(profileDir, "rules.json");
        var rules = SettingsBundle.ReadList<MailRule>(path);
        var turnedOff = rules.Where(r => r.AccountId is { } id && !accountIds.Contains(id) && r.IsEnabled).ToList();
        if (turnedOff.Count == 0) return;
        foreach (var rule in turnedOff) rule.IsEnabled = false;
        WriteJson(path, rules);
        result.Lines.Add(StringsHelper.Count(turnedOff.Count, Strings.SettingsImportedVm_RulesTurnedOff_One, Strings.SettingsImportedVm_RulesTurnedOff_Other,
            string.Join(", ", turnedOff.Select(r => r.Name))));
    }

    private static void DropOrphanedViewFolders(string profileDir, HashSet<Guid> accountIds, SettingsImportResult result)
    {
        var path = Path.Combine(profileDir, "views.json");
        var views = SettingsBundle.ReadList<SavedView>(path);
        var changed = views.Where(v => v.Folders.RemoveAll(f => !accountIds.Contains(f.AccountId)) > 0).ToList();
        if (changed.Count == 0) return;
        WriteJson(path, views);
        result.Lines.Add(StringsHelper.Count(changed.Count, Strings.SettingsImportedVm_ViewFoldersRemoved_One, Strings.SettingsImportedVm_ViewFoldersRemoved_Other,
            string.Join(", ", changed.Select(v => v.Name))));
    }

    private static void ApplyPreferences(SettingsBundle bundle, string profileDir, Func<string, string> rewrite,
                                         HashSet<Guid> accountIds, HashSet<Guid> carriedIds)
    {
        var text = bundle.GetText("config.ini");
        if (text is null) return;
        var path = Path.Combine(profileDir, "config.ini");
        var local = File.Exists(path) ? ConfigService.ParseFile(File.ReadAllLines(path)) : new ConfigModel();
        // The file is read on top of this computer's settings, so a setting it does not mention (one
        // newer than the QuickMail that wrote it) keeps its value here instead of going back to the
        // default. Per-account sections start empty: those are the file's alone.
        var baseline = File.Exists(path) ? ConfigService.ParseFile(File.ReadAllLines(path)) : new ConfigModel();
        baseline.Accounts = [];
        // The file's sound schemes replace this computer's, its own schemes included (#932): a built-in
        // scheme lists only what was changed, so one missing from the file means "as it ships", not
        // "keep this computer's". A file from before sounds existed says nothing about them either way.
        if (text.Contains("PlayEventSounds", StringComparison.OrdinalIgnoreCase))
        {
            baseline.SoundSchemes = new(StringComparer.OrdinalIgnoreCase);
            baseline.SoundSchemeId = SoundCatalog.DefaultPack;
        }
        var incoming = ConfigService.ParseFile(SplitLines(rewrite(text)), into: baseline);
        SettingsConfigTransfer.Apply(incoming, local, carriedIds);

        // Anything still naming an account that is not here falls back rather than pointing at nothing.
        if (Guid.TryParse(local.StartupFolderAccount, out var startupAccount) && !accountIds.Contains(startupAccount))
        {
            local.StartupFolder = string.Empty;
            local.StartupFolderAccount = string.Empty;
            local.StartupFolderLabel = string.Empty;
        }
        var calendarAccount = local.DefaultCalendarSource.Split('|')[0];
        if (Guid.TryParse(calendarAccount, out var calId) && !accountIds.Contains(calId))
            local.DefaultCalendarSource = string.Empty;
        foreach (var id in local.Accounts.Keys.Where(id => !accountIds.Contains(id)).ToList())
            local.Accounts.Remove(id);

        AtomicFile.WriteAllText(path, ConfigService.BuildFileText(local), Encoding.UTF8);
    }

    private static string[] SplitLines(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

    /// <summary>
    /// Replaces the local address book and its groups with the file's, keeping contacts synced from
    /// a server. Contact ids differ between profiles, so imported contacts are renumbered above
    /// every id kept here and each group's members rewritten to match (spec R8).
    /// </summary>
    private static void ApplyAddressBook(SettingsBundle bundle, string profileDir, SettingsImportResult result)
    {
        var contactsPath = Path.Combine(profileDir, "contacts.json");
        var groupsPath = Path.Combine(profileDir, "groups.json");
        var kept = SettingsBundle.ReadList<ContactModel>(contactsPath).Where(c => !c.IsLocal).ToList();
        var incoming = DeserializeList<ContactModel>(bundle.GetText("contacts.json")).Where(c => c.IsLocal).ToList();
        var groups = DeserializeList<GroupModel>(bundle.GetText("groups.json"));
        var syncedMembers = DeserializeDictionary(bundle.GetText(SettingsBundle.GroupMembersName));

        var nextId = kept.Count > 0 ? kept.Max(c => c.Id) + 1 : 1;
        var newIds = new Dictionary<int, int>();
        foreach (var contact in incoming)
        {
            newIds.TryAdd(contact.Id, nextId);
            contact.Id = nextId++;
        }

        var dropped = 0;
        foreach (var group in groups)
        {
            var members = new List<int>();
            foreach (var id in group.MemberContactIds)
            {
                if (newIds.TryGetValue(id, out var mapped)) { members.Add(mapped); continue; }
                if (syncedMembers.TryGetValue(id.ToString(CultureInfo.InvariantCulture), out var email))
                {
                    var here = kept.FirstOrDefault(c => string.Equals(c.EmailAddress, email, StringComparison.OrdinalIgnoreCase));
                    if (here is not null) { members.Add(here.Id); continue; }
                }
                dropped++;
            }
            group.MemberContactIds = members.Distinct().ToList();
        }

        WriteJson(contactsPath, kept.Concat(incoming).ToList());
        WriteJson(groupsPath, groups);
        var line = StringsHelper.Format(Strings.SettingsImportedVm_AddressBookLine,
            StringsHelper.Count(incoming.Count, Strings.ImportSettingsVm_Contacts_One, Strings.ImportSettingsVm_Contacts_Other),
            StringsHelper.Count(groups.Count, Strings.ImportSettingsVm_Groups_One, Strings.ImportSettingsVm_Groups_Other));
        if (dropped > 0)
            line += " " + StringsHelper.Count(dropped, Strings.SettingsImportedVm_MembersLeftOut_One, Strings.SettingsImportedVm_MembersLeftOut_Other);
        result.Lines.Add(line);
    }

    // ── The Local Calendar, once the local store is open ─────────────────────────

    public const string FailedCalendarFileName = "pending-calendar.failed.ics";

    /// <summary>
    /// Adds and updates Local Calendar appointments from a staged calendar.ics (spec R3). Never
    /// deletes one: mail.db is not part of the rollback copy. Called at startup once the local store
    /// is open; in --online mode there is none, and the file waits for a normal start.
    ///
    /// <para>Tried once. Whatever goes wrong, the file is set aside under
    /// <see cref="FailedCalendarFileName"/> and the user told where it is, so a file that cannot be
    /// applied can never stop QuickMail starting, or be reported at every start.</para>
    /// </summary>
    public static async Task ApplyPendingCalendarAsync(string profileDir, ILocalStoreService store)
    {
        var path = Path.Combine(profileDir, PendingCalendarFileName);
        if (!File.Exists(path)) return;
        string line;
        try
        {
            var existing = await store.LoadCalendarEventsAsync();
            var plan = CalendarIcsImporter.Plan(await File.ReadAllTextAsync(path), existing);
            var localUids = existing.Where(e => e.AccountId == CalendarEvent.LocalAccountId).Select(e => e.Uid).ToHashSet(StringComparer.Ordinal);
            foreach (var evt in plan.Events)
                await store.UpsertCalendarEventAsync(evt);
            var updated = plan.Events.Count(e => localUids.Contains(e.Uid));
            line = StringsHelper.Count(updated, Strings.SettingsImportedVm_CalendarLine_One, Strings.SettingsImportedVm_CalendarLine_Other,
                StringsHelper.Count(plan.Events.Count - updated, Strings.ImportSettingsVm_Appointments_One, Strings.ImportSettingsVm_Appointments_Other));
            File.Delete(path);
        }
#pragma warning disable CA1031 // Startup must survive any failure here; the file is set aside and the user told.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogService.Log("Settings import: Local Calendar", ex);
            line = SetAsideCalendar(path)
                ? StringsHelper.Format(Strings.SettingsImportedVm_CalendarFailedKept, FailedCalendarFileName)
                : Strings.SettingsImportedVm_CalendarFailed;
        }
        AppendResultLine(profileDir, line);
    }

    private static bool SetAsideCalendar(string path)
    {
        try
        {
            File.Move(path, Path.Combine(Path.GetDirectoryName(path)!, FailedCalendarFileName), overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogService.Log("Settings import: could not set the calendar file aside", ex);
            try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            return false;
        }
    }

    private static void AppendResultLine(string profileDir, string line)
    {
        var path = Path.Combine(profileDir, ResultFileName);
        try
        {
            // No result waiting means the import's own was shown at an earlier start (an --online one):
            // this is the calendar's alone, and must not announce a second import.
            var result = File.Exists(path)
                ? JsonSerializer.Deserialize<SettingsImportResult>(File.ReadAllText(path)) ?? new SettingsImportResult { Succeeded = true }
                : new SettingsImportResult { Succeeded = true, Heading = Strings.SettingsImportedVm_CalendarHeading };
            result.Lines.Insert(Math.Max(0, result.Lines.Count - 1), line);
            AtomicFile.WriteAllText(path, JsonSerializer.Serialize(result, Indented));
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            LogService.Log("Settings import: could not record the calendar result", ex);
        }
    }

    // ── Rollback copy ────────────────────────────────────────────────────────────

    internal static string CreateBackup(string profileDir, DateTime now)
    {
        var name = "backup-" + now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var dir = Path.Combine(profileDir, name);
        for (var n = 2; Directory.Exists(dir); n++)
            dir = Path.Combine(profileDir, $"{name}-{n}");
        Directory.CreateDirectory(dir);
        try
        {
            foreach (var file in ProfileFiles)
            {
                var source = Path.Combine(profileDir, file);
                if (File.Exists(source)) File.Copy(source, Path.Combine(dir, file));
            }
            var themes = Path.Combine(profileDir, "themes");
            if (Directory.Exists(themes))
            {
                var target = Directory.CreateDirectory(Path.Combine(dir, "themes")).FullName;
                foreach (var file in Directory.GetFiles(themes, "*.json"))
                    File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
            }
            // Only the names, not megabytes of audio in every backup: an import never changes a sound
            // that's here, so undoing one only means removing what it added.
            // Each as its path in the sounds folder, so a scheme's (#948) is "<scheme folder>\<file>".
            var sounds = Path.Combine(profileDir, SoundCatalog.CustomFolderName);
            File.WriteAllLines(Path.Combine(dir, SoundsBeforeFileName),
                Directory.Exists(sounds) ? Directory.GetFiles(sounds, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(sounds, f)) : []);
            return dir;
        }
        catch
        {
            // An incomplete copy is not a backup; leaving it would look like one.
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            throw;
        }
    }

    /// <summary>
    /// Puts every file an import may touch back as the backup holds it, removing any the profile did
    /// not have. Returns the names it could not put back, so the user is never told everything was
    /// restored when something was not. A file that already matches the backup needs nothing done.
    /// </summary>
    internal static List<string> Restore(string profileDir, string backupDir)
    {
        var failed = new List<string>();
        foreach (var file in ProfileFiles)
        {
            var saved = Path.Combine(backupDir, file);
            var live = Path.Combine(profileDir, file);
            try
            {
                if (File.Exists(saved))
                {
                    if (!File.Exists(live) || !File.ReadAllBytes(live).AsSpan().SequenceEqual(File.ReadAllBytes(saved)))
                        File.Copy(saved, live, overwrite: true);
                }
                else if (File.Exists(live))
                {
                    File.Delete(live);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                LogService.Log($"Settings import: could not restore {file}", ex);
                failed.Add(file);
            }
        }

        var themes = Path.Combine(profileDir, "themes");
        var savedThemes = Path.Combine(backupDir, "themes");
        try
        {
            if (Directory.Exists(themes))
                foreach (var file in Directory.GetFiles(themes, "*.json")) File.Delete(file);
            if (Directory.Exists(savedThemes))
            {
                Directory.CreateDirectory(themes);
                foreach (var file in Directory.GetFiles(savedThemes, "*.json"))
                    File.Copy(file, Path.Combine(themes, Path.GetFileName(file)), overwrite: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogService.Log("Settings import: could not restore the themes", ex);
            failed.Add("themes");
        }

        var sounds = Path.Combine(profileDir, SoundCatalog.CustomFolderName);
        var soundsBefore = Path.Combine(backupDir, SoundsBeforeFileName);
        try
        {
            if (Directory.Exists(sounds) && File.Exists(soundsBefore))
            {
                var keep = File.ReadAllLines(soundsBefore).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var file in Directory.GetFiles(sounds, "*", SearchOption.AllDirectories))
                    if (!keep.Contains(Path.GetRelativePath(sounds, file))) File.Delete(file);
                // A scheme's folder the import made, now empty (#948). One that was here before stays.
                foreach (var folder in Directory.GetDirectories(sounds))
                {
                    var prefix = Path.GetFileName(folder) + Path.DirectorySeparatorChar;
                    if (!Directory.EnumerateFileSystemEntries(folder).Any() && !keep.Any(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                        Directory.Delete(folder);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogService.Log("Settings import: could not restore the sounds", ex);
            failed.Add(SoundCatalog.CustomFolderName);
        }
        return failed;
    }

    // ── JSON helpers ─────────────────────────────────────────────────────────────

    private static List<T> DeserializeList<T>(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        return JsonSerializer.Deserialize<List<T>>(json) ?? [];
    }

    private static Dictionary<string, string> DeserializeDictionary(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        return JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? [];
    }

    private static void WriteJson<T>(string path, T value) =>
        AtomicFile.WriteAllText(path, JsonSerializer.Serialize(value, Indented));
}

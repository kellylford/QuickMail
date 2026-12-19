using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;

namespace QuickMail.ViewModels;

/// <summary>
/// Settings export and import (issue #507): the main window's side of it. Import itself is applied
/// at startup (<see cref="SettingsImporter.ApplyPendingAtStartup"/>); what is left for the running
/// app is pointing an imported account's folder references at its real folders the first time
/// they load (spec Revision 2 R5).
/// </summary>
public partial class MainViewModel
{
    /// <summary>The profile directory, set by App startup. Null in tests, where the heal never runs.</summary>
    public string? ProfileDirectory { get; set; }

    /// <summary>
    /// True when this start found a profile nothing had written yet: a new install. Manage Accounts
    /// then offers Import Settings beside New, without the AllowSettingsTransfer setting (#507).
    /// Set by App startup; false on every later start, including the one an import restarts into.
    /// </summary>
    public bool IsNewInstall { get; set; }

    /// <summary>Raised to open the Export Settings window.</summary>
    public event EventHandler? ExportSettingsRequested;

    /// <summary>Raised to start an import: the View asks for the file and shows the preview.</summary>
    public event EventHandler? ImportSettingsRequested;

    public void RequestExportSettings()
    {
        if (IsSettingsTransferEnabled) ExportSettingsRequested?.Invoke(this, EventArgs.Empty);
    }

    public void RequestImportSettings()
    {
        if (IsSettingsTransferEnabled) ImportSettingsRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Whether settings export and import are offered: the AllowSettingsTransfer setting, off until
    /// the user turns it on in Settings. Drives the File menu items; the commands are registered and
    /// unregistered with it, so the menu and the command palette never disagree.
    /// </summary>
    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    private bool _isSettingsTransferEnabled;

    /// <summary>Applies the AllowSettingsTransfer setting. Called at startup and on every Settings save.</summary>
    internal void ApplySettingsTransferSetting(bool enabled)
    {
        IsSettingsTransferEnabled = enabled;
        if (enabled)
        {
            // No default keys: occasional actions in a crowded keyspace. The File menu carries them,
            // and a user who wants a key can assign one.
            _commandRegistry.Register(new CommandDefinition(
                id: "settings.export", category: Strings.MainVmParts_SettingsCategory, title: Strings.MainVmParts_ExportSettingsCommand,
                execute: RequestExportSettings));
            _commandRegistry.Register(new CommandDefinition(
                id: "settings.import", category: Strings.MainVmParts_SettingsCategory, title: Strings.MainVmParts_ImportSettingsCommand,
                execute: RequestImportSettings));
        }
        else
        {
            _commandRegistry.Unregister("settings.export");
            _commandRegistry.Unregister("settings.import");
        }
    }

    /// <summary>Each account's known folders, id to display path, for a settings file.</summary>
    public Dictionary<Guid, IReadOnlyDictionary<string, string>> BuildFolderPathsForExport() =>
        SettingsBundle.BuildFolderPaths(_cachedFolders);

    /// <summary>
    /// Called with an account's freshly loaded folders. When a settings import left folder names
    /// waiting for this account, heals its rules, saved views, startup folder and archive folder
    /// against these folders, saves what changed, and says what it could not match.
    /// </summary>
    private void HealImportedFolderReferences(Guid accountId, IReadOnlyList<MailFolderModel> folders)
    {
        if (ProfileDirectory is null) return;
        // Only a Microsoft 365 (Graph) account names folders by an id that can differ between
        // computers. An IMAP folder's name is its path, the same everywhere, and running the
        // remapper's leaf-name match over one could retarget a rule to an unrelated folder of the
        // same name; a rule for an IMAP folder that is gone fails as it would on any computer.
        var account = Accounts.FirstOrDefault(a => a.Id == accountId);
        if (account?.BackendKind != BackendKind.MicrosoftGraph) return;
        var paths = ImportFolderHeal.Take(ProfileDirectory, accountId);
        if (paths is null) return;

        try
        {
            var rules = _ruleService.LoadRules();
            var views = _viewService.Load();
            var cfg = _configService.Load();
            var report = ImportFolderHeal.Heal(accountId, folders, paths, rules, views, cfg, account, out var archiveChanged);

            if (report.AnythingChanged)
            {
                _ruleService.SaveRules(rules);
                _viewService.Save(views);
                _configService.Save(cfg);
            }
            if (archiveChanged || report.HiddenFoldersChanged || report.FavoriteFoldersChanged)
                _accountService.SaveAccounts([.. Accounts]);
            // The account's hidden (#963) and favorite (#1056) folders now name this computer's folders.
            if (report.HiddenFoldersChanged || report.FavoriteFoldersChanged)
                BuildFolderTree();

            // Shown in the status bar as well as spoken, and logged: the names of rules turned off must
            // not be lost to a muted announcement or to speech at startup.
            var summary = report.Summary();
            if (archiveChanged && account.ArchiveFolderFullName is null)
                summary += (summary.Length > 0 ? ". " : "") + Strings.MainVmParts_ImportArchiveFolderMissing;
            if (summary.Length > 0)
            {
                var text = StringsHelper.Format(Strings.MainVmParts_ImportHealSummary, account.AccountLabel, summary);
                LogService.Log("Settings import folder heal: " + text);
                SetStatusEvenIfUnchanged(text, AnnouncementCategory.Result);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The names were taken, so this is not retried; the references stay as imported, which is
            // what they would be without the heal.
            LogService.Log("Settings import: folder heal failed", ex);
        }
    }
}

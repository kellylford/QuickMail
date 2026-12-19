using System;
using System.Linq;
using CommunityToolkit.Mvvm.Input;
using QuickMail.Resources;
using QuickMail.Services;

namespace QuickMail.ViewModels;

// Settings → General → Mail Actions → Clear Recent Folders (#1233).
public partial class SettingsViewModel
{
    /// <summary>The outcome of Clear Recent Folders, which no control reports; the View announces it as a Result.</summary>
    public event Action<string>? RecentFoldersResultAnnounced;

    /// <summary>
    /// Empties every account's list of recent folders, after asking. Takes effect at once rather than
    /// on Save, as Forget People I've Sent To does: it is an action, not a setting. Folders and messages
    /// are not touched, and the number of folders to show is left as it is.
    /// </summary>
    [RelayCommand]
    private void ClearRecentFolders()
    {
        var cfg = _configService.Load();
        if (!cfg.Accounts.Values.Any(o => o.RecentFolders.Count > 0))
        {
            RecentFoldersResultAnnounced?.Invoke(Strings.SettingsVm_NoRecentFolders);
            return;
        }
        if (ConfirmRequested?.Invoke(
                Strings.SettingsVm_ClearRecentFoldersQuestion,
                Strings.SettingsVm_ClearRecentFoldersTitle) != true)
            return;

        // Kept so a failed save can put them back: the lists live in the config every window shares,
        // and menus emptied for this session but back after a restart would misreport what happened.
        var before = cfg.Accounts.ToDictionary(kv => kv.Key, kv => kv.Value.RecentFolders.ToList());
        foreach (var ovr in cfg.Accounts.Values)
            ovr.RecentFolders.Clear();
        try
        {
            _configService.Save(cfg);
            RecentFoldersResultAnnounced?.Invoke(Strings.SettingsVm_RecentFoldersCleared);
        }
        catch (Exception ex)
        {
            foreach (var (id, list) in before)
                if (cfg.Accounts.TryGetValue(id, out var ovr)) ovr.RecentFolders.AddRange(list);
            LogService.Log("Settings: could not save after clearing recent folders", ex);
            RecentFoldersResultAnnounced?.Invoke(StringsHelper.Format(Strings.SettingsVm_ClearRecentFoldersFailed, ex.Message));
        }
    }
}

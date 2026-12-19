using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using QuickMail.Models;
using QuickMail.Services;

namespace QuickMail.Helpers;

/// <summary>
/// Once per profile, drops cached IMAP bodies that were decoded as Latin-1 before the legacy Windows code
/// pages were registered (#1280), so each downloads again, correctly, the next time it is opened.
/// <para>
/// A body is found by the C1 control characters windows-1252 leaves behind, or by its HTML naming a
/// legacy charset; a plain-text-only message in a charset other than windows-1252 can't be told apart
/// and keeps its garbled copy. POP3 accounts are never touched, because their cache is the only copy of the
/// mail, and Microsoft accounts never needed it, because Graph sends text already decoded.
/// </para>
/// </summary>
public static class LegacyCharsetCacheRepair
{
    internal const string MarkerFileName = ".legacy-charset-bodies-dropped";

    /// <summary>
    /// Runs the repair unless the profile's marker says it already has. The marker is written only after
    /// a successful run, so a locked or damaged database is retried at the next launch, and a failure is
    /// logged rather than thrown: startup must never stop over a cache repair. Returns how many bodies
    /// were dropped.
    /// </summary>
    public static async Task<int> RunOnceAsync(string profileDir, IEnumerable<AccountModel> accounts, ILocalStoreService store)
    {
        var marker = Path.Combine(profileDir, MarkerFileName);
        if (File.Exists(marker)) return 0;

        try
        {
            var imapIds = accounts.Where(a => a.BackendKind == BackendKind.ImapSmtp).Select(a => a.Id).ToList();
            // Startup blocks on this from the UI thread, as it does on the #366 clear. That is safe because
            // Microsoft.Data.Sqlite's async calls finish synchronously, so nothing waits for the dispatcher.
            var dropped = await store.ForgetLegacyCharsetBodiesAsync(imapIds).ConfigureAwait(false);
            File.WriteAllText(marker, DateTime.UtcNow.ToString("o"));
            if (dropped > 0)
                LogService.Log($"LegacyCharsetCacheRepair: dropped {dropped} cached bodies decoded with the wrong charset (#1280).");
            return dropped;
        }
        catch (Exception ex)
        {
            LogService.Log("LegacyCharsetCacheRepair failed; will retry next launch.", ex);
            return 0;
        }
    }
}

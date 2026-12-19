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
    /// A charset declaration (<c>&lt;meta charset="x"&gt;</c> or <c>content="text/html; charset=x"</c>) naming
    /// a charset .NET leaves out until <c>CodePagesEncodingProvider</c> is registered. Only a declaration
    /// counts: the bare names turn up inside base64 pictures, tracking links and ordinary text. Latin-1,
    /// us-ascii and the UTF encodings were always there and are not listed.
    /// </summary>
    private static readonly System.Text.RegularExpressions.Regex LegacyCharsetDeclaration = new(
        """charset\s*=\s*["']?\s*(?:windows-(?:125[0-8]|874|949)|cp(?:125[0-8]|949)|koi8|iso-8859-(?:[2-9]|1[0-6])(?!\d)|iso-2022|shift[_-]jis|x-sjis|sjis|gb2312|gbk|gb18030|big5|euc-|ibm866|tis-620|ks_c_5601|macintosh|x-mac-)""",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant
            | System.Text.RegularExpressions.RegexOptions.Compiled,
        TimeSpan.FromSeconds(1));

    /// <summary>
    /// True when the text holds a C1 control character (U+0080 to U+009F). Latin-1 turns windows-1252's
    /// bytes 0x80 to 0x9F (curly quotes, dashes, the euro sign) into these. It marks a windows-1252 part
    /// read as Latin-1, which before #1280 happened to every part labelled windows-1252. A part labelled
    /// iso-8859-1, us-ascii or nothing but written in windows-1252 still reads this way, so dropping one
    /// of those costs a download and changes nothing.
    /// </summary>
    internal static bool HasC1(string text) => text.AsSpan().IndexOfAnyInRange('\u0080', '\u009F') >= 0;

    /// <summary>True when a cached body looks like it came from the decode #1280 fixed.</summary>
    internal static bool LooksMisdecoded(string plain, string html)
    {
        if (HasC1(plain) || HasC1(html)) return true;
        if (html.Length == 0) return false;
        try { return LegacyCharsetDeclaration.IsMatch(html); }
        catch (System.Text.RegularExpressions.RegexMatchTimeoutException) { return false; }
    }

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

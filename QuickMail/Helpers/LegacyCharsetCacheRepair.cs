using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using QuickMail.Models;
using QuickMail.Services;

namespace QuickMail.Helpers;

/// <summary>
/// Once per profile, drops cached IMAP bodies that may have been decoded as Latin-1 before the legacy code
/// pages were registered (#1280), so each downloads again, correctly, the next time it is opened.
/// <para>
/// A part decoded as Latin-1 can only hold characters up to U+00FF, so any cached part with a non-ASCII
/// character and nothing above U+00FF may be one; that is the test (<see cref="MayBeLatin1Decoded"/>).
/// An escape character marks the ISO-2022 charsets, whose bad decode is otherwise plain ASCII (HZ-GB-2312,
/// rare, has no mark and is not found). It finds every other affected part, whatever its charset and with
/// or without a declaration, which looking
/// for marks of particular charsets did not (build 8 acceptance: undeclared windows-1256 HTML and
/// plain-text KOI8-R and Big5 stayed garbled). It also catches correct mail that only uses Latin-1's
/// letters, such as French or German without curly quotes; that downloads once more than it needs to,
/// and nothing is lost. POP3 accounts are never touched, because their cache is the only copy of the
/// mail, and Microsoft accounts never needed it, because Graph sends text already decoded.
/// </para>
/// </summary>
public static class LegacyCharsetCacheRepair
{
    /// <summary>
    /// Named for this version of the test, so a profile that ran an earlier, narrower one (0.8.83 test
    /// builds 7 to 9) runs this one too.
    /// </summary>
    internal const string MarkerFileName = ".legacy-charset-bodies-dropped-2";

    /// <summary>
    /// The second pass, from 0.8.84 (#1341): mail labeled iso-8859-1 or us-ascii is now read as
    /// windows-1252, so a body cached before then with C1 control characters where its curly quotes,
    /// dashes and euro sign belong is dropped and downloads again. Only sure marks are used, so correct
    /// Western mail isn't downloaded again a second time.
    /// </summary>
    internal const string Windows1252MarkerFileName = ".windows-1252-bodies-dropped";

    /// <summary>
    /// True when the text has a non-ASCII character and none above U+00FF: what a Latin-1 decode of
    /// anything but plain ASCII produces. Text from any correct decode of non-Western mail, or with curly
    /// quotes, dashes or emoji, has characters above U+00FF and is not matched.
    /// </summary>
    internal static bool MayBeLatin1Decoded(string text)
    {
        var span = text.AsSpan();
        return HasSureMark(text)
            || (span.IndexOfAnyInRange('\u0080', '\u00FF') >= 0 && span.IndexOfAnyExceptInRange('\0', '\u00FF') < 0);
    }

    /// <summary>
    /// A mark only the bad decode leaves: an escape character (U+001B), which ISO-2022-JP and the other
    /// ISO-2022 charsets keep when read as Latin-1 (their garbled text is otherwise plain ASCII, so the
    /// range test can't see it), or a C1 control character (U+0080 to U+009F), which windows-1252's
    /// curly quotes and dashes become. Correct mail text doesn't contain either.
    /// </summary>
    internal static bool HasSureMark(string text)
    {
        var span = text.AsSpan();
        return span.IndexOf('\u001B') >= 0 || span.IndexOfAnyInRange('\u0080', '\u009F') >= 0;
    }

    /// <summary>True when either part of a cached body may have come from the decode #1280 fixed.</summary>
    internal static bool LooksMisdecoded(string plain, string html) => MayBeLatin1Decoded(plain) || MayBeLatin1Decoded(html);

    /// <summary>
    /// Runs each pass unless the profile's marker says it already has: the #1280 pass, then the #1341
    /// pass. A marker is written only after its pass succeeds, so a locked or damaged database is retried
    /// at the next launch, and a failure is logged rather than thrown: startup must never stop over a
    /// cache repair. Returns how many bodies were dropped.
    /// </summary>
    public static async Task<int> RunOnceAsync(string profileDir, IEnumerable<AccountModel> accounts, ILocalStoreService store)
    {
        var imapIds = accounts.Where(a => a.BackendKind == BackendKind.ImapSmtp).Select(a => a.Id).ToList();
        var dropped = await RunPassAsync(profileDir, MarkerFileName, imapIds, store, onlySureMarks: false, "#1280").ConfigureAwait(false);
        dropped += await RunPassAsync(profileDir, Windows1252MarkerFileName, imapIds, store, onlySureMarks: true, "#1341").ConfigureAwait(false);
        return dropped;
    }

    private static async Task<int> RunPassAsync(string profileDir, string markerName, List<Guid> imapIds,
        ILocalStoreService store, bool onlySureMarks, string issue)
    {
        var marker = Path.Combine(profileDir, markerName);
        if (File.Exists(marker)) return 0;

        try
        {
            var dropped = await store.ForgetLegacyCharsetBodiesAsync(imapIds, onlySureMarks).ConfigureAwait(false);
            File.WriteAllText(marker, DateTime.UtcNow.ToString("o"));
            if (dropped > 0)
                LogService.Log($"LegacyCharsetCacheRepair: dropped {dropped} cached bodies decoded with the wrong charset ({issue}).");
            return dropped;
        }
        catch (Exception ex)
        {
            LogService.Log($"LegacyCharsetCacheRepair ({issue}) failed; will retry next launch.", ex);
            return 0;
        }
    }
}

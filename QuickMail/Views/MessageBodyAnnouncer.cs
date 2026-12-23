using System;
using System.Globalization;
using System.Text.Json;
using System.Threading.Tasks;
using QuickMail.Services;

namespace QuickMail.Views;

/// <summary>
/// Says a command's outcome when focus is in the message body, where a notification raised on the window
/// is dropped (#329, #1416). The words go into a live region in the page, once; the window's own
/// announcement is used when focus is elsewhere or the page did not take them, never as well.
///
/// <para>
/// Not the link menu's region (<see cref="LinkContextMenuSupport.StatusRegionScript"/>): that is a visible
/// line that stays at the end of the message to be found. This one is only for speech, so it can't be
/// seen or selected, and is empty again <see cref="ClearDelayMs"/> after it is written. It sits beside the
/// body, not in it, so nothing that walks the message's text comes across it. Saved and printed messages
/// are built from the message, not from this page.
/// </para>
/// </summary>
internal static class MessageBodyAnnouncer
{
    /// <summary>How long the words stay in the page: long enough for a screen reader to fetch them.</summary>
    internal const int ClearDelayMs = 1000;

    /// <summary>
    /// Creates the region, on every document, once it is parsed. A region made at the moment it is written
    /// is not reliably spoken. Why it is held as an owned window property, uses DOM functions captured
    /// before the message is parsed, and marks its styles important: see
    /// <see cref="LinkContextMenuSupport.StatusRegionScript"/>.
    /// </summary>
    public const string RegionScript =
        "(function(){" +
        "var C=document.createElement.bind(document);" +
        "var A=Node.prototype.appendChild;var D=document;" +
        // Not document.documentElement: an <img name="documentElement"> in the message would answer to that.
        "var R=Object.getOwnPropertyDescriptor(Document.prototype,'documentElement').get;" +
        "D.addEventListener('DOMContentLoaded',function(){try{" +
        "var h=R.call(D);if(!h)return;" +
        "var d=C('div');" +
        "d.setAttribute('aria-live','assertive');d.setAttribute('aria-atomic','true');" +
        "d.style.cssText='display:block !important;visibility:visible !important;'+" +
        "'content-visibility:visible !important;position:fixed !important;left:0 !important;top:0 !important;'+" +
        "'width:1px !important;height:1px !important;margin:0 !important;padding:0 !important;'+" +
        "'border:0 !important;overflow:hidden !important;clip-path:inset(50%) !important;'+" +
        "'white-space:nowrap !important;pointer-events:none !important;user-select:none !important';" +
        "d.__qmOwned=1;A.call(h,d);window.__qmSpoken=d;" +
        "}catch(e){window.__qmSpokenError=String(e);}});})();";

    /// <summary>
    /// Writes <paramref name="text"/> into the region and evaluates to true, or to false, writing nothing,
    /// when the page has no region of ours. It is emptied first and written a moment later, so the same
    /// words twice are spoken twice; see <see cref="LinkContextMenuSupport.TextScript"/>. So true means the
    /// words were scheduled, and the window deliberately doesn't take over after that, whatever becomes of
    /// them, so that nothing is said twice.
    /// </summary>
    public static string SpeakScript(string text) =>
        "(function(){var s=window.__qmSpoken;" +
        "if(!s||!s.isConnected||s.__qmOwned!==1)return false;" +
        "clearTimeout(s.__qmPending);s.textContent='';" +
        "s.__qmPending=setTimeout(function(){" +
        "s.textContent=" + JsonSerializer.Serialize(text) + ";" +
        "s.__qmPending=setTimeout(function(){s.textContent='';}," + Ms(ClearDelayMs) + ");" +
        "}," + Ms(LinkContextMenuSupport.RewriteDelayMs) + ");" +
        "return true;})();";

    /// <summary>Says <paramref name="text"/> once: in the page if it takes it, otherwise from the window.</summary>
    /// <param name="wouldSpeak">Whether the user's settings let this announcement be spoken.</param>
    /// <param name="runInPage">Runs a script in the message body, or null when focus is not in it or it is not ready.</param>
    /// <param name="sayFromWindow">The ordinary announcement, which applies the same settings itself.</param>
    public static async Task SayAsync(
        string text, bool wouldSpeak, Func<string, Task<string>>? runInPage, Action<string> sayFromWindow)
    {
        if (wouldSpeak && runInPage is not null)
        {
            try
            {
                if (await runInPage(SpeakScript(text)) == "true") return;
                LogService.Debug("Message body: the page did not take an announcement; saying it from the window.");
            }
            catch (Exception ex)
            {
                LogService.Log("Message body announcement", ex);
            }
        }
        sayFromWindow(text);
    }

    private static string Ms(int value) => value.ToString(CultureInfo.InvariantCulture);
}

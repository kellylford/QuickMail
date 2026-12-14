using System;
using System.Threading.Tasks;

using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The in-document line a link outcome is written into ("QuickMail: Could not open the link."). The same
/// outcome twice in a row must be a change a live region reports: the second Enter on a link that can't
/// open said nothing (0.8.81 build 4 acceptance), because assigning textContent the string it already
/// holds changes nothing in the document. The real-WebView2 tests watch the region with a
/// MutationObserver, which sees exactly the DOM changes the accessibility tree is built from.
/// </summary>
[Collection("WpfTests")]
public class LinkStatusRegionTests
{
    private const string Outcome = "Could not open the link.";
    private const string Written = "QuickMail: " + Outcome;

    /// <summary>Records the region's text after every change to it, in order.</summary>
    private const string Watch =
        "window.__seen=[];" +
        "new MutationObserver(function(){__seen.push(window.__qmLinkStatus.textContent);})" +
        ".observe(window.__qmLinkStatus,{childList:true,characterData:true,subtree:true});";

    [Fact]
    public void AnOutcomeEmptiesTheRegionFirstThenWritesLater()
    {
        var script = LinkContextMenuSupport.TextScript(Outcome);
        var clear = script.IndexOf("s.textContent='';", StringComparison.Ordinal);
        var later = script.IndexOf("setTimeout(", StringComparison.Ordinal);
        Assert.True(clear >= 0, "The region is not emptied before the write.");
        Assert.True(later > clear, "The write is not on a later turn than the clear.");
        Assert.Contains("clearTimeout(s.__qmPending)", script, StringComparison.Ordinal);
        Assert.Contains(Written, script, StringComparison.Ordinal);
    }

    [Fact]
    public void AClearWritesNothingLater()
    {
        var script = LinkContextMenuSupport.TextScript(string.Empty);
        Assert.Contains("s.textContent='';", script, StringComparison.Ordinal);
        Assert.Contains("clearTimeout(s.__qmPending)", script, StringComparison.Ordinal);
        Assert.DoesNotContain("setTimeout(", script, StringComparison.Ordinal);
    }

    /// <summary>The fault itself: the same text assigned again is no change at all to the document.</summary>
    [StaFact]
    public void TheSameTextAssignedAgainIsNoChange()
    {
        string? seen = null;
        MessageBodyFocusTests.WithWebView2("<p>Body.</p>", async core =>
        {
            await core.ExecuteScriptAsync("window.__qmLinkStatus.textContent='x';");
            await core.ExecuteScriptAsync(Watch);
            await core.ExecuteScriptAsync("window.__qmLinkStatus.textContent='x';");
            await Task.Delay(300);
            seen = await core.ExecuteScriptAsync("JSON.stringify(window.__seen)");
        }, LinkContextMenuSupport.StatusRegionScript);
        Assert.Equal("\"[]\"", seen);
    }

    [StaFact]
    public void TheSameOutcomeTwiceIsWrittenTwice()
    {
        string? seen = null, text = null;
        MessageBodyFocusTests.WithWebView2("<p>Body.</p>", async core =>
        {
            await core.ExecuteScriptAsync(Watch);
            await core.ExecuteScriptAsync(LinkContextMenuSupport.TextScript(Outcome));
            await WaitForAsync(core, 1);
            await core.ExecuteScriptAsync(LinkContextMenuSupport.TextScript(Outcome));
            await WaitForAsync(core, 2);
            seen = await core.ExecuteScriptAsync("JSON.stringify(window.__seen)");
            text = await core.ExecuteScriptAsync("window.__qmLinkStatus.textContent");
        }, LinkContextMenuSupport.StatusRegionScript);

        Assert.Equal("\"" + Written + "\"", text);
        Assert.Equal(2, Count(seen, Written));
        // Emptied between the two, so the second is a change of its own.
        Assert.Contains("\\\"" + Written + "\\\",\\\"\\\",\\\"" + Written + "\\\"", seen, StringComparison.Ordinal);
    }

    /// <summary>A success that follows at once retires the failure before it is ever written.</summary>
    [StaFact]
    public void AClearCancelsAWriteStillWaiting()
    {
        string? seen = null, text = null;
        MessageBodyFocusTests.WithWebView2("<p>Body.</p>", async core =>
        {
            await core.ExecuteScriptAsync(Watch);
            await core.ExecuteScriptAsync(LinkContextMenuSupport.TextScript(Outcome) +
                                          LinkContextMenuSupport.TextScript(string.Empty));
            await Task.Delay(LinkContextMenuSupport.RewriteDelayMs * 15);
            seen = await core.ExecuteScriptAsync("JSON.stringify(window.__seen)");
            text = await core.ExecuteScriptAsync("window.__qmLinkStatus.textContent");
        }, LinkContextMenuSupport.StatusRegionScript);

        Assert.Equal("\"\"", text);
        Assert.Equal(0, Count(seen, Written));
    }

    /// <summary>The handle is still owned: a look-alike element in the message is never written to.</summary>
    [StaFact]
    public void ALookAlikeRegionIsNeverWritten()
    {
        string? fake = null;
        MessageBodyFocusTests.WithWebView2("<div id='fake'></div>", async core =>
        {
            await core.ExecuteScriptAsync("window.__qmLinkStatus=document.getElementById('fake');");
            await core.ExecuteScriptAsync(LinkContextMenuSupport.TextScript(Outcome));
            await Task.Delay(LinkContextMenuSupport.RewriteDelayMs * 15);
            fake = await core.ExecuteScriptAsync("document.getElementById('fake').textContent");
        }, LinkContextMenuSupport.StatusRegionScript);
        Assert.Equal("\"\"", fake);
    }

    /// <summary>Waits until the region has held the outcome <paramref name="times"/> times (timers in an unseen page may run late).</summary>
    private static async Task WaitForAsync(Microsoft.Web.WebView2.Core.CoreWebView2 core, int times)
    {
        for (var i = 0; i < 100; i++)
        {
            if (Count(await core.ExecuteScriptAsync("JSON.stringify(window.__seen)"), Written) >= times) return;
            await Task.Delay(50);
        }
    }

    private static int Count(string? json, string text)
    {
        if (json is null) return 0;
        var needle = "\\\"" + text + "\\\"";
        var count = 0;
        for (var at = json.IndexOf(needle, StringComparison.Ordinal); at >= 0;
             at = json.IndexOf(needle, at + needle.Length, StringComparison.Ordinal))
            count++;
        return count;
    }
}

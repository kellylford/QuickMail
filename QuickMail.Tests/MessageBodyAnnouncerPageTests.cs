using System;
using System.Text.Json;
using System.Threading.Tasks;

using Microsoft.Web.WebView2.Core;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The page side of <see cref="MessageBodyAnnouncer"/>, in a real WebView2: the words are there to be spoken
/// and then gone, and are never part of the message (#1416).
/// </summary>
[Collection("WpfTests")]
public class MessageBodyAnnouncerPageTests
{
    private const string Outcome = "Marked message as unread.";

    /// <summary>Records the region's text after every change to it, in order.</summary>
    private const string Watch =
        "window.__seen=[];" +
        "new MutationObserver(function(){__seen.push(window.__qmSpoken.textContent);})" +
        ".observe(window.__qmSpoken,{childList:true,characterData:true,subtree:true});";

    [StaFact]
    public void TheSameWordsTwiceAreWrittenTwiceAndThenGone()
    {
        string? first = null, second = null;
        string[] seen = [];
        MessageBodyFocusTests.WithWebView2("<p>Body.</p>", async core =>
        {
            await core.ExecuteScriptAsync(Watch);
            first = await core.ExecuteScriptAsync(MessageBodyAnnouncer.SpeakScript(Outcome));
            await WaitForAsync(core, "__seen.length>0");
            second = await core.ExecuteScriptAsync(MessageBodyAnnouncer.SpeakScript(Outcome));
            await WaitForAsync(core, "__seen.length>3");
            seen = JsonSerializer.Deserialize<string[]>(await core.ExecuteScriptAsync("window.__seen"))!;
        }, MessageBodyAnnouncer.RegionScript);

        Assert.Equal("true", first);
        Assert.Equal("true", second);
        Assert.Equal([Outcome, "", Outcome, ""], seen);
    }

    /// <summary>While the words are in the page they are in nothing a user reads, selects or copies.</summary>
    [StaFact]
    public void TheWordsAreNotPartOfTheMessage()
    {
        string? spoken = null, selected = null, body = null;
        MessageBodyFocusTests.WithWebView2("<p>First.</p><p>Last.</p>", async core =>
        {
            await core.ExecuteScriptAsync(MessageBodyAnnouncer.SpeakScript(Outcome));
            await WaitForAsync(core, "window.__qmSpoken.textContent!==''");
            var all = JsonSerializer.Deserialize<string[]>(await core.ExecuteScriptAsync(
                "(function(){document.execCommand('selectAll');" +
                "return [window.__qmSpoken.textContent,getSelection().toString(),document.body.textContent];})()"))!;
            (spoken, selected, body) = (all[0], all[1], all[2]);
        }, MessageBodyAnnouncer.RegionScript);

        Assert.Equal(Outcome, spoken);
        Assert.Contains("First.", selected, StringComparison.Ordinal);
        Assert.Contains("Last.", selected, StringComparison.Ordinal);
        Assert.DoesNotContain("Marked", selected, StringComparison.Ordinal);
        Assert.Equal("First.Last.", body);
    }

    /// <summary>A sender's styles can't take the region out of what screen readers are given, or put it on screen.</summary>
    [StaFact]
    public void ASendersStylesDoNotReachTheRegion()
    {
        string? state = null;
        MessageBodyFocusTests.WithWebView2(
            "<style>div,[aria-live]{display:none!important;visibility:hidden!important;width:300px!important;" +
            "clip-path:none!important;user-select:text!important}</style><p>Body.</p>",
            async core => state = await core.ExecuteScriptAsync(
                "(function(){var s=getComputedStyle(window.__qmSpoken);" +
                "return [s.display,s.visibility,s.width,s.clipPath,s.userSelect].join(' ');})()"),
            MessageBodyAnnouncer.RegionScript);

        Assert.Equal("\"block visible 1px inset(50%) none\"", state);
    }

    /// <summary>
    /// An element named documentElement in the message answers to document.documentElement. The region still
    /// goes in the page's root: inside a picture it would take the words and never be spoken.
    /// </summary>
    [StaFact]
    public void AnElementNamedForTheRootDoesNotGetTheRegion()
    {
        string? clobbered = null, parent = null, written = null;
        MessageBodyFocusTests.WithWebView2("<p>Body.</p><img name=\"documentElement\" alt=\"\">", async core =>
        {
            clobbered = await core.ExecuteScriptAsync("document.documentElement.tagName");
            parent = await core.ExecuteScriptAsync("window.__qmSpoken.parentNode.tagName");
            written = await core.ExecuteScriptAsync(MessageBodyAnnouncer.SpeakScript(Outcome));
        }, MessageBodyAnnouncer.RegionScript);

        Assert.Equal("\"IMG\"", clobbered);   // or this proves nothing
        Assert.Equal("\"HTML\"", parent);
        Assert.Equal("true", written);
    }

    /// <summary>A page without the region, or with a look-alike from the message, says it took nothing.</summary>
    [StaFact]
    public void APageWithoutTheRegionSaysSo()
    {
        string? none = null, fake = null, text = null;
        MessageBodyFocusTests.WithWebView2("<div id='__qmSpoken'></div>", async core =>
        {
            fake = await core.ExecuteScriptAsync(MessageBodyAnnouncer.SpeakScript(Outcome));
            await Task.Delay(LinkContextMenuSupport.RewriteDelayMs * 5);
            text = await core.ExecuteScriptAsync("document.body.textContent");
            await core.ExecuteScriptAsync("document.getElementById('__qmSpoken').remove();");
            none = await core.ExecuteScriptAsync(MessageBodyAnnouncer.SpeakScript(Outcome));
        });

        Assert.Equal("false", fake);
        Assert.Equal("\"\"", text);
        Assert.Equal("false", none);
    }

    private static async Task WaitForAsync(CoreWebView2 core, string condition)
    {
        for (var i = 0; i < 200; i++)
        {
            if (await core.ExecuteScriptAsync("!!(" + condition + ")") == "true") return;
            await Task.Delay(20);
        }
    }
}

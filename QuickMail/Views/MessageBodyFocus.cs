using System;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace QuickMail.Views;

/// <summary>
/// The page script that puts focus inside an open message, shared by the reading pane, the message
/// window and the Markdown preview.
///
/// Two things pull against each other here, and both were heard live:
/// - Focusing the body as a <c>role="document"</c> (with or without a label) started a screen reader
///   reading on open, but with the body exposed as an object of its own, Ctrl+A, Ctrl+C copied only the
///   first paragraph (#786). The screen reader handles Ctrl+A itself in browse mode, so a page script
///   cannot repair the copy.
/// - Focusing the body with no role keeps the copy whole, but Chromium then reports focus on the page
///   itself, named by its title (the subject), in the same moment the page arrives, and whether reading
///   started was down to timing: often Tab was needed first. That is what 0.8.55 shipped.
///
/// So the body gets no role, and this script moves focus to the first element on screen that holds text:
/// a focus change to an object inside the page after it has arrived. The host's own focus step then runs
/// (<c>TabInto</c> in <c>FocusMessageBodyHost</c>) and DOM focus ends on the body, which the message
/// builders make focusable. Measured through UI Automation in a test VM, for HTML and plain-text
/// messages alike: the focused element afterwards is the body, with the first text inside it. That
/// sequence (into the page, then onto the body) is what was heard to start reading on open, and it
/// leaves focus on nothing that wraps less than the whole message, which is what Ctrl+A needs.
/// Do not make focus stay on the first text without listening to it: a focused element around one line
/// may limit a screen reader's select-all the way the document role did.
/// </summary>
public static class MessageBodyFocus
{
    /// <summary>
    /// Focuses the first element on screen that holds text, or the body when there is none (a message of
    /// pictures only). Evaluates to true once the document has focus there.
    ///
    /// Text sitting directly in the body (every plain-text message, and HTML whose sender wrote text
    /// straight into it) has no element of its own, and focusing the body is exactly what left the reader
    /// on the page title. So its first line is wrapped in a span and that is focused: one line, never the
    /// whole message, since a wrapper around everything is what cut Ctrl+A short.
    ///
    /// Passed over: text in an element that is not rendered (a <c>&lt;style&gt;</c> in the body, a
    /// hidden pre-header), invisible, inert or hidden from screen readers, and text that is only
    /// whitespace or zero-width filler. If an element still refuses focus, its changes are undone and
    /// the next text is tried.
    ///
    /// When focus is already on something inside the body (the user Tabbed to a link, then left with F6
    /// and came back) it stays there. That keeps only a place DOM focus records: moving through the
    /// message with the screen reader's own reading keys does not move it, so F6 back from there returns
    /// to the focused element, as it always has. A newly loaded message starts at its first text.
    /// </summary>
    public const string FocusScript =
        "(() => {" +
        "const body=document.body;" +
        "if(!body)return false;" +
        "window.focus();" +
        "const cur=document.activeElement;" +
        "if(cur&&cur!==body&&body.contains(cur)){cur.focus({preventScroll:true});return document.hasFocus()&&document.activeElement===cur;}" +
        @"const ws=/[\s\u200B-\u200D\u034F\u00AD\uFEFF]/;" +
        @"const blank=/^[\s\u200B-\u200D\u034F\u00AD\uFEFF]*$/;" +
        "const shown=function(p){return p.getClientRects().length>0" +
        "&&!p.closest('[inert],[aria-hidden=\"true\"]')" +
        "&&(!p.checkVisibility||p.checkVisibility({visibilityProperty:true}));};" +
        "const w=document.createTreeWalker(body,NodeFilter.SHOW_TEXT,{acceptNode:function(t){" +
        "const p=t.parentElement;" +
        "return p&&!blank.test(t.nodeValue)&&shown(p)?NodeFilter.FILTER_ACCEPT:NodeFilter.FILTER_SKIP;}});" +
        "let n,tries=0;" +
        "while((n=w.nextNode())&&tries++<50){" +
        "let el=n.parentElement,wrapped=false;" +
        "if(el===body){" +
        "let i=0;while(i<n.nodeValue.length&&ws.test(n.nodeValue[i]))i++;" +
        "if(i>0)n=n.splitText(i);" +
        @"const e=n.nodeValue.indexOf('\n');" +
        "if(e>0)n.splitText(e);" +
        "el=document.createElement('span');" +
        "n.parentNode.insertBefore(el,n);el.appendChild(n);wrapped=true;}" +
        "const added=!el.hasAttribute('tabindex')&&el.tabIndex<0;" +
        "const outline=el.style.outline;" +
        "if(added){el.setAttribute('tabindex','-1');el.style.outline='none';}" +
        "el.focus({preventScroll:true});" +
        "if(document.activeElement===el){if(added)el.__qmStep=1;return document.hasFocus();}" +
        "if(added){el.removeAttribute('tabindex');el.style.outline=outline;}" +
        "if(wrapped){el.parentNode.insertBefore(el.firstChild,el);el.remove();break;}" +
        "}" +
        "body.setAttribute('tabindex','0');" +
        "body.focus({preventScroll:true});" +
        "return document.hasFocus()&&document.activeElement===body;" +
        "})()";

    /// <summary>
    /// Run when focus goes back to a page the user was reading; see <see cref="MessageBodyWebView.ReturnFocus"/>.
    /// With focus on the body, as it is after a message opens, it goes to the first text and back to the body, the
    /// two steps that start reading on open. A link or other element that has focus keeps it, and Tab goes on from
    /// there: the browser reports that one itself.
    ///
    /// <para>Measured in a VM with NVDA and JAWS (#1408). Focus that only comes back to the body is silent with
    /// both, whichever way the host is given it. The two steps need the pause: without one, about half the returns
    /// were still silent. Taking focus off the body and putting it back, in place of the step to the first text,
    /// is heard too, but JAWS then went to the top of the message from a line of text.</para>
    ///
    /// <para>With no text to go to (a message of pictures only), focus is taken off the body and put back: there is
    /// no line of text to lose. Text that <see cref="FocusScript"/> made focusable itself, and left focus on, is only a
    /// step on the way, so focus goes on from it to the body, where Ctrl+A takes the whole message.</para>
    ///
    /// <para>If focus has gone to something else in the page during the pause, it stays there. A second return in
    /// that time does nothing, so the message is not reported twice.</para>
    ///
    /// <para>When it is done it posts the entry <see cref="ReturnScriptFor"/> gave it, if any. A second return joins the
    /// first, whose end posts the second's entry.</para>
    /// </summary>
    public const string ReturnScript =
        "(()=>{" +
        ReturnDone +
        "const b=document.body,a=document.activeElement;" +
        "const step=a&&a!==b&&a.__qmStep===1;" +
        "if(b&&b.__qmReturning)return;" +
        "if(!b||(a&&a!==b&&!step)){done();return;}" +
        "b.__qmReturning=1;" +
        "if(!step){" + FocusScript + ";if(document.activeElement===b)b.blur();}" +
        "const first=document.activeElement;" +
        "setTimeout(()=>{b.__qmReturning=0;if(document.activeElement===first)b.focus({preventScroll:true});done();},50);" +
        "})()";

    /// <summary>
    /// TRIAL: another <see cref="ReturnScript"/>, to compare in one build. As focus comes back to a page whose focus is on
    /// its body, or on text <see cref="FocusScript"/> made focusable as a step on the way there, it is taken off and not
    /// put back, and the body is no longer focusable. A link or other element keeps focus, as in ReturnScript.
    /// </summary>
    internal const string DropReturnScript =
        "(()=>{" +
        ReturnDone +
        "const b=document.body,a=document.activeElement;" +
        "if(b&&(!a||a===b||a.__qmStep===1)){if(a)a.blur();b.removeAttribute('tabindex');}" +
        "done();" +
        "})()";

    /// <summary>TRIAL: "drop" picks <see cref="DropReturnScript"/>; anything else is the usual script.</summary>
    internal const string ReturnScriptVariable = "QUICKMAIL_RETURN_SCRIPT";

    private static readonly string ReturnScriptInUse =
        Environment.GetEnvironmentVariable(ReturnScriptVariable) == "drop" ? DropReturnScript : ReturnScript;

    /// <summary>What the page posts when a return has finished, before the entry.</summary>
    private const string ReturnedPrefix = "returned:";

    private const string ReturnDone =
        "const done=()=>{const e=window.__qmEntry;window.__qmEntry=null;" +
        "if(e)window.chrome.webview.postMessage('" + ReturnedPrefix + "'+e);};";

    /// <summary>Names one entry of a request: the same request can be entered again after an interruption (#1555).</summary>
    internal static string EntryToken(int id, int attempt) => FormattableString.Invariant($"{id}.{attempt}");

    /// <summary><see cref="ReturnScript"/>, which posts <paramref name="entry"/> when it is done. The script's own result
    /// comes back before its last step has run.</summary>
    internal static string ReturnScriptFor(string? entry) => ReturnScriptFor(entry, ReturnScriptInUse);

    internal static string ReturnScriptFor(string? entry, string script) =>
        entry is null ? script
            : "window.__qmEntry=" + System.Text.Json.JsonSerializer.Serialize(entry) + ";" + script;

    /// <summary>Reads the entry from what the page posted when a return finished.</summary>
    internal static bool TryReadReturned(string? message, out string entry)
    {
        var isReturned = message?.StartsWith(ReturnedPrefix, StringComparison.Ordinal) == true;
        entry = isReturned ? message![ReturnedPrefix.Length..] : "";
        return isReturned;
    }

    /// <summary>
    /// A function expression, true when Shift+Tab should leave the message for the window's last header
    /// field rather than move within it (#1245): when there is no Tab stop before the point the browser's
    /// Shift+Tab starts from. Otherwise the browser's own Shift+Tab moves to the previous link, so
    /// Shift+Tab retraces Tab.
    ///
    /// <para>
    /// The starting point is the focused element. Measured against the browser with trusted keys
    /// (MessageBodyFocusTests): a selection moved by script does not move the browser's starting point,
    /// whether a link, the body or nothing has focus; with the body focused, or with nothing focused after
    /// a blur, the browser hands Shift+Tab to the window, so the script leaves too. Not matched: after a
    /// mouse click on text, the browser starts from the click, while the script, which cannot see where
    /// the click was, leaves for the header fields. A click is the only way that state arises.
    /// </para>
    ///
    /// <para>
    /// The Tab stops are the browser's: elements that take focus with a tabindex of 0 or more, positive
    /// tabindex first in order, then the rest in document order; disabled, inert, unrendered and invisible
    /// ones are skipped, and so is the body, which the open focus may give a tabindex. An image map's
    /// <c>area</c> has no box of its own, so it counts when its image is shown, at the image's place.
    /// Scrollers Chromium lets Tab reach (overflow auto or scroll, content to scroll, nothing focusable
    /// inside, no tabindex) count as tabindex 0. Not matched: Chromium's order inside an image map and
    /// for shadow trees, slots and iframes' contents, none of which a message body keeps. An element
    /// containing the starting point does not count as before it.
    /// </para>
    /// </summary>
    public const string ShiftTabLeavesScript =
        "(function(){" +
        "const b=document.body;if(!b)return true;" +
        "const a=document.activeElement;" +
        "const P=Node.DOCUMENT_POSITION_PRECEDING,C=Node.DOCUMENT_POSITION_CONTAINS;" +
        "const order=" + TabOrderScript + "(b);" +
        "if(!a||a===b||a===document.documentElement||!b.contains(a))return true;" +
        "const ref=a;" +
        // A starting point inside a Tab stop starts from that stop.
        "const holder=order.find(o=>o[0]===ref||o[0].contains(ref));" +
        "if(holder)return order.indexOf(holder)===0;" +
        "for(const o of order){" +
        "const p=ref.compareDocumentPosition(o[2]);" +
        "if((p&P)&&!(p&C))return false;}" +
        "return true;" +
        "})";

    /// <summary>
    /// A function expression taking the body and returning its Tab stops in the browser's order, each as
    /// [element, its tab index, the node whose place orders it]. Shared by <see cref="ShiftTabLeavesScript"/>
    /// and <see cref="FocusLastTabStopScript"/>; what counts as a stop is described on the first.
    /// </summary>
    private const string TabOrderScript =
        "(function(b){" +
        "const F=Node.DOCUMENT_POSITION_FOLLOWING;" +
        "const shown=function(el){return el.getClientRects().length>0&&!el.closest('[inert]')" +
        "&&(!el.checkVisibility||el.checkVisibility({visibilityProperty:true}));};" +
        "const focusable='a[href],area[href],button,input,select,textarea,iframe,summary," +
        "audio[controls],video[controls],[contenteditable],[tabindex]';" +
        // Each stop: [element, its tab index, the node whose place orders it].
        "const stops=[],seen=new Set();" +
        "for(const el of b.querySelectorAll(focusable)){" +
        "seen.add(el);" +
        "if(el===b||el.tabIndex<0||el.disabled||el.closest('[inert]'))continue;" +
        "if(el.tagName==='AREA'){" +
        "const m=el.closest('map'),img=m&&m.name?b.querySelector('img[usemap=\"#'+CSS.escape(m.name)+'\"]'):null;" +
        "if(img&&shown(img))stops.push([el,el.tabIndex,img]);continue;}" +
        "if(shown(el))stops.push([el,el.tabIndex,el]);}" +
        "for(const el of b.querySelectorAll('*')){" +
        "if(seen.has(el)||el.hasAttribute('tabindex'))continue;" +
        "if(el.scrollHeight<=el.clientHeight&&el.scrollWidth<=el.clientWidth)continue;" +
        "const cs=getComputedStyle(el),sc=/auto|scroll/;" +
        "if(!((sc.test(cs.overflowY)&&el.scrollHeight>el.clientHeight)||(sc.test(cs.overflowX)&&el.scrollWidth>el.clientWidth)))continue;" +
        "if(!shown(el)||el.querySelector(focusable))continue;" +
        "stops.push([el,0,el]);}" +
        "const byPlace=function(x,y){return x[2]===y[2]?0:(x[2].compareDocumentPosition(y[2])&F?-1:1);};" +
        "const pos=stops.filter(s=>s[1]>0).sort(function(x,y){return x[1]-y[1]||byPlace(x,y);});" +
        "return pos.concat(stops.filter(s=>s[1]===0).sort(byPlace));" +
        "})";

    /// <summary>
    /// Focuses the last Tab stop in the page (see <see cref="ShiftTabLeavesScript"/> for the order) and
    /// evaluates to true once it has DOM focus; false, touching nothing, when the page has no Tab stop or
    /// is still being parsed. Run before the page has system focus, it moves no screen reader: the host's
    /// programmatic focus afterwards hands the browser focus and it goes to that element, one focus change.
    /// See <see cref="MessageBodyWebView"/>, which enters a message from its end this way.
    /// </summary>
    public const string FocusLastTabStopScript =
        "(() => {" +
        "const b=document.body;" +
        "if(!b||document.readyState==='loading')return false;" +
        "const order=" + TabOrderScript + "(b);" +
        "if(!order.length)return false;" +
        "const el=order[order.length-1][0];" +
        "el.focus();" +
        "return document.activeElement===el;" +
        "})()";

    /// <summary>
    /// The Shift+Tab branch of a message window's page keydown script (#1245): relays "shift-tab", for
    /// the window to put focus on its last header field, only when <see cref="ShiftTabLeavesScript"/>
    /// says Shift+Tab leaves the page, and lets the browser move to the previous link otherwise. It used
    /// to relay every Shift+Tab, so from any link Shift+Tab left the message. Starts with "else if", to
    /// follow the script's first branch.
    /// </summary>
    public const string ShiftTabRelay =
        "else if(e.key==='Tab'&&e.shiftKey){if(" + ShiftTabLeavesScript + "()){" +
        "window.chrome.webview.postMessage('shift-tab');e.preventDefault();}}";

    /// <summary>
    /// The check that opens both scripts below (issue #959): "stale" when the document on show is not
    /// the one carrying <paramref name="renderToken"/> (see
    /// <see cref="Helpers.MessageBodyHtmlBuilder.WithRenderToken"/>), "loading" when it is but has not
    /// finished loading — or, with <paramref name="waitForLoad"/> off, has not even been parsed. The
    /// previous message's page is still on show for a moment after NavigateToString, and a page whose
    /// load event has not fired is exactly what left the reader on the title.
    /// </summary>
    private static string NotReadyCheck(string renderToken, bool waitForLoad) =>
        "const want=" + System.Text.Json.JsonSerializer.Serialize(renderToken) + ";" +
        "const root=document.documentElement;" +
        "if(!root||root.getAttribute('" + Helpers.MessageBodyHtmlBuilder.RenderTokenAttribute + "')!==want)return 'stale';" +
        (waitForLoad
            ? "if(document.readyState!=='complete')return 'loading';"
            : "if(document.readyState==='loading')return 'loading';");

    /// <summary>
    /// Evaluates to "ready" when render <paramref name="renderToken"/>'s page is on show and loaded,
    /// else "stale" or "loading" (see <see cref="NotReadyCheck"/>). Touches nothing, so it can be asked
    /// again and again while the page arrives without focus moving anywhere.
    /// </summary>
    public static string ReadinessScriptFor(string renderToken, bool waitForLoad = true) =>
        "(() => {" + NotReadyCheck(renderToken, waitForLoad) + "return 'ready';})()";

    /// <summary>
    /// <see cref="FocusScript"/> for one render (issue #959): answers "stale" or "loading", touching
    /// nothing, when the page is not ready (see <see cref="NotReadyCheck"/>); otherwise runs the shared
    /// script. Run against the previous message's page, the plain script would report focus that landed
    /// in the wrong document.
    /// </summary>
    public static string FocusScriptFor(string renderToken, bool waitForLoad = true) =>
        "(() => {" + NotReadyCheck(renderToken, waitForLoad) + "return " + FocusScript + ";})()";

    /// <summary>
    /// Focuses render <paramref name="renderToken"/>'s page once it is ready; see
    /// <see cref="Helpers.MessageOpenFocusPolicy.RunAsync"/>. The time allowed runs from now.
    /// </summary>
    /// <param name="execute">Runs a script in the window's WebView2 and returns its JSON.</param>
    internal static Task<Helpers.FocusScriptResult> FocusUntilReadyAsync(
        Dispatcher dispatcher, Func<bool> isCurrent, Action focusHost, Func<string, Task<string?>> execute,
        string renderToken, string where)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        return Helpers.MessageOpenFocusPolicy.RunAsync(
            isCurrent,
            () => dispatcher.InvokeAsync(focusHost, DispatcherPriority.Input).Task,
            waitForLoad => execute(ReadinessScriptFor(renderToken, waitForLoad)),
            waitForLoad => execute(FocusScriptFor(renderToken, waitForLoad)),
            () => clock.Elapsed,
            pause => Task.Delay(pause),
            where);
    }

    /// <summary>
    /// What the reading pane and the message window announce once focus lands: "Message body. Subject".
    /// </summary>
    public static string Label(string? subject)
    {
        if (string.IsNullOrWhiteSpace(subject))
            return "Message body";

        var trimmed = subject.Trim();
        if (trimmed.Length > 120)
            trimmed = trimmed[..120] + "...";

        return $"Message body. {trimmed}";
    }
}

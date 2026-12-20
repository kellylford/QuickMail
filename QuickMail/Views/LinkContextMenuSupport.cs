using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using QuickMail.Helpers;
using QuickMail.Services;
using QuickMail.Resources;

namespace QuickMail.Views;

/// <summary>
/// The link context menu for message-body documents — Shift+F10, the Applications key, or a
/// right-click on a link (issue #671).
///
/// <para>
/// The menu is Chromium's own, curated, rather than a WPF <c>ContextMenu</c> shown over the
/// WebView2. A WPF popup was tried first and does not work here: it opens and takes keyboard focus
/// but never enters menu mode over the WebView2's child HWND, so arrow keys go unhandled and a
/// screen reader is left with the popup's own name to announce and no item to read. The native menu
/// is a real menu with the platform's own accessibility.
/// </para>
///
/// <para>
/// This requires <c>AreDefaultContextMenusEnabled</c> to stay TRUE. That is an OBSERVED
/// requirement, not a documented one: the event is not raised with the setting off. Chromium's own
/// items never reach the user — the collection is cleared before ours are added — so Save as,
/// Inspect and Open link in new window are gone by construction rather
/// than by the setting. If a runtime update ever changed that, the failure would be silent, which
/// is why <c>LinkContextMenuTests</c> pins the setting on both surfaces.
/// </para>
///
/// <para>
/// A gesture that is not on an allow-listed link produces no menu at all, which is how body text
/// behaved before this feature and what issue #672 settled on. The event card's <c>quickmail:</c>
/// RSVP anchors are excluded by the same gate.
/// </para>
/// </summary>
public static class LinkContextMenuSupport
{
    /// <summary>
    /// Wires the link menu to a message-body WebView2. Call once per surface, after
    /// <c>EnsureCoreWebView2Async</c>. The returned state lets the host tell an Escape that
    /// dismisses this menu from one that means "close the message".
    /// </summary>
    /// <param name="composeTo">
    /// Opens QuickMail's own compose window for a <c>mailto:</c> link. Both Open and New Message to
    /// This Address use it: an email link is never handed to the mail program Windows has
    /// registered, which would take every field the sender wrote into it (see <see cref="MailtoLink"/>).
    /// </param>
    public static LinkMenuState Attach(CoreWebView2 core, CoreWebView2Environment environment,
                                       IClipboardService clipboard, Action<string> reportFailure,
                                       Func<MailtoRequest, string?, bool> composeTo)
    {
        ArgumentNullException.ThrowIfNull(core);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(clipboard);
        ArgumentNullException.ThrowIfNull(reportFailure);
        ArgumentNullException.ThrowIfNull(composeTo);

        var state = new LinkMenuState();
        // A page committing while an email link's menu waits for its token: the answer may then be
        // the new page's, naming the wrong message (#1196 review).
        core.ContentLoading += (_, _) => state.PageCommitted();

        core.ContextMenuRequested += async (_, args) =>
        {
            // An async void handler: nothing it throws may leave it, or the app goes down. After the
            // wait for the page, the WebView2 may be gone (the window closed), and touching args
            // then throws; so every step, the clean-up included, is wrapped (#1196 review).
            CoreWebView2Deferral? deferral = null;
            try
            {
                // Cleared FIRST, so any failure reading this untrusted-content state ends with an
                // empty handled menu rather than falling through to Chromium's default one — the
                // fail-closed posture the HTML sanitizer follows.
                args.MenuItems.Clear();

                var link = LinkOf(args.ContextMenuTarget);
                if (link is null)
                {
                    args.Handled = true;
                    return;
                }

                LogService.Debug($"LinkContextMenu: menu for a {SchemeOf(link.Href)} link");

                // WebView2 raises the menu itself, not the page, so on an email link the page is asked
                // for its render token (which message the link is in), and the menu is held until it
                // answers: asked later, the answer could come from the next message's page, or not
                // have come at all when an item is chosen (#1196 review). Only email links use it.
                string? token = null;
                if (NeedsPageToken(link))
                {
                    // Pending while it waits: no menu exists yet, so an Escape reaches the page, which
                    // relays it to the window. The window asks TryCancelPending first, so that Escape
                    // cancels this menu rather than closing the message under it (#1196 review).
                    var (outcome, answer) = await WaitForPageAsync(state,
                        () => deferral = args.GetDeferral(), () => PageTokenAsync(core));
                    token = answer;
                    if (!ShowsMenu(outcome))
                    {
                        // Escape cancelled it, or the page it opened on was replaced meanwhile and
                        // the link is no longer on screen: no menu at all, and no claim left behind.
                        LogService.Debug($"LinkContextMenu: menu dropped ({outcome})");
                        args.Handled = true;
                        return;
                    }
                }
                var context = new MenuContext(clipboard, reportFailure, request => composeTo(request, token));

                foreach (var entry in ItemsFor(link))
                    args.MenuItems.Add(Item(environment, state, entry.Label,
                        () => entry.Run(context)));

                // Taken only once every item exists. Set before the build, a throw from
                // CreateContextMenuItem would leave a claim standing with no menu to explain it,
                // and the next Escape anywhere would be swallowed.
                state.MenuShown();
            }
            catch (Exception ex)
            {
                LogService.Log("LinkContextMenu: building the menu failed", ex);
                state.Released();
                try
                {
                    args.MenuItems.Clear();
                    args.Handled = true;
                }
                catch (Exception closed) { LogService.Log("LinkContextMenu: clearing the menu failed", closed); }
            }
            finally
            {
                try { deferral?.Complete(); }
                catch (Exception closed) { LogService.Log("LinkContextMenu: releasing the held menu failed", closed); }
            }
        };

        return state;
    }

    /// <summary>How a link menu's wait for its page ended.</summary>
    public enum PendingOutcome
    {
        /// <summary>Nothing changed: show the menu with the page's answer.</summary>
        Show,
        /// <summary>An Escape cancelled it.</summary>
        Cancelled,
        /// <summary>A page committed meanwhile: the link may be gone, and the answer may be the new page's.</summary>
        PageChanged,
    }

    /// <summary>
    /// The steps of a link menu's wait for its page: hold the menu (<paramref name="holdMenu"/>, WebView2's
    /// deferral), register it as waiting, ask the page, and unregister it however that ends. Held
    /// before it is registered: if holding fails (the window closing), nothing is left registered. A
    /// menu left waiting forever took every later Escape relayed from the page as "cancel the menu",
    /// so the message would not close (#1196 review).
    /// </summary>
    internal static async Task<(PendingOutcome Outcome, string? Token)> WaitForPageAsync(
        LinkMenuState state, Action holdMenu, Func<Task<string?>> askThePage)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(holdMenu);
        ArgumentNullException.ThrowIfNull(askThePage);

        holdMenu();
        var waiting = state.Pending();
        string? token;
        PendingOutcome outcome;
        try { token = await askThePage(); }
        finally { outcome = state.EndPending(waiting); }
        return (outcome, token);
    }

    /// <summary>
    /// Whether a menu whose wait ended with <paramref name="outcome"/> is shown. Only when nothing
    /// changed: a page change drops it as Escape does. Shown anyway, it stood over a page the link
    /// was no longer in, and its Escape claim, set after the host had released claims for the new
    /// page, could swallow a later, unrelated Escape (#1196 review).
    /// </summary>
    public static bool ShowsMenu(PendingOutcome outcome) => outcome == PendingOutcome.Show;

    /// <summary>
    /// Asks the page for its render token: the value of the attribute on its &lt;html&gt; tag, reached
    /// through the built-ins on the prototypes, which markup cannot take over the way it can
    /// <c>document.documentElement</c> (named access; see <see cref="LinkActivationGate.ReportActivationsScript"/>).
    /// The page runs no script, so the prototypes are as the browser made them.
    /// </summary>
    public const string RenderTokenScript = "(" + MessageBodyHtmlBuilder.ReadRenderTokenFunction + ")()";

    /// <summary>
    /// The token in what <see cref="RenderTokenScript"/> returns through ExecuteScriptAsync (JSON), or
    /// null: only a token as QuickMail writes one, digits, counts.
    /// </summary>
    public static string? ReadRenderToken(string? json)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try
        {
            var token = JsonSerializer.Deserialize<string?>(json);
            return token is not null && MessageBodyHtmlBuilder.IsRenderToken(token) ? token : null;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>Whether a menu on <paramref name="link"/> needs the page's render token: only an email link uses it.</summary>
    public static bool NeedsPageToken(Link link)
    {
        ArgumentNullException.ThrowIfNull(link);
        return MailtoLink.IsMailto(link.Href);
    }

    /// <summary>Longest the menu is held for the page to say which render it is.</summary>
    public static readonly TimeSpan PageTokenWait = TimeSpan.FromSeconds(2);

    /// <summary>
    /// The page's render token, or null if it has none, does not answer within
    /// <see cref="PageTokenWait"/>, or the script fails. Null means an email link in the menu has no
    /// message, and says it could not open, rather than being sent from some other account.
    /// </summary>
    internal static async Task<string?> PageTokenAsync(CoreWebView2 core)
    {
        try { return ReadRenderToken(await core.ExecuteScriptAsync(RenderTokenScript).WaitAsync(PageTokenWait)); }
        catch (TimeoutException)
        {
            LogService.Log("LinkContextMenu: the page did not say which render it is in time");
            return null;
        }
        catch (Exception ex)
        {
            LogService.Log("LinkContextMenu: asking the page for its render token failed", ex);
            return null;
        }
    }

    /// <summary>One entry in the menu: what it is called and what choosing it does.</summary>
    /// <summary>
    /// What a menu item needs to do its work. A record rather than two positional
    /// <c>Action&lt;string&gt;</c> parameters: those are the same type, so swapping them compiled, passed
    /// every test, and would have made a failed copy open a compose window addressed to
    /// "Could not copy the link address."
    /// </summary>
    /// <param name="OpenExternal">
    /// Hands a non-email link to Windows. Null means <see cref="ExternalUriPolicy.TryOpenExternal"/>;
    /// tests pass their own so that running Open never starts a browser.
    /// </param>
    public sealed record MenuContext(
        IClipboardService Clipboard,
        Action<string> Report,
        Func<MailtoRequest, bool> ComposeTo,
        Func<string, bool>? OpenExternal = null);

    /// <summary>One entry in the menu: what it is called and what choosing it does.</summary>
    public sealed record MenuEntry(string Label, Action<MenuContext> Run);

    /// <summary>
    /// The menu for a link, in order. A pure function so the labels, the order, and which items a
    /// given link gets are all testable — three documents make promises about exactly that, and
    /// nothing held them while this lived inside the event handler.
    ///
    /// <para>
    /// <b>New Message to This Address</b> is LAST rather than second so the earlier items keep fixed
    /// positions on every link: Copy Address is item 2 whatever the link is, and the one item that
    /// moves the user out of the message is the one furthest from a mis-press.
    /// </para>
    /// </summary>
    public static IReadOnlyList<MenuEntry> ItemsFor(Link link)
    {
        ArgumentNullException.ThrowIfNull(link);

        var items = new List<MenuEntry>
        {
            new(Strings.LinkMenu_Open, ctx =>
                // Exactly what pressing Enter on the link does, report included: an email link opens
                // QuickMail's compose window, anything else goes to Windows, a failure says "Could not
                // open the link." and a success reports empty so a retry retires the earlier notice.
                MailtoLink.Activate(link.Href, ctx.ComposeTo, ctx.OpenExternal ?? ExternalUriPolicy.TryOpenExternal, ctx.Report)),
            new(Strings.LinkMenu_CopyAddress, ctx => Copy(ctx, CopiedAddress(link.Href), Strings.LinkMenu_CouldNotCopyAddress)),
        };

        if (HasDistinctText(link))
            items.Add(new(Strings.LinkMenu_CopyText, ctx => Copy(ctx, link.Text, Strings.LinkMenu_CouldNotCopyText)));

        if (MailtoRecipient(link.Href) is { } recipient)
            // Only the address, as the item's name says; Open takes the subject too.
            items.Add(new(Strings.LinkMenu_NewMessageToAddress, ctx =>
                MailtoLink.Report(ctx.ComposeTo(new MailtoRequest(recipient, null)), ctx.Report)));

        return items;
    }

    /// <summary>A link under the context-menu gesture: its destination and its display text.</summary>
    public sealed record Link(string Href, string Text);

    /// <summary>Adapter over the SDK type, which cannot be constructed in a test.</summary>
    public static Link? LinkOf(CoreWebView2ContextMenuTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return LinkFor(target.HasLinkUri, target.LinkUri, target.HasLinkText, target.LinkText);
    }

    /// <summary>
    /// The allow-listed link under the gesture, or null when there is none. The scheme is gated by
    /// <see cref="ExternalUriPolicy"/> because the href comes from untrusted message content — the
    /// same gate that governs activating a link. Kept a pure function so the decision can be
    /// unit-tested, as <see cref="ContextMenuFocusPolicy"/> is and for the same reason.
    /// </summary>
    public static Link? LinkFor(bool hasLinkUri, string? linkUri, bool hasLinkText, string? linkText)
    {
        if (!hasLinkUri) return null;
        // Offered on any link that one of the two paths opens: the allow-list's, or MailtoLink's for
        // an email link the allow-list cannot parse (several addresses, an encoded @), which Enter
        // opens; with no menu, it had no Open, Copy Address or New Message to This Address (#1196).
        if (!ExternalUriPolicy.IsAllowed(linkUri) && !MailtoLink.IsMailto(linkUri)) return null;

        return new Link(linkUri!, Collapse(hasLinkText ? linkText : null));
    }

    /// <summary>
    /// The recipients in a <c>mailto:</c> link's address part, before the "?", without any to=
    /// field's: what New Message to This Address writes to. Null for any other scheme or an unusable
    /// address. See <see cref="MailtoLink.AddressPartOf"/>.
    /// </summary>
    public static string? MailtoRecipient(string? href) => MailtoLink.AddressPartOf(href);

    /// <summary>
    /// What Copy Address copies (#1241). On an email link, everyone Open would write to, to= fields
    /// included, so the copy shows where the link really goes, as browsers' Copy email address does;
    /// its subject, cc, bcc and body aren't addresses. A web link, or an email link that can't be
    /// read, copies the link as it is.
    /// </summary>
    public static string CopiedAddress(string href) => MailtoLink.Parse(href)?.Address ?? href;

    /// <summary>
    /// True when the link's display text is worth offering separately from its destination. An
    /// auto-linked plain-text URL displays its own address, and two items that copy the same string
    /// are noise to read past rather than a second choice.
    /// </summary>
    public static bool HasDistinctText(Link link)
    {
        ArgumentNullException.ThrowIfNull(link);
        if (string.IsNullOrWhiteSpace(link.Text)) return false;
        if (string.Equals(link.Text, link.Href, StringComparison.OrdinalIgnoreCase)) return false;

        // "user@example.com" displayed for "mailto:user@example.com" is the same string twice.
        if (string.Equals("mailto:" + link.Text, link.Href, StringComparison.OrdinalIgnoreCase)) return false;

        // Nor when Copy Address would copy the text already: "jane@x.com" shown for
        // "mailto:jane@x.com?subject=Hi" (#1241).
        return !string.Equals(link.Text, CopiedAddress(link.Href), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Whitespace-collapsed display text; wrapped link text arrives carrying newlines.</summary>
    internal static string Collapse(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? string.Empty
            : string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>The scheme alone, for logging — never the URL, which carries tracking parameters.</summary>
    internal static string SchemeOf(string href) =>
        Uri.TryCreate(href, UriKind.Absolute, out var uri) ? uri.Scheme : "unknown";

    /// <summary>
    /// Creates the live region a copy failure is written into, on every document, as soon as the
    /// body exists. Appended to each surface's document-created script.
    ///
    /// <para>
    /// Created here rather than at write time because a live region that is inserted and made live
    /// in the same pass as its text is not reliably announced — the invite card's region (issue
    /// #329) is rendered empty into the document for the same reason. <c>aria-live</c> is set HERE
    /// too, so by the time any text is written the element has been a live region since load.
    /// </para>
    ///
    /// <para>
    /// What protects the handle is the explicit <c>window.__qmLinkStatus = d</c> assignment, NOT the
    /// sanitizer's CSP. Every element with an id becomes a property of <c>window</c> by HTML's named
    /// access rules, with no script involved — so a message carrying
    /// <c>&lt;div id="__qmLinkStatus" hidden&gt;</c> would otherwise be handed the write, and a hidden
    /// element is out of the accessibility tree, where <c>aria-live</c> announces nothing. An own
    /// data property shadows named access and cannot be re-clobbered by markup inserted later. The
    /// <c>__qmOwned</c> expando is the belt to that braces: message HTML can create an element, but
    /// not a JavaScript property on one, so a write can tell our region from a look-alike even if
    /// this script never ran.
    /// </para>
    ///
    /// <para>
    /// An earlier version looked the region up by element id, and the version after it trusted the
    /// <c>window</c> property without owning it. Both were the same defect wearing a different name.
    /// </para>
    /// </summary>
    public const string StatusRegionScript =
        // Every DOM primitive this needs is captured HERE, at document-created, before any sender
        // markup is parsed — and then only the captures are used.
        //
        // HTML named access lets an element claim a property of document: <object
        // name="createElement"> or <form name="getElementsByTagName"> replaces the function. The
        // sanitizer removes both today (form tags always, kept content and all), but name is not
        // stripped, and any named element that ever gets past it could do the same. Calling one later throws, before the ownership assignment, and every
        // failure report after that is silently dropped — the exact outcome this region exists to
        // prevent. Capturing createElement but then reading getElementsByTagName off the live
        // document only moved the hole, which is how the second version of this shipped.
        //
        // The inline display/visibility/content-visibility are !important against a sender
        // stylesheet: [aria-live]{display:none} would take this region out of the accessibility
        // tree, and content-visibility:hidden does the same thing by a different name. An inline
        // !important beats an author !important. (The tokenizer/regex asymmetry that let such a
        // stylesheet through at all — "</style >" closing an element the sanitizer's literal
        // "</style>" rule did not match — is fixed in MessageBodyHtmlBuilder.EndTag; this stays
        // because the region must survive whatever else gets past that pass.)
        "(function(){" +
        "var C=document.createElement.bind(document);" +
        "var G=document.getElementsByTagName.bind(document);" +
        "var A=Node.prototype.appendChild;var D=document;" +
        "D.addEventListener('DOMContentLoaded',function(){try{" +
        "var b=G('body')[0];if(!b)return;" +
        "var d=C('div');" +
        "d.setAttribute('aria-live','assertive');d.setAttribute('aria-atomic','true');" +
        "d.style.cssText='margin-top:12px;font-weight:600;'+" +
        "'display:block !important;visibility:visible !important;'+" +
        "'content-visibility:visible !important';" +
        "d.__qmOwned=1;A.call(b,d);window.__qmLinkStatus=d;" +
        "}catch(e){window.__qmLinkStatusError=String(e);}});})();";

    /// <summary>
    /// Reports a copy FAILURE into that region. There is no success message by design: choosing a
    /// menu item is expected to do what it says, and announcing that it did is noise on every use to
    /// cover the rare case.
    ///
    /// <para>
    /// The TEXT is always written — it is content in the document, the same way status-bar text
    /// is content, and it stays there to be found. Whether the region is LIVE, and so spoken
    /// without being sought, follows the user's AnnounceResults preference like every other
    /// action outcome. Nothing here overrides a setting.
    /// </para>
    ///
    /// The text names QuickMail because the region sits after the sender's content: an unattributed
    /// line at the end of a message reads as something the sender wrote.
    /// </summary>
    /// <summary>
    /// Sets or removes the region's <c>aria-live</c>, following the user's AnnounceResults
    /// preference. Run as its OWN step, before the text: a region made live in the same pass as its
    /// content is not reliably announced, which is the whole reason the region is created at load
    /// rather than on demand.
    ///
    /// Do not expect the write to be SPOKEN in practice. It lands just as the native menu is
    /// dismissing, while the screen reader is announcing its way back into the document ("leaving
    /// menus", the document title, then the focused link), and it is passed over inside that
    /// sequence. Verified by hand; the same region announces reliably when the document is otherwise
    /// still, which is why the invite card's status (issue #329) works. Delaying the write to clear
    /// the sequence was tried and rejected: its length depends on the reader's own verbosity
    /// settings, so any delay is a guess that will sometimes lose. The line is therefore written to
    /// be FOUND — at the end of the message, and in the status bar where the host has one — and
    /// aria-live is kept only because it costs nothing where a platform does deliver it.
    /// </summary>
    public static string LiveScript(bool live) =>
        "(function(){var s=window.__qmLinkStatus;" +
        "if(!s||!s.isConnected||s.__qmOwned!==1)return;" +
        (live
            ? "s.setAttribute('aria-live','assertive');"
            : "s.removeAttribute('aria-live');") +
        "})();";

    /// <summary>
    /// Writes an outcome into the region. Empty text means the action succeeded and retires any
    /// notice an earlier failure left — success itself says nothing, because choosing a menu item
    /// is expected to do what it says.
    ///
    /// The text names QuickMail because the region sits after the sender's content: an
    /// unattributed line at the end of a message reads as something the sender wrote.
    ///
    /// <para>
    /// The region is emptied first and the text written <see cref="RewriteDelayMs"/> later, so the same
    /// outcome twice in a row ("Could not open the link." on a second Enter) is a change a live region
    /// reports. Assigning a region's textContent the string it already holds only swaps in an identical
    /// text node: the region's content never changes, and the second report was silent (0.8.81 build 4
    /// acceptance). The pause lets the
    /// accessibility tree see the region empty before the text returns; a clear in the same frame as the
    /// write would be merged away. A later write, or a clear, cancels a write still waiting.
    /// </para>
    /// </summary>
    public static string TextScript(string text) =>
        "(function(){var s=window.__qmLinkStatus;" +
        "if(!s||!s.isConnected||s.__qmOwned!==1)return;" +
        "clearTimeout(s.__qmPending);s.__qmPending=0;" +
        "s.textContent='';" +
        (text.Length == 0
            ? ""
            : "s.__qmPending=setTimeout(function(){s.__qmPending=0;" +
              "if(s.isConnected)s.textContent=" + JsonSerializer.Serialize(StringsHelper.Format(Strings.LinkMenu_StatusLine, text)) + ";}," +
              RewriteDelayMs.ToString(System.Globalization.CultureInfo.InvariantCulture) + ");") +
        "})();";

    /// <summary>How long <see cref="TextScript"/> leaves the region empty before writing an outcome.</summary>
    internal const int RewriteDelayMs = 100;

    /// <summary>
    /// Copies, and reports only a failure. Success is deliberately silent: choosing a menu item is
    /// expected to do what it says, and confirming it every time is noise to cover the rare case.
    ///
    /// A success does clear any earlier failure, though — it writes empty text rather than a
    /// confirmation. Without that, a copy that failed and then succeeded on retry would leave the
    /// message ending in "Could not copy…", the only statement about the copy anywhere and no longer
    /// true. Silence has no other way to retract.
    /// </summary>
    /// <summary>
    /// Copies, and reports only a failure. Success is deliberately silent: choosing a menu item is
    /// expected to do what it says, and confirming it every time is noise to cover the rare case.
    ///
    /// A success does report EMPTY text, which retires any notice an earlier failure left. Without
    /// that, a copy that failed and then succeeded on retry would leave the message ending in
    /// "Could not copy…" — the only statement about the copy anywhere, and no longer true. Silence
    /// has no other way to retract.
    /// </summary>
    private static void Copy(MenuContext ctx, string text, string failure)
    {
        ctx.Report(ctx.Clipboard.SetText(text) ? string.Empty : failure);
    }

    private static CoreWebView2ContextMenuItem Item(CoreWebView2Environment environment,
                                                    LinkMenuState state,
                                                    string label, Action onSelected)
    {
        var item = environment.CreateContextMenuItem(label, null,
                                                     CoreWebView2ContextMenuItemKind.Command);
        item.CustomItemSelected += (_, _) =>
        {
            // The menu is gone once an item is chosen, so it has no claim on the next Escape.
            state.Released();
            onSelected();
        };
        return item;
    }

    /// <summary>One link menu waiting for its page: the page commits counted when it opened, and whether Escape cancelled it.</summary>
    public sealed class PendingMenu
    {
        internal PendingMenu(int commitsWhenOpened) => CommitsWhenOpened = commitsWhenOpened;

        internal int CommitsWhenOpened { get; }

        internal bool Cancelled { get; set; }
    }

    /// <summary>
    /// Whether a link menu is up, so the Escape that dismisses it is not also read as "close the
    /// message".
    ///
    /// <para>
    /// WebView2 raises no "menu closed" event, so the claim is one-shot: taken when a menu is shown,
    /// released by an Escape or by activating an item. It must also be released whenever the thing
    /// the menu belonged to goes away — a new message rendering, the pane closing — or a menu
    /// dismissed some other way (a click elsewhere) leaves a claim that outlives the message and
    /// swallows an Escape pressed much later, from anywhere in the window, with nothing to connect
    /// it to a link. That is the same staleness class <see cref="ContextMenuFocusPolicy"/> had to
    /// close, and the hosts call <see cref="Released"/> on those transitions for the same reason.
    /// </para>
    /// </summary>
    public sealed class LinkMenuState
    {
        private bool _shown;
        private int _commits;
        private readonly List<PendingMenu> _waiting = [];

        internal void MenuShown() => _shown = true;

        /// <summary>
        /// A menu is waiting for its page to say which render it is; none is shown yet. Each waiting
        /// menu has its own ticket: two can wait at once (Shift+F10 pressed again before the first
        /// page answered), and one shared flag let the second overwrite the first (#1196 review).
        /// </summary>
        internal PendingMenu Pending()
        {
            var menu = new PendingMenu(_commits);
            _waiting.Add(menu);
            return menu;
        }

        /// <summary>A new page has committed in the WebView2.</summary>
        internal void PageCommitted() => _commits++;

        /// <summary>
        /// Called by the host for an Escape relayed from the page: true when a menu was still waiting,
        /// which this cancels, so the Escape must not also close the message. A claim left by a menu
        /// already shown is not a pending menu, and is not taken here: that would swallow a later
        /// Escape in the page after a mouse dismissal.
        /// </summary>
        public bool TryCancelPending()
        {
            if (_waiting.Count == 0) return false;
            foreach (var menu in _waiting) menu.Cancelled = true;
            _waiting.Clear();
            return true;
        }

        /// <summary>The wait for <paramref name="menu"/> is over: how it ended.</summary>
        internal PendingOutcome EndPending(PendingMenu menu)
        {
            ArgumentNullException.ThrowIfNull(menu);
            _waiting.Remove(menu);
            if (menu.Cancelled) return PendingOutcome.Cancelled;
            return _commits != menu.CommitsWhenOpened ? PendingOutcome.PageChanged : PendingOutcome.Show;
        }

        /// <summary>Drops any outstanding claim. Safe to call when there is none.</summary>
        public void Released() => _shown = false;

        /// <summary>
        /// True when this Escape belongs to a link menu being dismissed, and should not also act on
        /// the message behind it. Consumes the claim.
        /// </summary>
        public bool TryConsumeEscape()
        {
            var claimed = _shown;
            _shown = false;
            return claimed;
        }
    }
}

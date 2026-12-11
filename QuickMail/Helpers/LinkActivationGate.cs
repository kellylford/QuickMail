using System;

namespace QuickMail.Helpers;

/// <summary>
/// Decides whether a navigation out of a message body is one the user asked for (#728 security
/// review). A navigation is let through only when it matches a link the user just activated — a
/// click, or Enter on a focused link, reported by the host script as it happens.
/// <para>WebView2's <c>IsUserInitiated</c> is not enough on its own: the engine counts any keypress or
/// click inside the page as "user activity" for several seconds, and a meta refresh that fires in
/// that window reports itself as user-initiated. Reading a message with the arrow keys was enough.
/// A refresh cannot, though, make the page report a link activation — the page runs no script — so
/// matching the two closes that gap.</para>
/// <para>The two signals arrive separately and in no guaranteed order, so whichever comes second
/// completes the pair: a navigation with no activation yet waits briefly for one, and an activation
/// with no navigation yet waits for its navigation. Unmatched, either expires and nothing opens.</para>
/// </summary>
public sealed class LinkActivationGate
{
    /// <summary>
    /// Host script (injected with AddScriptToExecuteOnDocumentCreated, so the page's CSP does not
    /// apply to it) that reports each link the user activates: a click — which is also what Enter on a
    /// focused link, and a screen reader's default action, dispatch — or a middle click.
    /// <para>No isTrusted filter, deliberately. The page runs no script (the CSP forbids it), so it
    /// cannot dispatch a click of its own, and a filter would only add the risk that some assistive
    /// technology's way of activating a link arrives as an untrusted event and stops opening links.</para>
    /// <para>Each report carries the page's render token, written on QuickMail's own &lt;html&gt; tag
    /// (<see cref="MessageBodyHtmlBuilder.WithRenderToken"/>), so the host knows which message's page
    /// the link was in: an email link's new message is sent from that message's account (#1196).
    /// The format is <c>activate:</c>, the token (digits, or nothing), "|", then the link.</para>
    /// <para>The root element, its attribute and <c>closest</c> are reached through the built-ins on the
    /// prototypes, taken when the document is created, before any of the message has been parsed.
    /// Markup can take over a property of <c>document</c> by giving an element that name (named
    /// access): with <c>&lt;img name="documentElement" data-qm-render="1"&gt;</c>, which the sanitizer
    /// lets through, <c>document.documentElement</c> would hand the script the sender's token, and a
    /// link would be answered from another message's account (#1196 review).</para>
    /// </summary>
    public const string ReportActivationsScript =
        "(function(){" +
        "var root=Object.getOwnPropertyDescriptor(Document.prototype,'documentElement').get," +
        "attr=Element.prototype.getAttribute,near=Element.prototype.closest;" +
        "function r(e){var t=e.target;" +
        "var a=t&&t.nodeType===1?near.call(t,'a[href]'):null;" +
        "if(a){var h=root.call(document);" +
        "var k=(h&&attr.call(h,'" + MessageBodyHtmlBuilder.RenderTokenAttribute + "'))||'';" +
        "window.chrome.webview.postMessage('activate:'+k+'|'+a.href);}}" +
        "document.addEventListener('click',r,true);document.addEventListener('auxclick',r,true);})();";

    /// <summary>The web message the script sends, before the page's token and the link's address.</summary>
    public const string ActivationMessagePrefix = "activate:";

    /// <summary>
    /// Reads a web message from <see cref="ReportActivationsScript"/>: false if it is not one, else
    /// the link and the render token of its page (null if the page had none). Only digits before the
    /// first "|" are a token, so a report with none keeps a "|" in its link as part of the link.
    /// </summary>
    public static bool TryReadActivation(string? message, out string href, out string? token)
    {
        href = string.Empty;
        token = null;
        if (message is null || !message.StartsWith(ActivationMessagePrefix, StringComparison.Ordinal)) return false;

        var rest = message[ActivationMessagePrefix.Length..];
        var bar = rest.IndexOf('|');
        if (bar >= 0 && IsToken(rest.AsSpan(0, bar)))
        {
            token = bar == 0 ? null : rest[..bar];
            href = rest[(bar + 1)..];
        }
        else
        {
            href = rest;
        }
        return true;

        static bool IsToken(ReadOnlySpan<char> text)
        {
            foreach (var c in text)
                if (!char.IsAsciiDigit(c)) return false;
            return true;
        }
    }

    /// <summary>How far apart the activation and its navigation may arrive and still pair up.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(2);

    private readonly Func<DateTime> _now;
    private (string Uri, DateTime At, string? Token)? _activated;
    private (string Uri, DateTime At, Action<string?> Open)? _pending;

    public LinkActivationGate(Func<DateTime>? now = null) => _now = now ?? (() => DateTime.UtcNow);

    /// <summary>
    /// The host script reported that the user activated a link to <paramref name="href"/>, in the page
    /// with render token <paramref name="token"/>.
    /// </summary>
    public void NoteActivated(string href, string? token = null)
    {
        var now = _now();
        if (_pending is { } p && now - p.At <= Window && Same(p.Uri, href))
        {
            _pending = null;
            _activated = null;
            p.Open(token);
            return;
        }
        _activated = (href, now, token);
    }

    /// <summary>
    /// A navigation to <paramref name="uri"/> is starting. Runs <paramref name="open"/> now if it
    /// matches a fresh activation, or holds it for one that may still be on its way. It is given the
    /// render token of the page the link was activated in (null if the page had none).
    /// </summary>
    public void Request(string uri, Action<string?> open)
    {
        var now = _now();
        if (_activated is { } a && now - a.At <= Window && Same(a.Uri, uri))
        {
            _activated = null;
            open(a.Token);
            return;
        }
        _pending = (uri, now, open);
    }

    /// <summary>
    /// Whether two URLs name the same place: compared in the form the engine normalizes them to, so
    /// the page's resolved <c>href</c> and the navigation's URI agree however the sender wrote it.
    /// </summary>
    internal static bool Same(string a, string b)
    {
        if (string.Equals(a, b, StringComparison.Ordinal)) return true;
        return Uri.TryCreate(a, UriKind.Absolute, out var ua)
            && Uri.TryCreate(b, UriKind.Absolute, out var ub)
            && string.Equals(ua.AbsoluteUri, ub.AbsoluteUri, StringComparison.Ordinal);
    }
}

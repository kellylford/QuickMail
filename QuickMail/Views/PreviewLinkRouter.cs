using System;
using QuickMail.Helpers;

namespace QuickMail.Views;

/// <summary>What the Markdown preview does with a link (issue #1225).</summary>
public enum PreviewLinkKind
{
    /// <summary>The preview's own document load (about:, data:): let it through.</summary>
    Own,
    /// <summary>An email link with a usable address: open QuickMail's own new message to it.</summary>
    Email,
    /// <summary>An http or https link: open it in the default browser.</summary>
    External,
    /// <summary>Anything else, including an email link with no usable address: open nothing.</summary>
    Refused,
}

/// <param name="Request">
/// For <see cref="PreviewLinkKind.Email"/>, what the new message takes from the link: its recipients
/// and subject, read by <see cref="MailtoLink.Parse"/>. Otherwise null.
/// </param>
public readonly record struct PreviewLink(PreviewLinkKind Kind, MailtoRequest? Request = null);

/// <summary>
/// Decides what an activated link in the Markdown preview does. The preview can show content the
/// user did not write: a reply or forward quotes the original message, links included. So an email
/// link is never handed to Windows, which would pass its cc, bcc, body and attach fields to the
/// registered mail program. It opens QuickMail's own new message with what Enter on the same link
/// gives in the reading pane (<see cref="MailtoLink.Parse"/>): its recipients, to= fields included,
/// and its subject, cleaned to one short line. Both show in the new message before anything is sent,
/// and nothing else the link asks for is carried. Kept a pure function so the decision can be
/// unit-tested.
/// </summary>
public static class PreviewLinkRouter
{
    public static PreviewLink Route(string? uri)
    {
        if (string.IsNullOrEmpty(uri) ||
            uri.StartsWith("about:", StringComparison.OrdinalIgnoreCase) ||
            uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            return new(PreviewLinkKind.Own);

        // An email link is decided before the allow-list, and by MailtoLink, as the reading pane
        // decides it: System.Uri, which the allow-list parses with, refuses a link with several
        // addresses, an encoded @ or a display name, which the reading pane opens (#1196). IsMailto
        // reads the scheme as Uri does as well, so a link that only looks like something else at its
        // first characters (" mailto:…") is still an email link and can never reach the shell.
        if (MailtoLink.IsMailto(uri))
        {
            // What activating it in the reading pane gives: recipients (to= fields included) and subject.
            return MailtoLink.Parse(uri) is { } request
                ? new(PreviewLinkKind.Email, request)
                : new(PreviewLinkKind.Refused);
        }

        if (!ExternalUriPolicy.IsAllowed(uri)) return new(PreviewLinkKind.Refused);
        return new(PreviewLinkKind.External);
    }

    /// <summary>
    /// Carries out a routed link: an email link only ever goes to <paramref name="compose"/>, a web
    /// link only ever to <paramref name="openExternal"/>, and nothing else goes anywhere. Returns
    /// whether something opened, so the caller can say when nothing did.
    /// </summary>
    public static bool Open(PreviewLink link, string? uri,
        Func<MailtoRequest, bool>? compose, Func<string?, bool> openExternal) => link.Kind switch
    {
        PreviewLinkKind.Email    => link.Request is { } request && (compose?.Invoke(request) ?? false),
        PreviewLinkKind.External => openExternal(uri),
        _                        => false,
    };
}

using System;
using Microsoft.Web.WebView2.Core;

namespace QuickMail.Helpers;

/// <summary>What the check for the Microsoft Edge WebView2 Runtime found (#1213).</summary>
public enum WebView2RuntimeState
{
    /// <summary>A runtime is installed; <see cref="WebView2RuntimeStatus.Version"/> says which.</summary>
    Available,

    /// <summary>No runtime is installed. QuickMail cannot show a message without one.</summary>
    Missing,

    /// <summary>
    /// The check itself failed for some other reason (the loader could not be extracted, say). That
    /// says nothing about whether a runtime is there, so it must not stop QuickMail starting.
    /// </summary>
    Unknown,
}

/// <summary>The result of <see cref="WebView2Runtime.Check()"/>.</summary>
public sealed record WebView2RuntimeStatus(WebView2RuntimeState State, string? Version, string? Error)
{
    /// <summary>One line for the log, so the first lines of any report say which runtime ran.</summary>
    public string LogLine => State switch
    {
        WebView2RuntimeState.Available => $"WebView2 Runtime: {Version}",
        WebView2RuntimeState.Missing   => "WebView2 Runtime: not installed",
        _                              => $"WebView2 Runtime: could not be checked ({Error})",
    };

    /// <summary>The short form a bug report carries: the version, "not installed" or "unknown".</summary>
    public string ReportText => State switch
    {
        WebView2RuntimeState.Available => Version!,
        WebView2RuntimeState.Missing   => "not installed",
        _                              => "unknown",
    };
}

/// <summary>
/// Finds out whether the Microsoft Edge WebView2 Runtime, which shows every message body, is
/// installed (#1213). Without it QuickMail used to start, log that WebView2 could not be created,
/// and then fail with a general "An unexpected error occurred". Setup installs the runtime when it
/// is missing, but a copy installed another way, or a PC the runtime was later removed from, does
/// not get that, so the app checks for itself before its first window.
/// </summary>
public static class WebView2Runtime
{
    /// <summary>
    /// Microsoft's page for people installing the runtime themselves. Its one download button is
    /// "Download WebView2", which picks the right build for the PC.
    /// </summary>
    public const string DownloadUrl = "https://developer.microsoft.com/microsoft-edge/webview2/consumer/";

    /// <summary>
    /// What the user is told when the runtime is missing. The box has Yes and No buttons. The address
    /// is in the text so it can still be typed if the browser does not open.
    /// </summary>
    public const string MissingMessage =
        "QuickMail needs the Microsoft Edge WebView2 Runtime to show messages, and it is not installed on this PC.\n\n" +
        "It is free from Microsoft. On Microsoft's page, choose Download WebView2, run the file it downloads, " +
        "then start QuickMail again. The page is:\n" + DownloadUrl + "\n\n" +
        "Open the page now? QuickMail will close either way.";

    /// <summary>Checks the installed runtime. Never throws.</summary>
    public static WebView2RuntimeStatus Check() =>
        Check(static () => CoreWebView2Environment.GetAvailableBrowserVersionString());

    /// <summary>The check, with the version lookup supplied, so tests can stand in for the runtime.</summary>
    internal static WebView2RuntimeStatus Check(Func<string?> getVersion)
    {
        try
        {
            var version = getVersion();
            return string.IsNullOrWhiteSpace(version)
                ? new WebView2RuntimeStatus(WebView2RuntimeState.Missing, null, null)
                : new WebView2RuntimeStatus(WebView2RuntimeState.Available, version.Trim(), null);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            return new WebView2RuntimeStatus(WebView2RuntimeState.Missing, null, null);
        }
        catch (Exception ex)
        {
            return new WebView2RuntimeStatus(WebView2RuntimeState.Unknown, null, $"{ex.GetType().Name}: {ex.Message}");
        }
    }
}

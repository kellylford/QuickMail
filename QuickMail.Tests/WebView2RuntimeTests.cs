using System;
using System.IO;
using Microsoft.Web.WebView2.Core;
using QuickMail.Helpers;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The check for the Microsoft Edge WebView2 Runtime that QuickMail makes before its first window
/// (#1213): missing means QuickMail says so and closes; a check that fails any other way must not
/// stop it starting.
/// </summary>
public class WebView2RuntimeTests
{
    [Fact]
    public void A_version_means_available()
    {
        var status = WebView2Runtime.Check(() => " 142.0.3595.80 ");

        Assert.Equal(WebView2RuntimeState.Available, status.State);
        Assert.Equal("142.0.3595.80", status.Version);
        Assert.Equal("WebView2 Runtime: 142.0.3595.80", status.LogLine);
        Assert.Equal("142.0.3595.80", status.ReportText);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void No_version_means_missing(string? version)
    {
        var status = WebView2Runtime.Check(() => version);

        Assert.Equal(WebView2RuntimeState.Missing, status.State);
        Assert.Equal("WebView2 Runtime: not installed", status.LogLine);
        Assert.Equal("not installed", status.ReportText);
    }

    [Fact]
    public void Runtime_not_found_means_missing()
    {
        var status = WebView2Runtime.Check(() => throw new WebView2RuntimeNotFoundException("none"));

        Assert.Equal(WebView2RuntimeState.Missing, status.State);
    }

    [Fact]
    public void Any_other_failure_is_unknown_not_missing()
    {
        // Unknown lets startup carry on. Treating a loader that could not be extracted as a missing
        // runtime would close QuickMail on PCs that have one.
        var status = WebView2Runtime.Check(() => throw new DllNotFoundException("WebView2Loader.dll"));

        Assert.Equal(WebView2RuntimeState.Unknown, status.State);
        Assert.Contains("DllNotFoundException", status.LogLine);
        Assert.Contains("WebView2Loader.dll", status.LogLine);
        Assert.Equal("unknown", status.ReportText);
    }

    [Fact]
    public void A_folder_with_no_runtime_in_it_is_reported_missing_by_the_real_loader()
    {
        // The real WebView2 loader, pointed at an empty folder: proves the exception it actually
        // throws for "no runtime here" is the one the check reads as Missing.
        var empty = Directory.CreateTempSubdirectory("qm-no-webview2-");
        try
        {
            var status = WebView2Runtime.Check(
                () => CoreWebView2Environment.GetAvailableBrowserVersionString(empty.FullName));

            Assert.Equal(WebView2RuntimeState.Missing, status.State);
        }
        finally
        {
            empty.Delete(recursive: true);
        }
    }

    [Fact]
    public void The_installed_runtime_is_found()
    {
        // Windows CI runners and every supported Windows have the runtime.
        var status = WebView2Runtime.Check();

        Assert.Equal(WebView2RuntimeState.Available, status.State);
        Assert.False(string.IsNullOrWhiteSpace(status.Version));
    }

    [Fact]
    public void The_message_names_what_to_install_and_the_link_is_microsofts_page()
    {
        Assert.Contains("Microsoft Edge WebView2 Runtime", WebView2Runtime.MissingMessage);
        // The name of the one download button on that page, so the user knows what to look for.
        Assert.Contains("Download WebView2", WebView2Runtime.MissingMessage);
        // The address itself, for when the browser does not open.
        Assert.Contains(WebView2Runtime.DownloadUrl, WebView2Runtime.MissingMessage);
        Assert.StartsWith("https://developer.microsoft.com/", WebView2Runtime.DownloadUrl);
        Assert.True(ExternalUriPolicy.IsAllowed(WebView2Runtime.DownloadUrl));
    }
}

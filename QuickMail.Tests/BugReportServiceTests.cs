using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using QuickMail.Models;
using QuickMail.Services;
using Xunit;

namespace QuickMail.Tests;

/// <summary>In-memory credential store so tests can observe/seed what SubmitAsync reads and writes.</summary>
sealed class FakeCredentialService : ICredentialService
{
    private readonly Dictionary<string, string> _secrets = new();

    public void SavePassword(Guid accountId, string password) { }
    public string? GetPassword(Guid accountId) => null;
    public void DeletePassword(Guid accountId) { }

    public void SaveSecret(string key, string value) => _secrets[key] = value;
    public string? GetSecret(string key) => _secrets.TryGetValue(key, out var v) ? v : null;
    public void DeleteSecret(string key) => _secrets.Remove(key);
}

/// <summary>Routes requests to a caller-supplied responder instead of the network.</summary>
sealed class FakeHttpMessageHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;
    public HttpRequestMessage? LastRequest { get; private set; }
    public string? LastRequestBody { get; private set; }

    public FakeHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) => _responder = responder;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        LastRequest = request;
        LastRequestBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        return _responder(request);
    }
}

public class BugReportServiceTests
{
    private static BugReportModel SampleReport(string summary = "Something broke") => new()
    {
        Summary = summary,
        WhatHappened = "It broke when I clicked the button.",
        WhatExpected = "It should not break.",
        StepsToReproduce = "1. Click button\n2. Observe crash",
    };

    private const string RelayUrl = "https://relay.example.test/report";
    private const string LegacyTokenKey = "QuickMail.BugReportService.AppOwnedToken";

    private static BugReportService MakeService(
        Func<HttpRequestMessage, HttpResponseMessage> responder,
        out FakeHttpMessageHandler handler,
        FakeCredentialService? credentials = null,
        // Hermetic: never inherit the CI-baked compiled-in relay coordinates.
        string relayUrl = RelayUrl,
        string relayKey = "relay-key")
    {
        handler = new FakeHttpMessageHandler(responder);
        return new BugReportService(credentials ?? new FakeCredentialService(), handler, relayUrl, relayKey);
    }

    private static HttpResponseMessage IssueCreated(int number = 999) => new(HttpStatusCode.Created)
    {
        Content = new StringContent(
            $"{{\"issueUrl\":\"https://github.com/kellylford/QuickMail/issues/{number}\",\"number\":{number}}}"),
    };

    [Theory]
    [InlineData("", "relay-key")]
    [InlineData(RelayUrl, "")]
    public async Task SubmitAsync_RelayNotConfigured_FailsWithoutHttpCall(string relayUrl, string relayKey)
    {
        // A build without relay coordinates (any local or fork build) must fall straight through
        // to the clipboard path rather than POST the report somewhere unconfigured.
        var handlerCalled = false;
        var service = MakeService(
            _ => { handlerCalled = true; return new HttpResponseMessage(HttpStatusCode.OK); },
            out _, relayUrl: relayUrl, relayKey: relayKey);

        var result = await service.SubmitAsync(SampleReport());

        Assert.False(result.Success);
        Assert.False(handlerCalled);
        Assert.Null(result.IssueUrl);
    }

    [Fact]
    public async Task SubmitAsync_Success_PostsToRelayWithKey_AndReturnsIssueUrl()
    {
        var service = MakeService(_ => IssueCreated(), out var handler);

        var result = await service.SubmitAsync(SampleReport());

        Assert.True(result.Success);
        Assert.Equal("https://github.com/kellylford/QuickMail/issues/999", result.IssueUrl);
        Assert.Equal(HttpMethod.Post, handler.LastRequest!.Method);
        Assert.Equal(RelayUrl, handler.LastRequest!.RequestUri!.ToString());
        Assert.Equal("relay-key", Assert.Single(handler.LastRequest!.Headers.GetValues("X-QuickMail-Key")));
        Assert.DoesNotContain("quickmail.log", handler.LastRequestBody, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SubmitAsync_SendsNoGitHubCredential_AndNoClientChosenLabels()
    {
        // The whole point of #501: nothing that reaches the wire may be a GitHub credential,
        // and the client must not name its own labels — an extracted relay key would otherwise
        // let anyone apply arbitrary ones. The relay decides both.
        var service = MakeService(_ => IssueCreated(), out var handler);

        await service.SubmitAsync(SampleReport());

        Assert.Null(handler.LastRequest!.Headers.Authorization);
        Assert.DoesNotContain("github_pat", handler.LastRequestBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"labels\"", handler.LastRequestBody);
    }

    [Fact]
    public void Constructor_DeletesThePreRelayGitHubToken_LeftBehindByOlderInstalls()
    {
        // Upgrading from a pre-relay build leaves a real PAT in Credential Manager. Nothing
        // reads it any more, so it must not simply sit there.
        var credentials = new FakeCredentialService();
        credentials.SaveSecret(LegacyTokenKey, "github_pat_stale");

        _ = MakeService(_ => IssueCreated(), out _, credentials);

        Assert.Null(credentials.GetSecret(LegacyTokenKey));
    }

    [Fact]
    public async Task SubmitAsync_RelayRejectsKey_FailsGracefully()
    {
        var service = MakeService(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized), out _);

        var result = await service.SubmitAsync(SampleReport());

        Assert.False(result.Success);
        Assert.NotNull(result.ErrorMessage);
    }

    [Fact]
    public async Task SubmitAsync_RateLimited_SaysToRetry_RatherThanShowingAStatusCode()
    {
        var service = MakeService(_ => new HttpResponseMessage(HttpStatusCode.TooManyRequests), out _);

        var result = await service.SubmitAsync(SampleReport());

        Assert.False(result.Success);
        Assert.Contains("Try again", result.ErrorMessage!, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("429", result.ErrorMessage!);
    }

    [Fact]
    public async Task SubmitAsync_NetworkFailure_FailsGracefully()
    {
        var service = MakeService(_ => throw new HttpRequestException("offline"), out _);

        var result = await service.SubmitAsync(SampleReport());

        Assert.False(result.Success);
        Assert.NotNull(result.ErrorMessage);
    }

    [Fact]
    public void BuildFallbackUrl_EncodesSpecialCharacters()
    {
        var service = MakeService(_ => new HttpResponseMessage(HttpStatusCode.OK), out _);
        var report = SampleReport("Crash with \"quotes\" & ampersands\nand newlines");

        var url = service.BuildFallbackUrl(report);

        Assert.StartsWith("https://github.com/kellylford/QuickMail/issues/new?", url);
        Assert.DoesNotContain("\"", url);
        Assert.DoesNotContain("\n", url);
    }

    [Fact]
    public void BuildFallbackUrl_VeryLongReport_TruncatesBodyInsteadOfProducingAnUnusableUrl()
    {
        var service = MakeService(_ => new HttpResponseMessage(HttpStatusCode.OK), out _);
        var report = SampleReport();
        report.WhatHappened = new string('x', 10_000);

        var url = service.BuildFallbackUrl(report);

        // The encoded body must stay well short of what could fail via ShellExecute, and the
        // truncated content should not just be silently cut — it should point the user back to
        // the clipboard copy, which always has the full untruncated text.
        Assert.True(url.Length < 6000, $"Fallback URL was {url.Length} chars — expected truncation to keep it well under browser/shell limits.");
        Assert.Contains(Uri.EscapeDataString("truncated"), url);
    }

    [Fact]
    public void BuildReportText_ContainsOnlyUserTextAndMetadata_NoLogContent()
    {
        var service = MakeService(_ => new HttpResponseMessage(HttpStatusCode.OK), out _);
        var report = SampleReport();

        var text = service.BuildReportText(report);

        Assert.Contains(report.WhatHappened, text);
        Assert.Contains(report.WhatExpected, text);
        Assert.Contains(report.StepsToReproduce, text);
        Assert.Contains("QuickMail version", text);
        Assert.Contains("OS:", text);
        Assert.DoesNotContain("quickmail.log", text, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A report names the full version, so one from a test build says which one
    /// ("0.8.77-test.110.1") rather than the base version every test build shares. The version
    /// is injected because a test run's own assembly carries only the bare base version.
    /// </summary>
    [Fact]
    public void BuildReportText_NamesTheFullVersion()
    {
        using var service = new BugReportService(
            new FakeCredentialService(),
            new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)),
            RelayUrl, "relay-key", appVersion: "0.8.77-test.110.1");

        var text = service.BuildReportText(SampleReport());

        var line = Assert.Single(text.Split('\n'), l => l.StartsWith("- QuickMail version: ", StringComparison.Ordinal));
        Assert.Equal("- QuickMail version: 0.8.77-test.110.1", line.TrimEnd('\r'));
    }

    /// <summary>Without an injected version, a report names the running build's full version.</summary>
    [Fact]
    public void BuildReportText_DefaultsToTheRunningFullVersion()
    {
        var service = MakeService(_ => new HttpResponseMessage(HttpStatusCode.OK), out _);

        var text = service.BuildReportText(SampleReport());

        Assert.Contains($"- QuickMail version: {QuickMail.Helpers.AppVersion.Full}", text, StringComparison.Ordinal);
    }

    /// <summary>How a message opens depends on the WebView2 runtime, so a report says which one (#959).</summary>
    [Fact]
    public void BuildReportText_NamesTheWebView2Runtime()
    {
        var service = MakeService(_ => new HttpResponseMessage(HttpStatusCode.OK), out _);

        var text = service.BuildReportText(SampleReport());

        var line = Assert.Single(text.Split('\n'), l => l.StartsWith("- WebView2 runtime: ", StringComparison.Ordinal));
        Assert.False(string.IsNullOrWhiteSpace(line["- WebView2 runtime: ".Length..]));
        Assert.True(text.IndexOf("- .NET runtime:", StringComparison.Ordinal) < text.IndexOf("- WebView2 runtime:", StringComparison.Ordinal));
    }

    [Fact]
    public void BuildReportText_IncludesThemeViewAndSort_WhenContextProvided()
    {
        var service = MakeService(_ => new HttpResponseMessage(HttpStatusCode.OK), out _);
        var report = SampleReport();
        report.Context = new BugReportContext
        {
            Theme = "Parchment",
            View  = "Unread (Conversations)",
            Sort  = "Newest First",
            MessageOpenMode = "Window",
            Accounts = "2 (IMAP, Microsoft 365)",
            MessageEditor = "New",
        };

        var text = service.BuildReportText(report);

        Assert.Contains("- Message editor: New", text);
        Assert.Contains("Theme: Parchment", text);
        Assert.Contains("View: Unread (Conversations)", text);
        Assert.Contains("Sort: Newest First", text);
        Assert.Contains("Message open mode: Window", text);
        Assert.Contains("Accounts: 2 (IMAP, Microsoft 365)", text);
    }

    /// <summary>
    /// An older context object — or one captured before any account is loaded — leaves Accounts
    /// empty, and an empty value must omit the line rather than render "Accounts: ". Same contract
    /// the message-open-mode line has had since #350.
    /// </summary>
    [Fact]
    public void BuildReportText_OmitsAccounts_WhenContextValueEmpty()
    {
        var service = MakeService(_ => new HttpResponseMessage(HttpStatusCode.OK), out _);
        var report = SampleReport();
        report.Context = new BugReportContext
        {
            Theme = "Parchment",
            View  = "All (Messages)",
            Sort  = "Newest First",
            // Accounts stays empty
        };

        var text = service.BuildReportText(report);

        Assert.DoesNotContain("Accounts:", text);
    }

    [Fact]
    public void BuildReportText_OmitsMessageOpenMode_WhenContextValueEmpty()
    {
        var service = MakeService(_ => new HttpResponseMessage(HttpStatusCode.OK), out _);
        var report = SampleReport();
        report.Context = new BugReportContext
        {
            Theme = "Parchment",
            View  = "All (Messages)",
            Sort  = "Newest First",
            // MessageOpenMode stays empty
        };

        var text = service.BuildReportText(report);

        Assert.DoesNotContain("Message open mode:", text);
    }

    [Fact]
    public void BuildReportText_OmitsMessageEditor_WhenContextValueEmpty()
    {
        var service = MakeService(_ => new HttpResponseMessage(HttpStatusCode.OK), out _);
        var report = SampleReport();
        report.Context = new BugReportContext
        {
            Theme = "Parchment",
            View  = "All (Messages)",
            Sort  = "Newest First",
            // MessageEditor stays empty
        };

        var text = service.BuildReportText(report);

        Assert.DoesNotContain("Message editor:", text);
    }

    [Fact]
    public void BuildReportText_OmitsContextLines_WhenNoContext()
    {
        var service = MakeService(_ => new HttpResponseMessage(HttpStatusCode.OK), out _);
        var report = SampleReport();   // Context stays null

        var text = service.BuildReportText(report);

        Assert.DoesNotContain("Theme:", text);
        Assert.DoesNotContain("Sort:", text);
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using QuickMail.Models;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>That <see cref="SpeechRecorder"/> hears a window's announcements and the page's, and only those that would be spoken.</summary>
[Collection("WpfTests")]
public class SpeechRecorderTests
{
    private const string Outcome = "Marked message as unread.";

    [StaFact]
    public void AnAnnouncementOfEachCategoryIsHeardWithItsCategory()
    {
        using var recorder = new SpeechRecorder(Dispatcher.CurrentDispatcher);
        AnnounceOneOfEach();
        Assert.Equal(["Hint: Hint", "Status: Status", "Result: Result", "MessageAction: MessageAction"], Texts(recorder));
    }

    [StaFact]
    public void ACategoryTheUserTurnedOffIsNotHeard()
    {
        using var recorder = new SpeechRecorder(Dispatcher.CurrentDispatcher);
        try
        {
            AccessibilityHelper.Configure(new ConfigModel { AnnounceResults = false });
            AnnounceOneOfEach();
        }
        finally
        {
            AccessibilityHelper.Configure(new ConfigModel());
        }
        Assert.Equal(["Hint: Hint", "Status: Status", "MessageAction: MessageAction"], Texts(recorder));
    }

    /// <summary>Said in the page, in a page opened later, and twice in a row; once each, and never from the window as well.</summary>
    [StaFact]
    public void WhatIsSaidInThePageIsHeardOnceEach()
    {
        using var recorder = new SpeechRecorder(Dispatcher.CurrentDispatcher);
        MessageBodyFocusTests.WithWebView2("<p>First.</p>", async core =>
        {
            await recorder.WatchPageAsync(core);
            await SayAsync(core, recorder, 1);

            var loaded = new TaskCompletionSource();
            core.NavigationCompleted += (_, _) => loaded.TrySetResult();
            core.NavigateToString("<p>Second.</p>");
            await loaded.Task;
            await SayAsync(core, recorder, 2);
            await SayAsync(core, recorder, 3);
            // Long enough for the words to be cleared, which is a change in the region too.
            await Task.Delay(MessageBodyAnnouncer.ClearDelayMs + 200);
        }, MessageBodyAnnouncer.RegionScript);

        Assert.Equal(["Page: " + Outcome, "Page: " + Outcome, "Page: " + Outcome], Texts(recorder));
    }

    private static async Task SayAsync(CoreWebView2 core, SpeechRecorder recorder, int expected)
    {
        await MessageBodyAnnouncer.SayAsync(Outcome, wouldSpeak: true, core.ExecuteScriptAsync,
            said => AccessibilityHelper.Announce(new Button(), said));
        for (var i = 0; i < 250 && recorder.Heard.Count < expected; i++) await Task.Delay(20);
    }

    private static void AnnounceOneOfEach()
    {
        var button = new Button();
        foreach (var category in Enum.GetValues<AnnouncementCategory>())
            AccessibilityHelper.Announce(button, category.ToString(), category: category);
    }

    private static List<string> Texts(SpeechRecorder recorder) => recorder.Heard.Select(s => s.ToString()).ToList();
}

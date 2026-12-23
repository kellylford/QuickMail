using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// End to end against a real WebView2 (#729): a message rendered by the reading pane's own
/// sanitizer, loaded with NavigateToString, shows its embedded picture through
/// <see cref="EmbeddedPictureHost"/> — and a picture the message links to on the web is never
/// even requested. This is the premise the whole feature rests on: that a NavigateToString
/// document's image request reaches WebResourceRequested and the CSP lets exactly that through.
/// </summary>
[Collection("WpfTests")]
public class EmbeddedPictureWebViewTests
{
    /// <summary>
    /// These tests watch each navigation themselves. The map of rendered pages every navigation fills
    /// (it names the message a page shows, #1196) is a throwaway here.
    /// </summary>
    private static MessageBodyNavigation TestNavigate(CoreWebView2 core, string html) =>
        MessageBodyNavigation.Navigate(core, html, "test", new RenderedMessages(), new QuickMail.Models.MailMessageSummary());

    private static byte[] Png(int width, int height)
    {
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null,
            new byte[width * height * 4], width * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    [StaFact]
    public void EmbeddedPictureLoads_AndAWebPictureIsNeverRequested()
    {
        string? widths = null;
        var requested = new List<string>();
        WithPictureHost(async (core, env, host) =>
        {
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, e) => { lock (requested) requested.Add(e.Request.Uri); };

            var detail = new MailMessageDetail
            {
                Subject = "Pictures",
                HtmlBody = "<p><img src=\"cid:logo@x\" alt=\"Logo\"> and " +
                           "<img src=\"https://tracker.invalid/p.gif\" alt=\"Web\"></p>",
            };
            IReadOnlyDictionary<string, AttachmentModel> pictures =
                new Dictionary<string, AttachmentModel>(StringComparer.OrdinalIgnoreCase)
                {
                    ["logo@x"] = new() { ContentId = "logo@x", ContentType = "image/png", Content = Png(37, 21) },
                };
            var sources = host.BeginMessage(embedded: true, web: false, plainText: false, detail, () => Task.FromResult(pictures));
            Assert.NotNull(sources.EmbeddedBase);
            Assert.Null(sources.WebBase);

            var document = MessageBodyHtmlBuilder.BuildMessageDocument(detail, null, false, null, sources);
            Assert.Equal(1, document.BlockedWebPictures);
            Step("navigating");
            using (var navigation = TestNavigate(core, document.Html))
                Assert.True(await navigation.WaitAsync(Slow), "NavigationCompleted never arrived.");

            Step("waiting for the picture");
            widths = await PollAsync(core,
                "Array.from(document.images).map(i => i.complete + ':' + i.naturalWidth + ':' + i.alt).join('|')",
                w => w.Contains("true:37:Logo", StringComparison.Ordinal));
        });

        Assert.Contains("true:37:Logo", widths);
        lock (requested)
            Assert.DoesNotContain(requested, u => u.Contains("tracker.invalid", StringComparison.Ordinal));
    }

    /// <summary>
    /// #1458, #1464: what the browser gives as the text of a message, which is what a copy puts on the
    /// clipboard, has the sender's lines. Here with the other tests that load a real message page.
    /// </summary>
    [StaFact]
    public void TheTextOfAMessage_HasTheSendersLines()
    {
        const string line = "<p style=\"margin: 0;\">";
        string? text = null;
        WithPictureHost(async (core, env, host) =>
        {
            var detail = new MailMessageDetail
            {
                Subject = "Lines",
                HtmlBody = $"{line}First.</p>\n{line}<br /></p>\n{line}Second.</p>\n<ul style=\"margin: 0;\">\n<li>Item</li>\n</ul>\n" +
                           $"{line}Thanks,</p>\n{line}Sam</p>\n<h2>Heading</h2><p>Spaced</p><p>Out</p>",
            };
            Step("navigating");
            using (var navigation = TestNavigate(core, MessageBodyHtmlBuilder.BuildMessageHtml(detail)))
                Assert.True(await navigation.WaitAsync(Slow), "NavigationCompleted never arrived.");
            text = await core.ExecuteScriptAsync(
                "getSelection().selectAllChildren(document.body), getSelection().toString().replace(/\\r/g, '')");
        });

        Assert.Equal("\"First.\\n\\nSecond.\\nItem\\nThanks,\\nSam\\nHeading\\nSpaced\\n\\nOut\"", text);
    }

    /// <summary>
    /// Load Pictures (#508), end to end: the picture shows, fetched by QuickMail — and the WebView2
    /// itself never asks the picture's own server for anything. A tracking pixel is not fetched.
    /// </summary>
    [StaFact]
    public void WebPictureLoads_ThroughQuickMail_NeverFromTheWebView()
    {
        var fetched = new List<string>();
        var png = Png(41, 9);
        WebPictureFetcherTests.UseNetwork(request =>
        {
            lock (fetched) fetched.Add(request.RequestUri!.AbsoluteUri);
            return new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new System.Net.Http.ByteArrayContent(png),
            };
        });
        try
        {
            string? widths = null;
            var requested = new List<string>();
            WithPictureHost(async (core, env, host) =>
            {
                core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
                core.WebResourceRequested += (_, e) => { lock (requested) requested.Add(e.Request.Uri); };

                var detail = new MailMessageDetail
                {
                    Subject = "Newsletter",
                    HtmlBody = "<p><img src=\"https://pictures.example/banner.png\" alt=\"Banner\"> " +
                               "<img src=\"https://tracker.example/open.gif\" width=\"1\" height=\"1\"></p>",
                };
                var sources = host.BeginMessage(embedded: true, web: true, plainText: false, detail,
                    () => Task.FromResult<IReadOnlyDictionary<string, AttachmentModel>>(
                        new Dictionary<string, AttachmentModel>()));
                Assert.NotNull(sources.WebBase);
                var document = MessageBodyHtmlBuilder.BuildMessageDocument(detail, null, false, null, sources);
                Assert.Equal(["https://pictures.example/banner.png"], document.WebPictures);
                Assert.DoesNotContain("pictures.example", document.Html, StringComparison.Ordinal);
                host.ServeWebPictures(sources, document.WebPictures);

                Step("navigating");
                using (var navigation = TestNavigate(core, document.Html))
                    Assert.True(await navigation.WaitAsync(Slow), "NavigationCompleted never arrived.");

                Step("waiting for the picture");
                widths = await PollAsync(core,
                    "Array.from(document.images).map(i => i.complete + ':' + i.naturalWidth + ':' + i.alt).join('|')",
                    w => w.Contains("true:41:Banner", StringComparison.Ordinal));
            });

            Assert.Contains("true:41:Banner", widths);
            lock (fetched) Assert.Equal(["https://pictures.example/banner.png"], fetched);
            lock (requested)
            {
                Assert.DoesNotContain(requested, u => u.Contains("pictures.example", StringComparison.Ordinal));
                Assert.DoesNotContain(requested, u => u.Contains("tracker.example", StringComparison.Ordinal));
            }
        }
        finally
        {
            WebPictureFetcherTests.UseRealNetwork();
        }
    }

    /// <summary>
    /// #959: a picture whose download never finishes must not hold the page. The host has the picture
    /// request (it is in view, and asked for), and still: this render's NavigationCompleted arrives
    /// promptly, the page is complete, the focus script for this render focuses it, and the script for
    /// the previous render answers "stale". Then a second message replaces the first, while its own
    /// picture also hangs, and the wait on that navigation ends only on its own completion.
    /// </summary>
    [StaFact]
    public void APictureThatNeverArrives_DoesNotHoldThePage()
    {
        string? state = null, focused = null, active = null, stale = null, second = null, secondStale = null, visibility = null;
        long firstMs = -1, secondMs = -1;
        var pictureRequested = false;
        WithPictureHost(async (core, env, host) =>
        {
            var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var never = new TaskCompletionSource<IReadOnlyDictionary<string, AttachmentModel>>();
            Func<Task<IReadOnlyDictionary<string, AttachmentModel>>> load = () =>
            {
                asked.TrySetResult();
                return never.Task;
            };

            var html = Document(host, "first@x", "First message.", "1", load);
            Step("navigating to the first message");
            using (var navigation = TestNavigate(core, html))
            {
                Assert.True(await navigation.WaitAsync(Slow), "NavigationCompleted never arrived.");
                firstMs = navigation.Clock.ElapsedMilliseconds;
            }
            visibility = await core.ExecuteScriptAsync("document.visibilityState");
            // The picture is requested (lazy pictures in view still load), and is still pending.
            Step("waiting for the picture to be requested");
            pictureRequested = await Task.WhenAny(asked.Task, Task.Delay(Slow)) == asked.Task;
            state = await core.ExecuteScriptAsync("document.readyState");
            Step("running the focus scripts");
            controller!.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
            stale = await core.ExecuteScriptAsync(MessageBodyFocus.FocusScriptFor("0"));
            focused = await core.ExecuteScriptAsync(MessageBodyFocus.FocusScriptFor("1"));
            active = await core.ExecuteScriptAsync("document.activeElement.textContent");

            var html2 = Document(host, "second@x", "Second message.", "2", load);
            Step("navigating to the second message");
            using (var navigation = TestNavigate(core, html2))
            {
                Assert.True(await navigation.WaitAsync(Slow), "The second NavigationCompleted never arrived.");
                secondMs = navigation.Clock.ElapsedMilliseconds;
                // Its own completion, never the first page's: this page is the one on show.
                second = await core.ExecuteScriptAsync(MessageBodyFocus.FocusScriptFor("2"));
                secondStale = await core.ExecuteScriptAsync(MessageBodyFocus.FocusScriptFor("1"));
            }
        });

        // Under half the picture's 60 s wait, so the page did not wait for it, however slow the runner
        // (#1143); the times are logged so drift stays visible.
        TestContext.Current.TestOutputHelper?.WriteLine($"Pages completed after {firstMs} ms and {secondMs} ms.");
        Assert.True(firstMs >= 0 && firstMs < Slow.TotalMilliseconds, $"The page took {firstMs} ms to complete (visibility {visibility}).");
        Assert.True(pictureRequested, $"The picture was never requested (visibility {visibility}).");
        Assert.Equal("\"complete\"", state);
        Assert.Equal("\"stale\"", stale);
        // true, or false where the test window is never the foreground (document.hasFocus); never stale.
        Assert.Contains(focused, TrueOrFalse);
        Assert.Equal("\"First message.\"", active);
        Assert.True(secondMs >= 0 && secondMs < Slow.TotalMilliseconds, $"The second page took {secondMs} ms to complete.");
        Assert.Contains(second, TrueOrFalse);
        Assert.Equal("\"stale\"", secondStale);
    }

    /// <summary>
    /// #959: the wait for a picture is bounded. When it runs out, the request is answered
    /// "not found" and the picture shows as missing, rather than holding its request open.
    /// </summary>
    [StaFact]
    public void APictureThatNeverArrives_IsGivenUpOnAtItsBound()
    {
        string? pictures = null;
        WithPictureHost(async (core, env, host) =>
        {
            var never = new TaskCompletionSource<IReadOnlyDictionary<string, AttachmentModel>>();
            var html = Document(host, "stuck@x", "Stuck picture.", "1", () => never.Task, TimeSpan.FromSeconds(1));
            Step("navigating");
            using var navigation = TestNavigate(core, html);
            Assert.True(await navigation.WaitAsync(Slow), "NavigationCompleted never arrived.");

            // Ten times the 1 s bound: well clear of a slow runner, and nowhere near "never".
            Step("waiting for the picture to be given up on");
            pictures = await PollAsync(core, PictureStates, p => p == "\"true:0\"", deadline: TimeSpan.FromSeconds(10));
        });

        Assert.Equal("\"true:0\"", pictures);
    }

    /// <summary>
    /// #959 review: the bound on a picture's wait runs from its own request, not from when the message
    /// opened. A lazy picture far down a long message is asked for only when the reader scrolls to it,
    /// well after the limit; it must still load.
    /// </summary>
    [StaFact]
    public void APictureFarDown_RequestedAfterTheLimit_StillLoads()
    {
        string? pictures = null, visibility = null;
        var askedBeforeScroll = true;
        WithPictureHost(async (core, env, host) =>
        {
            var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            IReadOnlyDictionary<string, AttachmentModel> found =
                new Dictionary<string, AttachmentModel>(StringComparer.OrdinalIgnoreCase)
                {
                    ["far@x"] = new() { ContentId = "far@x", ContentType = "image/png", Content = Png(37, 21) },
                };
            var detail = new MailMessageDetail
            {
                Subject = "Newsletter",
                HtmlBody = string.Concat(System.Linq.Enumerable.Repeat("<p>A paragraph of the newsletter.</p>", 400)) +
                           "<p><img src=\"cid:far@x\" alt=\"Far down\" width=\"37\" height=\"21\"></p>",
            };
            var sources = host.BeginMessage(embedded: true, web: false, plainText: false, detail, async () =>
            {
                asked.TrySetResult();
                // Quicker than the limit, once asked. Off the UI thread (#1143): resuming on a busy
                // dispatcher could otherwise finish the load after the 1 s bound, which runs on a timer.
                await Task.Delay(300).ConfigureAwait(false);
                return found;
            }, TimeSpan.FromSeconds(1));
            var html = MessageBodyHtmlBuilder.WithRenderToken(
                MessageBodyHtmlBuilder.BuildMessageDocument(detail, null, false, null, sources).Html, "1");

            Step("navigating");
            using (var navigation = TestNavigate(core, html))
                Assert.True(await navigation.WaitAsync(Slow), "NavigationCompleted never arrived.");
            visibility = await core.ExecuteScriptAsync("document.visibilityState");

            Step("waiting out the limit with the picture out of view");
            await Task.Delay(2000);   // twice the limit, with the picture out of view
            askedBeforeScroll = asked.Task.IsCompleted;
            await core.ExecuteScriptAsync("document.images[0].scrollIntoView()");

            Step("waiting for the picture");
            pictures = await PollAsync(core, PictureStates, p => p == "\"true:37\"");
        });

        Assert.False(askedBeforeScroll, "The picture far down was asked for before it was scrolled to, so this proves nothing.");
        Assert.True(pictures == "\"true:37\"", $"Pictures: {pictures} (visibility {visibility}).");
    }

    /// <summary>
    /// Closing the message (<see cref="EmbeddedPictureHost.End"/>) answers a picture still waiting, rather
    /// than leaving it to its own 60 s wait. The time measured includes the WebView2 round trips the test
    /// polls with, which a loaded CI runner can stretch to seconds (#1143: 5.4 s on a docs-only pull
    /// request), so the limit is half the picture's own wait: anything under it is End's doing, and the
    /// measured time is logged so drift stays visible.
    /// </summary>
    [StaFact]
    public void End_ReleasesAWaitingPicture()
    {
        string? before = null, pictures = null;
        var wasAsked = false;
        long releasedMs = -1;
        WithPictureHost(async (core, env, host) =>
        {
            var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var never = new TaskCompletionSource<IReadOnlyDictionary<string, AttachmentModel>>();
            var html = Document(host, "stuck@x", "Closing.", "1", () => { asked.TrySetResult(); return never.Task; });
            Step("navigating");
            using (var navigation = TestNavigate(core, html))
                Assert.True(await navigation.WaitAsync(Slow), "NavigationCompleted never arrived.");
            Step("waiting for the picture to be requested");
            wasAsked = await Task.WhenAny(asked.Task, Task.Delay(Slow)) == asked.Task;
            // Still waiting before End: otherwise a "true:0" afterwards would prove nothing about End.
            before = await core.ExecuteScriptAsync(PictureStates);

            var clock = System.Diagnostics.Stopwatch.StartNew();
            Step("ending, and waiting for the picture to be released");
            host.End();
            pictures = await PollAsync(core, PictureStates, p => p == "\"true:0\"", interval: 50);
            releasedMs = clock.ElapsedMilliseconds;
        });

        Assert.True(wasAsked, "The picture was never requested, so End had nothing to release.");
        Assert.Equal("\"false:0\"", before);
        Assert.Equal("\"true:0\"", pictures);
        TestContext.Current.TestOutputHelper?.WriteLine($"End released the waiting picture after {releasedMs} ms.");
        Assert.True(releasedMs < Slow.TotalMilliseconds,
            $"Released after {releasedMs} ms; the picture's own wait was 60 s.");
    }

    /// <summary>
    /// After <see cref="EmbeddedPictureHost.End"/> (the reading pane closed), the next message opened
    /// shows its pictures: End answers what was waiting, it does not leave the host refusing everything.
    /// </summary>
    [StaFact]
    public void AfterEnd_TheNextMessage_ShowsItsPictures()
    {
        string? pictures = null;
        WithPictureHost(async (core, env, host) =>
        {
            host.End();
            IReadOnlyDictionary<string, AttachmentModel> found =
                new Dictionary<string, AttachmentModel>(StringComparer.OrdinalIgnoreCase)
                {
                    ["next@x"] = new() { ContentId = "next@x", ContentType = "image/png", Content = Png(37, 21) },
                };
            var html = Document(host, "next@x", "Next message.", "2", async () =>
            {
                await Task.Delay(200);
                return found;
            });
            Step("navigating");
            using (var navigation = TestNavigate(core, html))
                Assert.True(await navigation.WaitAsync(Slow), "NavigationCompleted never arrived.");

            Step("waiting for the picture");
            pictures = await PollAsync(core, PictureStates, p => p == "\"true:37\"");
        });

        Assert.Equal("\"true:37\"", pictures);
    }

    private static readonly string[] TrueOrFalse = ["true", "false"];

    /// <summary>
    /// How long a step may take before it counts as held back: half the 60 s a test picture waits by
    /// default (<see cref="Document"/>), so a step that finishes inside it was not waiting for the picture,
    /// however slow the runner (#1143). Waits on it end as soon as the step does.
    /// </summary>
    private static readonly TimeSpan Slow = TimeSpan.FromSeconds(30);

    private const string PictureStates =
        "Array.from(document.images).map(i => i.complete + ':' + i.naturalWidth).join('|')";

    /// <summary>
    /// Runs <paramref name="script"/> until its result satisfies <paramref name="done"/> or
    /// <paramref name="deadline"/> (by default <see cref="Slow"/>) passes, and returns the last result.
    /// </summary>
    private static async Task<string?> PollAsync(CoreWebView2 core, string script, Func<string, bool> done,
        int interval = 100, TimeSpan? deadline = null)
    {
        string? result = null;
        var until = DateTime.UtcNow + (deadline ?? Slow);
        do
        {
            result = await core.ExecuteScriptAsync(script);
            if (done(result)) break;
            await Task.Delay(interval);
        } while (DateTime.UtcNow < until);
        return result;
    }

    private CoreWebView2Controller? controller;

    /// <summary>A message showing one embedded picture, with render token <paramref name="token"/>.</summary>
    private static string Document(EmbeddedPictureHost host, string contentId, string text, string token,
        Func<Task<IReadOnlyDictionary<string, AttachmentModel>>> load, TimeSpan? pictureWait = null)
    {
        var detail = new MailMessageDetail
        {
            Subject = text,
            HtmlBody = $"<p>{text}</p><p><img src=\"cid:{contentId}\" alt=\"Logo\" width=\"40\" height=\"20\"></p>",
        };
        var sources = host.BeginMessage(embedded: true, web: false, plainText: false, detail, load,
            pictureWait ?? TimeSpan.FromSeconds(60));
        var document = MessageBodyHtmlBuilder.BuildMessageDocument(detail, null, false, null, sources);
        return MessageBodyHtmlBuilder.WithRenderToken(document.Html, token);
    }

    /// <summary>
    /// How long starting the WebView2 (its environment, controller and a first empty page) may take,
    /// apart from anything the test proves. The first WebView2 a test run starts loads the runtime cold:
    /// this file's first test took 17 to 24 s on CI, against 2 to 8 s for every WebView2 test after it.
    /// Which test pays for that depends on xunit's ordering inside the WpfTests collection, not on
    /// anything here; today it is this class. On run 46444925540 (#1163) the whole runner was also slow
    /// from about 15:03:48 to 15:06:06 (SQLite, POP3 and Graph tests in other collections took 20 to 50 s
    /// rather than 2 to 4 s), which pushed this file's first test past the single 60 s limit it then had.
    /// A start that takes this long is reported as such, never as a failure of the picture under test;
    /// the test's own steps keep their <see cref="Slow"/> bound.
    /// </summary>
    private static readonly TimeSpan Startup = TimeSpan.FromSeconds(120);

    /// <summary>How long a test's own steps may take together: room for several to run up to <see cref="Slow"/>.</summary>
    private static readonly TimeSpan Body = TimeSpan.FromSeconds(150);

    private readonly System.Diagnostics.Stopwatch testClock = System.Diagnostics.Stopwatch.StartNew();
    private ITestOutputHelper? output;
    private string step = "not started";
    private bool closed;

    /// <summary>
    /// Records that the test has reached <paramref name="name"/>, with the time since it began, in the
    /// test's output (the trx), so a test that times out names the step it was in (#1163).
    /// </summary>
    private void Step(string name)
    {
        if (closed) return;
        step = name;
        output?.WriteLine($"[{testClock.ElapsedMilliseconds,6} ms] {name}");
    }

    private void WithPictureHost(Func<CoreWebView2, CoreWebView2Environment, EmbeddedPictureHost, Task> act)
    {
        output = TestContext.Current.TestOutputHelper;
        Step("showing the window");
        WpfTestHost.EnsureApplication();
        var dir = Path.Combine(Path.GetTempPath(), $"QuickMailPics-{Guid.NewGuid():N}");
        var window = new Window
        {
            WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false,
            Width = 400, Height = 300, Left = -10000, Top = -10000,
        };
        window.Show();
        try
        {
            CoreWebView2Environment? env = null;
            Step("creating the WebView2 environment");
            Run(async () =>
            {
                env = await CoreWebView2Environment.CreateAsync(null, dir);
                Step("creating the WebView2 controller");
                controller = await env.CreateCoreWebView2ControllerAsync(new WindowInteropHelper(window).Handle);
                controller.Bounds = new System.Drawing.Rectangle(0, 0, 400, 300);
                controller.IsVisible = true;
                // A first, empty page, so starting the renderer is part of the start too and every
                // test's own first navigation runs on a WebView2 that is already warm.
                Step("loading a first, empty page");
                using var warmUp = TestNavigate(controller.CoreWebView2, "<!DOCTYPE html><html><body></body></html>");
                Assert.True(await warmUp.WaitAsync(Startup), "The first, empty page never completed.");
            }, Startup, $"The WebView2 did not start within {Startup.TotalSeconds:0} s");

            Step("attaching the picture host");
            Run(async () =>
            {
                var core = controller!.CoreWebView2;
                var host = EmbeddedPictureHost.Attach(core, env!);
                Step("running the test");
                await act(core, env!, host);
                Step("done");
            }, Body, $"The test did not finish within {Body.TotalSeconds:0} s of the WebView2 starting");
        }
        finally
        {
            Step("closing");
            closed = true;   // a step still pending from a timed-out start logs nothing after this
            controller?.Close();
            window.Close();
            try { Directory.Delete(dir, recursive: true); } catch { /* WebView2 may still hold its data folder */ }
        }
    }

    /// <summary>
    /// Runs <paramref name="operation"/> on this STA thread's dispatcher until it ends or
    /// <paramref name="timeout"/> passes; on a timeout, fails with <paramref name="what"/> and the step
    /// it was in.
    /// </summary>
    private void Run(Func<Task> operation, TimeSpan timeout, string what)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try
        {
            var task = operation();
            var frame = new DispatcherFrame();
            task.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
            var timer = new DispatcherTimer(timeout, DispatcherPriority.Normal, (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
            timer.Start();
            Dispatcher.PushFrame(frame);
            timer.Stop();
            if (!task.IsCompleted)
            {
                output?.WriteLine($"[{testClock.ElapsedMilliseconds,6} ms] timed out");
                Assert.Fail($"{what}: timed out while {step}, {testClock.ElapsedMilliseconds} ms into the test.");
            }
            task.GetAwaiter().GetResult();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }
}

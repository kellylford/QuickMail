using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using QuickMail.Helpers;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Opening a message must put a screen reader straight into reading it, and Ctrl+A, Ctrl+C must copy the
/// whole message. A role or label on the body cut the copy to one paragraph (#786); a body focused with
/// neither left the reader on the page title until Tab. Focus now goes to the first text instead.
/// Neither failure happens without a screen reader running, so these tests guard the mechanism; the
/// result itself is checked by ear.
/// </summary>
[Collection("WpfTests")]
public class MessageBodyFocusTests
{
    [Fact]
    public void Label_NamesTheBodyAndTheSubject()
    {
        Assert.Equal("Message body", MessageBodyFocus.Label(null));
        Assert.Equal("Message body", MessageBodyFocus.Label("   "));
        Assert.Equal("Message body. Lunch", MessageBodyFocus.Label("  Lunch  "));
        var longSubject = new string('x', 200);
        Assert.Equal("Message body. " + new string('x', 120) + "...", MessageBodyFocus.Label(longSubject));
    }

    /// <summary>All three windows that show a message body focus it the same way.</summary>
    [Theory]
    [InlineData("MainWindow.xaml.cs")]
    [InlineData("MessageWindow.xaml.cs")]
    [InlineData("MarkdownPreviewWindow.xaml.cs")]
    public void EveryBodyWindow_UsesTheSharedScript(string file)
    {
        var code = File.ReadAllText(Path.Combine(RepoRoot(), "QuickMail", "Views", file));
        Assert.Contains("MessageBodyFocus.FocusScript", code);
    }

    /// <summary>
    /// The two windows that open messages focus them with the render's token (#959): the plain script,
    /// run while the previous message's page is still on show, reports focus in the wrong document.
    /// The Markdown preview shows one document and never replaces it, so it keeps the plain script.
    /// </summary>
    [Theory]
    [InlineData("MainWindow.xaml.cs")]
    [InlineData("MessageWindow.xaml.cs")]
    public void EveryMessageWindow_UsesTheRenderTokenScript(string file)
    {
        var code = View(file);
        if (file == "MainWindow.xaml.cs") code += View("MainWindow.Focus.cs");
        Assert.Contains("MessageBodyFocus.FocusScriptFor(", code);
        Assert.Contains("MessageBodyFocus.FocusUntilReadyAsync(", code);
        Assert.Contains("MessageBodyHtmlBuilder.WithRenderToken(", code);
        Assert.Contains("MessageBodyNavigation.Navigate(", code);
        Assert.DoesNotContain("MessageBodyFocus.FocusScript)", code);
        // The old wait took the first NavigationCompleted to come along, whichever navigation it was.
        Assert.DoesNotContain("NavigationCompleted +=", code);
    }

    /// <summary>The text of the method whose declaration contains <paramref name="signature"/>, up to its closing brace.</summary>
    private static string Method(string code, string signature)
    {
        var start = code.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"No method {signature}.");
        var end = code.IndexOf("\n    }", start, StringComparison.Ordinal);
        Assert.True(end > start, $"No end to {signature}.");
        return code[start..end];
    }

    private static string View(string file) =>
        File.ReadAllText(Path.Combine(RepoRoot(), "QuickMail", "Views", file));

    /// <summary>
    /// #959 review: the open loop's own first step (focus to the host) raises the host's
    /// GotKeyboardFocus, whose handler focuses the page without waiting for the load. It must stand
    /// aside while the loop for the current render runs, before it reaches the focus script. In the main window the
    /// director says whether one is running.
    /// </summary>
    [Theory]
    [InlineData("MainWindow.xaml.cs", "void MessageBody_GotKeyboardFocus(", "FocusScriptFor(", "if (_focus.IsEntering) return;")]
    [InlineData("MessageWindow.xaml.cs", "void MessageBody_GotKeyboardFocus(", "TryFocusDocumentAsync()", "_openFocus.IsRunning(_renderVersion)) return;")]
    public void GotKeyboardFocus_StandsAsideWhileTheOpenLoopRuns(string file, string handler, string focuses, string check)
    {
        var body = Method(View(file), handler);
        var guard = body.IndexOf(check, StringComparison.Ordinal);
        Assert.True(guard >= 0, "The handler does not check the open loop.");
        Assert.True(guard < body.IndexOf(focuses, StringComparison.Ordinal), "The check comes after the focus script.");
    }

    /// <summary>
    /// One loop per render (F6 during an open must not start a second that announces again), always
    /// released in a finally, and the loop stops when the user moves focus away; after it, the host
    /// step and the announcement only when <c>ShouldFinish</c> says so.
    /// </summary>
    [Fact]
    public void OpenLoop_IsGatedAndFinishesOnlyWhenItShould()
    {
        var body = Method(View("MessageWindow.xaml.cs"), "private async Task FocusMessageBodyAsync(");
        Assert.Contains("_openFocus.TryBegin(", body);
        Assert.Contains("finally", body);
        Assert.Contains("_openFocus.End(", body);
        Assert.Contains("MessageBodyHoldsFocus", body);
        var finish = body.IndexOf("MessageOpenFocusPolicy.ShouldFinish(result, MessageBodyHoldsFocus)", StringComparison.Ordinal);
        Assert.True(finish >= 0);
        Assert.True(finish < body.IndexOf("AccessibilityHelper.Announce(", StringComparison.Ordinal));
        Assert.True(finish < body.LastIndexOf("FocusMessageBodyHost();", StringComparison.Ordinal));
    }

    /// <summary>
    /// The same in the main window, where the director says whether the entry still stands (#975): the loop stops when
    /// focus leaves the page, the entry goes on or a newer page comes; the last step waits for <c>ShouldFinish</c>; and
    /// the director is always told how it ended, or it holds every later request behind this one.
    /// </summary>
    [Fact]
    public void TheMainWindowsOpenLoopIsGatedAndAlwaysReportsItsEnd()
    {
        var body = Method(View("MainWindow.Focus.cs"), "private async Task EnterThePageFromItsStartAsync(");

        var last = body.IndexOf("finally { FinishEntry(entry, Pane.Body, reached); }", StringComparison.Ordinal);
        Assert.True(last >= 0, "The end of the loop is not always reported.");
        var finish = body.IndexOf("if (GoesOn() && MessageOpenFocusPolicy.ShouldFinish(result, MessageBodyHoldsFocus)) FocusMessageBodyHost();", StringComparison.Ordinal);
        Assert.True(finish >= 0 && finish < last, "The last step is not gated.");
        Assert.Contains("MessageBodyFocus.FocusUntilReadyAsync(Dispatcher, GoesOn,", body);
        // Focus that came back with the window is not sent in again (#1515), except by a second attempt.
        Assert.Contains("var sendFocusIn = !(entry.FocusCameBackToThePage && IsMessageBodyFocused);", body);
        Assert.Contains("if (sendFocusIn && GoesOn()) FocusMessageBodyHost();", body);

        var goesOn = body[body.IndexOf("bool GoesOn() =>", StringComparison.Ordinal)..];
        foreach (var condition in new[]
                 {
                     "IsActive", "_focus.IsStillEntering(entry)", "renderVersion == _messageBodyRenderVersion",
                     "_vm.IsMessageOpen", "MessageBodyHoldsFocus",
                 })
            Assert.Contains(condition, goesOn);
    }

    /// <summary>
    /// The last step of going into a page, for every caller. Without it focus is left on the first text (#786).
    /// </summary>
    [Fact]
    public void GoingIntoThePageEndsOnTheWholeMessage()
    {
        var body = Method(View("MainWindow.Focus.cs"), "private async Task EnterThePageFromItsStartAsync(");
        var finish = body[body.IndexOf("MessageOpenFocusPolicy.ShouldFinish(result, MessageBodyHoldsFocus)", StringComparison.Ordinal)..];
        Assert.Contains("FocusMessageBodyHost();", finish);
    }

    /// <summary>
    /// Closing a window, or the reading pane, mid-open ends the render: the loop stops (no log line,
    /// no announcement on a closed window) and picture requests still waiting are released.
    /// </summary>
    [Theory]
    [InlineData("MessageWindow.xaml.cs", "private void OnClosing(", "Interlocked.Increment(ref _renderVersion)")]
    [InlineData("MainWindow.xaml.cs", "protected override void OnClosed(", "Interlocked.Increment(ref _messageBodyRenderVersion)")]
    [InlineData("MainWindow.xaml.cs", "private void CloseReadingPane(", "Interlocked.Increment(ref _messageBodyRenderVersion)")]
    public void Closing_EndsTheRender(string file, string method, string advance)
    {
        var body = Method(View(file), method);
        Assert.Contains(advance, body);
        Assert.Contains("_pictureHost?.End();", body);
    }

    private static readonly string[] TrueOrFalse = ["true", "false"];

    [Fact]
    public void FocusScriptFor_EmbedsTheTokenAndTheSharedScript()
    {
        var script = MessageBodyFocus.FocusScriptFor("42");

        Assert.Contains("const want=\"42\";", script);
        Assert.Contains("'" + MessageBodyHtmlBuilder.RenderTokenAttribute + "'", script);
        Assert.Contains("return 'stale'", script);
        Assert.Contains(MessageBodyFocus.FocusScript, script);
    }

    /// <summary>
    /// A page whose load event has not fired is not ready (#959: that is the state that left the reader
    /// on the title), until the loop stops waiting for the load; then only an unparsed page is.
    /// </summary>
    [Fact]
    public void Scripts_WaitForTheLoad_UnlessTold()
    {
        foreach (var script in new[] { MessageBodyFocus.FocusScriptFor("1"), MessageBodyFocus.ReadinessScriptFor("1") })
        {
            Assert.Contains("document.readyState!=='complete')return 'loading'", script);
            Assert.Contains("return 'stale'", script);
        }
        foreach (var script in new[]
                 {
                     MessageBodyFocus.FocusScriptFor("1", waitForLoad: false),
                     MessageBodyFocus.ReadinessScriptFor("1", waitForLoad: false),
                 })
        {
            Assert.DoesNotContain("'complete'", script);
            Assert.Contains("document.readyState==='loading')return 'loading'", script);
        }
        Assert.DoesNotContain(MessageBodyFocus.FocusScript, MessageBodyFocus.ReadinessScriptFor("1"));
        Assert.Contains("return 'ready'", MessageBodyFocus.ReadinessScriptFor("1"));
    }

    [Fact]
    public void FocusScriptFor_EncodesTheToken() =>
        Assert.Contains("const want=\"a\\u0027b\\u0022\";", MessageBodyFocus.FocusScriptFor("a'b\""));

    /// <summary>
    /// Against a real WebView2 (#959): the script for this render focuses its page; the script for any
    /// other render answers "stale" and leaves the page untouched.
    /// </summary>
    [StaFact]
    public void ARealWebView2_TokenScript_FocusesThisRender_AndIsStaleForAnother()
    {
        var html = MessageBodyHtmlBuilder.WithRenderToken(
            MessageBodyHtmlBuilder.BuildPlainTextHtmlDocument("Lunch", "Hello Kelly,\nSecond line.", note: null), "5");
        string? previous = null, previousActive = null, wrapped = null, current = null, active = null;
        string? readyPrevious = null, readyCurrent = null;

        WithWebView2(html, async core =>
        {
            readyPrevious = await core.ExecuteScriptAsync(MessageBodyFocus.ReadinessScriptFor("4"));
            readyCurrent = await core.ExecuteScriptAsync(MessageBodyFocus.ReadinessScriptFor("5"));
            previous = await core.ExecuteScriptAsync(MessageBodyFocus.FocusScriptFor("4"));
            previousActive = await core.ExecuteScriptAsync("document.activeElement===document.body||document.activeElement===null");
            wrapped = await core.ExecuteScriptAsync("document.body.querySelectorAll('span').length");
            current = await core.ExecuteScriptAsync(MessageBodyFocus.FocusScriptFor("5"));
            active = await core.ExecuteScriptAsync("document.activeElement.textContent");
        });

        Assert.Equal("\"stale\"", readyPrevious);
        Assert.Equal("\"ready\"", readyCurrent);
        Assert.Equal("\"stale\"", previous);
        Assert.Equal("true", previousActive);
        Assert.Equal("0", wrapped);
        // true, or false where the test window is never the foreground (document.hasFocus); never stale.
        Assert.Contains(current, TrueOrFalse);
        Assert.Equal("\"Hello Kelly,\"", active);
    }

    /// <summary>
    /// No view gives the body a role or a name: either one brought back the one-paragraph copy (#786),
    /// and it looks like the obvious fix for reading not starting, which is how it came back once.
    /// </summary>
    [Fact]
    public void NoView_GivesTheBodyARoleOrALabel()
    {
        foreach (var file in Directory.EnumerateFiles(Path.Combine(RepoRoot(), "QuickMail", "Views"), "*.cs"))
        {
            var code = File.ReadAllText(file);
            Assert.DoesNotContain("'role','document'", code);
            Assert.DoesNotContain("body.setAttribute('aria-label'", code);
        }
    }

    [StaFact]
    public void ARealWebView2_FocusesTheFirstText_AndLeavesTheBodyBare()
    {
        string? active = null, role = null, name = null;

        WithWebView2("<div>  <p>  </p><div><p>First paragraph.</p></div><p>Second.</p></div>", async core =>
        {
            await core.ExecuteScriptAsync(MessageBodyFocus.FocusScript);
            active = await core.ExecuteScriptAsync("document.activeElement.textContent");
            role = await core.ExecuteScriptAsync("document.body.getAttribute('role')");
            name = await core.ExecuteScriptAsync("document.body.getAttribute('aria-label')");
        });

        Assert.Equal("\"First paragraph.\"", active);
        Assert.Equal("null", role);
        Assert.Equal("null", name);
    }

    /// <summary>
    /// Going back to a page (#1408): focus on the body goes to the first text and back, two changes a screen reader
    /// can follow, and ends on the body.
    /// </summary>
    [StaFact]
    public void ReturnScriptLeavesTheBodyAndComesBack()
    {
        string? step = null, seen = null, active = null;

        WithWebView2("<body tabindex='0'><p>First.</p><p>Second. <a href='https://example.com/'>Link</a></p></body>", async core =>
        {
            await core.ExecuteScriptAsync("window.seen=[];document.body.focus();document.addEventListener('focus',e=>seen.push(e.target.tagName),true);");
            step = await core.ExecuteScriptAsync(MessageBodyFocus.ReturnScript + ";document.activeElement.textContent");
            await Task.Delay(300);
            active = await core.ExecuteScriptAsync("document.activeElement.tagName");
            seen = await core.ExecuteScriptAsync("seen.join()");
        });

        Assert.Equal("\"First.\"", step);
        Assert.Equal("\"BODY\"", active);
        // The events are held back where the test window is never the foreground.
        Assert.True(seen is "\"P,BODY\"" or "\"\"", "the page reported " + seen);
    }

    /// <summary>
    /// A message of pictures only has no text to go to, and focusing a body that has focus reports nothing, so focus is
    /// taken off it first.
    /// </summary>
    [StaFact]
    public void ReturnScriptLeavesTheBodyOfAPictureOnlyMessageAndComesBack()
    {
        string? calls = null, active = null;

        WithWebView2("<body tabindex='0'><img alt='Winter sale' width='10' height='10'></body>", async core =>
        {
            await core.ExecuteScriptAsync(
                "window.calls=[];const b=document.body,f=b.focus,l=b.blur;b.focus();" +
                "b.focus=function(o){calls.push('focus');f.call(b,o);};b.blur=function(){calls.push('blur');l.call(b);};");
            await core.ExecuteScriptAsync(MessageBodyFocus.ReturnScript);
            await Task.Delay(300);
            active = await core.ExecuteScriptAsync("document.activeElement.tagName");
            calls = await core.ExecuteScriptAsync("calls.slice(-2).join()");
        });

        Assert.Equal("\"BODY\"", active);
        Assert.Equal("\"blur,focus\"", calls);
    }

    /// <summary>Two returns close together, from a window that is active again and a menu, say, report the page once.</summary>
    [StaFact]
    public void ASecondReturnDuringTheFirstDoesNothing()
    {
        string? calls = null;

        WithWebView2("<body tabindex='0'><img alt='Winter sale' width='10' height='10'></body>", async core =>
        {
            await core.ExecuteScriptAsync(
                "window.calls=[];const b=document.body,l=b.blur;b.focus();b.blur=function(){calls.push('blur');l.call(b);};");
            await core.ExecuteScriptAsync(MessageBodyFocus.ReturnScript + ";" + MessageBodyFocus.ReturnScript);
            await Task.Delay(300);
            await core.ExecuteScriptAsync(MessageBodyFocus.ReturnScript);
            await Task.Delay(300);
            calls = await core.ExecuteScriptAsync("calls.join()");
        });

        // Once for the pair, and once for the later one.
        Assert.Equal("\"blur,blur\"", calls);
    }

    /// <summary>
    /// The page posts the entry once its last step has run, and at once when a link keeps focus. An entry made while an
    /// earlier return is on its way is the one posted when that ends (#1555).
    /// </summary>
    [StaTheory]
    [InlineData("<body tabindex='0'><p>First.</p></body>", false)]
    [InlineData("<body tabindex='0'><p>First.</p></body>", true)]
    [InlineData("<body tabindex='0'><img alt='Winter sale' width='10' height='10'></body>", false)]
    [InlineData("<body tabindex='0'><p>First. <a href='https://example.com/'>Link</a></p><script>document.querySelector('a').focus()</script></body>", false)]
    public void ReturnScriptPostsItsEntryWhenItIsDone(string html, bool again)
    {
        var posted = new System.Collections.Generic.List<string>();
        string? activeWhenPosted = null, activeAfter = null;

        WithWebView2(html, async core =>
        {
            var done = new TaskCompletionSource();
            core.WebMessageReceived += async (_, e) =>
            {
                posted.Add(e.TryGetWebMessageAsString());
                activeWhenPosted = await core.ExecuteScriptAsync("document.activeElement.tagName");
                done.TrySetResult();
            };
            await core.ExecuteScriptAsync(MessageBodyFocus.ReturnScriptFor(MessageBodyFocus.EntryToken(7, 1)));
            if (again) await core.ExecuteScriptAsync(MessageBodyFocus.ReturnScriptFor(MessageBodyFocus.EntryToken(7, 3)));
            await done.Task.WaitAsync(TimeSpan.FromSeconds(10));
            // One from the window that names no entry posts nothing.
            await core.ExecuteScriptAsync(MessageBodyFocus.ReturnScript);
            await Task.Delay(300);
            activeAfter = await core.ExecuteScriptAsync("document.activeElement.tagName");
        });

        Assert.True(MessageBodyFocus.TryReadReturned(Assert.Single(posted), out var entry));
        Assert.Equal(again ? "7.3" : "7.1", entry);
        Assert.Equal(activeAfter, activeWhenPosted);
    }

    [Theory]
    [InlineData("escape")]
    [InlineData("")]
    [InlineData(null)]
    public void AKeyFromThePageIsNotAReturnThatFinished(string? message) =>
        Assert.False(MessageBodyFocus.TryReadReturned(message, out _));

    /// <summary>Focus that the open or F6 script left on the first line goes on to the body: on one line it could cut
    /// Ctrl+A short.</summary>
    [StaTheory]
    [InlineData("<body tabindex='0'><p>First.</p><p>Second.</p></body>")]
    [InlineData("<body tabindex='0'>First.\nSecond.</body>")]
    public void ReturnScriptGoesOnFromTheFirstTextToTheBody(string html)
    {
        string? before = null, active = null;

        WithWebView2(html, async core =>
        {
            before = await core.ExecuteScriptAsync(MessageBodyFocus.FocusScript + ";document.activeElement.textContent");
            await core.ExecuteScriptAsync(MessageBodyFocus.ReturnScript);
            await Task.Delay(300);
            active = await core.ExecuteScriptAsync("document.activeElement.tagName");
        });

        Assert.Equal("\"First.\"", before);
        Assert.Equal("\"BODY\"", active);
    }

    /// <summary>TRIAL: the drop script takes focus off the body, or off the first text the open script left it on, keeps it
    /// on a link, and posts its entry each time.</summary>
    [StaTheory]
    [InlineData("document.body.focus()", "BODY", false)]
    [InlineData(MessageBodyFocus.FocusScript, "BODY", false)]
    [InlineData("document.querySelector('a').focus()", "A", true)]
    public void DropReturnScriptLeavesOnlyALinkFocused(string first, string tag, bool bodyStillFocusable)
    {
        var posted = new System.Collections.Generic.List<string>();
        string? active = null, focusable = null;

        WithWebView2("<body tabindex='0'><p>First.</p><p>Second. <a href='https://example.com/'>Link</a></p></body>", async core =>
        {
            core.WebMessageReceived += (_, e) => posted.Add(e.TryGetWebMessageAsString());
            await core.ExecuteScriptAsync(first);
            await core.ExecuteScriptAsync(MessageBodyFocus.ReturnScriptFor("7.1", MessageBodyFocus.DropReturnScript));
            await core.ExecuteScriptAsync(MessageBodyFocus.ReturnScriptFor("7.2", MessageBodyFocus.DropReturnScript));
            await Task.Delay(300);
            active = await core.ExecuteScriptAsync("document.activeElement.tagName");
            focusable = await core.ExecuteScriptAsync("document.body.hasAttribute('tabindex')");
        });

        Assert.Equal(new[] { "returned:7.1", "returned:7.2" }, posted);
        Assert.Equal($"\"{tag}\"", active);
        Assert.Equal(bodyStillFocusable ? "true" : "false", focusable);
    }

    /// <summary>A link that has focus keeps it, with nothing reported in between, so Tab goes on from it.</summary>
    [StaFact]
    public void ReturnScriptLeavesALinkAlone()
    {
        string? seen = null, active = null;

        WithWebView2("<body tabindex='0'><p>First.</p><p>Second. <a href='https://example.com/'>Link</a></p></body>", async core =>
        {
            await core.ExecuteScriptAsync("window.seen=[];document.querySelector('a').focus();document.addEventListener('focus',e=>seen.push(e.target.tagName),true);");
            await core.ExecuteScriptAsync(MessageBodyFocus.ReturnScript);
            await Task.Delay(300);
            active = await core.ExecuteScriptAsync("document.activeElement.tagName");
            seen = await core.ExecuteScriptAsync("seen.join()");
        });

        Assert.Equal("\"A\"", active);
        Assert.Equal("\"\"", seen);
    }

    /// <summary>A style block in the body and a hidden pre-header are text no one sees; they are passed over.</summary>
    [StaFact]
    public void ARealWebView2_SkipsTextThatIsNotRendered()
    {
        string? active = null;

        WithWebView2(
            "<style>p{color:black}</style><span style='display:none'>Preheader</span><p>Hello there.</p>",
            async core =>
            {
                await core.ExecuteScriptAsync(MessageBodyFocus.FocusScript);
                active = await core.ExecuteScriptAsync("document.activeElement.textContent");
            });

        Assert.Equal("\"Hello there.\"", active);
    }

    /// <summary>A message with no text at all (pictures only) still takes focus, on the body.</summary>
    [StaFact]
    public void ARealWebView2_WithNoText_FocusesTheBody()
    {
        string? isBody = null;

        WithWebView2("<img alt='' width='10' height='10'>", async core =>
        {
            await core.ExecuteScriptAsync(MessageBodyFocus.FocusScript);
            isBody = await core.ExecuteScriptAsync("document.activeElement===document.body");
        });

        Assert.Equal("true", isBody);
    }

    /// <summary>When the first text is a link, the link itself takes focus, with its tabindex and focus outline untouched.</summary>
    [StaFact]
    public void ARealWebView2_FirstTextInALink_FocusesTheLink()
    {
        string? tag = null, tabindex = null, outline = null;

        WithWebView2("<p><a href='https://example.com/'>A link</a> then text.</p>", async core =>
        {
            await core.ExecuteScriptAsync(MessageBodyFocus.FocusScript);
            tag = await core.ExecuteScriptAsync("document.activeElement.tagName");
            tabindex = await core.ExecuteScriptAsync("document.activeElement.getAttribute('tabindex')");
            outline = await core.ExecuteScriptAsync("document.activeElement.style.outline");
        });

        Assert.Equal("\"A\"", tag);
        Assert.Equal("null", tabindex);
        Assert.Equal("\"\"", outline);
    }

    /// <summary>
    /// Coming back into a message (F6 out and back) leaves focus where the user had it, rather than
    /// returning to the first paragraph.
    /// </summary>
    [StaFact]
    public void ARealWebView2_FocusAlreadyInside_StaysPut()
    {
        string? active = null;

        WithWebView2("<p>First.</p><p><a id='l' href='https://example.com/'>Later link</a></p>", async core =>
        {
            await core.ExecuteScriptAsync(MessageBodyFocus.FocusScript);
            await core.ExecuteScriptAsync("document.getElementById('l').focus()");
            await core.ExecuteScriptAsync(MessageBodyFocus.FocusScript);
            active = await core.ExecuteScriptAsync("document.activeElement.id");
        });

        Assert.Equal("\"l\"", active);
    }

    /// <summary>
    /// A plain-text message has its text straight in the body. Focusing the body is what left the reader
    /// on the page title, so the first line is wrapped and focused instead: that line only, and the
    /// message's text is otherwise unchanged.
    /// </summary>
    [StaFact]
    public void ARealWebView2_PlainTextMessage_FocusesItsFirstLine()
    {
        var html = MessageBodyHtmlBuilder.BuildPlainTextHtmlDocument(
            "Lunch", "\n  Hello Kelly,\n\nSecond line.\nThird line.", note: null);
        string? isBody = null, active = null, text = null;

        WithWebView2(html, async core =>
        {
            await core.ExecuteScriptAsync(MessageBodyFocus.FocusScript);
            isBody = await core.ExecuteScriptAsync("document.activeElement===document.body");
            active = await core.ExecuteScriptAsync("document.activeElement.textContent");
            text = await core.ExecuteScriptAsync("document.body.textContent");
        });

        Assert.Equal("false", isBody);
        Assert.Equal("\"Hello Kelly,\"", active);
        Assert.Equal("\"\\n  Hello Kelly,\\n\\nSecond line.\\nThird line.\"", text);
    }

    /// <summary>HTML whose first text sits straight in the body is handled the same way.</summary>
    [StaFact]
    public void ARealWebView2_TextDirectlyInTheBody_FocusesThatText()
    {
        string? tag = null, active = null;

        WithWebView2("Hi there,<br><p>More.</p>", async core =>
        {
            await core.ExecuteScriptAsync(MessageBodyFocus.FocusScript);
            tag = await core.ExecuteScriptAsync("document.activeElement.tagName");
            active = await core.ExecuteScriptAsync("document.activeElement.textContent");
        });

        Assert.Equal("\"SPAN\"", tag);
        Assert.Equal("\"Hi there,\"", active);
    }

    /// <summary>
    /// Text that is invisible, hidden from screen readers, inert, or only zero-width filler is passed
    /// over, and an element it gave up on is left as it was.
    /// </summary>
    [StaFact]
    public void ARealWebView2_SkipsHiddenAndBlankText()
    {
        string? active = null, leftovers = null;

        WithWebView2(
            "<p style='visibility:hidden'>Invisible</p>" +
            "<p aria-hidden='true'>Hidden from readers</p>" +
            "<div inert><p>Inert</p></div>" +
            "<p>\u200B\u00AD\uFEFF</p>" +
            "<p>Real text.</p>",
            async core =>
            {
                await core.ExecuteScriptAsync(MessageBodyFocus.FocusScript);
                active = await core.ExecuteScriptAsync("document.activeElement.textContent");
                leftovers = await core.ExecuteScriptAsync("document.querySelectorAll('[tabindex]').length");
            });

        Assert.Equal("\"Real text.\"", active);
        Assert.Equal("1", leftovers);   // only the focused paragraph
    }

    // ── Shift+Tab inside a message (#1245) ───────────────────────────────────

    private const string ThreeLinks =
        "<p>Intro text.</p><p><a id='one' href='https://example.com/1'>one</a> and " +
        "<a id='two' href='mailto:x@example.com'>two</a>, <b id='mid'>middle</b>, " +
        "<a id='three' href='https://example.com/3'>three</a></p>";

    /// <summary>
    /// Whether Shift+Tab leaves the message, with focus first put where <paramref name="focus"/> puts it.
    /// The open focus script runs first, as when a message opens, so its first-text span and any body
    /// tabindex are there as they are for a reader.
    /// </summary>
    private static string? ShiftTabLeaves(string html, string focus)
    {
        string? leaves = null;
        WithWebView2(html, async core =>
        {
            // As in a window the user is typing in: the page has focus, so :focus applies.
            await core.CallDevToolsProtocolMethodAsync("Emulation.setFocusEmulationEnabled", "{\"enabled\":true}");
            await core.ExecuteScriptAsync(MessageBodyFocus.FocusScript);
            await core.ExecuteScriptAsync(focus);
            leaves = await core.ExecuteScriptAsync(MessageBodyFocus.ShiftTabLeavesScript + "()");
        });
        return leaves;
    }

    [StaFact]
    public void ARealWebView2ShiftTabOnALaterLinkStaysInTheMessage()
    {
        Assert.Equal("false", ShiftTabLeaves(ThreeLinks, "document.getElementById('three').focus()"));
        Assert.Equal("false", ShiftTabLeaves(ThreeLinks, "document.getElementById('two').focus()"));
    }

    [StaFact]
    public void ARealWebView2ShiftTabOnTheFirstLinkLeavesTheMessage() =>
        Assert.Equal("true", ShiftTabLeaves(ThreeLinks, "document.getElementById('one').focus()"));

    /// <summary>On the message's first text, focused when it opened, nothing Tab stops at comes before it.</summary>
    [StaFact]
    public void ARealWebView2ShiftTabOnTheFirstTextLeavesTheMessage() =>
        Assert.Equal("true", ShiftTabLeaves(ThreeLinks, "void 0"));

    [StaFact]
    public void ARealWebView2ShiftTabWithTheBodyFocusedLeavesTheMessage() =>
        Assert.Equal("true", ShiftTabLeaves(ThreeLinks,
            "document.body.setAttribute('tabindex','-1');document.body.focus()"));

    /// <summary>Focus on text after a link (a reader's position, focused by script) has that link before it.</summary>
    [StaFact]
    public void ARealWebView2ShiftTabOnTextAfterALinkStaysInTheMessage() =>
        Assert.Equal("false", ShiftTabLeaves(ThreeLinks,
            "const m=document.getElementById('mid');m.setAttribute('tabindex','-1');m.focus()"));

    /// <summary>Text inside the first link is not after it: the link containing it does not count as before.</summary>
    [StaFact]
    public void ARealWebView2ShiftTabOnTextInsideTheFirstLinkLeavesTheMessage() =>
        Assert.Equal("true", ShiftTabLeaves(
            "<p><a href='https://example.com/'><b id='in'>Bold link</b></a> <a href='https://example.com/2'>two</a></p>",
            "const b=document.getElementById('in');b.setAttribute('tabindex','-1');b.focus()"));

    /// <summary>Hidden and disabled elements are not Tab stops, so the first visible link is still the first.</summary>
    [StaFact]
    public void ARealWebView2HiddenAndDisabledStopsAreNotBeforeTheFirstLink() =>
        Assert.Equal("true", ShiftTabLeaves(
            "<a href='https://example.com/h' style='display:none'>hidden</a>" +
            "<a href='https://example.com/v' style='visibility:hidden'>invisible</a>" +
            "<button disabled>off</button>" +
            "<div inert><a href='https://example.com/i'>inert</a></div>" +
            "<a href='https://example.com/n' tabindex='-1'>not a stop</a>" +
            "<p><a id='first' href='https://example.com/f'>first</a> <a href='https://example.com/s'>second</a></p>",
            "document.getElementById('first').focus()"));

    /// <summary>A positive tabindex comes first in the browser's Tab order, wherever it is in the page.</summary>
    [StaFact]
    public void ARealWebView2PositiveTabIndexIsFirstInTheOrder()
    {
        const string html =
            "<p><a id='a' href='https://example.com/a'>a</a> <a id='b' href='https://example.com/b' tabindex='1'>b</a></p>";
        Assert.Equal("true", ShiftTabLeaves(html, "document.getElementById('b').focus()"));
        Assert.Equal("false", ShiftTabLeaves(html, "document.getElementById('a').focus()"));
    }

    // ── Shift+Tab with trusted keys: the script against the browser's own navigation ──

    /// <summary>What one trusted Shift+Tab did: focus before and after, relays posted, and host hand-offs.</summary>
    private sealed record ShiftTabOutcome(string Before, string After, IReadOnlyList<string?> Posted, int HandedToHost)
    {
        /// <summary>The script let the browser move, and the browser moved within the page.</summary>
        public bool MovedInPage => Posted.Count == 0 && HandedToHost == 0 && After != Before;

        /// <summary>The script relayed, and the browser did nothing of its own.</summary>
        public bool Relayed => Posted.Count == 1 && Posted[0] == "shift-tab" && HandedToHost == 0 && After == Before;

        public override string ToString() =>
            $"before={Before} after={After} posted=[{string.Join(",", Posted)}] handedToHost={HandedToHost}";
    }

    private const string DescribeFocus =
        "(()=>{const a=document.activeElement;return a?(a.id||a.tagName):'none';})()";

    private const string ShiftTabKey =
        "{\"type\":\"{0}\",\"modifiers\":8,\"key\":\"Tab\",\"code\":\"Tab\",\"windowsVirtualKeyCode\":9,\"nativeVirtualKeyCode\":9}";

    /// <summary>
    /// Loads <paramref name="html"/> with the relay installed as the windows install it,
    /// runs the open focus script and then <paramref name="setup"/>, and sends one Shift+Tab through the
    /// DevTools protocol, which the browser treats as a real key: its own focus navigation runs unless the
    /// relay prevents it. A hand-off to the host (MoveFocusRequested) is what the browser does when it
    /// thinks Shift+Tab leaves the page; the window's relay is what the script does. Exactly one of
    /// "moved within the page" and "relayed" must happen, or the two disagree.
    /// </summary>
    private static ShiftTabOutcome PressShiftTab(string html, string setup)
    {
        string before = "", after = "";
        var posted = new List<string?>();
        var handedToHost = 0;
        WithWebView2(html, async (controller, core) =>
        {
            core.WebMessageReceived += (_, args) => posted.Add(args.TryGetWebMessageAsString());
            controller.MoveFocusRequested += (_, args) => { handedToHost++; args.Handled = true; };
            await core.CallDevToolsProtocolMethodAsync("Emulation.setFocusEmulationEnabled", "{\"enabled\":true}");
            await core.ExecuteScriptAsync(
                "window.addEventListener('keydown',function(e){if(false){}" + MessageBodyFocus.ShiftTabRelay + "});");
            await core.ExecuteScriptAsync(MessageBodyFocus.FocusScript);
            await core.ExecuteScriptAsync(setup);
            await Task.Delay(200);   // selectionchange is delivered as a task of its own
            before = Unquote(await core.ExecuteScriptAsync(DescribeFocus));
            await core.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", ShiftTabKey.Replace("{0}", "rawKeyDown"));
            await core.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", ShiftTabKey.Replace("{0}", "keyUp"));
            await Task.Delay(500);
            after = Unquote(await core.ExecuteScriptAsync(DescribeFocus));
        });
        return new ShiftTabOutcome(before, after, posted, handedToHost);
    }

    private static string Unquote(string? json) => json is null ? "" : json.Trim('"');

    [StaFact]
    public void TrustedShiftTabOnALaterLinkMovesToThePreviousLink()
    {
        var outcome = PressShiftTab(ThreeLinks, "document.getElementById('three').focus()");
        Assert.True(outcome.MovedInPage, outcome.ToString());
        Assert.Equal("two", outcome.After);
    }

    [StaFact]
    public void TrustedShiftTabOnTheFirstLinkIsRelayed()
    {
        var outcome = PressShiftTab(ThreeLinks, "document.getElementById('one').focus()");
        Assert.True(outcome.Relayed, outcome.ToString());
    }

    /// <summary>The first text, focused when the message opened (tabindex -1), has no Tab stop before it.</summary>
    [StaFact]
    public void TrustedShiftTabOnTheFirstTextIsRelayed()
    {
        var outcome = PressShiftTab(ThreeLinks, "void 0");
        Assert.Equal("P", outcome.Before);
        Assert.True(outcome.Relayed, outcome.ToString());
    }

    /// <summary>Focus on text after links (tabindex -1) goes back to the link before it.</summary>
    [StaFact]
    public void TrustedShiftTabOnTextAfterALinkMovesToThatLink()
    {
        var outcome = PressShiftTab(ThreeLinks,
            "const m=document.getElementById('mid');m.setAttribute('tabindex','-1');m.focus()");
        Assert.True(outcome.MovedInPage, outcome.ToString());
        Assert.Equal("two", outcome.After);
    }

    [StaFact]
    public void TrustedShiftTabFollowsPositiveTabIndex()
    {
        const string html =
            "<p><a id='a' href='https://example.com/a'>a</a> <a id='b' href='https://example.com/b' tabindex='1'>b</a>" +
            " <a id='c' href='https://example.com/c'>c</a></p>";
        var fromA = PressShiftTab(html, "document.getElementById('a').focus()");
        Assert.True(fromA.MovedInPage, fromA.ToString());
        Assert.Equal("b", fromA.After);

        var fromB = PressShiftTab(html, "document.getElementById('b').focus()");
        Assert.True(fromB.Relayed, fromB.ToString());
    }

    private const string SelectAfterTwoLinks =
        "const r=document.createRange();r.setStart(document.getElementById('mid').firstChild,2);r.collapse(true);" +
        "const s=document.getSelection();s.removeAllRanges();s.addRange(r);";

    /// <summary>
    /// The body itself has focus (as the open focus leaves a message with no text): measured, the browser
    /// hands Shift+Tab to the window even with the selection after two links, so the script relays.
    /// </summary>
    [StaFact]
    public void TrustedShiftTabWithTheBodyFocusedIsRelayed()
    {
        var outcome = PressShiftTab(ThreeLinks,
            "document.body.setAttribute('tabindex','-1');document.body.focus();" + SelectAfterTwoLinks);
        Assert.True(outcome.Relayed, outcome.ToString());
    }

    /// <summary>
    /// A link has focus and the selection is then moved after it by script. Measured, the browser still
    /// starts from the focused link, the first, so the script relays.
    /// </summary>
    [StaFact]
    public void TrustedShiftTabStartsFromTheFocusedLinkAfterASelectionChange()
    {
        var outcome = PressShiftTab(ThreeLinks, "document.getElementById('one').focus();" + SelectAfterTwoLinks);
        Assert.True(outcome.Relayed, outcome.ToString());
    }

    /// <summary>
    /// Nothing has focus after a blur, and the selection sits after two links. Measured, the browser still
    /// starts from where focus was (the first text) and hands Shift+Tab to the window; the script relays.
    /// </summary>
    [StaFact]
    public void TrustedShiftTabWithNothingFocusedIsRelayed()
    {
        var outcome = PressShiftTab(ThreeLinks, "document.activeElement.blur();" + SelectAfterTwoLinks);
        Assert.True(outcome.Relayed, outcome.ToString());
    }

    /// <summary>Nothing has focus and nothing is selected: measured, the same.</summary>
    [StaFact]
    public void TrustedShiftTabWithNothingFocusedOrSelectedIsRelayed()
    {
        var outcome = PressShiftTab(ThreeLinks, "document.activeElement.blur();document.getSelection().removeAllRanges();");
        Assert.True(outcome.Relayed, outcome.ToString());
    }

    /// <summary>A scroller with nothing focusable inside is a Tab stop in current Chromium; the script counts it.</summary>
    [StaFact]
    public void TrustedShiftTabAgreesWithTheBrowserAboutScrollers()
    {
        // The intro text takes the open focus, so nothing inside the scroller is given a tabindex.
        const string html =
            "<p>Intro text.</p>" +
            "<div id='sc' style='height:40px;overflow:auto'><p>1</p><p>2</p><p>3</p><p>4</p><p>5</p><p>6</p></div>" +
            "<p><a id='first' href='https://example.com/f'>first</a></p>";
        var outcome = PressShiftTab(html, "document.getElementById('first').focus()");
        Assert.True(outcome.MovedInPage, outcome.ToString());
        Assert.Equal("sc", outcome.After);
    }

    /// <summary>An image map's area is a Tab stop; the script counts it.</summary>
    [StaFact]
    public void TrustedShiftTabAgreesWithTheBrowserAboutImageMaps()
    {
        const string html =
            "<img usemap='#m' width='40' height='40' alt='map' " +
            "src='data:image/gif;base64,R0lGODlhAQABAIAAAP///wAAACH5BAEAAAAALAAAAAABAAEAAAICRAEAOw=='>" +
            "<map name='m'><area id='ar' href='https://example.com/area' shape='rect' coords='0,0,20,20' alt='area'></map>" +
            "<p><a id='first' href='https://example.com/f'>first</a></p>";
        var outcome = PressShiftTab(html, "document.getElementById('first').focus()");
        Assert.True(outcome.MovedInPage, outcome.ToString());
        Assert.Equal("ar", outcome.After);
    }

    /// <summary>
    /// What Shift+Tab from the account list does (TabInto(Last) in the WebView2 control): the browser's
    /// own entry from the end lands on the last link.
    /// </summary>
    [StaFact]
    public void MoveFocusPreviousLandsOnTheLastLink()
    {
        string? active = null;
        WithWebView2(ThreeLinks, async (controller, core) =>
        {
            await core.CallDevToolsProtocolMethodAsync("Emulation.setFocusEmulationEnabled", "{\"enabled\":true}");
            controller.MoveFocus(CoreWebView2MoveFocusReason.Previous);
            await Task.Delay(500);
            active = await core.ExecuteScriptAsync(DescribeFocus);
        });
        Assert.Equal("\"three\"", active);
    }

    // ── Entering a message from its end in one focus change ─────────────────

    /// <summary>Records every focusin and focusout in the page as "in:id" / "out:id", in order.</summary>
    private const string RecordFocusChanges =
        "window.__ev=[];" +
        "const n=function(t){return t&&t.id?t.id:(t&&t.tagName?t.tagName:String(t));};" +
        "document.addEventListener('focusin',function(e){__ev.push('in:'+n(e.target));},true);" +
        "document.addEventListener('focusout',function(e){__ev.push('out:'+n(e.target));},true);";

    private const string FocusChanges = "JSON.stringify(window.__ev)";

    [StaFact]
    public void FocusLastTabStopFocusesTheLastLink()
    {
        string? result = null, active = null;
        WithWebView2(ThreeLinks, async core =>
        {
            await core.ExecuteScriptAsync(MessageBodyFocus.FocusScript);
            result = await core.ExecuteScriptAsync(MessageBodyFocus.FocusLastTabStopScript);
            active = await core.ExecuteScriptAsync(DescribeFocus);
        });
        Assert.Equal("true", result);
        Assert.Equal("\"three\"", active);
    }

    /// <summary>The last stop is the browser's: positive tabindex comes first, hidden and -1 are no stops.</summary>
    [StaFact]
    public void FocusLastTabStopFollowsTheBrowsersOrder()
    {
        string? active = null;
        WithWebView2(
            "<p><a id='b' href='https://example.com/b'>b</a> <a id='a' href='https://example.com/a' tabindex='1'>a</a>" +
            " <a id='h' href='https://example.com/h' style='display:none'>hidden</a>" +
            " <a id='n' href='https://example.com/n' tabindex='-1'>not a stop</a></p>",
            async core =>
            {
                await core.ExecuteScriptAsync(MessageBodyFocus.FocusLastTabStopScript);
                active = await core.ExecuteScriptAsync(DescribeFocus);
            });
        Assert.Equal("\"b\"", active);
    }

    /// <summary>With no Tab stop it answers false and moves nothing, and the stock entry is used.</summary>
    [StaFact]
    public void FocusLastTabStopWithNoStopTouchesNothing()
    {
        string? result = null, before = null, after = null;
        WithWebView2("<p>Only text.</p><p>More text.</p>", async core =>
        {
            await core.ExecuteScriptAsync(MessageBodyFocus.FocusScript);
            before = await core.ExecuteScriptAsync("document.activeElement.textContent");
            result = await core.ExecuteScriptAsync(MessageBodyFocus.FocusLastTabStopScript);
            after = await core.ExecuteScriptAsync("document.activeElement.textContent");
        });
        Assert.Equal("false", result);
        Assert.Equal("\"Only text.\"", before);
        Assert.Equal(before, after);
    }

    /// <summary>
    /// The browser's own entry from the end, MoveFocus(Previous), from a page whose last link had focus
    /// when Tab left it (Tab through the links to the account list, then Shift+Tab back): measured, it does
    /// not go straight to the link. This is the double "web link" screen readers said (0.8.81 build 4).
    /// </summary>
    [StaFact]
    public void MoveFocusPreviousMovesFocusMoreThanOnce()
    {
        string? events = null, active = null;
        WithWebView2(ThreeLinks, async (controller, core) =>
        {
            await core.CallDevToolsProtocolMethodAsync("Emulation.setFocusEmulationEnabled", "{\"enabled\":true}");
            await core.ExecuteScriptAsync("document.getElementById('three').focus()");
            await core.ExecuteScriptAsync(RecordFocusChanges);
            controller.MoveFocus(CoreWebView2MoveFocusReason.Previous);
            await Task.Delay(500);
            events = await core.ExecuteScriptAsync(FocusChanges);
            active = await core.ExecuteScriptAsync(DescribeFocus);
        });
        Assert.Equal("\"three\"", active);
        Assert.NotEqual("\"[]\"", events);
        Assert.Contains("out:three", events, StringComparison.Ordinal);
    }

    /// <summary>
    /// What MessageBodyWebView does instead: the last stop focused in the page, then a programmatic focus,
    /// which goes back to the page's focused element. One focus change, from the first text onto the link.
    /// </summary>
    [StaFact]
    public void LastStopThenProgrammaticFocusIsOneFocusChange()
    {
        string? events = null, active = null;
        WithWebView2(ThreeLinks, async (controller, core) =>
        {
            await core.CallDevToolsProtocolMethodAsync("Emulation.setFocusEmulationEnabled", "{\"enabled\":true}");
            await core.ExecuteScriptAsync(MessageBodyFocus.FocusScript);
            await core.ExecuteScriptAsync(RecordFocusChanges);
            await core.ExecuteScriptAsync(MessageBodyFocus.FocusLastTabStopScript);
            controller.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
            await Task.Delay(500);
            events = await core.ExecuteScriptAsync(FocusChanges);
            active = await core.ExecuteScriptAsync(DescribeFocus);
        });
        Assert.Equal("\"three\"", active);
        Assert.Equal("\"[\\\"out:P\\\",\\\"in:three\\\"]\"", events);
    }

    /// <summary>
    /// The control itself (#1245, build 4): WPF's entry from the end, TabInto(Last), as Shift+Tab from the
    /// account list or a message window's toolbar makes it, lands on the last link with one focus change,
    /// even when that link had focus before the user Tabbed out of the page.
    /// </summary>
    [StaTheory]
    [InlineData("first text")]
    [InlineData("last link")]
    public void MessageBodyWebViewEntersFromTheEndInOneFocusChange(string from)
    {
        string? events = null, active = null;
        bool? handled = null;
        WithMessageBodyWebView(ThreeLinks, async (view, _, core) =>
        {
            await core.CallDevToolsProtocolMethodAsync("Emulation.setFocusEmulationEnabled", "{\"enabled\":true}");
            await core.ExecuteScriptAsync(MessageBodyFocus.FocusScript);
            if (from == "last link") await core.ExecuteScriptAsync("document.getElementById('three').focus()");
            await core.ExecuteScriptAsync(RecordFocusChanges);
            handled = ((IKeyboardInputSink)view).TabInto(new TraversalRequest(FocusNavigationDirection.Last));
            await Task.Delay(1000);
            events = await core.ExecuteScriptAsync(FocusChanges);
            active = await core.ExecuteScriptAsync(DescribeFocus);
        });
        Assert.True(handled);
        Assert.Equal("\"three\"", active);
        Assert.Equal(from == "last link" ? "\"[]\"" : "\"[\\\"out:P\\\",\\\"in:three\\\"]\"", events);
    }

    /// <summary>
    /// The entry really hands the browser system focus: WPF focus has left the button the entry came from
    /// for the view (or for nothing, which is what WPF reports while the WebView2's own window holds
    /// focus), Win32 focus is inside the view's window, and the page has focus on its last link.
    /// Depends on the window being in the foreground.
    /// </summary>
    [StaFact(Skip = InputTests.SkipReason, SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void MessageBodyWebViewEntryGivesTheBrowserSystemFocus()
    {
        object? wpfFocused = "unset";
        bool startedOnButton = false, inView = false;
        string? active = null, pageHasFocus = null;
        WithMessageBodyWebView(ThreeLinks, async (view, button, core) =>
        {
            startedOnButton = ReferenceEquals(Keyboard.FocusedElement, button);
            ((IKeyboardInputSink)view).TabInto(new TraversalRequest(FocusNavigationDirection.Last));
            await Task.Delay(1000);
            wpfFocused = Keyboard.FocusedElement;
            inView = HostedWindowFocus.IsWithin(view);
            active = await core.ExecuteScriptAsync(DescribeFocus);
            pageHasFocus = await core.ExecuteScriptAsync("document.hasFocus()");
        }, activate: true);
        Assert.True(startedOnButton, "The test window did not take keyboard focus, so the entry was not tested.");
        Assert.True(wpfFocused is null || wpfFocused is MessageBodyWebView, $"WPF focus is on {wpfFocused}.");
        Assert.True(inView, "Win32 focus is not inside the view's window.");
        Assert.Equal("\"three\"", active);
        Assert.Equal("true", pageHasFocus);
    }

    /// <summary>
    /// The user moves on before the page answers (focus goes to another control): the entry does nothing,
    /// and focus stays where the user put it. Depends on the window being in the foreground.
    /// </summary>
    [StaFact(Skip = InputTests.SkipReason, SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void MessageBodyWebViewEntryStandsAsideWhenFocusMovesFirst()
    {
        bool startedOnButton = false, stillElsewhere = false, inView = true;
        WithMessageBodyWebView(ThreeLinks, async (view, button, core) =>
        {
            startedOnButton = ReferenceEquals(Keyboard.FocusedElement, button);
            var elsewhere = new System.Windows.Controls.Button { Content = "Elsewhere" };
            ((System.Windows.Controls.Panel)button.Parent).Children.Add(elsewhere);
            elsewhere.UpdateLayout();
            ((IKeyboardInputSink)view).TabInto(new TraversalRequest(FocusNavigationDirection.Last));
            // Synchronously, so before the page can have answered the script.
            elsewhere.Focus();
            await Task.Delay(1000);
            stillElsewhere = ReferenceEquals(Keyboard.FocusedElement, elsewhere);
            inView = HostedWindowFocus.IsWithin(view);
        }, activate: true);
        Assert.True(startedOnButton, "The test window did not take keyboard focus, so the entry was not tested.");
        Assert.True(stillElsewhere, "The entry took focus from the control the user moved to.");
        Assert.False(inView, "The entry put Win32 focus in the view after the user moved on.");
    }

    /// <summary>A page with no link is entered the stock way, and the entry still reports itself handled.</summary>
    [StaFact]
    public void MessageBodyWebViewWithNoLinkFallsBackToTheStockEntry()
    {
        bool? handled = null;
        string? text = null;
        WithMessageBodyWebView("<p>Only text.</p>", async (view, _, core) =>
        {
            handled = ((IKeyboardInputSink)view).TabInto(new TraversalRequest(FocusNavigationDirection.Last));
            await Task.Delay(1000);
            text = await core.ExecuteScriptAsync("document.body.textContent");
        });
        Assert.True(handled);
        Assert.Equal("\"Only text.\"", text);
    }

    /// <summary>Both windows that show a message use the control, and their focus handlers stand aside while it enters.</summary>
    [Theory]
    [InlineData("MainWindow")]
    [InlineData("MessageWindow")]
    public void MessageWindowsUseMessageBodyWebView(string window)
    {
        var xaml = View(window + ".xaml");
        Assert.Contains("<local:MessageBodyWebView x:Name=\"MessageBody\"", xaml);
        Assert.DoesNotContain("<wv2:WebView2", xaml);
        var handler = Method(View(window + ".xaml.cs"), "void MessageBody_GotKeyboardFocus(");
        Assert.Contains("if (MessageBody.IsEnteringFromEnd) return;", handler);
    }

    /// <summary>
    /// The compose preview opens as the reading pane opens a message (build 4: it ran only the script, so
    /// focus stayed on the window): the host's step, the script, the host's step, with the body focusable.
    /// The input-gated test below checks the result against the real window.
    /// </summary>
    [Fact]
    public void PreviewOpensWithTheReadingPanesSequence()
    {
        var code = View("MarkdownPreviewWindow.xaml.cs");
        Assert.Contains("await FocusOnOpenAsync();", Method(code, "private async void OnLoaded("));
        var open = Method(code, "private async Task FocusOnOpenAsync(");
        var first = open.IndexOf("FocusBody();", StringComparison.Ordinal);
        var script = open.IndexOf("await FocusBodyAsync();", StringComparison.Ordinal);
        Assert.True(first >= 0 && script > first, "The host's step does not come before the script.");
        Assert.True(open.IndexOf("FocusBody();", script, StringComparison.Ordinal) > script, "No host step after the script.");
        Assert.Contains("if (_focusingOnOpen) return;", Method(code, "private void PreviewBody_GotKeyboardFocus("));
        Assert.Contains("<body tabindex=\\\"0\\\">", code);
    }

    private const string TabKey =
        "{\"type\":\"{0}\",\"modifiers\":0,\"key\":\"Tab\",\"code\":\"Tab\",\"windowsVirtualKeyCode\":9,\"nativeVirtualKeyCode\":9}";

    /// <summary>
    /// Against the real preview window: once it has opened, the browser holds system focus on the body, so
    /// reading starts at the top and nothing narrower than the message is focused (#786); then one trusted
    /// Tab moves focus once, onto the first link. Depends on the window being in the foreground.
    /// </summary>
    [StaFact(Skip = InputTests.SkipReason, SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void PreviewOpensOnTheBodyAndTheFirstTabGoesToTheFirstLink()
    {
        WpfTestHost.EnsureApplication();
        var window = new MarkdownPreviewWindow("Focus test",
            "<p>Intro text.</p><p><a id='one' href='https://example.com/1'>one</a> and <a id='two' href='https://example.com/2'>two</a></p>");
        bool inPage = false;
        string? opened = null, afterTab = null, events = null;
        try
        {
            window.Show();
            window.Activate();
            var body = Assert.IsType<Microsoft.Web.WebView2.Wpf.WebView2>(window.FindName("PreviewBody"));
            RunAsync(async () =>
            {
                for (var i = 0; i < 100 && !inPage; i++)
                {
                    await Task.Delay(100);
                    if (body.CoreWebView2 is null) continue;
                    inPage = HostedWindowFocus.IsWithin(body);
                }
                await Task.Delay(1000);
                inPage = HostedWindowFocus.IsWithin(body);
                var core = body.CoreWebView2;
                if (core is null) return;
                opened = await core.ExecuteScriptAsync(DescribeFocus);
                await core.ExecuteScriptAsync(RecordFocusChanges);
                await core.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", TabKey.Replace("{0}", "rawKeyDown"));
                await core.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", TabKey.Replace("{0}", "keyUp"));
                await Task.Delay(500);
                afterTab = await core.ExecuteScriptAsync(DescribeFocus);
                events = await core.ExecuteScriptAsync(FocusChanges);
            }, TimeSpan.FromSeconds(30));
        }
        finally
        {
            window.Close();
        }
        Assert.True(inPage, "System focus is not inside the preview's WebView2 after it opened.");
        Assert.Equal("\"BODY\"", opened);
        Assert.Equal("\"one\"", afterTab);
        Assert.Equal("\"[\\\"out:BODY\\\",\\\"in:one\\\"]\"", events);
    }

    /// <summary>
    /// A shown window holding a button (where WPF focus starts, as on a toolbar) and a
    /// <see cref="MessageBodyWebView"/> showing <paramref name="html"/>. With <paramref name="activate"/> the
    /// window is brought to the foreground first, for tests that check system focus.
    /// </summary>
    private static void WithMessageBodyWebView(string html,
        Func<MessageBodyWebView, System.Windows.Controls.Button, CoreWebView2, Task> act, bool activate = false)
    {
        WpfTestHost.EnsureApplication();
        var dir = Path.Combine(Path.GetTempPath(), $"QuickMailFocus-{Guid.NewGuid():N}");
        var button = new System.Windows.Controls.Button { Content = "Before" };
        var view = new MessageBodyWebView { Height = 150 };
        var panel = new System.Windows.Controls.StackPanel();
        panel.Children.Add(button);
        panel.Children.Add(view);
        var window = new Window
        {
            WindowStyle = WindowStyle.None, ShowInTaskbar = false,
            Width = 300, Height = 200, Content = panel,
        };
        if (!activate) { window.Left = -10000; window.Top = -10000; }
        window.Show();
        if (activate) window.Activate();
        try
        {
            RunAsync(async () =>
            {
                var env = await CoreWebView2Environment.CreateAsync(null, dir);
                await view.EnsureCoreWebView2Async(env);
                var core = view.CoreWebView2;
                var done = new TaskCompletionSource<bool>();
                core.NavigationCompleted += (_, _) => done.TrySetResult(true);
                core.NavigateToString(html);
                await done.Task;
                button.Focus();
                await act(view, button, core);
            }, TimeSpan.FromSeconds(60));
        }
        finally
        {
            window.Close();
            view.Dispose();
            try { Directory.Delete(dir, recursive: true); } catch { /* WebView2 may still hold it */ }
        }
    }

    // ── Harness ───────────────────────────────────────────────────────────────

    internal static void WithWebView2(string html, Func<CoreWebView2, Task> act, string? documentCreated = null) =>
        WithWebView2(html, (_, core) => act(core), documentCreated);

    /// <param name="documentCreated">A script added to run on document creation before the page loads.</param>
    internal static void WithWebView2(string html, Func<CoreWebView2Controller, CoreWebView2, Task> act,
        string? documentCreated = null)
    {
        WpfTestHost.EnsureApplication();
        var dir = Path.Combine(Path.GetTempPath(), $"QuickMailFocus-{Guid.NewGuid():N}");
        var window = new Window
        {
            WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false,
            Width = 300, Height = 200, Left = -10000, Top = -10000,
        };
        window.Show();
        CoreWebView2Controller? controller = null;
        try
        {
            RunAsync(async () =>
            {
                var env = await CoreWebView2Environment.CreateAsync(null, dir);
                controller = await env.CreateCoreWebView2ControllerAsync(new WindowInteropHelper(window).Handle);
                controller.Bounds = new System.Drawing.Rectangle(0, 0, 300, 200);
                controller.IsVisible = true;
                var core = controller.CoreWebView2;
                if (documentCreated is not null)
                    await core.AddScriptToExecuteOnDocumentCreatedAsync(documentCreated);
                var done = new TaskCompletionSource<bool>();
                core.NavigationCompleted += (_, _) => done.TrySetResult(true);
                core.NavigateToString(html);
                await done.Task;
                controller.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
                await act(controller, core);
            }, TimeSpan.FromSeconds(60));
        }
        finally
        {
            controller?.Close();
            window.Close();
            try { Directory.Delete(dir, recursive: true); } catch { /* WebView2 may still hold it */ }
        }
    }

    internal static void RunAsync(Func<Task> operation, TimeSpan timeout)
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
            Assert.True(task.IsCompleted, "Timed out driving the WebView2.");
            task.GetAwaiter().GetResult();
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }

    private static string RepoRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "QuickMail", "Views"))) return d.FullName;
        throw new InvalidOperationException("Repo source tree not found.");
    }
}

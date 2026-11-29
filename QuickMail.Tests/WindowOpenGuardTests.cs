using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// A compose window that threw while it was built or shown did nothing and said nothing: the open runs
/// inside <c>Dispatcher.InvokeAsync</c> (#181), which keeps the exception in a task nobody observes, so
/// the only trace was a finalizer's "UnobservedTask" log line much later (#1123).
/// <see cref="WindowOpenGuard"/> is what <c>MainWindow.OpenComposeWindow</c> and the other deferred opens
/// now go through; these tests make the build and the show throw and check what the user depends on: the
/// failure is reported, it is logged, and no window is left in <c>Application.Current.Windows</c> to
/// block shutdown (#252), with no question asked on the way out by a window the user never saw.
///
/// <para>Each test runs on the test Application's own thread, the only one that can read
/// <c>Application.Windows</c>, so the leftover check is a real one. No window is shown.</para>
/// </summary>
[Collection("WpfTests")]
public class WindowOpenGuardTests
{
    /// <summary>A window whose own constructor fails after Window's has listed it with the Application.</summary>
    private sealed class ThrowingWindow : Window
    {
        public ThrowingWindow(string message) => throw new InvalidOperationException(message);
    }

    private sealed class Recorder
    {
        public readonly List<Exception> Reported = [];
        public readonly List<(string Context, Exception Error)> Logged = [];
        public void Report(Exception ex) => Reported.Add(ex);
        public void Log(string context, Exception ex) => Logged.Add((context, ex));
    }

    private static void OnApplicationThread(Action test)
    {
        WpfTestHost.EnsureApplication();
        Application.Current.Dispatcher.Invoke(test);
    }

    private static Window[] ApplicationWindows() => Application.Current.Windows.OfType<Window>().ToArray();

    [StaFact]
    public void AConstructorThatThrows_IsReportedLoggedAndLeavesNoWindow()
    {
        OnApplicationThread(() =>
        {
            var marker = $"compose build failed {Guid.NewGuid():N}";
            var before = ApplicationWindows();
            var rec = new Recorder();

            var result = WindowOpenGuard.Open<Window>("message window",
                build: () => new ThrowingWindow(marker),
                show: w => w.Show(),
                reportFailure: rec.Report,
                log: rec.Log);

            Assert.Null(result);
            var reported = Assert.Single(rec.Reported);
            Assert.Equal(marker, reported.Message);
            var logged = Assert.Single(rec.Logged);
            Assert.Contains("message window", logged.Context, StringComparison.Ordinal);
            Assert.Same(reported, logged.Error);

            // The window that threw was never handed back, but Window's constructor had already listed it.
            Assert.DoesNotContain(ApplicationWindows(), w => w is ThrowingWindow);
            Assert.Equal(before.Length, ApplicationWindows().Length);
        });
    }

    [StaFact]
    public void AShowThatThrows_IsReportedLoggedAndClosesTheWindow()
    {
        OnApplicationThread(() =>
        {
            var marker = $"compose show failed {Guid.NewGuid():N}";
            var rec = new Recorder();
            Window? built = null;
            var closed = false;

            var result = WindowOpenGuard.Open("message window",
                build: () =>
                {
                    built = new Window();
                    built.Closed += (_, _) => closed = true;
                    return built;
                },
                show: _ => throw new InvalidOperationException(marker),
                reportFailure: rec.Report,
                log: rec.Log);

            Assert.Null(result);
            Assert.Equal(marker, Assert.Single(rec.Reported).Message);
            Assert.Equal(marker, Assert.Single(rec.Logged).Error.Message);
            Assert.NotNull(built);
            // Closed fired, so anything the caller wired to it (removal from its open-window list) ran.
            Assert.True(closed, "The half-built window was not closed.");
            Assert.DoesNotContain(built, ApplicationWindows());
        });
    }

    [StaFact]
    public void AFailedOpen_LeavesWindowsThatWereAlreadyOpenAlone()
    {
        OnApplicationThread(() =>
        {
            var bystander = new Window();
            try
            {
                var rec = new Recorder();
                WindowOpenGuard.Open<Window>("message window",
                    build: () => new ThrowingWindow("boom"),
                    show: w => w.Show(),
                    reportFailure: rec.Report,
                    log: rec.Log);

                Assert.Single(rec.Reported);
                Assert.Contains(bystander, ApplicationWindows());
            }
            finally { bystander.Close(); }
        });
    }

    [StaFact]
    public void ARunThatThrows_IsReportedLoggedAndClosesItsWindow()
    {
        OnApplicationThread(() =>
        {
            var rec = new Recorder();
            Window? built = null;

            var opened = WindowOpenGuard.Run("sound tutorial", () =>
            {
                built = new Window();
                throw new InvalidOperationException("tutorial failed");
            }, rec.Report, rec.Log);

            Assert.False(opened);
            Assert.Single(rec.Reported);
            Assert.Contains("sound tutorial", Assert.Single(rec.Logged).Context, StringComparison.Ordinal);
            Assert.NotNull(built);
            Assert.DoesNotContain(built, ApplicationWindows());
        });
    }

    [StaFact]
    public void ASuccessfulOpen_ReturnsTheWindowAndReportsNothing()
    {
        OnApplicationThread(() =>
        {
            var rec = new Recorder();
            var shown = 0;

            var result = WindowOpenGuard.Open("message window",
                build: () => new Window(),
                show: _ => shown++,
                reportFailure: rec.Report,
                log: rec.Log);
            try
            {
                Assert.NotNull(result);
                Assert.Equal(1, shown);
                Assert.Empty(rec.Reported);
                Assert.Empty(rec.Logged);
                Assert.Contains(result, ApplicationWindows());
            }
            finally { result?.Close(); }
        });
    }

    /// <summary>A reply with unsaved changes, whose "Save Draft?" prompt is recorded and answered Cancel.</summary>
    private static ComposeWindow SeededReply(List<string> prompts)
    {
        var vm = new ComposeViewModel(
            new StubSmtpService(), new StubAccountService(), new StubCredentialService(),
            new StubImapMailServiceBase(), new StubTemplateService());
        vm.Seed(new ComposeModel
        {
            Kind = ComposeKind.Reply,
            To = "someone@example.com",
            Subject = "Re: Plans",
            Body = "Sounds good.\n\nOn Monday, someone wrote:\n> Plans for the week",
            InReplyToMessageId = "<plans@example.com>",
        });
        vm.Cc = "another@example.com";   // an edit, so the close asks to save
        var window = new ComposeWindow(vm, new StubContactService(), new StubTemplateService(), new StubConfigService())
        {
            WindowStyle = WindowStyle.None,
            ShowInTaskbar = false,
            ShowActivated = false,
        };
        // Stands in for the real "Save Draft?" box; Cancel keeps the window open, as the user's Cancel would.
        window.ConfirmSaveOnClose = () =>
        {
            prompts.Add("Save Draft?");
            return Task.FromResult<bool?>(null);
        };
        return window;
    }

    /// <summary>
    /// The reply the user asked for fails to show. Closing it must not ask "Save Draft?" about a window
    /// they never saw, and must actually close it: a Cancel there would leave it listed, the #252 zombie.
    /// </summary>
    [StaFact]
    public void AReplyWhoseShowThrows_ClosesWithoutTheSaveDraftPrompt()
    {
        OnApplicationThread(() =>
        {
            var prompts = new List<string>();
            var rec = new Recorder();
            ComposeWindow? built = null;
            var closed = false;

            var result = WindowOpenGuard.Open("message window",
                build: () =>
                {
                    built = SeededReply(prompts);
                    built.Closed += (_, _) => closed = true;
                    return built;
                },
                show: _ => throw new InvalidOperationException("reply show failed"),
                reportFailure: rec.Report,
                log: rec.Log,
                beforeClose: MainWindow.SkipSaveDraftPrompt);

            Assert.Null(result);
            Assert.Single(rec.Reported);
            Assert.Empty(prompts);
            Assert.True(closed, "The reply window was not closed.");
            Assert.DoesNotContain(built, ApplicationWindows());
        });
    }

    /// <summary>The control for the test above: without the hook, the leftover reply asks, and stays.</summary>
    [StaFact]
    public void WithoutTheHook_TheLeftoverReplyWouldAskAndStayOpen()
    {
        OnApplicationThread(() =>
        {
            var prompts = new List<string>();
            ComposeWindow? built = null;

            WindowOpenGuard.Open("message window",
                build: () => built = SeededReply(prompts),
                show: _ => throw new InvalidOperationException("reply show failed"),
                reportFailure: _ => { },
                log: (_, _) => { });
            try
            {
                Assert.Equal(["Save Draft?"], prompts);
                Assert.Contains(built, ApplicationWindows());
            }
            finally
            {
                MainWindow.SkipSaveDraftPrompt(built!);
                built!.Close();
            }
        });
    }
}

/// <summary>
/// <see cref="FailureReport"/>: the error box is owned by the window the user is in, and a modal box is
/// never up over a focused WebView2 message body (#676; the reason MessageSaveUi parks focus before
/// every modal). Checked through <see cref="FailureReport.ShowCore"/>, which takes the box as a delegate,
/// so no real message box is shown.
/// </summary>
[Collection("WpfTests")]
public class FailureReportTests
{
    private sealed class BodyWindow(List<string> events) : Window, IParksMessageBodyFocus
    {
        public Action? MoveFocusOutOfMessageBody()
        {
            events.Add("park");
            return () => events.Add("restore");
        }
    }

    [StaFact]
    public void FocusIsParkedBeforeTheBoxAndRestoredAfter()
    {
        var events = new List<string>();
        var owner = new BodyWindow(events);
        try
        {
            Window? shownOver = null;
            FailureReport.ShowCore("Headline.", new InvalidOperationException("boom"), owner, (o, text) =>
            {
                shownOver = o;
                events.Add("box");
                Assert.StartsWith("Headline.", text, StringComparison.Ordinal);
                Assert.Contains("InvalidOperationException: boom", text, StringComparison.Ordinal);
            });

            Assert.Equal(["park", "box", "restore"], events);
            Assert.Same(owner, shownOver);
        }
        finally { owner.Close(); }
    }

    [StaFact]
    public void FocusIsRestoredEvenWhenTheBoxFails()
    {
        var events = new List<string>();
        var owner = new BodyWindow(events);
        try
        {
            FailureReport.ShowCore("Headline.", new InvalidOperationException("boom"), owner,
                (_, _) => throw new InvalidOperationException("box failed"));

            Assert.Equal(["park", "restore"], events);
        }
        finally { owner.Close(); }
    }

    [StaFact]
    public void AWindowWithNoMessageBodyIsShownOverAsItIs()
    {
        var plain = new Window();
        try
        {
            Window? shownOver = null;
            FailureReport.ShowCore("Headline.", new InvalidOperationException("boom"), plain, (o, _) => shownOver = o);
            Assert.Same(plain, shownOver);
        }
        finally { plain.Close(); }
    }

    [StaFact]
    public void TheOwnerIsThePreferredWindow_ThenTheActiveOne_ThenTheFallback()
    {
        var preferred = new Window();
        var active = new Window();
        var other = new Window();
        var main = new Window();
        try
        {
            var visible = new HashSet<Window> { preferred, active, other, main };
            Window[] all = [other, active, preferred, main];
            bool IsVisible(Window w) => visible.Contains(w);
            bool IsActive(Window w) => ReferenceEquals(w, active);

            Assert.Same(preferred, FailureReport.ChooseOwner(preferred, all, main, IsVisible, IsActive));

            visible.Remove(preferred);   // e.g. the address book has gone
            Assert.Same(active, FailureReport.ChooseOwner(preferred, all, main, IsVisible, IsActive));
            Assert.Same(active, FailureReport.ChooseOwner(null, all, main, IsVisible, IsActive));

            visible.Remove(active);
            Assert.Same(main, FailureReport.ChooseOwner(null, all, main, IsVisible, IsActive));

            visible.Remove(main);        // minimized to the tray
            Assert.Null(FailureReport.ChooseOwner(null, all, main, IsVisible, IsActive));
        }
        finally
        {
            preferred.Close(); active.Close(); other.Close(); main.Close();
        }
    }
}

/// <summary>
/// <see cref="WindowOpenGuardTests"/> only helps if the compose opens use the guard (#1123). Neither can be
/// run without a real MainWindow, so this reads the source: the guard runs INSIDE the #181
/// <c>Dispatcher.InvokeAsync</c> delegate (outside it, the failure is back in the unobserved task), every
/// <c>ComposeWindow</c> is built in the guard's <c>build</c> delegate, failures are reported, and leftovers
/// close without the save prompt. Plain text, no WPF, so it is kept out of the <c>WpfTests</c> collection.
/// </summary>
public class ComposeOpenCallSiteTests
{
    [Fact]
    public void OpenComposeWindow_GuardsTheOpenInsideTheDeferredDelegate()
    {
        var method = MethodBody("OpenComposeWindow");

        var invoke = method.IndexOf("Dispatcher.InvokeAsync(", StringComparison.Ordinal);
        Assert.True(invoke >= 0, "OpenComposeWindow no longer defers with Dispatcher.InvokeAsync (#181).");
        var deferred = BracedBlockAfter(method, invoke);

        Assert.Contains("WindowOpenGuard.Open(", deferred, StringComparison.Ordinal);
        Assert.Contains("ReportWindowOpenFailure(", deferred, StringComparison.Ordinal);
        Assert.Contains("beforeClose: SkipSaveDraftPrompt", deferred, StringComparison.Ordinal);
        AssertEveryComposeWindowIsBuiltInTheGuard(method, deferred);
        // Nothing of the open is left outside the delegate.
        Assert.DoesNotContain("new ComposeWindow", method[..invoke], StringComparison.Ordinal);
    }

    [Fact]
    public void TheAddressBookCompose_IsGuarded()
    {
        var method = MethodBody("OpenAddressBook");

        Assert.Contains("WindowOpenGuard.Open(", method, StringComparison.Ordinal);
        Assert.Contains("ReportWindowOpenFailure(", method, StringComparison.Ordinal);
        Assert.Contains("beforeClose: SkipSaveDraftPrompt", method, StringComparison.Ordinal);
        Assert.Contains("SetInsertActionsThatMayFail(", method, StringComparison.Ordinal);
        AssertEveryComposeWindowIsBuiltInTheGuard(method, method);
    }

    private static void AssertEveryComposeWindowIsBuiltInTheGuard(string method, string scope)
    {
        var total = Regex.Count(method, @"new\s+ComposeWindow\s*\(");
        Assert.True(total > 0, "No ComposeWindow is built here any more.");

        var inBuild = 0;
        foreach (Match build in Regex.Matches(scope, @"build:\s*\(\)\s*=>\s*\{"))
            inBuild += Regex.Count(BracedBlockAfter(scope, build.Index), @"new\s+ComposeWindow\s*\(");
        Assert.Equal(total, inBuild);
    }

    /// <summary>
    /// The text of the brace-balanced block that starts at the first '{' at or after <paramref name="from"/>,
    /// skipping braces inside comments and string or character literals.
    /// </summary>
    private static string BracedBlockAfter(string source, int from)
    {
        var start = source.IndexOf('{', from);
        Assert.True(start >= 0, "No block found.");
        var depth = 0;
        for (var i = start; i < source.Length; i++)
        {
            var c = source[i];
            if (c == '/' && i + 1 < source.Length && source[i + 1] == '/')
            {
                i = source.IndexOf('\n', i);
                if (i < 0) break;
                continue;
            }
            if (c is '"' or '\'')
            {
                for (i++; i < source.Length && source[i] != c; i++)
                    if (source[i] == '\\') i++;
                continue;
            }
            if (c == '{') depth++;
            else if (c == '}' && --depth == 0)
                return source.Substring(start, i - start + 1);
        }
        Assert.Fail("Unbalanced braces.");
        return string.Empty;
    }

    private static string MethodBody(string methodName)
    {
        var path = Path.Combine(RepoRoot(), "QuickMail", "Views", "MainWindow.xaml.cs");
        Assert.True(File.Exists(path), $"{path} not found.");
        var source = File.ReadAllText(path);
        var signature = Regex.Match(source, $@"private\s+void\s+{Regex.Escape(methodName)}\s*\([^)]*\)\s*\{{");
        Assert.True(signature.Success, $"{methodName} not found in MainWindow.xaml.cs — renamed or removed?");
        return BracedBlockAfter(source, signature.Index + signature.Length - 1);
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "QuickMail", "Views")))
                return dir.FullName;
        }
        throw new InvalidOperationException($"Repo source tree not found from {AppContext.BaseDirectory}.");
    }
}

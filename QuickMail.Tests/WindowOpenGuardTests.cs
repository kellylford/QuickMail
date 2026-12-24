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
/// <c>Application.Windows</c>, so the leftover check is a real one. The exception is the on-screen test,
/// which shows a window (off screen, not activated) on its own STA thread, as window tests do.</para>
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
        public readonly List<Window?> OpenedAnyway = [];
        public readonly List<(string Context, Exception Error)> Logged = [];
        public void Report(Exception ex) => Report(ex, null);
        public void Report(Exception ex, Window? openedAnyway)
        {
            Reported.Add(ex);
            OpenedAnyway.Add(openedAnyway);
        }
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

    /// <summary>
    /// A window that got on screen and then threw is in front of the user. It is returned, not orphaned,
    /// so the address book uses it instead of opening a second one, and the report says it opened with an
    /// error rather than that it could not open.
    ///
    /// <para>Run on the Application's thread, so the guard's leftover sweep is live, and with no pumping:
    /// the window is visible but not yet loaded (Loaded comes on a later dispatcher turn), so a guard that
    /// judged "on screen" by IsLoaded alone would close it and this fails. A first version threw from the
    /// window's Loaded handler: that exception escaped the guard to the dispatcher after Show had
    /// returned, xUnit reported a FATAL ERROR and the CI run hung. A Loaded failure is therefore not the
    /// guard's to catch; it reaches App's DispatcherUnhandledException, whose box goes through SafeModal.</para>
    /// </summary>
    [StaFact]
    public void AWindowOnScreenWhenItThrew_IsReturnedAndReportedAsOpened()
    {
        OnApplicationThread(() =>
        {
            var rec = new Recorder();
            var result = WindowOpenGuard.Open("new message window",
                build: () => new Window
                {
                    Width = 40, Height = 40, Left = -4000, Top = -4000,
                    WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false,
                },
                show: w =>
                {
                    w.Show();
                    throw new InvalidOperationException("failed after show");
                },
                reportFailure: rec.Report,
                log: rec.Log);
            try
            {
                Assert.NotNull(result);
                Assert.Contains(result, ApplicationWindows());
                Assert.True(result.IsVisible, "The window that was on screen was closed.");
                Assert.Equal("failed after show", Assert.Single(rec.Reported).Message);
                Assert.Same(result, Assert.Single(rec.OpenedAnyway));
            }
            finally { result?.Close(); }
        });
    }

    /// <summary>
    /// The same for a whole open run through <see cref="WindowOpenGuard.Run"/> (the Rules Manager, the sound
    /// tutorial): a window it put on screen before throwing is handed to the report, so a window the user
    /// can see is not reported as one that could not open, and it is left open.
    /// </summary>
    [StaFact]
    public void ARunThatShowedItsWindowAndThenThrew_ReportsThatWindowAsOpened()
    {
        OnApplicationThread(() =>
        {
            var rec = new Recorder();
            Window? shown = null;
            var opened = WindowOpenGuard.Run("Rules Manager", () =>
            {
                shown = new Window
                {
                    Width = 40, Height = 40, Left = -4000, Top = -4000,
                    WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false,
                };
                shown.Show();
                throw new InvalidOperationException("failed after show");
            }, rec.Report, rec.Log);
            try
            {
                Assert.False(opened);
                Assert.NotNull(shown);
                Assert.Same(shown, Assert.Single(rec.OpenedAnyway));
                Assert.Contains(shown, ApplicationWindows());
            }
            finally { shown?.Close(); }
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
                reportFailure: (_, _) => { },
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
/// <see cref="SafeModal"/>, the one way a modal opens from a window that may host a WebView2 message body
/// (#1123, #676): the active window moves focus out of its body before the modal and gets it back after,
/// and a window that is not active is left alone. Checked through <see cref="SafeModal.RunParked"/>, which
/// takes the window's state and the modal as arguments, so no real modal is shown.
/// </summary>
[Collection("WpfTests")]
public class SafeModalTests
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
    public void TheActiveWindowsBodyFocusIsParkedBeforeTheModalAndRestoredAfter()
    {
        var events = new List<string>();
        var window = new BodyWindow(events);
        try
        {
            var result = SafeModal.RunParked(window, isActive: true, () =>
            {
                events.Add("modal");
                return 7;
            });

            Assert.Equal(7, result);
            Assert.Equal(["park", "modal", "restore"], events);
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void FocusIsRestoredEvenWhenTheModalThrows()
    {
        var events = new List<string>();
        var window = new BodyWindow(events);
        try
        {
            Assert.Throws<InvalidOperationException>(() =>
                SafeModal.RunParked<int>(window, isActive: true, () => throw new InvalidOperationException("modal failed")));
            Assert.Equal(["park", "restore"], events);
        }
        finally { window.Close(); }
    }

    /// <summary>
    /// A window that is not active does not have keyboard focus in its body, whatever WPF's focus tracking
    /// says inside it (MessageWindow reads "nothing focused" as its body). Parking it would move its focus
    /// for nothing, and restoring would pull focus back into a window the user is not in.
    /// </summary>
    [StaFact]
    public void AWindowThatIsNotActiveIsLeftAlone()
    {
        var events = new List<string>();
        var window = new BodyWindow(events);
        try
        {
            SafeModal.RunParked(window, isActive: false, () => { events.Add("modal"); return 0; });
            Assert.Equal(["modal"], events);
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void AWindowWithNoMessageBodyJustShowsTheModal()
    {
        var plain = new Window();
        try
        {
            var shown = SafeModal.RunParked(plain, isActive: true, () => true);
            Assert.True(shown);
        }
        finally { plain.Close(); }
    }

    [StaFact]
    public void AParkThatThrows_StillShowsTheModal()
    {
        var shown = false;
        var window = new ThrowingParkWindow();
        try
        {
            SafeModal.RunParked(window, isActive: true, () => shown = true);
            Assert.True(shown);
        }
        finally { window.Close(); }
    }

    private sealed class ThrowingParkWindow : Window, IParksMessageBodyFocus
    {
        public Action? MoveFocusOutOfMessageBody() => throw new InvalidOperationException("park failed");
    }

    /// <summary>
    /// When the modal closes and another window is the active one (the box was owned by another window,
    /// or the user moved on), focus is not put back into the parked window: that would pull the user
    /// back into a window they are not in.
    /// </summary>
    [StaFact]
    public void FocusIsNotPutBackIntoAWindowThatIsNoLongerActive()
    {
        var events = new List<string>();
        var window = new BodyWindow(events);
        try
        {
            SafeModal.RunParked(window, isActive: true, () => { events.Add("modal"); return 0; }, stillActive: () => false);
            Assert.Equal(["park", "modal"], events);
        }
        finally { window.Close(); }
    }

    /// <summary>
    /// A box the main window raises for a message window (Delete Permanently, Save Attachment) is owned by
    /// the window the user is in, so that window, not the main one, gets focus back when it closes. Real
    /// windows, really activated: input-gated, as every test that depends on activation is.
    /// </summary>
    [StaFact(Skip = InputTests.SkipReason, SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ABoxForASecondWindow_IsOwnedByTheWindowTheUserIsIn()
    {
        WpfTestHost.EnsureApplication();
        Application.Current.Dispatcher.Invoke(() =>
        {
            Window Make() => new()
            {
                Width = 200, Height = 120, Left = 40, Top = 40,
                WindowStyle = WindowStyle.ToolWindow, ShowInTaskbar = false,
            };
            var main = Make();
            var second = Make();
            try
            {
                main.Show();
                second.Show();
                second.Activate();
                var deadline = DateTime.UtcNow.AddSeconds(5);
                while (!second.IsActive && DateTime.UtcNow < deadline)
                {
                    var frame = new System.Windows.Threading.DispatcherFrame();
                    System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(
                        System.Windows.Threading.DispatcherPriority.Background, () => frame.Continue = false);
                    System.Windows.Threading.Dispatcher.PushFrame(frame);
                }
                Assert.True(second.IsActive, "The second window never became active.");

                Assert.Same(second, SafeModal.OwnerFor(main));
            }
            finally
            {
                second.Close();
                main.Close();
            }
        });
    }
}

/// <summary>
/// <see cref="FailureReport"/>: the text the user reads, and which window owns the box: the one the user is
/// in, never the window whose open just went wrong. The box itself goes through SafeModal (above).
/// </summary>
[Collection("WpfTests")]
public class FailureReportTests
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool EnableWindow(IntPtr hWnd, bool enable);

    /// <summary>
    /// <see cref="BodyKeyRelay.CanRun"/>: a command queued from a message body runs only in a window that is
    /// open and not disabled by a modal. Here, in the WpfTests collection, because it needs a real handle.
    /// </summary>
    [StaFact]
    public void ARelayedCommand_RunsOnlyInAWindowThatIsOpenAndEnabled()
    {
        var win = new Window();
        try
        {
            Assert.False(BodyKeyRelay.CanRun(win));   // no handle yet
            var handle = new System.Windows.Interop.WindowInteropHelper(win).EnsureHandle();
            Assert.True(BodyKeyRelay.CanRun(win));
            EnableWindow(handle, false);              // what a modal dialog does to the other windows
            Assert.False(BodyKeyRelay.CanRun(win));
            EnableWindow(handle, true);
        }
        finally { win.Close(); }
        Assert.False(BodyKeyRelay.CanRun(win));
    }

    [StaFact]
    public void TheReportNamesWhatFailedAndTheInnermostError()
    {
        Window? shownOver = null;
        string? shownText = null;
        var owner = new Window();
        try
        {
            FailureReport.ShowCore(FailureReport.WindowFailed(ReportedWindow.Reply),
                new InvalidOperationException("outer", new FormatException("inner cause")), owner,
                (o, text) => { shownOver = o; shownText = text; });

            Assert.Same(owner, shownOver);
            Assert.StartsWith("QuickMail couldn't open the reply window.", shownText, StringComparison.Ordinal);
            Assert.Contains("FormatException: inner cause", shownText, StringComparison.Ordinal);
        }
        finally { owner.Close(); }
    }

    [StaFact]
    public void ABoxThatFails_IsNotThrown()
    {
        FailureReport.ShowCore("Headline.", new InvalidOperationException("boom"), null,
            (_, _) => throw new InvalidOperationException("box failed"));
    }

    [StaFact]
    public void TheOwnerIsThePreferredWindow_ThenTheActiveOne_ThenTheFallback_NeverTheOneThatFailed()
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

            // The window that opened with an error is active, but the report is not put over it.
            Assert.Same(main, FailureReport.ChooseOwner(null, all, main, IsVisible, IsActive, exclude: active));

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
/// <see cref="WindowOpenGuardTests"/> only helps if the open paths use the guard (#1123). They cannot run
/// without a real MainWindow or MessageWindow, so this reads the source: the guard runs INSIDE the #181
/// <c>Dispatcher.InvokeAsync</c> delegate (outside it, the failure is back in the unobserved task); every
/// <c>ComposeWindow</c> is built in a guard <c>build</c> delegate; leftovers close without the save prompt;
/// and every relay out of a message body runs through a reporting path. Plain text, no WPF, so it is kept
/// out of the <c>WpfTests</c> collection.
/// </summary>
public class ComposeOpenCallSiteTests
{
    [Fact]
    public void OpenComposeWindow_GuardsTheOpenInsideTheDeferredDelegate()
    {
        var method = MethodBody("MainWindow.xaml.cs", "OpenComposeWindow");

        var invoke = method.IndexOf("Dispatcher.InvokeAsync(", StringComparison.Ordinal);
        Assert.True(invoke >= 0, "OpenComposeWindow no longer defers with Dispatcher.InvokeAsync (#181).");
        var deferred = BracedBlockAfter(method, invoke);

        Assert.Contains("WindowOpenGuard.Open(", deferred, StringComparison.Ordinal);
        Assert.Contains("ReportWindowOpenFailure(", deferred, StringComparison.Ordinal);
        Assert.Contains("beforeClose: SkipSaveDraftPrompt", deferred, StringComparison.Ordinal);
        Assert.Contains("ComposeReportedWindow(", deferred, StringComparison.Ordinal);
        AssertEveryComposeWindowIsBuiltInTheGuard(method, deferred);
        // Nothing of the open is left outside the delegate.
        Assert.DoesNotContain("new ComposeWindow", method[..invoke], StringComparison.Ordinal);
    }

    [Fact]
    public void TheAddressBookCompose_IsGuarded()
    {
        var method = MethodBody("MainWindow.xaml.cs", "OpenAddressBook");

        Assert.Contains("WindowOpenGuard.Open(", method, StringComparison.Ordinal);
        Assert.Contains("ReportWindowOpenFailure(", method, StringComparison.Ordinal);
        Assert.Contains("beforeClose: SkipSaveDraftPrompt", method, StringComparison.Ordinal);
        Assert.Contains("SetInsertActionsThatMayFail(", method, StringComparison.Ordinal);
        AssertEveryComposeWindowIsBuiltInTheGuard(method, method);
    }

    [Theory]
    [InlineData(ComposeKind.NewMessage, "new message window")]
    [InlineData(ComposeKind.Reply, "reply window")]
    [InlineData(ComposeKind.ReplyAll, "reply window")]
    [InlineData(ComposeKind.Forward, "forward window")]
    [InlineData(ComposeKind.EditDraft, "draft window")]
    public void AComposeWindowIsNamedForWhatItWrites_NotAsTheMessageWindow(ComposeKind kind, string expected)
    {
        Assert.Equal(expected, FailureReport.LogName(MainWindow.ComposeReportedWindow(kind)));
    }

    /// <summary>Each deferred helper defers AND reports: a bare InvokeAsync would hide the failure again.</summary>
    [Theory]
    [InlineData("MainWindow.xaml.cs", "RelayCommandFromBody", "Dispatcher.InvokeAsync(", "FailureReport.RunCommand(")]
    [InlineData("MainWindow.xaml.cs", "DeferWindowOpen", "Dispatcher.InvokeAsync(", "WindowOpenGuard.Run(")]
    [InlineData("MainWindow.xaml.cs", "ReportOpenFailureAsync", "await open", "ReportWindowOpenFailure(")]
    [InlineData("MessageWindow.xaml.cs", "RelayGesture", "Dispatcher.InvokeAsync(", "FailureReport.RunCommand(")]
    [InlineData("MessageWindow.xaml.cs", "RelayCommandFromBody", "Dispatcher.InvokeAsync(", "FailureReport.RunCommand(")]
    [InlineData("MessageWindow.xaml.cs", "RelayCommandPalette", "Dispatcher.InvokeAsync(", "WindowOpenGuard.Run(")]
    [InlineData("MarkdownPreviewWindow.xaml.cs", "RelayCommandPalette", "Dispatcher.InvokeAsync(", "WindowOpenGuard.Run(")]
    public void EachDeferredHelper_DefersAndReports(string file, string member, string defers, string reports)
    {
        var text = MemberText(file, member);
        var deferAt = text.IndexOf(defers, StringComparison.Ordinal);
        var reportAt = text.IndexOf(reports, StringComparison.Ordinal);
        Assert.True(deferAt >= 0, $"{member} no longer has {defers}.");
        Assert.True(reportAt > deferAt, $"{member} must report through {reports} inside what it defers.");
    }

    /// <summary>
    /// A key from the message body runs its command after WebView2's callback returns, in the main window
    /// as in a message window (whose own test raises the key).
    /// </summary>
    [Fact]
    public void MainWindowsKeyHandler_RelaysCommandsWhoseKeyCameFromTheBody()
    {
        var body = MethodBodyOf("MainWindow.xaml.cs", "async void", "OnWindowKeyDown");

        Assert.Matches(@"OriginalSource, MessageBody\)\)\s+DeferWindowOpen\(", body);
        Assert.Matches(@"OriginalSource, MessageBody\)\)\s+RelayCommandFromBody\(", body);
    }

    /// <summary>The attachment dialog belongs to the window Forward was pressed in, both ways a window forwards.</summary>
    [Fact]
    public void ForwardFromAMessageWindow_AsksFromThatWindow()
    {
        var source = Source("MainWindow.xaml.cs");

        Assert.Equal(2, Regex.Count(source, @"attachments => ShowForwardAttachmentDialogAsync\(attachments, win\)"));
        Assert.Contains("Owner = askedFrom is { IsVisible: true, WindowState: not WindowState.Minimized }", source, StringComparison.Ordinal);
    }

    /// <summary>Every command relayed out of a message body goes through one of those helpers.</summary>
    [Theory]
    [InlineData("MainWindow.xaml.cs", "msg == \"ctrl-w\"", "RelayCommandFromBody(")]
    [InlineData("MainWindow.xaml.cs", "msg == \"ctrl-shift-w\"", "RelayCommandFromBody(")]
    [InlineData("MainWindow.xaml.cs", "msg == \"ctrl-s\"", "RelayCommandFromBody(")]
    [InlineData("MainWindow.xaml.cs", "msg == \"ctrl-p\"", "RelayCommandFromBody(")]
    [InlineData("MainWindow.xaml.cs", "msg == \"ctrl-u\"", "RelayCommandFromBody(")]
    [InlineData("MainWindow.xaml.cs", "msg == \"f12\"", "RelayCommandFromBody(")]
    [InlineData("MainWindow.xaml.cs", "msg == \"ctrl-shift-p\"", "DeferWindowOpen(ReportedWindow.CommandPalette")]
    [InlineData("MessageWindow.xaml.cs", "case \"ctrl-w\":", "RelayGesture(")]
    [InlineData("MessageWindow.xaml.cs", "case \"ctrl-s\":", "RelayGesture(")]
    [InlineData("MessageWindow.xaml.cs", "case \"ctrl-p\":", "RelayGesture(")]
    [InlineData("MessageWindow.xaml.cs", "case \"ctrl-u\":", "RelayGesture(")]
    [InlineData("MessageWindow.xaml.cs", "case \"f12\":", "RelayGesture(")]
    [InlineData("MessageWindow.xaml.cs", "case \"ctrl-shift-p\":", "RelayCommandPalette()")]
    public void EveryRelayedCommand_GoesThroughAReportingHelper(string file, string handler, string helper)
    {
        var source = Source(file);
        var at = source.IndexOf(handler, StringComparison.Ordinal);
        Assert.True(at >= 0, $"{file} no longer handles {handler}.");
        // The handler's own statement: up to the next relay branch.
        var next = Regex.Match(source[(at + handler.Length)..], @"msg == ""|case ""|\};");
        var branch = source.Substring(at, handler.Length + (next.Success ? next.Index : 200));
        Assert.Contains(helper, branch, StringComparison.Ordinal);
    }

    /// <summary>
    /// From inside a message window's body the palette opens modeless, as the main window's does (#676): a
    /// modal palette over a focused WebView2 with a screen reader running is the crash #676 fixed there.
    /// </summary>
    [Fact]
    public void MessageWindowsPalette_IsModelessFromTheBody()
    {
        var body = MethodBody("MessageWindow.xaml.cs", "OpenCommandPalette");
        var branch = body.IndexOf("if (!fromMessageBody)", StringComparison.Ordinal);
        Assert.True(branch >= 0, "The branch for a palette opened outside the message body is gone.");
        var ret = body.IndexOf("return;", branch, StringComparison.Ordinal);
        Assert.True(ret > branch, "The branch for a palette opened outside the message body must return.");
        var fromBody = body[ret..];
        Assert.Contains("palette.ShowModeless();", fromBody, StringComparison.Ordinal);
        Assert.DoesNotContain("ShowDialog", fromBody, StringComparison.Ordinal);
    }

    /// <summary>
    /// After a parked dialog, focus goes back into the body the way Tab enters it (TabInto). Measured in the
    /// VM with NVDA (#1123 review), that brought NVDA back to the line the reader was on; plain WPF or
    /// Win32 focus left it on the window that had closed, reading "blank".
    /// </summary>
    [Theory]
    [InlineData("MainWindow.xaml.cs")]
    [InlineData("MessageWindow.xaml.cs")]
    public void AfterADialog_FocusReturnsTheWayTabEntersTheBody(string file)
    {
        var park = MethodBodyOf(file, "Action?", "MoveFocusOutOfMessageBody");
        Assert.Contains("return FocusMessageBodyHost;", park, StringComparison.Ordinal);
        Assert.Contains("TabInto", MethodBody(file, "FocusMessageBodyHost"), StringComparison.Ordinal);
    }

    /// <summary>Message boxes park too: the owned overload runs its box through Run.</summary>
    [Fact]
    public void MessageBoxesPark()
    {
        var source = Source("SafeModal.cs");
        var at = source.IndexOf("public static MessageBoxResult MessageBox(", StringComparison.Ordinal);
        Assert.True(at >= 0, "SafeModal.MessageBox is gone.");
        var end = source.IndexOf(';', at);
        Assert.Contains("Run(", source[at..end], StringComparison.Ordinal);
    }

    private static string MethodBodyOf(string file, string returnType, string methodName)
    {
        var source = Source(file);
        var signature = Regex.Match(source, $@"private\s+{Regex.Escape(returnType)}\s+{Regex.Escape(methodName)}\s*\([^)]*\)\s*\{{");
        Assert.True(signature.Success, $"{methodName} not found in {file}: renamed or removed?");
        return BracedBlockAfter(source, signature.Index + signature.Length - 1);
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
    /// skipping braces inside comments and string or character literals (blanked by ModalSiteTests' scanner).
    /// </summary>
    private static string BracedBlockAfter(string source, int from)
    {
        var code = ModalSiteTests.BlankCommentsAndStrings(source);
        var start = code.IndexOf('{', from);
        Assert.True(start >= 0, "No block found.");
        var depth = 0;
        for (var i = start; i < code.Length; i++)
        {
            if (code[i] == '{') depth++;
            else if (code[i] == '}' && --depth == 0)
                return source.Substring(start, i - start + 1);
        }
        Assert.Fail("Unbalanced braces.");
        return string.Empty;
    }

    private static string MethodBody(string file, string methodName)
    {
        var source = Source(file);
        var signature = Regex.Match(source, $@"private\s+void\s+{Regex.Escape(methodName)}\s*\([^)]*\)\s*\{{");
        Assert.True(signature.Success, $"{methodName} not found in {file}: renamed or removed?");
        return BracedBlockAfter(source, signature.Index + signature.Length - 1);
    }

    /// <summary>A member's text, block-bodied or expression-bodied: from its signature to the next member.</summary>
    private static string MemberText(string file, string name)
    {
        var source = Source(file);
        var signature = Regex.Match(source, $@"\n[ \t]*(private|internal|public)[^\n]*\b{Regex.Escape(name)}\s*\(");
        Assert.True(signature.Success, $"{name} not found in {file}: renamed or removed?");
        var rest = source[(signature.Index + signature.Length)..];
        var next = Regex.Match(rest, @"\n    (///|\[|private |internal |public |protected )");
        return signature.Value + (next.Success ? rest[..next.Index] : rest);
    }

    private static string Source(string file)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "QuickMail", "Views", file);
            if (File.Exists(path)) return XamlSource.ReadAllText(path);
        }
        throw new InvalidOperationException($"{file} not found from {AppContext.BaseDirectory}.");
    }
}

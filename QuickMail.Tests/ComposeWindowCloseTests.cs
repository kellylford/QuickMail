using System.Threading.Tasks;
using System.Windows;
using QuickMail.Models;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Issue #637: a compose window with unsaved changes used to refuse to close whenever the server
/// save failed — the user on airport wifi was left holding a window they could not close without
/// losing the message. The close decision now reads <see cref="ComposeViewModel.LastSaveOutcome"/>:
/// a draft kept on this computer lets the window close; only a draft that went nowhere keeps it open.
/// </summary>
[Collection("WpfTests")]
public class ComposeWindowCloseTests
{
    /// <summary>Fails like an unreachable server, after yielding like one: a real save never completes
    /// synchronously, and the close flow depends on that — its continuation runs after the Closing
    /// event has returned, so its own Close() is a fresh call rather than a re-entrant one WPF ignores.</summary>
    private sealed class YieldingUnreachableMail : StubImapMailServiceBase
    {
        public override async Task<string?> FindDraftsFolderNameAsync(System.Guid accountId, System.Threading.CancellationToken ct = default)
        {
            await Task.Yield();
            return "Drafts";
        }
        public override async Task<string> AppendDraftAsync(System.Guid accountId, ComposeModel draft, string? replaceMessageId, System.Threading.CancellationToken ct = default)
        {
            await Task.Yield();
            throw new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.HostUnreachable);
        }
    }

    /// <summary>Pumps the dispatcher until the queued continuations have run.</summary>
    private static void DoEvents()
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(
            System.Windows.Threading.DispatcherPriority.ApplicationIdle, () => frame.Continue = false);
        System.Windows.Threading.Dispatcher.PushFrame(frame);
    }

    private static (ComposeWindow Window, ComposeViewModel Vm, StubOutboxService Outbox) NewWindow(bool outboxAvailable)
    {
        // Without this the continuations after the yield land on the thread pool, where the
        // window's Close() is a cross-thread call swallowed by the async void handler.
        System.Threading.SynchronizationContext.SetSynchronizationContext(
            new System.Windows.Threading.DispatcherSynchronizationContext(System.Windows.Threading.Dispatcher.CurrentDispatcher));
        var mail = new YieldingUnreachableMail();
        var outbox = new StubOutboxService { IsAvailable = outboxAvailable };
        var vm = new ComposeViewModel(
            new StubSmtpService(),
            new StubAccountService(),
            new StubCredentialService(),
            mail,
            new StubTemplateService(),
            outbox: outbox);
        vm.SenderAccount = new AccountModel { Username = "kelly@example.com", AuthType = AuthType.OAuth2Google };
        vm.To = "someone@example.com";   // dirty, so the close prompt runs
        var window = new ComposeWindow(vm, new StubContactService(), new StubTemplateService(), new StubConfigService())
        {
            WindowStyle = WindowStyle.None,
            ShowInTaskbar = false,
            ShowActivated = false,
            ConfirmSaveOnClose = () => Task.FromResult<bool?>(true),   // the user chose Save
        };
        return (window, vm, outbox);
    }

    [StaFact]
    public void ADraftKeptOnThisComputerLetsTheWindowClose()
    {
        var (window, vm, outbox) = NewWindow(outboxAvailable: true);
        var closed = 0;
        window.Closed += (_, _) => closed++;

        window.Close();
        DoEvents();

        Assert.Equal(DraftSaveOutcome.SavedLocally, vm.LastSaveOutcome);
        Assert.Single(outbox.Enqueued);
        Assert.Equal(1, closed);
    }

    /// <summary>An untouched new message, shown, whose close question is counted and answered with <paramref name="answer"/>.</summary>
    private static (ComposeWindow Window, ComposeViewModel Vm, System.Func<int> Asked, StubOutboxService Outbox) UntouchedWindow(bool? answer)
    {
        System.Threading.SynchronizationContext.SetSynchronizationContext(
            new System.Windows.Threading.DispatcherSynchronizationContext(System.Windows.Threading.Dispatcher.CurrentDispatcher));
        var outbox = new StubOutboxService();
        var vm = new ComposeViewModel(new StubSmtpService(), new StubAccountService(), new StubCredentialService(),
            new YieldingUnreachableMail(), new StubTemplateService(), outbox: outbox);
        vm.SenderAccount = new AccountModel { Username = "kelly@example.com", AuthType = AuthType.OAuth2Google };
        var asked = 0;
        var window = new ComposeWindow(vm, new StubContactService(), new StubTemplateService(), new StubConfigService())
        {
            WindowStyle = WindowStyle.None,
            ShowInTaskbar = false,
            ShowActivated = false,
            ConfirmSaveOnClose = () => { asked++; return Task.FromResult(answer); },
        };
        window.Show();
        DoEvents();
        return (window, vm, () => asked, outbox);
    }

    private static void Discard(ComposeWindow window)
    {
        window.ConfirmSaveOnClose = () => Task.FromResult<bool?>(false);
        window.Close();
        DoEvents();
    }

    private static QuickMail.Controls.TokenizedAddressBox Box(ComposeWindow window, string name)
    {
        var box = window.FindName(name) as QuickMail.Controls.TokenizedAddressBox;
        Assert.NotNull(box);
        return box;
    }

    [StaTheory]
    [InlineData("ToBox", "dana@example.com")]
    [InlineData("CcBox", "dana@example.com")]
    [InlineData("BccBox", "dana@example.com")]
    [InlineData("ToBox", "dana@exa")]        // half typed
    // A name with no address, in each box: 0.8.84 build 3 acceptance typed a name in To, pressed
    // Escape, and the window closed without asking (3 of 3). Outlook asks.
    [InlineData("ToBox", "Dana")]
    [InlineData("CcBox", "Dana Smith")]
    [InlineData("BccBox", "Dana")]
    public void AnAddressStillBeingTypedIsAskedAboutOnClose(string boxName, string typed)
    {
        // #1305: an address typed in To and nothing else, then Escape: the window closed without asking
        // and the address was lost, because it is committed only on comma, semicolon or leaving the box.
        var (window, vm, asked, _) = UntouchedWindow(answer: null);   // Cancel: stay open
        try
        {
            Assert.False(vm.IsDirty);
            var box = Box(window, boxName);
            box.InputBox.Text = typed;

            window.Close();
            DoEvents();

            Assert.Equal(1, asked());
            Assert.True(window.IsVisible);
            // Cancel leaves the box as it was: nothing was made an address behind the question.
            Assert.Equal(typed, box.InputBox.Text);
        }
        finally { Discard(window); }
    }

    [StaFact]
    public void TheQuestionTakingFocusDoesNotMakeTheTypedTextAnAddress()
    {
        // Seen in acceptance testing of a 0.8.83 build: the "Save Draft?" box takes focus from the To
        // box, whose focus-loss commit then made the typed text an address, so Cancel came back to an
        // address rather than the text as typed. Modelled with real focus: another window is
        // activated while the question is open, as the question box is.
        var (window, vm, _, _) = UntouchedWindow(answer: null);
        var box = Box(window, "ToBox");
        var subject = window.FindName("SubjectBox") as System.Windows.Controls.TextBox;
        Assert.NotNull(subject);
        bool? focusLeft = null;
        window.ConfirmSaveOnClose = () =>
        {
            var question = new Window { Width = 200, Height = 100, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
            question.Show();
            question.Activate();
            DoEvents();   // the question's own message loop runs queued work
            // Checked after the close: an assert thrown here would escape the async void close handler.
            focusLeft = !window.IsKeyboardFocusWithin;
            question.Close();
            return Task.FromResult<bool?>(null);   // Cancel
        };
        try
        {
            window.Activate();
            box.InputBox.Focus();
            DoEvents();
            Assert.True(box.InputBox.IsKeyboardFocused);
            box.InputBox.Text = "dana@example.com";

            window.Close();
            DoEvents();

            // Otherwise focus never left the box and the test proves nothing.
            Assert.True(focusLeft);
            Assert.True(window.IsVisible);
            Assert.Equal("dana@example.com", box.InputBox.Text);
            Assert.Empty(box.GetChips());
            Assert.Equal(string.Empty, vm.To ?? string.Empty);

            // Moving to another field in the window still commits it, as Tab does.
            window.Activate();
            box.InputBox.Focus();
            DoEvents();
            subject.Focus();
            DoEvents();
            Assert.Equal(["dana@example.com"], box.GetChips().Select(c => c.EmailAddress));
        }
        finally { Discard(window); }
    }

    /// <summary>
    /// Runs an async view-model call to the end while pumping the dispatcher: the window's tests run
    /// under a DispatcherSynchronizationContext, so awaiting it directly would deadlock, its
    /// continuations queued to a dispatcher nothing is pumping. Fails rather than hangs.
    /// </summary>
    private static void RunPumped(System.Func<Task> work)
    {
        var task = work();
        var deadline = System.DateTime.UtcNow.AddSeconds(15);
        while (!task.IsCompleted && System.DateTime.UtcNow < deadline)
            DoEvents();
        Assert.True(task.IsCompleted, "the call did not finish within 15 seconds");
        task.GetAwaiter().GetResult();
    }

    [StaFact]
    public void SaveDraftSavesTheAddressThatWasBeingTyped()
    {
        // #1314: Ctrl+S, the button, the menu and the palette all run SaveDraftCommand, which used to
        // save without an address still being typed.
        var (window, vm, _, outbox) = UntouchedWindow(answer: false);
        try
        {
            Box(window, "ToBox").InputBox.Text = "dana@example.com";

            RunPumped(() => vm.SaveDraftCommand.ExecuteAsync(null));

            Assert.Contains("dana@example.com", vm.To);
            Assert.Contains("dana@example.com", Assert.Single(outbox.Enqueued).Compose.To);
            Assert.Empty(Box(window, "ToBox").InputBox.Text);
        }
        finally { Discard(window); }
    }

    [StaFact]
    public void AutoSaveLeavesTheTypingAlone()
    {
        // Committing under the caret while the user types would rewrite the box; only explicit saves do.
        var (window, vm, _, _) = UntouchedWindow(answer: false);
        try
        {
            var raised = 0;
            vm.CommitTypedAddressesRequested += () => raised++;
            vm.Subject = "Lunch";   // an edit, so auto-save really saves rather than skipping
            Box(window, "ToBox").InputBox.Text = "dana@exa";
            var before = vm.AutoSaveText;

            RunPumped(vm.AutoSaveAsync);

            Assert.NotEqual(before, vm.AutoSaveText);   // it ran
            Assert.Equal(0, raised);
            Assert.Equal("dana@exa", Box(window, "ToBox").InputBox.Text);
        }
        finally { Discard(window); }
    }

    [StaFact]
    public void YesSavesTheAddressThatWasBeingTyped()
    {
        var (window, vm, asked, outbox) = UntouchedWindow(answer: true);
        var closed = 0;
        window.Closed += (_, _) => closed++;
        try
        {
            Box(window, "ToBox").InputBox.Text = "dana@example.com";

            window.Close();
            DoEvents();

            Assert.Equal(1, asked());
            Assert.Contains("dana@example.com", vm.To);
            Assert.Equal(DraftSaveOutcome.SavedLocally, vm.LastSaveOutcome);
            Assert.Contains("dana@example.com", Assert.Single(outbox.Enqueued).Compose.To);
            Assert.Equal(1, closed);
        }
        finally { if (closed == 0) Discard(window); }
    }

    [StaTheory]
    [InlineData("")]
    [InlineData("   ")]   // only spaces: nothing was typed that could be lost
    public void ANewMessageWithNoAddressTypedClosesWithoutAsking(string typed)
    {
        var (window, _, asked, outbox) = UntouchedWindow(answer: true);
        var closed = 0;
        window.Closed += (_, _) => closed++;
        try
        {
            Box(window, "ToBox").InputBox.Text = typed;
            window.Close();
            DoEvents();

            Assert.Equal(0, asked());
            Assert.Equal(1, closed);
            Assert.Empty(outbox.Enqueued);
        }
        finally { if (closed == 0) Discard(window); }
    }

    [StaFact]
    public void ADraftThatWentNowhereKeepsTheWindowOpen()
    {
        var (window, vm, outbox) = NewWindow(outboxAvailable: false);
        var closed = 0;
        window.Closed += (_, _) => closed++;
        try
        {
            window.Close();
            DoEvents();

            Assert.Equal(DraftSaveOutcome.Failed, vm.LastSaveOutcome);
            Assert.Empty(outbox.Enqueued);
            Assert.Equal(0, closed);
        }
        finally
        {
            // Discard so the test leaves no zombie window holding the process open.
            window.ConfirmSaveOnClose = () => Task.FromResult<bool?>(false);
            window.Close();
            DoEvents();
        }
    }

    // ── File, Exit (#1323) ─────────────────────────────────────────────────────
    //
    // Exit closes each compose window and waits for it before shutting down. Shutdown closes every
    // window with its Cancel ignored, so a Yes save still running was closed from under, then called
    // Close on a window already closing ("unexpected error"), and the question was asked again.

    private static (ComposeWindow Window, ComposeViewModel Vm, System.Func<int> Asked) ExitWindow(bool? answer, bool outboxAvailable = true)
    {
        var (window, vm, _) = NewWindow(outboxAvailable);
        var asked = 0;
        window.ConfirmSaveOnClose = () => { asked++; return Task.FromResult(answer); };
        // A real box is modal and would wait forever for a press no test makes.
        window.ShowExitStopped = _ => { };
        return (window, vm, () => asked);
    }

    [StaFact]
    public void ExitYesSavesOnceThenTheWindowCloses()
    {
        var (window, vm, asked) = ExitWindow(answer: true);
        var closed = 0;
        window.Closed += (_, _) => closed++;

        var exit = window.CloseForExitAsync();
        Assert.False(exit.IsCompleted);   // waiting on the save
        // The main window closing its compose windows, or the shutdown, closes it again meanwhile.
        window.Close();
        DoEvents();

        Assert.True(exit.IsCompletedSuccessfully);
        Assert.True(exit.Result);
        Assert.Equal(1, asked());
        Assert.Equal(1, closed);
        Assert.Equal(DraftSaveOutcome.SavedLocally, vm.LastSaveOutcome);
    }

    [StaFact]
    public void ExitNoDiscardsAndCloses()
    {
        var (window, _, asked) = ExitWindow(answer: false);
        var closed = 0;
        window.Closed += (_, _) => closed++;

        var exit = window.CloseForExitAsync();
        DoEvents();

        Assert.True(exit.IsCompletedSuccessfully);
        Assert.True(exit.Result);
        Assert.Equal((1, 1), (asked(), closed));
    }

    [StaFact]
    public void ExitCancelKeepsTheWindowOpenAndStopsTheExit()
    {
        var (window, _, asked) = ExitWindow(answer: null);
        var closed = 0;
        window.Closed += (_, _) => closed++;
        try
        {
            var exit = window.CloseForExitAsync();
            DoEvents();

            Assert.True(exit.IsCompletedSuccessfully);
            Assert.False(exit.Result);
            Assert.Equal((1, 0), (asked(), closed));
        }
        finally { if (closed == 0) Discard(window); }
    }

    [StaFact]
    public void AutoSaveRunsAgainAfterCancelAtSaveDraft()
    {
        // Closing cancels auto-save before it asks; Cancel used to leave it off for good.
        var (window, vm, outbox) = NewWindow(outboxAvailable: true);
        window.ConfirmSaveOnClose = () => Task.FromResult<bool?>(null);
        var closed = 0;
        window.Closed += (_, _) => closed++;
        try
        {
            window.Close();
            DoEvents();
            Assert.Equal(0, closed);
            Assert.Empty(outbox.Enqueued);

            vm.Subject = "still writing";
            var tick = vm.AutoSaveAsync();
            DoEvents();
            Assert.True(tick.IsCompletedSuccessfully);

            Assert.Single(outbox.Enqueued);   // the server is unreachable here, so it is kept locally
        }
        finally { if (closed == 0) Discard(window); }
    }

    [StaFact]
    public void ExitYesWhoseSaveWentNowhereStopsTheExit()
    {
        var (window, _, asked) = ExitWindow(answer: true, outboxAvailable: false);
        var closed = 0;
        window.Closed += (_, _) => closed++;
        try
        {
            var exit = window.CloseForExitAsync();
            DoEvents();

            Assert.True(exit.IsCompletedSuccessfully);
            Assert.False(exit.Result);
            Assert.Equal(0, closed);
        }
        finally { if (closed == 0) Discard(window); }
    }

    [StaFact]
    public void ExitStoppedByAFailedSaveSaysSoInABoxAndOnlyThere()
    {
        var (window, vm, _) = ExitWindow(answer: true, outboxAvailable: false);
        var boxes = new System.Collections.Generic.List<string>();
        window.ShowExitStopped = boxes.Add;
        var results = new System.Collections.Generic.List<string>();
        AccessibilityHelper.AnnouncementObserver = (text, category) =>
        {
            if (category == AnnouncementCategory.Result) results.Add(text);
        };
        var closed = 0;
        window.Closed += (_, _) => closed++;
        try
        {
            var exit = window.CloseForExitAsync();
            DoEvents();

            Assert.True(exit.IsCompletedSuccessfully);
            Assert.False(exit.Result);
            var box = Assert.Single(boxes);
            Assert.StartsWith("This message could not be saved, so QuickMail is still open.", box);
            Assert.Equal(DraftSaveOutcome.Failed, vm.LastSaveOutcome);
            Assert.Empty(results);   // the box carries it; announcing it as well says it twice

            // Outside an exit, the same failure is announced as before.
            vm.Subject = "changed again";
            vm.SaveDraftCommand.Execute(null);
            DoEvents();
            Assert.NotEmpty(results);
            Assert.Single(boxes);
        }
        finally
        {
            AccessibilityHelper.AnnouncementObserver = null;
            if (closed == 0) Discard(window);
        }
    }

    [StaFact]
    public void ExitThatClosesShowsNoBox()
    {
        var (window, _, _) = ExitWindow(answer: false);
        var boxes = 0;
        window.ShowExitStopped = _ => boxes++;

        var exit = window.CloseForExitAsync();
        DoEvents();

        Assert.True(exit.Result);
        Assert.Equal(0, boxes);
    }

    [StaFact]
    public void ExitCancelShowsNoBox()
    {
        var (window, _, _) = ExitWindow(answer: null);
        var boxes = 0;
        window.ShowExitStopped = _ => boxes++;
        var closed = 0;
        window.Closed += (_, _) => closed++;
        try
        {
            var exit = window.CloseForExitAsync();
            DoEvents();

            Assert.False(exit.Result);
            Assert.Equal(0, boxes);
        }
        finally { if (closed == 0) Discard(window); }
    }

    [Theory]
    [InlineData(null, "This message could not be saved, so QuickMail is still open.")]
    [InlineData("  ", "This message could not be saved, so QuickMail is still open.")]
    public void ExitStoppedMessageWithoutAReasonIsTheSentenceAlone(string? reason, string expected) =>
        Assert.Equal(expected, ComposeWindow.ExitStoppedMessage(reason));

    [Fact]
    public void ExitStoppedMessageGivesTheReasonAfterABlankLine() =>
        Assert.Equal(
            "This message could not be saved, so QuickMail is still open." + System.Environment.NewLine
                + System.Environment.NewLine + "Draft save failed: no connection",
            ComposeWindow.ExitStoppedMessage("Draft save failed: no connection"));

    // ── A message only auto-save kept (#1349 follow-up) ────────────────────────
    //
    // Auto-save had run and nothing was typed since: closing asked nothing and the auto-saved copy
    // stayed in Drafts, though the user never chose to keep it. It now asks, as Outlook and
    // Thunderbird do, by Escape or close and by File, Exit alike.

    /// <summary>A new message auto-saved (to the Outbox, the server being out of reach) with nothing typed since.</summary>
    private static (ComposeWindow Window, ComposeViewModel Vm, System.Func<int> Asked, StubOutboxService Outbox, string Row)
        AutoSavedWindow(bool? answer)
    {
        var (window, vm, outbox) = NewWindow(outboxAvailable: true);
        var asked = 0;
        window.ConfirmSaveOnClose = () => { asked++; return Task.FromResult(answer); };
        window.ShowExitStopped = _ => { };
        var autoSave = vm.AutoSaveAsync();
        DoEvents();
        Assert.True(autoSave.IsCompleted);
        Assert.False(vm.IsDirty);
        var row = Assert.Single(outbox.Enqueued).Id;
        return (window, vm, () => asked, outbox, row);
    }

    /// <summary>Pumps the dispatcher until <paramref name="task"/> completes; its continuations run on it.</summary>
    private static void PumpUntil(Task task)
    {
        var deadline = System.DateTime.UtcNow.AddSeconds(10);
        while (!task.IsCompleted && System.DateTime.UtcNow < deadline) DoEvents();
        Assert.True(task.IsCompleted);
    }

    [StaFact]
    public void CloseAfterAutoSaveAsksAndNoRemovesTheAutoSavedCopy()
    {
        var (window, vm, asked, outbox, row) = AutoSavedWindow(answer: false);
        var closed = 0;
        window.Closed += (_, _) => closed++;

        window.Close();
        DoEvents();
        PumpUntil(vm.PendingCloseWork);

        Assert.Equal((1, 1), (asked(), closed));
        Assert.Contains(row, outbox.Removed);
    }

    [StaFact]
    public void CloseAfterAutoSaveYesKeepsTheAutoSavedCopyWithoutSavingAgain()
    {
        var (window, vm, asked, outbox, row) = AutoSavedWindow(answer: true);
        var closed = 0;
        window.Closed += (_, _) => closed++;

        window.Close();
        DoEvents();

        Assert.Equal((1, 1), (asked(), closed));
        Assert.Single(outbox.Enqueued);
        Assert.DoesNotContain(row, outbox.Removed);
        Assert.False(vm.DraftsDiscarded);
    }

    [StaFact]
    public void CloseAfterAutoSaveCancelKeepsTheWindowOpen()
    {
        var (window, _, asked, outbox, row) = AutoSavedWindow(answer: null);
        var closed = 0;
        window.Closed += (_, _) => closed++;
        try
        {
            window.Close();
            DoEvents();

            Assert.Equal((1, 0), (asked(), closed));
            Assert.DoesNotContain(row, outbox.Removed);
        }
        finally { if (closed == 0) Discard(window); }
    }

    [StaFact]
    public void ExitAfterAutoSaveAsksAndNoRemovesTheAutoSavedCopy()
    {
        var (window, vm, asked, outbox, row) = AutoSavedWindow(answer: false);
        var closed = 0;
        window.Closed += (_, _) => closed++;

        var exit = window.CloseForExitAsync();
        DoEvents();
        PumpUntil(vm.PendingCloseWork);
        PumpUntil(exit);

        Assert.True(exit.IsCompletedSuccessfully);
        Assert.True(exit.Result);
        Assert.Equal((1, 1), (asked(), closed));
        Assert.Contains(row, outbox.Removed);
    }

    [StaFact]
    public void CloseAfterAutoSaveYesWithAnAddressBeingTypedSavesIt()
    {
        // Auto-save is current, but an address typed since is not in it: Yes commits it and saves.
        var (window, vm, asked, outbox, _) = AutoSavedWindow(answer: true);
        var closed = 0;
        window.Closed += (_, _) => closed++;
        try
        {
            Box(window, "ToBox").InputBox.Text = "dana@example.com";

            window.Close();
            DoEvents();

            Assert.Equal((1, 1), (asked(), closed));
            Assert.Contains("dana@example.com", vm.To);
            Assert.Contains(outbox.Enqueued, item => item.Compose.To.Contains("dana@example.com", System.StringComparison.Ordinal));
        }
        finally { if (closed == 0) Discard(window); }
    }

    [StaFact]
    public void CloseAfterAutoSaveWhileTheSessionEndsDoesNotAsk()
    {
        // Signing out of Windows closes every window; an idle message must not hold that up.
        var (window, _, asked, outbox, row) = AutoSavedWindow(answer: false);
        var closed = 0;
        window.Closed += (_, _) => closed++;
        ComposeWindow.SessionEnding = true;
        try
        {
            window.Close();
            DoEvents();
        }
        finally { ComposeWindow.SessionEnding = false; }

        Assert.Equal((0, 1), (asked(), closed));
        Assert.DoesNotContain(row, outbox.Removed);
    }

    [StaFact]
    public void CloseAfterTheUserSavedThenAutoSaveRanDoesNotAsk()
    {
        var (window, vm, outbox) = NewWindow(outboxAvailable: true);
        var asked = 0;
        window.ConfirmSaveOnClose = () => { asked++; return Task.FromResult<bool?>(false); };
        vm.SaveDraftCommand.Execute(null);   // the user's own save, kept on this computer
        DoEvents();
        Assert.Equal(DraftSaveOutcome.SavedLocally, vm.LastSaveOutcome);
        vm.Subject = "more";
        var autoSave = vm.AutoSaveAsync();
        DoEvents();
        Assert.True(autoSave.IsCompleted);
        Assert.False(vm.IsDirty);
        var closed = 0;
        window.Closed += (_, _) => closed++;

        window.Close();
        DoEvents();

        Assert.Equal((0, 1), (asked, closed));
        Assert.Equal(2, outbox.Enqueued.Count);   // the user's row, and auto-save's beside it
    }

    [StaFact]
    public void ExitWithNothingUnsavedClosesWithoutAsking()
    {
        var (window, vm, asked) = ExitWindow(answer: true);
        vm.To = string.Empty;
        // A save leaves nothing unsaved; this one goes to the Outbox.
        vm.SaveDraftCommand.Execute(null);
        DoEvents();
        Assert.False(vm.IsDirty);
        var closed = 0;
        window.Closed += (_, _) => closed++;

        var exit = window.CloseForExitAsync();
        DoEvents();

        Assert.True(exit.Result);
        Assert.Equal((0, 1), (asked(), closed));
    }
}

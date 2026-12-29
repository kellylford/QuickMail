using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;
using AppUnderMouse = QuickMail.Tests.MouseClickInputTests.AppUnderMouse;

namespace QuickMail.Tests;

/// <summary>
/// While one message takes the place of another, the page of the one before is still there and still takes keys. A command
/// acts on the message whose page the user is on, or says that there is none yet (#1555).
/// </summary>
public partial class MessageWindowFocusInputTests
{
    private const string StillLoading = "The message is still loading.";

    // ── Commands while the page is built ────────────────────────────────────

    /// <summary>The next message has come, and its page has not. Delete must not take a message nobody has seen.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(false)]
    [InlineData(true)]
    public void DeleteBeforeTheNextPageIsOnShowDeletesNothing(bool byTheMenu) => MouseClickInputTests.Run(app =>
    {
        Open(app, 1);
        var before = Detail(app);
        using var speech = Listen(app);
        var page = AskForTheNextAndHoldItsPage(app);
        var next = Selected(app);

        RunACommand(app, byTheMenu, OsInput.VK_DELETE, 'D');

        Assert.Equal(StillLoading, Assert.Single(speech.TakeOnceQuiet()).Text);
        Assert.Empty(app.Mail.Trashed);
        Assert.True(HasWindow(app), "the window closed.");

        LetThePageBeBuilt(app, page);
        WaitForAnotherMessage(app, before);
        OsInput.PressKey(OsInput.VK_DELETE);
        app.WaitUntil(() => !app.Mail.Trashed.IsEmpty, () => "nothing was deleted; focus is in " + Where(app));
        Assert.Equal(next.MessageId, Assert.Single(app.Mail.Trashed));
    });

    /// <summary>An answer goes to the organizer, so it must be to the invitation the button is in.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void AcceptAnswersOnlyTheInvitationItsButtonIsIn() => MouseClickInputTests.Run(app =>
    {
        app.On(() => { app.Store.SeededDetail = Invitation("first"); });
        Open(app, 1);
        var before = Detail(app);
        var answered = new List<string?>();
        app.On(() =>
        {
            Windows<MessageWindow>().Single().InviteResponseRequested += (detail, _) => answered.Add(detail.CalendarInvite?.Uid);
        });
        var firstPage = TokenOfThePage(app);
        using var speech = Listen(app);
        app.On(() => { app.Store.SeededDetail = Invitation("second"); });
        var page = AskForTheNextAndHoldItsPage(app);

        PressEnterOnTheLink(app, "a[aria-label=\"Accept invitation\"]");
        Assert.Equal("Page: " + StillLoading, Assert.Single(speech.TakeOnceQuiet()).ToString());
        Assert.Empty(app.On(() => answered.ToList()));

        LetThePageBeBuilt(app, page);
        WaitForAnotherMessage(app, before);
        // A press in the page before that arrives after it has gone.
        app.On(() => Windows<MessageWindow>().Single().HandleQuickMailUri(QuickMailLinks.Build("ics-accept"), firstPage));
        app.Settle();
        Assert.Empty(app.On(() => answered.ToList()));

        PressEnterOnTheLink(app, "a[aria-label=\"Accept invitation\"]");
        app.WaitUntil(() => app.On(() => answered.Count > 0), "Accept in the new page answered nothing");
        app.Settle();
        Assert.Equal(["second"], app.On(() => answered.ToList()));
    });

    /// <summary>Load Pictures tells the sender the message was opened, so it is for the message it was chosen in only.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void LoadPicturesBeforeTheNextPageIsOnShowAllowsNone() => MouseClickInputTests.Run(app =>
    {
        app.PutAPictureInEveryMessage();
        Open(app, 1);
        var before = Detail(app);
        using var speech = Listen(app);
        app.PutAPictureInEveryMessage();   // another message, not the same one again
        var page = AskForTheNextAndHoldItsPage(app);

        PressEnterOnTheLink(app, ".qm-pictures-note a");
        Assert.Equal("Page: " + StillLoading, Assert.Single(speech.TakeOnceQuiet()).ToString());

        LetThePageBeBuilt(app, page);
        WaitForAnotherMessage(app, before);
        Assert.Equal("true", InThePage(app, "!!document.querySelector('.qm-pictures-note a')"));
        speech.TakeOnceQuiet();

        PressEnterOnTheLink(app, ".qm-pictures-note a");
        Assert.Equal("Page: Loading pictures.", Assert.Single(speech.TakeOnceQuiet()).ToString());
        Assert.Equal("false", InThePage(app, "!!document.querySelector('.qm-pictures-note a')"));
    });

    /// <summary>
    /// A key pressed in the page is queued as input, and a command chosen from a menu as the menu closes. The load that
    /// ends in the same moment goes ahead of both, and must not change what they act on.
    /// </summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(DispatcherPriority.Input)]
    [InlineData(DispatcherPriority.Render)]
    public void ACommandQueuedAsTheNextMessageComesActsOnTheOneOnShow(DispatcherPriority queuedAt) => MouseClickInputTests.Run(app =>
    {
        Open(app, 1);
        // A load asked for by a key in the page goes on at that key's own priority, behind what is queued. One asked for
        // here goes ahead.
        GoTo(app, "Header");
        var shown = Selected(app);
        var loading = AskForTheNext(app);

        app.On(() =>
        {
            var window = Windows<MessageWindow>().Single();
            window.Dispatcher.InvokeAsync(() => ((MessageWindowViewModel)window.DataContext).DeleteMessageCommand.Execute(null), queuedAt);
            app.Store.HoldDetails = null;
            loading.SetResult();
        });
        app.WaitUntil(() => !app.Mail.Trashed.IsEmpty, "nothing was deleted");

        Assert.Equal(shown.MessageId, Assert.Single(app.Mail.Trashed));
    });

    /// <summary>The same at the other end: pressed in the page before, and run once the new page has loaded.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ACommandQueuedAsTheNextPageLoadsActsOnNothing() => MouseClickInputTests.Run(app =>
    {
        Open(app, 1);
        var before = Detail(app);
        using var speech = Listen(app);
        var page = AskForTheNextAndHoldItsPage(app);
        app.On(() =>
        {
            var window = Windows<MessageWindow>().Single();
            var queued = false;
            BodyOf(window).CoreWebView2.NavigationCompleted += (_, _) =>
            {
                if (queued) return;
                queued = true;
                window.Dispatcher.InvokeAsync(() => ((MessageWindowViewModel)window.DataContext).DeleteMessageCommand.Execute(null),
                                              DispatcherPriority.Input);
            };
        });

        LetThePageBeBuilt(app, page);
        WaitForAnotherMessage(app, before);

        Assert.Equal(StillLoading, Assert.Single(speech.TakeOnceQuiet()).Text);
        Assert.Empty(app.Mail.Trashed);
        CheckEndReachesThePage(app);
    });

    /// <summary>
    /// A page that takes longer than its grace period to finish. Its message has none until the page is there, and takes
    /// commands from then on without waiting for the rest of it.
    /// </summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void APageThatIsSlowToFinishTakesCommandsOnceItIsThere() => MouseClickInputTests.Run(app =>
    {
        Open(app, 1);
        var before = Detail(app);
        var page = AskForTheNextAndHoldItsPage(app);
        var next = Selected(app);
        bool? tookCommandsBefore = null;
        var slow = In(app, w => BodyOf(w).CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(
            "var qmUntil=Date.now()+7000;while(Date.now()<qmUntil){}"));
        app.WaitUntil(() => slow.IsCompleted, "setup: the page could not be slowed");
        app.On(() =>
        {
            var window = Windows<MessageWindow>().Single();
            BodyOf(window).CoreWebView2.ContentLoading += (_, _) => tookCommandsBefore ??= Shown(window) is not null;
        });

        LetThePageBeBuilt(app, page);
        app.WaitUntil(() => In(app, Shown) is not null, () => "the next message never took commands", seconds: 20);

        Assert.False(app.On(() => tookCommandsBefore), "the next message took commands before its page was there");
        Assert.Equal(next.MessageId, In(app, Shown)!.MessageId);
        app.WaitUntil(() => app.IsAMessageWindowsBodyOpen, () => "the slow message was not gone into; focus is in " + Where(app), seconds: 30);
        app.Settle();
        Assert.NotSame(before, Detail(app));
        CheckEndReachesThePage(app);
    });

    // ── Leaving while a message loads ───────────────────────────────────────

    /// <summary>With nothing on show yet, the user is waiting for the message, and gets it whenever they are back.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(true)]
    [InlineData(false)]
    public void TheFirstMessageIsReadAfterLeavingWhileItLoads(bool comesWhileAway) => MouseClickInputTests.Run(app =>
    {
        ListTheMessages(app);
        var message = app.ListedMessage(1);
        app.SelectInTheList(message);
        app.FocusMessageRow(message);
        app.Settle();
        var loading = app.HoldEveryLoad();
        OsInput.PressKey(OsInput.VK_RETURN);
        app.WaitUntil(() => app.IsAMessageWindowActive && IsLoading(app), "setup: Enter did not open a window that is loading");
        app.Settle();

        LeaveForAnotherProgramAndBack(app, () =>
        {
            if (!comesWhileAway) return;
            app.LetGo(loading);
            app.WaitUntil(() => !IsLoading(app), () => "the message did not come", seconds: 20);
            app.Settle();
        });
        if (!comesWhileAway) app.LetGo(loading);

        WaitForAnotherMessage(app, before: null);
        CheckEndReachesThePage(app);
    });

    /// <summary>Said to a window the user is not in, it would be lost. It waits, and is said once.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ALoadThatFailsWhileTheUserIsAwayIsReportedWhenTheyAreBack() => MouseClickInputTests.Run(app =>
    {
        Open(app, 1);
        using var speech = Listen(app);
        var loading = AskForTheNext(app);
        app.Mail.NoBodies = true;

        LeaveForAnotherProgramAndBack(app, () =>
        {
            app.LetGo(loading);
            app.WaitUntil(() => Detail(app) is null && !IsLoading(app), "setup: the load did not fail");
            CheckNothingSaid(speech, "a load that failed in the background");
        });

        Assert.Equal("Result: Failed to load message: no body", Assert.Single(speech.TakeOnceQuiet()).ToString());
        Assert.Equal("Header", Where(app));
    });

    // ── Marking read ────────────────────────────────────────────────────────

    /// <summary>Nobody has seen it, so it stays unread. Its header fields are there, and commands act on it.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void AMessageThatCannotBeShownStaysUnread() => MouseClickInputTests.Run(app =>
    {
        Open(app, 1);
        using var speech = Listen(app);
        In(app, w => w.BrowserStarting = () => Task.FromException(new InvalidOperationException("no browser")));
        EndTheBrowser(app);
        app.WaitUntil(() => Where(app) == "Header", () => "setup: focus is in " + Where(app), seconds: 15);
        speech.TakeOnceQuiet();

        OsInput.PressAltKey(OsInput.VK_RIGHT);
        Assert.Equal("Result: The message can't be shown. QuickMail could not start its browser.",
                     Assert.Single(speech.TakeOnceQuiet()).ToString());
        var next = Selected(app);
        Assert.False(app.On(() => next.IsRead), "a message that was not shown was marked read");

        OsInput.PressKey(OsInput.VK_DELETE);
        app.WaitUntil(() => !app.Mail.Trashed.IsEmpty, () => "nothing was deleted; focus is in " + Where(app));
        Assert.Equal(next.MessageId, Assert.Single(app.Mail.Trashed));
    });

    /// <summary>The user went on before it was on show.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void AMessagePassedByBeforeItWasOnShowStaysUnread() => MouseClickInputTests.Run(app =>
    {
        Open(app, 0);
        var page = AskForTheNextAndHoldItsPage(app);
        var passed = Selected(app);
        var before = Detail(app);

        OsInput.PressAltKey(OsInput.VK_RIGHT);
        app.WaitUntil(() => !ReferenceEquals(Detail(app), before), "setup: the message after did not come");
        LetThePageBeBuilt(app, page);
        WaitForAnotherMessage(app, before);

        Assert.False(app.On(() => passed.IsRead), "a message that was passed by was marked read");
        Assert.True(app.On(() => ((MessageWindowViewModel)Windows<MessageWindow>().Single().DataContext).SelectedMessage!.IsRead),
                    "the message on show was not marked read");
    });

    // ── What is said, and where ─────────────────────────────────────────────

    /// <summary>In the page when focus is there, where one raised on the window can be lost.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("Body", "Page: ")]
    [InlineData("Header", "Result: ")]
    public void ACommandWithNothingToDoSaysSoWhereFocusIs(string pane, string where) => MouseClickInputTests.Run(app =>
    {
        Open(app, 1);
        GoTo(app, pane);
        using var speech = Listen(app);

        OsInput.PressAltKey(OsInput.VK_A);
        Assert.Equal(where + "No attachments.", Assert.Single(speech.TakeOnceQuiet()).ToString());

        // No account here has an Archive folder.
        RunFromThePalette(app, "Move to Archive");
        var said = Assert.Single(speech.TakeOnceQuiet()).ToString();
        Assert.StartsWith(where, said, StringComparison.Ordinal);
        Assert.Contains("Archive", said, StringComparison.Ordinal);
    });

    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("Body", "Page: ")]
    [InlineData("Header", "Result: ")]
    public void WatchingAConversationIsSaidWhereFocusIs(string pane, string where) => MouseClickInputTests.Run(app =>
    {
        Open(app, 1);
        GoTo(app, pane);
        using var speech = Listen(app);

        OsInput.PressKeyWith(OsInput.VK_W, ctrl: true, shift: true);

        Assert.StartsWith(where, Assert.Single(speech.TakeOnceQuiet()).ToString(), StringComparison.Ordinal);
    }, withManagers: true);

    // ── Showing it again ────────────────────────────────────────────────────

    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void AMessageThatDidNotLoadCanBeAskedForAgain() => MouseClickInputTests.Run(app =>
    {
        Open(app, 1);
        app.Mail.NoBodies = true;
        OsInput.PressAltKey(OsInput.VK_RIGHT);
        app.WaitUntil(() => Where(app) == "Header", () => "setup: focus is in " + Where(app));
        app.Settle();
        var asked = Selected(app);
        app.Mail.NoBodies = false;

        ShowTheMessageAgain(app);
        WaitForAnotherMessage(app, before: null);

        Assert.Same(asked, In(app, Shown));
        CheckEndReachesThePage(app);
    });

    /// <summary>The same message rendered again, and the page could not be built. Before, this was only logged.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void APageThatCannotBeBuiltAgainIsReported() => MouseClickInputTests.Run(app =>
    {
        Open(app, 1);
        using var speech = Listen(app);
        In(app, w => w.MessagePageStarting = () => Task.FromException(new InvalidOperationException("no page")));

        OsInput.PressKeyWith((ushort)'H', ctrl: true, shift: true);
        app.WaitUntil(() => Where(app) == "Header", () => "focus is in " + Where(app));
        Assert.Contains("Failed to load message: no page", speech.TakeOnceQuiet().Select(s => s.Text));

        In(app, w => w.MessagePageStarting = null);
        ShowTheMessageAgain(app);
        app.WaitUntil(() => app.IsAMessageWindowsBodyOpen, () => "the message was not shown again; focus is in " + Where(app), seconds: 20);
        app.Settle();
        CheckEndReachesThePage(app);
    });

    /// <summary>The page's own failure can come first, and must not take the place of the reason, or add to it.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ABrowserThatStopsAsAPageIsBuiltIsReportedAsThat() => MouseClickInputTests.Run(app =>
    {
        Open(app, 1);
        using var speech = Listen(app);
        In(app, w => w.MessagePageStarting = () =>
        {
            w.MessagePageStarting = null;
            using var process = Process.GetProcessById((int)BodyOf(w).CoreWebView2.BrowserProcessId);
            process.Kill();
            Assert.True(process.WaitForExit(10_000), "setup: the browser did not end.");
            // What using it then throws, before the browser has said that it ended.
            return Task.FromException(new InvalidOperationException("the browser has gone"));
        });

        OsInput.PressAltKey(OsInput.VK_RIGHT);
        app.WaitUntil(() => Where(app) == "Header", () => "focus is in " + Where(app), seconds: 15);

        Assert.Equal("Result: " + Stopped, Assert.Single(speech.TakeOnceQuiet()).ToString());
    });

    // ── Closing an attached email's window ──────────────────────────────────

    /// <summary>It goes back to the message it was opened from, but only for a user who is in it.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(false)]
    [InlineData(true)]
    public void ClosingAnAttachedEmailDoesNotBringTheUserBackFromAnotherProgram(bool isAway) => MouseClickInputTests.Run(app =>
    {
        Open(app, 1);
        var from = In(app, w => w);
        app.OpenAnAttachedEmail(from);
        var attached = app.On(() => Windows<MessageWindow>().Single(w => w != from));
        app.WaitUntil(() => app.On(() => attached.IsActive) && app.IsAMessageWindowsBodyOpen, () => "setup: the attached email did not open", seconds: 20);
        app.Settle();
        var asked = 0;
        app.On(() =>
        {
            // Windows can refuse to bring a program forward, so what counts is whether it was asked to.
            from.Activated += (_, _) => asked++;
            HwndSource.FromHwnd(new WindowInteropHelper(from).Handle)!.AddHook((IntPtr _, int msg, IntPtr _, IntPtr _, ref bool _) =>
            {
                const int WM_NCACTIVATE = 0x0086;
                if (msg == WM_NCACTIVATE) asked++;
                return IntPtr.Zero;
            });
        });

        if (!isAway)
        {
            app.On(attached.Close);
            app.WaitUntil(() => app.On(() => from.IsActive), "closing the attached email did not go back to its message");
            return;
        }
        using var program = new AnotherProgram();
        program.TakeForeground();
        app.WaitUntil(() => !app.IsAMessageWindowActive, "setup: the other program never took activation");
        app.Settle();
        var before = app.On(() => asked);
        app.On(attached.Close);
        app.Settle();
        app.Settle();

        Assert.Equal(before, app.On(() => asked));
        Assert.False(app.IsAMessageWindowActive, "closing the attached email brought QuickMail forward");
    });

    // ── Helpers ─────────────────────────────────────────────────────────────

    /// <summary>Alt+Right, with the message there and its page held back, so that the page before it is still on show.</summary>
    private static TaskCompletionSource AskForTheNextAndHoldItsPage(AppUnderMouse app)
    {
        var before = Detail(app);
        var page = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        In(app, w => w.MessagePageStarting = () => page.Task);
        OsInput.PressAltKey(OsInput.VK_RIGHT);
        app.WaitUntil(() => Detail(app) is { } now && !ReferenceEquals(now, before), "setup: the next message did not come");
        app.Settle();
        return page;
    }

    private static void LetThePageBeBuilt(AppUnderMouse app, TaskCompletionSource page) => app.On(() =>
    {
        Windows<MessageWindow>().Single().MessagePageStarting = null;
        page.SetResult();
    });

    private static MailMessageSummary? Shown(MessageWindow window) => ((MessageWindowViewModel)window.DataContext).ShownMessage;

    private static MailMessageSummary Selected(AppUnderMouse app) => In(app, w => ((MessageWindowViewModel)w.DataContext).SelectedMessage!);

    private static string TokenOfThePage(AppUnderMouse app) => InThePage(app,
        $"document.querySelector('[{MessageBodyHtmlBuilder.RenderTokenAttribute}]').getAttribute('{MessageBodyHtmlBuilder.RenderTokenAttribute}')").Trim('"');

    /// <summary>Enter, with real focus on a link or button of the message.</summary>
    private static void PressEnterOnTheLink(AppUnderMouse app, string selector)
    {
        var isThere = InThePage(app, $"(function(){{var a=document.querySelector('{selector}');if(!a)return false;a.focus();return document.activeElement===a;}})()");
        Assert.True(isThere == "true", "setup: no focus on " + selector);
        OsInput.PressKey(OsInput.VK_RETURN);
        app.Settle();
    }

    private static void RunFromThePalette(AppUnderMouse app, string command)
    {
        OpenThePalette(app);
        MouseClickInputTests.Type(command);
        app.Settle();
        OsInput.PressKey(OsInput.VK_RETURN);
        app.WaitUntil(() => app.IsAMessageWindowActive, "the palette did not close");
        app.Settle();
    }

    private static MailMessageDetail Invitation(string uid) => new()
    {
        From = "Ana <ana@example.com>",
        HtmlBody = "<p>Lunch?</p>",
        CalendarInvite = new IcsModel
        {
            Uid = uid,
            Method = "REQUEST",
            Summary = "Lunch",
            Organizer = "ana@example.com",
            StartTime = new DateTime(2030, 5, 1, 12, 0, 0),
            EndTime = new DateTime(2030, 5, 1, 13, 0, 0),
        },
    };
}

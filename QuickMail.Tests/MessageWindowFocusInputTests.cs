using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;
using AppUnderMouse = QuickMail.Tests.MouseClickInputTests.AppUnderMouse;

namespace QuickMail.Tests;

/// <summary>
/// Focus in a message window, with real keys (#1555): opening, F6, Escape, menus and the palette, coming back, going from
/// message to message, and a message that can't be shown. Each is proved by what the next key does.
/// </summary>
[Collection("WpfTests")]
public partial class MessageWindowFocusInputTests
{
    private const string NoMore = "No more messages.";
    private const string Stopped =
        "The message view stopped working. To show the message again, choose Show Message Again in the command palette.";

    /// <summary>The panes F6 goes round, from the message.</summary>
    private static readonly string[] Round = ["Toolbar", "Header", "Body"];

    // ── Opening ─────────────────────────────────────────────────────────────

    /// <summary>The page has focus, and a screen reader reads it. QuickMail adds nothing over that.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void OpeningGoesIntoTheMessageAndSaysNothing() => MouseClickInputTests.Run(app =>
    {
        ListTheMessages(app);
        using var speech = app.RecordSpeech();
        app.Settle();
        speech.TakeOnceQuiet();

        PressEnterOn(app, 1);

        CheckNothingSaid(speech, "opening the message");
        CheckEndReachesThePage(app);
    });

    /// <summary>
    /// The first message in a browser is gone into once the browser has answered (#1481), and the next is not kept waiting.
    /// Someone who has gone elsewhere by then stays there.
    /// </summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyTheFirstMessageInABrowserWaitsForIt(bool goesElsewhere) => MouseClickInputTests.Run(app =>
    {
        ListTheMessages(app);
        var answer = app.HoldTheFirstEntry();
        var message = app.ListedMessage(1);
        app.SelectInTheList(message);
        app.FocusMessageRow(message);
        app.Settle();
        OsInput.PressKey(OsInput.VK_RETURN);
        app.WaitUntil(() => app.FirstEntries == 1, () => "the first message did not wait for the browser", seconds: 30);
        app.Settle();
        Assert.Equal("Body", Where(app));
        Assert.True(In(app, w => w.IsOpeningMessageBody), "the entry did not wait.");
        Assert.Equal("false", InThePage(app, FirstEntryInputTests.HasGoneToTheText));

        if (goesElsewhere)
        {
            OsInput.PressKey(OsInput.VK_F6);
            app.WaitUntil(() => Where(app) == "Toolbar", () => "F6 went to " + Where(app));
        }
        answer.SetResult();
        app.WaitUntil(() => !In(app, w => w.IsOpeningMessageBody), "the entry did not end");
        app.Settle();
        Assert.Equal(goesElsewhere ? "Toolbar" : "Body", Where(app));
        Assert.Equal(goesElsewhere ? "false" : "true", InThePage(app, FirstEntryInputTests.HasGoneToTheText));
        if (goesElsewhere) PressF6To(app, "Body", back: true);
        CheckEndReachesThePage(app);

        var before = Detail(app);
        OsInput.PressAltKey(OsInput.VK_RIGHT);
        WaitForAnotherMessage(app, before);
        CheckEndReachesThePage(app);
        Assert.Equal(1, app.FirstEntries);
    }, startsIn: MessageOpenMode.Window);

    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(OsInput.VK_RIGHT)]
    [InlineData(OsInput.VK_LEFT)]
    public void TheNextAndPreviousMessageSayNothing(ushort arrow) => MouseClickInputTests.Run(app =>
    {
        Open(app, 1);
        using var speech = Listen(app);
        var before = Detail(app);

        OsInput.PressAltKey(arrow);
        WaitForAnotherMessage(app, before);

        CheckNothingSaid(speech, "Alt and an arrow key");
        CheckEndReachesThePage(app);
    });

    /// <summary>The user has gone somewhere else while a message loads, and stays there when it comes.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("Toolbar")]
    [InlineData("Header")]
    public void AMessageThatComesLateLeavesTheUserWhereTheyWent(string pane) => MouseClickInputTests.Run(app =>
    {
        Open(app, 1);
        var before = Detail(app);
        var loading = app.HoldEveryLoad();
        OsInput.PressAltKey(OsInput.VK_RIGHT);
        app.WaitUntil(() => IsLoading(app), "setup: the next message did not start to load");
        app.Settle();
        GoTo(app, pane);
        using var speech = Listen(app);

        app.LetGo(loading);
        app.WaitUntil(() => !ReferenceEquals(Detail(app), before), "the next message did not come");

        // Nothing else would tell them, and it is the same as the main window says.
        Assert.Equal("Status: Message loaded.", Assert.Single(speech.TakeOnceQuiet()).ToString());
        Assert.Equal(pane, Where(app));
    });

    /// <summary>Alt and a letter opens a menu. That is not going anywhere, so the message still takes focus.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void AMenuOpenedAndLeftWhileAMessageLoadsDoesNotKeepTheUserOut() => MouseClickInputTests.Run(app =>
    {
        Open(app, 1);
        GoTo(app, "Header");
        var before = Detail(app);
        var loading = app.HoldEveryLoad();
        OsInput.PressAltKey(OsInput.VK_RIGHT);
        app.WaitUntil(() => IsLoading(app), "setup: the next message did not start to load");
        app.Settle();
        OpenAMenu(app, OsInput.VK_M);
        LeaveTheMenus(app);

        app.LetGo(loading);
        WaitForAnotherMessage(app, before);

        CheckEndReachesThePage(app);
    });

    // ── F6 ──────────────────────────────────────────────────────────────────

    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void F6GoesAroundBothWays() => MouseClickInputTests.Run(app =>
    {
        Open(app, 1);
        foreach (var pane in Round.Append(Round[0])) PressF6To(app, pane);
        foreach (var pane in Round.Reverse().Append("Body")) PressF6To(app, pane, back: true);
        CheckEndReachesThePage(app);
    });

    /// <summary>F6 goes on from where focus is, however it got there. It used to count its own presses.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void F6GoesOnFromAFieldReachedAnotherWay() => MouseClickInputTests.Run(app =>
    {
        Open(app, 1);
        OsInput.PressKey(OsInput.VK_TAB, shift: true);   // out of the page
        app.WaitUntil(() => FocusedName(app) == "DateField", () => "setup: Shift+Tab went to " + Where(app) + " " + FocusedName(app));
        app.Settle();

        PressF6To(app, "Body");
        CheckEndReachesThePage(app);
    });

    // ── Tab into the message ────────────────────────────────────────────────

    /// <summary>The page reports its focus, which a screen reader needs to read from there (#1571).</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(false)]
    [InlineData(true)]
    public void TabFromTheLastFieldGoesIntoTheMessage(bool fromAttachments) => MouseClickInputTests.Run(app =>
    {
        if (fromAttachments) app.AttachAFileToEveryMessage();
        Open(app, 1);
        InThePage(app, MessageReturnInputTests.Prepare);
        using var speech = Listen(app);
        OsInput.PressKey(OsInput.VK_TAB, shift: true);
        app.WaitUntil(() => Where(app) == "Header", () => "setup: Shift+Tab went to " + Where(app));
        app.Settle();
        Assert.Equal(fromAttachments, FocusedName(app) != "DateField");
        InThePage(app, "window.seen=[];");

        OsInput.PressKey(OsInput.VK_TAB);

        app.WaitUntil(() => Where(app) == "Body", () => "Tab went to " + Where(app));
        // Through the first text once: twice would be read twice.
        app.WaitUntil(() => InThePage(app, "seen.slice(-2).join()") == "\"P,BODY\"", () => "the page reported " + InThePage(app, "seen.join()"));
        app.Settle();
        Assert.Equal("1", InThePage(app, "seen.filter(t=>t==='P').length"));
        CheckNothingSaid(speech, "Tab into the message");
        CheckEndReachesThePage(app);
    });

    // ── Escape ──────────────────────────────────────────────────────────────

    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("Body", true)]
    [InlineData("Header", true)]
    [InlineData("Toolbar", false)]
    public void EscapeClosesTheWindowFromTheMessageAndItsFieldsOnly(string pane, bool closes) => MouseClickInputTests.Run(app =>
    {
        Open(app, 1);
        GoTo(app, pane);

        OsInput.PressKey(OsInput.VK_ESCAPE);
        app.Settle();
        app.Settle();

        Assert.Equal(closes, !HasWindow(app));
        if (!closes) Assert.Equal(pane, Where(app));
    });

    /// <summary>A menu's own Escape leaves the menu, and the user is where they were.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("Body")]
    [InlineData("Header")]
    [InlineData("Toolbar")]
    public void LeavingAMenuGoesBackToWhereTheUserWas(string pane) => MouseClickInputTests.Run(app =>
    {
        Open(app, 1);
        GoTo(app, pane);
        using var speech = Listen(app);

        OpenAMenu(app, OsInput.VK_N);
        LeaveTheMenus(app);

        CheckIsBackIn(app, pane);
        CheckNothingSaid(speech, "leaving the menu");
    });

    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("Body")]
    [InlineData("Header")]
    [InlineData("Toolbar")]
    public void LeavingThePaletteGoesBackToWhereTheUserWas(string pane) => MouseClickInputTests.Run(app =>
    {
        Open(app, 1);
        GoTo(app, pane);
        OpenThePalette(app);

        OsInput.PressKey(OsInput.VK_ESCAPE);
        app.WaitUntil(() => app.IsAMessageWindowActive, "the palette did not close");
        app.Settle();

        CheckIsBackIn(app, pane);
    });

    /// <summary>F6 pressed in an open menu goes on from the pane the user was in before it.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void F6InAMenuGoesOnFromWhereTheUserWas() => MouseClickInputTests.Run(app =>
    {
        Open(app, 1);
        GoTo(app, "Header");
        OpenAMenu(app, OsInput.VK_N);

        PressF6To(app, "Body");
        CheckEndReachesThePage(app);
    });

    // ── A message that comes while a menu is open ───────────────────────────

    /// <summary>
    /// The window keeps the message the menu was opened on until the menu has closed, so what is chosen from the menu acts
    /// on that one.
    /// </summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("menu")]
    [InlineData("palette")]
    public void AMessageThatComesWhileAMenuIsOpenWaitsForItToClose(string way) => MouseClickInputTests.Run(app =>
    {
        Open(app, 1);
        var before = Detail(app);
        var loading = app.HoldEveryLoad();
        OsInput.PressAltKey(OsInput.VK_RIGHT);
        app.WaitUntil(() => IsLoading(app), "setup: the next message did not start to load");
        app.Settle();
        if (way == "menu") OpenAMenu(app, OsInput.VK_M);
        else OpenThePalette(app);

        app.LetGo(loading);
        app.Settle();
        app.Settle();
        Assert.Same(before, Detail(app));

        if (way == "menu") LeaveTheMenus(app);
        else OsInput.PressKey(OsInput.VK_ESCAPE);
        WaitForAnotherMessage(app, before);
        CheckEndReachesThePage(app);
    });

    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("menu")]
    [InlineData("palette")]
    public void ACommandActsOnTheMessageItsMenuWasOpenedOn(string way) => MouseClickInputTests.Run(app =>
    {
        Open(app, 1);
        var before = Detail(app);
        var actedOn = new List<MailMessageDetail?>();
        In(app, w =>
        {
            var vm = (MessageWindowViewModel)w.DataContext;
            return vm.GrabAddressesAction = () => actedOn.Add(vm.MessageDetail);
        });
        var loading = app.HoldEveryLoad();
        OsInput.PressAltKey(OsInput.VK_RIGHT);
        app.WaitUntil(() => IsLoading(app), "setup: the next message did not start to load");
        app.Settle();
        if (way == "menu") OpenAMenu(app, OsInput.VK_M);
        else
        {
            OpenThePalette(app);
            MouseClickInputTests.Type("Grab Addresses");
        }
        app.LetGo(loading);
        app.Settle();

        OsInput.PressKey(way == "menu" ? (ushort)'G' : OsInput.VK_RETURN);
        app.WaitUntil(() => app.On(() => actedOn.Count == 1), "the command did not run");

        Assert.Same(before, app.On(() => actedOn[0]));
        WaitForAnotherMessage(app, before);
        CheckEndReachesThePage(app);
    });

    // ── A command while a message loads ─────────────────────────────────────

    /// <summary>The next message was asked for and has not come, so the page and the title are still those of the last one.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(false)]
    [InlineData(true)]
    public void DeleteBeforeTheNextMessageHasComeDeletesTheOneOnShow(bool byTheMenu) => MouseClickInputTests.Run(app =>
    {
        Open(app, 1);
        var shown = app.ListedMessage(1);
        var loading = AskForTheNext(app);

        RunACommand(app, byTheMenu, OsInput.VK_DELETE, 'D');
        app.WaitUntil(() => !app.Mail.Trashed.IsEmpty, () => "nothing was deleted; focus is in " + Where(app));
        app.LetGo(loading);
        app.Settle();

        Assert.Equal(shown.MessageId, Assert.Single(app.Mail.Trashed));
        Assert.False(HasWindow(app), "the window stayed open.");
    });

    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(false)]
    [InlineData(true)]
    public void MarkAsUnreadBeforeTheNextMessageHasComeMarksTheOneOnShow(bool byTheMenu) => MouseClickInputTests.Run(app =>
    {
        Open(app, 1);
        var before = Detail(app);
        var shown = app.ListedMessage(1);
        app.WaitUntil(() => app.On(() => shown.IsRead), "setup: opening the message did not mark it read");
        var loading = AskForTheNext(app);

        if (byTheMenu) RunACommand(app, byTheMenu: true, 0, 'U');
        else OsInput.PressKeyWith(OsInput.VK_U, ctrl: true, shift: false);
        app.WaitUntil(() => app.On(() => !shown.IsRead), "the message on show was not marked unread");

        app.LetGo(loading);
        WaitForAnotherMessage(app, before);
        CheckEndReachesThePage(app);
    });

    /// <summary>With no message on show yet there is nothing to act on. The key says why, and the message still opens.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(false)]
    [InlineData(true)]
    public void DeleteBeforeTheFirstMessageHasComeSaysWhyNothingHappens(bool byTheMenu) => MouseClickInputTests.Run(app =>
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
        using var speech = app.RecordSpeech();
        speech.TakeOnceQuiet();

        RunACommand(app, byTheMenu, OsInput.VK_DELETE, 'D');

        Assert.Equal("Result: The message is still loading.", Assert.Single(speech.TakeOnceQuiet()).ToString());
        Assert.Empty(app.Mail.Trashed);
        Assert.True(HasWindow(app), "the window closed.");
        app.LetGo(loading);
        WaitForAnotherMessage(app, before: null);
        CheckEndReachesThePage(app);
    });

    /// <summary>The message that did not load is not on show, so Delete doesn't take it.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void DeleteAfterAMessageDidNotLoadSaysWhyNothingHappens() => MouseClickInputTests.Run(app =>
    {
        Open(app, 1);
        app.Mail.NoBodies = true;
        OsInput.PressAltKey(OsInput.VK_RIGHT);
        app.WaitUntil(() => Where(app) == "Header", () => "setup: focus is in " + Where(app));
        app.Settle();
        using var speech = Listen(app);

        OsInput.PressKey(OsInput.VK_DELETE);

        Assert.Equal("Result: No message is open.", Assert.Single(speech.TakeOnceQuiet()).ToString());
        Assert.Empty(app.Mail.Trashed);
        Assert.True(HasWindow(app), "the window closed.");
    });

    // ── The same message rendered again ─────────────────────────────────────

    /// <summary>The user stays where they were, and only the command's own words are said.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("Body")]
    [InlineData("Header")]
    public void ShowingPlainTextLeavesTheUserWhereTheyWere(string pane) => MouseClickInputTests.Run(app =>
    {
        Open(app, 1);
        GoTo(app, pane);
        using var speech = Listen(app);

        OsInput.PressKeyWith((ushort)'H', ctrl: true, shift: true);

        // In the page that shows it so, not in the one before, which goes and takes the words with it.
        Assert.Equal((pane == "Body" ? "Page: " : "Result: ") + "Plain text view on.",
                     Assert.Single(speech.TakeOnceQuiet()).ToString());
        CheckIsBackIn(app, pane);
    });

    // ── Coming back ─────────────────────────────────────────────────────────

    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("Body")]
    [InlineData("Header")]
    [InlineData("Toolbar")]
    public void ComingBackFromAnotherProgramGoesBackToWhereTheUserWas(string pane) => MouseClickInputTests.Run(app =>
    {
        Open(app, 1);
        GoTo(app, pane);
        using var speech = Listen(app);

        LeaveForAnotherProgramAndBack(app);

        CheckIsBackIn(app, pane);
        CheckNothingSaid(speech, "coming back");
    });

    /// <summary>Another window of QuickMail's, which is not leaving the program.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("Body")]
    [InlineData("Header")]
    public void ComingBackFromTheMainWindowGoesBackToWhereTheUserWas(string pane) => MouseClickInputTests.Run(app =>
    {
        Open(app, 1);
        GoTo(app, pane);
        app.ActivateTheMainWindow();
        app.WaitUntil(() => app.IsMainWindowActive, "setup: the main window did not get activation");
        app.Settle();

        Activate(app);

        CheckIsBackIn(app, pane);
    });

    /// <summary>A message that comes while the user is in another program doesn't take focus when they are back.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void AMessageThatCameWhileTheUserWasAwayLeavesThemWhereTheyWere() => MouseClickInputTests.Run(app =>
    {
        Open(app, 1);
        GoTo(app, "Header");
        var before = Detail(app);
        var loading = app.HoldEveryLoad();
        OsInput.PressAltKey(OsInput.VK_RIGHT);
        app.WaitUntil(() => IsLoading(app), "setup: the next message did not start to load");
        app.Settle();

        LeaveForAnotherProgramAndBack(app, () =>
        {
            app.LetGo(loading);
            app.WaitUntil(() => !ReferenceEquals(Detail(app), before), "the next message did not come");
            app.Settle();
        });

        Assert.Equal("Header", Where(app));
    });

    /// <summary>The Rules window belongs to no other, and gives focus back when it closes.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("Body")]
    [InlineData("Header")]
    [InlineData("Toolbar")]
    public void ClosingTheRulesWindowGoesBackToWhereTheUserWas(string pane) => MouseClickInputTests.Run(app =>
    {
        Open(app, 1);
        GoTo(app, pane);
        OsInput.PressKeyWith((ushort)'L', ctrl: true, shift: true);
        app.WaitUntil(() => app.On(() => Windows<UnifiedRulesWindow>().Any(w => w.IsActive)), "setup: the Rules window did not open");
        app.Settle();

        app.On(() => Windows<UnifiedRulesWindow>().Single().Close());
        app.WaitUntil(() => app.IsAMessageWindowActive, "the message window did not get activation back");
        app.Settle();

        CheckIsBackIn(app, pane);
    });

    // ── The ends of the list ────────────────────────────────────────────────

    /// <summary>Said once, where focus is, and not at all with Results off.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("Body", true, true)]
    [InlineData("Body", false, true)]
    [InlineData("Header", true, true)]
    [InlineData("Body", true, false)]
    [InlineData("Header", true, false)]
    public void PastTheLastMessageIsSaidOnce(string pane, bool atTheEnd, bool resultsAreSpoken) => MouseClickInputTests.Run(app =>
    {
        Open(app, atTheEnd ? app.ListedCount - 1 : 0);
        GoTo(app, pane);
        var before = Detail(app);
        using var speech = Listen(app);
        try
        {
            AccessibilityHelper.Configure(new ConfigModel { AnnounceResults = resultsAreSpoken });

            OsInput.PressAltKey(atTheEnd ? OsInput.VK_RIGHT : OsInput.VK_LEFT);
            app.Settle();

            var said = speech.TakeOnceQuiet().Select(s => s.ToString()).ToList();
            if (resultsAreSpoken) Assert.Equal([(pane == "Body" ? "Page: " : "Result: ") + NoMore], said);
            else Assert.Empty(said);
        }
        finally { AccessibilityHelper.Configure(new ConfigModel()); }
        Assert.Same(before, Detail(app));
        CheckIsBackIn(app, pane);
    });

    /// <summary>The menu item for it is unavailable, which a screen reader says. QuickMail adds nothing.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void TheUnavailableMenuItemSaysNothing() => MouseClickInputTests.Run(app =>
    {
        Open(app, app.ListedCount - 1);
        using var speech = Listen(app);

        OpenAMenu(app, OsInput.VK_N);
        OsInput.PressKey(OsInput.VK_N);   // Next Message
        app.Settle();
        LeaveTheMenus(app);

        CheckNothingSaid(speech, "the unavailable Next Message");
        CheckIsBackIn(app, "Body");
    });

    // ── A message that can't be shown ───────────────────────────────────────

    /// <summary>A browser that can't start, or takes too long, is said once each time, and the next try can succeed.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(false)]
    [InlineData(true)]
    public void ABrowserThatDoesNotStartIsReported(bool neverAnswers) => MouseClickInputTests.Run(app =>
    {
        Open(app, 1);
        using var speech = Listen(app);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!neverAnswers) start.SetException(new InvalidOperationException("no browser"));
        In(app, w =>
        {
            w.BrowserStartLimit = TimeSpan.FromMilliseconds(500);
            return w.BrowserStarting = () => start.Task;
        });
        EndTheBrowser(app);
        app.WaitUntil(() => Where(app) == "Header", () => "focus is in " + Where(app), seconds: 15);
        speech.TakeOnceQuiet();

        ShowTheMessageAgain(app);
        Assert.Equal("Result: The message can't be shown. QuickMail could not start its browser.",
                     Assert.Single(speech.TakeOnceQuiet()).ToString());
        Assert.Equal("Header", Where(app));

        In(app, w =>
        {
            w.BrowserStartLimit = TimeSpan.FromSeconds(30);
            return w.BrowserStarting = null;
        });
        if (neverAnswers) start.SetResult();
        ShowTheMessageAgain(app);
        app.WaitUntil(() => app.IsAMessageWindowsBodyOpen, () => "the message was not shown again; focus is in " + Where(app), seconds: 30);
        app.Settle();
        CheckEndReachesThePage(app);
    });

    /// <summary>It is said once, and focus is on the header fields, where the keys work.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void AMessageThatDoesNotLoadIsReported() => MouseClickInputTests.Run(app =>
    {
        Open(app, 1);
        app.Mail.NoBodies = true;
        using var speech = Listen(app);

        OsInput.PressAltKey(OsInput.VK_RIGHT);
        app.WaitUntil(() => Where(app) == "Header", () => "focus is in " + Where(app));

        Assert.Equal("Result: Failed to load message: no body", Assert.Single(speech.TakeOnceQuiet()).ToString());
        Assert.Equal("SubjectField", FocusedName(app));
        Assert.Null(Detail(app));

        app.Mail.NoBodies = false;
        OsInput.PressAltKey(OsInput.VK_LEFT);
        app.WaitUntil(() => app.IsAMessageWindowsBodyOpen, () => "Alt+Left did not go to a message; focus is in " + Where(app), seconds: 20);
        app.Settle();
        CheckEndReachesThePage(app);
    });

    /// <summary>Said once, focus goes to the header fields, F6 still goes round, and the message can be shown again.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ABrowserThatStopsIsReportedAndTheMessageCanBeShownAgain() => MouseClickInputTests.Run(app =>
    {
        Open(app, 1);
        using var speech = Listen(app);

        EndTheBrowser(app);
        app.WaitUntil(() => Where(app) == "Header", () => "focus is in " + Where(app), seconds: 15);

        Assert.Equal("Result: " + Stopped, Assert.Single(speech.TakeOnceQuiet()).ToString());
        Assert.Equal("SubjectField", FocusedName(app));
        PressF6To(app, "Toolbar");   // over the message, which has no page
        PressF6To(app, "Header");

        ShowTheMessageAgain(app);
        app.WaitUntil(() => app.IsAMessageWindowsBodyOpen, () => "the message was not shown again; focus is in " + Where(app), seconds: 30);
        app.Settle();
        CheckEndReachesThePage(app);
    });

    /// <summary>The windows share one browser. One the user isn't in keeps it to itself until they come to it.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ABrowserThatStopsBehindAnotherWindowIsReportedWhenTheUserIsBack() => MouseClickInputTests.Run(app =>
    {
        Open(app, 1);
        app.ActivateTheMainWindow();
        app.WaitUntil(() => app.IsMainWindowActive, "setup: the main window did not get activation");
        app.Settle();
        using var speech = Listen(app);

        EndTheBrowser(app);
        app.Settle();
        CheckNothingSaid(speech, "a browser that stopped behind the main window");
        Assert.True(app.IsMainWindowActive, "the message window took activation");

        Activate(app);
        Assert.Equal("Result: " + Stopped, Assert.Single(speech.TakeOnceQuiet()).ToString());
        Assert.Equal("Header", Where(app));
    });

    // ── The attachments ─────────────────────────────────────────────────────

    /// <summary>As in the main window: the list hands focus on to its first attachment at once, and that is arriving.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("the text")]
    [InlineData("Toolbar")]
    [InlineData("the palette")]
    [InlineData("Shift+Tab")]
    public void AltAAndShiftTabGoToTheFirstAttachment(string from) => MouseClickInputTests.Run(app =>
    {
        app.AttachAFileToEveryMessage();
        Open(app, 1);
        if (from == "Toolbar") PressF6To(app, "Toolbar");
        using var speech = Listen(app);

        if (from == "Shift+Tab") OsInput.PressKey(OsInput.VK_TAB, shift: true);
        else if (from == "the palette")
        {
            OpenThePalette(app);
            MouseClickInputTests.Type("Focus Attachment List");
            app.Settle();
            speech.TakeOnceQuiet();   // the palette's own
            OsInput.PressKey(OsInput.VK_RETURN);
        }
        else OsInput.PressAltKey(OsInput.VK_A);

        app.WaitUntil(() => app.FocusedAttachment == "notes.txt", () => $"from {from}, focus went to {Where(app)} {FocusedName(app)}");
        app.Settle();
        Assert.True(app.FocusedAttachment == "notes.txt", $"focus did not stay on the attachment; it is in {Where(app)} {FocusedName(app)}");
        CheckNothingSaid(speech, "going to the attachments from " + from);

        OsInput.PressKey(OsInput.VK_DOWN);
        app.WaitUntil(() => app.FocusedAttachment == "plan.txt", () => $"Down went to {Where(app)} {FocusedName(app)}");
        PressF6To(app, "Body");
        CheckEndReachesThePage(app);

        OsInput.PressAltKey(OsInput.VK_A);
        app.WaitUntil(() => app.FocusedAttachment == "plan.txt", () => $"Alt+A did not go back to the second attachment; focus is in {Where(app)} {FocusedName(app)}");
    });

    /// <summary>As in the main window: an Alt let go after focus left the text opened the system menu (#1577).</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void AnAltLeftOverFromTheTextDoesNotTakeTheNextKey() => MouseClickInputTests.Run(app =>
    {
        app.AttachAFileToEveryMessage();
        Open(app, 1);
        OsInput.PressAltKey(OsInput.VK_A);
        app.WaitUntil(() => app.FocusedAttachment == "notes.txt", () => $"Alt+A went to {Where(app)} {FocusedName(app)}");
        app.Settle();

        OsInput.PostStrayAlt(In(app, w => new WindowInteropHelper(w).Handle));
        app.Settle();
        OsInput.PressKey(OsInput.VK_DOWN);
        app.WaitUntil(() => app.FocusedAttachment == "plan.txt", () => $"Down did not reach the attachments; focus is in {Where(app)} {FocusedName(app)}");

        OsInput.PressKey(OsInput.VK_MENU);
        app.WaitUntil(() => IsInAMenu(app), () => $"Alt did not go to the menu bar; focus is in {Where(app)} {FocusedName(app)}");
    });

    // ── Helpers ─────────────────────────────────────────────────────────────

    /// <summary>Alt+Right, with the message it asks for held back.</summary>
    private static TaskCompletionSource AskForTheNext(AppUnderMouse app)
    {
        var loading = app.HoldEveryLoad();
        OsInput.PressAltKey(OsInput.VK_RIGHT);
        app.WaitUntil(() => IsLoading(app), "setup: the next message did not start to load");
        app.Settle();
        return loading;
    }

    /// <summary>By its key, or its letter in the Message menu.</summary>
    private static void RunACommand(AppUnderMouse app, bool byTheMenu, ushort key, char letter)
    {
        if (byTheMenu) OpenAMenu(app, OsInput.VK_M);
        OsInput.PressKey(byTheMenu ? letter : key);
    }

    private static void ListTheMessages(AppUnderMouse app) => app.ReadInTabs([], MessageOpenMode.Window);

    /// <summary>Opens a listed message in a window of its own, with focus in its text.</summary>
    private static void Open(AppUnderMouse app, int index)
    {
        ListTheMessages(app);
        PressEnterOn(app, index);
    }

    private static void PressEnterOn(AppUnderMouse app, int index)
    {
        var message = app.ListedMessage(index);
        app.SelectInTheList(message);
        app.FocusMessageRow(message);
        app.Settle();
        OsInput.PressKey(OsInput.VK_RETURN);
        app.WaitUntil(() => app.IsAMessageWindowsBodyOpen, () => "setup: Enter did not open a message window; focus is on " + app.FocusedDescription, seconds: 30);
        app.Settle();
    }

    private static IEnumerable<T> Windows<T>() where T : Window =>
        PresentationSource.CurrentSources.OfType<HwndSource>().Select(s => s.RootVisual).OfType<T>();

    private static bool HasWindow(AppUnderMouse app) => app.On(() => Windows<MessageWindow>().Any());

    private static T In<T>(AppUnderMouse app, Func<MessageWindow, T> read) => app.On(() => read(Windows<MessageWindow>().Single()));

    private static MailMessageDetail? Detail(AppUnderMouse app) =>
        In(app, w => ((MessageWindowViewModel)w.DataContext).MessageDetail);

    private static bool IsLoading(AppUnderMouse app) => In(app, w => ((MessageWindowViewModel)w.DataContext).IsLoading);

    private static string? FocusedName(AppUnderMouse app) => app.On(() => (Keyboard.FocusedElement as FrameworkElement)?.Name);

    /// <summary>The pane of the window that has the keyboard, from the controls themselves.</summary>
    private static string Where(AppUnderMouse app) => In(app, w =>
        !w.IsActive ? "another window"
        : ((ToolBar)w.FindName("MessageToolbar")).IsKeyboardFocusWithin ? "Toolbar"
        : HeaderControls.Any(name => ((UIElement)w.FindName(name)).IsKeyboardFocusWithin) ? "Header"
        : Keyboard.FocusedElement is null or MessageBodyWebView && HostedWindowFocus.IsWithin(BodyOf(w)) ? "Body"
        : "nowhere");

    private static readonly string[] HeaderControls = ["SubjectField", "FromField", "ToField", "CcField", "DateField", "AttachmentList"];

    private static MessageBodyWebView BodyOf(MessageWindow window) => (MessageBodyWebView)window.FindName("MessageBody");

    private static void PressF6To(AppUnderMouse app, string pane, bool back = false)
    {
        OsInput.PressKey(OsInput.VK_F6, shift: back);
        app.WaitUntil(() => Where(app) == pane && !In(app, w => w.IsOpeningMessageBody),
                      () => (back ? "Shift+F6" : "F6") + $" did not go to {pane}; focus is in {Where(app)}");
        app.Settle();
        Assert.Equal(pane, Where(app));
    }

    /// <summary>To a pane by its own control, so that a test of something else doesn't need F6 to work.</summary>
    private static void GoTo(AppUnderMouse app, string pane)
    {
        if (pane == "Body") return;   // where opening goes
        // Out of the page with a key first: focus set from outside while a page has it is not what a user does.
        OsInput.PressKey(OsInput.VK_TAB, shift: true);
        app.WaitUntil(() => FocusedName(app) == "DateField" || Where(app) == "Toolbar",
                      () => "setup: Shift+Tab left the message for " + Where(app));
        app.Settle();
        if (pane == "Toolbar")
        {
            app.On(() => { Assert.True(((ToolBar)Windows<MessageWindow>().Single().FindName("MessageToolbar"))
                .Items.OfType<Button>().First(b => b is { IsEnabled: true, IsVisible: true }).Focus()); });
            app.Settle();
        }
        Assert.Equal(pane, Where(app));
    }

    /// <summary>The user is in the pane, and the keys are too.</summary>
    private static void CheckIsBackIn(AppUnderMouse app, string pane)
    {
        app.WaitUntil(() => Where(app) == pane, () => $"focus did not go back to {pane}; it is in {Where(app)}");
        app.Settle();
        Assert.Equal(pane, Where(app));
        if (pane == "Body") CheckEndReachesThePage(app);
        else PressF6To(app, pane == "Header" ? "Body" : "Header");
    }

    private static bool IsInAMenu(AppUnderMouse app) => In(app, w => ((Menu)w.FindName("MainMenuBar")).IsKeyboardFocusWithin);

    private static void OpenAMenu(AppUnderMouse app, ushort letter)
    {
        OsInput.PressAltKey(letter);
        app.WaitUntil(() => In(app, w => ((Menu)w.FindName("MainMenuBar")).Items.OfType<MenuItem>().Any(m => m.IsSubmenuOpen)),
                      () => "Alt and a letter opened no menu; focus is in " + Where(app));
        app.Settle();
    }

    /// <summary>Escape until focus is out of the menus. An open menu gives it to the menu bar first.</summary>
    private static void LeaveTheMenus(AppUnderMouse app)
    {
        for (var i = 0; i < 3 && IsInAMenu(app); i++)
        {
            OsInput.PressKey(OsInput.VK_ESCAPE);
            app.Settle();
        }
        Assert.True(HasWindow(app), "Escape in a menu closed the window.");
        Assert.False(IsInAMenu(app), "Escape did not leave the menu.");
    }

    private static void OpenThePalette(AppUnderMouse app)
    {
        OsInput.PressKeyWith(OsInput.VK_P, ctrl: true, shift: true);
        app.WaitUntil(() => app.On(() => Windows<CommandPaletteWindow>().Any(w => w.IsActive)), "the palette did not open");
        app.Settle();
    }

    private static void ShowTheMessageAgain(AppUnderMouse app)
    {
        OpenThePalette(app);
        MouseClickInputTests.Type("Show Message Again");
        app.Settle();
        OsInput.PressKey(OsInput.VK_RETURN);
        app.WaitUntil(() => app.IsAMessageWindowActive, "the palette did not close");
        app.Settle();
    }

    private static void WaitForAnotherMessage(AppUnderMouse app, MailMessageDetail? before)
    {
        app.WaitUntil(() => Detail(app) is { } now && !ReferenceEquals(now, before) && app.IsAMessageWindowsBodyOpen,
                      () => "the other message did not open; focus is in " + Where(app), seconds: 20);
        app.Settle();
    }

    private static void Activate(AppUnderMouse app)
    {
        Assert.True(OsInput.TakeForeground(In(app, w => new WindowInteropHelper(w).Handle)), "the message window did not get the foreground back.");
        app.WaitUntil(() => app.IsAMessageWindowActive, "the message window did not get activation back");
        app.Settle();
    }

    /// <summary>
    /// As <see cref="AppUnderMouse.LeaveForAnotherProgramAndBack"/>, for the message window. The application tells its
    /// windows that the program was left, and here it has another thread, so the window is told directly.
    /// </summary>
    private static void LeaveForAnotherProgramAndBack(AppUnderMouse app, Action? meanwhile = null)
    {
        using var program = new AnotherProgram();
        program.TakeForeground();
        app.WaitUntil(() => !app.IsAMessageWindowActive, "the other program never took activation");
        app.On(() => Windows<MessageWindow>().Single().OnLeftProgram(null, EventArgs.Empty));
        app.Settle();
        meanwhile?.Invoke();
        Activate(app);
    }

    private static void EndTheBrowser(AppUnderMouse app)
    {
        using var process = Process.GetProcessById(In(app, w => (int)BodyOf(w).CoreWebView2.BrowserProcessId));
        process.Kill();
        Assert.True(process.WaitForExit(10_000), "setup: the browser did not end.");
    }

    private static string InThePage(AppUnderMouse app, string script)
    {
        var answer = In(app, w => BodyOf(w).CoreWebView2.ExecuteScriptAsync(script));
        app.WaitUntil(() => answer.IsCompleted, "the message's page did not answer");
        return answer.Result;
    }

    private static int EndKeys(AppUnderMouse app) => int.Parse(InThePage(app,
        "(function(){if(window.endKeys===undefined){window.endKeys=0;" +
        "document.addEventListener('keydown',function(e){if(e.key==='End')window.endKeys++;},true);}return window.endKeys;})()"),
        CultureInfo.InvariantCulture);

    private static void CheckEndReachesThePage(AppUnderMouse app)
    {
        var before = EndKeys(app);
        OsInput.PressKey(OsInput.VK_END);
        app.WaitUntil(() => EndKeys(app) == before + 1, () => "End did not reach the message; focus is in " + Where(app));
    }

    /// <summary>Listens to every window, and to the message window's page.</summary>
    private static SpeechRecorder Listen(AppUnderMouse app)
    {
        var speech = app.RecordSpeech();
        var watching = In(app, w => speech.WatchPageAsync(BodyOf(w).CoreWebView2));
        app.WaitUntil(() => watching.IsCompleted, "the message window's page could not be listened to");
        app.Settle();
        speech.TakeOnceQuiet();   // what setting up said
        return speech;
    }

    private static void CheckNothingSaid(SpeechRecorder speech, string what)
    {
        var said = speech.TakeOnceQuiet();
        Assert.True(said.Count == 0, what + " said: " + string.Join(" | ", said));
    }
}

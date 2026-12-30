// Real mouse clicks - SendInput, at real screen coordinates, against a real MainWindow.
//
// Everything else that covers the mouse work stops short of the input pipeline. MouseActivationTests
// asserts the row-resolution logic and raises Mouse.MouseUpEvent on an element it chose itself, and
// its wiring tests read MainWindow's source as text. Both are worth having and neither can answer
// the question the folder bug (#601) actually turned on: does a click on that pixel end up running
// that handler? Every piece was correct there and clicking a folder still did nothing.
//
// So these move the pointer to a row, let Windows hit-test it, and assert on what the ViewModel did.
// A press the TreeViewItem marks handled, a template that swallows the button-up, a row whose
// container never realizes - all of it fails here and nowhere else.
//
// Gated behind QUICKMAIL_RUN_INPUT_TESTS=1 (CI sets it; quickmail.yml fails the job if these did not
// run there). They move the machine's real pointer, so before any button is pressed every gesture
// asks three questions about WHERE THE POINTER ACTUALLY IS - not about the point it aimed at, which
// would be circular, since that coordinate came from this window's own layout and would agree with
// itself no matter where the pointer went: did it land where it was sent, does Windows put our
// window there, and would a click there hit the intended element. Press and release are paired in a
// finally, so a failed assertion mid-gesture can never leave the machine's button held down.
//
// THE WINDOW RUNS ON ITS OWN THREAD, with a real Dispatcher.Run() message loop, and the test drives
// it from outside. That is not incidental. The obvious harness - show the window on the test's own
// thread and pump it with DispatcherFrame/PushFrame between input events - is a nested message loop
// running over a live WebView2, which is the exact shape CLAUDE.md documents as a hard dispatcher
// deadlock when a screen reader is active. It duly deadlocked: the suite hung with no output on the
// first machine it was run on. Real input needs a real message loop, so give it one.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

// Loads a real MainWindow, so it belongs in the collection that serializes window-loading tests:
// two of them constructing a MainWindow at once race inside XAML loading (#590).
[Collection("WpfTests")]
public class MouseClickInputTests
{
    private static readonly Guid AccountId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    /// <summary>Message menu items that do nothing with no message selected.</summary>
    private static readonly string[] NeedAMessage =
        ["mail.reply", "mail.forward", "mail.delete", "mail.archive", "mail.toggleWatch", "mail.moveToFolder", "mail.createRuleFromMessage"];

    private static readonly string[] ActOnAConversation = ["mail.reply", "mail.delete", "mail.copyMessages"];

    // -- The folder tree ------------------------------------------------------

    [StaFact(Skip = InputTests.MouseSkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ClickingAFolderRow_OpensThatFolder()
    {
        // The whole chain, for real: hit-test -> TreeViewItem selects on the press -> nothing marks
        // the button-up handled -> the handler on the TreeView runs -> SelectFolderCommand loads it.
        Run(app =>
        {
            var before = app.Store.FolderLoads;

            app.ClickFolderLabel(app.Inbox);

            app.WaitUntil(() => app.SelectedFolderIs(app.Inbox),
                          "clicking Inbox never opened it; tree selection is " + app.TreeSelection);
            // SelectFolderAsync sets SelectedFolder synchronously and THEN fetches, so WaitUntil can
            // return while a second activation is still queued behind the first - which is the whole
            // thing this count exists to catch.
            app.Settle();
            Assert.Equal(before + 1, app.Store.FolderLoads);
        });
    }

    [StaFact(Skip = InputTests.MouseSkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ClickingAChildFolderRow_OpensTheChildNotItsParent()
    {
        // Child rows are nested inside the parent's container, so a walk that stops at the outermost
        // row would open Inbox whenever a subfolder is clicked.
        Run(app =>
        {
            app.ClickFolderLabel(app.Subfolder);

            app.WaitUntil(() => app.SelectedFolderIs(app.Subfolder),
                          "clicking the subfolder did not open it");
        });
    }

    [StaFact(Skip = InputTests.MouseSkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ClickingTheExpanderChevron_CollapsesTheBranchWithoutOpeningTheFolder()
    {
        // The chevron is chrome with its own action. It also does not move the selection, which is
        // why a handler that read SelectedItem would have opened whatever was selected beforehand.
        Run(app =>
        {
            var before = app.Store.FolderLoads;
            var open = app.OpenFolder;

            app.ClickFolderChevron(app.Inbox);

            app.WaitUntil(() => app.IsCollapsed(app.Inbox), "the chevron did not collapse the branch");
            app.Settle();
            Assert.Equal(open, app.OpenFolder);
            Assert.Equal(before, app.Store.FolderLoads);
        });
    }

    [StaFact(Skip = InputTests.MouseSkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ClickingTheEmptySpaceBelowTheRows_OpensNothing()
    {
        // Inside the tree, on no row. The flat message list used to re-open the selected message
        // here, which in Window mode meant a second window from a click on blank space.
        Run(app =>
        {
            var before = app.Store.FolderLoads;
            var open = app.OpenFolder;

            app.ClickBelowTheFolderRows();
            app.Settle();

            Assert.Equal(open, app.OpenFolder);
            Assert.Equal(before, app.Store.FolderLoads);
        });
    }

    [StaFact(Skip = InputTests.MouseSkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void DoubleClickingAFolderRow_OpensItOnce()
    {
        // Two clicks deliver two button-ups. Unpaired, the second one started a second load - and on
        // the account list a second connect, which cancelled the first and left "Connection
        // cancelled." on an account that had just connected.
        Run(app =>
        {
            var before = app.Store.FolderLoads;

            app.ClickFolderLabel(app.Inbox, clicks: 2);

            app.WaitUntil(() => app.SelectedFolderIs(app.Inbox),
                          "the double-click never opened the folder at all");
            app.Settle();

            // Windows decides a double-click by elapsed time, so this has to check the window was
            // actually given one. Otherwise a machine slow enough to push the second press past
            // GetDoubleClickTime turns this into a test of two single clicks that happens to pass,
            // and the path it exists to guard - RowClickTracker dropping ClickCount > 1 - is never
            // reached.
            Assert.True(app.HighestClickCount >= 2,
                        $"the window was never given a double-click (highest ClickCount was " +
                        $"{app.HighestClickCount}), so this run did not exercise the path it claims to.");
            Assert.Equal(before + 1, app.Store.FolderLoads);
        });
    }

    /// <summary>
    /// #1058: real Alt+Up on an account in the folder tree moves it above the item before it and
    /// leaves keyboard focus on it. The move is a Move in the live collection, which regenerates the
    /// item's container, so without the window putting focus back the user would be dropped out of
    /// the tree after one press. A keyboard test, gated as one, using this file's real-window harness.
    /// </summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void AltUpOnAnAccountInTheFolderTree_MovesIt_AndFocusStaysOnIt()
    {
        Run(app =>
        {
            // A click first brings the window to the foreground, so the keystrokes go to it.
            app.ClickFolderLabel(app.Inbox);
            app.WaitUntil(() => app.SelectedFolderIs(app.Inbox), "the first click did not open Inbox");
            // Opening a folder finishes on later turns, and may move focus as it does; let it finish
            // before putting focus where this test needs it.
            app.Settle();

            app.UseTheRealFolderTree();
            Assert.Equal(["All Mail", "Work"], app.RootLabels);
            // Focus arriving from outside the tree is sent to the open folder or the first item
            // (FolderList_GotKeyboardFocus), so enter the tree first and then move within it, as a
            // user arrowing to Work does.
            app.FocusRoot("All Mail");
            app.Settle();
            app.FocusRoot("Work");
            app.Settle();
            Assert.True(app.FocusedTreeItemLabel == "Work", "setup: focus did not stay on Work; it is on " + app.FocusedTreeItemLabel);

            OsInput.PressAltKey(OsInput.VK_UP);

            app.WaitUntil(() => app.RootLabels.SequenceEqual(["Work", "All Mail"]),
                          "Alt+Up did not move Work; the roots are " + string.Join(", ", app.RootLabels));
            app.Settle();
            Assert.Equal("Work", app.FocusedTreeItemLabel);
        });
    }

    /// <summary>
    /// #1273: a folder the user has arrowed to, but not opened, keeps focus and selection when the
    /// context menu opened on it closes: on Escape, and after Delete Folder's question is answered
    /// No. Focus arriving from outside the tree used to be sent to the open folder, and a menu's popup
    /// and a question's window both counted as outside, so the next Shift+F10 acted on the open
    /// folder. The question is the app's own message box, answered with a real N, and the last step
    /// proves where focus is by what the next Shift+F10 opens on.
    /// </summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void FolderTreeFocusStaysOnTheFolderAfterItsContextMenuAndDeleteQuestionClose()
    {
        Run(app =>
        {
            // The click brings the window to the foreground and opens Inbox, so Projects, below it,
            // is a folder that is not open.
            app.ClickFolderLabel(app.Inbox);
            app.WaitUntil(() => app.SelectedFolderIs(app.Inbox), "the first click did not open Inbox");
            app.Settle();
            app.FocusFolder(app.Inbox);
            app.Settle();
            Assert.True(app.FocusedTreeItemLabel == "Inbox", "setup: focus is not on Inbox; it is on " + app.FocusedTreeItemLabel);

            OsInput.PressKey(OsInput.VK_DOWN);
            app.WaitUntil(() => app.FocusedTreeItemLabel == "Projects",
                          "Down did not move to Projects; focus is on " + app.FocusedTreeItemLabel);
            Assert.Equal("Projects", app.TreeSelection);
            Assert.True(app.SelectedFolderIs(app.Inbox), "setup: arrowing to Projects opened it.");
            app.WatchDeleteFolderQuestions();
            // A menu that opens under the pointer focuses the item there (#864).
            OsInput.ParkPointer();

            // Shift+F10, then Escape.
            OsInput.PressKey(OsInput.VK_F10, shift: true);
            app.WaitUntil(() => app.IsFolderMenuOpen, "Shift+F10 did not open the folder's context menu");
            OsInput.PressKey(OsInput.VK_ESCAPE);
            app.WaitUntil(() => !app.IsFolderMenuOpen, "Escape did not close the context menu");
            app.Settle();
            Assert.Equal("Projects", app.FocusedTreeItemLabel);
            Assert.Equal("Projects", app.TreeSelection);

            // Shift+F10, Delete Folder, and No to the question.
            OsInput.PressKey(OsInput.VK_F10, shift: true);
            app.WaitUntil(() => app.IsFolderMenuOpen, "Shift+F10 did not open the context menu a second time");
            OsInput.PressKey(OsInput.VK_D);
            app.WaitUntil(() => app.DeleteQuestionsAsked == 1, "Delete Folder did not ask its question");
            // The box has the main window's activation, and so its keyboard focus.
            app.WaitUntil(() => !app.IsMainWindowActive, "the question never took activation from the main window");
            Thread.Sleep(300);   // the box is drawn and listening for its keys
            OsInput.PressKey(OsInput.VK_N);
            app.WaitUntil(() => app.DeleteQuestionsAnswered == 1, "N did not answer the question");
            Assert.False(app.LastDeleteAnswer, "N answered the question Yes.");
            app.WaitUntil(() => app.IsMainWindowActive, "the main window did not get activation back after the question");
            app.Settle();
            Assert.Equal("Delete the folder 'Projects' and move all its messages to Trash?", app.LastDeleteQuestion);
            Assert.Equal("Projects", app.FocusedTreeItemLabel);
            Assert.Equal("Projects", app.TreeSelection);
            Assert.True(app.SelectedFolderIs(app.Inbox), "answering No changed the open folder.");

            // The menu bar: Alt+F opens File with focus on an item in its drop-down, a popup of its
            // own. Escape twice leaves the menu, and focus goes back to Projects.
            OsInput.PressAltKey(OsInput.VK_F);
            app.WaitUntil(() => app.IsFileMenuOpen, "Alt+F did not open the File menu");
            OsInput.PressKey(OsInput.VK_ESCAPE);
            OsInput.PressKey(OsInput.VK_ESCAPE);
            app.WaitUntil(() => app.FocusedTreeItemLabel == "Projects",
                          "leaving the menu bar did not put focus back on Projects; it is on " + app.FocusedTreeItemLabel);
            app.Settle();
            Assert.Equal("Projects", app.FocusedTreeItemLabel);
            Assert.Equal("Projects", app.TreeSelection);

            // What the user does next: Shift+F10 opens the menu on Projects, not on the open folder.
            OsInput.PressKey(OsInput.VK_F10, shift: true);
            app.WaitUntil(() => app.IsFolderMenuOpen, "Shift+F10 did not open the context menu after the question");
            Assert.Equal("Projects", app.FolderMenuTarget);
            app.CloseFolderMenu();
        });
    }

    /// <summary>
    /// Delete Folder on the Inbox is refused in an OK box titled Delete Folder (#1274), not in an
    /// announcement the speech for focus coming back can cut off. The box is the app's own, answered
    /// with a real Enter, and focus stays on Inbox (#1273), which the user arrowed to without opening:
    /// Projects is the open folder, so focus sent to the open folder would land somewhere else. The
    /// last step proves where focus is by what the next Shift+F10 opens on.
    /// </summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void DeleteFolderOnTheInboxShowsAnOkBoxAndFocusStaysOnTheInbox()
    {
        Run(app =>
        {
            // The click brings the window to the foreground and opens Projects; Up then moves to
            // Inbox without opening it.
            app.ClickFolderLabel(app.Subfolder);
            app.WaitUntil(() => app.SelectedFolderIs(app.Subfolder), "the first click did not open Projects");
            app.Settle();
            app.FocusFolder(app.Subfolder);
            app.Settle();
            Assert.True(app.FocusedTreeItemLabel == "Projects", "setup: focus is not on Projects; it is on " + app.FocusedTreeItemLabel);

            OsInput.PressKey(OsInput.VK_UP);
            app.WaitUntil(() => app.FocusedTreeItemLabel == "Inbox",
                          "Up did not move to Inbox; focus is on " + app.FocusedTreeItemLabel);
            Assert.Equal("Inbox", app.TreeSelection);
            Assert.True(app.SelectedFolderIs(app.Subfolder), "setup: arrowing to Inbox opened it.");
            app.WatchInformationBoxes();
            // A menu that opens under the pointer focuses the item there (#864).
            OsInput.ParkPointer();

            // Shift+F10, Delete Folder, and Enter on the box.
            OsInput.PressKey(OsInput.VK_F10, shift: true);
            app.WaitUntil(() => app.IsFolderMenuOpen, "Shift+F10 did not open the folder's context menu");
            OsInput.PressKey(OsInput.VK_D);
            app.WaitUntil(() => app.InfoBoxesShown == 1, "Delete Folder on Inbox did not show its box");
            // The box has the main window's activation, and so its keyboard focus.
            app.WaitUntil(() => !app.IsMainWindowActive, "the box never took activation from the main window");
            Thread.Sleep(300);   // the box is drawn and listening for its keys
            OsInput.PressKey(OsInput.VK_RETURN);
            app.WaitUntil(() => app.InfoBoxesClosed == 1, "Enter did not close the box");
            app.WaitUntil(() => app.IsMainWindowActive, "the main window did not get activation back after the box");
            app.Settle();

            Assert.Equal(("'Inbox' is this account's Inbox, so it cannot be deleted.", "Delete Folder"), app.LastInfoBox);
            Assert.Equal(0, app.DeleteQuestionsWhileWatchingBoxes);
            Assert.Equal("Inbox", app.FocusedTreeItemLabel);
            Assert.Equal("Inbox", app.TreeSelection);
            Assert.True(app.SelectedFolderIs(app.Subfolder), "the refusal changed the open folder.");

            // What the user does next: Shift+F10 opens the menu on Inbox, not on the open folder.
            OsInput.PressKey(OsInput.VK_F10, shift: true);
            app.WaitUntil(() => app.IsFolderMenuOpen, "Shift+F10 did not open the context menu after the box");
            Assert.Equal("Inbox", app.FolderMenuTarget);
            app.CloseFolderMenu();
        });
    }

    /// <summary>
    /// The Delete key on an account in the folder tree: the window's own entry point refuses it,
    /// before the view model is asked to delete anything, in the same OK box. Enter closes it and
    /// focus stays on the account.
    /// </summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void DeleteKeyOnAnAccountShowsAnOkBoxAndFocusStaysOnTheAccount()
    {
        Run(app =>
        {
            // A click first brings the window to the foreground, so the keystrokes go to it.
            app.ClickFolderLabel(app.Inbox);
            app.WaitUntil(() => app.SelectedFolderIs(app.Inbox), "the first click did not open Inbox");
            app.Settle();

            app.UseTheRealFolderTree();
            Assert.Equal(["All Mail", "Work"], app.RootLabels);
            // Focus arriving from outside the tree is sent to the open folder or the first item
            // (FolderList_GotKeyboardFocus), so enter the tree first and then move within it.
            app.FocusRoot("All Mail");
            app.Settle();
            app.FocusRoot("Work");
            app.Settle();
            Assert.True(app.FocusedTreeItemLabel == "Work", "setup: focus did not stay on Work; it is on " + app.FocusedTreeItemLabel);
            app.WatchInformationBoxes();
            var open = app.OpenFolder;

            OsInput.PressKey(OsInput.VK_DELETE);
            app.WaitUntil(() => app.InfoBoxesShown == 1, "Delete on the account did not show the box");
            app.WaitUntil(() => !app.IsMainWindowActive, "the box never took activation from the main window");
            Thread.Sleep(300);   // the box is drawn and listening for its keys
            OsInput.PressKey(OsInput.VK_RETURN);
            app.WaitUntil(() => app.InfoBoxesClosed == 1, "Enter did not close the box");
            app.WaitUntil(() => app.IsMainWindowActive, "the main window did not get activation back after the box");
            app.Settle();

            Assert.Equal(("'Work' is an account, not a folder. To remove an account, use Manage Accounts.", "Delete Folder"),
                app.LastInfoBox);
            Assert.Equal(0, app.DeleteQuestionsWhileWatchingBoxes);
            Assert.Equal("Work", app.FocusedTreeItemLabel);
            Assert.Equal("Work", app.TreeSelection);
            Assert.Equal(open, app.OpenFolder);
        });
    }

    /// <summary>
    /// #1278: with Work's Inbox open, the real Ctrl+Shift+E on another account's folder in the folder
    /// tree asks about that account. The command run as the palette runs it, with focus back in the
    /// tree, still asks about the open folder's account, and so does the key from the message list.
    /// </summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void EmptyTrashKeyInTheFolderTreeAsksAboutTheSelectedFoldersAccount()
    {
        Run(app =>
        {
            // The click brings the window to the foreground and opens Inbox.
            app.ClickFolderLabel(app.Inbox);
            app.WaitUntil(() => app.SelectedFolderIs(app.Inbox), "the first click did not open Inbox");
            app.Settle();
            app.AddAnotherAccountsFolder("Nested", "Clients");
            app.Settle();
            app.FocusFolder(app.Inbox);
            app.Settle();
            OsInput.PressKey(OsInput.VK_END);
            app.WaitUntil(() => app.FocusedTreeItemLabel == "Clients",
                          "End did not move to Clients; focus is on " + app.FocusedTreeItemLabel);
            Assert.True(app.SelectedFolderIs(app.Inbox), "setup: arrowing to Clients opened it.");
            var asked = app.RecordQuestions(answer: false);

            OsInput.PressKeyWith(OsInput.VK_E, ctrl: true, shift: true);
            app.WaitUntil(() => asked.Count == 1, "Ctrl+Shift+E in the folder tree asked nothing");
            Assert.Contains("the Trash of Nested.", asked.Last(), StringComparison.Ordinal);
            app.Settle();
            Assert.Equal("Clients", app.FocusedTreeItemLabel);
        });
    }

    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("key")]
    [InlineData("menu")]
    [InlineData("toolbar")]
    [InlineData("toolbar by mouse")]
    [InlineData("palette")]
    public void EveryWayToEmptyTrashGoesByTheFolderTreeOnlyWhenTheUserWasThere(string way)
    {
        // One rule however it is asked for: with the question turned off, nothing else would say that
        // the menu had emptied a different account's Trash than the key would (#1278 review).
        Run(app =>
        {
            app.ClickFolderLabel(app.Inbox);
            app.WaitUntil(() => app.SelectedFolderIs(app.Inbox), "the first click did not open Inbox");
            app.Settle();
            app.AddAnotherAccountsFolder("Nested", "Clients");
            app.ListTheMessages();
            app.Settle();
            var asked = app.RecordQuestions(answer: false);

            app.FocusMessageRow(app.Messages[0]);
            app.Settle();
            AskToEmptyTrash(app, way);
            app.WaitUntil(() => asked.Count == 1, () => "from the message list nothing was asked; focus is on " + app.FocusedDescription);
            Assert.Contains("the Trash of Work.", asked.Last(), StringComparison.Ordinal);
            app.Settle();

            app.FocusFolder(app.Inbox);
            app.Settle();
            OsInput.PressKey(OsInput.VK_END);
            app.WaitUntil(() => app.FocusedTreeItemLabel == "Clients",
                          () => "End did not move to Clients; focus is on " + app.FocusedTreeItemLabel);
            app.Settle();
            AskToEmptyTrash(app, way);
            app.WaitUntil(() => asked.Count == 2, () => "from the folder tree nothing was asked; focus is on " + app.FocusedDescription);
            Assert.Contains("the Trash of Nested.", asked.Last(), StringComparison.Ordinal);
            // And the user is left where they were, not moved to the open folder.
            app.WaitUntil(() => app.FocusedTreeItemLabel == "Clients",
                          () => "focus did not come back to Clients; it is on " + app.FocusedDescription);
            app.Settle();
            Assert.Equal("Clients", app.FocusedTreeItemLabel);
        });
    }

    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("another window")]
    [InlineData("a dialog from the toolbar")]
    [InlineData("its own question")]
    public void TheToolbarStillKnowsItWasEnteredFromTheFolderTreeAfter(string away)
    {
        // When the window is activated again, WPF focuses the toolbar button again. Coming from another
        // app or a message box it names nothing as the focus before it, and from one of the app's own
        // dialogs an element there. Neither is a new visit from somewhere else (#1278 third review).
        Run(app =>
        {
            app.ClickFolderLabel(app.Inbox);
            app.WaitUntil(() => app.SelectedFolderIs(app.Inbox), "the first click did not open Inbox");
            app.Settle();
            app.AddAnotherAccountsFolder("Nested", "Clients");
            app.Settle();
            app.FocusFolder(app.Inbox);
            app.Settle();
            OsInput.PressKey(OsInput.VK_END);
            app.WaitUntil(() => app.FocusedTreeItemLabel == "Clients",
                          () => "End did not move to Clients; focus is on " + app.FocusedTreeItemLabel);
            app.Settle();
            if (away == "its own question")
            {
                app.PutMailInTheTrash();
                app.FocusToolbarButton("Empty Trash");
                app.Settle();
                OsInput.PressKey(OsInput.VK_RETURN);
                app.WaitUntil(() => !app.IsMainWindowActive, "Enter on Empty Trash asked nothing");
                app.Settle();
                OsInput.PressKey(OsInput.VK_N);
                app.WaitUntil(() => app.IsMainWindowActive, "N did not answer No to the question");
            }
            else if (away == "another window")
            {
                app.FocusToolbarButton("Empty Trash");
                app.Settle();
                app.SwitchToAnotherWindowAndBack();
            }
            else
            {
                app.FocusToolbarButton("Accounts");
                app.Settle();
                OsInput.PressKey(OsInput.VK_RETURN);
                app.WaitUntil(() => app.HasOwnedWindow && !app.IsMainWindowActive, "Enter on Accounts opened no dialog");
                app.Settle();
                OsInput.PressKey(OsInput.VK_ESCAPE);
                app.WaitUntil(() => !app.HasOwnedWindow && app.IsMainWindowActive, "Escape did not close the dialog");
                app.Settle();
                // Closing it reads the accounts again, which drops the one this test added. Put it and
                // the tree's selection back, without focus going to the tree.
                app.SelectWithoutFocus(app.AddAnotherAccountsFolder("Nested", "Clients"));
            }
            app.Settle();
            Assert.True(app.IsToolbarFocused, "focus did not come back to the toolbar; it is on " + app.FocusedDescription);
            var asked = app.RecordQuestions(answer: false);
            app.FocusToolbarButton("Empty Trash");
            app.Settle();
            OsInput.PressKey(OsInput.VK_SPACE);

            app.WaitUntil(() => asked.Count == 1, () => "nothing was asked; focus is on " + app.FocusedDescription);
            Assert.Contains("the Trash of Nested.", asked.Last(), StringComparison.Ordinal);
        });
    }

    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("key")]
    [InlineData("menu")]
    [InlineData("toolbar")]
    [InlineData("toolbar by mouse")]
    [InlineData("palette")]
    public void WithTheQuestionTurnedOffOnlyAnotherAccountInTheFolderTreeIsAskedAbout(string way)
    {
        Run(app =>
        {
            app.ClickFolderLabel(app.Inbox);
            app.WaitUntil(() => app.SelectedFolderIs(app.Inbox), "the first click did not open Inbox");
            app.Settle();
            var asked = app.RecordQuestions(answer: false);
            app.TurnOffTheTrashQuestion();
            app.AddAnotherAccountsFolder("Nested", "Clients");
            app.FocusFolder(app.Inbox);
            app.Settle();
            AskToEmptyTrash(app, way);
            app.WaitUntil(() => app.TrashesEmptied == 1, () => "the open folder's account was not emptied; focus is on " + app.FocusedDescription);
            app.Settle();
            Assert.Empty(asked);

            app.FocusFolder(app.Inbox);
            app.Settle();
            OsInput.PressKey(OsInput.VK_END);
            app.WaitUntil(() => app.FocusedTreeItemLabel == "Clients",
                          () => "End did not move to Clients; focus is on " + app.FocusedTreeItemLabel);
            app.Settle();
            AskToEmptyTrash(app, way);
            app.WaitUntil(() => asked.Count == 1, () => "nothing was asked; focus is on " + app.FocusedDescription);
            app.Settle();
            Assert.Contains("the Trash of Nested.", asked.Last(), StringComparison.Ordinal);
            Assert.Equal(1, app.TrashesEmptied);
        });
    }

    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void TheMenuUsedTwiceFromAMessageBodyEmptiesTheOpenFoldersAccountBothTimes()
    {
        // The first use left focus in the folder tree, on another account's folder, and the second went by
        // that account (#1473).
        Run(app =>
        {
            ReadWithTheFolderTreeOnAnotherAccount(app);
            var asked = app.RecordQuestions(answer: false);
            app.TurnOffTheTrashQuestion();
            for (var time = 1; time <= 2; time++)
            {
                var count = time;
                AskToEmptyTrash(app, "menu");
                app.WaitUntil(() => app.TrashesEmptied == count, () => $"time {count}: the open folder's account was not emptied; focus is on " + app.FocusedDescription);
                app.Settle();
                Assert.Empty(asked);
                AssertTheNextKeyGoesToTheMessage(app, $"time {count}");
            }
        });
    }

    /// <summary>
    /// Reading a message in Work's Inbox after a click in its page, with the folder tree left on another account's
    /// folder. WPF still names that folder as where to give focus back to, which is the fault's starting point (#1473).
    /// </summary>
    private static void ReadWithTheFolderTreeOnAnotherAccount(AppUnderMouse app)
    {
        app.ClickFolderLabel(app.Inbox);
        app.WaitUntil(() => app.SelectedFolderIs(app.Inbox), "setup: the click did not open Inbox");
        app.Settle();
        app.AddAnotherAccountsFolder("Nested", "Clients");
        app.ListTheMessages();
        app.Settle();
        app.OpenMessageWithItsBody(app.Messages[0]);
        app.FocusFolder(app.Inbox);
        app.Settle();
        OsInput.PressKey(OsInput.VK_END);
        app.WaitUntil(() => app.FocusedTreeItemLabel == "Clients",
                      () => "setup: End did not move to Clients; focus is on " + app.FocusedTreeItemLabel);
        app.Settle();
        app.ClickInTheMessageBody();
        Assert.Equal("Clients", app.LogicallyFocusedFolder);
    }

    /// <summary>A real key press arrives in the message's page, which is what being in the message means.</summary>
    private static void AssertTheNextKeyGoesToTheMessage(AppUnderMouse app, string after)
    {
        app.Settle();
        var before = app.EndKeysInThePage();
        OsInput.PressKey(OsInput.VK_END);
        app.WaitUntil(() => app.EndKeysInThePage() == before + 1,
                      () => after + ": End did not reach the message; focus is on " + app.FocusedDescription);
    }

    /// <summary>Escape until no menu is open and the menu bar has let go of focus.</summary>
    private static void EscapeFromTheMenus(AppUnderMouse app)
    {
        app.Settle();
        OsInput.PressKey(OsInput.VK_ESCAPE);
        app.WaitUntil(() => !app.IsAMenuOpen, "Escape did not close the menu");
        app.Settle();
        // Escape in an open menu goes to the menu bar first, as in any Windows app.
        if (app.IsMenuBarFocused) OsInput.PressKey(OsInput.VK_ESCAPE);
        app.WaitUntil(() => !app.IsMenuBarFocused, () => "Escape did not leave the menu bar; focus is on " + app.FocusedDescription);
    }

    private static void OpenTheMessageMenu(AppUnderMouse app, bool byMouse = false)
    {
        if (byMouse) app.ClickMenu("_Message");
        else OsInput.PressAltKey(OsInput.VK_M);
        app.WaitUntil(() => app.IsAMenuOpen, () => "the Message menu did not open; focus is on " + app.FocusedDescription);
        // An item that opens under the pointer takes focus (#864).
        if (byMouse) OsInput.ParkPointer();
        app.Settle();
    }

    [StaTheory(Skip = InputTests.MouseSkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("Alt")]
    [InlineData("the Message menu")]
    [InlineData("the Message menu by mouse")]
    [InlineData("a toolbar button's dialog")]
    [InlineData("the palette")]
    [InlineData("the palette from its menu")]
    [InlineData("another window, from the open menu")]
    public void BackingOutWhileReadingGoesBackToTheMessage(string of)
    {
        Run(app =>
        {
            ReadWithTheFolderTreeOnAnotherAccount(app);
            switch (of)
            {
                case "Alt":
                    OsInput.PressKey(OsInput.VK_MENU);
                    app.WaitUntil(() => app.IsMenuBarFocused, () => "Alt did not go to the menu bar; focus is on " + app.FocusedDescription);
                    EscapeFromTheMenus(app);
                    break;
                case "the Message menu" or "the Message menu by mouse":
                    OpenTheMessageMenu(app, byMouse: of.EndsWith("mouse", StringComparison.Ordinal));
                    EscapeFromTheMenus(app);
                    break;
                case "a toolbar button's dialog":
                    app.FocusToolbarButton("Accounts");
                    app.Settle();
                    OsInput.PressKey(OsInput.VK_SPACE);
                    BackOutOfTheWindow(app);
                    break;
                case "the palette":
                    OsInput.PressKeyWith(OsInput.VK_P, ctrl: true, shift: true);
                    BackOutOfTheWindow(app);
                    break;
                case "the palette from its menu":
                    OsInput.PressAltKey(OsInput.VK_T);
                    app.WaitUntil(() => app.IsAMenuOpen, () => "Alt+T opened no menu; focus is on " + app.FocusedDescription);
                    app.Settle();
                    OsInput.PressKey(OsInput.VK_P);
                    BackOutOfTheWindow(app);
                    break;
                default:
                    OpenTheMessageMenu(app);
                    app.SwitchToAnotherWindowAndBack();
                    break;
            }
            AssertTheNextKeyGoesToTheMessage(app, of);
        });
    }

    /// <summary>
    /// The menu gets the Escape, not the page, where it would close the message. Twice, since WPF's record of focus
    /// differs the second time: it names the message, as it does after F6 or Enter.
    /// </summary>
    [StaTheory(Skip = InputTests.MouseSkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("SyncRangeButton", false)]
    [InlineData("SyncRangeButton", true)]
    [InlineData("ViewModeButton", false)]
    [InlineData("ViewModeButton", true)]
    public void BackingOutOfAToolbarButtonsMenuWhileReadingGoesBackToTheMessage(string button, bool byMouse)
    {
        Run(app =>
        {
            ReadWithTheFolderTreeOnAnotherAccount(app);
            for (var time = 1; time <= 2; time++)
            {
                if (byMouse)
                {
                    app.ClickToolbarButton(button);
                    OsInput.ParkPointer();
                }
                else
                {
                    app.FocusToolbarButton(button);
                    app.Settle();
                    OsInput.PressKey(OsInput.VK_SPACE);
                }
                app.WaitUntil(() => app.IsButtonsMenuFocused(button), () => $"time {time}: the button's menu did not open; focus is on " + app.FocusedDescription);
                app.Settle();
                OsInput.PressKey(OsInput.VK_ESCAPE);
                app.WaitUntil(() => !app.IsButtonsMenuOpen(button), $"time {time}: Escape did not close the button's menu");
                app.Settle();
                Assert.True(app.IsMessageOpen, $"time {time}: Escape in the button's menu closed the message.");
                AssertTheNextKeyGoesToTheMessage(app, $"{button}, time {time}");
            }
        });
    }

    private static void BackOutOfTheWindow(AppUnderMouse app)
    {
        app.WaitUntil(() => app.HasOwnedWindow && !app.IsMainWindowActive, "no window opened over the main one");
        app.Settle();
        OsInput.PressKey(OsInput.VK_ESCAPE);
        app.WaitUntil(() => !app.HasOwnedWindow && app.IsMainWindowActive, "Escape did not close the window");
    }

    [StaTheory(Skip = InputTests.MouseSkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("menu")]
    [InlineData("menu by mouse")]
    [InlineData("toolbar")]
    [InlineData("toolbar by mouse")]
    [InlineData("palette")]
    [InlineData("a question from the menu")]
    [InlineData("a question from the toolbar")]
    public void ACommandThatLeavesTheMessageOpenGoesBackToIt(string way)
    {
        Run(app =>
        {
            ReadWithTheFolderTreeOnAnotherAccount(app);
            if (way.StartsWith("a question", StringComparison.Ordinal))
            {
                // The app's own message box, answered with a real key.
                app.PutMailInTheTrash();
                AskToEmptyTrash(app, way.EndsWith("menu", StringComparison.Ordinal) ? "menu" : "toolbar");
                app.WaitUntil(() => !app.IsMainWindowActive, "Empty Trash asked nothing");
                app.Settle();
                OsInput.PressKey(OsInput.VK_N);
                app.WaitUntil(() => app.IsMainWindowActive, "N did not answer the question");
            }
            else if (way.StartsWith("menu", StringComparison.Ordinal))
            {
                OpenTheMessageMenu(app, byMouse: way != "menu");
                app.ChooseOpenMenuItem("mail.copyMessages");
                app.WaitUntil(() => app.MessagesOnTheClipboard.Count == 1, "Copy copied nothing");
                Assert.Equal([app.Messages[0].MessageId], app.MessagesOnTheClipboard);
            }
            else
            {
                var asked = app.RecordQuestions(answer: false);
                AskToEmptyTrash(app, way);
                app.WaitUntil(() => asked.Count == 1, () => "nothing was asked; focus is on " + app.FocusedDescription);
            }
            AssertTheNextKeyGoesToTheMessage(app, way);
        });
    }

    /// <summary>Going back to the message is only for focus nobody put anywhere.</summary>
    [StaTheory(Skip = InputTests.MouseSkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("the folder tree")]
    [InlineData("the message list")]
    [InlineData("the toolbar, after another window")]
    public void GoingSomewhereElseFromTheToolbarWhileReadingStaysThere(string place)
    {
        Run(app =>
        {
            ReadWithTheFolderTreeOnAnotherAccount(app);
            app.FocusToolbarButton("Empty Trash");
            app.Settle();
            Assert.True(app.IsToolbarFocused, "focus did not stay on the toolbar; it is on " + app.FocusedDescription);
            Func<bool> there = () => app.IsToolbarFocused;
            if (place == "the folder tree")
            {
                OsInput.PressCtrlKey(OsInput.VK_2);
                there = () => app.FocusedTreeItemLabel == app.Inbox.Label;
            }
            else if (place == "the message list")
            {
                OsInput.PressCtrlKey(OsInput.VK_3);
                there = () => app.FocusedMessage is not null;
            }
            else app.SwitchToAnotherWindowAndBack();
            app.WaitUntil(there, () => "focus did not go to " + place + "; it is on " + app.FocusedDescription);
            app.Settle();
            Assert.True(there(), "focus did not stay in " + place + "; it is on " + app.FocusedDescription);
            Assert.True(app.IsMessageOpen, "the message closed, so this proves nothing.");
        });
    }

    /// <summary>The status bar counts as the message for commands (#1469), but a menu opened there goes back there.</summary>
    [StaFact(Skip = InputTests.MouseSkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void BackingOutOfAMenuOpenedFromTheStatusBarStaysInTheStatusBar()
    {
        Run(app =>
        {
            ReadWithTheFolderTreeOnAnotherAccount(app);
            app.PressF6To("the status bar", () => app.IsStatusBarFocused);
            OpenTheMessageMenu(app);
            EscapeFromTheMenus(app);
            app.Settle();
            Assert.True(app.IsStatusBarFocused, "focus is on " + app.FocusedDescription);
        });
    }

    [StaFact(Skip = InputTests.MouseSkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void AMessageThatClosesWhileItsMenuIsOpenLeavesFocusInTheList()
    {
        Run(app =>
        {
            app.ReadOneMessageWithAnotherSelected();
            OpenTheMessageMenu(app);
            app.CloseTheMessage();
            app.Settle();
            EscapeFromTheMenus(app);
            app.WaitUntil(() => app.FocusedMessage == app.Messages[2], () => "focus is on " + app.FocusedDescription);
            // And the arrow keys work there.
            OsInput.PressKey(OsInput.VK_DOWN);
            app.WaitUntil(() => app.FocusedMessage == app.Messages[3], () => "Down went to " + app.FocusedDescription);
        });
    }

    /// <summary>
    /// One message is open and another selected in the list. After Save from the menu, a second command goes by the
    /// open message too: focus used to go back to the list's row, and Delete took that one (#1473).
    /// </summary>
    [StaTheory(Skip = InputTests.MouseSkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("menu")]
    [InlineData("toolbar")]
    [InlineData("palette")]
    public void DeleteAfterSaveFromTheMenuStillTakesTheOpenMessage(string way)
    {
        Run(app =>
        {
            app.ReadOneMessageWithAnotherSelected();
            app.SaveAsTextIntoAnEmptyFolder();
            app.Mail.BodiesAsked.Clear();
            OsInput.PressAltKey(OsInput.VK_F);
            app.WaitUntil(() => app.IsFileMenuOpen, () => "Alt+F opened no menu; focus is on " + app.FocusedDescription);
            app.Settle();
            app.ChooseOpenMenuItem("mail.save");
            app.WaitUntil(() => !app.Mail.BodiesAsked.IsEmpty, () => "Save saved nothing; focus is on " + app.FocusedDescription);
            app.Settle();
            Assert.Equal([app.Messages[0].MessageId], app.Mail.BodiesAsked.Distinct());
            Assert.True(app.IsMainWindowActive, "Save left another window in front.");

            // Not the Delete key: relayed out of the page, it does nothing in this harness (see DeleteInAMessagesTabClosesTheTab).
            if (way == "palette") ChooseFromThePalette(app, "mail.delete");
            else if (way == "toolbar") app.ClickToolbarButton("Delete");
            else
            {
                OpenTheMessageMenu(app);
                app.ChooseOpenMenuItem("mail.delete");
            }
            app.WaitUntil(() => !app.Mail.Trashed.IsEmpty, () => "nothing was deleted; focus is on " + app.FocusedDescription);
            app.Settle();
            Assert.Equal([app.Messages[0].MessageId], app.Mail.Trashed);
            app.WaitUntil(() => app.FocusedMessage == app.Messages[2],
                          () => "focus did not go to the selected message; it is on " + app.FocusedDescription);
        });
    }

    /// <summary>
    /// Delete in a message's tab closes the tab with the message. It used to stay, and going to the list and then the
    /// tab showed the deleted message again, where a second Delete left focus in an empty page (#1469).
    /// </summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void DeleteInAMessagesTabClosesTheTab(bool conversations, bool withAnotherTab)
    {
        Run(app =>
        {
            app.ReadInTabs(withAnotherTab ? [app.Messages[3], app.Messages[0]] : [app.Messages[0]]);
            if (conversations) app.ShowConversations();
            app.Settle();
            // From a header field: a command relayed out of the page looks through the Application's windows, which
            // belong to another thread in this harness.
            app.FocusAHeaderField();
            app.Settle();

            OsInput.PressKey(OsInput.VK_DELETE);
            app.WaitUntil(() => app.Mail.Trashed.Count == 1, () => "Delete deleted nothing; focus is on " + app.FocusedDescription);
            if (conversations) app.ShowConversations();   // the rebuild, which this harness has to make itself
            app.Settle();
            CheckTheListHasFocus("after Delete");

            OsInput.PressCtrlKey(OsInput.VK_3);
            app.Settle();
            CheckTheListHasFocus("after Ctrl+3");

            // With no tab left there is none for Ctrl+Tab to go to.
            if (withAnotherTab)
            {
                OsInput.PressCtrlKey(OsInput.VK_TAB);
                app.WaitUntil(() => app.IsMessageOpen && app.SelectedMessageIs(app.Messages[3]), "Ctrl+Tab did not go to the tab that is left");
            }
            Assert.Equal("1", Assert.Single(app.Mail.Trashed));

            void CheckTheListHasFocus(string when)
            {
                Assert.True(app.Tabs == (withAnotherTab ? "*Messages, Message 4" : "*Messages"), when + ", the tabs are " + app.Tabs);
                Assert.False(app.IsMessageOpen, when + ", a message is open.");
                Assert.False(app.BodyHasFocus, when + ", focus is in the empty page.");
                Assert.True(conversations ? app.FocusedConversationIndex >= 0 : app.FocusedMessage is not null,
                            when + ", focus is on " + app.FocusedDescription);
            }
        });
    }

    /// <summary>With no row left to land on, focus goes to the empty list, not into the page that closed (#1469).</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(true)]
    [InlineData(false)]
    public void DeletingTheOnlyMessageWhileReadingItGoesToTheEmptyList(bool inATab)
    {
        Run(app =>
        {
            app.Messages.RemoveRange(1, app.Messages.Count - 1);
            app.ReadInTabs([app.Messages[0]], inATab ? MessageOpenMode.Tab : MessageOpenMode.ReadingPane);
            app.FocusAHeaderField();
            app.Settle();

            OsInput.PressKey(OsInput.VK_DELETE);
            app.WaitUntil(() => app.Mail.Trashed.Count == 1, () => "Delete deleted nothing; focus is on " + app.FocusedDescription);
            app.Settle();

            Assert.False(app.IsMessageOpen);
            Assert.True(app.IsMessageListItselfFocused, "focus is on " + app.FocusedDescription);

            // From the blank page, neither key went anywhere.
            const ushort VK_TAB = 0x09;
            foreach (var (key, back) in new[] { ("Tab", false), ("Shift+Tab", true) })
            {
                OsInput.PressKey(VK_TAB, shift: back);
                app.WaitUntil(() => app.IsAControlFocused && !app.IsMessageListItselfFocused,
                              () => key + " did not leave the list; focus is on " + app.FocusedDescription);
                app.Settle();
                Assert.False(app.BodyHasFocus, key + " went into the empty page.");
                OsInput.PressKey(VK_TAB, shift: !back);
                app.WaitUntil(() => app.IsMessageListItselfFocused,
                              () => "focus did not come back to the list after " + key + "; it is on " + app.FocusedDescription);
                app.Settle();
            }
        });
    }

    /// <summary>
    /// Delete on the tab strip, whose tab then closes: focus stays in the strip, on its active tab, never on the bare
    /// strip, where the arrow keys do nothing (#1469). Only someone in the list or the message is taken to the next row.
    /// </summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void DeleteOnTheTabStripLeavesFocusWhereTheArrowKeysWork(bool conversations, bool withAnotherTab)
    {
        Run(app =>
        {
            app.ReadInTabs(withAnotherTab ? [app.Messages[3], app.Messages[0]] : [app.Messages[0]]);
            if (conversations) app.ShowConversations();
            app.Settle();
            app.FocusTheActiveTab();
            app.Settle();

            OsInput.PressKey(OsInput.VK_DELETE);
            app.WaitUntil(() => app.Mail.Trashed.Count == 1, () => "Delete deleted nothing; focus is on " + app.FocusedDescription);
            if (conversations) app.ShowConversations();   // the rebuild, which this harness has to make itself
            app.Settle();

            Assert.True(app.FocusedTab == "Messages", "focus is on " + app.FocusedDescription);
            if (!withAnotherTab) return;   // there is nowhere for the arrow keys to go
            OsInput.PressKey(OsInput.VK_RIGHT);
            app.WaitUntil(() => app.FocusedTab == "Message 4", () => "Right did nothing; focus is on " + app.FocusedDescription);
        });
    }

    /// <summary>
    /// A move can finish long after it was asked for. Focus it puts back in the grouped view must not come out of
    /// the toolbar, or out of another window, such as a reply being written (#1469).
    /// </summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("the message")]
    [InlineData("the toolbar")]
    [InlineData("the tab strip")]
    [InlineData("another window")]
    public void AMoveThatFinishesLateTakesFocusOnlyFromTheMessage(string userIsIn)
    {
        Run(app =>
        {
            app.ReadInTabs([app.Messages[0]]);
            app.ShowConversations();
            app.Settle();
            app.FocusAHeaderField();
            app.Settle();
            var landed = app.Mail.HoldMoves = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            app.MoveTo("Projects");
            app.WaitUntil(() => app.Mail.Moved.Count == 1, "nothing was moved");
            app.TakeFromTheList(app.Messages[0]);   // as a tab's message from another folder: no group changes
            app.Settle();
            if (userIsIn == "the toolbar") app.FocusToolbarButton("New");   // the first: a late one can be in the overflow
            if (userIsIn == "the tab strip") app.FocusTheActiveTab();
            if (userIsIn == "another window") app.TypeInAnotherWindow();
            app.Settle();

            landed.SetResult();
            app.WaitUntil(() => !app.IsMessageOpen, "the moved message did not close");
            app.Settle();

            var where = "focus is on " + app.FocusedDescription;
            if (userIsIn == "the toolbar") Assert.True(app.IsToolbarButtonFocused("New"), where);
            else if (userIsIn == "the tab strip") Assert.True(app.FocusedTab == "Messages", where);
            else if (userIsIn == "another window") Assert.True(app.IsOtherWindowsTextFocused, where);
            else Assert.True(app.FocusedConversationIndex >= 0, where);
        });
    }

    /// <summary>
    /// A search box keeps the keys it edits with, though a message is selected and a command has the key: its
    /// own (Delete), or one the user gave it (the rest) (#1469).
    /// </summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("Delete", false, "essage")]
    [InlineData("Backspace", false, "messag")]
    [InlineData("Shift+Delete", false, "essage")]
    [InlineData("Ctrl+Delete", false, "")]
    [InlineData("Ctrl+Backspace", false, "")]
    [InlineData("K", false, "kmessage")]
    [InlineData("Shift+Comma", false, "<message")]
    [InlineData("Delete", true, "essage")]
    [InlineData("Backspace", true, "messag")]
    [InlineData("K", true, "kmessage")]
    public void AKeyThatEditsTextInASearchBoxRunsNoCommand(string key, bool inTheCalendar, string left)
    {
        Run(app =>
        {
            app.SearchFor("message", inTheCalendar);
            var (vk, shortcut, modifiers) = key switch
            {
                "Delete"         => (OsInput.VK_DELETE, System.Windows.Input.Key.Delete, System.Windows.Input.ModifierKeys.None),
                "Shift+Delete"   => (OsInput.VK_DELETE, System.Windows.Input.Key.Delete, System.Windows.Input.ModifierKeys.Shift),
                "Ctrl+Delete"    => (OsInput.VK_DELETE, System.Windows.Input.Key.Delete, System.Windows.Input.ModifierKeys.Control),
                "Backspace"      => (OsInput.VK_BACK, System.Windows.Input.Key.Back, System.Windows.Input.ModifierKeys.None),
                "Ctrl+Backspace" => (OsInput.VK_BACK, System.Windows.Input.Key.Back, System.Windows.Input.ModifierKeys.Control),
                "K"              => (OsInput.VK_K, System.Windows.Input.Key.K, System.Windows.Input.ModifierKeys.None),
                _                => (OsInput.VK_OEM_COMMA, System.Windows.Input.Key.OemComma, System.Windows.Input.ModifierKeys.Shift),
            };
            // Delete is left to the command that ships with it, for a message; the calendar has to be given one.
            if (key != "Delete" || inTheCalendar) app.GiveACommandTheKey(shortcut, modifiers);
            if (vk != OsInput.VK_BACK) OsInput.PressKey(OsInput.VK_HOME);
            if (key == "Shift+Delete") OsInput.PressKey(OsInput.VK_RIGHT, shift: true);   // cuts what is selected
            app.Settle();

            OsInput.PressKeyWith(vk, ctrl: modifiers.HasFlag(System.Windows.Input.ModifierKeys.Control),
                                 shift: modifiers.HasFlag(System.Windows.Input.ModifierKeys.Shift));
            app.Settle();

            Assert.Empty(app.Mail.Trashed);
            Assert.Equal(0, app.TimesTheCommandRan);
            Assert.Equal(left, app.SearchTextIn(inTheCalendar));
        }, withCalendar: inTheCalendar);
    }

    /// <summary>A key a text box has no use for still runs its command from the search box.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("Ctrl+U")]
    [InlineData("Ctrl+J")]
    [InlineData("F7")]
    public void AnyOtherKeyInTheSearchBoxStillRunsItsCommand(string key)
    {
        Run(app =>
        {
            app.SearchFor("message", inTheCalendar: false);
            switch (key)
            {
                case "Ctrl+U":
                    var selected = Assert.IsType<MailMessageSummary>(app.TheSelectedMessage);
                    app.On(() => { selected.IsRead = true; });
                    app.Settle();
                    OsInput.PressCtrlKey(OsInput.VK_U);
                    app.WaitUntil(() => app.On(() => !selected.IsRead), "Ctrl+U did not mark the selected message as unread");
                    break;
                case "Ctrl+J":
                    app.GiveACommandTheKey(System.Windows.Input.Key.J, System.Windows.Input.ModifierKeys.Control);
                    OsInput.PressCtrlKey(OsInput.VK_J);
                    app.WaitUntil(() => app.TimesTheCommandRan == 1, "Ctrl+J did not run its command");
                    break;
                default:
                    app.GiveACommandTheKey(System.Windows.Input.Key.F7, System.Windows.Input.ModifierKeys.None);
                    OsInput.PressKey(OsInput.VK_F7);
                    app.WaitUntil(() => app.TimesTheCommandRan == 1, "F7 did not run its command");
                    break;
            }
            Assert.Equal("message", app.SearchTextIn(theCalendar: false));
        });
    }

    /// <summary>
    /// With one message being read and another selected in the list, Delete takes the one being read, however
    /// it is asked for, and the selection stays and gets focus (#1469).
    /// </summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("header field")]
    [InlineData("menu")]
    [InlineData("menu, never having left the message")]
    [InlineData("toolbar")]
    [InlineData("toolbar by mouse")]
    [InlineData("palette")]
    public void DeleteWhileReadingTakesTheMessageBeingRead(string way)
    {
        Run(app =>
        {
            app.ReadOneMessageWithAnotherSelected(byClick: way != "menu, never having left the message");
            switch (way)
            {
                case "header field":
                    app.FocusAHeaderField();
                    app.Settle();
                    OsInput.PressKey(OsInput.VK_DELETE);
                    break;
                case "menu" or "menu, never having left the message":
                    OsInput.PressAltKey(OsInput.VK_M);
                    app.WaitUntil(() => app.IsAMenuOpen, () => "Alt+M opened no menu; focus is on " + app.FocusedDescription);
                    app.Settle();
                    app.ChooseOpenMenuItem("mail.delete");
                    break;
                case "toolbar":
                    app.FocusToolbarButton("Delete");
                    app.Settle();
                    OsInput.PressKey(OsInput.VK_SPACE);
                    break;
                case "toolbar by mouse":
                    app.ClickToolbarButton("Delete");
                    break;
                default:
                    ChooseFromThePalette(app, "mail.delete");
                    break;
            }

            app.WaitUntil(() => !app.Mail.Trashed.IsEmpty, () => "nothing was deleted; focus is on " + app.FocusedDescription);
            app.Settle();
            Assert.Equal([app.Messages[0].MessageId], app.Mail.Trashed);
            Assert.False(app.IsMessageOpen);
            Assert.True(app.SelectedMessageIs(app.Messages[2]), "the list's selection moved. " + app.MessageListState);
            app.WaitUntil(() => app.FocusedMessage == app.Messages[2],
                          () => "focus did not go to the selected message; it is on " + app.FocusedDescription);
        });
    }

    /// <summary>
    /// Paste from the Message menu goes where the user was when they opened it (#1511). A click in the message
    /// leaves WPF's record of focus on the tree item left before it, and the closing menu gives focus back there.
    /// </summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(true, "INBOX/Projects")]
    [InlineData(false, "Archive")]
    public void PasteFromTheMenuGoesToTheFolderTreesSelectionOnlyWhenTheUserIsThere(bool backInTheMessage, string expected)
    {
        Run(app =>
        {
            var archive = app.AddFolder("Archive");
            app.ClickFolderLabel(app.Inbox);
            app.WaitUntil(() => app.SelectedFolderIs(app.Inbox), "setup: the click did not open Inbox");
            app.Settle();
            app.ListTheMessages();
            app.Settle();
            app.FocusMessageRow(app.Messages[2]);
            OsInput.PressKey(OsInput.VK_HOME);
            app.WaitUntil(() => app.SelectedMessages.Count == 1, () => "setup: no message is selected. " + app.MessageListState);
            var cut = app.SelectedMessages[0].MessageId;
            OsInput.PressCtrlKey(OsInput.VK_X);
            app.WaitUntil(() => app.MessagesOnTheClipboard.Count == 1, () => "Ctrl+X cut nothing; focus is on " + app.FocusedDescription);

            app.ClickFolderLabel(app.Subfolder);
            app.WaitUntil(() => app.SelectedFolderIs(app.Subfolder), "setup: the click did not open Projects");
            app.Settle();
            app.ListTheMessages();
            app.Settle();
            app.OpenMessageWithItsBody(app.Messages[3]);
            app.FocusFolder(app.Subfolder);
            app.Settle();
            OsInput.PressKey(OsInput.VK_DOWN);
            app.WaitUntil(() => app.TreeSelection == archive.Label, () => "setup: Down did not reach Archive but " + app.TreeSelection);
            app.Settle();
            if (backInTheMessage) app.ClickInTheMessageBody();
            Assert.True(app.SelectedFolderIs(app.Subfolder), "setup: moving in the tree opened " + app.OpenFolder);

            OsInput.PressAltKey(OsInput.VK_M);
            app.WaitUntil(() => app.IsAMenuOpen, () => "Alt+M opened no menu; focus is on " + app.FocusedDescription);
            app.Settle();
            app.ChooseOpenMenuItem("mail.pasteMessages");

            app.WaitUntil(() => !app.Mail.MovedTo.IsEmpty, () => "nothing was pasted: " + app.OpenFolder + "; focus is on " + app.FocusedDescription);
            app.Settle();
            Assert.Equal([expected], app.Mail.MovedTo);
            Assert.Equal([cut], app.Mail.Moved);
            if (backInTheMessage) AssertTheNextKeyGoesToTheMessage(app, "Paste Messages");
        });
    }

    /// <summary>
    /// The commands the window runs itself, chosen from the palette while reading. Save, Save All Attachments
    /// and Print are told apart by the message whose body they ask for, which they are not given, so none of
    /// them goes on to a dialog.
    /// </summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("mail.cutMessages")]
    [InlineData("mail.copyMessages")]
    [InlineData("mail.toggleFlag")]
    [InlineData("mail.save")]
    [InlineData("mail.saveAttachments")]
    [InlineData("mail.print")]
    [InlineData("move")]
    public void AWindowCommandWhileReadingTakesTheMessageBeingRead(string command)
    {
        Run(app =>
        {
            app.ReadOneMessageWithAnotherSelected();
            app.SaveAsTextIntoAnEmptyFolder();
            app.Mail.BodiesAsked.Clear();
            app.Mail.NoBodies = true;

            // Move asks for the folder in a window of its own; this is the command once one is chosen.
            if (command == "move") app.MoveTo("Projects");
            else ChooseFromThePalette(app, command);

            IEnumerable<string> ActedOn() => command switch
            {
                "mail.cutMessages" or "mail.copyMessages" => app.MessagesOnTheClipboard,
                "mail.toggleFlag" => app.FlaggedMessages,
                "move" => app.Mail.Moved,
                _ => app.Mail.BodiesAsked,
            };
            app.WaitUntil(() => ActedOn().Any(), () => command + " acted on nothing; focus is on " + app.FocusedDescription);
            app.Settle();
            Assert.Equal([app.Messages[0].MessageId], ActedOn().Distinct());
            Assert.True(app.SelectedMessageIs(app.Messages[2]), "the list's selection moved. " + app.MessageListState);
        });
    }

    /// <summary>
    /// F6 goes from the message to the toolbar by way of the status bar, and the user is still in the message on
    /// both, so Delete there takes the message (#1469). Every step is a key press, since where focus was before
    /// each one is what is under test.
    /// </summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("F6, F6, the Delete button")]
    [InlineData("F6, the Message menu")]
    [InlineData("F6, the Delete key")]
    [InlineData("F6, the palette")]
    [InlineData("F6, F6, Shift+F6, the Delete key")]
    public void DeleteFromAPaneReachedFromTheMessageTakesTheMessage(string way)
    {
        Run(app =>
        {
            app.ReadOneMessageWithAnotherSelected();
            app.PressF6To("the status bar", () => app.IsStatusBarFocused);
            if (way.StartsWith("F6, F6", StringComparison.Ordinal)) app.PressF6To("the toolbar", () => app.IsToolbarFocused);
            if (way.Contains("Shift+F6", StringComparison.Ordinal)) app.PressF6To("the status bar", () => app.IsStatusBarFocused, back: true);
            DeleteFromHere(app, way);

            app.WaitUntil(() => !app.Mail.Trashed.IsEmpty, () => "nothing was deleted; focus is on " + app.FocusedDescription);
            app.Settle();
            Assert.Equal([app.Messages[0].MessageId], app.Mail.Trashed);
            Assert.False(app.IsMessageOpen);
            Assert.True(app.SelectedMessageIs(app.Messages[2]), "the list's selection moved. " + app.MessageListState);
        });
    }

    /// <summary>
    /// The other way round, Shift+F6 goes through the message list, the folder tree and the accounts, so the user
    /// has left the message, and Delete takes the selection though the message is still open. So it does from the
    /// status bar beyond the toolbar.
    /// </summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("from the message, the Delete button")]
    [InlineData("from the list, the Delete button")]
    [InlineData("from the list, the Message menu")]
    [InlineData("from the list, on to the status bar, the Delete key")]
    public void DeleteFromAPaneReachedFromTheListTakesTheSelection(string way)
    {
        Run(app =>
        {
            app.ReadOneMessageWithAnotherSelected();
            if (way.StartsWith("from the message", StringComparison.Ordinal))
            {
                app.PressF6To("the header fields", () => app.FocusedField == "SubjectField", back: true);
                app.PressF6To("the message list", () => app.FocusedMessage == app.Messages[2], back: true);
            }
            else
            {
                app.FocusMessageRow(app.Messages[2]);
                app.WaitUntil(() => app.FocusedMessage == app.Messages[2], () => "setup: focus is on " + app.FocusedDescription);
                app.Settle();
            }
            app.PressF6To("the folder tree", () => app.FocusedTreeItemLabel == app.Inbox.Label, back: true);
            app.PressF6To("the accounts", () => app.FocusedAccount is not null, back: true);
            app.PressF6To("the toolbar", () => app.IsToolbarFocused, back: true);
            if (way.Contains("status bar", StringComparison.Ordinal)) app.PressF6To("the status bar", () => app.IsStatusBarFocused, back: true);
            Assert.True(app.IsMessageOpen, "setup: moving between panes closed the message.");
            DeleteFromHere(app, way);

            app.WaitUntil(() => !app.Mail.Trashed.IsEmpty, () => "nothing was deleted; focus is on " + app.FocusedDescription);
            app.Settle();
            Assert.Equal([app.Messages[2].MessageId], app.Mail.Trashed);
        });
    }

    /// <summary>Asks for Delete from where focus is, by the last part of <paramref name="way"/>.</summary>
    private static void DeleteFromHere(AppUnderMouse app, string way)
    {
        if (way.EndsWith("the Delete key", StringComparison.Ordinal)) OsInput.PressKey(OsInput.VK_DELETE);
        else if (way.EndsWith("the palette", StringComparison.Ordinal)) ChooseFromThePalette(app, "mail.delete");
        else if (way.EndsWith("the Message menu", StringComparison.Ordinal))
        {
            OsInput.PressAltKey(OsInput.VK_M);
            app.WaitUntil(() => app.IsAMenuOpen, () => "Alt+M opened no menu; focus is on " + app.FocusedDescription);
            app.Settle();
            app.ChooseOpenMenuItem("mail.delete");
        }
        else
        {
            for (var i = 0; i < 10 && !app.IsToolbarButtonFocused("Delete"); i++)
            {
                OsInput.PressKey(OsInput.VK_RIGHT);
                app.Settle();
            }
            Assert.True(app.IsToolbarButtonFocused("Delete"), "Right did not reach the Delete button; focus is on " + app.FocusedDescription);
            OsInput.PressKey(OsInput.VK_SPACE);
        }
    }

    /// <summary>From the list, the same commands act on everything selected there, with another message open.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("menu")]
    [InlineData("palette")]
    public void DeleteFromTheListTakesTheSelection(string way)
    {
        Run(app =>
        {
            app.ReadOneMessageWithAnotherSelected();
            app.FocusMessageRow(app.Messages[2]);
            app.WaitUntil(() => app.FocusedMessage == app.Messages[2],
                          () => "setup: focus did not go to the third message; it is on " + app.FocusedDescription);
            app.Settle();
            app.AlsoSelect(app.Messages[3]);
            app.Settle();
            Assert.True(app.IsMessageOpen, "setup: moving to the list closed the message.");

            if (way == "menu")
            {
                OsInput.PressAltKey(OsInput.VK_M);
                app.WaitUntil(() => app.IsAMenuOpen, () => "Alt+M opened no menu; focus is on " + app.FocusedDescription);
                app.Settle();
                app.ChooseOpenMenuItem("mail.delete");
            }
            else ChooseFromThePalette(app, "mail.delete");

            app.WaitUntil(() => !app.Mail.Trashed.IsEmpty, () => "nothing was deleted; focus is on " + app.FocusedDescription);
            app.Settle();
            Assert.Equal([app.Messages[2].MessageId, app.Messages[3].MessageId], app.Mail.Trashed.Order());
        });
    }

    /// <summary>
    /// The Message menu with nothing to act on (#1478), by real keys: Down stops on every item, those that can't
    /// act are reported as not enabled, and Enter or the access key on one does nothing and leaves the menu open.
    /// </summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void TheArrowKeysReachUnavailableMessageMenuItemsAndEnterDoesNothing()
    {
        Run(app =>
        {
            app.ClickFolderLabel(app.Inbox);
            app.WaitUntil(() => app.SelectedFolderIs(app.Inbox), "setup: the click did not open Inbox");
            app.Settle();
            app.SelectNoMessage();
            app.Settle();

            OsInput.PressAltKey(OsInput.VK_M);
            app.WaitUntil(() => app.IsAMenuOpen, () => "Alt+M opened no menu; focus is on " + app.FocusedDescription);
            app.Settle();
            var reached = new List<(string Id, bool Enabled)>();
            for (var i = 0; i < 21; i++)
            {
                if (i > 0) { OsInput.PressKey(OsInput.VK_DOWN); app.Settle(); }
                reached.Add(app.FocusedMenuItem ?? throw new InvalidOperationException("focus left the menu for " + app.FocusedDescription));
            }

            Assert.Equal(21, reached.Select(r => r.Id).Distinct().Count());
            foreach (var id in NeedAMessage)
                Assert.False(reached.Single(r => r.Id == id).Enabled, id + " is reported as available with no message selected");
            Assert.True(reached.Single(r => r.Id == "mail.sendReceive").Enabled);

            // Create Rule, the last item, says why from its key. Here it does nothing at all.
            var status = app.StatusText;
            OsInput.PressKey(OsInput.VK_RETURN);
            app.Settle();
            Assert.True(app.IsAMenuOpen, "Enter on an unavailable item closed the menu");
            Assert.Equal("mail.createRuleFromMessage", app.FocusedMenuItem?.Id);
            OsInput.PressKey(OsInput.VK_D);
            app.Settle();
            Assert.True(app.IsAMenuOpen, "Delete's access key closed the menu");
            Assert.Equal(status, app.StatusText);
            Assert.True(app.Mail.Trashed.IsEmpty);

            OsInput.PressKey(OsInput.VK_ESCAPE);
            app.Settle();
            OsInput.PressKey(OsInput.VK_ESCAPE);
            app.WaitUntil(() => !app.IsAMenuOpen, "Escape did not close the menu");
        });
    }

    /// <summary>The state is worked out again each time the menu opens, and goes by the message being read.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void WhileReadingTheMessageMenuIsAvailableForTheOpenMessage()
    {
        Run(app =>
        {
            app.ReadOneMessageWithAnotherSelected();
            app.SelectNoMessage();
            app.Settle();
            Assert.True(app.BodyHasFocus, "setup: focus left the message body");

            OsInput.PressAltKey(OsInput.VK_M);
            app.WaitUntil(() => app.IsAMenuOpen, () => "Alt+M opened no menu; focus is on " + app.FocusedDescription);
            app.Settle();
            Assert.Equal(("mail.reply", true), app.FocusedMenuItem);
            app.ChooseOpenMenuItem("mail.delete");

            app.WaitUntil(() => !app.Mail.Trashed.IsEmpty, () => "nothing was deleted; focus is on " + app.FocusedDescription);
            app.Settle();
            Assert.Equal([app.Messages[0].MessageId], app.Mail.Trashed);

            // Nothing is open or selected now, so the same item is unavailable.
            if (app.IsMessageOpen)
            {
                OsInput.PressKey(OsInput.VK_ESCAPE);
                app.WaitUntil(() => !app.IsMessageOpen, () => "Escape did not close the message; focus is on " + app.FocusedDescription);
            }
            app.SelectNoMessage();
            app.Settle();
            OsInput.PressAltKey(OsInput.VK_M);
            app.WaitUntil(() => app.IsAMenuOpen, () => "Alt+M opened no menu; focus is on " + app.FocusedDescription);
            app.Settle();
            Assert.Equal(("mail.reply", false), app.FocusedMenuItem);
        });
    }

    /// <summary>
    /// The menu opened again before the server has answered (#1478): Delete is unavailable while the first one
    /// runs, and available as soon as it is over, with the menu still open.
    /// </summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void AnOpenMessageMenuKeepsUpWithADeleteThatFinishes()
    {
        Run(app =>
        {
            app.ListInbox();
            app.FocusMessageRow(app.Messages[2]);
            OsInput.PressKey(OsInput.VK_HOME);
            app.WaitUntil(() => app.SelectedMessages.Count == 1, () => "setup: no message is selected. " + app.MessageListState);
            app.Mail.HoldTrash = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            app.OpenTheMessageMenu();
            app.ChooseOpenMenuItem("mail.delete");
            app.WaitUntil(() => !app.Mail.Trashed.IsEmpty, () => "nothing was deleted; focus is on " + app.FocusedDescription);
            app.Settle();
            app.OpenTheMessageMenu();
            Assert.True(app.SelectedMessages.Count == 1, "setup: nothing is selected to delete next. " + app.MessageListState);
            Assert.False(app.IsMessageMenuItemEnabled("mail.delete"), "Delete is available while one is running");
            Assert.True(app.IsMessageMenuItemEnabled("mail.reply"));

            app.Mail.HoldTrash.SetResult();
            app.WaitUntil(() => app.IsMessageMenuItemEnabled("mail.delete"), "Delete stayed unavailable after the delete finished");
            Assert.True(app.IsAMenuOpen, "the menu closed");
            app.CloseTheMenus();
            Assert.False(app.IsMessageMenuWatched, "the closed menu is still being kept up to date");
        });
    }

    /// <summary>However the menu is reached, its state is the one for now (#1478).</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("Right from File")]
    [InlineData("Left from Folder")]
    [InlineData("F10")]
    public void TheMessageMenuIsRightHoweverItIsReached(string way)
    {
        Run(app =>
        {
            app.ListInbox();
            app.FocusMessageRow(app.Messages[2]);
            OsInput.PressKey(OsInput.VK_HOME);
            app.WaitUntil(() => app.SelectedMessages.Count == 1, () => "setup: no message is selected. " + app.MessageListState);
            // Opened once with a message selected, so what it shows next can't be what it showed first.
            app.OpenTheMessageMenu();
            Assert.True(app.IsMessageMenuItemEnabled("mail.reply"));
            app.CloseTheMenus();
            app.SelectNoMessage();
            app.Settle();

            switch (way)
            {
                case "Right from File":
                    OsInput.PressAltKey(OsInput.VK_F);
                    app.WaitUntil(() => app.IsAMenuOpen, () => "Alt+F opened no menu; focus is on " + app.FocusedDescription);
                    app.Settle();
                    OsInput.PressKey(OsInput.VK_RIGHT);
                    break;
                case "Left from Folder":
                    OsInput.PressAltKey(OsInput.VK_D);
                    app.WaitUntil(() => app.IsAMenuOpen, () => "Alt+D opened no menu; focus is on " + app.FocusedDescription);
                    app.Settle();
                    OsInput.PressKey(OsInput.VK_LEFT);
                    break;
                default:
                    OsInput.PressKey(OsInput.VK_F10);
                    app.Settle();
                    OsInput.PressKey(OsInput.VK_RIGHT);
                    app.Settle();
                    OsInput.PressKey(OsInput.VK_DOWN);
                    break;
            }

            app.WaitUntil(() => app.IsMessageMenuOpen, () => way + " did not open the Message menu; focus is on " + app.FocusedDescription);
            app.Settle();
            foreach (var id in NeedAMessage)
                Assert.False(app.IsMessageMenuItemEnabled(id), id + " is reported as available with no message selected");
            Assert.True(app.IsMessageMenuItemEnabled("mail.sendReceive"));
            app.CloseTheMenus();
        });
    }

    [StaFact(Skip = InputTests.MouseSkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ClickingAnUnavailableMessageMenuItemDoesNothing()
    {
        Run(app =>
        {
            app.GiveTheMenusABackground();
            app.ListInbox();
            app.SelectNoMessage();
            app.Settle();
            app.OpenTheMessageMenu();
            var status = app.StatusText;

            app.ClickMessageMenuItem("mail.delete");
            app.Settle();

            Assert.True(app.IsMessageMenuOpen, "the click closed the menu");
            Assert.Equal(status, app.StatusText);
            Assert.True(app.Mail.Trashed.IsEmpty);
            app.CloseTheMenus();

            // The same click on the same item when it is available, so the one above is known to have landed.
            app.FocusMessageRow(app.Messages[2]);
            OsInput.PressKey(OsInput.VK_HOME);
            app.WaitUntil(() => app.SelectedMessages.Count == 1, () => "setup: no message is selected. " + app.MessageListState);
            app.OpenTheMessageMenu();
            app.ClickMessageMenuItem("mail.delete");
            app.WaitUntil(() => !app.Mail.Trashed.IsEmpty, "the click on an available Delete deleted nothing");
        });
    }

    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void OnAConversationTheMessageMenuIsAvailableForIt()
    {
        Run(app =>
        {
            app.ListInbox();
            app.SelectNoMessage();
            app.ShowConversations();
            app.FocusConversation(1);
            app.Settle();
            app.OpenTheMessageMenu();

            foreach (var id in ActOnAConversation)
                Assert.True(app.IsMessageMenuItemEnabled(id), id + " is reported as unavailable on a conversation");
            app.CloseTheMenus();
        });
    }

    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void FromTheFolderTreeMarkAsReadIsAvailableForTheWholeFolder()
    {
        Run(app =>
        {
            app.Mail.Listed = app.Messages;
            app.ListInbox();
            app.SelectNoMessage();
            app.FocusFolder(app.Inbox);
            app.Settle();
            app.OpenTheMessageMenu();

            foreach (var id in NeedAMessage)
                Assert.False(app.IsMessageMenuItemEnabled(id), id + " is reported as available with no message selected");
            Assert.True(app.IsMessageMenuItemEnabled("mail.markRead"), "Mark as Read is unavailable on a folder with unread messages");
            Assert.False(app.IsMessageMenuItemEnabled("mail.markUnread"));
            app.CloseTheMenus();
        });
    }

    internal static void ChooseFromThePalette(AppUnderMouse app, string commandId)
    {
        OsInput.PressKeyWith(OsInput.VK_P, ctrl: true, shift: true);
        app.WaitUntil(() => app.HasOwnedWindow, "the command palette did not open");
        app.Settle();
        Type(app.TitleOf(commandId).TrimEnd('…'));
        app.Settle();
        OsInput.PressKey(OsInput.VK_RETURN);
    }

    /// <summary>Asks for Empty Trash with real input, as the user does by <paramref name="way"/>.</summary>
    private static void AskToEmptyTrash(AppUnderMouse app, string way)
    {
        switch (way)
        {
            case "key":
                OsInput.PressKeyWith(OsInput.VK_E, ctrl: true, shift: true);
                break;
            case "menu":
                OsInput.PressAltKey(OsInput.VK_M);
                app.WaitUntil(() => app.IsAMenuOpen, () => "Alt+M opened no menu; focus is on " + app.FocusedDescription);
                app.Settle();
                OsInput.PressKey(OsInput.VK_T);
                break;
            case "toolbar":
                app.FocusToolbarButton("Empty Trash");
                app.Settle();
                OsInput.PressKey(OsInput.VK_SPACE);
                break;
            case "toolbar by mouse":
                app.ClickEmptyTrashButton();
                break;
            default:
                OsInput.PressKeyWith(OsInput.VK_P, ctrl: true, shift: true);
                app.WaitUntil(() => app.HasOwnedWindow, "the command palette did not open");
                app.Settle();
                Type("empty trash");
                app.Settle();
                OsInput.PressKey(OsInput.VK_RETURN);
                break;
        }
    }

    /// <summary>
    /// With the folder tree left on another account's folder, a click in the message body puts focus in
    /// the page while WPF's logical focus stays on that tree item, and gives focus back there when a
    /// menu or the toolbar is done with it. Empty Trash asked for from the body still goes by the open
    /// folder, or refuses when that is no account's (#1278 second review). Not the key: Ctrl+Shift+E
    /// pressed in the page never reaches the window (measured in CI), so it runs nothing from there.
    /// </summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("menu", "")]
    [InlineData("toolbar", "")]
    [InlineData("toolbar by mouse", "")]
    [InlineData("palette", "")]
    [InlineData("toolbar", "collapsed")]
    [InlineData("toolbar by mouse", "collapsed")]
    [InlineData("toolbar", "contact")]
    [InlineData("toolbar by mouse", "contact")]
    public void EmptyTrashFromAMessageBodyNeverGoesByTheFolderTree(string way, string with)
    {
        Run(app =>
        {
            app.ClickFolderLabel(app.Inbox);
            app.WaitUntil(() => app.SelectedFolderIs(app.Inbox), "the first click did not open Inbox");
            app.Settle();
            app.AddAnotherAccountsFolder("Nested", "Clients");
            if (with == "contact") app.OpenAContactsMail();
            app.Settle();
            app.ListTheMessages();
            app.Settle();
            app.OpenMessageWithItsBody(app.Messages[0]);

            app.FocusFolder(app.Inbox);
            app.Settle();
            OsInput.PressKey(OsInput.VK_END);
            app.WaitUntil(() => app.FocusedTreeItemLabel == "Clients",
                          () => "End did not move to Clients; focus is on " + app.FocusedTreeItemLabel);
            if (with == "collapsed") app.RunCommand("folder.collapseAll");
            app.Settle();
            Assert.Equal("Clients", app.TreeSelection);
            Assert.True(app.IsMessageOpen, "setup: moving to the folder tree closed the message.");

            app.ClickInTheMessageBody();
            // The state the fault needs: the page has focus, and WPF would still give it to the tree.
            Assert.True(app.BodyHasFocus, "setup: the click did not put focus in the message body.");
            Assert.Equal("Clients", app.LogicallyFocusedFolder);
            var asked = app.RecordQuestions(answer: false);
            var told = app.RecordInformation();

            AskToEmptyTrash(app, way);

            app.WaitUntil(() => asked.Count + told.Count > 0, () => "nothing was asked or said; focus is on " + app.FocusedDescription);
            app.Settle();
            if (with == "contact")
            {
                Assert.Empty(asked);
                Assert.Equal(MainViewModel.EmptyTrashNoScope, Assert.Single(told));
            }
            else
            {
                Assert.Empty(told);
                Assert.Contains("the Trash of Work.", Assert.Single(asked), StringComparison.Ordinal);
            }
        });
    }

    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("F6")]
    [InlineData("Ctrl+2")]
    public void GoingFromTheToolbarToTheFolderTreeLandsOnTheOpenFolder(string key)
    {
        // A toolbar button gives focus back to the folder the user was on; going there by key is
        // arriving from another pane, which lands on the open folder.
        Run(app =>
        {
            app.ClickFolderLabel(app.Inbox);
            app.WaitUntil(() => app.SelectedFolderIs(app.Inbox), "the first click did not open Inbox");
            app.Settle();
            app.AddAnotherAccountsFolder("Nested", "Clients");
            app.Settle();
            app.FocusFolder(app.Inbox);
            app.Settle();
            OsInput.PressKey(OsInput.VK_END);
            app.WaitUntil(() => app.FocusedTreeItemLabel == "Clients",
                          () => "End did not move to Clients; focus is on " + app.FocusedTreeItemLabel);
            app.Settle();
            OsInput.PressCtrlKey(OsInput.VK_0);
            app.WaitUntil(() => app.IsToolbarFocused, () => "Ctrl+0 did not go to the toolbar; focus is on " + app.FocusedDescription);
            app.Settle();

            if (key == "F6")
            {
                OsInput.PressKey(OsInput.VK_F6);
                app.WaitUntil(() => app.FocusedAccount is not null, () => "F6 did not go to the accounts; focus is on " + app.FocusedDescription);
                app.Settle();
                OsInput.PressKey(OsInput.VK_F6);
            }
            else
            {
                OsInput.PressCtrlKey(OsInput.VK_2);
            }

            app.WaitUntil(() => app.FocusedTreeItemLabel == app.Inbox.Label,
                          () => key + " did not land on the open folder; focus is on " + app.FocusedDescription);
            app.Settle();
            Assert.Equal(app.Inbox.Label, app.FocusedTreeItemLabel);
        });
    }

    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void EmptyTrashInTheFolderTreeWithNothingSelectedIsRefused()
    {
        Run(app =>
        {
            app.ClickFolderLabel(app.Inbox);
            app.WaitUntil(() => app.SelectedFolderIs(app.Inbox), "the first click did not open Inbox");
            app.Settle();
            app.FocusFolder(app.Inbox);
            app.Settle();
            var asked = app.RecordQuestions(answer: true);
            var told = app.RecordInformation();
            app.DeselectFolder(app.Inbox);

            OsInput.PressKeyWith(OsInput.VK_E, ctrl: true, shift: true);

            app.WaitUntil(() => told.Count == 1, () => "nothing was said; focus is on " + app.FocusedDescription);
            Assert.Equal(MainViewModel.EmptyTrashNoScope, told.Last());
            Assert.Empty(asked);
        });
    }

    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void EmptyingTheTrashOnShowFromTheFolderTreeLeavesFocusInTheTree()
    {
        Run(app =>
        {
            app.ClickFolderLabel(app.Inbox);
            app.WaitUntil(() => app.SelectedFolderIs(app.Inbox), "the first click did not open Inbox");
            app.Settle();
            var trash = app.AddFolder("Trash", SpecialFolderKind.Trash);
            app.Settle();
            app.ClickFolderLabel(trash);
            app.WaitUntil(() => app.SelectedFolderIs(trash), "the click did not open Trash");
            app.Settle();
            app.ListTheMessages();
            app.Settle();
            app.FocusFolder(trash);
            app.Settle();
            Assert.Equal("Trash", app.FocusedTreeItemLabel);
            var asked = app.RecordQuestions(answer: true);

            OsInput.PressKeyWith(OsInput.VK_E, ctrl: true, shift: true);

            app.WaitUntil(() => asked.Count == 1 && app.ListedCount == 0,
                          () => $"the Trash on show was not emptied; asked {asked.Count}, {app.ListedCount} rows left");
            app.Settle();
            Assert.Equal("Trash", app.FocusedTreeItemLabel);
            // And the next key goes to the tree.
            Type("i");
            app.WaitUntil(() => app.FocusedTreeItemLabel == app.Inbox.Label,
                          () => "typing did not reach the folder tree; focus is on " + app.FocusedDescription);
        });
    }

    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("old notes", "Old Notes")]
    [InlineData("llc", "LLC")]
    [InlineData("old m\bnotes", "Old Notes")]   // Backspace takes back the m
    public void AFoldersWholeNameCanBeTypedInTheFolderTree(string typed, string expected)
    {
        Run(app =>
        {
            app.ClickFolderLabel(app.Inbox);
            app.WaitUntil(() => app.SelectedFolderIs(app.Inbox), "the first click did not open Inbox");
            app.Settle();
            foreach (var name in (string[])["Labels", "Lists", "LLC", "Old Mail", "Old Notes"]) app.AddFolder(name);
            app.Settle();
            app.FocusFolder(app.Inbox);
            app.Settle();

            Type(typed);

            app.WaitUntil(() => app.FocusedTreeItemLabel == expected,
                          () => $"typing did not land on {expected}; focus is on " + app.FocusedDescription);
            app.Settle();
            Assert.Equal(expected, app.FocusedTreeItemLabel);
        });
    }

    /// <summary>Presses the key of each letter, digit, space or Backspace.</summary>
    internal static void Type(string text)
    {
        foreach (var c in text) OsInput.PressKey(char.ToUpperInvariant(c));
    }

    // -- The account list (#1354) ---------------------------------------------
    //
    // Ctrl+1 and Shift+F6 put focus on the account list itself, read as "Email accounts list" with no
    // account. A native list box puts focus on its selected item, so the account is read right away.

    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void CtrlOnePutsFocusOnTheSelectedAccount()
    {
        Run(app =>
        {
            // A click first brings the window to the foreground, so the keystrokes go to it.
            app.ClickFolderLabel(app.Inbox);
            app.WaitUntil(() => app.SelectedFolderIs(app.Inbox), "the first click did not open Inbox");
            app.Settle();

            OsInput.PressCtrlKey(OsInput.VK_1);

            app.WaitUntil(() => app.FocusedAccount == app.TheAccount,
                          "Ctrl+1 did not put focus on the account; focus is on " + app.FocusedDescription);
            app.Settle();
            // And it stays there, rather than being taken back to the list.
            Assert.Same(app.TheAccount, app.FocusedAccount);
        });
    }

    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ShiftF6FromTheFolderTreePutsFocusOnTheSelectedAccount()
    {
        Run(app =>
        {
            app.ClickFolderLabel(app.Inbox);
            app.WaitUntil(() => app.SelectedFolderIs(app.Inbox), "the first click did not open Inbox");
            app.Settle();
            app.FocusFolder(app.Inbox);
            app.Settle();
            Assert.True(app.FocusedTreeItemLabel == app.Inbox.Label,
                        "setup: focus is not on Inbox; it is on " + app.FocusedTreeItemLabel);

            OsInput.PressKey(OsInput.VK_F6, shift: true);

            app.WaitUntil(() => app.FocusedAccount == app.TheAccount,
                          "Shift+F6 from the folder tree did not put focus on the account; focus is on " + app.FocusedDescription);
        });
    }

    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void CtrlOneThenCtrlTwoAtOnceEndsInTheFolderTree()
    {
        // The row focus for Ctrl+1 can wait on the list making its rows; once Ctrl+2 has moved focus
        // on, it must not pull focus back to the account (#1365 review).
        Run(app =>
        {
            app.ClickFolderLabel(app.Inbox);
            app.WaitUntil(() => app.SelectedFolderIs(app.Inbox), "the first click did not open Inbox");
            app.Settle();

            OsInput.PressCtrlKey(OsInput.VK_1);
            OsInput.PressCtrlKey(OsInput.VK_2);

            app.WaitUntil(() => app.FocusedTreeItemLabel == app.Inbox.Label,
                          "Ctrl+2 did not put focus on Inbox; focus is on " + app.FocusedDescription);
            app.Settle();
            Assert.Null(app.FocusedAccount);
            Assert.Equal(app.Inbox.Label, app.FocusedTreeItemLabel);
        });
    }

    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void CtrlThreePutsFocusOnTheSelectedMessage()
    {
        // The same as Ctrl+1 for the message list: focus goes to the selected row, not the list.
        // The setup opens no message: with one opened by a click first, focus once left the row after
        // Ctrl+3 had put it there, for a reason that run did not record, and an open message leaves
        // work running that is not what this test is about. A click on Inbox brings the window to the
        // foreground and reloads the list from a service with no mail, and rows are then added.
        Run(app =>
        {
            app.ClickFolderLabel(app.Inbox);
            app.WaitUntil(() => app.SelectedFolderIs(app.Inbox), "the first click did not open Inbox");
            app.WaitUntil(() => app.ListedCount == 0, "setup: the Inbox reload did not finish");
            app.Settle();
            app.AddMessages(3);
            app.Settle();
            Assert.Null(app.FocusedMessage);

            OsInput.PressCtrlKey(OsInput.VK_3);

            app.WaitUntil(() => app.FocusedMessage is not null,
                          () => "Ctrl+3 did not put focus on a message; focus is on " + app.FocusedDescription +
                                "; " + app.MessageListState);
            var focused = app.FocusedMessage!;
            Assert.True(app.SelectedMessageIs(focused), "focus is on a message that is not the selected one.");
            app.Settle();
            // And it stays there. Read at the point of failure, not before.
            if (!ReferenceEquals(app.FocusedMessage, focused))
                Assert.Fail("focus left the message after Ctrl+3; it is on " + app.FocusedDescription + "; " + app.MessageListState);
        });
    }

    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void CtrlThreeAfterOpeningAMessagePutsFocusBackOnIt()
    {
        // With a message opened by a click, Ctrl+0 and then Ctrl+3: focus goes back to that row and
        // stays. Pressed while the body was still loading, the open's own focus could take focus
        // after Ctrl+3 (a race on main, part of the message-focus design, #1175), so the keys wait
        // for the body to finish.
        Run(app =>
        {
            var rendered = app.BodiesRendered;
            app.ClickMessageRow(app.Messages[2]);
            app.WaitUntil(() => app.IsMessageOpen, "the first click did not open a message");
            // The body finishes loading and its focus loop ends before Ctrl+0, so nothing from opening
            // the message is still running when the keys are pressed.
            app.WaitUntil(() => app.BodiesRendered > rendered && !app.IsOpeningMessageBody,
                          () => $"setup: the message body did not finish loading (rendered {app.BodiesRendered - rendered}, " +
                                $"focus loop running {app.IsOpeningMessageBody})", seconds: 15);
            app.Settle();

            OsInput.PressCtrlKey(OsInput.VK_0);
            app.WaitUntil(() => app.FocusedMessage is null && app.FocusedDescription != "nothing",
                          () => "setup: Ctrl+0 did not move focus out of the message list; focus is on " + app.FocusedDescription);
            app.Settle();

            OsInput.PressCtrlKey(OsInput.VK_3);

            app.WaitUntil(() => app.FocusedMessage == app.Messages[2],
                          () => "Ctrl+3 did not put focus on the open message; focus is on " + app.FocusedDescription +
                                "; " + app.MessageListState);
            for (var i = 0; i < 5; i++)
            {
                app.Settle();
                if (!ReferenceEquals(app.FocusedMessage, app.Messages[2]))
                    Assert.Fail($"focus left the message {(i + 1) * 200} ms after Ctrl+3; it is on " +
                                app.FocusedDescription + "; " + app.MessageListState);
            }
            Assert.True(app.SelectedMessageIs(app.Messages[2]), "Ctrl+3 changed the selected message.");
        });
    }

    [StaFact(Skip = InputTests.MouseSkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void PrintWithTwoMessagesSelectedSaysWhyOnceFromTheKeyAndFromTheCommand()
    {
        // Ctrl+P with several messages selected was dropped without a word: the one-message check was
        // in the command's availability, and the key dispatcher skips an unavailable command silently.
        // The key, and the registered command the palette and the menus run, each say why once.
        Run(app =>
        {
            app.ClickMessageRow(app.Messages[0]);
            app.WaitUntil(() => app.IsMessageOpen, "the first click did not open a message");
            app.ClickMessageRow(app.Messages[2], withControl: true);
            app.WaitUntil(() => app.SelectedMessageCount == 2,
                          () => $"setup: Ctrl+click left {app.SelectedMessageCount} messages selected");
            app.Settle();
            const string Why = "Print works on one message at a time. Select a single message.";

            var fromKey = app.RecordAnnouncements();
            OsInput.PressCtrlKey(OsInput.VK_P);
            app.WaitUntil(() => app.Heard(fromKey).Count > 0,
                          () => "Ctrl+P with two messages selected said nothing; focus is on " + app.FocusedDescription);
            app.Settle();
            Assert.Equal([(Why, AnnouncementCategory.Result)], app.Heard(fromKey));

            var fromCommand = app.RecordAnnouncements();
            app.RunCommand("mail.print");
            app.WaitUntil(() => app.Heard(fromCommand).Count > 0, "running mail.print with two messages selected said nothing");
            app.Settle();
            Assert.Equal([(Why, AnnouncementCategory.Result)], app.Heard(fromCommand));
            Assert.Equal(2, app.SelectedMessageCount);
        });
    }

    // -- The message list -----------------------------------------------------

    [StaFact(Skip = InputTests.MouseSkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ClickingAMessageRow_OpensThatMessage()
    {
        Run(app =>
        {
            app.ClickMessageRow(app.Messages[0]);

            // IsMessageOpen and the loaded detail are what prove the click ACTIVATED the row: only
            // MessageList_MouseLeftButtonUp -> SelectMessageAsync sets them. The selection assertion
            // below is weaker on purpose - the ListView's own two-way binding moves SelectedMessage on
            // the button-down - and is here to pin down WHICH row was hit, not that anything opened.
            app.WaitUntil(() => app.IsMessageOpen, "clicking a message did not open it");
            Assert.NotNull(app.OpenDetail);
            Assert.True(app.SelectedMessageIs(app.Messages[0]));
        });
    }

    [StaFact(Skip = InputTests.MouseSkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void DraggingAcrossMessageRows_OpensNothing()
    {
        // Press on the first message, release over the third. The release used to activate whatever
        // row it landed on, opening a message the user never clicked - and opening one reduces an
        // Extended selection to that single row, so a Delete aimed at several deleted one.
        //
        // The selection assertion is one row, not three, and that is not a slip: a WPF ListBox has no
        // native drag-select, so the press selects its own row and dragging adds nothing. What is
        // under test here is the release, which must activate neither row.
        Run(app =>
        {
            var openBefore = app.OpenDetail;

            app.DragAcrossMessages(app.Messages[0], app.Messages[2]);
            app.Settle();

            Assert.False(app.IsMessageOpen, "the drag opened a message.");
            Assert.Same(openBefore, app.OpenDetail);
            Assert.Equal(1, app.SelectedMessageCount);
        });
    }

    [StaFact(Skip = InputTests.MouseSkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void CtrlClickingAnotherMessage_ExtendsTheSelectionWithoutOpeningIt()
    {
        // The message list is Extended-selection. Ctrl+clicking five messages to delete them used to
        // open all five on the way past - five windows, in Window mode.
        Run(app =>
        {
            // A plain click first: it opens one message, and it brings the window to the foreground,
            // which is what lets the process see the Ctrl that follows.
            app.ClickMessageRow(app.Messages[0]);
            app.WaitUntil(() => app.IsMessageOpen, "the first click did not open a message");
            var opened = app.OpenDetail;

            app.ClickMessageRow(app.Messages[2], withControl: true);
            app.Settle();

            Assert.Equal(2, app.SelectedMessageCount);
            // Opening the second message would replace the loaded detail; the reading pane must
            // still be showing the one message the user actually opened.
            Assert.Same(opened, app.OpenDetail);
        });
    }

    // -- Ctrl+Home and Ctrl+End (#1258) -------------------------------------
    //
    // WPF reads Ctrl on Home and End in a list as "move focus only": the first row took focus, the
    // selection stayed on the message before, a screen reader read the row without "selected", and
    // Enter opened the old message. Keyboard tests, gated as such, on this file's real-window harness.

    [StaFact(Skip = InputTests.MouseSkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void CtrlHomeAndCtrlEndInTheMessageListSelectTheRowTheyFocus()
    {
        Run(app =>
        {
            // The click brings the window to the foreground, so the keystrokes go to it.
            app.ClickMessageRow(app.Messages[2]);
            app.WaitUntil(() => app.IsMessageOpen, "the first click did not open a message");
            app.Settle();
            app.FocusMessageRow(app.Messages[2]);
            app.WaitUntil(() => app.FocusedMessage == app.Messages[2],
                          "setup: focus did not go to the third message; it is on " + app.FocusedDescription);

            var first = app.ListedMessage(0);
            var last = app.ListedMessage(app.Messages.Count - 1);

            OsInput.PressCtrlKey(OsInput.VK_HOME);
            app.WaitUntil(() => app.FocusedMessage == first,
                          "Ctrl+Home did not move focus to the first message; focus is on " + app.FocusedDescription);
            Assert.Equal([first], app.SelectedMessages);
            Assert.True(app.SelectedMessageIs(first), "the ViewModel's selected message did not follow Ctrl+Home.");

            OsInput.PressCtrlKey(OsInput.VK_END);
            app.WaitUntil(() => app.FocusedMessage == last,
                          "Ctrl+End did not move focus to the last message; focus is on " + app.FocusedDescription);
            Assert.Equal([last], app.SelectedMessages);

            // Enter opens the message just reached, not the one selected before. The stub store
            // returns a blank detail, so what shows which message opened is that opening one marks
            // it read.
            Assert.False(app.IsRead(last), "setup: the last message was already read.");
            OsInput.PressKey(OsInput.VK_RETURN);
            app.WaitUntil(() => app.IsRead(last), "Enter after Ctrl+End did not open the last message");
        });
    }

    [StaFact(Skip = InputTests.MouseSkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void CtrlEndWithSeveralSelectedSelectsJustTheLastAndShiftHomeExtendsFromThere()
    {
        // Ctrl+End selects the last message on its own, whatever was selected, as End does, and
        // becomes the point a Shift selection extends from. Without the anchor moving, Shift+Home
        // here would select from the message Ctrl+clicked before.
        Run(app =>
        {
            app.ClickMessageRow(app.Messages[0]);
            app.WaitUntil(() => app.IsMessageOpen, "the first click did not open a message");
            app.ClickMessageRow(app.Messages[2], withControl: true);
            app.Settle();
            Assert.Equal(2, app.SelectedMessageCount);

            var last = app.ListedMessage(app.Messages.Count - 1);

            OsInput.PressCtrlKey(OsInput.VK_END);
            app.WaitUntil(() => app.FocusedMessage == last,
                          "Ctrl+End did not move focus to the last message; focus is on " + app.FocusedDescription);
            Assert.Equal([last], app.SelectedMessages);

            OsInput.PressKey(OsInput.VK_HOME, shift: true);
            app.WaitUntil(() => app.SelectedMessageCount == app.Messages.Count,
                          $"Shift+Home after Ctrl+End selected {app.SelectedMessageCount} of {app.Messages.Count} " +
                          "messages; it should extend from the last message to the first");
        });
    }

    [StaFact(Skip = InputTests.MouseSkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void CtrlHomeAndCtrlEndInALongListAfterSelectAllSelectOneMessage()
    {
        // A list long enough that the last row is not realized until scrolled to, so the focus
        // and the anchor wait for it. Ctrl+A first leaves the first message the SelectedItem with
        // every other selected too, the case where SelectOnly has to clear the rest itself.
        Run(app =>
        {
            app.ClickMessageRow(app.Messages[0]);
            app.WaitUntil(() => app.IsMessageOpen, "the first click did not open a message");
            app.AddMessages(300);
            app.Settle();
            var total = app.ListedCount;
            Assert.True(total > 300, $"the extra messages were not kept; the list has {total}.");
            app.FocusMessageRow(app.Messages[0]);
            app.WaitUntil(() => app.FocusedMessage == app.Messages[0],
                          "setup: focus did not go to the first message; it is on " + app.FocusedDescription);

            OsInput.PressCtrlKey(OsInput.VK_A);
            app.WaitUntil(() => app.SelectedMessageCount == total,
                          $"Ctrl+A selected {app.SelectedMessageCount} of {total} messages");

            var first = app.ListedMessage(0);
            var last = app.ListedMessage(total - 1);

            OsInput.PressCtrlKey(OsInput.VK_HOME);
            app.WaitUntil(() => app.FocusedMessage == first,
                          "Ctrl+Home did not move focus to the first message; focus is on " + app.FocusedDescription);
            Assert.Equal([first], app.SelectedMessages);

            OsInput.PressCtrlKey(OsInput.VK_END);
            app.WaitUntil(() => app.FocusedMessage == last,
                          "Ctrl+End did not move focus to the last message; focus is on " + app.FocusedDescription);
            Assert.Equal([last], app.SelectedMessages);

            OsInput.PressKey(OsInput.VK_HOME, shift: true);
            app.WaitUntil(() => app.SelectedMessageCount == total,
                          $"Shift+Home after Ctrl+End selected {app.SelectedMessageCount} of {total} messages");
        });
    }

    [StaFact(Skip = InputTests.MouseSkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void CtrlHomeAndCtrlEndInTheConversationTreeSelectTheFirstAndLastRow()
    {
        // A TreeView only scrolls on Ctrl+Home and Ctrl+End. The conversation and From/To trees share
        // the handling, so one tree covers the three.
        Run(app =>
        {
            app.ClickMessageRow(app.Messages[0]);
            app.WaitUntil(() => app.IsMessageOpen, "the first click did not open a message");
            app.Settle();

            app.ShowConversations();
            app.WaitUntil(() => app.ConversationCount == app.Messages.Count,
                          $"the conversation view did not build ({app.ConversationCount} groups); {app.PaneState}");
            app.Settle();
            app.FocusConversation(2);
            app.Settle();

            OsInput.PressCtrlKey(OsInput.VK_END);
            app.WaitUntil(() => app.FocusedConversationIndex == app.Messages.Count - 1,
                          "Ctrl+End did not move to the last conversation; focus is on " + app.FocusedDescription);
            Assert.Equal(app.Messages.Count - 1, app.SelectedConversationIndex);

            OsInput.PressCtrlKey(OsInput.VK_HOME);
            app.WaitUntil(() => app.FocusedConversationIndex == 0,
                          "Ctrl+Home did not move to the first conversation; focus is on " + app.FocusedDescription);
            Assert.Equal(0, app.SelectedConversationIndex);
        });
    }

    // -- Harness --------------------------------------------------------------

    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(0)]
    [InlineData(10)]
    [InlineData(20)]
    [InlineData(40)]
    public void DownAfterAltAByLead(int lead) => Run(app =>
    {
        app.AttachAFileToEveryMessage();
        app.ReadInTabs([], MessageOpenMode.ReadingPane);
        app.OpenMessageWithItsBody(app.Messages[1]);
        var bad = 0;
        var elsewhere = 0;
        for (var i = 0; i < 30; i++)
        {
            app.ClickInTheMessageBody();
            OsInput.PressAltKeyTimed(OsInput.VK_A, lead, after: 40);
            app.Settle();
            if (app.DiagAttachment is null) { elsewhere++; OsInput.PressKey(OsInput.VK_ESCAPE); app.Settle(); continue; }
            OsInput.PressKey(OsInput.VK_UP); // to the first, which is a miss as well when a menu takes it
            app.Settle();
            var up = app.DiagAttachment == "notes.txt";
            OsInput.PressKey(OsInput.VK_DOWN);
            app.Settle();
            if (up && app.DiagAttachment == "plan.txt") continue;
            bad++;
            OsInput.PressKey(OsInput.VK_ESCAPE);
            app.Settle();
            OsInput.PressKey(OsInput.VK_ESCAPE);
            app.Settle();
            if (!app.IsMessageOpen) app.OpenMessageWithItsBody(app.Messages[1]);
        }
        Assert.Fail($"COUNT lead {lead}: {bad} misses, {elsewhere} elsewhere, of 30");
    });

    /// <param name="startsIn">How messages open when QuickMail starts. In Window mode the reading pane has no browser yet.</param>
    internal static void Run(Action<AppUnderMouse> test, bool withCalendar = false, bool withManagers = false,
                             MessageOpenMode startsIn = MessageOpenMode.ReadingPane, bool withThemes = false,
                             bool withGroupsMadeAgain = false)
    {
        // A locked screen or a UAC prompt puts the secure desktop in front: input goes there instead,
        // and the test would fail for a reason that has nothing to do with the code.
        Assert.SkipUnless(RealMouse.DesktopIsInteractive(),
                          "the secure desktop is up (a locked session, or a UAC prompt); real input " +
                          "cannot reach the window.");

        var cursor = RealMouse.CursorPosition;
        var foreground = RealMouse.ForegroundWindow;
        try
        {
            // Constructed inside the try: it shows a Topmost window and then seeds it, and seeding
            // asserts. A throw from there used to skip the whole finally, stranding a topmost window
            // with a live message loop for the rest of the process - which then fails every later
            // mouse test on "another top-level window is in front" and takes the other windowed
            // classes in this collection with it. One seeding regression, a whole-suite failure that
            // looks nothing like its cause.
            using var app = new AppUnderMouse(withCalendar, withManagers, startsIn, withThemes, withGroupsMadeAgain);
            test(app);
        }
        finally
        {
            // Backstop for the machine's own state: whatever went wrong, the button and the modifier
            // must not still be down when this returns, and the pointer and the foreground window go
            // back where they were - even if disposing the window threw on the way out.
            //
            // The foreground restore is not politeness. Clicking makes this process foreground, and
            // closing the window afterwards leaves it wherever it falls; the account-dialog hint
            // tests then cannot give keyboard focus to a control on a window shown with
            // ShowActivated = false, and six of them fail in a run where these tests all passed.
            RealMouse.ReleaseLeft();
            RealMouse.ReleaseControl();
            RealMouse.RestoreCursor(cursor);
            RealMouse.RestoreForeground(foreground);
        }
    }

    /// <summary>
    /// A real MainWindow running its own message loop on its own STA thread, driven from the test
    /// thread by real input. Every read of the window or the ViewModel goes through <see cref="On"/>,
    /// since they belong to that thread.
    /// </summary>
    internal sealed class AppUnderMouse : IDisposable
    {
        private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan StartupPatience = TimeSpan.FromSeconds(60);

        private readonly Thread _thread;
        private readonly Dispatcher _dispatcher;
        private MainWindow _window = null!;
        private MainViewModel _vm = null!;
        private StubCommandRegistry _registry = null!;
        private int _moves;
        private int _downs;
        private int _clickCount;

        /// <summary>
        /// The highest <c>ClickCount</c> the window has actually been given. Windows decides a
        /// double-click by elapsed time, so whether one was delivered is a property of the run, not
        /// of the code - a test that means to exercise the double-click path has to check it was on
        /// that path rather than assume it.
        /// </summary>
        public int HighestClickCount => Volatile.Read(ref _clickCount);

        /// <summary>Mouse input the window itself saw, for failure messages.</summary>
        public string InputSeen =>
            $"{Volatile.Read(ref _moves)} moves, {Volatile.Read(ref _downs)} presses; " +
            On(() => RealMouse.WhyNotReceivingInput(new WindowInteropHelper(_window).Handle));

        public CountingStore Store { get; } = new();
        public AccountModel TheAccount { get; } = new()
        {
            Id = AccountId, AccountName = "Work", Username = "kelly@example.com",
        };
        public FolderTreeNode Inbox { get; } = BuildFolders();
        public FolderTreeNode Subfolder => Inbox.Children[0];
        public List<MailMessageSummary> Messages { get; } = BuildMessages();

        private readonly StubCalendarService? _calendar;

        private readonly StubThemeService? _themes;

        private readonly bool _withManagers;

        private readonly MessageOpenMode _startsIn;

        private readonly bool _withGroupsMadeAgain;

        /// <summary>What the app's own does, for the window's thread.</summary>
        private sealed class WindowsDispatcher(Dispatcher dispatcher) : IUiDispatcher
        {
            public void Invoke(Action action)
            {
                if (dispatcher.CheckAccess()) action();
                else dispatcher.Invoke(action);
            }

            public void Post(Action action)
            {
                if (dispatcher.CheckAccess()) action();
                else dispatcher.InvokeAsync(action);
            }

            public bool CheckAccess() => dispatcher.CheckAccess();
        }

        /// <param name="withManagers">The windows for flags, watched conversations, message list fields, themes, sounds and bug
        /// reports can open.</param>
        /// <param name="startsIn">As for <see cref="Run"/>.</param>
        /// <param name="withThemes">The theme can be changed.</param>
        /// <param name="withGroupsMadeAgain">What the view model does on another thread comes back to the window's, as in
        /// QuickMail. So the groups of a grouped view are made again by themselves, a while after the list changes.</param>
        public AppUnderMouse(bool withCalendar = false, bool withManagers = false, MessageOpenMode startsIn = MessageOpenMode.ReadingPane,
                             bool withThemes = false, bool withGroupsMadeAgain = false)
        {
            _withGroupsMadeAgain = withGroupsMadeAgain;
            _themes = withThemes || withManagers ? new StubThemeService() : null;
            _startsIn = startsIn;
            LogService.DebugMode = true;   // for FocusLog
            _withManagers = withManagers;
            _calendar = withCalendar ? new StubCalendarService() : null;
            // The Application itself stays on the shared host thread (issue #211); only the window
            // is ours.
            WpfTestHost.EnsureStyles("AccessibleStyles", "ThemedControls");

            using var ready = new ManualResetEventSlim();
            Dispatcher? dispatcher = null;
            Exception? failure = null;

            _thread = new Thread(() =>
            {
                TestThreadLog.HelperThreadStarting("real-mouse app thread");
                dispatcher = Dispatcher.CurrentDispatcher;
                try { Build(); }
                catch (Exception ex) { failure = ex; }
                finally { ready.Set(); }

                if (failure is null) Dispatcher.Run();
                StaTextServices.TurnOff();
            })
            {
                IsBackground = true,
                Name = "real-mouse app thread",
            };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();

            // Bounded: a hang inside Build - WebView2 initialization being the obvious candidate -
            // would otherwise hang the whole run with no output at all, which is the single worst
            // failure mode a test can have and the one this file's header records happening once.
            // The first window on a machine that has just started can take more than 10 seconds.
            Assert.True(ready.Wait(StartupPatience),
                        $"the window under test did not finish starting up within {StartupPatience.TotalSeconds}s.");

            if (failure is not null)
                throw new InvalidOperationException("Could not stand up the window under test.", failure);

            _dispatcher = dispatcher!;

            // Let the ViewModel's own start-up work run out before seeding over it, and again after,
            // so the rows are realized by the time the first click asks where they are.
            //
            // Guarded, because Seed asserts and On/Settle time out: by this point the window is up
            // with its own message loop running, and a throw that escaped here would leave it on
            // screen - Topmost - for the rest of the process.
            try
            {
                // Start-up now lands on a folder of its own, All Mail when nothing else is configured,
                // on its own schedule. Before this wait, that selection could arrive after the test had
                // read which folder was open and before it checked again, so a click that opened nothing
                // read as opening All Mail, and a click that opened Inbox was overwritten by it (seen in
                // CI on reviving this PR, a different test each run). Wait for it, bounded, then settle.
                //
                // The window starts the browser before it loads any mail, so this also means the browser is ready,
                // unless it failed to start. That can take over ten seconds on a slow machine. Going on without it seeded rows
                // whose message was never shown, and the test failed later, waiting for a page.
                var startup = System.Diagnostics.Stopwatch.StartNew();
                while (On(() => _vm.SelectedFolder) is null)
                {
                    Assert.True(startup.Elapsed < StartupPatience,
                                $"setup: the window had not started its browser and opened a folder within {StartupPatience.TotalSeconds}s.");
                    Thread.Sleep(20);
                }

                // Seeded repeatedly until it sticks. The ViewModel's own start-up load runs on its
                // own schedule and clears the message list when it lands, so a single seed is a race
                // against a machine we do not control - lost on CI, where the load arrives later than
                // on a developer's desktop and left the list empty (measured: "MessageList=Visible/0
                // rows" in a run where seeding had just asserted five).
                for (var attempt = 1; ; attempt++)
                {
                    Settle();
                    On(Seed);
                    Settle();

                    if (On(SeedHeld)) break;
                    Assert.True(attempt < 3,
                                "the ViewModel kept rebuilding over the seeded folders and messages, " +
                                "so the rows the test needs never settled.");
                }
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            // Catching everything, not just TimeoutException: Dispatcher.Invoke rethrows whatever the
            // delegate threw, and MainWindow.OnClosed tears down child windows, the tray icon and the
            // ViewModel - any of which can throw over a fixture that a failing test left half set up.
            // Letting that escape would skip the shutdown and the Join below AND replace the real test
            // failure with a secondary one from the cleanup path, which is the diagnosis you actually
            // needed.
            try { _dispatcher.Invoke(() => _window.Close(), DispatcherPriority.Send, CancellationToken.None, Patience); }
            catch (Exception) { /* getting the loop shut down matters more than closing cleanly */ }
            FirstEntry.Answered = null;
            _dispatcher.InvokeShutdown();
            _thread.Join(Patience);
            LogService.DebugMode = _debugModeBefore;
            if (_saveFolder is not null && System.IO.Directory.Exists(_saveFolder)) System.IO.Directory.Delete(_saveFolder, recursive: true);
        }

        // -- Building and seeding ---------------------------------------------

        private readonly StubImapMailService _mail = new();
        private readonly StubConfigService _config = new();

        private void Build()
        {
            var imap = _mail;
            // NOT StubAccountService, which owns no accounts. Start-up opens the Account Manager as
            // a MODAL dialog when there are none, and a modal dialog disables its owner - so the
            // window under test receives no mouse input at all, while still being the window
            // WindowFromPoint names and still hit-testing correctly in WPF. Every click then looks
            // exactly like a click the app ignored.
            var accounts = new OneAccountService(TheAccount);
            var creds = new StubCredentialService();
            var config = _config;
            var registry = new StubCommandRegistry();
            _registry = registry;

            // Explicit, not left to the model default: with close-to-tray on, MainWindow.OnClosing
            // CANCELS the close and hides to the notification area instead. Dispose would then return
            // successfully having closed nothing, and the shutdown that follows would strand a hidden
            // window and a real tray icon.
            var settings = config.Load();
            settings.CloseToTray = false;
            settings.Windowing.MessageOpenMode = _startsIn;
            config.Save(settings);

            _vm = new MainViewModel(imap, accounts, creds, Store, new StubOAuthService(),
                new StubSyncService(), config, registry, new StubViewService(), new StubRuleService(),
                new StubSmtpService(), rowLayoutService: new StubRowLayoutService(), flagService: new StubFlagService(),
                calendarService: _calendar, themeService: _withManagers ? _themes : null, watchService: _withManagers ? _watches : null,
                soundService: _withManagers ? new RecordingSoundService() : null,
                uiDispatcher: _withGroupsMadeAgain ? new WindowsDispatcher(Dispatcher.CurrentDispatcher) : null);

            // Before the window exists, because its start-up reads _vm.Accounts directly and opens
            // the modal Account Manager over itself when that is empty - the ViewModel does not fill
            // it in until later. In the real app it is App that has already loaded the accounts by
            // this point.
            _vm.Accounts.Add(TheAccount);
            _vm.SelectedAccount = TheAccount;

            _window = new MainWindow(_vm, new StubSmtpService(), accounts, creds, imap,
                new StubOAuthService(), registry, new StubContactService(), config, Store,
                new StubViewService(), new StubRuleService(), new StubTemplateService(),
                new StubFeatureGate(),
                themeService: _themes,
                flagService: _withManagers ? new StubFlagService() : null,
                rowLayoutService: _withManagers ? new StubRowLayoutService() : null,
                watchService: _withManagers ? _watches : null,
                bugReportService: _withManagers ? new StubBugReportService() : null);
            _window.MessageBodyRendered += () => _bodiesRendered++;
            _window.ReadingPaneStarting = async () =>
            {
                _browserStarts++;
                if (_browserStart is { } held) await held.Task;
            };
            _window.ReadingPaneConnected = async watched =>
            {
                if (_browserConnection is not { } held || held.Watched != watched) return;
                _browserConnection = null;
                _isBrowserConnecting = true;
                await held.Release.Task;
            };
            _window.AddHandler(System.Windows.Input.Keyboard.GotKeyboardFocusEvent, new System.Windows.Input.KeyboardFocusChangedEventHandler((_, e) =>
            {
                if (ReferenceEquals(e.NewFocus, Body)) _timesSentIntoTheMessage++;
            }), handledEventsToo: true);
            _window.MessagePageStarting = async () =>
            {
                _pagesStarted++;
                if (_pageStart is { } held) await held.Task;
            };
            _window.FocusRequestFinished = (request, outcome) =>
            {
                if (request.Target == Helpers.Pane.Body && outcome == Helpers.FocusOutcome.Entered) _bodyEntries++;
                _finished.Add((request.Target, request.Kind, outcome));
            };

            // Topmost so nothing can sit between the pointer and the row it is aiming at. Positioned
            // rather than centred so the whole window is on the primary monitor whatever else is
            // open, and sized well past MinWidth so both panes have room for real rows.
            _window.WindowStartupLocation = WindowStartupLocation.Manual;
            _window.Left = 40;
            _window.Top = 40;
            // Clamped to the desktop it is actually running on. A CI runner's desktop can be smaller
            // than a developer's, and a window hanging off the edge puts the message list where there
            // is no screen: the pointer cannot be moved onto it, and the failure reads as "another
            // window is in front" rather than "the window does not fit".
            _window.Width = Math.Min(1100, SystemParameters.VirtualScreenWidth - _window.Left - 8);
            _window.Height = Math.Min(700, SystemParameters.VirtualScreenHeight - _window.Top - 8);
            _window.Topmost = true;
            // Counted at the window, before anything can handle them: this is what separates "the
            // input never reached the window" from "it reached it and nothing acted on it". The two
            // are indistinguishable at the ViewModel, and the first one is not a bug in the app.
            _window.PreviewMouseMove += (_, _) => Interlocked.Increment(ref _moves);
            _window.PreviewMouseDown += (_, e) =>
            {
                Interlocked.Increment(ref _downs);
                if (e.ClickCount > Volatile.Read(ref _clickCount))
                    Volatile.Write(ref _clickCount, e.ClickCount);
            };

            _window.Show();
            _window.Activate();
            _window.UpdateLayout();
        }

        /// <summary>
        /// Puts the folders and messages in once the window has settled. Seeding while building does
        /// not survive: the ViewModel rebuilds its own folder tree and clears the message list on the
        /// turns that follow construction, so nodes seeded earlier are no longer the ones the tree is
        /// showing - and every row lookup then fails with "no row was realized".
        /// </summary>
        private void Seed()
        {
            // SelectMessageAsync returns early without a selected account, so the message clicks
            // would otherwise pass for the wrong reason.
            if (!_vm.Accounts.Contains(TheAccount)) _vm.Accounts.Add(TheAccount);
            _vm.SelectedAccount = TheAccount;

            _vm.FolderTree = [Inbox];
            _vm.Messages.Clear();
            foreach (var message in Messages) _vm.Messages.Add(message);
            _window.UpdateLayout();

            // MainWindow has a MinWidth/MinHeight, so the clamp in Build cannot always win. Say
            // plainly that the window does not fit rather than letting it surface later as a pointer
            // that cannot be moved onto a row.
            //
            // All in device-independent units - Window.Left/ActualWidth and SystemParameters are
            // both in those. PointToScreen is NOT: it returns physical pixels, and mixing the two
            // makes this fail on any scaled display, which is exactly what it did first time out.
            var right = _window.Left + _window.ActualWidth;
            var bottom = _window.Top + _window.ActualHeight;
            var deskRight = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth;
            var deskBottom = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight;
            Assert.True(right <= deskRight && bottom <= deskBottom,
                        $"the window under test extends to {right}x{bottom}, past the desktop's " +
                        $"{deskRight}x{deskBottom}. Its panes cannot all be clicked; this desktop is " +
                        "too small to run these tests on.");

        }

        /// <summary>
        /// Whether what is on screen is still what was seeded. The seed is what every row lookup
        /// depends on, and the ViewModel's start-up load can land after it and wipe it - so this is
        /// checked once things have gone quiet, not immediately after seeding, when it would only be
        /// reporting that the assignment worked.
        /// </summary>
        private bool SeedHeld() =>
            FolderTree.Items.Count == 1 && MessageList.Items.Count == Messages.Count;

        // -- Crossing to the window's thread ----------------------------------

        /// <summary>Runs <paramref name="read"/> on the window's thread and returns its result.</summary>
        public T On<T>(Func<T> read) =>
            _dispatcher.Invoke(read, DispatcherPriority.Send, CancellationToken.None, Patience);

        public void On(Action act) =>
            _dispatcher.Invoke(act, DispatcherPriority.Send, CancellationToken.None, Patience);

        /// <summary>
        /// Returns once the window's own message loop has processed everything queued - including the
        /// input just sent to it. No nested frame: this waits on that thread's loop, it does not run
        /// one here.
        /// </summary>
        public void Idle() =>
            _dispatcher.Invoke(() => { }, DispatcherPriority.SystemIdle, CancellationToken.None, Patience);

        /// <summary>
        /// Returns once input just sent has actually been delivered and processed. <c>SendInput</c>
        /// only queues: the input reaches the window when Windows next hands it to that thread, which
        /// can be after the dispatcher has already gone idle. Waiting for idle alone therefore races
        /// the input it is supposed to be waiting for - and reads back a window that has not seen the
        /// click yet.
        /// </summary>
        private void Delivered()
        {
            Idle();
            Thread.Sleep(30);
            Idle();
        }

        /// <summary>Presses keys while the window's thread is busy, so that all of them are waiting when it goes on.</summary>
        public void WhileTheWindowIsBusy(Action pressKeys)
        {
            using var busy = new ManualResetEventSlim();
            using var goOn = new ManualResetEventSlim();
            var work = _dispatcher.InvokeAsync(() =>
            {
                busy.Set();
                Assert.True(goOn.Wait(Patience), "the keys were never pressed.");
            });
            Assert.True(busy.Wait(Patience), "the window never became busy.");
            try
            {
                pressKeys();
                Thread.Sleep(100);   // SendInput only queues
            }
            finally { goOn.Set(); }
            Assert.Equal(DispatcherOperationStatus.Completed, work.Wait(Patience));
        }

        /// <summary>
        /// Lets everything already in flight finish, for the assertions that something did NOT
        /// happen - which cannot be waited for, only given time to.
        /// </summary>
        public void Settle()
        {
            for (var i = 0; i < 20; i++)
            {
                Idle();
                Thread.Sleep(10);
            }
        }

        /// <summary>
        /// Waits until <paramref name="done"/> holds. The click handlers are async void, so the work
        /// they start finishes on later turns of the window's loop - there is nothing to await.
        /// </summary>
        public void WaitUntil(Func<bool> done, string what) => WaitUntil(done, () => what);

        /// <summary>
        /// As <see cref="WaitUntil(Func{bool}, string)"/>, with the failure message built when it fails,
        /// so it says where things stood then rather than before the wait.
        /// </summary>
        public void WaitUntil(Func<bool> done, Func<string> what, int seconds = 5)
        {
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(seconds);
            while (DateTime.UtcNow < deadline)
            {
                Idle();
                if (done()) return;
                Thread.Sleep(10);
            }
            // InputSeen crosses to the window's thread, which is exactly the thing that may have
            // stopped responding. It must not be able to replace the real assertion message with a
            // timeout from the failure path.
            var seen = "unknown";
            try { seen = InputSeen; }
            catch (Exception ex) { seen = "could not be read: " + ex.GetType().Name; }
            if (done()) return;
            string message;
            try { message = what(); }
            catch (Exception ex) { message = "(the failure message could not be read: " + ex.GetType().Name + ")"; }
            Assert.Fail($"{message} (waited {seconds}s; the window saw {seen}).\nThe last focus changes:\n{FocusLog()}");
        }

        private readonly bool _debugModeBefore = LogService.DebugMode;

        /// <summary>What the window last logged about focus and the list's keys. The log is the test run's own (see <see cref="TestLogRedirect"/>).</summary>
        private static string FocusLog()
        {
            try { return string.Join("\n", System.IO.File.ReadLines(LogService.LogFilePath).Where(l => l.Contains("[FOCUS]", StringComparison.Ordinal)
                || l.Contains("MessageList_PreviewKeyDown", StringComparison.Ordinal) || l.Contains("ExtendMessageSelection", StringComparison.Ordinal)).TakeLast(50)); }
            catch (System.IO.IOException ex) { return "the log could not be read: " + ex.Message; }
        }

        // -- What the tests assert on -----------------------------------------

        public bool SelectedFolderIs(FolderTreeNode? node) =>
            On(() => ReferenceEquals(_vm.SelectedFolder, node?.Folder));

        /// <summary>
        /// Compared before and after a gesture that must not open anything. Not "is it null": start-up
        /// selects a folder of its own, so nothing here begins with none open.
        /// </summary>
        public string OpenFolder => On(() => _vm.SelectedFolder?.FullName ?? "none");

        /// <summary>
        /// Read on the window's thread like everything else here. IsExpanded is a plain bool written
        /// there and polled from the test thread; going through On makes the read ordered rather than
        /// relying on a non-volatile field being seen.
        /// </summary>
        public bool IsCollapsed(FolderTreeNode node) => On(() => !node.IsExpanded);

        /// <summary>Which message pane is actually showing, for failure messages.</summary>
        public string PaneState => On(() =>
            $"view={_vm.ViewMode}, MessageList={MessageList.Visibility}/{MessageList.Items.Count} rows, " +
            $"ConversationTree={Find<TreeView>("ConversationTree").Visibility}, " +
            $"ToGroupTree={Find<TreeView>("ToGroupTree").Visibility}, " +
            $"SenderGroupTree={Find<TreeView>("SenderGroupTree").Visibility}, " +
            $"isToView={_vm.IsToView}");

        public bool SelectedMessageIs(MailMessageSummary message) =>
            On(() => ReferenceEquals(_vm.SelectedMessage, message));

        /// <summary>Where the message list's selection and its row stand, for failure messages.</summary>
        public string MessageListState => On(() =>
        {
            var row = MessageList.SelectedItem is { } item
                ? MessageList.ItemContainerGenerator.ContainerFromItem(item) as ListViewItem
                : null;
            return $"rows={MessageList.Items.Count}, selectedIndex={MessageList.SelectedIndex}, " +
                   $"selectedInItems={MessageList.SelectedItem is { } s && MessageList.Items.Contains(s)}, " +
                   $"row={(row is null ? "none" : $"focusable={row.Focusable} enabled={row.IsEnabled} visible={row.IsVisible}")}, " +
                   $"generator={MessageList.ItemContainerGenerator.Status}, open={_vm.IsMessageOpen}, " +
                   $"listVisible={MessageList.IsVisible}, windowActive={_window.IsActive}";
        });

        public bool IsMessageOpen => On(() => _vm.IsMessageOpen);

        private int _bodiesRendered;

        /// <summary>How many message bodies have finished loading in the reading pane so far.</summary>
        public int BodiesRendered => On(() => _bodiesRendered);

        private int _browserStarts;
        private TaskCompletionSource? _browserStart;

        /// <summary>How many times the reading pane's browser has started so far, or tried to.</summary>
        public int BrowserStarts => On(() => _browserStarts);

        /// <summary>Makes the reading pane's browser wait to start until the result is completed. Failed, so is the start.</summary>
        public TaskCompletionSource HoldTheBrowserStart() => On(() =>
            _browserStart = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));

        /// <summary>The next start goes ahead without waiting.</summary>
        public void LetTheBrowserStart() => On(() => { _browserStart = null; });

        /// <summary>How long the reading pane's browser has to start.</summary>
        public void LimitTheBrowserStartTo(TimeSpan limit) => On(() => { _window.ReadingPaneStartLimit = limit; });

        private int _pagesStarted;
        private TaskCompletionSource? _pageStart;

        /// <summary>How many pages the reading pane has begun to show so far, with a browser to show them in.</summary>
        public int PagesStarted => On(() => _pagesStarted);

        /// <summary>Makes the next message's page wait until <see cref="LetThePageShow"/>. The message itself has loaded then.</summary>
        public TaskCompletionSource HoldThePage() => On(() =>
            _pageStart = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));

        public void LetThePageShow(TaskCompletionSource held) => On(() =>
        {
            _pageStart = null;
            held.TrySetResult();
        });

        private int _timesSentIntoTheMessage;

        /// <summary>
        /// How many times the message's control has been given focus so far. A screen reader can say the page's title for each
        /// (#1515).
        /// </summary>
        public int TimesSentIntoTheMessage => On(() => _timesSentIntoTheMessage);

        /// <summary>
        /// Leaves the page on show unable to do anything for a while. A page that replaces it comes only after that.
        /// </summary>
        public void KeepThePageBusyFor(TimeSpan time) => On(() =>
        {
            _ = Body.CoreWebView2.ExecuteScriptAsync(FormattableString.Invariant(
                $"(function(){{const until=Date.now()+{time.TotalMilliseconds:0};while(Date.now()<until);}})()"));
        });

        /// <summary>
        /// Ends the process of the reading pane's browser, as a crash does, and waits until the window has put a new
        /// control in its place.
        /// </summary>
        /// <param name="meanwhile">Run on the window's thread as soon as the process has gone.</param>
        public void CrashTheBrowser(Action? meanwhile = null)
        {
            var ended = On(() => Body);
            EndTheBrowser();
            if (meanwhile is not null) On(meanwhile);
            WaitForANewControlInPlaceOf(ended);
        }

        /// <summary>As <see cref="CrashTheBrowser"/>, for the process of the page alone. The browser goes on running.</summary>
        public void CrashThePage()
        {
            var (ended, pages) = On(() => (Body, Body.CoreWebView2.Environment.GetProcessInfos()
                .Where(p => p.Kind == Microsoft.Web.WebView2.Core.CoreWebView2ProcessKind.Renderer).Select(p => p.ProcessId).ToList()));
            Assert.NotEmpty(pages);
            foreach (var id in pages) EndTheProcess(id);
            WaitForANewControlInPlaceOf(ended);
        }

        /// <summary>Ends the browser's process, and waits for nothing the window does about it.</summary>
        public void EndTheBrowser() => EndTheProcess(On(() => (int)Body.CoreWebView2.BrowserProcessId));

        private static void EndTheProcess(int id)
        {
            using var process = System.Diagnostics.Process.GetProcessById(id);
            process.Kill();
            Assert.True(process.WaitForExit(10_000), "setup: the process did not end.");
        }

        private void WaitForANewControlInPlaceOf(FrameworkElement ended)
        {
            WaitUntil(() => On(() => !ReferenceEquals(Body, ended)), () => "the window still has the control whose browser or page ended", seconds: 15);
            Settle();
        }

        private (bool Watched, TaskCompletionSource Release)? _browserConnection;
        private bool _isBrowserConnecting;

        /// <summary>The browser has started, and <see cref="HoldTheBrowserAsItConnects"/> holds it there.</summary>
        public bool IsBrowserConnecting => On(() => _isBrowserConnecting);

        /// <summary>
        /// Makes the reading pane's next browser wait, once it has started, until the result is completed: just before the
        /// window begins to watch for its end, or just after.
        /// </summary>
        public TaskCompletionSource HoldTheBrowserAsItConnects(bool watched) => On(() =>
        {
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _browserConnection = (watched, release);
            return release;
        });

        /// <summary>The message on show, or null.</summary>
        public MailMessageSummary? OpenMessage => On(() => _vm.IsMessageOpen ? _vm.OpenMessage : null);

        /// <summary>Focus on the window itself, where a control that goes leaves it.</summary>
        public void PutFocusNowhere()
        {
            On(() =>
            {
                // Or the window gives focus back to the control it remembers.
                System.Windows.Input.FocusManager.SetFocusedElement(_window, null);
                System.Windows.Input.Keyboard.Focus(_window);
            });
            Assert.True(FocusedPane == "Nowhere", "setup: focus is on " + FocusedDescription);
        }

        public void CloseTheMainWindow() => On(() => _window.Close());

        /// <summary>A click on the notification for a new message.</summary>
        public void ClickTheNotificationFor(MailMessageSummary message) => On(() =>
        {
            // One for an account that is not connected yet waits until it is.
            _vm.MarkAccountConnected(message.AccountId, folders: null, MainViewModel.ServerEvidence.None, "test");
            _window.HandleNotificationActivation(new NotificationActivation(message.AccountId, message.FolderName, message.MessageId));
        });

        /// <summary>Changes the theme. The test has to be run with themes.</summary>
        public void ChangeTheThemeTo(string id) => On(() => _themes!.ApplyTheme(id));

        /// <summary>Every message opened from here on has a picture on the web.</summary>
        public void PutAPictureInEveryMessage() => On(() =>
        {
            Store.SeededDetailOf = (account, folder, id) => new MailMessageDetail
            {
                AccountId = account, FolderName = folder, MessageId = id,
                HtmlBody = "<p>Winter sale.</p><p><img alt='A coat' src='https://pictures.invalid/coat.png'></p>",
            };
        });

        /// <summary>Puts an appointment that came with an invitation in the calendar, tomorrow. Before the calendar opens.</summary>
        public void PutAnInvitationInTheCalendar(MailMessageSummary invitation) => On(() =>
        {
            _calendar!.StoredEvents =
            [
                new CalendarEvent
                {
                    Uid = "lunch",
                    AccountId = invitation.AccountId,
                    Summary = "Lunch",
                    StartTimeTicks = DateTime.UtcNow.AddDays(1).Ticks,
                    EndTimeTicks = DateTime.UtcNow.AddDays(1).AddHours(1).Ticks,
                    ResponseStatus = CalendarResponseStatus.Accepted,   // an unanswered one opens a menu
                    SourceMessageId = invitation.MessageId,
                    SourceFolder = invitation.FolderName,
                },
            ];
        });

        /// <summary>Move to Main Window, in the message window on show.</summary>
        public void MoveTheMessageToTheMainWindow() => On(() =>
        {
            var window = PresentationSource.CurrentSources.OfType<HwndSource>().Select(s => s.RootVisual).OfType<MessageWindow>().Single();
            ((MessageWindowViewModel)window.DataContext).MoveToMainWindowCommand.Execute(null);
        });

        /// <summary>
        /// Opens an email attached to the message in <paramref name="from"/>. The application's own list of windows can't be
        /// asked for here, as it belongs to another thread, so the main window is told which one the user is in.
        /// </summary>
        public void OpenAnAttachedEmail(MessageWindow from) => On(() =>
        {
            _window.WindowTheUserIsIn = () => from;
            var email = new MailMessageDetail { MessageId = "attached", Subject = "An attached email", PlainTextBody = "Hello." };
            var open = typeof(MainWindow).GetMethod("OpenMessageInNewWindow",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            open.Invoke(_window, [email, email, null]);
        });

        /// <summary>
        /// The next message gone into is the first in its browser, whatever ran before this test, and waits once the browser
        /// has answered until the result is completed. So does the first in any later browser. Every message opened from here
        /// on has text for focus to go to first.
        /// </summary>
        public TaskCompletionSource HoldTheFirstEntry() => On(() =>
        {
            Store.SeededDetailOf = (account, folder, id) => new MailMessageDetail
            {
                AccountId = account, FolderName = folder, MessageId = id, HtmlBody = "<p>Winter sale.</p><p>It ends on Friday.</p>",
            };
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            FirstEntry.LastProcess = 0;
            FirstEntry.Answered = () =>
            {
                _firstEntries++;
                return release.Task;
            };
            return release;
        });

        private int _firstEntries;

        /// <summary>How many first messages have waited for their browser since <see cref="HoldTheFirstEntry"/>.</summary>
        public int FirstEntries => On(() => _firstEntries);

        private int _bodyEntries;

        /// <summary>How many times focus has been brought into a message so far.</summary>
        public int BodyEntries => On(() => _bodyEntries);

        /// <summary>True while focus is being brought into the open message.</summary>
        public bool IsOpeningMessageBody => On(() => _window.IsOpeningMessageBody);

        /// <summary>
        /// The loaded message detail, compared by reference. Opening a message replaces it with a
        /// fresh object, so "is this still the same one" answers "did that gesture open anything" -
        /// which counting store loads cannot: the app prefetches the details of the whole visible
        /// list when a folder opens, so the count moves without any message being opened.
        /// </summary>
        public object? OpenDetail => On(() => (object?)_vm.MessageDetail);

        /// <summary>
        /// What the tree itself thinks is selected. A click that WPF processed at all moves this -
        /// the container selects on the button-down - so it separates "the input never arrived" from
        /// "it arrived and the handler did nothing", which fail identically at the ViewModel.
        /// </summary>
        public string TreeSelection => On(() => (FolderTree.SelectedItem as FolderTreeNode)?.Label ?? "none");

        public int SelectedMessageCount => On(() => MessageList.SelectedItems.Count);

        // -- Keyboard focus and selection in the message views (#1258) ------

        public MailMessageSummary ListedMessage(int index) => On(() => (MailMessageSummary)MessageList.Items[index]);

        public List<MailMessageSummary> SelectedMessages =>
            On(() => MessageList.SelectedItems.OfType<MailMessageSummary>().ToList());

        /// <summary>The message whose row has keyboard focus, or null.</summary>
        public MailMessageSummary? FocusedMessage => On(() =>
            System.Windows.Input.Keyboard.FocusedElement is ListViewItem { DataContext: MailMessageSummary m } ? m : null);

        public string? DiagAttachment => On(() =>
            ((System.Windows.Input.Keyboard.FocusedElement as ListBoxItem)?.DataContext as AttachmentModel)?.FileName);

        public string FocusedDescription => On(() =>
            System.Windows.Input.Keyboard.FocusedElement is FrameworkElement { DataContext: { } data } focused
                ? $"{focused.GetType().Name} ({data})"
                : System.Windows.Input.Keyboard.FocusedElement?.GetType().Name ?? "nothing");

        /// <summary>
        /// Switches to Conversations and builds the groups here. The ViewModel builds them off the
        /// UI thread and posts the result through WpfUiDispatcher, which is the shared test host's
        /// dispatcher rather than this window's thread, so in this harness that post never lands.
        /// </summary>
        public bool IsRead(MailMessageSummary message) => On(() => message.IsRead);

        public void ShowConversations() => On(() =>
        {
            _vm.ViewMode = ViewMode.Conversations;
            _vm.Conversations = new System.Collections.ObjectModel.ObservableCollection<ConversationGroup>(
                ConversationBuilder.Build(_vm.Messages.ToList()));
            _window.UpdateLayout();
        });

        /// <summary>
        /// The list is filled again with new collections, as a sync with much new mail or a folder's rows arriving does:
        /// the message list, and the conversations when they are on show.
        /// </summary>
        public void FillTheListAgain()
        {
            On(() =>
            {
                _vm.Messages = new Helpers.BatchObservableCollection<MailMessageSummary>(_vm.Messages.ToList());
                if (_vm.IsConversationsView)
                    _vm.Conversations = new System.Collections.ObjectModel.ObservableCollection<ConversationGroup>(
                        ConversationBuilder.Build(_vm.Messages.ToList()));
            });
            Settle();
        }

        /// <summary>Another folder is open and its rows have not come yet: the last folder's are still on show.</summary>
        public void OpenAnotherFolderWithoutItsRows()
        {
            On(() => { _vm.SelectedFolder = Subfolder.Folder; });
            Settle();
        }

        /// <summary>Opens a message's tab without waiting for it to load.</summary>
        public void OpenATabOf(MailMessageSummary message) => On(() => { _vm.OpenMessageTab(message); });

        /// <summary>The account has an Archive folder, as when its folders have come from the server.</summary>
        public void HaveAnArchiveFolder() => On(() =>
        {
            var folder = new MailFolderModel { AccountId = AccountId, FullName = "Archive", DisplayName = "Archive", Kind = SpecialFolderKind.Archive };
            typeof(MainViewModel).GetMethod("HoldFolderList", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(_vm, [AccountId, new List<MailFolderModel> { folder }]);
        });

        /// <summary>Until <see cref="LetGo"/>, the server has not moved what it is asked to.</summary>
        public TaskCompletionSource HoldTheMoves() => On(() => _mail.HoldMoves = new TaskCompletionSource());

        /// <summary>The folder's load ends with no rows, as when the server can't be reached.</summary>
        public void EndTheLoad()
        {
            On(() => _vm.EndTheFolderLoad());
            Settle();
        }

        /// <summary>Until <see cref="LetGo"/>, the server has not deleted what it is asked to.</summary>
        public TaskCompletionSource HoldTheDeletes() => On(() => _mail.HoldTrash = new TaskCompletionSource());

        /// <summary>A message arrives, first in the list. The groups are not made again for it here.</summary>
        public MailMessageSummary Receive(string subject) => On(() =>
        {
            var message = new MailMessageSummary
            {
                MessageId = "new", AccountId = AccountId, FolderName = "INBOX", From = "alice@example.com", Subject = subject,
                Date = new DateTimeOffset(2026, 8, 21, 10, 0, 0, TimeSpan.Zero),
            };
            _vm.Messages.Insert(0, message);
            return message;
        });

        /// <summary>What a message command would act on now.</summary>
        public List<string> WhatACommandTakes => On(() => _vm.CurrentMessageTarget().Messages.Select(m => m.MessageId).ToList());

        /// <summary>The message the view model has as the selected one, which a conversation's row does not change.</summary>
        public void HaveBeenOn(MailMessageSummary message) => On(() => { _vm.SelectedMessage = message; });

        /// <summary>Runs <paramref name="then"/> each time the conversations have just been replaced and none is selected yet.</summary>
        public void AsTheConversationsAreReplaced(Action then) => On(() =>
        {
            _vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(MainViewModel.Conversations)) then();
            };
        });

        /// <summary>Changes the order of the list, which has its groups made again. Does not wait for it.</summary>
        public void StartSortingBy(string sort) => _ = _dispatcher.InvokeAsync(() => _vm.SetSortCommand.Execute(sort));

        /// <summary>Which page the message on show is in.</summary>
        public string PageToken => InThePage("document.documentElement.getAttribute('" + Helpers.MessageBodyHtmlBuilder.RenderTokenAttribute + "')").Trim('"');

        /// <summary>A link of QuickMail's own arrives from a page.</summary>
        public void FollowALinkOfQuickMails(string action, string page) =>
            On(() => _window.HandleQuickMailUri(Helpers.QuickMailLinks.Build(action), page));

        /// <summary>One subject, sender and recipient for all of them, so that each grouped view has one group.</summary>
        public void PutEveryMessageInOneGroup() => On(() =>
        {
            foreach (var message in Messages)
            {
                message.Subject = "The same subject";
                message.To = "bob@example.com";
            }
        });

        /// <summary>Opens the one group of a grouped view, and puts focus on one of its messages.</summary>
        /// <returns>The group's messages, in order.</returns>
        public List<MailMessageSummary> OpenTheOnlyGroup(ViewMode view, int focusOn) => On(() =>
        {
            var tree = Find<TreeView>(view switch
            {
                ViewMode.From => "SenderGroupTree",
                ViewMode.To => "ToGroupTree",
                _ => "ConversationTree",
            });
            tree.UpdateLayout();
            Assert.Equal(1, tree.Items.Count);
            var group = (TreeViewItem)tree.ItemContainerGenerator.ContainerFromIndex(0);
            group.IsExpanded = true;
            tree.UpdateLayout();
            var row = (TreeViewItem)group.ItemContainerGenerator.ContainerFromIndex(focusOn);
            row.IsSelected = true;
            row.Focus();
            return group.Items.Cast<MailMessageSummary>().ToList();
        });

        /// <summary>
        /// The message whose row is selected in the view on show, with how many the list or the groups hold. In a grouped
        /// view a group of one message is that message's row.
        /// </summary>
        public (MailMessageSummary? Message, int Listed) SelectedRow(ViewMode view) => On(() =>
        {
            if (view == ViewMode.Messages) return (MessageList.SelectedItem as MailMessageSummary, MessageList.Items.Count);
            var tree = Find<TreeView>(view switch
            {
                ViewMode.From => "SenderGroupTree",
                ViewMode.To => "ToGroupTree",
                _ => "ConversationTree",
            });
            return (MessageOf(tree.SelectedItem), tree.Items.Cast<object>().Sum(g => Helpers.GroupedPlace.MessagesOf(g)!.Count));
        });

        /// <summary>The message whose row has focus, in any view. See <see cref="SelectedRow"/>.</summary>
        public MailMessageSummary? FocusedRow => On(() =>
            MessageOf((System.Windows.Input.Keyboard.FocusedElement as FrameworkElement)?.DataContext));

        private static MailMessageSummary? MessageOf(object? item) =>
            item as MailMessageSummary ?? (Helpers.GroupedPlace.MessagesOf(item) is { Count: 1 } only ? only[0] : null);

        /// <summary>The message with focus in a grouped view.</summary>
        public MailMessageSummary? FocusedInAGroup => On(() =>
            System.Windows.Input.Keyboard.FocusedElement is TreeViewItem { DataContext: MailMessageSummary message } ? message : null);

        /// <summary>
        /// Puts keyboard focus on a message row. Opening a message by clicking it can leave focus in
        /// the reading pane; the keys under test are pressed in the list.
        /// </summary>
        public void FocusMessageRow(MailMessageSummary message) => On(() =>
        {
            var row = RowFor(message);
            row.Focus();
        });


        public int ListedCount => On(() => MessageList.Items.Count);

        /// <summary>Starts recording what the window would speak, on the window's own thread.</summary>
        public StatusAnnouncementRecorder RecordAnnouncements() => On(() => StatusAnnouncementRecorder.Watch(_vm));

        /// <summary>What <paramref name="recorder"/> has heard so far, less the silent status changes.</summary>
        public List<(string Text, AnnouncementCategory Category)> Heard(StatusAnnouncementRecorder recorder) =>
            On(() => recorder.Announced.Where(a => a.Category != AnnouncementCategory.Silent).ToList());

        /// <summary>Runs a registered command the way the palette and the menus do: no availability check.</summary>
        public void RunCommand(string id) => On(() =>
        {
            var command = _registry.FindById(id);
            Assert.True(command is not null, id + " is not registered.");
            command!.Execute();
        });


        /// <summary>Appends <paramref name="count"/> more messages after the seeded ones.</summary>
        public void AddMessages(int count) => On(() =>
        {
            for (var i = 0; i < count; i++)
            {
                _vm.Messages.Add(new MailMessageSummary
                {
                    MessageId = "extra-" + i,
                    AccountId = AccountId,
                    FolderName = "INBOX",
                    From = "bob@example.com",
                    Subject = "Extra " + i,
                    Date = new DateTimeOffset(2026, 8, 19, 10, 0, 0, TimeSpan.Zero).AddMinutes(-i),
                });
            }
            _window.UpdateLayout();
        });

        public int ConversationCount => On(() => _vm.Conversations.Count);

        public void FocusConversation(int index) => On(() =>
        {
            var tree = Find<TreeView>("ConversationTree");
            tree.UpdateLayout();
            var row = tree.ItemContainerGenerator.ContainerFromIndex(index) as TreeViewItem;
            Assert.True(row is not null, $"no conversation row was realized at {index}.");
            row!.IsSelected = true;
            row.Focus();
        });

        public int FocusedConversationIndex => On(() =>
            System.Windows.Input.Keyboard.FocusedElement is TreeViewItem { DataContext: ConversationGroup g }
                ? _vm.Conversations.IndexOf(g)
                : -1);

        public int ConversationIndexOf(MailMessageSummary message) => On(() =>
            _vm.Conversations.ToList().FindIndex(g => g.Messages.Contains(message)));

        public int SelectedConversationIndex => On(() =>
            Find<TreeView>("ConversationTree").SelectedItem is ConversationGroup g ? _vm.Conversations.IndexOf(g) : -1);

        // -- The folder tree's own roots (#1058) ------------------------------

        /// <summary>Replaces the seeded tree with the ViewModel's own: All Mail and the account.</summary>
        public void UseTheRealFolderTree()
        {
            On(() =>
            {
                _vm.UpdateSavedViews();   // rebuilds the folder tree, merging into the live one
                _window.UpdateLayout();
            });
            Settle();
        }

        public List<string> RootLabels => On(() => _vm.FolderTree!.Select(n => n.Label).ToList());

        public void FocusRoot(string label) => On(() =>
        {
            var node = _vm.FolderTree!.Single(n => n.Label == label);
            FolderTree.UpdateLayout();
            var row = FolderTree.ItemContainerGenerator.ContainerFromItem(node) as TreeViewItem;
            Assert.True(row is not null, $"no row was realized for '{label}'.");
            row!.IsSelected = true;
            row.Focus();
        });

        // -- The folder tree's context menu and Delete Folder's question (#1273) --

        /// <summary>Puts keyboard focus and the tree's selection on a seeded folder's row.</summary>
        public void FocusFolder(FolderTreeNode node) => On(() =>
        {
            var row = RowFor(node);
            row.IsSelected = true;
            row.Focus();
        });

        /// <summary>Puts the seeded messages back in the list: opening a folder loads the stub server's none.</summary>
        public void ListTheMessages() => On(() =>
        {
            _vm.Messages.Clear();
            foreach (var message in Messages) _vm.Messages.Add(message);
            _window.UpdateLayout();
        });

        /// <summary>Adds an account with one folder, as the last item in the folder tree (#1278).</summary>
        public FolderTreeNode AddAnotherAccountsFolder(string account, string folder) => On(() =>
        {
            var id = Guid.NewGuid();
            _vm.Accounts.Add(new AccountModel { Id = id, AccountName = account, Username = "other@example.com" });
            var node = new FolderTreeNode
            {
                Label = folder,
                Folder = new MailFolderModel { FullName = folder, DisplayName = folder, AccountId = id },
            };
            _vm.FolderTree!.Add(node);
            FolderTree.UpdateLayout();
            return node;
        });

        /// <summary>Adds a folder of the seeded account, as the last item in the folder tree.</summary>
        public FolderTreeNode AddFolder(string name, SpecialFolderKind kind = SpecialFolderKind.None) => On(() =>
        {
            var node = new FolderTreeNode
            {
                Label = name,
                Folder = new MailFolderModel { FullName = name, DisplayName = name, AccountId = AccountId, Kind = kind },
            };
            _vm.FolderTree!.Add(node);
            FolderTree.UpdateLayout();
            return node;
        });

        /// <summary>Selects a folder in the tree while focus is, and stays, outside it.</summary>
        public void SelectWithoutFocus(FolderTreeNode node) => On(() =>
        {
            Assert.False(FolderTree.IsKeyboardFocusWithin, "setup: focus is in the folder tree.");
            RowFor(node).IsSelected = true;
            Assert.False(FolderTree.IsKeyboardFocusWithin, "setup: selecting the folder moved focus to the tree.");
        });

        /// <summary>Leaves the folder tree with focus and nothing selected.</summary>
        public void DeselectFolder(FolderTreeNode node) => On(() =>
        {
            RowFor(node).IsSelected = false;
            Assert.Null(FolderTree.SelectedItem);
            Assert.True(FolderTree.IsKeyboardFocusWithin, "deselecting took focus out of the tree");
        });

        /// <summary>Puts focus on a toolbar button, as the arrow keys in the toolbar do.</summary>
        public void FocusToolbarButton(string text) => On(() =>
        {
            var button = ToolbarButton(text);
            var before = System.Windows.Input.Keyboard.FocusedElement?.GetType().Name ?? "nothing";
            Assert.True(button.Focus(), $"the toolbar's {text} button did not take focus (enabled {button.IsEnabled}, " +
                $"visible {button.IsVisible}, window active {_window.IsActive}, focus was on {before}, is on " +
                $"{System.Windows.Input.Keyboard.FocusedElement?.GetType().Name ?? "nothing"}, " +
                $"{RealMouse.WhyNotReceivingInput(new WindowInteropHelper(_window).Handle)})");
        });

        private Button ToolbarButton(string text) => ((ToolBar)_window.FindName("MainToolbar")).Items.OfType<Button>()
            .Single(b => Equals(b.Content, text) || b.Name == text);

        /// <summary>Clicks a menu in the menu bar, by its header.</summary>
        public void ClickMenu(string header) => Click(() => TopMenu(header), hit => IsWithin(hit, TopMenu(header)));

        private MenuItem TopMenu(string header) => Find<Menu>("MainMenuBar").Items.OfType<MenuItem>().Single(m => Equals(m.Header, header));

        public bool IsMenuBarFocused => On(() => Find<Menu>("MainMenuBar").IsKeyboardFocusWithin);

        public bool IsButtonsMenuOpen(string button) => On(() => Find<Button>(button).ContextMenu is { IsOpen: true });

        public bool IsButtonsMenuFocused(string button) => On(() => Find<Button>(button).ContextMenu is { IsOpen: true, IsKeyboardFocusWithin: true });

        /// <summary>The open message closes by itself, as when a sync finds it gone.</summary>
        public void CloseTheMessage() => On(() =>
        {
            _vm.MessageDetail = null;
            _vm.IsMessageOpen = false;
        });

        /// <summary>How many times End has been pressed in the message's page since this was first asked.</summary>
        public int EndKeysInThePage()
        {
            const string script = "(function () { if (window.endKeys === undefined) { window.endKeys = 0; " +
                "document.addEventListener('keydown', function (e) { if (e.key === 'End') window.endKeys++; }, true); } " +
                "return window.endKeys; })()";
            var answer = On(() => Body.CoreWebView2.ExecuteScriptAsync(script));
            WaitUntil(() => answer.IsCompleted, "the message's page did not answer");
            return int.Parse(answer.Result, System.Globalization.CultureInfo.InvariantCulture);
        }

        public void ClickEmptyTrashButton() => ClickToolbarButton("Empty Trash");

        public void ClickToolbarButton(string text) =>
            Click(() => ToolbarButton(text), hit => IsWithin(hit, ToolbarButton(text)));

        /// <summary>
        /// Another window takes activation and closes, as switching to another app and back does. It has a
        /// thread of its own: WPF tracks focus per thread, so this one sees focus go nowhere, as it does then.
        /// </summary>
        public void SwitchToAnotherWindowAndBack()
        {
            using var shown = new ManualResetEventSlim();
            Window? other = null;
            var thread = new Thread(() =>
            {
                TestThreadLog.HelperThreadStarting("other window");
                other = new Window { Title = "Other", Width = 200, Height = 120, Topmost = true };
                other.Closed += (_, _) => Dispatcher.CurrentDispatcher.InvokeShutdown();
                other.Show();
                other.Activate();
                shown.Set();
                Dispatcher.Run();
                StaTextServices.TurnOff();
            }) { IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Assert.True(shown.Wait(TimeSpan.FromSeconds(10)), "the other window was not shown.");
            try
            {
                WaitUntil(() => !IsMainWindowActive, "the other window never took activation");
                Settle();
            }
            finally
            {
                other!.Dispatcher.Invoke(other.Close);
                Assert.True(thread.Join(TimeSpan.FromSeconds(10)), "the other window's thread did not end.");
            }
            On(() => _window.Activate());
            WaitUntil(() => IsMainWindowActive, "the main window did not get activation back");
            Settle();
        }

        /// <summary>
        /// The same window as <see cref="SwitchToAnotherWindowAndBack"/>, behind this one, which stays under the pointer.
        /// </summary>
        /// <param name="comeBack">What the user does to come back, with the other window still active and open.</param>
        public void ComeBackFromAnotherWindowBy(Action comeBack)
        {
            using var shown = new ManualResetEventSlim();
            Window? other = null;
            var thread = new Thread(() =>
            {
                TestThreadLog.HelperThreadStarting("other window behind");
                other = new Window { Title = "Other", Width = 200, Height = 120, WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0 };
                other.Closed += (_, _) => Dispatcher.CurrentDispatcher.InvokeShutdown();
                other.Show();
                other.Activate();
                shown.Set();
                Dispatcher.Run();
                StaTextServices.TurnOff();
            }) { IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Assert.True(shown.Wait(TimeSpan.FromSeconds(10)), "the other window was not shown.");
            try
            {
                WaitUntil(() => !IsMainWindowActive, "the other window never took activation");
                Settle();
                comeBack();
                WaitUntil(() => IsMainWindowActive, "the main window did not get activation back");
                Settle();
            }
            finally
            {
                other!.Dispatcher.Invoke(other.Close);
                Assert.True(thread.Join(TimeSpan.FromSeconds(10)), "the other window's thread did not end.");
            }
        }

        public void ActivateTheMainWindow() => On(() => _window.Activate());

        /// <summary>
        /// Leaves for a window of another process, as Alt+Tab does, and comes back. The application reports that the
        /// program was left when its own thread gets WM_ACTIVATEAPP. This window has a thread of its own here, so the same
        /// message to this window stands in for that report.
        /// </summary>
        public void LeaveForAnotherProgramAndBack(Action? meanwhile = null)
        {
            var main = On(() => new WindowInteropHelper(_window).Handle);
            var timesLeft = 0;
            HwndSourceHook leaving = (IntPtr _, int message, IntPtr active, IntPtr _, ref bool _) =>
            {
                if (message == 0x001C && active == IntPtr.Zero)
                {
                    timesLeft++;
                    _window.OnLeftProgram(null, EventArgs.Empty);
                }
                return IntPtr.Zero;
            };
            On(() => HwndSource.FromHwnd(main)!.AddHook(leaving));
            try
            {
                using var program = new AnotherProgram();
                program.TakeForeground();
                WaitUntil(() => !IsMainWindowActive, "the other program never took activation");
                Settle();
                Assert.Equal(1, On(() => timesLeft));
                meanwhile?.Invoke();
                Assert.True(OsInput.TakeForeground(main), "the main window did not get the foreground back.");
                WaitUntil(() => IsMainWindowActive, "the main window did not get activation back");
                Settle();
            }
            finally { On(() => HwndSource.FromHwnd(main)?.RemoveHook(leaving)); }
        }

        /// <summary>Closes the window to the notification area, and opens it from there.</summary>
        public void HideInTheNotificationAreaAndRestore()
        {
            On(() => { _config.Load().CloseToTray = true; _config.Load().TrayHintShown = true; });
            try
            {
                On(() => _window.Close());
                WaitUntil(() => On(() => !_window.IsVisible), "closing the window did not hide it");
                Settle();
                On(() => _window.RestoreFromTray());
                Assert.True(OsInput.TakeForeground(On(() => new WindowInteropHelper(_window).Handle)), "the restored window did not get the foreground.");
                WaitUntil(() => IsMainWindowActive, "the restored window is not active");
                Settle();
            }
            finally { On(() => { _config.Load().CloseToTray = false; }); }
        }

        /// <summary>A click on the title bar, which is no part of the window's content.</summary>
        public void ClickTheTitleBar()
        {
            var at = On(() => _window.PointToScreen(new Point(_window.ActualWidth / 2, -12)));
            RealMouse.MoveTo(at);
            Thread.Sleep(50);
            Assert.Equal(On(() => new WindowInteropHelper(_window).Handle), RealMouse.TopLevelWindowAt(RealMouse.CursorPosition));
            RealMouse.PressLeft();
            RealMouse.ReleaseLeft();
            Delivered();
        }

        /// <summary>
        /// Opens a dialog the way SafeModal does for the active window. SafeModal finds that window through the
        /// application, which it can't here, as the application has another thread.
        /// </summary>
        public void OpenADialogOverTheWindow()
        {
            _dispatcher.BeginInvoke(() =>
            {
                SafeModal.RunParked(_window, _window.IsActive, NewDialog().ShowDialog, () => _window.IsActive);
            });
            WaitUntil(() => HasOwnedWindow && !IsMainWindowActive, "the dialog did not open");
            Settle();
        }

        /// <summary>
        /// Two dialogs over the window, one opening as the other closes, as a question and then a file dialog do.
        /// </summary>
        public void OpenTwoDialogsOneAfterTheOther()
        {
            _dispatcher.BeginInvoke(() =>
            {
                for (var i = 0; i < 2; i++) SafeModal.RunParked(_window, _window.IsActive, NewDialog().ShowDialog, () => _window.IsActive);
            });
            WaitUntil(() => HasOwnedWindow && !IsMainWindowActive, "the first dialog did not open");
            Settle();
            var first = On(() => _window.OwnedWindows[0]);
            OsInput.PressKey(OsInput.VK_ESCAPE);
            WaitUntil(() => On(() => _window.OwnedWindows.Count == 1 && !ReferenceEquals(_window.OwnedWindows[0], first)) && !IsMainWindowActive,
                      "the second dialog did not open");
            Settle();
        }

        private Window NewDialog()
        {
            var dialog = new Window { Title = "Dialog", Width = 200, Height = 120, Owner = _window, Content = new TextBox() };
            dialog.PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) dialog.Close(); };
            dialog.Loaded += (_, _) => ((TextBox)dialog.Content).Focus();
            return dialog;
        }

        /// <summary>Closes the windows this one owns without going to them.</summary>
        public void CloseTheOwnedWindows() => On(() =>
        {
            foreach (var window in _window.OwnedWindows.OfType<Window>().ToList()) window.Close();
        });

        /// <summary>Closes QuickMail's own windows without going to them, but for the main one and the other one with text.</summary>
        public void CloseTheWindowsBehind() => On(() =>
        {
            var other = Window.GetWindow(_otherWindowsText!);
            var behind = PresentationSource.CurrentSources.OfType<HwndSource>().Select(s => s.RootVisual).OfType<Window>()
                .Where(w => w != _window && w != other).ToList();
            Assert.NotEmpty(behind);
            foreach (var window in behind) window.Close();
        });

        /// <summary>Goes to the window a command opened, which is still open behind this one.</summary>
        public void ActivateTheOwnedWindow() => On(() => Assert.True(_window.OwnedWindows[0].Activate(), "the window was not activated"));

        /// <summary>The same for the only window that is open besides the main one, which it may not own.</summary>
        public void ActivateTheWindowOverThisOne() => On(() => Assert.True(
            PresentationSource.CurrentSources.OfType<HwndSource>().Select(s => s.RootVisual).OfType<Window>()
                .Single(w => w != _window && w.IsVisible).Activate(), "the window was not activated"));

        /// <summary>Opens a window that has no command, only a menu item or an event, by the method they call.</summary>
        public void StartWindow(string method)
        {
            var opens = typeof(MainWindow).GetMethod(method, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.True(opens is not null, method + " is gone.");
            _dispatcher.BeginInvoke(() => opens!.Invoke(_window, null));
        }

        /// <summary>A folder for the profile, holding the report of settings that were imported at start.</summary>
        public void HaveImportedSettings() => On(() =>
        {
            _saveFolder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "quickmail-tests-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(_saveFolder);
            System.IO.File.WriteAllText(System.IO.Path.Combine(_saveFolder, SettingsImporter.ResultFileName),
                System.Text.Json.JsonSerializer.Serialize(new SettingsImportResult { Succeeded = true, DeviceName = "Other", Lines = ["Views: 1"] }));
            _vm.ProfileDirectory = _saveFolder;
        });

        /// <summary>The dialog that says an update was installed, over whatever the user is doing.</summary>
        public void StartTheUpdateInstalledDialog()
        {
            _dispatcher.BeginInvoke(() =>
            {
                var raised = (EventHandler<(string, string)>?)typeof(MainViewModel)
                    .GetField(nameof(MainViewModel.UpdateInstalledDialogRequested), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .GetValue(_vm);
                raised!.Invoke(_vm, ("9.9.9", "https://example.invalid/new"));
            });
            WaitUntil(() => HasOwnedWindow && !IsMainWindowActive, "the dialog did not open");
            Settle();
        }

        public void MinimizeAndRestore()
        {
            On(() => { _window.WindowState = WindowState.Minimized; });
            WaitUntil(() => !IsMainWindowActive, "the minimized window stayed active");
            Settle();
            On(() => { _window.WindowState = WindowState.Normal; });
            Assert.True(OsInput.TakeForeground(On(() => new WindowInteropHelper(_window).Handle)), "the restored window did not get the foreground.");
            WaitUntil(() => IsMainWindowActive, "the restored window is not active");
            Settle();
        }

        private readonly List<(Helpers.Pane Target, Helpers.FocusRequestKind Kind, Helpers.FocusOutcome Outcome)> _finished = [];

        /// <summary>How many requests have finished. See <see cref="WasReturnedTo"/>.</summary>
        public int RequestsFinished => On(() => _finished.Count);

        /// <summary>
        /// Since <paramref name="since"/>, the window asked to go back to this pane and focus is in it by that request. WPF
        /// gives focus back to most controls by itself, so where focus ends says nothing about whether it was asked for.
        /// </summary>
        public bool WasReturnedTo(string pane, int since) => On(() => _finished.Skip(since).Any(f =>
            f.Target.ToString() == pane && f.Kind == Helpers.FocusRequestKind.Return
            && f.Outcome is Helpers.FocusOutcome.Entered or Helpers.FocusOutcome.AlreadyThere));

        /// <summary>The requests finished since then, for failure messages.</summary>
        public string RequestsSince(int since) => On(() => string.Join("; ", _finished.Skip(since)));

        /// <summary>The list is filled again with the same messages, as a sync does. The rows that were there have gone.</summary>
        public void RefillTheList() => On(() =>
        {
            var selected = MessageList.SelectedItem;
            var messages = _vm.Messages.ToList();
            _vm.Messages.Clear();
            foreach (var message in messages) _vm.Messages.Add(message);
            MessageList.SelectedItem = selected;
            _window.UpdateLayout();
        });

        /// <summary>Focus is on an appointment's row, and not on the calendar's list itself.</summary>
        public bool IsAnAppointmentFocused => On(() =>
            System.Windows.Input.Keyboard.FocusedElement is ListBoxItem && Find<ListView>("CalendarList").IsKeyboardFocusWithin);

        /// <summary>Closes the window <see cref="TypeInAnotherWindow"/> opened.</summary>
        public void CloseTheOtherWindow() => On(() => Window.GetWindow(_otherWindowsText!)!.Close());

        /// <summary>Closes the message windows without going to them, as when their message is deleted elsewhere.</summary>
        public void CloseTheMessageWindows() => On(() =>
        {
            foreach (var window in PresentationSource.CurrentSources.OfType<HwndSource>().Select(s => s.RootVisual).OfType<MessageWindow>().ToList())
                window.Close();
        });

        /// <summary>Clears Confirm before emptying trash.</summary>
        public void TurnOffTheTrashQuestion() => On(() => { _config.Load().ConfirmEmptyTrash = false; });

        /// <summary>How many times an account's Trash has been emptied.</summary>
        public int TrashesEmptied => _mail.EmptiedTrash.Count;

        /// <summary>Every Trash holds mail from here on, so Empty Trash asks, in the app's own message box.</summary>
        public void PutMailInTheTrash() => On(() => { _mail.TrashCount = 2; });

        // -- One message being read, another selected in the list (#1469) ------

        public StubImapMailService Mail => _mail;

        /// <summary>Opens the first message, selects the third in the list (not the row next to it), and clicks back into the message, or, without <paramref name="byClick"/>, never leaves it.</summary>
        public void ReadOneMessageWithAnotherSelected(bool byClick = true)
        {
            ClickFolderLabel(Inbox);
            WaitUntil(() => SelectedFolderIs(Inbox), "setup: the click did not open Inbox");
            Settle();
            ListTheMessages();
            Settle();
            OpenMessageWithItsBody(Messages[0]);
            // Focus as well as selection, and then a click in the page: the click leaves WPF's own record of
            // focus on the row, so that is where a menu, the toolbar or the palette gives it back (#1473).
            On(() => { MessageList.SelectedItem = Messages[2]; });
            Settle();
            if (byClick)
            {
                FocusMessageRow(Messages[2]);
                WaitUntil(() => FocusedMessage == Messages[2], () => "setup: the third message did not take focus; it is on " + FocusedDescription);
                Settle();
                ClickInTheMessageBody();
            }
            Assert.True(IsMessageOpen, "setup: selecting another message closed the open one.");
            Assert.True(SelectedMessageIs(Messages[2]), "setup: the third message is not selected. " + MessageListState);
            Assert.True(BodyHasFocus, "setup: focus is not in the message body.");
        }

        /// <summary>Opens each message in a tab of its own, in Tab mode, ending in the last one.</summary>
        public void ReadInTabs(IReadOnlyList<MailMessageSummary> messages, MessageOpenMode mode = MessageOpenMode.Tab)
        {
            On(() => { _mail.Listed = Messages; });
            ClickFolderLabel(Inbox);
            WaitUntil(() => SelectedFolderIs(Inbox), "setup: the click did not open Inbox");
            WaitUntil(() => On(() => !_vm.IsBusy && _vm.Messages.Count == Messages.Count), "setup: Inbox did not list its messages");
            Settle();
            On(() =>
            {
                var config = _config.Load();
                config.Windowing.MessageOpenMode = mode;
                _vm.ApplySettings(config);
            });
            Settle();
            foreach (var message in messages)
            {
                On(() => { _vm.ActivateMessageListTab(); });
                Settle();
                OpenMessageWithItsBody(message);
            }
        }

        /// <summary>Opens each message in a tab of its own in either mode, as Open in New Tab does, ending in the last.</summary>
        public void OpenInTabs(MessageOpenMode mode, params MailMessageSummary[] messages)
        {
            ReadInTabs([], mode);
            foreach (var message in messages) ShowTab(() => _vm.OpenMessageTab(message));
        }

        public bool HasTabOf(MailMessageSummary message) => On(() =>
            _vm.OpenTabs.OfType<MessageTabViewModel>().Any(t => ReferenceEquals(t.Summary, message)));

        /// <summary>Goes to an open message's tab.</summary>
        public void GoToTab(MailMessageSummary message)
        {
            if (On(() => _vm.ActiveTab is MessageTabViewModel t && ReferenceEquals(t.Summary, message))) return;
            ShowTab(() => _vm.ActiveTab = TabOf(message));
        }

        private void ShowTab(Action show)
        {
            var rendered = BodiesRendered;
            On(show);
            WaitForABody(rendered);
        }

        /// <summary>Waits until a page has loaded since <paramref name="rendered"/> was read, and its focus loop is done.</summary>
        public void WaitForABody(int rendered)
        {
            WaitUntil(() => IsMessageOpen && BodiesRendered > rendered && !IsOpeningMessageBody,
                      () => $"no message was shown (open {IsMessageOpen}, rendered {BodiesRendered - rendered}); " +
                            $"the tabs are {Tabs}; focus is on {FocusedDescription}", seconds: 15);
            Settle();
        }

        private MessageTabViewModel TabOf(MailMessageSummary message) =>
            _vm.OpenTabs.OfType<MessageTabViewModel>().Single(t => ReferenceEquals(t.Summary, message));

        /// <summary>A real click on the close button of a message's tab.</summary>
        public void ClickCloseOnTab(MailMessageSummary message)
        {
            Button CloseButton()
            {
                var strip = Find<ListBox>("TabStrip");
                var item = (ListBoxItem)strip.ItemContainerGenerator.ContainerFromItem(TabOf(message));
                return Descendants<Button>(item).Single();
            }
            Click(CloseButton, hit => IsWithin(hit, CloseButton()));
        }

        private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T match) yield return match;
                foreach (var inner in Descendants<T>(child)) yield return inner;
            }
        }

        /// <summary>The tab list window is up, with focus in its list.</summary>
        public bool IsTabListFocused => On(() => _window.OwnedWindows.OfType<TabListWindow>().Any(w => w.IsActive && w.IsKeyboardFocusWithin));

        public void SelectInTheList(MailMessageSummary message) => On(() => { MessageList.SelectedItem = message; });

        /// <summary>Makes a tab's message load again when it is next shown, and wait until the result is completed.</summary>
        public TaskCompletionSource HoldTheLoadOf(MailMessageSummary message) => On(() =>
        {
            TabOf(message).Detail = null;
            return Store.HoldDetails = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        });

        /// <summary>Makes every load of a message wait until the result is completed.</summary>
        public TaskCompletionSource HoldEveryLoad() => On(() =>
            Store.HoldDetails = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));

        /// <summary>Lets a held load finish, and the ones after it run without waiting.</summary>
        public void LetGo(TaskCompletionSource held) => On(() =>
        {
            Store.HoldDetails = null;
            held.TrySetResult();
        });

        public bool IsBusy => On(() => _vm.IsBusy);

        /// <summary>Loads the active tab's message again, as opening it from the list does.</summary>
        public void ShowTheActiveTabAgain() => On(() => { _vm.OpenMessageTab(((MessageTabViewModel)_vm.ActiveTab!).Summary); });

        public bool IsACloseButtonFocused => On(() => System.Windows.Input.Keyboard.FocusedElement is Button { Tag: MessageTabViewModel });

        /// <summary>The server has no body for a message not yet loaded.</summary>
        public void LoseTheBodyOf(MailMessageSummary message) => On(() =>
        {
            TabOf(message).Detail = null;
            _mail.NoBodies = true;
        });

        /// <summary>
        /// Opens Settings, chooses how messages open, and saves with Enter. Queued, not waited for: after focus has been
        /// dealt with, Settings goes on to the Application's windows, which belong to another thread in this harness.
        /// </summary>
        public void ChooseInSettingsHowMessagesOpen(string mode)
        {
            _ = _dispatcher.InvokeAsync(() => _registry.FindById("settings.open")!.Execute());
            WaitUntil(() => On(() => _window.OwnedWindows.OfType<SettingsDialog>().Any(w => w.IsActive)), "Settings did not open");
            Settle();
            On(() => { ((SettingsViewModel)_window.OwnedWindows.OfType<SettingsDialog>().Single().DataContext).MessageOpenMode = mode; });
            OsInput.PressKey(OsInput.VK_RETURN);
            WaitUntil(() => !HasOwnedWindow, "Settings did not close");
        }

        /// <summary>A message window is up and has the keyboard. It is no owned window of the main one.</summary>
        public bool IsAMessageWindowActive => On(() => PresentationSource.CurrentSources.OfType<HwndSource>()
            .Any(s => s.RootVisual is MessageWindow { IsActive: true }));

        /// <summary>A message window's page has the keyboard, and the focus loop that opens it is done.</summary>
        public bool IsAMessageWindowsBodyOpen => On(() => System.Windows.Input.Keyboard.FocusedElement is null &&
            PresentationSource.CurrentSources.OfType<HwndSource>().Any(s =>
                s.RootVisual is MessageWindow { IsActive: true, IsOpeningMessageBody: false } window
                && window.FindName("MessageBody") is HwndHost body && HostedWindowFocus.IsWithin(body)));

        public bool IsIn(string place) => On(() => place switch
        {
            "the folder tree" => Find<TreeView>("FolderList").IsKeyboardFocusWithin,
            "the tab strip" => Find<ListBox>("TabStrip").IsKeyboardFocusWithin,
            _ => _otherWindowsText?.IsKeyboardFocused == true,
        });

        public void EmptyTheList() => On(() => { _vm.Messages.Clear(); });

        public void FocusTheActiveTab() => On(() =>
        {
            var strip = Find<ListBox>("TabStrip");
            Assert.True(((ListBoxItem)strip.ItemContainerGenerator.ContainerFromItem(strip.SelectedItem)).Focus(), "the active tab did not take focus");
        });

        /// <summary>The tab with focus, itself or on its close button, or null.</summary>
        public string? FocusedTab => On(() => System.Windows.Input.Keyboard.FocusedElement is FrameworkElement { DataContext: TabSessionViewModel t }
            ? t is MessageTabViewModel m ? m.Summary.Subject : t.Title : null);

        /// <summary>The tab strip's tabs, a message's by its subject in the list, with a star on the one marked active.</summary>
        public string Tabs => On(() => string.Join(", ", Find<ListBox>("TabStrip").Items.OfType<TabSessionViewModel>()
            .Select(t => (ReferenceEquals(t, _vm.ActiveTab) && ReferenceEquals(t, Find<ListBox>("TabStrip").SelectedItem) ? "*" : "") + (t is MessageTabViewModel m ? m.Summary.Subject : t.Title))));

        /// <summary>Focus is on something in the window, not on the window itself or nowhere.</summary>
        public bool IsAControlFocused => On(() => System.Windows.Input.Keyboard.FocusedElement is FrameworkElement and not Window);

        public bool IsMessageListItselfFocused => On(() => MessageList.IsKeyboardFocused);

        public void TakeFromTheList(MailMessageSummary message) => On(() => { _vm.Messages.Remove(message); });

        private TextBox? _otherWindowsText;

        /// <summary>Opens a window of this thread's with focus in its text box, as a reply has. It closes with the main one.</summary>
        public void TypeInAnotherWindow()
        {
            On(() =>
            {
                _otherWindowsText = new TextBox();
                var other = new Window { Title = "Other", Width = 200, Height = 120, Owner = _window, Content = _otherWindowsText };
                other.Show();
                other.Activate();
                _otherWindowsText.Focus();
            });
            WaitUntil(() => IsOtherWindowsTextFocused && !IsMainWindowActive, () => "setup: the other window did not take focus; it is on " + FocusedDescription);
        }

        public bool IsOtherWindowsTextFocused => On(() => _otherWindowsText?.IsKeyboardFocused == true);

        // -- The search boxes (#1469) -----------------------------------------

        /// <summary>Opens search with its key and types in it. A message is selected in the list then.</summary>
        public void SearchFor(string text, bool inTheCalendar)
        {
            if (inTheCalendar)
                OpenTheCalendar();
            else
            {
                // From the server, not ListTheMessages: a search looks through what the folder loaded.
                On(() => { _mail.Listed = Messages; });
                ClickFolderLabel(Inbox);
                WaitUntil(() => SelectedFolderIs(Inbox), "setup: the click did not open Inbox");
                WaitUntil(() => On(() => !_vm.IsBusy && _vm.Messages.Count == Messages.Count), "setup: Inbox did not list its messages");
                Settle();
                FocusMessageRow(Messages[1]);
                WaitUntil(() => FocusedMessage == Messages[1], () => "setup: the message did not take focus; it is on " + FocusedDescription);
            }
            Settle();
            OsInput.PressKeyWith(OsInput.VK_S, ctrl: true, shift: true);
            WaitUntil(() => On(() => Find<TextBox>(inTheCalendar ? "CalendarSearchBox" : "SearchBox").IsKeyboardFocused),
                      () => "setup: Ctrl+Shift+S did not go to the search box; focus is on " + FocusedDescription);
            Settle();
            Type(text);
            Settle();
            Assert.Equal(text, SearchTextIn(inTheCalendar));
            // Typing selects the first message found.
            if (!inTheCalendar) Assert.True(TheSelectedMessage is not null, "setup: no message is selected. " + MessageListState);
        }

        public MailMessageSummary? TheSelectedMessage => On(() => _vm.SelectedMessage);

        public string SearchTextIn(bool theCalendar) => On(() => Find<TextBox>(theCalendar ? "CalendarSearchBox" : "SearchBox").Text);

        private int _commandRuns;
        public int TimesTheCommandRan => Volatile.Read(ref _commandRuns);

        /// <summary>A command available everywhere, on this key, as the user can set in keyboard customizations.</summary>
        public void GiveACommandTheKey(System.Windows.Input.Key key, System.Windows.Input.ModifierKeys modifiers) =>
            On(() => _registry.Register(new CommandDefinition("test.key", "Test", "Test",
                execute: () => Interlocked.Increment(ref _commandRuns), defaultKey: key, defaultModifiers: modifiers)));

        public void AlsoSelect(MailMessageSummary message) => On(() => { MessageList.SelectedItems.Add(message); });

        public void FocusAHeaderField() => On(() =>
        {
            Assert.True(Find<TextBox>("FromField").Focus(), "the From field did not take focus");
        });

        // -- The keys that go to a pane, and Escape (#1555) --------------------

        /// <summary>Shows the seeded messages in a grouped view, with the groups built here (see <see cref="ShowConversations"/>).</summary>
        public void ShowGroups(ViewMode view)
        {
            if (view == ViewMode.Conversations) ShowConversations();
            else On(() =>
            {
                _vm.ViewMode = view;
                var groups = new System.Collections.ObjectModel.ObservableCollection<SenderGroup>(SenderGroupBuilder.Build(_vm.Messages.ToList()));
                if (view == ViewMode.From) _vm.SenderGroups = groups;
                else _vm.ToGroups = groups;
                _window.UpdateLayout();
            });
            Settle();
        }

        /// <summary>Focus is on a row of the grouped view on show.</summary>
        public bool IsAGroupFocused(ViewMode view) => On(() =>
            Find<TreeView>(view switch
            {
                ViewMode.From => "SenderGroupTree",
                ViewMode.To => "ToGroupTree",
                _ => "ConversationTree",
            }).IsKeyboardFocusWithin && System.Windows.Input.Keyboard.FocusedElement is TreeViewItem);

        /// <summary>
        /// Leaves the message list with its messages and no rows, as while a reload replaces them, until
        /// <see cref="MakeRowsAgain"/>. With no template it has no panel to make them in.
        /// </summary>
        public void StopMakingRows() => On(() =>
        {
            MessageList.Template = null;
            MessageList.Items.Refresh();
            _window.UpdateLayout();
            Assert.True(MessageList.Items.Count > 0 && MessageList.ItemContainerGenerator.ContainerFromIndex(0) is null, "setup: the list still has rows.");
        });

        public void MakeRowsAgain() => On(() =>
        {
            MessageList.ClearValue(Control.TemplateProperty);
            _window.UpdateLayout();
        });

        /// <summary>
        /// The page relays a key while WPF names the window as what has focus, as it can after Windows has given focus back
        /// to the page.
        /// </summary>
        public void RelayFromThePage(string key)
        {
            On(() => { System.Windows.Input.Keyboard.Focus(_window); });
            Assert.True(On(() => ReferenceEquals(System.Windows.Input.Keyboard.FocusedElement, _window)), "setup: focus is on " + FocusedDescription);
            InThePage("window.chrome.webview.postMessage('" + key + "')");
        }

        /// <summary>The name of the control with focus, such as a header field's, or null.</summary>
        public string? FocusedField => On(() => (System.Windows.Input.Keyboard.FocusedElement as FrameworkElement)?.Name);

        /// <summary>The pane the window's focus rules go by, for failure messages.</summary>
        public string FocusedPane => On(() => ((Helpers.IFocusSurface)_window).Where.ToString());

        public void FocusField(string name) => On(() =>
        {
            Assert.True(Find<TextBox>(name).Focus(), $"{name} did not take focus");
        });

        /// <summary>Every message opened from here on has two files attached. Set it before a folder is opened.</summary>
        public void AttachAFileToEveryMessage() => On(() =>
        {
            _mail.Attachments =
            [
                new AttachmentModel { FileName = "notes.txt", FileSize = 10 },
                new AttachmentModel { FileName = "plan.txt", FileSize = 20 },
            ];
        });

        public void FocusTheAttachment() => On(() =>
        {
            var list = Find<ListBox>("ReadingPaneAttachmentList");
            list.UpdateLayout();
            Assert.True(list.ItemContainerGenerator.ContainerFromIndex(0) is ListBoxItem row && row.Focus(), "the attachment did not take focus");
        });

        /// <summary>The file name of the attachment with focus, or null.</summary>
        public string? FocusedAttachment => On(() =>
            ((System.Windows.Input.Keyboard.FocusedElement as ListBoxItem)?.DataContext as AttachmentModel)?.FileName);

        public bool IsClearSearchFocused => On(() =>
            System.Windows.Input.Keyboard.FocusedElement is Button b && System.Windows.Automation.AutomationProperties.GetName(b) == "Clear search");

        public void TurnOffEveryToolbarButton() => On(() =>
        {
            foreach (var button in ((ToolBar)_window.FindName("MainToolbar")).Items.OfType<System.Windows.Controls.Primitives.ButtonBase>())
                button.IsEnabled = false;
        });

        public void OpenTheCalendar()
        {
            On(() => { _ = _vm.SelectFolderCommand.ExecuteAsync(MainViewModel.CalendarFolder); });
            WaitUntil(() => On(() => _vm.IsCalendarView && _vm.CalendarVm is not null), "setup: the calendar did not open");
            Settle();
        }

        public bool IsCalendarListFocused => On(() => Find<ListView>("CalendarList").IsKeyboardFocusWithin);

        public bool IsShowingAContactsMail => On(() => _vm.IsContactMailView);

        /// <summary>Goes to the results of an Advanced Search across the accounts.</summary>
        public void OpenSearchResults() => On(() =>
        {
            _vm.SelectedFolder = MainViewModel.CreateSearchResultsFolder("message", [.. _vm.Accounts.Select(a => a.Id)]);
        });

        public bool IsShowingSearchResults => On(() => _vm.IsSearchResultsView);

        /// <summary>Presses Down to a menu's item for a command, and Enter.</summary>
        public void ChooseOpenMenuItem(string commandId)
        {
            for (var i = 0; i < 40; i++)
            {
                if (On(() => System.Windows.Input.Keyboard.FocusedElement is MenuItem item
                             && QuickMail.Helpers.CommandShortcut.GetId(item) == commandId))
                {
                    OsInput.PressKey(OsInput.VK_RETURN);
                    return;
                }
                OsInput.PressKey(OsInput.VK_DOWN);
                Settle();
            }
            Assert.Fail("the open menu has no item for " + commandId + "; focus is on " + FocusedDescription);
        }

        /// <summary>Presses Down to the item of the open menu with this name, and Enter.</summary>
        public void ChooseOpenMenuItemNamed(string name)
        {
            GoToOpenMenuItemNamed(name);
            OsInput.PressKey(OsInput.VK_RETURN);
        }

        /// <summary>Presses Down to the item of the open menu with this name.</summary>
        public void GoToOpenMenuItemNamed(string name)
        {
            for (var i = 0; i < 40; i++)
            {
                if (On(() => System.Windows.Input.Keyboard.FocusedElement is MenuItem item
                             && System.Windows.Automation.AutomationProperties.GetName(item) == name)) return;
                OsInput.PressKey(OsInput.VK_DOWN);
                Settle();
            }
            Assert.Fail("the open menu has no item named " + name + "; focus is on " + FocusedDescription);
        }

        public void SelectNoMessage() => On(() => { MessageList.SelectedItem = null; _vm.SelectedMessage = null; });

        public string StatusText => On(() => _vm.StatusText);

        /// <summary>Opens Inbox with the seeded messages in the list.</summary>
        public void ListInbox()
        {
            ClickFolderLabel(Inbox);
            WaitUntil(() => SelectedFolderIs(Inbox), "setup: the click did not open Inbox");
            Settle();
            ListTheMessages();
            Settle();
        }

        private MenuItem MessageMenu => Find<Menu>("MainMenuBar").Items.OfType<MenuItem>().Single(m => m.Header as string == "_Message");

        private MenuItem MessageMenuItem(string commandId) =>
            MessageMenu.Items.OfType<MenuItem>().Single(m => QuickMail.Helpers.CommandShortcut.GetId(m) == commandId);

        public bool IsMessageMenuOpen => On(() => MessageMenu.IsSubmenuOpen);

        public bool IsMessageMenuWatched => On(() => _vm.IsMessageMenuWatched);

        public void OpenTheMessageMenu()
        {
            OsInput.PressAltKey(OsInput.VK_M);
            WaitUntil(() => IsMessageMenuOpen, () => "Alt+M did not open the Message menu; focus is on " + FocusedDescription);
            Settle();
        }

        public void CloseTheMenus()
        {
            for (var i = 0; i < 3 && On(() => System.Windows.Input.Keyboard.FocusedElement is MenuItem); i++)
            {
                OsInput.PressKey(OsInput.VK_ESCAPE);
                Settle();
            }
            Assert.False(IsAMenuOpen, "Escape did not close the menu");
        }

        /// <summary>What UI Automation reports for an item of the open Message menu.</summary>
        public bool IsMessageMenuItemEnabled(string commandId) => On(() =>
            System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(MessageMenuItem(commandId)).IsEnabled());

        /// <summary>The menus' background, which the theme sets in the app and nothing sets here. Without one
        /// their window is see-through, and Windows gives a click on it to the window behind.</summary>
        public void GiveTheMenusABackground() => On(() => { _window.Resources["Theme.SurfaceBackground"] = Brushes.White; });

        /// <summary>A real click on an item of the open Message menu, once WPF says the pointer is over it. The
        /// menu is a window of its own, so <see cref="Click"/>'s check of this one can't be used.</summary>
        public void ClickMessageMenuItem(string commandId)
        {
            var aim = On(() => CentreOf(MessageMenuItem(commandId)));
            RealMouse.MoveTo(aim);
            WaitUntil(() => On(() => MessageMenuItem(commandId).IsMouseOver),
                      () => $"the pointer is not over {commandId}, so no click was sent. It was aimed at {aim} and is at {RealMouse.CursorPosition}; " +
                            $"the item is now at {On(() => CentreOf(MessageMenuItem(commandId)))}, and WPF has the pointer over " +
                            On(() => DescribeChain(System.Windows.Input.Mouse.DirectlyOver as DependencyObject)));
            RealMouse.PressLeft();
            try { Delivered(); }
            finally { RealMouse.ReleaseLeft(); }
            Delivered();
        }

        /// <summary>The menu item with focus, by its command, and whether UI Automation reports it as enabled.</summary>
        public (string Id, bool Enabled)? FocusedMenuItem => On<(string, bool)?>(() =>
            System.Windows.Input.Keyboard.FocusedElement is MenuItem item
                ? (QuickMail.Helpers.CommandShortcut.GetId(item) ?? "", System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(item).IsEnabled())
                : null);

        public string TitleOf(string commandId) => On(() => _registry.FindById(commandId)!.Title);

        public List<string> MessagesOnTheClipboard => On(() => _vm.MessageClipboard.Messages.Select(m => m.MessageId).ToList());

        public List<string> FlaggedMessages => On(() => Messages.Where(m => m.IsFlagged).Select(m => m.MessageId).ToList());

        private string? _saveFolder;

        /// <summary>Sets where Save writes: a folder of this test's own, removed after it.</summary>
        public void SaveAsTextIntoAnEmptyFolder() => On(() =>
        {
            var config = _config.Load();
            config.SaveMessageFormat = "text";
            config.SaveMessageFolder = _saveFolder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "quickmail-tests-" + Guid.NewGuid().ToString("N"));
        });

        public void MoveTo(string folder) => On(() =>
        {
            _ = _window.MoveMessageToFolderAsync(new MailFolderModel { AccountId = AccountId, FullName = folder, DisplayName = folder });
        });

        /// <summary>Presses F6, or Shift+F6 to go <paramref name="back"/>, and waits for focus to arrive.</summary>
        public void PressF6To(string where, Func<bool> arrived, bool back = false)
        {
            OsInput.PressKey(OsInput.VK_F6, shift: back);
            WaitUntil(arrived, () => (back ? "Shift+F6" : "F6") + " did not go to " + where + "; focus is on " + FocusedDescription);
            Settle();
        }

        public bool IsStatusBarFocused => On(() => ((FrameworkElement)_window.FindName("MainStatusBar")).IsKeyboardFocusWithin);

        public bool IsToolbarButtonFocused(string text) => On(() => ToolbarButton(text).IsKeyboardFocused);

        public bool IsToolbarFocused => On(() => ((ToolBar)_window.FindName("MainToolbar")).IsKeyboardFocusWithin);

        /// <summary>The window has told its focus director of a menu, and not that it closed (#1555).</summary>
        public bool IsAMenuReportedOpen => On(() => _window.IsAMenuReportedOpen);

        public bool IsAMenuOpen => On(() => Find<Menu>("MainMenuBar").Items.OfType<MenuItem>().Any(m => m.IsSubmenuOpen));

        // -- The message body, a real WebView2 (#1278) -------------------------

        private Microsoft.Web.WebView2.Wpf.WebView2 Body => (Microsoft.Web.WebView2.Wpf.WebView2)_window.FindName("MessageBody");

        private readonly StubWatchService _watches = new();

        /// <summary>Shows the Watched folder, with every message listed and watched. For a window with managers.</summary>
        public void WatchEveryMessage()
        {
            On(() =>
            {
                foreach (var message in Messages) Assert.True(_watches.Watch(message.Subject));
                _vm.SelectedFolder = MainViewModel.AllWatchedFolder;
            });
            Settle();
            Assert.Equal(Messages.Count, ListedCount);
        }

        /// <summary>Shows a contact's mail, a folder of no account's and not in the folder tree.</summary>
        public void OpenAContactsMail() => On(() =>
        {
            _vm.SelectedFolder = MainViewModel.CreateContactMailVirtualFolder(
                "bob@example.com", MainViewModel.ContactMailDirection.From);
        });

        /// <summary>Opens a message by clicking it, and waits until its page has loaded and settled.</summary>
        public void OpenMessageWithItsBody(MailMessageSummary message)
        {
            var rendered = BodiesRendered;
            ClickMessageRow(message);
            WaitUntil(() => IsMessageOpen && BodiesRendered > rendered && !IsOpeningMessageBody,
                      () => $"setup: the message body did not finish loading (open {IsMessageOpen}, " +
                            $"rendered {BodiesRendered - rendered}, focus loop running {IsOpeningMessageBody})", seconds: 15);
            Settle();
        }

        /// <summary>A real click in the page, once Windows says the browser's window is under the pointer.</summary>
        public void ClickInTheMessageBody()
        {
            RealMouse.MoveTo(On(() => CentreOf(Body)));
            Delivered();
            var landed = RealMouse.CursorPosition;
            Assert.True(On(() => RealMouse.IsInsideWindow(landed, Body.Handle)),
                        $"the pointer is at {landed}, which is not in the message body. No click was sent.");
            RealMouse.PressLeft();
            try { Delivered(); }
            finally { RealMouse.ReleaseLeft(); }
            WaitUntil(() => BodyHasFocus, () => "the click did not put focus in the message body; WPF focus is on " + FocusedDescription);
            Settle();
        }

        /// <summary>Runs a script in the message's page and returns its result as JSON.</summary>
        public string InThePage(string script)
        {
            var result = On(() => Body.CoreWebView2.ExecuteScriptAsync(script));
            Assert.True(result.Wait(Patience), "the page did not answer.");
            return result.Result;
        }

        /// <summary>Starts recording what QuickMail says, from its windows and in the main window's message.</summary>
        public SpeechRecorder RecordSpeech()
        {
            var recorder = new SpeechRecorder(_dispatcher);
            // With no browser yet there is no page to say anything in.
            var watching = On(() => Body.CoreWebView2 is { } core ? recorder.WatchPageAsync(core) : Task.CompletedTask);
            Assert.True(watching.Wait(Patience), "the page could not be listened to.");
            return recorder;
        }

        /// <summary>Runs a registered command without waiting for it, for one that opens a modal window.</summary>
        public void StartCommand(string id)
        {
            var command = On(() => _registry.FindById(id));
            Assert.True(command is not null, id + " is not registered.");
            _dispatcher.BeginInvoke(command!.Execute);
        }

        /// <summary>The page has the keyboard: Windows says so, and WPF reports nothing focused.</summary>
        public bool BodyHasFocus => On(() => System.Windows.Input.Keyboard.FocusedElement is null && HostedWindowFocus.IsWithin(Body));

        /// <summary>The folder WPF would give focus back to in this window, or what it would be instead.</summary>
        public string LogicallyFocusedFolder => On(() =>
            System.Windows.Input.FocusManager.GetFocusedElement(_window) is TreeViewItem { DataContext: FolderTreeNode node }
                ? node.Label
                : System.Windows.Input.FocusManager.GetFocusedElement(_window)?.GetType().Name ?? "nothing");

        public bool HasOwnedWindow => On(() => _window.OwnedWindows.Count > 0);

        /// <summary>
        /// Records each question that needs a Yes to go ahead, and answers it. Every Trash holds mail
        /// from here on: Empty Trash says an empty one is empty, and asks nothing.
        /// </summary>
        public System.Collections.Concurrent.ConcurrentQueue<string> RecordQuestions(bool answer) => On(() =>
        {
            _mail.TrashCount = 2;
            var asked = new System.Collections.Concurrent.ConcurrentQueue<string>();
            _vm.DestructiveConfirmationRequested = (message, _) => { asked.Enqueue(message); return answer; };
            return asked;
        });

        /// <summary>Records what the OK boxes would say, in place of showing them.</summary>
        public System.Collections.Concurrent.ConcurrentQueue<string> RecordInformation() => On(() =>
        {
            var told = new System.Collections.Concurrent.ConcurrentQueue<string>();
            _vm.InformationRequested = (message, _) => told.Enqueue(message);
            return told;
        });

        public bool IsFolderMenuOpen => On(() => ((ContextMenu)_window.FindResource("FolderContextMenu")).IsOpen);

        public bool IsMainWindowActive => On(() => _window.IsActive);

        public bool IsFileMenuOpen => On(() =>
            Find<Menu>("MainMenuBar").Items.OfType<MenuItem>().First().IsSubmenuOpen);

        private int _deleteQuestionsAsked;
        private int _deleteQuestionsAnswered;
        private bool? _lastDeleteAnswer;
        private string? _lastDeleteQuestion;

        public int DeleteQuestionsAsked => Volatile.Read(ref _deleteQuestionsAsked);
        public int DeleteQuestionsAnswered => Volatile.Read(ref _deleteQuestionsAnswered);
        public bool? LastDeleteAnswer => On(() => _lastDeleteAnswer);
        public string? LastDeleteQuestion => On(() => _lastDeleteQuestion);

        /// <summary>
        /// Counts Delete Folder's questions around the window's own handler, which shows the real
        /// Win32 message box through SafeModal. The test answers it with a real key, so focus leaves
        /// the main window for the box and is handed back by Windows, as it is for the user.
        /// </summary>
        public void WatchDeleteFolderQuestions() => On(() =>
        {
            var real = _vm.DestructiveConfirmationRequested
                       ?? throw new InvalidOperationException("MainWindow set no handler for Delete Folder's question.");
            _vm.DestructiveConfirmationRequested = (message, title) =>
            {
                _lastDeleteQuestion = message;
                Interlocked.Increment(ref _deleteQuestionsAsked);
                var answer = real(message, title);
                _lastDeleteAnswer = answer;
                Interlocked.Increment(ref _deleteQuestionsAnswered);
                return answer;
            };
        });

        private int _infoBoxesShown;
        private int _infoBoxesClosed;
        private int _deleteQuestionsWhileWatchingBoxes;
        private (string Message, string Title)? _lastInfoBox;

        public int InfoBoxesShown => Volatile.Read(ref _infoBoxesShown);
        public int InfoBoxesClosed => Volatile.Read(ref _infoBoxesClosed);
        public (string Message, string Title)? LastInfoBox => On(() => _lastInfoBox);

        /// <summary>
        /// Counts the OK boxes the view model asks for (Delete Folder's refusals) around the window's
        /// own handler, which shows the real Win32 message box through SafeModal, and counts any Delete
        /// Folder question too, which a refusal must never reach.
        /// </summary>
        public void WatchInformationBoxes() => On(() =>
        {
            var real = _vm.InformationRequested
                       ?? throw new InvalidOperationException("MainWindow set no handler for the view model's OK boxes.");
            _vm.InformationRequested = (message, title) =>
            {
                _lastInfoBox = (message, title);
                Interlocked.Increment(ref _infoBoxesShown);
                real(message, title);
                Interlocked.Increment(ref _infoBoxesClosed);
            };
            _vm.DestructiveConfirmationRequested = (_, _) =>
            {
                Interlocked.Increment(ref _deleteQuestionsWhileWatchingBoxes);
                return false;
            };
        });

        public int DeleteQuestionsWhileWatchingBoxes => Volatile.Read(ref _deleteQuestionsWhileWatchingBoxes);

        /// <summary>The folder the folder tree's context menu was opened on, or what it was opened on instead.</summary>
        public string FolderMenuTarget => On(() =>
            ((ContextMenu)_window.FindResource("FolderContextMenu")).PlacementTarget is TreeViewItem { DataContext: FolderTreeNode node }
                ? node.Label
                : "something other than a folder");

        /// <summary>The account whose row in the account list has keyboard focus, or null (#1354).</summary>
        public AccountModel? FocusedAccount => On(() =>
            System.Windows.Input.Keyboard.FocusedElement is ListBoxItem { DataContext: AccountModel a } ? a : null);

        public bool IsTabStripShown => On(() => _vm.ShowTabStrip);

        public void CloseFolderMenu() => On(() => ((ContextMenu)_window.FindResource("FolderContextMenu")).IsOpen = false);

        /// <summary>The label of the tree item with keyboard focus, or what has focus instead.</summary>
        public string FocusedTreeItemLabel => On(() =>
            System.Windows.Input.Keyboard.FocusedElement is TreeViewItem { DataContext: FolderTreeNode node }
                ? node.Label
                : System.Windows.Input.Keyboard.FocusedElement?.GetType().Name ?? "nothing");

        // -- Clicking ---------------------------------------------------------

        public void ClickFolderLabel(FolderTreeNode node, int clicks = 1) =>
            Click(() => LabelOf(RowFor(node)),
                  hit => ReferenceEquals(MouseActivation.ItemFromClick<FolderTreeNode>(hit), node),
                  clicks);

        public void ClickFolderChevron(FolderTreeNode node) => Click(
            () =>
            {
                var row = RowFor(node);
                var chevron = row.Template.FindName("Expander", row) as ToggleButton;
                Assert.True(chevron is not null, "the folder row template no longer has an Expander.");
                return chevron!;
            },
            // Chrome, so the app's row lookup deliberately finds nothing here - which is the property
            // the chevron test is about. Also require it to really be the chevron and not some other
            // button, or a template change could quietly point this at the wrong thing.
            hit => MouseActivation.RowFromClick(hit) is null && Ancestors(hit).OfType<ToggleButton>().Any());

        public void ClickMessageRow(MailMessageSummary message, bool withControl = false) =>
            Click(() => RowFor(message),
                  hit => ReferenceEquals(MouseActivation.ItemFromClick<MailMessageSummary>(hit), message),
                  withControl: withControl);

        /// <summary>
        /// Moves the pointer to the centre of the element, confirms the pointer really is over that
        /// element, and only then clicks. That confirmation is what makes a real click safe to run on
        /// someone's desktop: if the pointer did not land where the test aimed - or something else is
        /// in front of it there - the test fails without ever pressing the button.
        /// </summary>
        private void Click(Func<FrameworkElement> resolve, Func<DependencyObject?, bool> hitIsRight,
                           int clicks = 1, bool withControl = false)
        {
            var (point, what) = On(() =>
            {
                var e = resolve();
                return (CentreOf(e), Describe(e));
            });

            MovePointerOnto(hitIsRight, point, what);

            if (withControl) RealMouse.HoldControl();
            try
            {
                for (var i = 0; i < clicks; i++)
                {
                    RealMouse.PressLeft();
                    try
                    {
                        // Deliberately NOT waiting between the clicks of a multi-click: Windows
                        // decides a double-click by elapsed time (GetDoubleClickTime, 500ms by
                        // default), and waiting for the window to go idle after the first one means
                        // waiting out a whole folder load. That drops the second press to
                        // ClickCount 1 on any slow enough machine, which turns this from a
                        // double-click test into a coin flip. Send the pair back to back and let the
                        // window sort them out afterwards.
                        if (i == clicks - 1) Delivered();
                    }
                    finally { RealMouse.ReleaseLeft(); }
                }
                Delivered();
            }
            finally
            {
                // A button or key left down by a failed test stays down on the machine.
                if (withControl) RealMouse.ReleaseControl();
            }
        }

        /// <summary>
        /// Moves the pointer and verifies where it actually ended up, before anyone presses a button.
        /// </summary>
        private void MovePointerOnto(Func<DependencyObject?, bool> hitIsRight, Point point, string what)
        {
            RealMouse.MoveTo(point);
            Delivered();
            var landed = RealMouse.CursorPosition;
            On(() => AssertPointerIsOver(hitIsRight, point, landed, what));
        }

        /// <summary>Presses on one message row, moves to another, and releases there.</summary>
        public void DragAcrossMessages(MailMessageSummary from, MailMessageSummary to)
        {
            var (start, what) = On(() =>
            {
                var e = RowFor(from);
                return (CentreOf(e), Describe(e));
            });
            var end = On(() => CentreOf(RowFor(to)));

            MovePointerOnto(hit => ReferenceEquals(MouseActivation.ItemFromClick<MailMessageSummary>(hit), from),
                            start, what);

            RealMouse.PressLeft();
            try
            {
                // Stepped, so the list sees the rows in between the way it does under a real drag.
                for (var step = 1; step <= 4; step++)
                {
                    RealMouse.MoveTo(new Point(
                        start.X + ((end.X - start.X) * step / 4.0),
                        start.Y + ((end.Y - start.Y) * step / 4.0)));
                    Delivered();
                }
            }
            finally
            {
                // Never leave the button down. A failed assertion between the press and the release
                // would not be a test failure any more - it would be the machine stuck mid-drag, and
                // the rest of the run wedged behind it.
                RealMouse.ReleaseLeft();
            }
            Delivered();
        }

        /// <summary>Clicks inside the folder tree but below its last row - on no row at all.</summary>
        public void ClickBelowTheFolderRows()
        {
            var point = On(() =>
            {
                var tree = FolderTree;
                var topLeft = tree.PointToScreen(new Point(0, 0));
                var bottomRight = tree.PointToScreen(new Point(tree.ActualWidth, tree.ActualHeight));
                // A third of the way across keeps it clear of the scroll bar, and off the bottom edge.
                return new Point(topLeft.X + ((bottomRight.X - topLeft.X) / 3), bottomRight.Y - 8);
            });

            // On NO row - which is the whole point of this test - and still inside the tree. Asked of
            // the app's own row lookup, the one the click handler uses.
            MovePointerOnto(hit => MouseActivation.RowFromClick(hit) is null && IsWithin(hit, FolderTree),
                            point, "the empty space below the last row");

            RealMouse.PressLeft();
            try { Delivered(); }
            finally { RealMouse.ReleaseLeft(); }
            Delivered();
        }

        /// <summary>
        /// Confirms the pointer really is over the thing the test is aiming at, before any button is
        /// pressed. Two questions, because they fail differently: Windows is asked whether OUR window
        /// is the one at that screen point (another window in front, or the window somewhere other
        /// than where it was put), and WPF is asked which visual is topmost there (a row scrolled out
        /// of view, a pane that is not the one the test thinks is showing, a scaling mismatch).
        ///
        /// <para>Deliberately not <c>Mouse.DirectlyOver</c>, which reads as empty here: this window
        /// runs on its own thread and is never activated, and WPF's mouse-over state only fills in
        /// once the window has processed mouse input of its own. Hit-testing asks the same question
        /// of the same visual tree without depending on that.</para>
        /// </summary>
        /// <summary>
        /// Everything here is asked about <paramref name="landed"/> - where the pointer REALLY is -
        /// and never about the point the test aimed at. Asking about the aim point would be circular:
        /// that coordinate came from this window's own layout, so of course the window is there and
        /// of course the row hit-tests. It would pass no matter where the pointer actually went, and
        /// the press that follows would land in another application.
        ///
        /// <para><paramref name="hitIsRight"/> is asked about the DATA the hit resolves to, not about
        /// the visual instance. Containers are recycled and re-created: the ViewModel finishing a
        /// load between resolving a row and moving onto it leaves the same row on screen with a
        /// different container object, and an instance comparison then rejects a pointer that is
        /// exactly where it should be. That is a real failure this test suite hit on CI, where the
        /// start-up load lands later than on a developer's machine.</para>
        /// </summary>
        private void AssertPointerIsOver(Func<DependencyObject?, bool> hitIsRight,
                                         Point aimedAt, Point landed, string what)
        {
            Assert.True(Math.Abs(landed.X - aimedAt.X) <= 1 && Math.Abs(landed.Y - aimedAt.Y) <= 1,
                $"the pointer was aimed at {aimedAt} for {what} but landed at {landed}. No click was " +
                "sent - it would have gone wherever the pointer really is. Screen coordinates and the " +
                "input pipeline disagree, which is what a display-scaling mismatch in the test host " +
                "looks like.");

            var expectedWindow = new WindowInteropHelper(_window).Handle;
            var actualWindow = RealMouse.TopLevelWindowAt(landed);
            Assert.True(actualWindow == expectedWindow,
                $"the pointer is at {landed} for {what}, but Windows reports another top-level window " +
                $"there (got {actualWindow:X}, expected {expectedWindow:X}). No click was sent - it " +
                "would have gone to whatever is really in front.");

            // InputHitTest, not VisualTreeHelper.HitTest: the latter is a pure geometric test over
            // the visual tree and happily returns visuals inside a COLLAPSED subtree, still carrying
            // the bounds they were last arranged with. Here that meant a hidden group tree answering
            // for the message list underneath it. InputHitTest asks the question a click asks.
            var hit = HitTestAt(landed);
            Assert.True(hit is not null && hitIsRight(hit),
                $"the pointer is at {landed} for {what}, but the element a click there would hit is " +
                $"'{DescribeChain(hit)}' ({PaneState}). No click was sent. The target is not where " +
                "layout says it is - a row scrolled out of view, or a pane other than the one " +
                "expected.");
        }

        private DependencyObject? HitTestAt(Point screenPoint) =>
            _window.InputHitTest(_window.PointFromScreen(screenPoint)) as DependencyObject;

        private static Point CentreOf(FrameworkElement element)
        {
            Assert.True(element.ActualWidth > 0 && element.ActualHeight > 0,
                        Describe(element) + " has no size, so there is nothing to click.");
            return element.PointToScreen(new Point(element.ActualWidth / 2, element.ActualHeight / 2));
        }

        private static bool IsWithin(object? candidate, DependencyObject target) =>
            Ancestors(candidate as DependencyObject).Any(node => ReferenceEquals(node, target));

        /// <summary>The element and everything above it, visual tree first.</summary>
        private static IEnumerable<DependencyObject> Ancestors(DependencyObject? node)
        {
            while (node is not null)
            {
                yield return node;
                // A Run has no visual parent - VisualTreeHelper throws on content elements - so fall
                // back to the logical tree, the same hop MouseActivation makes.
                node = node is Visual
                    ? VisualTreeHelper.GetParent(node) ?? LogicalTreeHelper.GetParent(node)
                    : LogicalTreeHelper.GetParent(node);
            }
        }

        // -- Finding rows (window thread only) --------------------------------

        private TreeView FolderTree => Find<TreeView>("FolderList");
        private ListView MessageList => Find<ListView>("MessageList");

        private TreeViewItem RowFor(FolderTreeNode node)
        {
            // A child row's container belongs to its parent row, not to the tree.
            ItemsControl parent = _vm.FolderTree!.Contains(node) ? FolderTree : RowFor(Inbox);
            parent.UpdateLayout();
            var row = parent.ItemContainerGenerator.ContainerFromItem(node) as TreeViewItem;
            Assert.True(row is not null, "no row was realized for '" + node.Label + "'.");
            row!.ApplyTemplate();
            row.UpdateLayout();
            return row;
        }

        private ListViewItem RowFor(MailMessageSummary message)
        {
            MessageList.UpdateLayout();
            var row = MessageList.ItemContainerGenerator.ContainerFromItem(message) as ListViewItem;
            Assert.True(row is not null, "no row was realized for '" + message.Subject + "'.");
            row!.ApplyTemplate();
            row.UpdateLayout();
            return row;
        }

        /// <summary>The text inside a row - what a user actually aims at, and a content element.</summary>
        private static FrameworkElement LabelOf(TreeViewItem row)
        {
            var label = Descendant<TextBlock>(row);
            Assert.True(label is not null, "the row has no text to click on.");
            return label!;
        }

        private static T? Descendant<T>(DependencyObject root) where T : DependencyObject
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                // Stop at a nested row: a parent's descendants include its children's whole
                // subtrees, and returning one of those would click the wrong row.
                if (child is TreeViewItem or ListBoxItem) continue;
                // Skip anything with no size - it cannot be clicked, and zero-height chrome would
                // otherwise be picked over the label.
                if (child is T hit && child is not FrameworkElement { ActualHeight: 0 }) return hit;
                if (Descendant<T>(child) is { } deeper) return deeper;
            }
            return null;
        }

        private T Find<T>(string name) where T : class
        {
            var found = _window.FindName(name) as T;
            Assert.True(found is not null, name + " is gone from MainWindow.xaml.");
            return found!;
        }

        // -- Fixture data -----------------------------------------------------

        private static FolderTreeNode BuildFolders()
        {
            var child = new FolderTreeNode
            {
                Label = "Projects",
                Folder = new MailFolderModel
                {
                    FullName = "INBOX/Projects", DisplayName = "Projects", AccountId = AccountId,
                },
            };
            var inbox = new FolderTreeNode
            {
                Label = "Inbox",
                IsExpanded = true,
                Folder = new MailFolderModel
                {
                    FullName = "INBOX", DisplayName = "Inbox", AccountId = AccountId,
                },
            };
            inbox.Children.Add(child);
            return inbox;
        }

        private static List<MailMessageSummary> BuildMessages() =>
        [
            .. Enumerable.Range(0, 5).Select(i => new MailMessageSummary
            {
                MessageId = (i + 1).ToString(),
                AccountId = AccountId,
                FolderName = "INBOX",
                From = "alice@example.com",
                Subject = "Message " + (i + 1),
                Date = new DateTimeOffset(2026, 8, 20, 10, i, 0, TimeSpan.Zero),
            }),
        ];

        /// <summary>
        /// The hit visual plus its named ancestors. A bare type name ("ScrollViewer") does not say
        /// which control it belongs to, and that is exactly the question when the wrong pane is in
        /// front.
        /// </summary>
        private static string DescribeChain(DependencyObject? hit)
        {
            var parts = new List<string> { Describe(hit) };
            var node = hit;
            for (var i = 0; i < 12 && node is not null; i++)
            {
                node = node is Visual
                    ? VisualTreeHelper.GetParent(node) ?? LogicalTreeHelper.GetParent(node)
                    : LogicalTreeHelper.GetParent(node);
                if (node is FrameworkElement { Name.Length: > 0 } named)
                    parts.Add(named.GetType().Name + " '" + named.Name + "'");
            }
            return string.Join(" in ", parts);
        }

        private static string Describe(object? element) => element switch
        {
            null => "nothing",
            FrameworkElement { Name.Length: > 0 } named => named.GetType().Name + " '" + named.Name + "'",
            _ => element.GetType().Name,
        };
    }

    /// <summary>
    /// An account service that already has one account, so start-up does not put its modal Account
    /// Manager over the window under test.
    /// </summary>
    private sealed class OneAccountService(AccountModel account) : IAccountService
    {
        public List<AccountModel> LoadAccounts() => [account];
        public void SaveAccounts(List<AccountModel> accounts) { }
        public void SetDefaultAccount(Guid accountId) { }
    }

    /// <summary>
    /// Counts folder loads, which is how these tests tell one activation from two - and "the click
    /// opened it" from "it was already open".
    /// </summary>
    internal sealed class CountingStore : StubLocalStoreService
    {
        private int _folderLoads;

        /// <summary>Read from the test thread while the window's thread writes it.</summary>
        public int FolderLoads => Volatile.Read(ref _folderLoads);

        public override Task<List<MailMessageSummary>> LoadFolderSummariesAsync(
            Guid accountId, string folderName, int? limit = null)
        {
            Interlocked.Increment(ref _folderLoads);
            return base.LoadFolderSummariesAsync(accountId, folderName, limit);
        }
    }
}

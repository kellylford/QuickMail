using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using QuickMail.Models;
using Xunit;
using static QuickMail.Tests.MainWindowPaneKeyInputTests;
using static QuickMail.Tests.MessageReturnInputTests;
using AppUnderMouse = QuickMail.Tests.MouseClickInputTests.AppUnderMouse;

namespace QuickMail.Tests;

/// <summary>
/// The windows QuickMail opens over the main one, and the commands that go to one place in a pane (#1555), with real keys.
/// Each window is opened from a control, the user goes to another pane, and the window closes. Windows gives activation
/// back by itself and WPF gives focus back to that other pane, so only the way back noted at the start ends on the control.
/// </summary>
[Collection("WpfTests")]
public class WindowReturnInputTests
{
    private const string TheFolderTree = "the folder tree";

    /// <param name="opens">A command, or the main window's method for a window with none.</param>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("view.rowFields")]
    [InlineData("theme.manager.open")]
    [InlineData("help.reportBug")]
    [InlineData("help.soundTutorial")]
    [InlineData("mail.rules")]
    [InlineData("mail.watchManager")]
    [InlineData("mail.advancedSearch")]
    [InlineData("ShowConnectionDiagnosticsWindow")]
    [InlineData("OpenExportSettings")]
    [InlineData("ShowSettingsImportResult")]
    public void AWindowGoesBackToTheControlItWasOpenedFrom(string opens) => MouseClickInputTests.Run(app =>
    {
        app.HaveImportedSettings();
        OpenOne(app, MessageOpenMode.ReadingPane);
        app.FocusField("ToField");
        app.Settle();
        if (opens.Contains('.')) app.StartCommand(opens);
        else app.StartWindow(opens);
        app.WaitUntil(() => !app.IsMainWindowActive, opens + " opened no window");
        app.Settle();

        GoElsewhereAndLeave(app, '2', TheFolderTree, () => app.IsIn(TheFolderTree));

        app.WaitUntil(() => app.FocusedField == "ToField", () => "focus is not on the field; it is on " + app.FocusedDescription);
        app.Settle();
        Assert.Equal("ToField", app.FocusedField);
    }, withManagers: true);

    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("calendar.goToDate")]
    [InlineData("calendar.newEvent")]
    public void ACalendarWindowGoesBackToTheControlItWasOpenedFrom(string command) => MouseClickInputTests.Run(app =>
    {
        app.SearchFor("a", inTheCalendar: true);
        app.StartCommand(command);
        app.WaitUntil(() => !app.IsMainWindowActive, command + " opened no window");
        app.Settle();

        GoElsewhereAndLeave(app, '2', TheFolderTree, () => app.IsIn(TheFolderTree));

        app.WaitUntil(() => app.FocusedField == "CalendarSearchBox", () => "focus is not in the box; it is on " + app.FocusedDescription);
        app.Settle();
        Assert.Equal("CalendarSearchBox", app.FocusedField);
    }, withCalendar: true);

    /// <summary>The folder, and not only its tree. The window reports focus there only once it is.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void RenameFolderGoesBackToTheFolder() => MouseClickInputTests.Run(app =>
    {
        GoToTheSubfolder(app);
        app.StartCommand("folder.rename");
        app.WaitUntil(() => !app.IsMainWindowActive, "Rename Folder did not open");
        app.Settle();

        GoElsewhereAndLeave(app, '3', "the list", () => app.FocusedMessage is not null);

        app.WaitUntil(() => app.IsIn(TheFolderTree), () => "focus is not in the folder tree; it is on " + app.FocusedDescription);
        app.Settle();
        Assert.Equal(("Folders", "Projects"), (app.FocusedPane, app.TreeSelection));
        // From the row and not from the tree itself, where Up does nothing.
        OsInput.PressKey(OsInput.VK_UP);
        app.WaitUntil(() => app.TreeSelection == "Inbox", () => "Up went to " + app.TreeSelection);
    });

    /// <summary>Going to the date is what the command does. Leaving it with Escape goes back.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void GoToDateGoesToTheCalendarsList() => MouseClickInputTests.Run(app =>
    {
        app.OpenTheCalendar();
        app.FocusFolder(app.Inbox);
        app.Settle();
        app.StartCommand("calendar.goToDate");
        app.WaitUntil(() => !app.IsMainWindowActive, "Go to Date did not open");
        app.Settle();

        OsInput.PressKey(OsInput.VK_RETURN);

        app.WaitUntil(() => app.IsMainWindowActive && app.IsCalendarListFocused, () => "focus is not in the calendar's list; it is on " + app.FocusedDescription);
        app.Settle();
        Assert.True(app.IsCalendarListFocused, "focus left the calendar's list for " + app.FocusedDescription);
    }, withCalendar: true);

    /// <summary>A message that fills a tab covers the search box, so typing went into a box that was not on show.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void SearchFromAMessagesTabGoesToTheBoxAndDownToTheResults() => MouseClickInputTests.Run(app =>
    {
        OpenOne(app, MessageOpenMode.Tab);
        app.WaitUntil(() => app.BodyHasFocus, () => "setup: focus is not in the message; it is on " + app.FocusedDescription);
        app.Settle();

        app.StartCommand("view.search");
        app.WaitUntil(() => app.FocusedField == "SearchBox", () => "focus is not in the search box; it is on " + app.FocusedDescription);
        app.Settle();
        Assert.Equal("Search", app.FocusedPane);
        OsInput.PressKey(OsInput.VK_DOWN);

        app.WaitUntil(() => app.FocusedMessage is not null, () => "Down did not go to the list; focus is on " + app.FocusedDescription);
    });

    /// <summary>The server is slow to delete a folder, and the user has gone on to the list.</summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ASlowFolderDeleteLeavesSomeoneWhoHasGoneOnWhereTheyAre() => MouseClickInputTests.Run(app =>
    {
        GoToTheSubfolder(app);
        var asked = app.RecordQuestions(answer: true);
        var deleting = app.Mail.HoldFolderDelete = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        OsInput.PressKey(OsInput.VK_DELETE);
        app.WaitUntil(() => !asked.IsEmpty, "setup: Delete asked nothing");
        app.Settle();
        PressCtrlTo(app, '3', "the list", () => app.FocusedMessage is not null);

        deleting.SetResult();
        app.Settle();

        Assert.True(app.FocusedMessage is not null, "focus left the list for " + app.FocusedDescription);
    });

    /// <summary>
    /// For the windows no test here can open: the import preview comes after a Windows file dialog, and the admin consent
    /// window loads a sign-in page from the internet. Every window shown over the main one notes the way back.
    /// </summary>
    [Fact]
    public void EveryWindowShownOverTheMainOneNotesTheWayBack()
    {
        foreach (var file in new[] { "MainWindow.xaml.cs", "MainWindow.SettingsTransfer.cs", "MainWindow.Focus.cs" })
        {
            var code = File.ReadAllText(Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail", "Views", file));
            foreach (Match opened in Regex.Matches(code, @"(?:var |Window |\s)(\w+) = new \w+Window\(.*Owner = this"))
            {
                var name = opened.Groups[1].Value;
                var method = code[opened.Index..code.IndexOf("\n    }", opened.Index, StringComparison.Ordinal)];
                if (!method.Contains(name + ".Show()", StringComparison.Ordinal)) continue;   // modal, or a message window
                Assert.True(method.Contains("ReturnWhenClosed(" + name, StringComparison.Ordinal),
                            $"{file} shows {name} over the main window without ReturnWhenClosed: {opened.Value.Trim()}");
            }
        }
    }

    // ── Steps shared by the tests ───────────────────────────────────────────

    /// <summary>By the arrow key: arriving in the tree from the list goes to the open folder, which is Inbox.</summary>
    private static void GoToTheSubfolder(AppUnderMouse app)
    {
        app.ListInbox();
        app.FocusFolder(app.Inbox);
        app.Settle();
        OsInput.PressKey(OsInput.VK_DOWN);
        app.WaitUntil(() => app.FocusedTreeItemLabel == "Projects", () => "setup: focus is on " + app.FocusedDescription);
        app.Settle();
    }

    /// <summary>Goes to another pane of the main window with the window still open, back to the window, and leaves it with Escape.</summary>
    private static void GoElsewhereAndLeave(AppUnderMouse app, char key, string where, Func<bool> isThere)
    {
        app.ActivateTheMainWindow();
        app.WaitUntil(() => app.IsMainWindowActive, "setup: the main window did not get activation back");
        app.Settle();
        PressCtrlTo(app, key, where, isThere);
        app.ActivateTheWindowOverThisOne();
        app.WaitUntil(() => !app.IsMainWindowActive, "setup: the window did not get activation back");
        app.Settle();

        for (var i = 0; i < 3 && !app.IsMainWindowActive; i++)
        {
            OsInput.PressKey(OsInput.VK_ESCAPE);
            app.Settle();
        }
        app.WaitUntil(() => app.IsMainWindowActive, "Escape did not go back to the main window");
    }
}

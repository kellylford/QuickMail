using QuickMail.Models;
using Xunit;
using AppUnderMouse = QuickMail.Tests.MouseClickInputTests.AppUnderMouse;

namespace QuickMail.Tests;

/// <summary>
/// Coming back to the message being read, from another window or from one QuickMail opened (#1408, #1175). Focus in
/// the page is not enough: a screen reader stays silent unless the page reports it, so these listen for the page's
/// own focus events. What NVDA and JAWS say was checked in a VM.
/// </summary>
[Collection("WpfTests")]
public class MessageReturnInputTests
{
    /// <summary>Adds text and two links to the page, and starts noting what takes focus in it.</summary>
    internal const string Prepare =
        "document.body.innerHTML=\"<p>First.</p><p><a href='https://example.com/1'>One</a> <a href='https://example.com/2'>Two</a></p>\";" +
        "document.body.tabIndex=0;document.body.focus();window.seen=[];" +
        "document.addEventListener('focus',e=>seen.push(e.target.tagName),true);";

    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ComingBackFromAnotherWindowThePageReportsItsFocusOnce()
    {
        Run(app =>
        {
            app.SwitchToAnotherWindowAndBack();

            CheckBackInTheMessage(app);
        });
    }

    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ComingBackToALinkTabGoesOnFromIt()
    {
        Run(app =>
        {
            app.InThePage("document.querySelector('a').focus();window.seen=[];");
            app.SwitchToAnotherWindowAndBack();

            app.WaitUntil(() => app.BodyHasFocus, () => "focus is not in the message; it is on " + app.FocusedDescription);
            app.Settle();
            Assert.Equal("\"One\"", app.InThePage("document.activeElement.textContent"));
            Assert.Equal("0", app.InThePage("seen.filter(t=>t!=='A').length"));
            OsInput.PressKey(OsInput.VK_TAB);
            app.WaitUntil(() => app.InThePage("document.activeElement.textContent") == "\"Two\"",
                          () => "Tab went to " + app.InThePage("document.activeElement.textContent"));
        });
    }

    /// <summary>Focus must end on the whole message: on its first line, Ctrl+A could be cut short.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("<p>First.</p><p>Second.</p>")]
    [InlineData("<p><a href='https://example.com/'>View in browser</a></p><p>Second.</p>")]
    [InlineData("<p tabindex='0'>First.</p><p>Second.</p>")]
    public void LeavingAMenuFocusEndsOnTheWholeMessage(string html)
    {
        Run(app =>
        {
            app.InThePage("document.body.innerHTML=\"" + html + "\";document.body.focus();window.seen=[];");
            OsInput.PressAltKey('M');
            app.WaitUntil(() => !app.BodyHasFocus, () => "setup: Alt+M left focus in the message; it is on " + app.FocusedDescription);
            app.Settle();
            for (var i = 0; i < 3 && !app.BodyHasFocus; i++)
            {
                OsInput.PressKey(OsInput.VK_ESCAPE);
                app.Settle();
            }

            app.WaitUntil(() => app.BodyHasFocus, () => "focus is not in the message; it is on " + app.FocusedDescription);
            app.WaitUntil(() => app.InThePage("seen.length>0&&document.activeElement===document.body") == "true",
                          () => "the page reported " + app.InThePage("seen.join()") + " and focus is on " +
                                app.InThePage("document.activeElement.tagName"));
        });
    }

    /// <summary>Each of these gave focus to the message list, with the message still open.</summary>
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("mail.createRuleFromMessage")]
    [InlineData("mail.rules")]
    [InlineData("mail.watchManager")]
    [InlineData("view.rowFields")]
    [InlineData("mail.pickFlag")]
    [InlineData("mail.openFlagManager")]
    [InlineData("theme.manager.open")]
    [InlineData("help.reportBug")]
    [InlineData("help.soundTutorial")]
    public void ClosingAWindowOpenedFromTheMessageGoesBackToIt(string command)
    {
        Run(app =>
        {
            OpenAndClose(app, command);

            CheckBackInTheMessage(app);
        });
    }

    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("mail.createRuleFromMessage")]
    [InlineData("mail.rules")]
    [InlineData("mail.watchManager")]
    [InlineData("view.rowFields")]
    [InlineData("mail.pickFlag")]
    [InlineData("mail.openFlagManager")]
    [InlineData("theme.manager.open")]
    [InlineData("help.reportBug")]
    [InlineData("help.soundTutorial")]
    public void ClosingAWindowOpenedFromTheListGoesBackToTheList(string command)
    {
        Run(app =>
        {
            // To another row by key, which selects it, as coming back goes to the selected row.
            app.FocusMessageRow(app.Messages[1]);
            OsInput.PressKey(OsInput.VK_DOWN);
            app.WaitUntil(() => app.FocusedMessage is { } at && at != app.Messages[1] && app.SelectedMessages.Contains(at),
                          () => "setup: Down did not select a row; focus is on " + app.FocusedDescription);
            app.Settle();
            var row = app.FocusedMessage;

            OpenAndClose(app, command);

            app.WaitUntil(() => app.FocusedMessage == row,
                          () => "focus is not on the row; it is on " + app.FocusedDescription);
            app.Settle();
            Assert.Equal(row, app.FocusedMessage);
        });
    }

    private static void OpenAndClose(AppUnderMouse app, string command)
    {
        app.StartCommand(command);
        app.WaitUntil(() => !app.IsMainWindowActive, command + " opened no window");
        app.Settle();
        // The rules window has its editor over it. Escape in the main window would close the message.
        for (var i = 0; i < 4 && !app.IsMainWindowActive; i++)
        {
            OsInput.PressKey(OsInput.VK_ESCAPE);
            app.Settle();
        }
        app.WaitUntil(() => app.IsMainWindowActive, "Escape did not close the window " + command + " opened");
    }

    internal static void CheckBackInTheMessage(AppUnderMouse app)
    {
        app.WaitUntil(() => app.BodyHasFocus, () => "focus is not in the message; it is on " + app.FocusedDescription);
        // Through the first text once: twice would be read twice.
        app.WaitUntil(() => app.InThePage("seen.slice(-2).join()") == "\"P,BODY\"",
                      () => "the page reported " + app.InThePage("seen.join()"));
        app.Settle();
        Assert.Equal("1", app.InThePage("seen.filter(t=>t==='P').length"));
        Assert.True(app.BodyHasFocus, "focus left the message; it is on " + app.FocusedDescription);
    }

    private static void Run(Action<AppUnderMouse> test) => MouseClickInputTests.Run(app =>
    {
        app.ClickFolderLabel(app.Inbox);
        app.WaitUntil(() => app.SelectedFolderIs(app.Inbox), "setup: the click did not open Inbox");
        app.Settle();
        app.ListTheMessages();
        app.Settle();
        app.OpenMessageWithItsBody(app.Messages[0]);
        app.InThePage(Prepare);
        app.WaitUntil(() => app.BodyHasFocus, () => "setup: focus is not in the message; it is on " + app.FocusedDescription);
        test(app);
    }, withManagers: true);
}

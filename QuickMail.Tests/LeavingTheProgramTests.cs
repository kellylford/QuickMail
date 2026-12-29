using System;
using System.Reflection;
using System.Windows;
using QuickMail.Helpers;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Leaving for another program ends a message's claim on focus, and only the application says that has happened (#1555).
/// The input tests run the window on a thread of its own, where it can't listen to the application, and stand in for it.
/// So the listening itself is tested here, on the application's thread, with a window that is never shown.
/// </summary>
[Collection("WpfTests")]
public class LeavingTheProgramTests
{
    [StaFact]
    public void TheApplicationSaysWhenTheUserLeavesQuickMailUntilTheWindowCloses()
    {
        WpfTestHost.EnsureStyles("AccessibleStyles", "ThemedControls");
        Application.Current.Dispatcher.Invoke(() =>
        {
            var window = BuildMainWindow();
            var director = (FocusDirector)typeof(MainWindow)
                .GetField("_focus", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            try
            {
                // It waits, as no page is on its way.
                var open = director.Request(Pane.Body, FocusRequestKind.Move, "open", FocusWait.Render);
                Assert.True(director.IsStillWanted(open));

                TheUserLeavesQuickMail();

                Assert.False(director.IsStillWanted(open));
            }
            finally { window.Close(); }

            var late = director.Request(Pane.Body, FocusRequestKind.Move, "open", FocusWait.Render);
            TheUserLeavesQuickMail();
            Assert.True(director.IsStillWanted(late), "the closed window still listens to the application.");
        });
    }

    /// <summary>
    /// The user can come back to a message window, which the main window can't tell by its own events. What it holds until
    /// then would not be said.
    /// </summary>
    [StaFact]
    public void TheApplicationSaysWhenTheUserIsBackInAnyWindow()
    {
        WpfTestHost.EnsureStyles("AccessibleStyles", "ThemedControls");
        Application.Current.Dispatcher.Invoke(() =>
        {
            var window = BuildMainWindow();
            bool IsAway() => (bool)typeof(MainWindow)
                .GetField("_isInAnotherProgram", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            try
            {
                TheUserLeavesQuickMail();
                Assert.True(IsAway());

                TheUserIsBack();
                Assert.False(IsAway());

                TheUserLeavesQuickMail();
            }
            finally { window.Close(); }

            TheUserIsBack();
            Assert.True(IsAway(), "the closed window still listens to the application.");
        });
    }

    /// <summary>What the application does when its own hidden window is told that another program is active.</summary>
    private static void TheUserLeavesQuickMail() => Raise("OnDeactivated");

    /// <summary>The same, when one of QuickMail's windows is active again.</summary>
    private static void TheUserIsBack() => Raise("OnActivated");

    private static void Raise(string method) =>
        typeof(Application).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(Application.Current, [EventArgs.Empty]);

    private static MainWindow BuildMainWindow()
    {
        var imap     = new StubImapMailService();
        var accounts = new StubAccountService();
        var creds    = new StubCredentialService();
        var store    = new StubLocalStoreService();
        var config   = new StubConfigService();
        var registry = new StubCommandRegistry();
        var vm = new MainViewModel(imap, accounts, creds, store, new StubOAuthService(),
            new StubSyncService(), config, registry, new StubViewService(), new StubRuleService(),
            new StubSmtpService());
        return new MainWindow(vm, new StubSmtpService(), accounts, creds, imap,
            new StubOAuthService(), registry, new StubContactService(), config, store,
            new StubViewService(), new StubRuleService(), new StubTemplateService(),
            new StubFeatureGate());
    }
}

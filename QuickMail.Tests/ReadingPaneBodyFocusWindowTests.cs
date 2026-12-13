using System.Reflection;
using System.Windows;
using System.Windows.Input;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// #1244 over a real MainWindow: the WebView2 raises GotFocus on itself when its browser takes focus, which
/// is the only sign there is when Tab from the Date field enters the body (WPF tabs into a hosted window
/// without giving its host keyboard focus). The window has to record it as the body having focus, or
/// Shift+F10 on that link moves focus to the message list.
/// </summary>
// Loads a real MainWindow, so it belongs in the collection that serializes window-loading tests (#590).
[Collection("WpfTests")]
public class ReadingPaneBodyFocusWindowTests
{
    [StaFact]
    public void TheBrowserTakingFocusMarksTheMessageBodyAsFocused()
    {
        WpfTestHost.EnsureStyles("AccessibleStyles", "ThemedControls");

        var imap     = new StubImapMailService();
        var accounts = new StubAccountService();
        var creds    = new StubCredentialService();
        var store    = new StubLocalStoreService();
        var config   = new StubConfigService();
        var registry = new StubCommandRegistry();

        var vm = new MainViewModel(imap, accounts, creds, store, new StubOAuthService(),
            new StubSyncService(), config, registry, new StubViewService(), new StubRuleService(),
            new StubSmtpService());

        var window = new MainWindow(vm, new StubSmtpService(), accounts, creds, imap,
            new StubOAuthService(), registry, new StubContactService(), config, store,
            new StubViewService(), new StubRuleService(), new StubTemplateService(),
            new StubFeatureGate());
        try
        {
            // The flag is recorded against what WPF reports focused; a window never shown has nothing,
            // which is what WPF reports while the browser holds focus.
            Assert.SkipWhen(Keyboard.FocusedElement is not null,
                "Another element holds WPF keyboard focus on this thread.");

            var body = window.FindName("MessageBody") as UIElement;
            Assert.NotNull(body);
            var flag = typeof(MainWindow).GetField("_messageBodyHasFocus", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(flag);
            Assert.False((bool)flag!.GetValue(window)!);

            // What WebView2Base.CoreWebView2Controller_GotFocus raises.
            body!.RaiseEvent(new RoutedEventArgs(UIElement.GotFocusEvent));

            Assert.True((bool)flag.GetValue(window)!);
        }
        finally
        {
            window.Close();
        }
    }
}

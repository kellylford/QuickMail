using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The main window's Tab order, walked for real.
///
/// <para>The panes are MainWindow's own, with its key handlers, view model and styles, but shown in a
/// plain window: showing MainWindow itself runs its start-up, which loads mail and can open dialogs.
/// Each Tab goes to the focused control's PreviewKeyDown first and moves focus only if nothing handled
/// it, as WPF does, so a handler that takes Tab somewhere else shows up in the walk.</para>
/// </summary>
[Collection("WpfTests")]
public class MainWindowTabRingTests
{
    [StaFact]
    public void AfterTheFirstAccountIsAddedTabReachesTheEmptyMessageList()
    {
        using var app = new PanesInAWindow();

        // A new profile: the window is up, then the account arrives. No folder is open yet, so the
        // message list has nothing in it (#1455).
        app.AddAccount();
        Assert.Empty(app.Vm.Messages);
        app.StartAtTheAccount();
        Assert.Equal(["FolderList", "MessageList", "AccountList"], app.TabAllTheWayRound());

        // With mail in it, still one stop.
        app.AddMessages(2);
        app.StartAtTheAccount();
        Assert.Equal(["FolderList", "MessageList", "AccountList"], app.TabAllTheWayRound());
    }

    /// <summary>
    /// #1448: Tab from the mail search box went to the results, which come before the box in the order,
    /// so it looped results, Clear search, search box and never reached the accounts or the folders.
    /// </summary>
    [StaFact]
    public void WithAMailSearchOpenTabGoesThroughEveryPane()
    {
        using var app = new PanesInAWindow();
        app.AddAccount();
        app.AddMessages(2);
        app.OpenSearch();

        app.StartAtTheSearchBox();
        Assert.Equal(["AccountList", "FolderList", "MessageList", "Clear search", "SearchBox"], app.TabAllTheWayRound());

        // And the reverse, as far as WPF does it: the account list's Shift+Tab goes to the window's last
        // stop, which is the search box, and from there back to the results. (The window sends Shift+Tab
        // from the results to the folder tree by hand; ReadingPaneTabOrderTests holds that.)
        Assert.Equal(["SearchBox", "Clear search", "MessageList"], app.LastStopAndTheTwoBefore());
        // Down from the box asks the focus director, which does nothing in a window that is not active, as this one is not.
        // MainWindowPaneKeyInputTests presses it in the real window.
    }

    /// <summary>Hosts MainWindow's content in a window that runs none of MainWindow's start-up.</summary>
    private sealed class PanesInAWindow : IDisposable
    {
        private readonly MainWindow _main;
        private readonly Window _host;

        public MainViewModel Vm { get; }

        public PanesInAWindow()
        {
            WpfTestHost.EnsureStyles("AccessibleStyles", "ThemedControls");

            var imap     = new StubImapMailService();
            var accounts = new StubAccountService();
            var creds    = new StubCredentialService();
            var store    = new StubLocalStoreService();
            var config   = new StubConfigService();
            var registry = new StubCommandRegistry();

            Vm = new MainViewModel(imap, accounts, creds, store, new StubOAuthService(),
                new StubSyncService(), config, registry, new StubViewService(), new StubRuleService(),
                new StubSmtpService(), rowLayoutService: new StubRowLayoutService());
            _main = new MainWindow(Vm, new StubSmtpService(), accounts, creds, imap,
                new StubOAuthService(), registry, new StubContactService(), config, store,
                new StubViewService(), new StubRuleService(), new StubTemplateService(),
                new StubFeatureGate());

            _host = new Window
            {
                WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false,
                Width = 1000, Height = 700, DataContext = Vm,
            };
            NameScope.SetNameScope(_host, NameScope.GetNameScope(_main));
            CommandShortcut.SetRegistry(_host, CommandShortcut.GetRegistry(_main));
            var panes = (UIElement)_main.Content;
            _main.Content = null;
            _host.Content = panes;
            _host.Show();
            Settle();
        }

        public T Named<T>(string name) where T : class
        {
            var element = _main.FindName(name) as T;
            Assert.NotNull(element);
            return element!;
        }

        public void AddAccount()
        {
            Vm.Accounts.Add(new AccountModel { Id = Guid.NewGuid(), AccountName = "Work", Username = "work@example.com" });
            Settle();
        }

        public void AddMessages(int count)
        {
            for (var i = 1; i <= count; i++)
                Vm.Messages.Add(new MailMessageSummary
                {
                    From = "Chris Lee", To = "Work", Subject = $"Message {i}", Preview = "Hello",
                    MessageId = $"<{i}@example.com>", Date = DateTimeOffset.Now,
                });
            Settle();
        }

        public void StartAtTheAccount()
        {
            var row = Named<ListBox>("AccountList").ItemContainerGenerator.ContainerFromIndex(0) as FrameworkElement;
            Assert.NotNull(row);
            TabOrderWalker.StartAt(_host, row!, "the account");
        }

        public void OpenSearch()
        {
            Vm.IsSearchActive = true;
            Settle();
        }

        public void StartAtTheSearchBox() =>
            TabOrderWalker.StartAt(_host, Named<TextBox>("SearchBox"), "SearchBox");

        public string FocusedStop =>
            FocusManager.GetFocusedElement(_host) is FrameworkElement now ? TabOrderWalker.Describe(now) : "nothing";

        public List<string> LastStopAndTheTwoBefore()
        {
            _host.MoveFocus(new TraversalRequest(FocusNavigationDirection.Last));
            Settle();
            var stops = new List<string> { FocusedStop };
            for (var i = 0; i < 2; i++)
            {
                ((UIElement)FocusManager.GetFocusedElement(_host)).MoveFocus(new TraversalRequest(FocusNavigationDirection.Previous));
                Settle();
                stops.Add(FocusedStop);
            }
            return stops;
        }

        /// <summary>Presses Tab until a stop comes round again, naming each stop reached.</summary>
        public List<string> TabAllTheWayRound()
        {
            var stops = new List<string>();
            var seen = new HashSet<IInputElement>();
            for (var i = 0; i < 40; i++)
            {
                Press(Key.Tab);
                if (FocusManager.GetFocusedElement(_host) is not FrameworkElement now || !seen.Add(now)) break;
                stops.Add(TabOrderWalker.Describe(now));
            }
            return stops;
        }

        /// <summary>The key goes to the focused control's handlers; Tab then moves focus if none took it.</summary>
        public void Press(Key key)
        {
            var focused = FocusManager.GetFocusedElement(_host) as UIElement;
            Assert.NotNull(focused);
            var source = PresentationSource.FromVisual(focused!);
            Assert.NotNull(source);
            var press = new KeyEventArgs(Keyboard.PrimaryDevice, source!, Environment.TickCount, key)
            {
                RoutedEvent = Keyboard.PreviewKeyDownEvent,
            };
            focused!.RaiseEvent(press);
            if (key == Key.Tab && !press.Handled) focused.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            Settle();
        }

        private void Settle()
        {
            _host.UpdateLayout();
            TabOrderWalker.Drain();
        }

        public void Dispose()
        {
            _host.Close();
            _main.Close();
            Keyboard.ClearFocus();
            TabOrderWalker.Drain();
        }
    }
}

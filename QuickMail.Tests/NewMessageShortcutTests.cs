using System;
using System.Linq;
using System.Reflection;
using System.Windows.Controls;
using System.Windows.Input;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Issue #1350: Ctrl+N did nothing in a message window or a new message window. It now opens another
/// new message there, as in the main window and Outlook, from the account the main window would choose
/// for the folder the message came from.
/// </summary>
public class NewMessageShortcutTests
{
    private static readonly AccountModel Home = new() { Id = Guid.NewGuid(), AccountName = "Home" };
    private static readonly AccountModel Work = new() { Id = Guid.NewGuid(), AccountName = "Work" };

    [Fact]
    public void TheDefaultAccountAlwaysSends()
    {
        var def = new AccountModel { Id = Guid.NewGuid(), AccountName = "Default", IsDefault = true };
        Assert.Same(def, MainViewModel.NewMessageAccount([Home, def, Work], Work.Id, Home));
    }

    [Fact]
    public void WithNoDefaultTheMessagesAccountSends()
    {
        Assert.Same(Work, MainViewModel.NewMessageAccount([Home, Work], Work.Id, Home));
    }

    [Fact]
    public void AnOpenedFileInNoAccountFallsBackToTheSelectedAccount()
    {
        Assert.Same(Work, MainViewModel.NewMessageAccount([Home, Work], OpenedMessageService.AccountId, Work));
    }

    [Fact]
    public void WithNothingElseTheFirstAccountSends()
    {
        Assert.Same(Home, MainViewModel.NewMessageAccount([Home, Work], null, null));
        Assert.Null(MainViewModel.NewMessageAccount([], null, null));
    }

    [Fact]
    public void TheMessageWindowsNewMessageMirrorsTheMainWindows()
    {
        // A key reassigned to New Message in Settings carries over to the message window.
        Assert.Equal("mail.new", MessageWindow.MainCommandIds["message.newMessage"]);
    }

    [StaFact]
    public void CtrlNInAMessageWindowStartsANewMessage()
    {
        var started = 0;
        var win = new MessageWindow(new MessageWindowViewModel { NewMessageAction = () => started++ },
            new StubImapMailService(), new StubLocalStoreService());
        try
        {
            var registry = (CommandRegistry)typeof(MessageWindow)
                .GetField("_localRegistry", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(win)!;
            var command = registry.FindByGesture(Key.N, ModifierKeys.Control);
            Assert.Equal("message.newMessage", command?.Id);
            Assert.Equal("New Message", command?.Title);   // and so in the window's Command Palette

            command!.Execute();
            Assert.Equal(1, started);

            var menu = win.FindName("MainMenuBar") as Menu;
            Assert.NotNull(menu);
            var item = menu.Items.OfType<MenuItem>().SelectMany(m => m.Items.OfType<MenuItem>())
                .SingleOrDefault(i => (string)i.Header == "_New Message");
            Assert.NotNull(item);
            Assert.Equal("Ctrl+N", item.InputGestureText);
        }
        finally
        {
            win.Close();   // constructed windows join Application.Current.Windows (#252)
        }
    }

    [StaFact]
    public void CtrlNInANewMessageWindowStartsAnotherFromItsSendingAccount()
    {
        Guid? from = null;
        var calls = 0;
        var vm = new ComposeViewModel(new StubSmtpService(), new StubAccountService(), new StubCredentialService(),
            new StubImapMailService(), new StubTemplateService())
        {
            NewMessageAction = id => { calls++; from = id; },
        };
        vm.SenderAccount = Work;
        var win = new ComposeWindow(vm, new StubContactService(), new StubTemplateService(), new StubConfigService());
        try
        {
            var registry = (CommandRegistry)typeof(ComposeWindow)
                .GetField("_registry", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(win)!;
            var command = registry.FindByGesture(Key.N, ModifierKeys.Control);
            Assert.Equal("compose.newMessage", command?.Id);
            Assert.Equal("New Message", command?.Title);

            command!.Execute();
            Assert.Equal((1, Work.Id), (calls, from));
        }
        finally
        {
            win.ConfirmSaveOnClose = null;
            win.Close();
        }
    }
}

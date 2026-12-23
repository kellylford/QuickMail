using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// #1454: the usual way through Add Account. Tab from the address lands in Password and starts the
/// settings lookup, which can find a provider that signs in on its own page. The box used to vanish with
/// focus in it. It stays until focus leaves it, and nothing typed in it is kept.
/// </summary>
[Collection("WpfTests")]
public class AddAccountPasswordLookupTests
{
    [StaTheory]
    [InlineData(ProviderCatalog.MicrosoftId, true)]
    [InlineData(ProviderCatalog.MicrosoftId, false)]
    [InlineData(ProviderCatalog.GmailOAuthId, true)]
    [InlineData(ProviderCatalog.GmailOAuthId, false)]
    public void TypingGoesOnInThePasswordBoxAndItGoesWhenFocusLeaves(string providerId, bool forward)
    {
        using var form = new Form();
        form.TabToPasswordWhileTheLookupRuns();

        form.Finish(providerId);

        Assert.False(form.Vm.IsPasswordAuth);
        Assert.True(form.Password.IsVisible);
        Assert.Equal("PasswordBox", form.FocusedName);

        form.SkipUnlessActive();
        form.Type("a");
        Assert.Equal("a", form.Password.Password);   // it was typed, not taken as Add Account's access key
        Assert.Empty(form.Added);
        Assert.Equal("PasswordBox", form.FocusedName);

        form.PressTab(forward);
        Assert.Equal(forward ? "AccountNameBox" : "UsernameBox", form.FocusedName);
        Assert.False(form.Password.IsVisible);
        Assert.Equal("", form.Password.Password);
        Assert.Equal("", form.Vm.Password);

        form.PressAddAccount();
        Assert.Single(form.Added);
        Assert.Empty(form.StoredPasswords);
    }

    [StaTheory]
    [InlineData(ProviderCatalog.MicrosoftId)]
    [InlineData(ProviderCatalog.GmailOAuthId)]
    public void AddingFromThePasswordBoxStoresNoPassword(string providerId)
    {
        using var form = new Form();
        form.TabToPasswordWhileTheLookupRuns();
        form.Finish(providerId);
        form.Password.Password = "a";
        Assert.Equal("a", form.Vm.Password);

        form.PressAddAccount();

        Assert.Single(form.Added);
        Assert.Empty(form.StoredPasswords);
        Assert.Equal("", form.Vm.Password);
    }

    /// <summary>A lookup can finish while the user is in another window. The box is there when they come back.</summary>
    [StaFact]
    public void SwitchingToAnotherWindowIsNotLeavingTheBox()
    {
        using var form = new Form();
        form.TabToPasswordWhileTheLookupRuns();
        var other = new Window
        {
            WindowStyle = WindowStyle.None, ShowInTaskbar = false, Width = 200, Height = 100,
            Content = new TextBox(),
        };
        other.Show();
        try
        {
            other.Activate();
            ((TextBox)other.Content).Focus();
            form.Finish(ProviderCatalog.MicrosoftId);

            Assert.True(form.Password.IsVisible);
            Assert.Equal("PasswordBox", form.FocusedName);
        }
        finally { other.Close(); }
    }

    /// <summary>With focus anywhere else the box goes as soon as the lookup finishes, as before.</summary>
    [StaFact]
    public void TheBoxGoesRightAwayWhenFocusIsElsewhere()
    {
        using var form = new Form();
        form.TabToPasswordWhileTheLookupRuns();
        form.PressTab(forward: true);
        Assert.True(form.Password.IsVisible);   // still an ordinary account until the lookup finishes

        form.Finish(ProviderCatalog.MicrosoftId);

        Assert.False(form.Password.IsVisible);
        Assert.Equal("AccountNameBox", form.FocusedName);
    }

    /// <summary>
    /// Changing how the account signs in by hand hides the box, but does not throw the password away.
    /// Adding the account while the box is hidden still stores none.
    /// </summary>
    [StaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void ChangingAuthenticationByHandKeepsATypedPassword(bool changeBack)
    {
        using var form = new Form();
        form.TabToPasswordWhileTheLookupRuns();
        form.Password.Password = "typed";
        form.FocusOn("AccountNameBox");
        form.Vm.ImapHost = "mail.example.edu";
        form.Vm.SmtpHost = "smtp.example.edu";

        form.Vm.AuthTypeIndex = 1;   // Microsoft OAuth2, as the Authentication box sets it
        form.Settle();
        Assert.False(form.Password.IsVisible);

        if (changeBack)
        {
            form.Vm.AuthTypeIndex = 0;
            form.Settle();
            Assert.True(form.Password.IsVisible);
            Assert.Equal("typed", form.Password.Password);
            Assert.Equal("typed", form.Vm.Password);
        }

        form.PressAddAccount();
        Assert.Single(form.Added);
        Assert.Equal(changeBack ? ["typed"] : [], form.StoredPasswords);
    }

    /// <summary>
    /// The password label and the sign-in buttons share W. While the box is only being kept, the letter
    /// is the button's alone, and the box keeps its name.
    /// </summary>
    [StaTheory]
    [InlineData(ProviderCatalog.MicrosoftId, "Sign in with Microsoft")]
    [InlineData(ProviderCatalog.GmailOAuthId, "Sign in with Google")]
    public void WhileTheBoxIsKeptItsAccessKeyIsTheSignInButtons(string providerId, string signIn)
    {
        using var form = new Form();
        form.TabToPasswordWhileTheLookupRuns();
        var name = UIElementAutomationPeer.CreatePeerForElement(form.Password).GetName();
        Assert.Equal("Password:", name);
        Assert.Equal(["Password:"], form.LabelsWithAccessKey('W'));

        form.Finish(providerId);

        Assert.True(form.Password.IsVisible);
        Assert.Equal([signIn + "…"], form.LabelsWithAccessKey('W'));
        Assert.Equal(name, UIElementAutomationPeer.CreatePeerForElement(form.Password).GetName());

        // An ordinary password box again: it has its key back.
        form.Vm.AuthTypeIndex = 0;
        form.Settle();
        Assert.Equal(["Password:"], form.LabelsWithAccessKey('W'));
    }

    /// <summary>
    /// Why focus must not be moved to a button while someone types: with no text box to take it, WPF
    /// treats a plain letter as an access key, no Alt needed.
    /// </summary>
    [StaFact]
    public void ALetterTypedOnAButtonPressesTheButtonWithThatAccessKey()
    {
        using var form = new Form();
        form.TabToPasswordWhileTheLookupRuns();
        form.Finish(ProviderCatalog.MicrosoftId);
        form.FocusOn("TestConnectionButton");
        form.SkipUnlessActive();

        form.Type("a");

        Assert.Single(form.Added);
    }

    internal sealed class Form : IDisposable
    {
        private readonly AddAccountDialog _window;
        private readonly WaitingLookup _lookup = new();
        private readonly Credentials _credentials = new();

        public AddAccountViewModel Vm { get; }
        public List<AccountModel> Added { get; } = [];
        public List<string> StoredPasswords => _credentials.Passwords;

        public Form()
        {
            WpfTestHost.EnsureStyles("AccessibleStyles", "ThemedControls");
            var gate = new StubFeatureGate();
            gate[FeatureFlag.GoogleAuth] = true;
            Vm = new AddAccountViewModel(gate, new StubImapMailService(), new StubOAuthService(),
                new ProviderCatalog(), _lookup);
            // Saved the way AddAccountDialog.RunUntilDone does.
            var accounts = new AccountManagerViewModel(
                new StubAccountService(), _credentials, new StubImapMailService(),
                new StubOAuthService(), new StubLocalStoreService(), new StubConfigService(),
                gate, new ProviderCatalog());
            _window = new AddAccountDialog(Vm)
            {
                WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = true,
                CommitAccount = () =>
                {
                    var account = Vm.ToAccountModel();
                    accounts.CommitNewAccount(account, Vm.Password);
                    Added.Add(account);
                    return account.AccountLabel;
                },
            };
            _window.Show();
            _window.Activate();
            Settle();
        }

        public AddAccountDialog Window => _window;

        /// <summary>The text of every label on screen with this access key.</summary>
        public List<string> LabelsWithAccessKey(char key)
        {
            var found = new List<string>();
            Visit(_window);
            return found;

            void Visit(DependencyObject node)
            {
                if (node is AccessText { IsVisible: true } text && char.ToUpperInvariant(text.AccessKey) == key)
                    found.Add(text.Text.Replace("_", "", StringComparison.Ordinal));
                for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                    Visit(VisualTreeHelper.GetChild(node, i));
            }
        }

        public PasswordBox Password => (PasswordBox)_window.FindName("PasswordBox");

        public string? FocusedName => (FocusManager.GetFocusedElement(_window) as FrameworkElement)?.Name;

        public void SkipUnlessActive() => Assert.SkipUnless(_window.IsActive,
            "Windows would not make the test window active, so typing cannot be checked here.");

        public void TabToPasswordWhileTheLookupRuns()
        {
            FocusOn("UsernameBox");
            Vm.Username = "someone@example.edu";
            PressTab(forward: true);
            Assert.Equal("PasswordBox", FocusedName);
            Assert.Equal(1, _lookup.Calls);
        }

        public void Finish(string providerId)
        {
            _lookup.Finish(providerId);
            Settle();
            Assert.Equal(providerId, Vm.SelectedProvider?.Id);
        }

        public void FocusOn(string name)
        {
            TabOrderWalker.StartAt(_window, (FrameworkElement)_window.FindName(name), name);
            Settle();
        }

        public void PressTab(bool forward)
        {
            // On the dispatcher, as a key press is, so a lookup it starts comes back to this thread.
            _window.Dispatcher.Invoke(() => ((UIElement)FocusManager.GetFocusedElement(_window)).MoveFocus(
                new TraversalRequest(forward ? FocusNavigationDirection.Next : FocusNavigationDirection.Previous)));
            Settle();
        }

        /// <summary>Text through WPF's input pipeline to whatever has keyboard focus.</summary>
        public void Type(string text)
        {
            TextCompositionManager.StartComposition(
                new TextComposition(InputManager.Current, Keyboard.FocusedElement, text));
            Settle();
        }

        public void PressAddAccount()
        {
            ((Button)_window.FindName("AddButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Settle();
        }

        public void Settle()
        {
            _window.UpdateLayout();
            TabOrderWalker.Drain();
        }

        public void Dispose()
        {
            _window.Close();
            Keyboard.ClearFocus();
            TabOrderWalker.Drain();
        }
    }

    /// <summary>A settings lookup that is still running until the test finishes it.</summary>
    private sealed class WaitingLookup : IAutoDiscoverService
    {
        private readonly TaskCompletionSource<DiscoveredSettings?> _result = new();

        public int Calls { get; private set; }

        public Task<DiscoveredSettings?> DiscoverAsync(string emailAddress, CancellationToken ct)
        {
            Calls++;
            return _result.Task;
        }

        public void Finish(string providerId)
        {
            var found = new ProviderCatalog().ById(providerId)!;
            _result.SetResult(new DiscoveredSettings(found.ImapHost, found.ImapPort, found.ImapUseSsl,
                found.SmtpHost, found.SmtpPort, found.SmtpUseSsl, found.Id, found.DisplayName,
                DiscoverySource.DnsMailHost));
        }
    }

    private sealed class Credentials : ICredentialService
    {
        public List<string> Passwords { get; } = [];

        public void SavePassword(Guid accountId, string password) => Passwords.Add(password);
        public string? GetPassword(Guid accountId) => null;
        public void DeletePassword(Guid accountId) { }
        public void SaveSecret(string key, string value) { }
        public string? GetSecret(string key) => null;
        public void DeleteSecret(string key) { }
    }
}

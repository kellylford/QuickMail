using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;

namespace QuickMail.ViewModels;

public partial class AccountManagerViewModel : AccountEditorViewModel
{
    private readonly IAccountService _accountService;
    private readonly ICredentialService _credentials;
    private readonly ILocalStoreService _localStore;
    private readonly IConfigService _configService;
    private readonly IOAuthService _oauth;
    private readonly IFeatureGate _featureGate;
    private readonly IAutoDiscoverService? _autoDiscover;
    private readonly ISendMailService? _sendMail;
    private readonly IContactSyncService? _contactSync;
    private readonly IGraphCalendarSyncService? _graphCalendarSync;

    [ObservableProperty]
    private ObservableCollection<AccountModel> _accounts = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditing))]
    [NotifyPropertyChangedFor(nameof(CanSyncContacts))]
    [NotifyPropertyChangedFor(nameof(CanSyncCalendar))]
    [NotifyPropertyChangedFor(nameof(ShowTestConnection))]
    [NotifyPropertyChangedFor(nameof(IsSharedSelected))]
    [NotifyPropertyChangedFor(nameof(ShowNormalAccountFields))]
    [NotifyPropertyChangedFor(nameof(SharedParentName))]
    [NotifyPropertyChangedFor(nameof(CanConvertToGraph))]
    [NotifyCanExecuteChangedFor(nameof(SetDefaultCommand))]
    [NotifyCanExecuteChangedFor(nameof(ConvertToGraphCommand))]
    private AccountModel? _selectedAccount;

    public bool IsEditing => SelectedAccount != null;

    /// <summary>
    /// True when the selected account is a shared mailbox (#31). A shared mailbox has no credentials
    /// and no connection of its own — it reads through its parent — so its connection method,
    /// authentication, password, IMAP/SMTP servers, sign-in, Test Connection, and contact/calendar
    /// sync are all meaningless. The editor hides that whole surface and shows a read-only summary,
    /// the same way a Graph account already hides IMAP/SMTP. Calendar and contacts are out of scope
    /// for shared mailboxes by spec (mail only), so those checkboxes are hidden here too.
    /// </summary>
    public bool IsSharedSelected => SelectedAccount?.IsShared == true;

    /// <summary>Fields that only apply to a real, credentialed account — the connection/auth surface
    /// (password, OAuth sign-in, Advanced servers) and the sender display name — are shown for a normal
    /// account and hidden for a shared mailbox, which has none of them (it reads and sends through its
    /// parent under the mailbox's own directory identity). "Set as default" is likewise unavailable for
    /// a shared account (see <see cref="CanSetDefault"/>) — credential-less, per spec §4.</summary>
    public bool ShowNormalAccountFields => !IsSharedSelected;

    /// <summary>Name of the parent account a shared mailbox reads through — for its read-only summary.</summary>
    public string SharedParentName =>
        SelectedAccount?.ParentAccountId is { } pid
            ? Accounts.FirstOrDefault(a => a.Id == pid)?.AccountName ?? Strings.AccountManagerVm_AnotherAccount
            : string.Empty;

    /// <summary>
    /// Test Connection is offered only when there is an account to test. With nothing selected the
    /// form is disabled but the button used to stay visible, because OnSelectedAccountChanged
    /// returns early on a null selection and leaves BackendKind at its default (found by
    /// CityDweller, PR #388, from a screen-reader user working the add/manage flow).
    ///
    /// Deliberately NOT also gated on IsImapBackend. That gate made sense while Test Connection
    /// could only probe IMAP, but it now probes Graph accounts too, via the backend's GET /me — so
    /// hiding it for Microsoft 365 would hide it exactly where it just started working.
    /// </summary>
    public bool ShowTestConnection => IsEditing && !IsSharedSelected;

    /// <summary>
    /// Contact sync (issue #256) is offered for Microsoft and Google (OAuth contact APIs), plus
    /// iCloud accounts (CardDAV via the account's app-specific password) — a superset matching
    /// calendar sync. Other password/IMAP accounts show no checkbox.
    /// </summary>
    public bool CanSyncContacts =>
        _contactSync != null && SelectedAccount is { IsShared: false } acct &&
        (acct.AuthType is AuthType.OAuth2Microsoft or AuthType.OAuth2Google
         || ProviderCatalog.IsICloud(acct));

    // SyncContacts / SyncCalendar are inherited from AccountEditorViewModel (shared with Add Account).

    /// <summary>
    /// #31 PR 5: per-account new-mail notification opt-in for a shared mailbox. Bound to the checkbox in
    /// the shared-only editor block; mirrors <see cref="AccountModel.NotifyOnNewMail"/> for the selected
    /// account. Assigned (not toggled) in <see cref="OnSelectedAccountChanged"/>; the checkbox's Click
    /// handler calls <see cref="SetNotifyOnNewMail"/> to apply and persist on real user interaction only.
    /// </summary>
    [ObservableProperty]
    private bool _notifyOnNewMail;

    /// <summary>
    /// Calendar sync (#282) is offered for a superset of contact sync: Microsoft and Google (calendar
    /// API), plus iCloud accounts (CalDAV via the account's app-specific password). Other password/IMAP
    /// accounts show no checkbox.
    /// </summary>
    public bool CanSyncCalendar =>
        _graphCalendarSync != null && SelectedAccount is { IsShared: false } acct &&
        (acct.AuthType is AuthType.OAuth2Microsoft or AuthType.OAuth2Google
         || ProviderCatalog.IsICloud(acct));

    protected override bool IsGoogleAuthEnabled => _featureGate.IsEnabled(FeatureFlag.GoogleAuth);

    /// <summary>
    /// #529 step 4: offers the opt-in "Convert to Microsoft 365 (Graph)" command for the selected
    /// account. Shown only for a real (non-shared) Microsoft OAuth IMAP account, and only when Graph is
    /// an available backend (<see cref="FeatureFlag.GraphBackend"/>) and the convert feature is on
    /// (<see cref="FeatureFlag.MicrosoftGraphMigration"/>). A Graph account is already converted; a
    /// password/non-Microsoft account has no Graph identity; a shared mailbox reads through its parent.
    /// </summary>
    public bool CanConvertToGraph =>
        SelectedAccount is { BackendKind: BackendKind.ImapSmtp, AuthType: AuthType.OAuth2Microsoft, IsShared: false }
        && _featureGate.IsEnabled(FeatureFlag.GraphBackend)
        && _featureGate.IsEnabled(FeatureFlag.MicrosoftGraphMigration);

    /// <summary>#31: gates the "Add shared…" button — the sole path that can create a shared mailbox.
    /// On by default as of 0.8.42 (see <see cref="FeatureFlag.SharedMailboxes"/>).</summary>
    public bool IsSharedMailboxesEnabled => _featureGate.IsEnabled(FeatureFlag.SharedMailboxes);

    public AccountManagerViewModel(
        IAccountService accountService,
        ICredentialService credentials,
        IMailService imap,
        IOAuthService oauth,
        ILocalStoreService localStore,
        IConfigService configService,
        IFeatureGate featureGate,
        IProviderCatalog catalog,
        IAutoDiscoverService? autoDiscover = null,
        ISendMailService? sendMail = null,
        IContactSyncService? contactSync = null,
        IGraphCalendarSyncService? graphCalendarSync = null)
        : base(imap, oauth, catalog, sendMail)
    {
        _autoDiscover   = autoDiscover;
        _sendMail       = sendMail;
        _accountService = accountService;
        _credentials    = credentials;
        _oauth          = oauth;
        _localStore     = localStore;
        _configService  = configService;
        _featureGate    = featureGate;
        _contactSync    = contactSync;
        _graphCalendarSync = graphCalendarSync;
        Accounts = new ObservableCollection<AccountModel>(accountService.LoadAccounts());

        if (featureGate.IsEnabled(FeatureFlag.GoogleAuth)) EnsureGoogleSignInListed();
    }

    partial void OnSelectedAccountChanged(AccountModel? value)
    {
        if (value == null) return;
        // Resolve before the field copy: accounts saved before the provider catalog existed have no
        // ProviderId, so Resolve falls back to matching their IMAP host.
        var resolved = Catalog.Resolve(value);
        // An account can resolve to a provider the picker is not offering — a Gmail account created
        // with Google sign-in, on a profile where the GoogleAuth flag has since been turned off.
        // Assigning a SelectedItem that is absent from ItemsSource leaves the box blank, so list the
        // entry rather than misreport the account as something it is not.
        if (resolved.Id == ProviderCatalog.GmailOAuthId) EnsureGoogleSignInListed();
        SelectedProvider = resolved;
        BackendKind = value.BackendKind; // drives IsGraphBackend/IsImapBackend → hides auth + IMAP/SMTP for Graph
        AccountName = value.AccountName;
        DisplayName = value.DisplayName;
        Username = value.Username;
        LoginUsername = value.LoginUsername ?? string.Empty;
        AuthType = value.AuthType;
        Password = value.AuthType == AuthType.Password
            ? (_credentials.GetPassword(value.Id) ?? string.Empty)
            : string.Empty;
        LoadServerFieldsFrom(value);
        Signature = value.Signature;
        SyncContacts = value.SyncContacts;
        SyncCalendar = value.SyncCalendar;
        NotifyOnNewMail = value.NotifyOnNewMail;   // #31 PR 5: shared-mailbox notify opt-in for the checkbox
        // Restore the persisted personal-account flag (#233) so a re-auth resolves personal-vs-work from
        // the tenant-derived truth, not the domain guess — the vanity-domain personal case the
        // single-consent fold (#544) most needs.
        IsPersonalMicrosoftAccount = value.IsPersonalMicrosoftAccount;
        StatusText = string.Empty;
        // These are the account's saved values, not something typed just now — clear the edit flag so
        // switching between accounts doesn't look like a hand edit. Advanced starts collapsed; the
        // user opens it when they want to see servers.
        HostsUserEdited = false;
        // After the field copies above, because assigning a host or port clears this flag as a hand
        // edit. Restoring the saved value is what stops merely opening an account in this dialog
        // from downgrading it from "STARTTLS required" to "STARTTLS if the server feels like it".
        RequireStartTls = value.RequireStartTls;
        SetAdvancedExpanded(false);
        // Last, once every field holds the account's saved value: this is what "unsaved" is measured from.
        _savedEdits = CaptureEdits();
    }

    // ── Unsaved changes (#1132) ───────────────────────────────────────────────────

    /// <summary>
    /// The editor's fields as they were when the selected account was loaded or last saved. Only the
    /// fields Save writes are here: the contact, calendar and shared-mailbox notify toggles apply
    /// themselves as they change, and the provider and connection method are read-only in this dialog.
    /// </summary>
    private sealed record AccountEdits(
        string AccountName, string DisplayName, string Username, string LoginUsername, string Password,
        AuthType AuthType,
        string ImapHost, int ImapPort, bool ImapUseSsl, bool ImapAcceptInvalidCert,
        string Pop3Host, int Pop3Port, bool Pop3UseSsl, bool Pop3AcceptInvalidCert, bool Pop3LeaveMailOnServer,
        string SmtpHost, int SmtpPort, bool SmtpUseSsl, bool SmtpAcceptInvalidCert,
        bool RequireStartTls, string Signature);

    private AccountEdits? _savedEdits;

    private AccountEdits CaptureEdits() => new(
        AccountName ?? string.Empty, DisplayName ?? string.Empty, Username ?? string.Empty,
        LoginUsername ?? string.Empty, Password ?? string.Empty,
        AuthType,
        ImapHost ?? string.Empty, ImapPort, ImapUseSsl, ImapAcceptInvalidCert,
        Pop3Host ?? string.Empty, Pop3Port, Pop3UseSsl, Pop3AcceptInvalidCert, Pop3LeaveMailOnServer,
        SmtpHost ?? string.Empty, SmtpPort, SmtpUseSsl, SmtpAcceptInvalidCert,
        RequireStartTls,
        // A text box may hand a typed line break back as \r\n where the saved text had \n; that is
        // not an edit, and asking about it would be a question with no answer the user can see.
        (Signature ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal));

    /// <summary>
    /// True when a field of the selected account has been changed since it was loaded or saved, so
    /// closing now would lose the change (#1132: a typed signature went with Escape, unasked). The
    /// dialog asks whether to save before it closes when this is true.
    /// </summary>
    public bool HasUnsavedChanges =>
        SelectedAccount is not null && _savedEdits is not null && CaptureEdits() != _savedEdits;

    /// <summary>The account named in the save-before-closing question.</summary>
    public string UnsavedChangesPrompt =>
        StringsHelper.Format(Strings.AccountManagerVm_SaveChangesPrompt, SelectedAccount?.AccountLabel ?? Strings.AccountManagerVm_ThisAccount);

    /// <summary>
    /// Applies a contact-sync toggle immediately (issue #256) — there is no Save step for it.
    /// Enabling requests read-only contact consent, persists the flag, and pulls an initial snapshot;
    /// disabling purges the account's synced contacts. On failure the checkbox is reverted. Called
    /// from the checkbox's Click handler (Click fires only on real user interaction, never on the
    /// programmatic assignment in <see cref="OnSelectedAccountChanged"/>). Returns without side
    /// effects if there is no selected account. <paramref name="enabled"/> is the new checkbox state.
    /// </summary>
    public async Task SetContactSyncAsync(bool enabled)
    {
        if (SelectedAccount is not { } account) return;

        try
        {
            if (enabled)
            {
                if (!CanSyncContacts) return; // box is hidden for these accounts; defensive
                account.SyncContacts = true;
                // Both OAuth providers need an explicit contact-scope consent here: unlike calendar
                // (Google's calendar scope rides along with mail sign-in), the Google CONTACTS scope
                // is NOT in the base sign-in, so toggling contacts on for a Google account must
                // request it (RequestContactsConsentAsync re-authorizes for Google, acquires the
                // Graph scope for Microsoft). iCloud uses the account's app-specific password over
                // CardDAV — no OAuth, no prompt.
                if (account.AuthType is AuthType.OAuth2Microsoft or AuthType.OAuth2Google)
                {
                    StatusText = Strings.AccountManagerVm_RequestingContacts;
                    await _oauth.RequestContactsConsentAsync(account);
                }
                SaveAccountsPreservingConversionMarkers();
                // Pull an initial snapshot so contacts appear without waiting for the next launch.
                _contactSync?.SyncAccountAsync(account).LogFaults("contact sync after enable");
                StatusText = Strings.AccountManagerVm_ContactSyncEnabled;
            }
            else
            {
                account.SyncContacts = false;
                SaveAccountsPreservingConversionMarkers();
                if (_contactSync != null)
                    await _contactSync.RemoveAccountContactsAsync(account.Id);
                StatusText = Strings.AccountManagerVm_ContactSyncDisabled;
            }
        }
        catch (Exception ex)
        {
            // Consent declined or failed — revert the checkbox and leave sync off so we don't retry
            // against a missing grant.
            account.SyncContacts = false;
            SyncContacts = false;
            SaveAccountsPreservingConversionMarkers();
            StatusText = StringsHelper.Format(Strings.AccountManagerVm_ContactSyncNotEnabled, ex.Message);
            LogService.Log($"AccountManager: contact-sync enable failed for {account.AccountLabel} — {ex.Message}");
        }
    }

    /// <summary>
    /// Applies a calendar-sync toggle immediately (#282) — no Save step, mirroring contact sync.
    /// Enabling requests calendar consent where needed (Microsoft; Google/iCloud need none), persists
    /// the flag, and pulls an initial snapshot; disabling removes that account's synced calendar rows.
    /// On failure the checkbox reverts. Called from the checkbox's Click handler (never fires on the
    /// programmatic assignment in <see cref="OnSelectedAccountChanged"/>).
    /// </summary>
    public async Task SetCalendarSyncAsync(bool enabled)
    {
        if (SelectedAccount is not { } account) return;

        try
        {
            if (enabled)
            {
                if (!CanSyncCalendar) return; // box is hidden for these accounts; defensive
                account.SyncCalendar = true;
                // Only Microsoft needs an explicit calendar-scope consent; Google's is granted at
                // mail sign-in and iCloud uses the account's app-specific password — neither prompts,
                // so don't show a "requesting permission" message for them.
                if (account.AuthType == AuthType.OAuth2Microsoft)
                {
                    StatusText = Strings.AccountManagerVm_RequestingCalendar;
                    await _oauth.RequestCalendarConsentAsync(account);
                }
                SaveAccountsPreservingConversionMarkers();
                // Pull an initial snapshot so events appear without waiting for the next sync pass.
                _graphCalendarSync?.SyncAccountCalendarAsync(account).LogFaults("calendar sync after enable");
                StatusText = Strings.AccountManagerVm_CalendarSyncEnabled;
            }
            else
            {
                account.SyncCalendar = false;
                SaveAccountsPreservingConversionMarkers();
                if (_graphCalendarSync != null)
                    await _graphCalendarSync.RemoveAccountCalendarAsync(account.Id);
                StatusText = Strings.AccountManagerVm_CalendarSyncDisabled;
            }
        }
        catch (Exception ex)
        {
            // Consent declined or failed — revert the checkbox and leave sync off so we don't retry
            // against a missing grant.
            account.SyncCalendar = false;
            SyncCalendar = false;
            SaveAccountsPreservingConversionMarkers();
            StatusText = StringsHelper.Format(Strings.AccountManagerVm_CalendarSyncNotEnabled, ex.Message);
            LogService.Log($"AccountManager: calendar-sync enable failed for {account.AccountLabel} — {ex.Message}");
        }
    }

    /// <summary>
    /// #31 PR 5: applies the shared-mailbox new-mail notification opt-in immediately and persists it —
    /// no Save step, mirroring the contact/calendar-sync toggles. Called from the checkbox's Click handler
    /// (real user interaction only, never the programmatic assignment in <see cref="OnSelectedAccountChanged"/>).
    /// Returns without side effects if the selection isn't a shared account. <paramref name="enabled"/> is
    /// the new checkbox state.
    /// </summary>
    public void SetNotifyOnNewMail(bool enabled)
    {
        if (SelectedAccount is not { IsShared: true } account) return;   // box shows only for shared; defensive
        account.NotifyOnNewMail = enabled;
        SaveAccountsPreservingConversionMarkers();
        StatusText = enabled
            ? Strings.AccountManagerVm_SharedNotifyOn
            : Strings.AccountManagerVm_SharedNotifyOff;
    }

    public AddAccountViewModel CreateAddAccountViewModel() =>
        new(_featureGate, MailService, OAuthService, Catalog, _autoDiscover, _sendMail);

    /// <summary>The account most recently added in this session of the dialog, if any.</summary>
    public Guid? LastAddedAccountId { get; private set; }

    // The contact and calendar consent started for a new account (#256, #282) can outlive this
    // dialog: since #834 the usual way out is Done, which closes it at once, often while a consent
    // request is still running. The window that opened the dialog awaits these and reports what
    // failed, so a failure is not announced from a window that has gone. UI-thread only.
    private readonly List<Task> _newAccountFollowUps = [];
    private readonly List<string> _newAccountFailures = [];

    /// <summary>Completes when every contact/calendar follow-up started for a new account has finished.</summary>
    public Task NewAccountFollowUpsCompletion => Task.WhenAll(_newAccountFollowUps);

    /// <summary>Returns the follow-up failures not yet reported, and forgets them, so each is said once.</summary>
    public IReadOnlyList<string> TakeNewAccountFailures()
    {
        var failures = _newAccountFailures.ToList();
        _newAccountFailures.Clear();
        return failures;
    }

    /// <summary>
    /// Set when the user finished adding with Done (#834): the dialog closes, and the window that
    /// opened it puts focus on <see cref="LastAddedAccountId"/> instead of wherever focus was.
    /// </summary>
    public bool ShowAddedAccountAfterClose { get; set; }

    public void CommitNewAccount(AccountModel account, string password)
    {
        if (!string.IsNullOrEmpty(password))
            _credentials.SavePassword(account.Id, password);
        Accounts.Add(account);
        SaveAccountsPreservingConversionMarkers();
        SelectedAccount = account;
        LastAddedAccountId = account.Id;
        StatusText = Strings.AccountManagerVm_AccountAdded;

        // If the user checked "sync contacts" while adding the account (issue #256), finish enabling
        // it: Google already granted contacts during sign-in, Microsoft needs the read-only contact
        // scope granted now (silent when the app registration declares it). Then pull the first batch.
        if (account.SyncContacts && _contactSync != null && _contactSync.CanSync(account))
            _newAccountFollowUps.Add(FinishNewAccountContactSyncAsync(account));

        // Same for calendar (#282): Microsoft needs a calendar-scope grant now; Google already has it
        // from sign-in; iCloud uses the app-specific password just saved above. Then pull the first batch.
        if (account.SyncCalendar && _graphCalendarSync != null)
            _newAccountFollowUps.Add(FinishNewAccountCalendarSyncAsync(account));
    }

    private async Task FinishNewAccountContactSyncAsync(AccountModel account)
    {
        try
        {
            if (account.AuthType == AuthType.OAuth2Microsoft)
                await _oauth.RequestContactsConsentAsync(account);
            _contactSync!.SyncAccountAsync(account).LogFaults("initial contact sync for new account");
            StatusText = Strings.AccountManagerVm_AddedContactSyncEnabled;
        }
        catch (Exception ex)
        {
            account.SyncContacts = false;
            PersistOneAccount(account.Id, a => a.SyncContacts = false);
            StatusText = StringsHelper.Format(Strings.AccountManagerVm_AddedContactSyncFailed, ex.Message);
            _newAccountFailures.Add(StringsHelper.Format(Strings.AccountManagerVm_NamedContactSyncFailed, account.AccountLabel, ex.Message));
            LogService.Log($"AccountManager: new-account contact sync failed for {account.AccountLabel} — {ex.Message}");
        }
    }

    private async Task FinishNewAccountCalendarSyncAsync(AccountModel account)
    {
        try
        {
            if (account.AuthType == AuthType.OAuth2Microsoft)
                await _oauth.RequestCalendarConsentAsync(account);
            _graphCalendarSync!.SyncAccountCalendarAsync(account).LogFaults("initial calendar sync for new account");
            StatusText = Strings.AccountManagerVm_AddedCalendarSyncEnabled;
        }
        catch (Exception ex)
        {
            account.SyncCalendar = false;
            PersistOneAccount(account.Id, a => a.SyncCalendar = false);
            StatusText = StringsHelper.Format(Strings.AccountManagerVm_AddedCalendarSyncFailed, ex.Message);
            _newAccountFailures.Add(StringsHelper.Format(Strings.AccountManagerVm_NamedCalendarSyncFailed, account.AccountLabel, ex.Message));
            LogService.Log($"AccountManager: new-account calendar sync failed for {account.AccountLabel} — {ex.Message}");
        }
    }

    /// <summary>
    /// Reports a save refused because the email address is not one; the argument is the reason. The
    /// View shows the reason in an OK box, so a screen reader cannot cut it off with the speech for
    /// the field that gets focus next; then it opens Advanced settings, where the message says the
    /// login name belongs, and puts focus on the address box. A refusal that names a field the user
    /// cannot see, with no keyboard route to it, is not one they can act on.
    ///
    /// <para>A callback, not an event, like <see cref="ConfirmAccountRemoval"/>: exactly one party
    /// reports the refusal. Unset, the reason goes to the status line as a Result instead, so the
    /// refusal is never silent.</para>
    /// </summary>
    public Action<string>? ReportEmailAddressRejected { get; set; }

    [RelayCommand]
    private void SaveAccount()
    {
        if (SelectedAccount == null) return;
        var account = SelectedAccount;

        // The one field this dialog must not save wrong: it is the From address on everything the
        // account sends. Refusing here is also how an account created before the check existed gets
        // corrected — the message says where the login name belongs instead (#396).
        if (!IsEmailAddressUsable(out var addressProblem, out var address))
        {
            if (ReportEmailAddressRejected is { } reportRefusal)
            {
                // The View reports the reason itself; also announcing it from the status line would
                // say it twice. Clear the line so an earlier "Account saved." is not left showing.
                StatusText = string.Empty;
                reportRefusal(addressProblem);
            }
            else
            {
                SetStatusOutcome(addressProblem);
            }
            return;
        }

        account.AccountName = AccountName;
        account.DisplayName = DisplayName;
        // The NORMALIZED address, not the raw box: a pasted "Kelly Ford <kelly@example.com>" or a
        // trailing space parses fine here and then throws in MimeMessageBuilder on every send.
        account.Username = address;
        Username = address;   // reflect the normalization back so the box shows what was saved
        // Null rather than "" when unset, so accounts.json carries the field only for the accounts
        // that actually need it.
        account.LoginUsername = string.IsNullOrWhiteSpace(LoginUsername) ? null : LoginUsername.Trim();
        // Backfill the personal-account flag when this edit re-authed (SignInMicrosoftAsync set it);
        // leave it untouched otherwise so a plain field edit doesn't wipe a prior detection (#233).
        if (IsPersonalMicrosoftAccount.HasValue)
            account.IsPersonalMicrosoftAccount = IsPersonalMicrosoftAccount;
        account.AuthType = AuthType;
        WriteServerFieldsTo(account);
        // Follows the fields: hand-editing a server in this dialog clears it, which is the user
        // taking the settings over and with them the choice about fallback.
        account.RequireStartTls = RequireStartTls;
        account.Signature = Signature;
        // Backfill the provider on an account created before the catalog existed, so later lookups
        // stop relying on the host fallback. The provider itself is read-only in this dialog.
        account.ProviderId ??= SelectedProvider?.Id;
        // SyncContacts is NOT touched here — the checkbox applies itself immediately via
        // OnSyncContactsChanged (consent + persist), so Save never enables/disables it.

        if (AuthType == AuthType.Password && !string.IsNullOrEmpty(Password))
            _credentials.SavePassword(account.Id, Password);

        SaveAccountsPreservingConversionMarkers();
        StatusText = Strings.AccountManagerVm_AccountSaved;

        // Force list item refresh
        var idx = Accounts.IndexOf(account);
        if (idx >= 0)
        {
            Accounts.RemoveAt(idx);
            Accounts.Insert(idx, account);
            SelectedAccount = Accounts[idx];
        }
        // What was just saved is the new baseline. Reselecting the same account above does not always
        // reload it (an unchanged selection raises no change), so take it here as well.
        _savedEdits = CaptureEdits();
    }

    /// <summary>
    /// Persists the account list, taking <see cref="AccountModel.GraphConversionPending"/> from disk
    /// rather than from our copy (#529 step 4).
    ///
    /// That marker is not this dialog's to write once a convert is under way: MainViewModel owns the
    /// re-sync and clears it when the Inbox has been baselined, which can land while this dialog is
    /// still open. Our copy then still reads "converting", and any later save here — a contact-sync
    /// toggle, a rename — would write that stale true back over the cleared value and cost a redundant
    /// full re-download on the next launch. ConvertToGraphAsync is the one place that legitimately
    /// RAISES the marker, so it saves directly instead of calling this.
    /// </summary>
    /// <summary>
    /// Changes one account on disk and nothing else. A follow-up that fails after this dialog has
    /// closed must not save the dialog's whole snapshot of the account list over whatever the main
    /// window has saved since — a reordered list, say.
    /// </summary>
    private void PersistOneAccount(Guid id, Action<AccountModel> change)
    {
        var stored = _accountService.LoadAccounts();
        var match = stored.FirstOrDefault(a => a.Id == id);
        if (match == null) return;
        change(match);
        _accountService.SaveAccounts(stored);
    }

    private void SaveAccountsPreservingConversionMarkers()
    {
        // Not ToDictionary: a duplicated id in accounts.json must not turn a tolerable data oddity into
        // a crash on every save (same reasoning as MainViewModel.LoadAccountList). Last one wins.
        var persisted = new Dictionary<Guid, bool>();
        foreach (var stored in _accountService.LoadAccounts())
            persisted[stored.Id] = stored.GraphConversionPending;

        foreach (var account in Accounts)
            if (persisted.TryGetValue(account.Id, out var pending))
                account.GraphConversionPending = pending;

        _accountService.SaveAccounts([.. Accounts]);
    }

    /// <summary>Set by the View to confirm an IMAP→Graph conversion (#529 step 4): message → user's
    /// yes/no. The convert purges and re-downloads the account's local cache, so it must be confirmed;
    /// an unset callback fails closed (treated as declined), never converting unconfirmed. The shipped
    /// View wires it.</summary>
    public Func<string, bool>? ConfirmConvertToGraph { get; set; }

    /// <summary>
    /// Set by the View to hand a just-converted account (by id) to the main window's sync loop, which
    /// owns the live account list, the backend router, and the SyncService. Without this, the main loop
    /// keeps its own IMAP-backed copy of the account and would re-download the pre-existing mail we just
    /// purged and re-fire client rules over it (the #454 symptom) — the startup seed only protects the
    /// NEXT launch. The handler flips the main copy to Graph, disconnects the IMAP session, seeds the
    /// in-session rule-refire baseline, and rebinds the router. Unset (e.g. in tests) is safe: the
    /// persisted marker still makes the next launch recover.
    /// </summary>
    public Func<Guid, Task>? AccountConvertedToGraph { get; set; }

    /// <summary>
    /// #529 step 4 — moves an existing Microsoft IMAP account onto the Graph backend in place. This PR
    /// performs the safe half of the sequence (spec §5.1 steps 1–5): confirm, acquire a Graph token
    /// BEFORE any destructive step, then persist a crash-safe marker + flip the backend and purge the
    /// local cache. It deliberately does not yet drive the in-session re-sync or remap the account's
    /// folder-referencing settings — those are the follow-up; the marker keeps it crash-safe and the
    /// next sync re-downloads from Graph. See the spec's §5.3 for why the marker is set before the purge.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanConvertToGraph))]
    private async Task ConvertToGraphAsync()
    {
        if (SelectedAccount is not
            { BackendKind: BackendKind.ImapSmtp, AuthType: AuthType.OAuth2Microsoft, IsShared: false } account)
            return;
        if (!CanConvertToGraph) return;

        // Step 2 — confirm. No side effect until yes; fail closed if the View didn't wire the callback.
        var confirmed = ConfirmConvertToGraph?.Invoke(
            StringsHelper.Format(Strings.AccountManagerVm_ConvertQuestion, account.AccountLabel)) ?? false;
        if (!confirmed) return;

        var flipped = false;
        try
        {
            // Step 3 — token BEFORE purge. Acquire a GRAPH token with an EXPLICIT scope array. Do NOT let
            // DefaultScopesFor pick: BackendKind is still ImapSmtp here, so it would return the IMAP scopes
            // and the convert would proceed on a token with no Graph access, defeating this safeguard.
            // Resolve personal-vs-work with ResolveIsPersonalMicrosoftAccount (the flag is nullable on
            // older accounts and falls back to a domain guess). A failure or decline stops here with the
            // account entirely unchanged — still IMAP; MSAL's cache is scope-additive, so its existing
            // IMAP grant is not evicted.
            // Fully qualified: the base class exposes an instance property also named OAuthService, which
            // would otherwise shadow the static scope helpers on the service class.
            var graphScopes = Services.OAuthService.ResolveIsPersonalMicrosoftAccount(account)
                ? Services.OAuthService.GraphMailScopesPersonal
                : Services.OAuthService.GraphMailScopesWorkSchool;
            StatusText = Strings.AccountManagerVm_SigningInMicrosoft365;
            await _oauth.GetAccessTokenAsync(account, graphScopes);

            // Steps 4 + 5 — mark, flip, persist, purge, in that order. The marker is persisted WITH the
            // backend flip and BEFORE the purge, so a crash after this point leaves a converting Graph
            // account whose startup baseline seeding suppresses client rules over the pre-existing mail
            // (the #454 safeguard). ClearCachedMailAsync drops the IMAP-keyed messages; SaveFoldersAsync
            // with an empty list clears the IMAP folder rows too, so the tree does not render IMAP names
            // (invalid Graph ids) under a Graph account before the first Graph folder fetch.
            account.GraphConversionPending = true;
            account.BackendKind = BackendKind.MicrosoftGraph;
            _accountService.SaveAccounts([.. Accounts]);
            flipped = true;

            await _localStore.ClearCachedMailAsync([account.Id]);
            await _localStore.SaveFoldersAsync(account.Id, []);

            // Hand the account to the main sync loop so it flips its own copy to Graph, disconnects the
            // IMAP session, seeds the in-session rule-refire baseline, and rebinds the router — otherwise
            // the main loop would re-sync the purged account over IMAP and re-fire rules on old mail this
            // session (the startup marker only guards the next launch). Unset in tests; the marker covers it.
            if (AccountConvertedToGraph is { } handoff)
                await handoff(account.Id);

            StatusText = StringsHelper.Format(Strings.AccountManagerVm_Converted, account.AccountLabel);

            // Refresh the list item so the editor reflects the new backend (mirrors SaveAccount).
            var idx = Accounts.IndexOf(account);
            if (idx >= 0)
            {
                Accounts.RemoveAt(idx);
                Accounts.Insert(idx, account);
                SelectedAccount = Accounts[idx];
            }
        }
        catch (Exception ex)
        {
            // Distinguish "never started" (token/confirm failed — account untouched on IMAP) from a
            // failure AFTER the backend flip was persisted, where the conversion did start and the
            // persisted marker will resume it on the next launch — reporting "didn't start" there would
            // be wrong.
            StatusText = flipped
                ? StringsHelper.Format(Strings.AccountManagerVm_ConvertUnfinished, account.AccountLabel, ex.Message)
                : StringsHelper.Format(Strings.AccountManagerVm_ConvertDidNotStart, ex.Message);
        }
    }

    /// <summary>Set by the View to confirm removing an account: message → user's yes/no. Every delete
    /// asks, as the main window's account delete does. It used to ask only when the account had shared
    /// mailboxes (#31), which was survivable while Delete's access key D was shared with Set Default and
    /// Sender display name, so Alt+D only moved focus. With D now Delete's alone (#834), Alt+D, or a
    /// bare "d" typed with focus on a button or checkbox, pressed it, and the account, its password and
    /// its stored mail went at once. An unset callback fails closed: nothing is removed unconfirmed.
    /// The shipped View always wires it.</summary>
    public Func<string, bool>? ConfirmAccountRemoval { get; set; }

    [RelayCommand]
    private async Task DeleteAccountAsync()
    {
        if (SelectedAccount == null)
        {
            // The button is always enabled; pressing it to no effect, in silence, is the bug (#834).
            SetStatusOutcome(Accounts.Count == 0 ? Strings.AccountManagerVm_NoAccountsToDelete : Strings.AccountManagerVm_SelectAccountFirst);
            return;
        }
        var account = SelectedAccount;
        var index = Accounts.IndexOf(account);

        // #31: a shared mailbox has no independent existence — it lives entirely through its parent's
        // token and backend — so removing the parent removes its shared mailboxes too. Confirm and name
        // them first. Removing a shared mailbox on its own is an ordinary single-account delete.
        var sharedChildren = AccountModel.SharedChildrenOf(account, Accounts);

        // Every removal needs an explicit yes. With no confirmation mechanism wired we cannot get one,
        // so fail closed (?? false). Same wording as the main window's account delete.
        var prompt = sharedChildren.Count == 0
            ? StringsHelper.Format(Strings.MainVm_RemoveAccountQuestion, account.AccountLabel)
            : StringsHelper.Count(sharedChildren.Count, Strings.MainVm_RemoveAccountWithShared_One, Strings.MainVm_RemoveAccountWithShared_Other,
                account.AccountLabel, string.Join(", ", sharedChildren.Select(c => c.AccountLabel)));
        if (ConfirmAccountRemoval?.Invoke(prompt) != true) return;

        // Where the next account will be once this one and its shared mailboxes are gone: a shared
        // mailbox moved above its parent shifts everything below it up by one.
        index -= sharedChildren.Count(c => Accounts.IndexOf(c) < index);

        _credentials.DeletePassword(account.Id);
        Accounts.Remove(account);
        foreach (var child in sharedChildren) Accounts.Remove(child);
        // The next account takes its place (the one before, if it was last), so the list and the
        // buttons go on acting on something rather than on nothing (#834).
        SelectedAccount = Accounts.Count == 0 ? null : Accounts[Math.Clamp(index, 0, Accounts.Count - 1)];
        SaveAccountsPreservingConversionMarkers();

        var config = _configService.Load();
        var configChanged = config.Accounts.Remove(account.Id);
        foreach (var child in sharedChildren) configChanged |= config.Accounts.Remove(child.Id);
        if (configChanged) _configService.Save(config);

        StatusText = Strings.AccountManagerVm_DeletedCleaningUp;

        try   { await _localStore.DeleteAccountDataAsync(account.Id); }
        catch (Exception ex) { LogService.Log($"AccountManager.DeleteAccount: failed to purge mail.db — {ex.Message}"); }
        foreach (var child in sharedChildren)
        {
            try   { await _localStore.DeleteAccountDataAsync(child.Id); }
            catch (Exception ex) { LogService.Log($"AccountManager.DeleteAccount: failed to purge shared mailbox data — {ex.Message}"); }
        }

        if (account.AuthType is AuthType.OAuth2Microsoft or AuthType.OAuth2Google)
        {
            try   { await _oauth.SignOutAsync(account); }
            catch (Exception ex) { LogService.Log($"AccountManager.DeleteAccount: failed OAuth sign-out — {ex.Message}"); }
        }

        // Purge this account's synced contacts (issue #256) so they don't linger after deletion.
        if (_contactSync != null)
        {
            try   { await _contactSync.RemoveAccountContactsAsync(account.Id); }
            catch (Exception ex) { LogService.Log($"AccountManager.DeleteAccount: failed to remove synced contacts — {ex.Message}"); }
        }

        StatusText = sharedChildren.Count > 0
            ? StringsHelper.Count(sharedChildren.Count, Strings.AccountManagerVm_DeletedWithShared_One, Strings.AccountManagerVm_DeletedWithShared_Other)
            : Strings.AccountManagerVm_Deleted;
    }

    // ── Add shared mailbox (#31) ──────────────────────────────────────────────────
    public AddSharedMailboxViewModel CreateAddSharedMailboxViewModel() =>
        new(Accounts, SelectedAccount?.Id);

    /// <summary>Adds a created shared mailbox to the list and persists it — no credentials to save (it
    /// reads through its parent) — then drives the one-time shared-mailbox consent on the parent. The
    /// manager's close refreshes the main window, which registers the backend and connects the mailbox
    /// (silently, using the consent obtained here). Consent failure never rolls back the add.</summary>
    public async Task CommitNewSharedMailboxAsync(AccountModel sharedMailbox)
    {
        Accounts.Add(sharedMailbox);
        SaveAccountsPreservingConversionMarkers();
        SelectedAccount = sharedMailbox;
        // Result, not Status: the add succeeded and the add window has already closed, so this is the
        // only feedback — it must be spoken even for a user who has AnnounceStatus off (#396 pattern).
        SetStatusOutcome(Strings.AccountManagerVm_SharedAdded);

        // #31: drive the one-time shared-mailbox consent on the PARENT now — silent if already granted
        // (e.g. admin-consented), otherwise the real Microsoft consent window, where the user consents,
        // an admin grants for the org, or it is declined / pending admin approval. On success the grant
        // lands in the shared MSAL cache, so the mailbox connects when the manager closes and the main
        // window reconnects. On failure it stays added but DISCONNECTED (surfaced by its accessible
        // name, per PR 1), self-healing on a later connect once consent lands. Consent is never allowed
        // to roll back the add, and never a silent data loss.
        // Shared-mailbox consent is a Microsoft Graph flow. An IMAP-parent shared mailbox (PR 3, XOAUTH2)
        // must NOT trigger a Graph consent — that would pop a spurious Microsoft sign-in window at a
        // non-Microsoft account. It is added here and stays disconnected until PR 3 wires its access.
        var parent = Accounts.FirstOrDefault(a => a.Id == sharedMailbox.ParentAccountId);
        if (parent is null || parent.BackendKind != BackendKind.MicrosoftGraph) return;
        try
        {
            await _oauth.RequestSharedMailboxConsentAsync(parent);
        }
        catch (Exception ex)
        {
            // Declined / admin-approval pending / offline: the interactive window already showed the
            // user what was needed; the disconnected state carries it from here. Log the message too —
            // for a pending-approval case it is the actionable detail.
            LogService.Log($"Shared mailbox '{sharedMailbox.SharedAddress}': consent not granted on parent " +
                           $"'{parent.AccountLabel}' ({ex.GetType().Name}: {ex.Message}); it will stay " +
                           "disconnected until access is granted.");
        }
    }

    /// <summary>A shared mailbox cannot be the default account (#31, spec §4: default-account semantics
    /// are out — it is credential-less and never the identity a new message composes from). Also guards
    /// the no-selection case, which the command used to accept and no-op.</summary>
    private static bool CanSetDefault(AccountModel? account) => account is { IsShared: false };

    [RelayCommand(CanExecute = nameof(CanSetDefault))]
    private void SetDefault(AccountModel? account)
    {
        if (account == null) return;
        _accountService.SetDefaultAccount(account.Id);
        foreach (var a in Accounts)
            a.IsDefault = a.Id == account.Id;
        // Rebuild the collection so item templates re-evaluate IsDefault bindings.
        var selectedId = SelectedAccount?.Id;
        Accounts = new ObservableCollection<AccountModel>([.. Accounts]);
        SelectedAccount = selectedId.HasValue
            ? Accounts.FirstOrDefault(a => a.Id == selectedId.Value)
            : null;
        StatusText = StringsHelper.Format(Strings.AccountManagerVm_SetAsDefault, account.AccountLabel);
    }
}

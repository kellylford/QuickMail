using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;

namespace QuickMail.ViewModels;

/// <summary>
/// The unified per-account rules list (spec §20.7): one account picker over ALL accounts, and one
/// merged collection of <see cref="UnifiedRuleRow"/> holding both the account's server (Microsoft 365)
/// rules and its client (QuickMail) rules. Replaces the interim two-section layout.
/// <para>
/// This first slice owns the account picker and the merged load. CRUD routing (New classifies and
/// routes; Edit/Delete/toggle go to the matching service; Move is server-only) lands on top of it.
/// </para>
/// </summary>
public partial class UnifiedRulesViewModel : ObservableObject
{
    private readonly IRuleService _clientRules;
    private readonly IServerRuleService? _serverRules;
    private readonly IReadOnlyDictionary<Guid, List<MailFolderModel>>? _foldersByAccount;
    private readonly List<AccountModel> _allAccounts;

    // The main window's whole message list as it was when the Rules Manager opened, for Test Rule —
    // not the selection. Null when there was no list.
    private readonly IReadOnlyList<MailMessageSummary>? _selectedMessagesForTest;

    // "Show field labels in the rules list" — read once at open; a
    // Settings change is picked up next time the manager opens.
    private readonly bool _showFieldLabels;

    // Set when the Rules Manager was opened from a shared mailbox, which the account list leaves out
    // (#678). The status line says so until the user chooses an account themselves.
    private string? _sharedMailboxLabel;

    // Set when a save put the Account list back on the rule's own account (#683), so the status line can say
    // where the rule went: nothing else does, and the list moved without the user choosing it. Shown by that
    // save's reload only.
    private string? _savedToAccountLabel;

    // Set when the user moves the Account list, so the load that follows says how many rules the account
    // has (#734). Cleared by the load that says it; a load superseded by a newer switch leaves it for that one.
    private bool _announceCountOnLoad;

    // Set while the view model moves the Account list itself (a save returning to its rule's account, or a
    // rule made from a message), which is not the user arrowing and says what it has to say its own way.
    private bool _movingAccountForAction;

    // Opened from a shared mailbox, the title names the account shown for the life of the window.
    private readonly bool _openedFromSharedMailbox;

    // Every shared mailbox's label, so a rule template for one can say why it gets no rule.
    private readonly Dictionary<Guid, string> _sharedAccountLabels;

    // The account whose rules the list is showing. It lags the Account list while a switch loads (a
    // Microsoft 365 account's rules come from the server), so an action on a listed rule uses this rather
    // than the selection: a rule acted on in that moment belongs to the account it is listed under.
    private Guid? _rulesAccountId;
    private readonly ISoundService? _sounds;

    public UnifiedRulesViewModel(
        IRuleService clientRules,
        IServerRuleService? serverRules,
        IEnumerable<AccountModel> accounts,
        IReadOnlyDictionary<Guid, List<MailFolderModel>>? foldersByAccount = null,
        Guid? preferredAccountId = null,
        IEnumerable<MailMessageSummary>? selectedMessagesForTest = null,
        IConfigService? configService = null,
        ISoundService? sounds = null)
    {
        _sounds = sounds;
        _clientRules = clientRules;
        _serverRules = serverRules;
        _selectedMessagesForTest = selectedMessagesForTest?.ToList();
        _showFieldLabels = configService?.Load().RuleListShowFieldLabels ?? false;
        _foldersByAccount = foldersByAccount;
        // Shared mailboxes are left out (#678). QuickMail cannot reach a shared mailbox's server-side
        // rules, and a client-side rule there would act, from one person's machine, on mail everyone
        // else reads; its rules belong in Outlook.
        var everyAccount = accounts.ToList();
        _allAccounts = everyAccount.Where(a => !a.IsShared).ToList();
        _sharedAccountLabels = everyAccount.Where(a => a.IsShared)
            .GroupBy(a => a.Id).ToDictionary(g => g.Key, g => g.First().AccountLabel);
        if (preferredAccountId is Guid opened
            && everyAccount.FirstOrDefault(a => a.Id == opened) is { IsShared: true } shared)
        {
            _sharedMailboxLabel = shared.AccountLabel;
            _openedFromSharedMailbox = true;
        }

        AccountOptions = _allAccounts
            .Select(a => new AccountOption { Id = a.Id, DisplayName = a.AccountLabel })
            .ToList();

        // Land on the account the user is currently in. With no current-account context (a view that
        // spans accounts, such as All Inboxes) fall back to the account marked default in Account
        // Manager — the one new rules were created for before the rules windows were unified — and
        // only then to the first. The picker decides the account a new rule belongs to.
        var defaultAccountId = _allAccounts.FirstOrDefault(a => a.IsDefault)?.Id;
        _selectedAccount = AccountOptions.FirstOrDefault(o => o.Id == preferredAccountId)
                           ?? AccountOptions.FirstOrDefault(o => o.Id == defaultAccountId)
                           ?? AccountOptions.FirstOrDefault();
    }

    public List<AccountOption> AccountOptions { get; }

    /// <summary>Shown only when there's a choice to make (a single account needs no picker).</summary>
    public bool ShowAccountSelector => AccountOptions.Count > 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccountSupportsServerRules))]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    private AccountOption? _selectedAccount;

    public ObservableCollection<UnifiedRuleRow> Rules { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditSelected))]
    [NotifyPropertyChangedFor(nameof(CanModifySelected))]
    [NotifyPropertyChangedFor(nameof(CanTestSelected))]
    [NotifyPropertyChangedFor(nameof(ToggleEnabledLabel))]
    [NotifyPropertyChangedFor(nameof(ToggleEnabledName))]
    [NotifyPropertyChangedFor(nameof(DetailText))]
    [NotifyCanExecuteChangedFor(nameof(EditRuleCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteRuleCommand))]
    [NotifyCanExecuteChangedFor(nameof(ToggleEnabledCommand))]
    [NotifyCanExecuteChangedFor(nameof(MoveUpCommand))]
    [NotifyCanExecuteChangedFor(nameof(MoveDownCommand))]
    [NotifyCanExecuteChangedFor(nameof(TestRuleCommand))]
    private UnifiedRuleRow? _selectedRule;

    /// <summary>Enable/Disable button text: "Enable" for a disabled rule, "Disable" for an enabled one.</summary>
    public string ToggleEnabledLabel => SelectedRule?.IsEnabled == true ? Strings.RulesVm_Disable : Strings.RulesVm_Enable;

    /// <summary>The Enable/Disable button's screen reader name, one whole phrase per state so a translation
    /// can word each its own way.</summary>
    public string ToggleEnabledName => SelectedRule?.IsEnabled == true ? Strings.RulesVm_DisableName : Strings.RulesVm_EnableName;

    /// <summary>Detail prose for the selected rule (empty when nothing is selected).</summary>
    public string DetailText => SelectedRule?.DetailText ?? string.Empty;

    [ObservableProperty] private string _statusText = string.Empty;
    [ObservableProperty] private bool _isBusy;

    // ── Events (the View wires these) ───────────────────────────────────────

    /// <summary>Ask the View to open the (modeless) rule editor.</summary>
    public event Action<ServerRuleEditorViewModel>? EditorRequested;

    /// <summary>Ask the View to confirm a delete (message, title) → user's yes/no.</summary>
    public event Func<string, string, bool>? ConfirmDeleteRequested;

    public event Action<string, AnnouncementCategory>? AnnouncementRequested;
    public event Action? FocusSelectedRuleRequested;

    // ── Gating ──────────────────────────────────────────────────────────────

    /// <summary>Edit is allowed for a client rule, or a server rule that's fully representable and not read-only.</summary>
    public bool CanEditSelected => SelectedRule is { } r
        && (r.RunsWhere == RuleRunsWhere.Client || r.Server is { IsFullyEditable: true, IsReadOnly: false });

    /// <summary>Delete/toggle need the rule to be writable (a server read-only rule can't be changed).</summary>
    public bool CanModifySelected => SelectedRule is { } r
        && (r.RunsWhere == RuleRunsWhere.Client || r.Server is { IsReadOnly: false });

    /// <summary>Reorder is server-only (client rules have no execution order) and not at the top.</summary>
    public bool CanMoveUp => SelectedRule is { RunsWhere: RuleRunsWhere.Server, Server.IsReadOnly: false }
        && ServerIndexOf(SelectedRule) > 0;

    public bool CanMoveDown => SelectedRule is { RunsWhere: RuleRunsWhere.Server, Server.IsReadOnly: false }
        && ServerIndexOf(SelectedRule) is var i && i >= 0 && i < ServerRows().Count - 1;

    private List<UnifiedRuleRow> ServerRows() => Rules.Where(r => r.RunsWhere == RuleRunsWhere.Server).ToList();
    private int ServerIndexOf(UnifiedRuleRow? row) => row is null ? -1 : ServerRows().FindIndex(r => ReferenceEquals(r, row));

    // ── Commands ────────────────────────────────────────────────────────────

    [RelayCommand]
    private void NewRule() => OpenNewEditor(ServerRuleEditorViewModel.ForNew());

    /// <summary>Open the New-rule editor prefilled from a message (Ctrl+Shift+T). The prefilled rule
    /// classifies server/client on save exactly like a hand-made New rule.</summary>
    public void NewRuleFromTemplate(MailRule template)
    {
        // Land on the message's account so the rule is scoped to it (the picker may be on another).
        if (template.AccountId is Guid tid)
        {
            // An account the list does not hold, such as a shared mailbox (#678), gets no rule. Opening the
            // editor anyway would scope the rule to whichever account the picker happens to show.
            if (AccountOptions.FirstOrDefault(o => o.Id == tid) is not { } opt)
            {
                // Say why, on the status line (read on demand, and there whether announcements are on or
                // off), rather than coming forward with nothing. The window's account list is taken when
                // it opens, so an account added since is the other way to get here.
                StatusText = _sharedAccountLabels.TryGetValue(tid, out var shared)
                    ? StringsHelper.Format(Strings.RulesVm_SharedMailboxInOutlook, shared)
                    : Strings.RulesVm_AccountNotListed;
                // Paired with a result announcement, as Test and Run on Existing are: the window comes forward
                // with focus where it was, so nothing else would tell anyone who hears results.
                Announce(StatusText, AnnouncementCategory.Result);
                return;
            }
            MoveAccountForAction(opt);
        }
        OpenNewEditor(ServerRuleEditorViewModel.ForNewFromTemplate(template));
    }

    private void OpenNewEditor(ServerRuleEditorViewModel editor)
    {
        if (SelectedAccount?.Id is not Guid accountId) return;
        // Everything the save depends on comes from the account the editor opened on (#683). The editor is
        // modeless, so the Account list stays usable while it is open; classifying by whatever the list
        // showed at save time saved a rule to one account as the other account's kind.
        // One capture, used for both: what the save classifies by, and what the editor gates on. Asked
        // about the account the editor opened ON — two expressions of the same fact are how the Edit
        // path came to gate on the wrong account in the first place (#682, #683).
        var supportsServerRules = SupportsServerRulesForAccount(accountId);
        editor.AccountId = accountId;
        editor.AttachSounds(_sounds);
        editor.AccountSupportsServerRules = supportsServerRules;
        editor.Saved += _ => SaveNewAsync(accountId, supportsServerRules, editor);
        // The editor's messages (a validation error, a refused save) are announced by the editor window, the one
        // the user is in. Passing them on here as well had the Rules Manager behind it say each one again (#701).
        EditorRequested?.Invoke(editor);
    }

    /// <summary>Ask the owner to run client rules over already-cached mail (it owns the local store),
    /// returning what the run looked at and what each rule moved or deleted (#949). The Guid is the account
    /// to scope the run to — this window is one account at a time, so it runs only the account in the
    /// picker, not every account (#493). Server rules run server-side, so this is client-only — same as the
    /// standalone manager (#346).</summary>
    public event Func<Guid?, Task<ExistingMailRunReport>>? RunOnExistingRequested;

    /// <summary>Run on Existing applies the selected account's ENABLED client rules to its Inbox. Disabled
    /// when that account has none — a Graph account whose rules are all server-side has nothing for this
    /// to do, and a greyed control is clearer than one that reports "0 moved" (and matches Test/Edit
    /// gating). Server rules can't be run against existing mail via Graph, so they never count here.</summary>
    public bool CanRunOnExisting =>
        SelectedAccount != null && Rules.Any(r => r.RunsWhere == RuleRunsWhere.Client && r.Client!.IsEnabled);

    [RelayCommand(CanExecute = nameof(CanRunOnExisting))]
    private async Task RunOnExistingAsync()
    {
        // The account whose rules are listed, which is what CanRunOnExisting judged; the selected account
        // until a list has loaded.
        if (RunOnExistingRequested is null || (_rulesAccountId ?? SelectedAccount?.Id) is not Guid listed
            || AccountOptions.FirstOrDefault(o => o.Id == listed) is not { } account) return;
        // Set StatusText as well as announcing: the status line is a visible, F6-reachable surface, so a
        // user running with announcements off still gets the outcome — error included — rather than a
        // button that appears to do nothing.
        StatusText = StringsHelper.Format(Strings.RulesVm_RunningOnExisting, account.DisplayName);
        Announce(StatusText, AnnouncementCategory.Status);
        ExistingMailRunReport report;
        try
        {
            report = await RunOnExistingRequested.Invoke(account.Id);
        }
        catch (Exception ex)
        {
            StatusText = StringsHelper.Format(Strings.RulesVm_RunOnExistingFailed, ex.Message);
            Announce(StatusText, AnnouncementCategory.Result);
            return;
        }
        StatusText = DescribeRunOnExisting(AccountPhrase(account.DisplayName), report);
        Announce(StatusText, AnnouncementCategory.Result);
    }

    /// <summary>How many rules Run on Existing lists by name before summing up the rest, so a long list of rules
    /// still reads as one status line.</summary>
    internal const int MaxRulesNamedInRunReport = 5;

    /// <summary>Run on Existing's result (#949): what it looked at (every enabled client rule for the account, on its
    /// stored Inbox mail, which can be more than the message list shows) and what each rule did, so it is never
    /// mistaken for Test's count. Only rules that moved, deleted or failed on something are named; the rest are in
    /// the rule count. Numbers are grouped for the current culture.</summary>
    internal static string DescribeRunOnExisting(string account, ExistingMailRunReport report)
    {
        if (report.InboxUnavailable)
            return StringsHelper.Format(Strings.RulesVm_RunInboxUnavailable, account);
        var ruleCount = report.Rules.Count;
        if (ruleCount == 0)
            return StringsHelper.Format(Strings.RulesVm_RunNoEnabledRules, account);
        if (report.InspectedCount == 0)
            return StringsHelper.Count(ruleCount, Strings.RulesVm_RunNoStoredMessages_One, Strings.RulesVm_RunNoStoredMessages_Other, account);

        var scope = StringsHelper.Count(report.InspectedCount, Strings.RulesVm_RunScope_One, Strings.RulesVm_RunScope_Other, account);
        var acted = report.Rules.Where(r => r.HasNews).ToList();

        string sentence;
        if (ruleCount == 1)
        {
            var only = report.Rules[0];
            var opening = Ran(only.RuleName, scope);
            if (!only.HasNews) return Sentences(opening, Strings.RulesVm_RunItDidNothing);
            sentence = Sentences(opening, StringsHelper.Format(Strings.RulesVm_RunItDid, Did(only.Moved, only.Deleted, only.Failed, withNoun: true)));
        }
        else
        {
            var start = StringsHelper.Count(ruleCount, Strings.RulesVm_RunRan_One, Strings.RulesVm_RunRan_Other, scope);
            if (acted.Count == 0)
                return Sentences(start, Strings.RulesVm_RunNoneActed);
            if (acted.Count == 1)
            {
                sentence = Sentences(start, StringsHelper.Format(Strings.RulesVm_RunOneActed,
                    Name(acted[0].RuleName), Did(acted[0].Moved, acted[0].Deleted, acted[0].Failed, withNoun: true)));
            }
            else
            {
                var named = acted.Take(MaxRulesNamedInRunReport)
                    .Select(r => StringsHelper.Format(Strings.RulesVm_RunRuleDid, Name(r.RuleName), Did(r.Moved, r.Deleted, r.Failed, withNoun: false)))
                    .ToList();
                var rest = acted.Skip(MaxRulesNamedInRunReport).ToList();
                if (rest.Count > 0)
                    named.Add(StringsHelper.Count(rest.Count, Strings.RulesVm_RunOtherRulesDid_One, Strings.RulesVm_RunOtherRulesDid_Other,
                        Did(rest.Sum(r => r.Moved), rest.Sum(r => r.Deleted), rest.Sum(r => r.Failed), withNoun: false)));
                var list = string.Join(Strings.RulesVm_RunReportSeparator, named);
                var total = report.TotalMoved + report.TotalDeleted > 0
                    ? StringsHelper.Format(Strings.RulesVm_RunTheyDidList, Did(report.TotalMoved, report.TotalDeleted, 0, withNoun: true), list)
                    : StringsHelper.Format(Strings.RulesVm_RunNoneActedList, list);
                sentence = Sentences(start, total);
            }
        }
        // Said once, at the end, wherever a failure is reported.
        return report.TotalFailed > 0 ? Sentences(sentence, Strings.RulesVm_RunLogSaysWhy) : sentence;

        // "moved 1,886 messages and deleted 6", "moved 5 messages, deleted 2 and failed on 1", or without the noun
        // "moved 1,886 and deleted 6". The noun goes on the first number only.
        static string Did(int moved, int deleted, int failed, bool withNoun)
        {
            var parts = new List<string>(3);
            void Add(int count, string one, string other, string oneWithNoun, string otherWithNoun)
            {
                if (count <= 0) return;
                parts.Add(withNoun && parts.Count == 0
                    ? StringsHelper.Count(count, oneWithNoun, otherWithNoun)
                    : StringsHelper.Count(count, one, other));
            }
            Add(moved, Strings.RulesVm_RunMoved_One, Strings.RulesVm_RunMoved_Other,
                Strings.RulesVm_RunMovedMessages_One, Strings.RulesVm_RunMovedMessages_Other);
            Add(deleted, Strings.RulesVm_RunDeleted_One, Strings.RulesVm_RunDeleted_Other,
                Strings.RulesVm_RunDeletedMessages_One, Strings.RulesVm_RunDeletedMessages_Other);
            Add(failed, Strings.RulesVm_RunFailed_One, Strings.RulesVm_RunFailed_Other,
                Strings.RulesVm_RunFailedMessages_One, Strings.RulesVm_RunFailedMessages_Other);
            return JoinAnd(parts);
        }

        // "Ran the techtalk rule on …"; a name that already ends in "rule" doesn't get a second one, as AccountPhrase
        // does for "account", and a rule with no name is just "Ran 1 rule on …".
        static string Ran(string? name, string scope)
        {
            var trimmed = name?.Trim();
            if (string.IsNullOrEmpty(trimmed)) return StringsHelper.Format(Strings.RulesVm_RunRanUnnamed, scope);
            return EndsWithWord(trimmed, Strings.RulesVm_RuleWord)
                ? StringsHelper.Format(Strings.RulesVm_RunRanNamedEndingInRule, QuoteIfAmbiguous(trimmed), scope)
                : StringsHelper.Format(Strings.RulesVm_RunRanNamed, QuoteIfAmbiguous(trimmed), scope);
        }

        static string Name(string? name) => string.IsNullOrWhiteSpace(name) ? Strings.RulesVm_RunUnnamedRule : QuoteIfAmbiguous(name.Trim());
    }

    /// <summary>Two sentences said one after the other, in the UI language's way of joining them.</summary>
    private static string Sentences(string first, string second) => StringsHelper.Format(Strings.MainVm_TwoSentences, first, second);

    /// <summary>"a", "a and b", "a, b and c": the list words come from Strings.resx.</summary>
    internal static string JoinAnd(IReadOnlyList<string> parts) => parts.Count switch
    {
        0 => string.Empty,
        1 => parts[0],
        _ => StringsHelper.Format(Strings.RulesVm_ListAnd, string.Join(Strings.RulesVm_ListSeparator, parts.Take(parts.Count - 1)), parts[^1]),
    };

    /// <summary>Whether <paramref name="text"/> ends in <paramref name="word"/> as a word of its own ("Work rule",
    /// not "Overrule"). The word is the UI language's, so a translation can name its own.</summary>
    private static bool EndsWithWord(string text, string word)
        => word.Length > 0 && text.EndsWith(" " + word, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A rule name as Run on Existing's report writes it: as is, unless it could be read as part of the
    /// report around it, and then in quotation marks. The report joins rules with semicolons and follows each
    /// name with a verb and a count ("techtalk moved 1,886; Newsletters moved 50"), so a name holding one of
    /// those — punctuation that separates clauses, a digit, or the report's own verbs — blurs into it:
    /// "Top 10 moved 5", "Lists; work moved 3". Most rule names are plain words, and quoting every one would
    /// put a pair of marks round each, spoken aloud at some punctuation settings, to fix a problem only these
    /// names have. Curly marks, so a name with a straight quote of its own still reads as one name.
    /// </summary>
    internal static string QuoteIfAmbiguous(string name)
    {
        var ambiguous = name.IndexOfAny(['.', ',', ';', ':']) >= 0
                        || name.Any(char.IsDigit)
                        || ReportWords().Any(w => System.Text.RegularExpressions.Regex.IsMatch(name,
                            @"\b" + System.Text.RegularExpressions.Regex.Escape(w) + @"\b",
                            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant));
        return ambiguous ? StringsHelper.Format(Strings.RulesVm_QuotedRuleName, name) : name;
    }

    // The verbs the report puts after a name, in the UI language: read from the strings the report uses, so a
    // translation's own verbs are the ones a name is checked for.
    private static string[] ReportWords()
        => Strings.RulesVm_RunReportVerbs.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    [RelayCommand(CanExecute = nameof(CanEditSelected))]
    private void EditRule()
    {
        if (_rulesAccountId is not Guid accountId || SelectedRule is not { } row) return;

        var editor = row.RunsWhere == RuleRunsWhere.Server
            ? ServerRuleEditorViewModel.ForEdit(row.Server!)
            : ServerRuleEditorViewModel.ForEditClient(row.Client!);
        if (row.RunsWhere == RuleRunsWhere.Client && NamesFoldersById(accountId))
        {
            // A Graph or POP3 client rule keeps folder ids, and the editor's folder buttons show the name. Before #682
            // no such rule could move or copy, so nothing needed it. (An IMAP rule's folder is already its readable
            // path; see the client-row builder for why it isn't looked up.)
            editor.MoveToFolderName = FolderButtonName(accountId, editor.MoveToFolderId);
            editor.CopyToFolderName = FolderButtonName(accountId, editor.CopyToFolderId);
        }
        else if (row.RunsWhere == RuleRunsWhere.Client && IsImap(accountId))
        {
            // The folder buttons word a special folder as the rules list does; otherwise the raw path.
            if (WordedImapPath(accountId, editor.MoveToFolderId) is { } move) editor.MoveToFolderName = move;
            if (WordedImapPath(accountId, editor.CopyToFolderId) is { } copy) editor.CopyToFolderName = copy;
        }
        editor.AccountId = accountId;
        editor.AttachSounds(_sounds);
        // The rule's OWN account, not whichever one the picker is showing (#683). The editor is modeless
        // and the Account list stays usable behind it, so a row can still be edited a moment after the
        // list moved on — and asking the picker would open a work account's server rule with its Forward
        // and Importance fields greyed out, unchangeable, over a line blaming "this account".
        editor.AccountSupportsServerRules = SupportsServerRulesForAccount(accountId);
        // Not passed on: the editor window announces its own messages (#701, see OpenNewEditor).
        editor.Saved += _ => row.RunsWhere == RuleRunsWhere.Server
            ? SaveEditedServerAsync(accountId, row.Server!, editor)
            : SaveEditedClientAsync(accountId, row.Client!, editor);
        EditorRequested?.Invoke(editor);
    }

    [RelayCommand(CanExecute = nameof(CanModifySelected))]
    private async Task ToggleEnabledAsync(CancellationToken ct)
    {
        if (_rulesAccountId is not Guid accountId || SelectedRule is not { } row) return;

        bool newState;
        string? error = null;
        if (row.RunsWhere == RuleRunsWhere.Server)
        {
            var rule = row.Server!;
            newState = !rule.IsEnabled;
            error = await RunServerWriteAsync(async () =>
            {
                await _serverRules!.SetEnabledAsync(accountId, rule.Id, newState, ct);
                rule.IsEnabled = newState;
            }, rule.Id);
        }
        else
        {
            var rule = row.Client!;
            newState = !rule.IsEnabled;
            error = ChangeClientRules(all =>
            {
                if (all.FirstOrDefault(r => r.Id == rule.Id) is { } stored) stored.IsEnabled = newState;
            });
            if (error is null) await ReloadAndReselectAsync(clientId: rule.Id, ct: ct);
            // The row holds the cached rule itself, so a write that failed after the change ran left it showing
            // the new state, and pressing Space again would have "retried" the opposite way. Put it back. (When
            // the load failed the change never ran, and this sets what was already there.)
            else rule.IsEnabled = !newState;
        }
        // A failed Graph write returns its message; don't announce success over it.
        Announce(error ?? (newState ? Strings.RulesVm_RuleEnabled : Strings.RulesVm_RuleDisabled), AnnouncementCategory.Result);
    }

    [RelayCommand(CanExecute = nameof(CanModifySelected))]
    private async Task DeleteRuleAsync(CancellationToken ct)
    {
        if (_rulesAccountId is not Guid accountId || SelectedRule is not { } row) return;

        var confirmed = ConfirmDeleteRequested?.Invoke(
            StringsHelper.Format(Strings.RulesVm_DeleteQuestion, row.Name), Strings.RulesVm_DeleteTitle) ?? false;
        if (!confirmed) return;

        // Remember where the deleted row sat so focus lands on a neighbour, not nowhere.
        var index = Rules.IndexOf(row);

        string? error = null;
        if (row.RunsWhere == RuleRunsWhere.Server)
            // Reload ourselves (with the fallback index) rather than letting the write re-select by a
            // now-gone id and strand the selection.
            error = await RunServerWriteAsync(
                () => _serverRules!.DeleteAsync(accountId, row.Server!.Id, ct), reloadOnSuccess: false);
        else
            error = ChangeClientRules(all => all.RemoveAll(r => r.Id == row.Client!.Id));

        if (error is null) await ReloadAndReselectAsync(fallbackIndex: index, ct: ct);
        Announce(error ?? Strings.RulesVm_RuleDeleted, AnnouncementCategory.Result);
    }

    [RelayCommand(CanExecute = nameof(CanMoveUp))]
    private Task MoveUpAsync(CancellationToken ct) => MoveServerAsync(-1, ct);

    [RelayCommand(CanExecute = nameof(CanMoveDown))]
    private Task MoveDownAsync(CancellationToken ct) => MoveServerAsync(+1, ct);

    /// <summary>Test applies only to a CLIENT rule: a server rule runs in Exchange, so there is nothing
    /// local to test it against. Disabled for a server row (and when nothing is selected), consistent
    /// with how Edit/Delete/Move disable for a read-only server rule — a greyed control beats one that,
    /// for a user running with announcements off, does nothing perceptible when pressed.</summary>
    public bool CanTestSelected => SelectedRule is { RunsWhere: RuleRunsWhere.Client };

    // Run the selected client rule against the messages currently in the main window and report the
    // match count.
    [RelayCommand(CanExecute = nameof(CanTestSelected))]
    private void TestRule()
    {
        if (SelectedRule is not { RunsWhere: RuleRunsWhere.Client } row) return;   // defensive; CanExecute gates it

        var list = _selectedMessagesForTest?.ToList() ?? [];
        if (list.Count == 0)
        {
            StatusText = Strings.RulesVm_TestListEmpty;
            Announce(StatusText, AnnouncementCategory.Result);
            return;
        }

        // A client rule acts only on its own account's mail, so it is tested only against that (#687). The
        // list can hold several accounts' messages: All Inboxes, or a shared mailbox's folder, which opens
        // this window on another account (#678).
        var accountId = row.Client!.AccountId ?? SelectedAccount?.Id;
        // Named from the account being tested, not the list's selection, which can already be moving to
        // another account. "for the … account" rather than "from …": an account with no name of its own is
        // labelled by its address, and "messages from me@example.com" would read as a sender.
        var account = AccountPhrase(AccountOptions.FirstOrDefault(o => o.Id == accountId)?.DisplayName ?? SelectedAccount?.DisplayName);
        var messages = list.Where(m => m.AccountId == accountId).ToList();
        if (messages.Count == 0)
        {
            StatusText = StringsHelper.Format(Strings.RulesVm_TestNoMessagesForAccount, account);
            Announce(StatusText, AnnouncementCategory.Result);
            return;
        }

        var matched = _clientRules.TestRule(row.Client!, messages).Count;
        StatusText = DescribeTest(account, matched, messages.Count);
        Announce(StatusText, AnnouncementCategory.Result);
    }

    /// <summary>Test's result (#949). "This rule" and "the message list" say what it measured: the one selected rule,
    /// against the messages the main window's list shows for the account — not the stored Inbox, and not every rule,
    /// which is what Run on Existing uses. Numbers are grouped for the current culture.</summary>
    internal static string DescribeTest(string account, int matched, int total) => total == 1
        ? StringsHelper.Format(matched == 1 ? Strings.RulesVm_TestMatchesTheOnly : Strings.RulesVm_TestDoesNotMatchTheOnly, account)
        : StringsHelper.Count(total, Strings.RulesVm_TestMatches_One, Strings.RulesVm_TestMatches_Other, matched, account);

    /// <summary>"the Work account", for Test's result. A label that already ends in "account" does not get a
    /// second one: "the Work Account", not "the Work Account account".</summary>
    internal static string AccountPhrase(string? label)
    {
        var name = label?.Trim();
        if (string.IsNullOrEmpty(name)) return Strings.RulesVm_ThisAccount;
        var word = Strings.RulesVm_AccountWord;
        return word.Length > 0 && name.EndsWith(word, StringComparison.OrdinalIgnoreCase)
            ? StringsHelper.Format(Strings.RulesVm_TheAccountEndingInAccount, name)
            : StringsHelper.Format(Strings.RulesVm_TheAccount, name);
    }

    // ── Save routing ────────────────────────────────────────────────────────

    private async Task<string?> SaveNewAsync(Guid accountId, bool supportsServerRules, ServerRuleEditorViewModel editor)
    {
        var kind = editor.Classify(supportsServerRules);
        if (kind.IsConflict) return kind.ConflictError;   // editor shows it and stays open

        if (kind.Kind == RuleRunsWhere.Server)
        {
            var model = editor.ToModel();
            // Re-select the created rule — its id only exists on CreateAsync's return, so route
            // through the value-returning overload (otherwise nothing is selected and focus strands).
            return await RunServerWriteAsync(
                async () =>
                {
                    // After every rule already on the account it is created for (#683). Once the Account list
                    // has moved on, the rows on screen are another account's, and a count of those could put the
                    // rule ahead of ones that stop processing. Graph rejects sequence 0.
                    var existing = SelectedAccount?.Id == accountId
                        ? ServerRows().Select(r => r.Server!).ToList()
                        : (await _serverRules!.ListAsync(accountId)).ToList();
                    model.Sequence = existing.Select(r => r.Sequence).DefaultIfEmpty(0).Max() + 1;
                    var created = await _serverRules!.CreateAsync(accountId, model);
                    ReturnToAccount(accountId);
                    return created;
                },
                created => created.Id, reloadOnSuccess: true);
        }

        // Client rule — persist. Whether we say so depends on the account (#550):
        //  • On an account that supports server rules, a rule landing client-side is a surprise — the
        //    status line says this account *also* runs rules in the cloud, yet this one won't (it uses a
        //    client-only action like Mark as unread). So announce it. A non-blocking Announce (Result —
        //    honors AnnounceResults), not the old modal: the rules window is now the one every account
        //    uses, and a focus-stealing dialog on each such save doesn't belong there.
        //  • On a client-only account (IMAP / personal Graph) every rule is a client-side rule, and the
        //    status line says so on every load — "N rules, client-side only", or the mode outright when
        //    there are none — so a per-save notice would just be chatter. Stay silent.
        var rule = editor.ToClientRule(accountId);
        if (CopyingIntoTheInbox(accountId, rule) is { } loop) return loop;        // editor shows it and stays open
        if (ChangeClientRules(all => all.Add(rule)) is { } error) return error;   // editor shows it and stays open
        if (supportsServerRules)
            Announce(Strings.RulesVm_SavingAsClientRule, AnnouncementCategory.Result);
        ReturnToAccount(accountId);
        await ReloadAndReselectAsync(clientId: rule.Id);
        return null;
    }

    private async Task<string?> SaveEditedServerAsync(Guid accountId, ServerRuleModel original, ServerRuleEditorViewModel editor)
    {
        // Editing preserves the kind: a server rule stays a server rule (spec §20.6). The server has no way
        // to express a client-only action, and sending the rule anyway dropped it without a word (#684), so
        // refuse the save and name what to remove — the mirror of the client-side check below.
        if (editor.ServerEditError is { } error) return error;
        return await RunServerWriteAsync(
            async () =>
            {
                await _serverRules!.UpdateAsync(accountId, editor.ToModel());
                ReturnToAccount(accountId);
            },
            reloadOnSuccess: true, selectServerId: original.Id);
    }

    /// <summary>
    /// Puts the Account list back on the account a saved rule belongs to, so the reload that follows shows
    /// it and selects it. The editor is modeless and the list stays usable while it is open; without this, a
    /// rule saved after the list moved on appeared nowhere and left nothing selected (#683).
    /// </summary>
    private void ReturnToAccount(Guid accountId)
    {
        if (SelectedAccount?.Id != accountId && AccountOptions.FirstOrDefault(o => o.Id == accountId) is { } option)
        {
            MoveAccountForAction(option);
            // After the switch, whose change handler clears it: this change is the save's, not the user's.
            _savedToAccountLabel = option.DisplayName;
        }
    }

    private async Task<string?> SaveEditedClientAsync(Guid accountId, MailRule original, ServerRuleEditorViewModel editor)
    {
        // Editing preserves the kind: a client rule stays a client rule (spec §20.6). If the edits made
        // it un-representable as a client rule, block rather than silently convert.
        if (editor.ClientEditError is { } clientError) return clientError;

        var updated = editor.ToClientRule(accountId);
        updated.Id = original.Id;                          // preserve identity
        if (CopyingIntoTheInbox(accountId, updated) is { } loop) return loop;
        var error = ChangeClientRules(all =>
        {
            var i = all.FindIndex(r => r.Id == updated.Id);
            if (i >= 0) all[i] = updated; else all.Add(updated);
        });
        if (error is not null) return error;               // editor shows it and stays open
        ReturnToAccount(accountId);
        await ReloadAndReselectAsync(clientId: updated.Id);
        return null;
    }

    private async Task MoveServerAsync(int delta, CancellationToken ct)
    {
        if (_rulesAccountId is not Guid accountId || SelectedRule?.Server is not { } rule) return;

        var order = ServerRows().Select(r => r.Server!).ToList();
        var from = order.FindIndex(r => ReferenceEquals(r, rule));
        var to = from + delta;
        if (from < 0 || to < 0 || to >= order.Count) return;
        (order[from], order[to]) = (order[to], order[from]);

        var error = await RunServerWriteAsync(
            () => _serverRules!.ReorderAsync(accountId, order, ct), reloadOnSuccess: true, selectServerId: rule.Id);
        // An action outcome is a Result, not background Status (which users can silence).
        Announce(error ?? (delta < 0 ? Strings.RulesVm_MovedUp : Strings.RulesVm_MovedDown), AnnouncementCategory.Result);
    }

    // ── Client-rule persistence (rules.json via IRuleService) ────────────────

    /// <summary>
    /// Loads every client-side rule, applies <paramref name="change"/> and saves them back. Returns null on
    /// success, or why it couldn't — also put on the status line, for anyone who doesn't hear results.
    /// <para>
    /// A rules file that can't be read is left as it is (#700). The save is refused rather than made over
    /// an empty list, which would have replaced every rule in the file with this one change.
    /// </para>
    /// </summary>
    private string? ChangeClientRules(Action<List<MailRule>> change)
    {
        try
        {
            var all = _clientRules.LoadRules();
            change(all);
            _clientRules.SaveRules(all);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogService.Log("UnifiedRules: client rule write failed", ex);
            var failed = StringsHelper.Format(Strings.RulesVm_ClientSaveFailed, Terminated(ex.Message));
            StatusText = ex is RulesFileUnreadableException ? Sentences(failed, Strings.RulesVm_RulesFileLeftAsIs) : failed;
            return StatusText;
        }
    }

    // ── Server-write plumbing ───────────────────────────────────────────────

    /// <summary>
    /// Runs a Graph write, translating a consent refusal into the admin-directed path and surfacing
    /// other failures instead of swallowing them. Returns null on success or a message on failure.
    /// On success it reloads the list (server ids change) and re-selects the target.
    /// </summary>
    private Task<string?> RunServerWriteAsync(
        Func<Task> write, string? selectServerId = null, bool reloadOnSuccess = true)
        => RunServerWriteAsync<object?>(
            async () => { await write(); return null; },
            _ => selectServerId, reloadOnSuccess);

    /// <summary>
    /// As above, for a write that returns a value — e.g. <see cref="IServerRuleService.CreateAsync"/>
    /// hands back the created rule, whose new id is the only place to learn what to re-select.
    /// <paramref name="selectIdFromResult"/> maps the result to the server id to land on.
    /// </summary>
    private async Task<string?> RunServerWriteAsync<T>(
        Func<Task<T>> write, Func<T, string?> selectIdFromResult, bool reloadOnSuccess = true)
    {
        IsBusy = true;
        try
        {
            var result = await write();
            if (reloadOnSuccess) await ReloadAndReselectAsync(serverId: selectIdFromResult(result));
            return null;
        }
        catch (ServerRuleConsentRequiredException ex)
        {
            // Returned, so the caller says it as a Result — the action's outcome. It was also raised for the window to
            // speak as a Hint, so every refusal was heard twice (#701).
            StatusText = ex.Message;
            LogService.Log("UnifiedRules: blocked by missing permission");
            return ex.Message;
        }
        catch (Exception ex)
        {
            StatusText = ex.Message.Contains("ErrorNotSupportedMessageRule", StringComparison.OrdinalIgnoreCase)
                ? Strings.RulesVm_EditInOutlook
                : ex.Message;
            LogService.Log("UnifiedRules: server write failed", ex);
            return StatusText;
        }
        finally { IsBusy = false; }
    }

    /// <summary>Reloads the account's rules and re-selects a rule by server id or client id, then
    /// asks the View to return focus to it.</summary>
    private async Task ReloadAndReselectAsync(
        string? serverId = null, Guid? clientId = null, int? fallbackIndex = null, CancellationToken ct = default)
    {
        await RefreshCoreAsync(ct);
        _savedToAccountLabel = null;   // said once, by the save's own reload; a later reload has nothing to add
        SelectedRule = Rules.FirstOrDefault(r =>
            (serverId != null && r.Server?.Id == serverId) ||
            (clientId != null && r.Client?.Id == clientId));
        // Nothing matched (e.g. after a delete — the id is gone): land on the neighbour that took the
        // deleted row's slot, so focus and the enabled/disabled buttons don't strand.
        if (SelectedRule is null && fallbackIndex is int idx && Rules.Count > 0)
            SelectedRule = Rules[Math.Clamp(idx, 0, Rules.Count - 1)];
        if (SelectedRule is not null) FocusSelectedRuleRequested?.Invoke();
    }

    private void Announce(string text, AnnouncementCategory category) => AnnouncementRequested?.Invoke(text, category);

    /// <summary>
    /// True when the selected account is a <em>work or school</em> Microsoft 365 (Graph) account, so it
    /// can carry server-side rules. Drives which rules load, and how a New rule is classified/routed.
    ///
    /// Personal Microsoft (Graph) accounts are excluded (#541): server rules run on
    /// <c>MailboxSettings.ReadWrite</c>, which <see cref="OAuthService.GraphMailScopesPersonal"/>
    /// deliberately omits as an org-only capability — so offering them to a personal account only
    /// yields a 403 that surfaces as a meaningless "ask your administrator" for a mailbox with no admin.
    /// Personal accounts use client-side rules only, the same as any non-server-rules account.
    ///
    /// Uses <see cref="OAuthService.ResolveIsPersonalMicrosoftAccount"/> (flag, else the domain guess),
    /// the same resolution scope selection uses, so an undetected personal account is caught too.
    /// </summary>
    public bool AccountSupportsServerRules
        => _serverRules != null
           && SelectedAccountModel is { } acct
           && SupportsServerRules(acct);

    /// <summary>
    /// The same question as <see cref="AccountSupportsServerRules"/>, asked about a named account rather
    /// than the one the picker is showing. What the editor is gated on, because a rule belongs to the
    /// account it was listed under and the list can move on while the modeless editor is open (#683).
    /// </summary>
    private bool SupportsServerRulesForAccount(Guid accountId)
        => _serverRules != null
           && _allAccounts.FirstOrDefault(a => a.Id == accountId) is { } acct
           && SupportsServerRules(acct);

    /// <summary>
    /// Whether <paramref name="account"/> is the kind that can carry server-side rules: a
    /// <em>work or school</em> Microsoft 365 (Graph) account. Personal Graph accounts are excluded
    /// for the reason spelt out on <see cref="AccountSupportsServerRules"/>.
    /// <para>
    /// The pure per-account capability test, factored out so it reads the same everywhere and
    /// <see cref="AccountSupportsServerRules"/> (which also requires a live server-rule service) is its
    /// one caller today. Since #550 there is a single rules window for every account, so the old
    /// window-chooser that this once had to agree with is gone — but keeping the capability question in
    /// one named place is still the right shape.
    /// </para>
    /// </summary>
    public static bool SupportsServerRules(AccountModel account)
        => account.BackendKind == BackendKind.MicrosoftGraph
           && !OAuthService.ResolveIsPersonalMicrosoftAccount(account);

    private AccountModel? SelectedAccountModel
        => _allAccounts.FirstOrDefault(a => a.Id == SelectedAccount?.Id);

    partial void OnSelectedAccountChanged(AccountOption? value)
    {
        // Choosing an account answers the shared-mailbox notice: it was about where the window opened.
        _sharedMailboxLabel = null;
        _savedToAccountLabel = null;
        _announceCountOnLoad = !_movingAccountForAction;
        RefreshCommand.ExecuteAsync(null).LogFaults("UnifiedRules: account-change refresh");
    }

    private void MoveAccountForAction(AccountOption option)
    {
        _movingAccountForAction = true;
        try { SelectedAccount = option; }
        finally { _movingAccountForAction = false; }
    }

    /// <summary>
    /// Loads the selected account's rules into one list: server rules first (in execution order),
    /// then client rules. A server-load failure never hides the client rules — they load in their own
    /// scope (the standard fetch pattern in ARCHITECTURE.md).
    /// </summary>
    private CancellationTokenSource? _refreshCts;

    // The account-context refresh (initial open + every account switch, via RefreshCommand).
    [RelayCommand]
    private Task RefreshAsync(CancellationToken ct) => RefreshCoreAsync(ct);

    private async Task RefreshCoreAsync(CancellationToken ct)
    {
        if (SelectedAccount?.Id is not Guid accountId)
        {
            Rules.Clear();
            _rulesAccountId = null;
            StatusText = string.Empty;
            OnPropertyChanged(nameof(CanRunOnExisting));
            RunOnExistingCommand.NotifyCanExecuteChanged();
            return;
        }

        // Supersede any in-flight refresh so two loads can't interleave (arrow through the account
        // picker on a slow connection and the list could end up showing a mix), and a load can't
        // outlive the window (the View cancels this on close via CancelPendingLoad).
        var previous = _refreshCts;
        _refreshCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        previous?.Cancel();
        previous?.Dispose();
        var token = _refreshCts.Token;

        IsBusy = true;
        try
        {
            var rows = new List<UnifiedRuleRow>();
            var failures = new List<string>();
            // Which half failed, so the status line counts only what actually loaded (#679).
            var serverFailed = false;
            var clientFailed = false;

            // Server rules — Graph accounts only. Isolated so a Graph/network failure still lets the
            // client rules below load.
            if (AccountSupportsServerRules && _serverRules is not null)
            {
                try
                {
                    var server = await _serverRules.ListAsync(accountId, token);
                    // Graph returns folder ids, not names; resolve them from the folder cache so the
                    // prose reads "move to Deleted Items" rather than "another folder". Only fill an
                    // empty name — a name the editor already set is left as-is.
                    foreach (var r in server)
                    {
                        if (string.IsNullOrWhiteSpace(r.MoveToFolderName))
                            r.MoveToFolderName = ResolveFolderName(accountId, r.MoveToFolderId);
                        if (string.IsNullOrWhiteSpace(r.CopyToFolderName))
                            r.CopyToFolderName = ResolveFolderName(accountId, r.CopyToFolderId);
                    }
                    rows.AddRange(server.Select(r => UnifiedRuleRow.ForServer(r, _showFieldLabels)));
                }
                catch (OperationCanceledException) { return; }   // superseded — leave state untouched
                catch (Exception ex)
                {
                    serverFailed = true;
                    failures.Add(StringsHelper.Format(Strings.RulesVm_ServerLoadFailed, ex.Message));
                    LogService.Log("UnifiedRules: server load failed", ex);
                }
            }

            // Client rules for this account (per-account since #364).
            try
            {
                var client = _clientRules.LoadRules().Where(r => r.AccountId == accountId);
                // Resolve a folder name only for an account whose TargetFolder is an opaque id (Graph, POP3).
                // An IMAP TargetFolder is already the readable folder path, and resolving it to the leaf
                // DisplayName would collapse "Work/Archive" and "Personal/Archive" to the same "Archive".
                // So it is resolved only to word a special folder in it as the tree does (WordedImapPath,
                // the whole path); otherwise the raw path stays (the ForClient fallback).
                var byId = NamesFoldersById(accountId);
                var imap = IsImap(accountId);
                string? Display(string? folder) =>
                    byId ? ResolveFolderName(accountId, folder) : imap ? WordedImapPath(accountId, folder) : null;
                rows.AddRange(client.Select(r => UnifiedRuleRow.ForClient(r, _showFieldLabels,
                    r.Does(RuleAction.MoveToFolder) ? Display(r.TargetFolder) : null,
                    folderIsOpaque: IsOpaqueFolderId(accountId, r.TargetFolder) || IsOpaqueFolderId(accountId, r.CopyTargetFolder),
                    copyFolderDisplay: r.Does(RuleAction.CopyToFolder) ? Display(r.CopyTargetFolder) : null)));
            }
            catch (Exception ex)
            {
                clientFailed = true;
                failures.Add(StringsHelper.Format(Strings.RulesVm_ClientLoadFailed, ex.Message));
                LogService.Log("UnifiedRules: client load failed", ex);
            }

            if (token.IsCancellationRequested) return;   // a newer refresh (or a close) won the race

            Rules.Clear();
            foreach (var row in rows) Rules.Add(row);
            _rulesAccountId = accountId;

            // Run on Existing enables/disables with the account's enabled client-rule set, which just
            // changed. (Every write path — toggle, add, delete, account switch — routes through here.)
            OnPropertyChanged(nameof(CanRunOnExisting));
            RunOnExistingCommand.NotifyCanExecuteChanged();

            // Open on an actionable, readable first rule: select it so the detail pane populates and
            // the list has a selection (re-selection after a write is handled by ReloadAndReselect).
            if (SelectedRule is null || !Rules.Contains(SelectedRule))
                SelectedRule = Rules.FirstOrDefault();

            // A load failure must survive to the status line — otherwise "couldn't reach Graph" reads
            // as "this account has no server rules", which invites the wrong next action.
            var status = BuildStatus(rows, failures, AccountSupportsServerRules, serverFailed, clientFailed);
            if (SharedMailboxPreamble() is { Length: > 0 } preamble) status = Sentences(preamble, status);
            if (_savedToAccountLabel is { } savedTo) status = Sentences(StringsHelper.Format(Strings.RulesVm_RuleSavedTo, savedTo), status);
            StatusText = status;

            // Moving through the Account list says each account's rule count (#734), which used to be heard
            // only by moving on to the list. The count, not the whole status line: the mode clause spoken on
            // every account read as a contradiction when passing between kinds (#550), and it is still on
            // the status line. A failed load is said whole, so it can't pass for "no rules".
            if (_announceCountOnLoad)
            {
                _announceCountOnLoad = false;
                Announce(failures.Count > 0 ? StatusText : CountSentence(rows, AccountSupportsServerRules),
                    AnnouncementCategory.Status);
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Cancels any in-flight load. The View calls this on close so a slow Graph fetch can't
    /// complete and write into a window that's gone.</summary>
    public void CancelPendingLoad() => _refreshCts?.Cancel();

    /// <summary>
    /// Raised by <see cref="ApplyFolderRenameAsync"/> for each open rule editor to follow, so a rule
    /// being edited cannot be saved back with the folder's old name (#1083).
    /// </summary>
    public event Action<FolderRename>? FolderRenamed;

    /// <summary>
    /// Follows a folder renamed while this window is open (#1083). rules.json has already been
    /// rewritten by the rename; this tells any open editor, and reloads the list when it shows that
    /// account, so each rule reads with the folder's new name. Selection is kept; focus is not moved,
    /// since the user is most likely in the window the rename was made from.
    /// </summary>
    public async Task ApplyFolderRenameAsync(FolderRename rename)
    {
        FolderRenamed?.Invoke(rename);
        if ((_rulesAccountId ?? SelectedAccount?.Id) != rename.AccountId) return;

        var serverId = SelectedRule?.Server?.Id;
        var clientId = SelectedRule?.Client?.Id;
        await RefreshCoreAsync(CancellationToken.None);
        SelectedRule = Rules.FirstOrDefault(r =>
                           (serverId != null && r.Server?.Id == serverId) ||
                           (clientId != null && r.Client?.Id == clientId))
                       ?? SelectedRule;
    }

    /// <summary>
    /// The human-readable name for a folder id in <paramref name="accountId"/>'s folder cache, or null
    /// when it can't be resolved (no cache for the account, or the id isn't in it). Both a Graph server
    /// rule (<see cref="ServerRuleModel.MoveToFolderId"/>) and a Graph client rule
    /// (<see cref="MailRule.TargetFolder"/>) store an opaque id (e.g. "AQMkAD…"); looking it up here lets
    /// the rule prose read "move to Deleted Items" rather than the id. Null lets the caller keep whatever
    /// fallback prose it has. Callers pass only Graph and POP3 folder ids: an IMAP TargetFolder is already
    /// the readable path and the client-row builder deliberately does not resolve it (see there).
    /// <para>A POP3 folder of the user's own reads as its path ("Inbox/Lists"), since two can share a name
    /// under different parents (#794) — the same collapse the IMAP note above refuses. Graph keeps its leaf
    /// name, as it always has.</para>
    /// </summary>
    private string? ResolveFolderName(Guid accountId, string? folderId)
    {
        if (string.IsNullOrWhiteSpace(folderId)
            || _foldersByAccount is null
            || !_foldersByAccount.TryGetValue(accountId, out var folders))
            return null;
        var match = folders.FirstOrDefault(f => f.FullName == folderId);
        if (string.IsNullOrWhiteSpace(match?.DisplayName)) return null;
        if (!IsLocalFolderId(folderId)) return match.ShownName;

        var byId = folders.GroupBy(f => f.FullName, StringComparer.Ordinal)
                          .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        return FolderPaths.Build(match, byId);
    }

    /// <summary>
    /// An IMAP rule's folder path as the folder tree words it ("Postvak IN.Archief" in Dutch for
    /// "INBOX.Archive"), or null to keep the raw path the rule stores. Null when the folder isn't in
    /// the account's list, and whenever the path reads the same but for the Inbox's own name, so the
    /// rules list is exactly as before unless a special folder is worded: always in English.
    /// </summary>
    private string? WordedImapPath(Guid accountId, string? folderId)
    {
        if (string.IsNullOrWhiteSpace(folderId)
            || _foldersByAccount is null
            || !_foldersByAccount.TryGetValue(accountId, out var folders))
            return null;
        var byId = folders.GroupBy(f => f.FullName, StringComparer.Ordinal)
                          .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        if (!byId.TryGetValue(folderId, out var match) || match.IsHeader) return null;
        var built = FolderPaths.Build(match, byId);
        return string.Equals(built, FolderPaths.FriendlyInbox(folderId), StringComparison.Ordinal) ? null : built;
    }

    private bool IsImap(Guid accountId)
        => _allAccounts.FirstOrDefault(a => a.Id == accountId)?.BackendKind == BackendKind.ImapSmtp;

    /// <summary>
    /// What a Graph or POP3 client rule's folder button says: the folder's name; "another folder" when an opaque
    /// id can't be resolved — not synced yet, or drifted (#366) — which is what the rules list says for the same
    /// folder, and never the raw "AQMkAD…" or "folder-…"; a POP3 built-in name ("Trash") as itself; and null, so
    /// the button reads "Choose folder…", when the rule names no folder.
    /// </summary>
    private string? FolderButtonName(Guid accountId, string? folderId)
        => string.IsNullOrWhiteSpace(folderId) ? null
         : ResolveFolderName(accountId, folderId)
           ?? (IsOpaqueFolderId(accountId, folderId) ? Strings.RulesVm_AnotherFolder : folderId);

    /// <summary>A POP3 folder the user made (#794): filed under a generated id, never a readable name.</summary>
    private static bool IsLocalFolderId(string? folderId)
        => folderId?.StartsWith(Pop3MailService.LocalFolderPrefix, StringComparison.Ordinal) == true;

    /// <summary>Whether <paramref name="folderId"/> is an id no one should be shown: any Graph folder, or a
    /// POP3 folder of the user's own. A POP3 built-in target ("Inbox", "Trash") is its own readable name.</summary>
    private bool IsOpaqueFolderId(Guid accountId, string? folderId)
        => (_allAccounts.FirstOrDefault(a => a.Id == accountId)?.BackendKind == BackendKind.MicrosoftGraph
            && !string.IsNullOrWhiteSpace(folderId))
           || IsLocalFolderId(folderId);

    /// <summary>
    /// Why a client-side rule that copies into the account's own Inbox can't be saved, or null when it doesn't do
    /// that. Client rules run on the Inbox, so the copy lands exactly where the rule looks: the next sync reads it as
    /// new mail, the same rule matches it and copies it again, and the mailbox fills (#682). A server-side rule is
    /// unaffected — the server doesn't re-run its rules over what they produce — which is why this is checked here,
    /// where the rule is known to be a client one, rather than in the shared editor. The rule engine skips such a copy
    /// as well, for a rule that acquires the target afterwards.
    /// </summary>
    private string? CopyingIntoTheInbox(Guid accountId, MailRule rule)
    {
        if (!rule.Does(RuleAction.CopyToFolder) || string.IsNullOrWhiteSpace(rule.CopyTargetFolder)) return null;
        if (_foldersByAccount is null || !_foldersByAccount.TryGetValue(accountId, out var folders)) return null;

        var inbox = folders.FirstOrDefault(f => f.Kind == SpecialFolderKind.Inbox
                                                || f.FullName.Equals("INBOX", StringComparison.OrdinalIgnoreCase));
        if (inbox is null || !string.Equals(inbox.FullName, rule.CopyTargetFolder, StringComparison.Ordinal)) return null;

        return Strings.RulesVm_CopyIntoInbox;
    }

    /// <summary>
    /// Whether the account's client rules name folders by an opaque id rather than a readable path: a
    /// Microsoft 365 (Graph) account, and a POP3 account, whose own folders are filed under ids too
    /// (#794). Without the lookup the rules list read "move to folder-dcd5c1a2…" aloud.
    /// </summary>
    private bool NamesFoldersById(Guid accountId)
        => _allAccounts.FirstOrDefault(a => a.Id == accountId)?.BackendKind
               is BackendKind.MicrosoftGraph or BackendKind.Pop3Smtp;

    /// <summary>
    /// What kinds of rule this account can hold, said outright.
    /// <para>
    /// This used to be an <see cref="AnnouncementCategory.Hint"/> spoken on every account-context load,
    /// which meant arrowing down the account picker spoke a sentence per account it passed through
    /// (#550). The status line is an F6 stop, deliberately read on demand rather than made a live
    /// region, so putting it here keeps the information available without pushing it at anyone.
    /// </para>
    /// </summary>
    /// <remarks>Names its subject rather than opening with "It": the clause is appended to a count and
    /// to a load failure, and after "Couldn't load server-side rules: …" the nearest noun an "It" could attach
    /// to is <em>server rules</em>.</remarks>
    internal static string ModeClause(bool supportsServerRules)
        => supportsServerRules
            ? Strings.RulesVm_ModeServerAndClient
            : Strings.RulesVm_ModeClientOnly;

    /// <summary>The status line for an account with no rules: there are none to count, so the mode is
    /// the whole message.</summary>
    internal static string NoRulesStatus(bool supportsServerRules)
        => Sentences(CountSentence([], supportsServerRules), ModeClause(supportsServerRules));

    /// <summary>
    /// The window's title. Opened from a shared mailbox it names the account shown (#678): with one account
    /// there is no Account list to focus, and focus lands on that account's first rule, so the title is
    /// what says whose rules these are as the window opens.
    /// </summary>
    public string WindowTitle => _openedFromSharedMailbox && SelectedAccount is { } shown
        ? StringsHelper.Format(Strings.RulesVm_TitleForAccount, shown.DisplayName)
        : Strings.RulesVm_Title;

    /// <summary>
    /// The sentence that opens the status line when the Rules Manager was opened from a shared mailbox
    /// (#678): its rules are managed in Outlook, and the window is showing another account instead.
    /// Empty otherwise, and once the user has chosen an account.
    /// </summary>
    internal string SharedMailboxPreamble()
        => _sharedMailboxLabel is { } label
            ? StringsHelper.Format(Strings.RulesVm_SharedMailboxShowingInstead, label, SelectedAccount?.DisplayName)
            : string.Empty;

    /// <summary>Ends a fragment with a full stop so the next sentence can be appended to it. Exception
    /// messages are the input here and are inconsistent about their own punctuation.</summary>
    private static string Terminated(string fragment)
    {
        var t = fragment.TrimEnd();
        return t.Length == 0 || t[^1] is '.' or '!' or '?' ? t : t + ".";
    }

    internal static string BuildStatus(List<UnifiedRuleRow> rows, List<string> failures, bool supportsServerRules,
        bool serverLoadFailed = false, bool clientLoadFailed = false)
    {
        if (failures.Count > 0)
        {
            // Lead with what went wrong, then the counts for the section(s) that did load. With nothing
            // loaded there is nothing to count, so state the mode instead — otherwise a failed load on a
            // client-only account and one on a server-capable account produce the same sentence, and the
            // window has no other surface that tells them apart. Each failure is terminated first: an
            // exception message rarely ends in a full stop, and gluing the next sentence onto it gives
            // one run-on with no break to read.
            // One half failed on an account that has both: count the half that loaded, even when it holds
            // none, so its count is stated rather than left to be inferred. A rules file that can't be read
            // arrives here as a failed client-side load, not as loaded and empty (#700).
            var oneHalfFailed = supportsServerRules && serverLoadFailed != clientLoadFailed;
            var loaded = oneHalfFailed
                ? LoadedCount(rows, supportsServerRules, serverLoadFailed)
                : rows.Count == 0
                    ? ModeClause(supportsServerRules)
                    : Counts(rows, supportsServerRules);
            return failures.Select(Terminated).Append(loaded).Aggregate(Sentences);
        }
        return rows.Count == 0 ? NoRulesStatus(supportsServerRules) : Counts(rows, supportsServerRules);

        // After one half failed to load, count only the half that did (#679). "0 on server" straight after
        // "Couldn't load server-side rules" reads as "this account has none" — the very misreading the failure
        // text is there to prevent.
        static string LoadedCount(List<UnifiedRuleRow> r, bool supportsServer, bool serverFailed)
        {
            var kind = serverFailed ? RuleRunsWhere.Client : RuleRunsWhere.Server;
            var n = r.Count(x => x.RunsWhere == kind);
            var count = kind == RuleRunsWhere.Client
                ? n == 0 ? Strings.RulesVm_NoClientRules : StringsHelper.Count(n, Strings.RulesVm_ClientRuleCount_One, Strings.RulesVm_ClientRuleCount_Other)
                : n == 0 ? Strings.RulesVm_NoServerRules : StringsHelper.Count(n, Strings.RulesVm_ServerRuleCount_One, Strings.RulesVm_ServerRuleCount_Other);
            return Sentences(count, ModeClause(supportsServer));
        }

        static string Counts(List<UnifiedRuleRow> r, bool supportsServer)
        {
            // Counts first — what the reader came for — then what the account can hold, in the same words
            // whichever kind it is. Neither half is left to be inferred from the other's shape: an earlier
            // pass said "N client-side rules." and let the ABSENCE of the server split mean "client-only",
            // then said the presence of "0 on server" meant "server rules are possible here". Both are the
            // same trick, and the mode used to be spoken outright on every load (#550).
            return Sentences(CountSentence(r, supportsServer), ModeClause(supportsServer));
        }
    }

    /// <summary>
    /// How many rules a loaded account has, in the status line's own words but without its mode clause:
    /// what moving through the Account list says (#734).
    /// </summary>
    internal static string CountSentence(IReadOnlyCollection<UnifiedRuleRow> r, bool supportsServer)
        => r.Count == 0
            ? Strings.RulesVm_NoRulesYet
            : supportsServer
                ? StringsHelper.Count(r.Count, Strings.RulesVm_RuleCountSplit_One, Strings.RulesVm_RuleCountSplit_Other,
                    r.Count(x => x.RunsWhere == RuleRunsWhere.Server), r.Count(x => x.RunsWhere == RuleRunsWhere.Client))
                // A client-only account can't have server rules, so the split would be "0 on server"
                // clutter; the status line's mode clause says the same thing in words.
                : StringsHelper.Count(r.Count, Strings.RulesVm_RuleCount_One, Strings.RulesVm_RuleCount_Other);
}

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;

namespace QuickMail.ViewModels;

/// <summary>
/// One row in the accounts list: what the app currently shows for an account, and what the last
/// independent probe actually found.
/// </summary>
public sealed class ConnectionAccountRow : ObservableObject
{
    private string _statusText = string.Empty;
    private string _verdictText = string.Empty;

    public required Guid Id { get; init; }
    public required string Label { get; init; }
    public required string Host { get; init; }

    /// <summary>What the account list shows, e.g. "connected" or "disconnected since 2:14 PM".</summary>
    public string StatusText
    {
        get => _statusText;
        set => SetProperty(ref _statusText, value);
    }

    /// <summary>The last probe verdict in plain words, or a note that it has not been probed.</summary>
    public string VerdictText
    {
        get => _verdictText;
        set => SetProperty(ref _verdictText, value);
    }

    /// <summary>
    /// A screen reader reads a list item's accessible name from ToString(), not from the item
    /// template, so the whole row has to be here (see the accessibility checklist in CLAUDE.md).
    /// </summary>
    public override string ToString() => StringsHelper.Format(Strings.DiagnosticsVm_RowName, Label, StatusText, VerdictText);
}

/// <summary>
/// One choice in the journal's account filter. The filter matches on <see cref="Account"/>, never on
/// the label, so the translated "All accounts" cannot be taken for an account of that name, nor an
/// account of that name for every account. Selector-bound, so <see cref="ToString"/> is what a screen
/// reader reads.
/// </summary>
public sealed record EventFilterOption(string? Account, string Label)
{
    public override string ToString() => Label;
}

/// <summary>
/// Backs the Connection Diagnostics window: current per-account status, the live connection
/// journal, an on-demand reachability test, and report export.
/// </summary>
public sealed partial class ConnectionDiagnosticsViewModel : ObservableObject
{
    private readonly ConnectionTruthProbe? _probe;
    private readonly Func<IReadOnlyList<AccountModel>> _accountsSource;

    [NotifyCanExecuteChangedFor(nameof(TestAccountCommand))]
    [ObservableProperty]
    private ConnectionAccountRow? _selectedAccount;

    /// <summary>The journal filter's selection. Null, as a ComboBox rebuild briefly makes it, means unfiltered.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EventFilter))]
    private EventFilterOption? _selectedFilter;

    /// <summary>
    /// The account the journal is filtered to, or null for every account. Setting an account that is
    /// not in the list selects every account.
    /// </summary>
    public string? EventFilter
    {
        get => SelectedFilter?.Account;
        set => SelectedFilter = FilterOptions.FirstOrDefault(o => value != null && o.Account == value) ?? FilterOptions.FirstOrDefault();
    }

    [NotifyCanExecuteChangedFor(nameof(TestAccountCommand))]
    [ObservableProperty]
    private bool _isTesting;

    public ObservableCollection<ConnectionAccountRow> Accounts { get; } = new();
    public ObservableCollection<ConnectionEvent> Events { get; } = new();

    /// <summary>"All accounts", then one choice per account, for the journal filter.</summary>
    public ObservableCollection<EventFilterOption> FilterOptions { get; } = new();

    /// <summary>
    /// Raised when the VM has text for the clipboard. The View owns the clipboard —
    /// a ViewModel must not touch <c>System.Windows</c> types (CLAUDE.md, MVVM rules).
    /// </summary>
    public event Action<string>? CopyRequested;

    /// <summary>Raised when the user asks to save the report; the View shows the file dialog.</summary>
    public event Action<string>? SaveRequested;

    /// <summary>Raised with text the View should announce, and the category it belongs to.</summary>
    public event Action<string, AnnouncementCategory>? AnnounceRequested;

    /// <summary>
    /// Supplies the cancellation token for a manual test. The View owns it, so closing the window
    /// cancels an in-flight probe rather than leaving it holding the process-wide probe semaphore.
    /// Falls back to a local timeout when unset (tests, or any host that does not provide one).
    /// </summary>
    public Func<CancellationToken>? TestTokenProvider { get; set; }

    public ConnectionDiagnosticsViewModel(
        ConnectionTruthProbe? probe, Func<IReadOnlyList<AccountModel>> accountsSource)
    {
        _probe          = probe;
        _accountsSource = accountsSource;

        Refresh();
    }

    /// <summary>Rebuilds the account rows and the event list from current state.</summary>
    public void Refresh()
    {
        var accounts = _accountsSource();

        var previousSelection = SelectedAccount?.Id;
        var previousFilter    = EventFilter;

        Accounts.Clear();

        // Rebuilding FilterOptions drops the ComboBox's SelectedItem, and the TwoWay binding writes
        // that null straight back into SelectedFilter. Left alone, the journal then filters on a null
        // account name, empties itself, and rejects every subsequent live event — so pressing
        // Refresh during an incident blanks the very log the user opened the window to read.
        FilterOptions.Clear();
        FilterOptions.Add(new EventFilterOption(null, Strings.DiagnosticsVm_AllAccounts));

        foreach (var account in accounts)
        {
            var row = new ConnectionAccountRow
            {
                Id    = account.Id,
                Label = account.AccountLabel,
                // IncomingHost, not ImapHost: a POP3 account's ImapHost is empty, and this window
                // exists to debug exactly the account whose server would otherwise show blank.
                Host  = string.IsNullOrEmpty(account.IncomingHost) ? "-" : account.IncomingHost,
            };
            UpdateRow(row, account);
            Accounts.Add(row);
            FilterOptions.Add(new EventFilterOption(account.AccountLabel, account.AccountLabel));
        }

        SelectedAccount = Accounts.FirstOrDefault(r => r.Id == previousSelection) ?? Accounts.FirstOrDefault();

        // Restore the filter (falling back to "All accounts" if that account is gone). Assigning it
        // re-runs ReloadEvents via OnSelectedFilterChanged; assign unconditionally so the ComboBox ends
        // up with a real selection rather than a null one.
        EventFilter = previousFilter;
        ReloadEvents();
    }

    private void UpdateRow(ConnectionAccountRow row, AccountModel account)
    {
        row.StatusText = account.IsConnected ? Strings.DiagnosticsVm_Connected : Strings.DiagnosticsVm_Disconnected;

        var verdict = _probe?.LastResultFor(account.Id);
        var at      = _probe?.LastResultAtFor(account.Id);

        if (verdict == null)
        {
            row.VerdictText = Strings.DiagnosticsVm_NotYetTested;
            return;
        }

        // An inconclusive probe says so and stops. It must never be phrased as a fault: reporting
        // "the server did not answer" for an account we simply could not test is what made the
        // first live run flag a healthy Microsoft account as broken.
        if (verdict.Inconclusive)
        {
            row.VerdictText = StringsHelper.Format(Strings.DiagnosticsVm_CannotBeTested, verdict.Detail);
            return;
        }

        // State the disagreement in plain words. This is the finding, not a footnote — if the
        // account list says disconnected and the server answers fine, that is the whole bug.
        var time = at is { } when ? Helpers.RegionalDates.LongTime(when) : string.Empty;
        row.VerdictText = (account.IsConnected, verdict.Reachable) switch
        {
            (false, true)  => StringsHelper.Format(Strings.DiagnosticsVm_AnsweredShownDisconnected, time),
            (false, false) => StringsHelper.Format(Strings.DiagnosticsVm_ConfirmedUnreachable, time, verdict.Detail),
            (true,  true)  => StringsHelper.Format(Strings.DiagnosticsVm_ConfirmedReachable, time),
            (true,  false) => StringsHelper.Format(Strings.DiagnosticsVm_NoAnswerShownConnected, time, verdict.Detail),
        };
    }

    /// <summary>Refreshes only the status/verdict text, leaving selection and scroll position alone.</summary>
    public void RefreshStatusOnly()
    {
        // CanTest depends on ConnectionJournal.Enabled, which changes outside this VM (Settings).
        // Nothing else re-queries it — CommunityToolkit's RelayCommand does not hook
        // CommandManager.RequerySuggested — so without this the Test button keeps reporting itself
        // enabled to a screen reader after diagnostics are switched off, and then does nothing.
        TestAccountCommand.NotifyCanExecuteChanged();

        // Not ToDictionary: LoadAccountList deliberately tolerates a duplicated id in accounts.json,
        // so a duplicate genuinely reaches Accounts. Throwing here would turn that survivable data
        // oddity into an unhandled exception on the dispatcher — crashing the app from the window
        // someone opened because something was already wrong.
        var byId = new Dictionary<Guid, AccountModel>();
        foreach (var account in _accountsSource()) byId[account.Id] = account;
        foreach (var row in Accounts)
        {
            if (byId.TryGetValue(row.Id, out var account))
                UpdateRow(row, account);
        }
    }

    /// <summary>Reloads the journal list, applying the current account filter, newest first.</summary>
    public void ReloadEvents()
    {
        var all = ConnectionJournal.Snapshot();
        // Treat null as unfiltered: a transient null from a ComboBox rebuild must never be read as
        // "show me events whose account is null", which matches nothing.
        var filter = EventFilter;
        var filtered = filter == null
            ? all
            : all.Where(e => e.Account == filter).ToList();

        Events.Clear();
        foreach (var e in filtered.Reverse()) Events.Add(e);
    }

    partial void OnSelectedFilterChanged(EventFilterOption? value) => ReloadEvents();

    /// <summary>Appends one live event if it passes the current filter.</summary>
    public void AppendEvent(ConnectionEvent evt)
    {
        if (EventFilter is { } filter && evt.Account != filter) return;

        Events.Insert(0, evt);
        // Keep the visible list bounded; the file and the report hold the full history.
        while (Events.Count > ConnectionJournal.Capacity) Events.RemoveAt(Events.Count - 1);
    }

    /// <summary>
    /// A test needs a selected account, a probe, no test already running — and diagnostics still
    /// switched on. The window is modeless and nothing closes it when the setting is turned off in
    /// Settings, so without the last check the button would still open a real connection while the
    /// journal recorded nothing.
    /// </summary>
    private bool CanTest() =>
        SelectedAccount != null && _probe != null && !IsTesting && ConnectionJournal.Enabled;

    [RelayCommand(CanExecute = nameof(CanTest))]
    private async Task TestAccountAsync()
    {
        var row = SelectedAccount;
        if (row == null || _probe == null || IsTesting) return;

        if (!ConnectionJournal.Enabled)
        {
            AnnounceRequested?.Invoke(
                Strings.DiagnosticsVm_TurnedOff,
                AnnouncementCategory.Result);
            return;
        }

        IsTesting = true;
        AnnounceRequested?.Invoke(StringsHelper.Format(Strings.DiagnosticsVm_Testing, row.Label), AnnouncementCategory.Status);
        try
        {
            using var fallback = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            var token = TestTokenProvider?.Invoke() ?? fallback.Token;
            var result = await _probe.RunProbeAsync(row.Id, "manual test", token);

            RefreshStatusOnly();

            var shownDisconnected = !_accountsSource().FirstOrDefault(a => a.Id == row.Id)?.IsConnected ?? false;
            var spoken = result.Inconclusive
                ? StringsHelper.Format(Strings.DiagnosticsVm_SpokenCannotBeTested, row.Label, result.Detail)
                : (shownDisconnected, result.Reachable) switch
                {
                    (true, true)   => StringsHelper.Format(Strings.DiagnosticsVm_ReachableShownDisconnected, row.Label),
                    (true, false)  => StringsHelper.Format(Strings.DiagnosticsVm_NotReachable, row.Label, result.Detail),
                    (false, true)  => StringsHelper.Format(Strings.DiagnosticsVm_Reachable, row.Label),
                    (false, false) => StringsHelper.Format(Strings.DiagnosticsVm_DidNotAnswer, row.Label, result.Detail),
                };
            AnnounceRequested?.Invoke(spoken, AnnouncementCategory.Result);
        }
        catch (OperationCanceledException)
        {
            AnnounceRequested?.Invoke(
                StringsHelper.Format(Strings.DiagnosticsVm_TimedOut, row.Label), AnnouncementCategory.Result);
        }
        catch (Exception ex)
        {
            ConnectionJournal.RecordError(
                ConnectionEventKind.Probe, row.Label, row.Host, "manual-test-failed", ex);
            AnnounceRequested?.Invoke(
                StringsHelper.Format(Strings.DiagnosticsVm_CouldNotRun, row.Label, ex.Message), AnnouncementCategory.Result);
        }
        finally
        {
            IsTesting = false;
            ReloadEvents();
        }
    }

    [RelayCommand]
    private void CopyReport()
    {
        var report = BuildReport();
        CopyRequested?.Invoke(report);
        // Count what the report actually contains, not what the filtered list happens to show —
        // with a per-account filter active those two differ.
        AnnounceRequested?.Invoke(
            ReportCopiedText(ConnectionJournal.Snapshot().Count), AnnouncementCategory.Result);
    }

    [RelayCommand]
    private void SaveReport() => SaveRequested?.Invoke(BuildReport());

    [RelayCommand]
    private void RefreshNow()
    {
        Refresh();
        AnnounceRequested?.Invoke(Strings.DiagnosticsVm_Refreshed, AnnouncementCategory.Result);
    }

    /// <summary>Said when the report is copied; the count is the events in the report.</summary>
    internal static string ReportCopiedText(int events) =>
        StringsHelper.Count(events, Strings.DiagnosticsVm_ReportCopied_One, Strings.DiagnosticsVm_ReportCopied_Other);

    // The report stays in English, in every language: it is written to be sent in for support and
    // read beside the journal's own English lines and the probe's summary.
    private string BuildReport()
    {
        var accounts = _accountsSource();
        var summaries = new List<string>();

        if (_probe != null)
        {
            summaries.AddRange(_probe.SummaryLines(
                accounts.Select(a => (a.Id, a.AccountLabel, a.IsConnected))));
        }
        else
        {
            summaries.AddRange(accounts.Select(a =>
                $"{a.AccountLabel} — shown as {(a.IsConnected ? "connected" : "DISCONNECTED")}; probe unavailable"));
        }

        // Which hosts share an address is the fact most likely to be missed by a reader who does not
        // already know to look for it, so it goes in the report rather than only in the event lines.
        summaries.Add(string.Empty);
        summaries.Add("Hosts and live socket counts:");
        summaries.AddRange(HostConnectionCensus.SnapshotLines().Select(l => "  " + l));

        return ConnectionJournal.BuildReport(summaries);
    }
}

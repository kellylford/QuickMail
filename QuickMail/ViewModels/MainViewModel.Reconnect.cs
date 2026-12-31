using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;

namespace QuickMail.ViewModels;

/// <summary>
/// Reconnect Account (#615): reconnect one disconnected account on request, without restarting the
/// app. Startup and the automatic reconnects never show a sign-in window (#206), so an account whose
/// sign-in has lapsed stays disconnected until the user asks; this is where they ask. A shared
/// mailbox (#31) reads through its parent's sign-in, so reconnecting one signs the parent in and
/// connects it first.
///
/// Everything here runs on the UI thread: the command is invoked there, and no await in this file
/// uses ConfigureAwait(false), so each continuation — ApplyConnectResult, SetCachedFolders,
/// WireUpWatchers, all UI-thread-owned — resumes on the dispatcher.
/// </summary>
public partial class MainViewModel
{
    // Concurrent: reconnecting one account must not grey out the menu item for every other account
    // while a sign-in window is open. The connect claim (_connectClaims, #1137) keeps a second request
    // for the SAME account out, from this command or any other connect path.
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task ReconnectAccountAsync(AccountModel? requested)
    {
        requested ??= SelectedAccount;
        if (requested == null)
        {
            SetStatusEvenIfUnchanged(Strings.MainVmParts_ReconnectSelectAccount, AnnouncementCategory.Result);
            return;
        }

        var id = requested.Id;
        var label = requested.AccountLabel;
        if (requested.IsConnected)
        {
            SetStatusEvenIfUnchanged(StringsHelper.Format(Strings.MainVmParts_ReconnectAlreadyConnected, label), AnnouncementCategory.Result);
            return;
        }
        if (FindAccount(id) == null)
        {
            SetStatusEvenIfUnchanged(StringsHelper.Format(Strings.MainVmParts_ReconnectRemoved, label), AnnouncementCategory.Result);
            return;
        }
        // The claim spans the whole command, sign-in window included, and is released in the finally.
        var claim = TryClaimConnect(id);
        if (claim == null)
        {
            SetStatusEvenIfUnchanged(StringsHelper.Format(Strings.MainVmParts_ReconnectAlreadyRunning, label), AnnouncementCategory.Status);
            return;
        }
        // A shared mailbox's parent is connected here too, so keep the other paths off it as well. If
        // another path is already connecting the parent, that path owns it: this one does not connect
        // it too (two logins for one account), and says so below.
        var parentClaim = requested.IsShared && requested.ParentAccountId is { } pid ? TryClaimConnect(pid) : null;
        var parentHeldElsewhere = requested.IsShared && requested.ParentAccountId is { } ppid
                                  && parentClaim is null && FindAccount(ppid) != null;

        try
        {
            if (requested.IsShared && requested.BackendKind != BackendKind.MicrosoftGraph)
            {
                // Nothing else connects one of these (AccountsNeedingConnect skips them): a shared
                // mailbox is opened only through a Microsoft 365 account's Graph connection.
                SetStatusEvenIfUnchanged(
                    StringsHelper.Format(Strings.MainVmParts_ReconnectSharedNeedsMicrosoft365, label),
                    AnnouncementCategory.Result);
                return;
            }

            AccountModel? parent = null;
            if (requested.IsShared)
            {
                parent = FindAccount(requested.ParentAccountId);
                if (parent == null)
                {
                    SetStatusEvenIfUnchanged(
                        StringsHelper.Format(Strings.MainVmParts_ReconnectParentGone, label),
                        AnnouncementCategory.Result);
                    return;
                }
            }

            SetStatus(StringsHelper.Format(Strings.MainVmParts_Reconnecting, label), AnnouncementCategory.Status);

            // The sign-in that backs the connection: the shared mailbox's parent, or the account itself.
            var identity = parent ?? requested;
            if (identity.AuthType is AuthType.OAuth2Microsoft or AuthType.OAuth2Google
                && !await EnsureSignedInForReconnectAsync(identity))
                return;

            // The sign-in window may have been open a long time. Closing Manage Accounts meanwhile
            // rebuilds the account list with new objects, and the account may have been removed:
            // work on what is in the list now, never on an object the list no longer holds.
            var account = FindAccount(id);
            if (account == null)
            {
                SetStatusEvenIfUnchanged(StringsHelper.Format(Strings.MainVmParts_ReconnectRemoved, label), AnnouncementCategory.Result);
                return;
            }
            if (parent != null)
            {
                parent = FindAccount(parent.Id);
                if (parent == null)
                {
                    SetStatusEvenIfUnchanged(
                        StringsHelper.Format(Strings.MainVmParts_ReconnectParentGone, label),
                        AnnouncementCategory.Result);
                    return;
                }
            }

            if (parent is { IsConnected: false } && parentHeldElsewhere)
            {
                SetStatusEvenIfUnchanged(
                    StringsHelper.Format(Strings.MainVmParts_ReconnectParentBusy, label, parent.AccountLabel),
                    AnnouncementCategory.Result);
                return;
            }
            if (parent is { IsConnected: false } && parentClaim != null)
            {
                var (parentOk, parentFailure, parentRemoved, parentSuperseded) = await ConnectAndApplyAsync(parentClaim, "reconnect-command");
                if (parentSuperseded)
                {
                    // Released below, which reconnects the parent with its new settings.
                    SetStatusEvenIfUnchanged(
                        StringsHelper.Format(Strings.MainVmParts_ReconnectParentSettingsChanged, label, parent.AccountLabel),
                        AnnouncementCategory.Result);
                    return;
                }
                if (parentRemoved)
                {
                    SetStatusEvenIfUnchanged(
                        StringsHelper.Format(Strings.MainVmParts_ReconnectParentGone, label),
                        AnnouncementCategory.Result);
                    return;
                }
                if (!parentOk)
                {
                    SetStatusEvenIfUnchanged(
                        StringsHelper.Format(Strings.MainVmParts_ReconnectParentFailed, label, parent.AccountLabel, ReconnectFailureReason(parent, parentFailure)).TrimEnd(),
                        AnnouncementCategory.Result);
                    return;
                }
            }

            var (ok, failure, removed, superseded) = await ConnectAndApplyAsync(claim, "reconnect-command");
            if (removed)
            {
                SetStatusEvenIfUnchanged(StringsHelper.Format(Strings.MainVmParts_ReconnectRemoved, label), AnnouncementCategory.Result);
                return;
            }
            if (superseded)
            {
                // Released below, which connects it again with the new settings.
                SetStatusEvenIfUnchanged(
                    StringsHelper.Format(Strings.MainVmParts_ReconnectSettingsChanged, label),
                    AnnouncementCategory.Result);
                return;
            }
            SetStatusEvenIfUnchanged(
                ok ? StringsHelper.Format(Strings.MainVmParts_Reconnected, label) : StringsHelper.Format(Strings.MainVmParts_ReconnectFailed, label, ReconnectFailureReason(account, failure)).TrimEnd(),
                AnnouncementCategory.Result);
        }
        finally
        {
            ReleaseConnectClaim(claim);
            if (parentClaim != null) ReleaseConnectClaim(parentClaim);
        }
    }

    private AccountModel? FindAccount(Guid? id)
        => id is { } value ? Accounts.FirstOrDefault(a => a.Id == value) : null;

    /// <summary>
    /// Makes sure the account has a usable sign-in, showing the sign-in window if the saved one has
    /// lapsed. That is allowed here, and nowhere automatic, because the user asked. Returns false,
    /// having said why, when the account is still not signed in.
    /// </summary>
    private async Task<bool> EnsureSignedInForReconnectAsync(AccountModel identity)
    {
        using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30)))
        {
            try
            {
                if (identity.AuthType == AuthType.OAuth2Google)
                {
                    // The router's EnsureSilentTokenAsync does nothing for Google, so ask for a token
                    // outright: Google's token call is silent-only — it refreshes the stored token or
                    // throws, and never opens a browser.
                    await _oauthService.GetAccessTokenSilentAsync(identity, [], cts.Token);
                }
                else
                {
                    await _oauthService.EnsureSilentTokenAsync(identity, cts.Token);
                }
                return true;
            }
            catch (InteractiveSignInRequiredException)
            {
                // The saved sign-in has lapsed: fall through to the sign-in window.
            }
            catch (Exception ex) when (ConnectionFailure.IsConnectionFailure(ex, CancellationToken.None))
            {
                // The network or a slow token service, not the sign-in. Let the connect try; it
                // reports its own failure.
                LogService.Log($"Reconnect/{identity.AccountLabel}: silent sign-in check could not reach the server", ex);
                return true;
            }
            catch (Exception ex) when (identity.AuthType == AuthType.OAuth2Google)
            {
                // Google reports a lapsed or revoked sign-in as an ordinary exception (no stored
                // token, invalid_grant): fall through to the sign-in window.
                LogService.Log($"Reconnect/{identity.AccountLabel}: Google silent sign-in failed", ex);
            }
            catch (Exception ex)
            {
                LogService.Log($"Reconnect/{identity.AccountLabel}: silent sign-in check failed", ex);
                return true;
            }
        }

        // Microsoft's sign-in window ends the wait when it is closed, so it needs no limit. Google's
        // sign-in is a page in the system browser, and closing that tab ends nothing: without a
        // limit the wait would never finish, and this account could not be reconnected again until
        // a restart.
        using var signInCts = identity.AuthType == AuthType.OAuth2Google
            ? new CancellationTokenSource(GoogleSignInTimeout)
            : new CancellationTokenSource();
        try
        {
            var result = await _oauthService.SignInInteractiveAsync(identity, signInCts.Token);
            if (string.IsNullOrEmpty(result.Username))
            {
                SetStatusEvenIfUnchanged(StringsHelper.Format(Strings.MainVmParts_SignInIncomplete, identity.AccountLabel), AnnouncementCategory.Result);
                return false;
            }
            if (!string.Equals(result.Username, identity.Username, StringComparison.OrdinalIgnoreCase))
            {
                // The same guard the account editor applies (#202): another identity's sign-in must
                // not stand in for this account's.
                SetStatusEvenIfUnchanged(
                    StringsHelper.Format(Strings.MainVmParts_SignInWrongUser, result.Username, identity.Username),
                    AnnouncementCategory.Result);
                return false;
            }
            return true;
        }
        catch (OperationCanceledException) when (signInCts.IsCancellationRequested)
        {
            SetStatusEvenIfUnchanged(
                StringsHelper.Format(Strings.MainVmParts_SignInTimedOut, identity.AccountLabel, GoogleSignInTimeout.TotalMinutes),
                AnnouncementCategory.Result);
            return false;
        }
        catch (Exception ex)
        {
            LogService.Log($"Reconnect/{identity.AccountLabel}: interactive sign-in failed", ex);
            SetStatusEvenIfUnchanged(StringsHelper.Format(Strings.MainVmParts_SignInFailed, identity.AccountLabel, ex.Message), AnnouncementCategory.Result);
            return false;
        }
    }

    private static readonly TimeSpan GoogleSignInTimeout = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Connects one account, once, and brings the window up to date: its status, its folders in the
    /// tree, and its new-mail watcher — the same steps the automatic reconnect takes. On failure,
    /// also returns what kind of failure it was, read before ApplyConnectResult consumes it.
    /// The caller holds the account's connect claim; a result overtaken by a settings change is not
    /// applied (Superseded), and releasing the claim connects it again with the new settings.
    /// </summary>
    private async Task<(bool Connected, ConnectFailureKind? Failure, bool Removed, bool Superseded)> ConnectAndApplyAsync(ConnectClaim claim, string source)
    {
        // The account as the list holds it now: a sign-in window may have been open a long time.
        var account = FindAccount(claim.Id);
        if (account == null) return (false, null, true, false);
        var result = await Task.Run(() => ConnectOneAccountAsync(account, maxAttempts: 1));
        ConnectFailureKind? failure = _lastConnectFailure.TryGetValue(account.Id, out var kind) ? kind : null;
        // Removed while connecting: neither show nor cache it, and say so rather than "could not reconnect".
        if (FindAccount(result.Id) == null) return (false, failure, true, false);
        if (!ClaimIsCurrent(claim)) return (false, null, false, true);
        ApplyConnectResult(result.Id, result.Folders, source);
        if (result.Folders == null) return (false, failure, false, false);

        if (SetCachedFolders(result.Id, result.Folders)) RebuildFolderListFromCache();
        WireUpWatchers();
        return (true, null, false, false);
    }

    /// <summary>The sentence that follows "Could not reconnect X." — what the connect ran into.</summary>
    internal string ReconnectFailureReason(AccountModel account, ConnectFailureKind? failure)
    {
        var reason = ReasonFor(account, failure);
        if (reason == CertificateRevocation.Explanation) _certificateExplained.Add(account.Id);
        return reason;
    }

    private string ReasonFor(AccountModel account, ConnectFailureKind? failure) => failure switch
    {
        ConnectFailureKind.NotAttempted when account.AuthType == AuthType.Password
            => Strings.MainVmParts_ReconnectReasonNoPassword,
        ConnectFailureKind.NotAttempted
            => Strings.MainVmParts_ReconnectReasonSignIn,
        ConnectFailureKind.Transport when _connectivity is { IsNetworkAvailable: false }
            => Strings.MainVmParts_ReconnectReasonNoNetwork,
        ConnectFailureKind.Transport when RevocationNotChecked(account.Id)
            => CertificateRevocation.Explanation,
        ConnectFailureKind.Transport
            => Strings.MainVmParts_ReconnectReasonUnreachable,
        ConnectFailureKind.ServerRefused
            => Strings.MainVmParts_ReconnectReasonRefused,
        ConnectFailureKind.MaildropBusy
            => Strings.MainVmParts_ReconnectReasonMaildropBusy,
        _ => "",
    };
}

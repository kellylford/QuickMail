// Deviation from spec: AccountModel uses AccountLabel (computed) for the display name, one
// AuthUsername shared by both legs (not separate ImapUsername/SmtpUsername), ImapUseSsl/SmtpUseSsl
// (not ImapSsl/SmtpSsl), and AuthType enum (not a UseOAuth bool).

using System;
using System.Collections.Generic;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;

namespace QuickMail.Helpers;

public static class AccountPropertiesBuilder
{
    public static (string Title, IReadOnlyList<PropertySection> Sections)
        Build(AccountModel account, DateTimeOffset? lastSyncedUtc, int cacheCount = 0, DateTimeOffset? oldestCached = null, string? syncWindow = null)
    {
        var identity = new List<PropertyItem>
        {
            new(Strings.PropertiesVm_DisplayName,  account.AccountLabel),
            new(Strings.PropertiesVm_EmailAddress, account.Username),
        };

        // Graph has no host, port or security of its own, and describes its incoming and outgoing
        // legs identically — so the rows are built once rather than written out on both sides.
        // "Microsoft Graph", "SSL/TLS" and "STARTTLS" below are product and protocol names, kept as they are.
        List<PropertyItem> GraphLeg() =>
        [
            new(Strings.PropertiesVm_Connection, "Microsoft Graph"),
            new(Strings.PropertiesVm_Server,     Strings.PropertiesVm_GraphServer),
            new(Strings.PropertiesVm_Username,   account.Username),
        ];

        // Incoming: whichever protocol this account actually receives over. Reading the IMAP fields
        // regardless was wrong for every account that does not speak IMAP — a POP3 or Graph account
        // showed a blank server on port 993, which is not a description of anything (#128).
        var (incomingHeader, incoming) = account.BackendKind switch
        {
            BackendKind.Pop3Smtp => (Strings.PropertiesVm_SectionIncomingPop3, new List<PropertyItem>
            {
                new(Strings.PropertiesVm_Server,   account.Pop3Host),
                new(Strings.PropertiesVm_Port,     account.Pop3Port.ToString()),
                new(Strings.PropertiesVm_Security, account.Pop3UseSsl ? "SSL/TLS" : "STARTTLS"),
                new(Strings.PropertiesVm_Username, account.AuthUsername),
                // The setting with consequences: cleared, this computer holds the only copy.
                new(Strings.PropertiesVm_MailOnServer, account.Pop3LeaveMailOnServer
                    ? Strings.PropertiesVm_MailKept
                    : Strings.PropertiesVm_MailRemoved),
            }),

            BackendKind.MicrosoftGraph => (Strings.PropertiesVm_SectionIncomingMicrosoft365, GraphLeg()),

            _ => (Strings.PropertiesVm_SectionIncomingImap, new List<PropertyItem>
            {
                new(Strings.PropertiesVm_Server,   account.ImapHost),
                new(Strings.PropertiesVm_Port,     account.ImapPort.ToString()),
                new(Strings.PropertiesVm_Security, account.ImapUseSsl ? "SSL/TLS" : "STARTTLS"),
                // AuthUsername, not Username: these two rows describe how the account CONNECTS, so on
                // an account with a separate login name they must show the name actually sent (#396).
                new(Strings.PropertiesVm_Username, account.AuthUsername),
            }),
        };

        // Outgoing: POP3 accounts send over SMTP exactly like IMAP ones, so only Graph differs.
        var (outgoingHeader, outgoing) = account.BackendKind == BackendKind.MicrosoftGraph
            ? (Strings.PropertiesVm_SectionOutgoingMicrosoft365, GraphLeg())
            : (Strings.PropertiesVm_SectionOutgoingSmtp, new List<PropertyItem>
            {
                new(Strings.PropertiesVm_Server,   account.SmtpHost),
                new(Strings.PropertiesVm_Port,     account.SmtpPort.ToString()),
                new(Strings.PropertiesVm_Security, account.SmtpUseSsl ? "SSL/TLS" : "STARTTLS"),
                new(Strings.PropertiesVm_Username, account.AuthUsername),
            });

        var auth = new List<PropertyItem>
        {
            new(Strings.PropertiesVm_Authentication,
                account.AuthType switch
                {
                    AuthType.OAuth2Microsoft => Strings.PropertiesVm_AuthMicrosoft,
                    AuthType.OAuth2Google    => Strings.PropertiesVm_AuthGoogle,
                    _ when ProviderCatalog.IsICloud(account)
                                             => Strings.PropertiesVm_AuthICloud,
                    _                        => Strings.PropertiesVm_AuthPassword,
                }),
            new(Strings.PropertiesVm_LastSynced,
                lastSyncedUtc.HasValue
                    ? lastSyncedUtc.Value.ToLocalTime().ToString("f")
                    : Strings.PropertiesVm_NotYetSynced),
        };

        var sections = new List<PropertySection>
        {
            new(Strings.PropertiesVm_SectionIdentity,       identity),
            new(incomingHeader,                             incoming),
            new(outgoingHeader,                             outgoing),
            new(Strings.PropertiesVm_SectionAuthentication, auth),
        };

        // Add Sync section if cache information is available (not in --online mode).
        if (!string.IsNullOrEmpty(syncWindow))
        {
            var sync = new List<PropertyItem>
            {
                new(Strings.PropertiesVm_MessagesInCache, cacheCount.ToString("N0")),
                new(Strings.PropertiesVm_OldestCached, oldestCached.HasValue
                    ? oldestCached.Value.ToLocalTime().ToString("f")
                    : Strings.PropertiesVm_None),
                new(Strings.PropertiesVm_SyncWindow, syncWindow),
            };
            sections.Add(new(Strings.PropertiesVm_SectionSync, sync));
        }

        return (Strings.PropertiesVm_AccountTitle, sections);
    }
}

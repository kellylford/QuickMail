using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The calendar empties the message list as it opens, and the status bar then said "No messages",
/// which the window speaks as a status change: every calendar was read as "No messages", whether it
/// had appointments or not. In the calendar the status bar carries no mail count.
/// </summary>
public class CalendarStatusTextTests
{
    private static MainViewModel MakeVm() =>
        new(new StubImapMailService(), new StubAccountService(), new StubCredentialService(),
            new StubLocalStoreService(), new StubOAuthService(), new StubSyncService(), new StubConfigService(),
            new StubCommandRegistry(), new StubViewService(), new StubRuleService(), new StubSmtpService(),
            calendarService: new StubCalendarService());

    [Fact]
    public async Task OpeningTheCalendarDoesNotSayNoMessages()
    {
        var vm = MakeVm();
        vm.Messages = [new MailMessageSummary { MessageId = "m1", AccountId = Guid.NewGuid(), FolderName = "INBOX", Subject = "Hi" }];
        vm.StatusText = "1 message";

        await vm.SelectFolderCommand.ExecuteAsync(MainViewModel.CalendarFolder);

        Assert.True(vm.IsCalendarView);
        Assert.Empty(vm.Messages);
        Assert.DoesNotContain("message", vm.StatusText, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Leaving the calendar for a mail folder brings the message count back.</summary>
    [Fact]
    public async Task LeavingTheCalendarForAMailFolderShowsTheCountAgain()
    {
        var work = Guid.NewGuid();
        var inbox = new MailFolderModel { AccountId = work, FullName = "INBOX", DisplayName = "INBOX", Kind = SpecialFolderKind.Inbox };
        var mail = new FolderedMailService(
            new Dictionary<Guid, List<MailFolderModel>> { [work] = [inbox] },
            new Dictionary<(Guid, string), List<MailMessageSummary>>
            {
                [(work, "INBOX")] =
                [
                    new MailMessageSummary { MessageId = "a", AccountId = work, FolderName = "INBOX", Subject = "One" },
                    new MailMessageSummary { MessageId = "b", AccountId = work, FolderName = "INBOX", Subject = "Two" },
                ],
            });
        var vm = new MainViewModel(
            mail, new StubAccountService(), new StubCredentialService(), new StubLocalStoreService(),
            new StubOAuthService(), new StubSyncService(), new StubConfigService(),
            new StubCommandRegistry(), new StubViewService(), new StubRuleService(), new StubSmtpService(),
            calendarService: new StubCalendarService());
        vm.Accounts.Add(new AccountModel { Id = work, AccountName = "Work", Username = "work@example.com", AuthType = AuthType.OAuth2Microsoft });
        await vm.ConnectAllAccountsAsync();

        await vm.SelectFolderCommand.ExecuteAsync(MainViewModel.CalendarFolder);
        Assert.DoesNotContain("message", vm.StatusText, StringComparison.OrdinalIgnoreCase);

        await vm.SelectFolderCommand.ExecuteAsync(inbox);

        Assert.False(vm.IsCalendarView);
        Assert.Equal(2, vm.Messages.Count);
        Assert.Contains("2 messages", vm.StatusText, StringComparison.OrdinalIgnoreCase);
    }
}

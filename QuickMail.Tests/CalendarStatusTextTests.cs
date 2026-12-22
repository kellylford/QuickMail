using System;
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
}

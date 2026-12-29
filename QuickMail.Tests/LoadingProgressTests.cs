using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

/// <summary>During a long sync the number loaded is said when it has changed, and not again while it stays the same.</summary>
public class LoadingProgressTests
{
    [Fact]
    public async Task TheNumberLoadedIsSaidOnlyWhenItHasChanged()
    {
        var vm = new MainViewModel(
            new StubImapMailService(), new StubAccountService(), new StubCredentialService(),
            new StubLocalStoreService(), new StubOAuthService(), new StubSyncService(), new StubConfigService(),
            new StubCommandRegistry(), new StubViewService(), new StubRuleService(), new StubSmtpService());
        var said = new List<(string Text, AnnouncementCategory Category)>();
        vm.AnnouncementRequested += (_, announcement) => said.Add(announcement);
        using var stop = new CancellationTokenSource();
        var looks = Channel.CreateUnbounded<TaskCompletionSource>();
        vm.NextLoadingProgress = ct =>
        {
            var look = new TaskCompletionSource();
            ct.Register(() => look.TrySetCanceled(ct));
            looks.Writer.TryWrite(look);
            return look.Task;
        };
        var progress = vm.AnnounceLoadingProgressAsync(stop.Token);
        var next = await looks.Reader.ReadAsync(TestContext.Current.CancellationToken);

        Add(1);
        await Look();
        await Look();
        Add(2);
        await Look();
        await Look();
        vm.Messages.RemoveAt(0);
        await Look();
        await stop.CancelAsync();
        await progress;

        Assert.Equal(
        [
            ("1 message loaded so far.", AnnouncementCategory.Status),
            ("3 messages loaded so far.", AnnouncementCategory.Status),
            ("2 messages loaded so far.", AnnouncementCategory.Status),
        ], said);

        void Add(int count)
        {
            foreach (var _ in Enumerable.Range(0, count))
                vm.Messages.Add(new MailMessageSummary { MessageId = Guid.NewGuid().ToString() });
        }

        // Done once the next wait has begun.
        async Task Look()
        {
            next.SetResult();
            next = await looks.Reader.ReadAsync(TestContext.Current.CancellationToken);
        }
    }
}

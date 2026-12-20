using System;
using System.Threading.Tasks;
using QuickMail.Helpers;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The wait Exit makes for discarded-draft clean-up: silent when quick, one notice when slow,
/// and bounded by its limit.
/// </summary>
public class ExitWaitTests
{
    [Fact]
    public async Task WorkAlreadyDoneGivesNoNotice()
    {
        var notices = 0;
        var done = await ExitWait.WaitAsync(Task.CompletedTask, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), () => notices++);

        Assert.True(done);
        Assert.Equal(0, notices);
    }

    [Fact]
    public async Task WorkFinishingBeforeTheNoticeTimeGivesNoNotice()
    {
        var notices = 0;
        var work = Task.Delay(TimeSpan.FromMilliseconds(20), TestContext.Current.CancellationToken);
        var done = await ExitWait.WaitAsync(work, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), () => notices++);

        Assert.True(done);
        Assert.Equal(0, notices);
    }

    [Fact]
    public async Task SlowWorkThatFinishesGivesOneNotice()
    {
        var notices = 0;
        var work = Task.Delay(TimeSpan.FromMilliseconds(300), TestContext.Current.CancellationToken);
        var done = await ExitWait.WaitAsync(work, TimeSpan.FromMilliseconds(30), TimeSpan.FromSeconds(10), () => notices++);

        Assert.True(done);
        Assert.Equal(1, notices);
    }

    [Fact]
    public async Task WorkThatNeverFinishesStopsAtTheLimit()
    {
        var notices = 0;
        var never = new TaskCompletionSource().Task;
        var done = await ExitWait.WaitAsync(never, TimeSpan.FromMilliseconds(30), TimeSpan.FromMilliseconds(200), () => notices++);

        Assert.False(done);
        Assert.Equal(1, notices);
    }

    [Fact]
    public async Task NoTimeLeftReturnsAtOnceWithoutNotice()
    {
        var notices = 0;
        var never = new TaskCompletionSource().Task;
        var done = await ExitWait.WaitAsync(never, TimeSpan.FromSeconds(1), TimeSpan.Zero, () => notices++);

        Assert.False(done);
        Assert.Equal(0, notices);
    }

    [Fact]
    public async Task FailedWorkCountsAsFinishedAndDoesNotThrow()
    {
        var notices = 0;
        var failed = Task.FromException(new InvalidOperationException("clean-up failed"));
        var done = await ExitWait.WaitAsync(failed, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), () => notices++);

        Assert.True(done);
        Assert.Equal(0, notices);
    }
}

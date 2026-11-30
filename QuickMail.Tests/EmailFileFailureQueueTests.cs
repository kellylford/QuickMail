// When the main window shows the error boxes for email files from outside that could not be opened
// (PR #1164). MainWindow only acts on these decisions.

using System.Collections.Generic;
using QuickMail.Helpers;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

public sealed class EmailFileFailureQueueTests
{
    private static readonly EmailFileOpenFailure X = new(@"C:\mail\x.eml", "The file is empty.");
    private static readonly EmailFileOpenFailure Y = new(@"C:\mail\y.eml", "The file is not an email message.");

    private static List<EmailFileOpenFailure> ShowAll(EmailFileFailureQueue q)
    {
        var shown = new List<EmailFileOpenFailure>();
        if (!q.TryBeginShowing()) return shown;
        while (q.TakeNext() is { } f) shown.Add(f);
        return shown;
    }

    [Fact]
    public void NothingOpened_DuringTheStart_WaitsForTheStartupFocus_ThenComesBeforeTheStartupDialogs()
    {
        var q = new EmailFileFailureQueue();

        Assert.False(q.Add([X], anyOpened: false));   // the load is still running: not yet
        Assert.True(q.StartupWorkStarting());           // focus is on the list; the dialogs are next

        Assert.Equal([X], ShowAll(q));
    }

    [Fact]
    public void NothingOpened_AfterTheStart_IsDueAtOnce()
    {
        var q = new EmailFileFailureQueue();
        Assert.False(q.StartupWorkStarting());          // nothing waiting at the start

        Assert.True(q.Add([X], anyOpened: false));
        Assert.Equal([X], ShowAll(q));
    }

    [Fact]
    public void SomeOpened_IsDueAtOnce_EvenDuringTheStart()
    {
        // The user is in the file's window; the main window's load is nothing to wait for.
        var q = new EmailFileFailureQueue();

        Assert.True(q.Add([X], anyOpened: true));
        Assert.Equal([X], ShowAll(q));
        Assert.False(q.StartupWorkStarting());          // and not shown again before the dialogs
    }

    [Fact]
    public void ARequestWithNoFailures_IsNeverDue()
    {
        var q = new EmailFileFailureQueue();
        Assert.False(q.Add([], anyOpened: false));
        Assert.False(q.StartupWorkStarting());
        Assert.False(q.TryBeginShowing());
    }

    [Fact]
    public void AFailureWhileABoxIsUp_IsShownByTheSameLoop_NotInABoxOfItsOwn()
    {
        var q = new EmailFileFailureQueue();
        Assert.True(q.Add([X], anyOpened: true));
        Assert.True(q.TryBeginShowing());
        Assert.Equal(X, q.TakeNext());                  // X's box is up, its loop running

        Assert.False(q.Add([Y], anyOpened: true));      // a second launch fails: queued, not a second box
        Assert.False(q.TryBeginShowing());

        Assert.Equal(Y, q.TakeNext());                  // shown once X's box closes
        Assert.Null(q.TakeNext());
        Assert.True(q.Add([X], anyOpened: true));       // and the next request gets its own showing
    }

    [Fact]
    public void AFileAskedForTwice_IsSaidOnce()
    {
        var q = new EmailFileFailureQueue();
        q.Add([X, X], anyOpened: false);
        q.Add([X with { }], anyOpened: false);

        Assert.Equal(1, q.Pending);
    }

    [Fact]
    public void ABoxThatFailedToShow_LeavesTheRestForTheNextRequest()
    {
        var q = new EmailFileFailureQueue();
        q.Add([X, Y], anyOpened: true);
        Assert.True(q.TryBeginShowing());
        Assert.Equal(X, q.TakeNext());
        q.EndShowing();

        Assert.True(q.TryBeginShowing());
        Assert.Equal(Y, q.TakeNext());
    }
}

using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using QuickMail.Services;

namespace QuickMail.Tests;

/// <summary>
/// A UI thread without a window: one thread working through a queue, with awaits coming back to it. It
/// marshals as <see cref="WpfUiDispatcher"/> does in the app, so work posted from another thread runs
/// later and in turn. <see cref="StubUiDispatcher"/> runs everything inline, which hides ordering
/// mistakes; use this where the order of posted work is what is being tested.
/// </summary>
internal sealed class PumpedUiThread : IUiDispatcher, IDisposable
{
    private readonly BlockingCollection<Action> _queue = [];
    private readonly Thread _thread;

    public PumpedUiThread()
    {
        _thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new Context(this));
            foreach (var work in _queue.GetConsumingEnumerable()) work();
        }) { IsBackground = true, Name = "Test UI thread" };
        _thread.Start();
    }

    public bool CheckAccess() => Thread.CurrentThread == _thread;

    public void Post(Action action)
    {
        if (CheckAccess()) action();
        else Enqueue(action);
    }

    public void Invoke(Action action)
    {
        if (CheckAccess()) { action(); return; }
        using var done = new ManualResetEventSlim();
        Exception? error = null;
        Enqueue(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
            finally { done.Set(); }
        });
        done.Wait();
        if (error != null) throw new InvalidOperationException("The invoked work failed.", error);
    }

    /// <summary>Runs a test's body on this thread.</summary>
    public Task RunAsync(Func<Task> body)
    {
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Enqueue(async () =>
        {
            try { await body(); finished.SetResult(); }
            catch (Exception ex) { finished.SetException(ex); }
        });
        return finished.Task;
    }

    public void Dispose() => _queue.CompleteAdding();

    private void Enqueue(Action action)
    {
        // Work arriving after the test ended has nowhere to go, as after the app closes.
        try { _queue.Add(action); } catch (InvalidOperationException) { }
    }

    private sealed class Context(PumpedUiThread ui) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) => ui.Enqueue(() => d(state));
        public override void Send(SendOrPostCallback d, object? state) => ui.Invoke(() => d(state));
        public override SynchronizationContext CreateCopy() => this;
    }
}

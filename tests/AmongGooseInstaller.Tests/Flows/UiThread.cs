using System.Collections.Concurrent;

namespace AmongGooseInstaller.Tests.Flows;

/// <summary>
/// A UI thread like the Avalonia dispatcher: a thread of its own with <see cref="SynchronizationContext"/> that
/// works through jobs in order. Continuations after <c>await</c> and <c>IUiDispatcher.Post</c> land there,
/// background work (<c>Task.Run</c>) runs alongside. This way the flow tests show the same overtaking as the window.
/// </summary>
internal sealed class UiThread : SynchronizationContext
{
    /// <summary>Longest run time of a test on the UI thread; after that it counts as hung.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = [];
    private readonly Thread _thread;

    private UiThread(Thread thread) => _thread = thread;

    /// <summary>UI thread of the running test or null outside of <see cref="RunAsync"/>.</summary>
    public static UiThread? CurrentUi => SynchronizationContext.Current as UiThread;

    /// <summary>Is the caller currently running on this UI thread?</summary>
    public bool IsCurrent => Thread.CurrentThread == _thread;

    public override void Post(SendOrPostCallback d, object? state)
    {
        try { _queue.Add((d, state)); }
        catch (InvalidOperationException) { /* Test ist zu Ende: späte Aufträge (Takt, Abbruch beim Aufräumen) verfallen */ }
    }

    public override void Send(SendOrPostCallback d, object? state)
    {
        if (IsCurrent)
        {
            d(state);
            return;
        }
        using var done = new ManualResetEventSlim();
        Exception? error = null;
        Post(_ =>
        {
            try { d(state); }
            catch (Exception ex) { error = ex; }
            finally { done.Set(); }
        }, null);
        done.Wait();
        if (error != null) throw error;
    }

    public override SynchronizationContext CreateCopy() => this;

    /// <summary>Runs a test on a fresh UI thread until it is done; exceptions arrive at the caller.</summary>
    public static Task RunAsync(Func<Task> body)
    {
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var ui = new UiThread(Thread.CurrentThread);
            SetSynchronizationContext(ui);
            try
            {
                Task task;
                try { task = body(); }
                catch (Exception ex) { task = Task.FromException(ex); }
                // Once the test is done the queue accepts nothing more; what is already in it still runs through
                task.ContinueWith(_ => ui._queue.CompleteAdding(), CancellationToken.None,
                                  TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                foreach (var (callback, state) in ui._queue.GetConsumingEnumerable()) callback(state);
                task.GetAwaiter().GetResult();
                finished.SetResult();
            }
            catch (Exception ex)
            {
                finished.SetException(ex);
            }
        })
        {
            IsBackground = true,
            Name = "UI-Thread (Test)",
        };
        thread.Start();
        return finished.Task.WaitAsync(Timeout);
    }

    /// <inheritdoc cref="RunAsync(Func{Task})"/>
    public static Task Run(Action body) => RunAsync(() =>
    {
        body();
        return Task.CompletedTask;
    });
}

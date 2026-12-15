namespace AmongGooseInstaller.App.ViewModels;

/// <summary>
/// Counts recomputations running in the background (storage location, replace or additional). A click must not see a half state:
/// whoever needs the state (Installieren, "Los geht’s", Esc)
/// waits with <see cref="WhenIdleAsync"/> until none is running. Use on the UI thread only.
/// </summary>
public sealed class PendingWork
{
    private int _running;
    private TaskCompletionSource? _idle;

    /// <summary>At least one recomputation is running.</summary>
    public bool IsRunning => _running > 0;

    /// <summary>Runs <paramref name="work"/> and counts it as running for that time.</summary>
    public async Task RunAsync(Func<Task> work)
    {
        _running++;
        try { await work(); }
        finally
        {
            if (--_running == 0)
            {
                var idle = _idle;
                _idle = null;
                idle?.TrySetResult();
            }
        }
    }

    /// <inheritdoc cref="RunAsync(Func{Task})"/>
    public async Task<T> RunAsync<T>(Func<Task<T>> work)
    {
        T result = default!;
        await RunAsync(async () => result = await work());
        return result;
    }

    /// <summary>Waits until no recomputation is running any more, including any that arrived during the wait.</summary>
    public async Task WhenIdleAsync()
    {
        while (_running > 0)
            await (_idle ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
    }
}

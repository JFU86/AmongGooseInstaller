namespace AmongGooseInstaller.Core.Mods;

/// <summary>
/// Cancelling an installation or an update with a point of no return. From <see cref="Commit"/> on,
/// mod folders or the launcher are changed, a later cancel has no effect. Cancel and commit
/// exclude each other atomically: a click shortly before the point never reports "cancelled" while everything still
/// runs to the end.
/// </summary>
public sealed class WorkCancel
{
    private readonly CancellationTokenSource _cts = new();
    private int _state;   // 0 = open, 1 = cancelled, 2 = point of no return reached

    public CancellationToken Token => _cts.Token;
    public bool IsCancelled => Volatile.Read(ref _state) == 1;
    public bool IsCommitted => Volatile.Read(ref _state) == 2;

    /// <summary>Cancels as long as the point of no return has not been reached; otherwise false.</summary>
    public bool TryCancel()
    {
        if (Interlocked.CompareExchange(ref _state, 1, 0) != 0) return false;
        _cts.Cancel();
        return true;
    }

    /// <summary>Point of no return; if cancelled before, the work ends here with OperationCanceledException.</summary>
    public void Commit()
    {
        if (Interlocked.CompareExchange(ref _state, 2, 0) == 1)
            throw new OperationCanceledException(_cts.Token);
    }
}

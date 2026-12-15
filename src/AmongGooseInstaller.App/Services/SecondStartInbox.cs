using AmongGooseInstaller.Core.Launcher;

namespace AmongGooseInstaller.App.Services;

/// <summary>
/// Commands of second starts that arrive before the window exists. <c>Main</c> listens on the
/// pipe right after the mutex, before the window is shown; a second start waits only 3 s for the connection
/// (<see cref="SingleInstance.HandOver"/>), building the window can take longer. Until
/// <see cref="Deliver"/> the inbox collects the commands, afterwards it passes each on at once: each exactly once and
/// in the order of arrival.
/// </summary>
public sealed class SecondStartInbox
{
    private readonly Lock _gate = new();
    private List<string?>? _waiting = [];
    private Action<string?>? _target;

    /// <summary>Listen on the pipe of <paramref name="instance"/> (thread "SingleInstance") and collect the commands.</summary>
    public static SecondStartInbox Listen(SingleInstance instance)
    {
        var inbox = new SecondStartInbox();
        instance.SecondStart += inbox.Receive;
        instance.Listen();
        return inbox;
    }

    /// <summary>A command arrives (thread of the pipe): collect or pass on at once.</summary>
    public void Receive(string? command)
    {
        // Pass on under the lock: so no new command overtakes the collected ones. The target only enqueues.
        lock (_gate)
        {
            if (_target == null) _waiting!.Add(command);
            else _target(command);
        }
    }

    /// <summary>
    /// From now on to <paramref name="target"/> (must not block, e.g. "enqueue on the UI thread"), the
    /// collected commands first. Allowed only once.
    /// </summary>
    public void Deliver(Action<string?> target)
    {
        lock (_gate)
        {
            if (_target != null) throw new InvalidOperationException("The commands of second starts already go to a target.");
            var waiting = _waiting!;
            _waiting = null;
            _target = target;
            foreach (var command in waiting) target(command);
        }
    }
}

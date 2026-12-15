using AmongGooseInstaller.Core.Launcher;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.App.Services;

/// <summary>
/// Single instance in the running window. The start claims the mutex and hands it over here through <c>AppServices.CreateMain(…, mutex)</c>;
/// second starts arrive through the pipe (collected in a <see cref="SecondStartInbox"/> from the mutex on) and land on
/// the UI thread in <c>MainViewModel.HandleCommand</c>.
/// </summary>
public sealed class SingleInstanceService(LauncherContext ctx, SingleInstance? instance, Mutex? mutex = null)
{
    public static readonly TimeSpan ClaimInterval = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Mutex of this launcher or null (second copy next to the set-up one or after setup). Without it this
    /// launcher counts as a second copy: "Nicht jetzt" then hands over to the running one and ends itself.
    /// </summary>
    public Mutex? Mutex { get; set; } = mutex;

    /// <summary>This launcher is the only one (holds the mutex).</summary>
    public bool OwnsInstance => Mutex != null;

    /// <summary>Bring the running (set-up) launcher to the front and give it the command.</summary>
    public void HandOver(string? command) => instance?.HandOver(command);

    /// <summary>Wait for second starts now; every command arrives on the UI thread.</summary>
    public void Listen(Action<string?> onCommand)
    {
        if (instance == null) return;
        Deliver(SecondStartInbox.Listen(instance), onCommand);
    }

    /// <summary>
    /// Pass the commands of an inbox that already listens on the pipe (Main, right after the mutex) to <paramref name="onCommand"/>:
    /// first the collected ones, then every new one, all on the UI thread and in the order of arrival.
    /// </summary>
    public void Deliver(SecondStartInbox inbox, Action<string?> onCommand) =>
        inbox.Deliver(command => ctx.Ui.Post(() => onCommand(command)));

    /// <summary>
    /// After setup: take over the role as soon as the previous launcher is closed (try every 2 s). The mutex
    /// belongs to the thread that claims it, and <see cref="Release"/> releases it at the end on the UI thread; so
    /// every attempt claims it on the UI thread, no matter where the waiting ends.
    /// </summary>
    public async Task ClaimLaterAsync(Action<string?> onCommand, CancellationToken cancel)
    {
        if (instance == null) return;
        while (!cancel.IsCancellationRequested)
        {
            try { await ctx.Delay.Delay(ClaimInterval, cancel); }
            catch (OperationCanceledException) { return; }
            if (await OnUiThreadAsync(() => TryTakeOver(instance, onCommand, cancel))) return;
        }
    }

    /// <summary>One attempt on the UI thread; true = done (role taken over or program end).</summary>
    private bool TryTakeOver(SingleInstance owner, Action<string?> onCommand, CancellationToken cancel)
    {
        // At the end the UI thread cancels first and then releases: afterwards claim nothing that nobody would release
        if (cancel.IsCancellationRequested) return true;
        var mutex = owner.Claim(0);
        if (mutex == null) return false;
        Mutex = mutex;
        Listen(onCommand);
        ctx.Core.Log.Write(Strings.Log_PreviousLauncherClosed);
        return true;
    }

    private Task<bool> OnUiThreadAsync(Func<bool> work)
    {
        if (ctx.Ui.CheckAccess()) return Task.FromResult(work());
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        ctx.Ui.Post(() =>
        {
            try { done.SetResult(work()); }
            catch (Exception ex) { done.SetException(ex); }
        });
        return done.Task;
    }

    /// <summary>At the end: write "Ende" to the log and release the mutex (only with a mutex).</summary>
    public void Release()
    {
        var mutex = Mutex;
        if (mutex == null) return;
        ctx.Core.Log.Write(Strings.Log_End);
        try { mutex.ReleaseMutex(); } catch (Exception) { }
        Mutex = null;
    }
}

using AmongGooseInstaller.App.ViewModels;
using AmongGooseInstaller.Core.Profiles;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.App.Services;

/// <summary>
/// Switch the profile back after the game and catch up an open switch back.
/// </summary>
public sealed class ProfileSessionService(LauncherContext ctx, SteamWatcher steam)
{
    public static readonly TimeSpan ExitSettle = TimeSpan.FromMilliseconds(1500);
    public static readonly TimeSpan ExitPoll = TimeSpan.FromMilliseconds(1000);

    /// <summary>Already reported error on switching back; is not repeated every two seconds.</summary>
    public string? ProfileError { get; private set; }

    /// <summary>
    /// The game has ended. If it restarted itself: switch back only when really none is running
    /// any more. Errors are not lost: <see cref="RecoverAsync"/> catches up the switch back.
    /// </summary>
    public async Task OnGameProcessExitedAsync(string exe, string displayName, ProfileSession session, string? fingerprintBefore)
    {
        Exception? error = null;
        try
        {
            await ctx.Delay.Delay(ExitSettle);
            while (ctx.Core.Platform.Game.IsGameRunning()) await ctx.Delay.Delay(ExitPoll);

            await ctx.RunProfileAsync(() =>
            {
                ctx.Core.Profiles.Finish(session);
                if (!session.Swapped) ctx.Core.ProfileGuard.RecordAfterSession(exe, displayName, fingerprintBefore);
            });
        }
        catch (Exception ex)
        {
            error = ex;
        }
        await OnGameExitedAsync(displayName, session, error);
    }

    private async Task OnGameExitedAsync(string displayName, ProfileSession session, Exception? error)
    {
        ctx.Busy.Set(false);
        await steam.RefreshAsync();
        if (error != null)
        {
            ProfileError = error.Message;
            ctx.Status.ShowError(session.Swapped
                ? string.Format(Strings.Profile_Ended_Pending, displayName)
                : string.Format(Strings.Profile_Ended_Problem, displayName), error);
        }
        else
        {
            ctx.Status.Set(StatusKind.Info, 0, string.Format(session.Swapped ? Strings.Profile_Ended_Back : Strings.Profile_Ended_Plain,
                displayName, StatusViewModel.Sub));
        }
        ctx.Window.BringToFront();
    }

    /// <summary>
    /// Catches up a switch back, for example if the launcher was closed during the game.
    /// Runs on loading and every two seconds, but waits as long as an Among Us is still running.
    /// </summary>
    public async Task RecoverAsync()
    {
        // A previous attempt is still running (tick and loading can overtake each other): skip this one
        if (_recovering) return;
        var profiles = ctx.Core.Profiles;
        // A game start that is still checking catches up the switch back itself
        if (ctx.IsBusy || ctx.Busy.LaunchPreparing || !profiles.HasPending)
        {
            if (!ctx.IsBusy) ProfileError = null;
            return;
        }
        _recovering = true;
        try
        {
            if (!await ctx.RunProfileAsync(profiles.TryRecover)) return;
            ProfileError = null;
            if (Interrupted) return;   // a start that has begun in the meantime reports itself
            ctx.Status.Set(StatusKind.Info, 0, string.Format(Strings.Profile_Recovered, StatusViewModel.Sub));
        }
        catch (Exception ex)
        {
            if (Interrupted) return;   // the tick tries again when nothing runs any more
            if (ProfileError == ex.Message) return;   // do not report every two seconds
            ProfileError = ex.Message;
            ctx.Status.ShowError(Strings.Profile_RecoverFailed, ex);
        }
        finally
        {
            _recovering = false;
        }
    }

    private bool _recovering;

    /// <summary>A game start began during the switch back; its message takes precedence.</summary>
    private bool Interrupted => ctx.IsBusy || ctx.Busy.LaunchPreparing;
}

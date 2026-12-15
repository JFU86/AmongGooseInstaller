using AmongGooseInstaller.App.ViewModels;
using AmongGooseInstaller.Core.Profiles;
using AmongGooseInstaller.Core.Steam;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.App.Services;

/// <summary>
/// Game start. Checks the profile, waits for Steam, switches the profile, starts the mod or the
/// original through Steam and minimizes the launcher; it comes back through <see cref="ProfileSessionService"/>.
/// </summary>
public sealed class GameLaunchService(LauncherContext ctx, SteamWatcher steam, ProfileSessionService sessions)
{
    public const int SteamTimeoutSeconds = 60;
    public const string OriginalName = "Among Us";
    public const string RunOriginalUri = "steam://rungameid/" + SteamLibrary.AmongUsAppId;

    /// <summary>When starting through Steam: wait at most two minutes until Among Us runs (Steam may load an update first).</summary>
    public const int SteamGameWaitSeconds = 120;

    public static readonly TimeSpan SteamGamePoll = TimeSpan.FromSeconds(1);

    /// <summary>Without <paramref name="folder"/> the original Among Us starts through Steam.</summary>
    public async Task LaunchAsync(string? folder, string displayName)
    {
        if (ctx.IsBusy || ctx.Busy.LaunchPreparing) return;
        // Until the lock: no switch back and no second start
        ctx.Busy.LaunchPreparing = true;
        Prepared? prepared;
        try { prepared = await PrepareAsync(folder, displayName); }
        finally { ctx.Busy.LaunchPreparing = false; }
        if (prepared == null) return;
        if (ctx.IsBusy) return;   // something else was started during the confirmation question
        await StartAsync(prepared, displayName);
    }

    /// <summary>What the preparation determined for the actual start.</summary>
    private sealed record Prepared(bool Original, string Exe, string? GameVersion, bool AllowNewProfile, bool ForceNewProfile);

    /// <summary>Check mod and game, plan the profile and ask if needed; null = do not start.</summary>
    private async Task<Prepared?> PrepareAsync(string? folder, string displayName)
    {
        var core = ctx.Core;

        bool original = folder == null;
        string? exe = await Task.Run(() => original ? core.Steam.TryFindOriginalExe() : core.Steam.TryFindModExe(folder));
        if (exe == null)
        {
            ctx.Status.Set(StatusKind.Error, 0, original
                ? string.Format(Strings.Game_NotInstalledOriginal, StatusViewModel.Sub)
                : string.Format(Strings.Game_NotInstalledMod, displayName, StatusViewModel.Sub));
            return null;
        }

        if (core.Platform.Game.IsGameRunning())
        {
            ctx.Status.Set(StatusKind.Error, 0, string.Format(Strings.Game_AlreadyRunning, StatusViewModel.Sub));
            return null;
        }

        // Plan the profile: older game versions cannot cope with the profile of newer versions, the
        // screen stays black. Ask only if no matching profile is saved.
        string? gameVersion = null;
        bool allowNewProfile = false, forceNewProfile = false;
        try
        {
            ProfilePlan plan = await ctx.RunProfileAsync(() =>
            {
                gameVersion = ProfileGuard.ReadGameVersion(exe);
                core.Profiles.TryRecover();
                return core.Profiles.Plan(gameVersion);
            });
            if (plan.NeedsConfirmation)
            {
                int answer = await ctx.Dialogs.ShowNewProfileAsync(displayName, plan);
                if (answer != 2)
                {
                    if (answer != DialogService.Interrupted) ctx.Status.Set(StatusKind.Info, 0, Strings.Game_Cancelled);
                    return null;
                }
                allowNewProfile = true;
            }
            else if (plan.Kind == ProfilePlanKind.Unknown)
            {
                // Format unknown: estimate from the game versions
                var check = await ctx.RunProfileAsync(() => core.ProfileGuard.Check(exe, displayName));
                if (check.Mismatch)
                {
                    int choice = await ctx.Dialogs.ShowProfileMismatchAsync(check);
                    if (choice == DialogService.Interrupted) return null;   // displaced by an error message: do not start
                    if (choice == 0)
                    {
                        ctx.Status.Set(StatusKind.Info, 0, Strings.Game_Cancelled);
                        return null;
                    }
                    forceNewProfile = choice == 2;
                }
            }
        }
        catch (Exception ex)
        {
            ctx.Status.ShowError(Strings.Game_ProfilePrepareFailed, ex);
            return null;
        }
        return new Prepared(original, exe, gameVersion, allowNewProfile, forceNewProfile);
    }

    /// <summary>Lock, wait for Steam, switch profile, start the game and minimize the launcher.</summary>
    private async Task StartAsync(Prepared p, string displayName)
    {
        var core = ctx.Core;
        ctx.Busy.Set(true);
        var cts = ctx.Busy.LaunchCts = new CancellationTokenSource();
        var ct = cts.Token;

        try
        {
            if (!await Task.Run(core.Steam.IsSteamReady))
            {
                steam.SetStarting();
                ctx.Status.Set(StatusKind.Busy, 0, SteamWaitText(displayName, 0), indeterminate: true, cancellable: true);

                await Task.Run(() => core.Steam.EnsureSteamReady(SteamTimeoutSeconds, ct,
                    (seconds, steamRunning) => ctx.Ui.Post(() =>
                        ctx.Status.Set(StatusKind.Busy, 0, SteamWaitText(displayName, seconds, steamRunning), indeterminate: true, cancellable: true))), ct);
            }
            await steam.StopStartingAsync();
            // "Abbrechen" or closing came while the chip was being updated: do not switch any more
            ct.ThrowIfCancellationRequested();

            // Switch only now: while waiting for Steam it can still be cancelled. Until the game runs or the
            // profile is back, the window does not close (otherwise the switch would be left half done).
            ProfileSession session = await ctx.HoldCloseAsync(() => SwitchAndStartAsync(p, displayName, ct));

            string? note = ProfileNote(session.Plan);
            ctx.Status.Set(StatusKind.Success, 100, note == null
                ? string.Format(Strings.Game_Started, displayName, StatusViewModel.Sub)
                : string.Format(Strings.Game_StartedWithNote, displayName, StatusViewModel.Sub, note));
            ctx.Window.Minimize();
            // Busy stays set until the game has ended (prevents a double start)
        }
        catch (OperationCanceledException)
        {
            await steam.StopStartingAsync();
            ctx.Busy.Set(false);
            ctx.Status.Set(StatusKind.Info, 0, Strings.Game_Cancelled);
        }
        catch (Exception ex)
        {
            await steam.StopStartingAsync();
            ctx.Busy.Set(false);
            ctx.Status.ShowError(string.Format(Strings.Game_StartFailed, displayName), ex);
        }
    }

    /// <summary>Switch profile and start the game; if the start fails or "Abbrechen" came, switch back at once.</summary>
    private async Task<ProfileSession> SwitchAndStartAsync(Prepared p, string displayName, CancellationToken ct)
    {
        var core = ctx.Core;
        var (session, fingerprintBefore) = await ctx.RunProfileAsync(() =>
            (core.Profiles.Begin(p.GameVersion, p.AllowNewProfile, p.ForceNewProfile), core.ProfileGuard.Fingerprint()));
        try
        {
            // Cancelled or closed while switching: back instead of starting
            ct.ThrowIfCancellationRequested();
            string exe = p.Exe;
            if (p.Original)
            {
                // Steam itself starts the original (play time, overlay, updates); the launcher recognizes the end by the process
                core.Platform.Shell.Open(RunOriginalUri);
                _ = WatchSteamGameAsync(exe, displayName, session, fingerprintBefore);
            }
            else
            {
                // Registered before the start, so that even a game that ends at once is noticed
                core.Platform.Game.StartGame(exe, () => ctx.Ui.Post(() =>
                    _ = ctx.Crash.Guard(() => sessions.OnGameProcessExitedAsync(exe, displayName, session, fingerprintBefore))));
            }
        }
        catch
        {
            await ctx.RunProfileAsync(() => core.Profiles.Finish(session));   // the game could not be started: switch back at once
            throw;
        }
        return session;
    }
    /// <summary>
    /// When starting through Steam there is no own process to watch: wait until Among Us runs, then wait for the end
    /// as with mods.
    /// </summary>
    private async Task WatchSteamGameAsync(string exe, string displayName, ProfileSession session, string? fingerprintBefore)
    {
        await ctx.Crash.Guard(async () =>
        {
            for (int i = 0; i < SteamGameWaitSeconds && !ctx.Core.Platform.Game.IsGameRunning(); i++)
                await ctx.Delay.Delay(SteamGamePoll);
            await sessions.OnGameProcessExitedAsync(exe, displayName, session, fingerprintBefore);
        });
    }

    /// <summary>Note for the status about what happened to the profile, or null.</summary>
    public static string? ProfileNote(ProfilePlan plan)
    {
        if (plan.Kind == ProfilePlanKind.NewProfile)
            return Strings.Game_ProfileNote_New;
        if (plan.Kind != ProfilePlanKind.Switch) return null;
        return plan.Temporary
            ? Strings.Game_ProfileNote_Own
            : Strings.Game_ProfileNote_Fit;
    }

    public static string SteamWaitText(string displayName, int seconds, bool steamRunning = false) =>
        string.Format(steamRunning && seconds >= 5 ? Strings.Game_SteamWait_Login : Strings.Game_SteamWait_Start,
                      StatusViewModel.Sub, displayName, seconds, SteamTimeoutSeconds);
}

using AmongGooseInstaller.App.ViewModels;
using AmongGooseInstaller.Core.Data;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.App.Services;

/// <summary>
/// Uninstall the launcher as under Windows → Apps with the dialogs for blocked and for confirmation.
/// Outside the settings (call with <c>--uninstall</c>) "Abbrechen" or "Verstanden" closes the window.
/// </summary>
public sealed class UninstallLauncherService(LauncherContext ctx)
{
    public static readonly TimeSpan ShutdownDelay = TimeSpan.FromMilliseconds(2500);

    public async Task UninstallAsync(bool fromSettings = false)
    {
        var core = ctx.Core;
        if (core.Platform.Game.IsGameRunning() || core.Profiles.HasPending)
        {
            int answerBusy = await ctx.Dialogs.ShowUninstallBlockedAsync();
            if (!fromSettings && answerBusy != DialogService.Interrupted) ctx.Window.Close();
            return;
        }

        // Per mod with an existing folder the size in the background (sum for the checkbox)
        var mods = await Task.Run(() => core.State.Folders()
            .Select(core.State.Get)
            .OfType<InstalledMod>()
            .Select(m => (Mod: m, Path: core.Steam.FindModFolder(m.Folder)))
            .Where(x => x.Path != null)
            .Select(x => new ModToRemove(x.Mod.Folder!, x.Path!, core.CopyInfo.SizeOf(x.Mod)))
            .ToList());

        var (answer, withMods) = await ctx.Dialogs.ShowUninstallLauncherAsync(core.Setup.InstallDir, mods);
        if (answer != 2)
        {
            if (!fromSettings && answer != DialogService.Interrupted) ctx.Window.Close();
            return;
        }

        ctx.Busy.Set(true);
        try
        {
            if (withMods)
            {
                foreach (var m in mods)
                {
                    string folder = m.Folder;
                    var progress = ctx.Progress<(int percent, string status)>(r =>
                        ctx.Status.Set(StatusKind.Busy, r.percent, string.Format(Strings.Uninstall_Removing, folder)));
                    await Task.Run(() => core.Uninstaller.Uninstall(folder, progress));
                }
            }
            ctx.Status.Set(StatusKind.Busy, 0, Strings.Uninstall_RemovingLauncher, indeterminate: true);
            await Task.Run(core.Setup.RemoveLauncher);
            ctx.Status.Set(StatusKind.Success, 100,
                string.Format(withMods ? Strings.Uninstall_LauncherDoneWithMods : Strings.Uninstall_LauncherDoneKeepMods, StatusViewModel.Sub));
            await ctx.Delay.Delay(ShutdownDelay);
            ctx.Window.Shutdown();
        }
        catch (Exception ex)
        {
            ctx.Busy.Set(false);
            ctx.Status.ShowError(Strings.Uninstall_LauncherIncomplete, ex);
        }
    }
}

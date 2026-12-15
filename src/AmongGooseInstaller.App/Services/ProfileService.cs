using AmongGooseInstaller.App.ViewModels;
using AmongGooseInstaller.Core.Profiles;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.App.Services;

/// <summary>
/// Menu "Profil reparieren" with confirmation question. The existing profile
/// is not deleted but kept; reading the game version and renaming the profile run in the background.
/// </summary>
public sealed class ProfileService(LauncherContext ctx, Func<Task> refreshAsync)
{
    public async Task ResetAsync(ModEntry mod)
    {
        if (ctx.IsBusy || ctx.Busy.LaunchPreparing) return;
        var core = ctx.Core;
        try
        {
            string? exe = await Task.Run(() => core.Steam.TryFindModExe(mod.SelectedFolder));
            if (exe == null)
            {
                await refreshAsync();
                ctx.Status.Set(StatusKind.Error, 0, string.Format(Strings.Mod_NotInstalledAnymore, mod.DisplayName));
                return;
            }
            var (version, active) = await ctx.RunProfileAsync(() =>
            {
                string? v = ProfileGuard.ReadGameVersion(exe);
                core.Profiles.TryRecover();
                return (v, core.Profiles.UsesActiveProfile(v));
            });

            int choice = await ctx.Dialogs.ShowRepairAsync(mod.DisplayName, active, core.Profiles.StoreDir);
            if (choice != 2 || ctx.IsBusy) return;

            // Busy blocks everything else while the reset runs
            ctx.Busy.Set(true);
            string? result;
            try
            {
                result = await ctx.RunProfileAsync(() =>
                {
                    string? r = null;
                    core.Profiles.Reset(version, () => r = core.Repairer.RepairProfile());
                    if (r != null) core.ProfileGuard.ClearState();
                    return r;
                });
            }
            finally
            {
                ctx.Busy.Set(false);
            }
            ctx.Status.Set(StatusKind.Success, 100,
                string.Format(Strings.Profile_ResetDone, mod.DisplayName, StatusViewModel.Sub),
                details: result ?? string.Format(Strings.Dialog_Repair_Details, core.Profiles.StoreDir));
        }
        catch (Exception ex)
        {
            ctx.Dialogs.Close(0);
            ctx.Status.ShowError(Strings.Profile_RepairFailed, ex);
        }
    }
}

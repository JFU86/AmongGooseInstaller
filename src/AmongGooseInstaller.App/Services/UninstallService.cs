using AmongGooseInstaller.App.ViewModels;
using AmongGooseInstaller.Core.Mods;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.App.Services;

/// <summary>
/// Menu "Deinstallieren" of a mod with confirmation question. The mod is deleted for good, not moved to the recycle bin.
/// </summary>
public sealed class UninstallService(LauncherContext ctx, Func<Task> refreshAsync)
{
    public async Task UninstallAsync(ModEntry mod)
    {
        if (ctx.IsBusy) return;
        try
        {
            await RunAsync(mod);
        }
        catch (Exception ex)
        {
            ctx.Dialogs.Close(0);
            ctx.Busy.Set(false);
            ctx.Status.ShowError(Strings.Uninstall_ModFailed, ex);
        }
    }

    private async Task RunAsync(ModEntry mod)
    {
        var core = ctx.Core;
        string? folder = mod.SelectedFolder;
        string? dir = await Task.Run(() => core.Steam.FindModFolder(folder));
        if (dir == null || folder == null)
        {
            await refreshAsync();
            ctx.Status.Set(StatusKind.Error, 0, string.Format(Strings.Uninstall_ModNotFound, mod.DisplayName));
            return;
        }

        long size = await Task.Run(() => ModUninstaller.GetSize(dir));
        string lnk = core.Uninstaller.ShortcutPath(folder);
        var state = core.State.Get(folder);

        bool hasLink = File.Exists(lnk);
        string details = string.Format(Strings.Uninstall_DetailsFolder, dir) +
                         (hasLink ? "\n" + string.Format(Strings.Uninstall_DetailsIcon, lnk) : "") +
                         (state != null ? "\n" + Strings.Uninstall_DetailsEntry : "");
        string name = mod.HasVersions ? $"{mod.DisplayName} {mod.SelectedLabel}" : mod.DisplayName;

        int choice = await ctx.Dialogs.ShowUninstallModAsync(
            mod.HasVersions ? string.Format(Strings.Dialog_UninstallLauncher_Title, $"{mod.DisplayName} {mod.SelectedLabel}")
                           : string.Format(Strings.Dialog_UninstallLauncher_Title, mod.DisplayName),
            size, hasLink, details);
        if (choice != 2) return;

        ctx.Busy.Set(true);
        ctx.Status.Set(StatusKind.Busy, 0, string.Format(Strings.Uninstall_Removing, name));
        var progress = ctx.Progress<(int percent, string status)>(r => ctx.Status.Set(StatusKind.Busy, r.percent, string.Format(Strings.Uninstall_Removing, name)));
        try
        {
            await Task.Run(() => core.Uninstaller.Uninstall(folder, progress));
            await refreshAsync();
            ctx.Status.Set(StatusKind.Success, 100,
                string.Format(Strings.Uninstall_ModRemoved, name, StatusViewModel.Sub));
        }
        catch (Exception ex)
        {
            await refreshAsync();
            ctx.Status.ShowError(string.Format(Strings.Uninstall_ModIncomplete, name), ex);
        }
        finally
        {
            ctx.Busy.Set(false);
        }
    }
}

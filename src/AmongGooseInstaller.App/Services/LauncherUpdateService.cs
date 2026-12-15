using AmongGooseInstaller.App.ViewModels;
using AmongGooseInstaller.Core.Launcher;
using AmongGooseInstaller.Core.Mods;
using AmongGooseInstaller.Core.Net;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.App.Services;

/// <summary>
/// Launcher update. The
/// check runs silently in the background; without internet the notice simply stays away.
/// </summary>
public sealed class LauncherUpdateService(LauncherContext ctx)
{
    /// <summary>Newer version or null (also on every error).</summary>
    public async Task<LauncherManifest?> CheckAsync()
    {
        try
        {
            return await Task.Run(() => ctx.Core.Update.CheckForUpdateAsync(ctx.Core.Download));
        }
        catch (Exception ex)
        {
            // No update notice if the check fails; without a second address the reason is in the log
            ctx.Core.Log.Write(string.Format(Strings.Log_UpdateCheckFailed, ex.GetType().Name, PlainError.Details(ex)));
            return null;
        }
    }

    /// <summary>
    /// Downloads the new EXE next to the running one, verifies it and starts it with <c>--apply-update</c>; after that this
    /// launcher ends. Cancelling is possible until the commit after the checksum.
    /// </summary>
    public async Task UpdateNowAsync(LauncherManifest manifest)
    {
        if (ctx.IsBusy) return;
        var update = ctx.Core.Update;

        ctx.Busy.Set(true);
        string loading = string.Format(Strings.Update_Downloading, manifest.Version, StatusViewModel.Sub);
        var work = ctx.Busy.Work = new WorkCancel();
        ctx.Status.Set(StatusKind.Busy, 0, loading, cancellable: true);
        var progress = ctx.Progress<DownloadProgress>(p =>
        {
            if (ctx.Busy.Work != work || work.IsCancelled || work.IsCommitted) return;   // no late messages
            ctx.Status.Set(StatusKind.Busy, Math.Max(0, p.Percent),
                string.Format(Strings.Update_DownloadingProgress, manifest.Version, StatusViewModel.Sub, p.Describe()), cancellable: true);
        });
        try
        {
            string updatePath = update.UpdatePath;
            await Task.Run(() => LauncherUpdate.DownloadAsync(ctx.Core.Download, manifest, updatePath, progress, work.Token));
            work.Commit();   // from here on cancelling no longer counts; if it came before, it ends here as a cancellation
            ctx.Busy.Work = null;

            ctx.Status.Set(StatusKind.Success, 100,
                string.Format(Strings.Update_Installed, manifest.Version, StatusViewModel.Sub));
            update.StartApply(updatePath, ctx.Core.Setup.CurrentExe);
            ctx.Window.Shutdown();
        }
        catch (OperationCanceledException)
        {
            ctx.Busy.Work = null;
            ctx.Busy.Set(false);
            ctx.Status.Set(StatusKind.Info, 0, string.Format(Strings.Update_Cancelled, StatusViewModel.Sub));
        }
        catch (Exception ex)
        {
            ctx.Busy.Work = null;
            ctx.Busy.Set(false);
            ctx.Status.ShowError(Strings.Update_Failed, ex);
        }
    }
}

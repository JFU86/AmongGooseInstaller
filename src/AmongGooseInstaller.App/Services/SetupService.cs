using System.Globalization;
using AmongGooseInstaller.App.ViewModels;
using AmongGooseInstaller.Core.Launcher;
using CommunityToolkit.Mvvm.ComponentModel;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.App.Services;

/// <summary>
/// Set up the launcher and the notice "SetupHint"
/// after three times "Nicht jetzt".
/// </summary>
public sealed partial class SetupService(LauncherContext ctx, SingleInstanceService instance) : ObservableObject
{
    /// <summary>Notice in the Play tab after three times "Nicht jetzt"; "Einrichten" in it starts <see cref="RunSetupAsync"/>.</summary>
    [ObservableProperty]
    public partial bool SetupHintVisible { get; set; }

    /// <summary>Dialog "Einrichten"; "Nicht jetzt"/Esc counts as a refusal, except for "wieder", from the settings and at −1.</summary>
    public async Task OfferSetupAsync(bool again, bool fromSettings = false)
    {
        int choice = await ctx.Dialogs.ShowSetupAsync(again, ctx.Core.Setup.InstallDir);
        if (choice != 2)
        {
            if (!again && !fromSettings && choice != DialogService.Interrupted) Decline();
            return;
        }
        await RunSetupAsync();
    }

    /// <summary>"Nicht jetzt": count; after the third time only the notice asks.</summary>
    public void Decline()
    {
        ctx.Core.Setup.Decline();
        if (!ctx.Core.Setup.ShouldAsk) SetupHintVisible = true;
    }

    /// <summary>Copies the launcher to the fixed location, starts it from there and ends this copy.</summary>
    public async Task RunSetupAsync(bool desktopLink = true)
    {
        if (ctx.IsBusy) return;
        var setup = ctx.Core.Setup;
        ctx.Busy.Set(true);
        ctx.Status.Set(StatusKind.Busy, 0, Strings.Setup_Running, indeterminate: true);
        try
        {
            string current = setup.CurrentExe;
            await Task.Run(() => setup.Install(current, desktopLink));
            var self = ctx.Core.Platform.SelfReplace;
            self.Start(setup.InstalledExe,
                $"{LauncherSetup.AfterSetupArgument} \"{current}\" {self.CurrentProcessId.ToString(CultureInfo.InvariantCulture)}",
                setup.InstallDir);
            ctx.Window.Shutdown();
        }
        catch (Exception ex)
        {
            ctx.Busy.Set(false);
            ctx.Status.ShowError(Strings.Setup_Failed, ex);
        }
    }

    /// <summary>
    /// Starts this launcher again (<c>--restart &lt;pid&gt;</c>, it waits for this copy to end) and closes the window; used
    /// after a language change. The caller makes sure nothing is running.
    /// </summary>
    public void Restart()
    {
        var setup = ctx.Core.Setup;
        var self = ctx.Core.Platform.SelfReplace;
        string exe = setup.CurrentExe;
        self.Start(exe, $"{StartArguments.RestartArgument} {self.CurrentProcessId.ToString(CultureInfo.InvariantCulture)}",
                   Path.GetDirectoryName(exe) ?? setup.InstallDir);
        ctx.Window.Shutdown();
    }

    /// <summary>Runs in the set-up launcher: report success and clean up the downloaded file.</summary>
    public async Task AfterSetupAsync(string oldExe, string? oldPid)
    {
        var setup = ctx.Core.Setup;
        SetupHintVisible = false;
        string done = Strings.Setup_Done;
        string where = string.Format(setup.HasDesktopLink ? Strings.Setup_FoundDesktop : Strings.Setup_FoundMenu,
                                     StatusViewModel.Sub, LauncherSetup.AppName);
        ctx.Status.Set(StatusKind.Success, 100, $"{done}\n{where}");

        _ = int.TryParse(oldPid, NumberStyles.Integer, CultureInfo.InvariantCulture, out int pid);
        bool deleted = await Task.Run(() => setup.TryDeleteOldCopy(oldExe, pid));
        if (!ctx.IsBusy && !deleted && File.Exists(oldExe) && !setup.SamePath(oldExe, setup.InstalledExe))
            ctx.Status.Set(StatusKind.Success, 100, $"{done}\n{where}\n{StatusViewModel.Sub}{Strings.Setup_DeleteDownload}",
                           details: string.Format(Strings.Setup_DownloadedFile, oldExe));
    }

    /// <summary>This file is newer than the set-up launcher: replace it via the update path.</summary>
    public async Task OfferNewerCopyAsync(Version installed)
    {
        var setup = ctx.Core.Setup;
        bool running = await Task.Run(() => setup.RunningInstalled().Count > 0);
        int choice = await ctx.Dialogs.ShowNewerCopyAsync(ctx.Core.Update.CurrentText, installed, running, setup.InstalledExe);
        if (choice == DialogService.Interrupted) return;   // displaced by an error message: decide nothing
        if (choice != 2 || ctx.IsBusy)
        {
            // If the set-up launcher is running, only it stays open: bring it to the front, close this copy
            if (!instance.OwnsInstance && !ctx.IsBusy)
            {
                instance.HandOver(null);
                ctx.Window.Shutdown();
            }
            return;
        }

        // Locked while the set-up launcher is being closed: the ending below would otherwise end an installation that has
        // begun in the meantime in the middle of copying
        ctx.Busy.Set(true);
        try
        {
            if (!await Task.Run(setup.CloseRunningInstalled))
            {
                ctx.Busy.Set(false);
                ctx.Status.Set(StatusKind.Error, 0, string.Format(Strings.Setup_CloseFailed, StatusViewModel.Sub));
                return;
            }
            ctx.Status.Set(StatusKind.Success, 100, string.Format(Strings.Setup_Updating, StatusViewModel.Sub));
            ctx.Core.Update.StartApply(setup.CurrentExe, setup.InstalledExe);
        }
        catch
        {
            ctx.Busy.Set(false);   // the caller reports errors; the buttons must not stay locked
            throw;
        }
        ctx.Window.Shutdown();
    }
}

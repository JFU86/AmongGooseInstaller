using AmongGooseInstaller.App.ViewModels;
using AmongGooseInstaller.Core.Data;
using AmongGooseInstaller.Core.Mods;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.App.Services;

/// <summary>The four paths when clicking "Installieren".</summary>
public enum InstallWay
{
    /// <summary>(1) Exactly this version is already there: reinstall, settings stay.</summary>
    Reinstall,
    /// <summary>(2) "Zusätzlich installieren": own copy, settings from the newest copy.</summary>
    AddCopy,
    /// <summary>(3) Replace a copy with a number: the folder gets the new number.</summary>
    ReplaceRenamed,
    /// <summary>(4) First installation (at the chosen location) or replace the copy without a number (overwrite files).</summary>
    Install,
}

/// <summary>What is chosen in the Install tab and what is on the disk - input of the path choice.</summary>
public sealed record InstallFacts(
    ModVersion Version,
    IReadOnlyList<InstalledMod> Copies,
    bool ChoiceVisible,
    bool AddChosen,
    string? ReplaceTarget,
    string? LocationRoot,
    string? PickedRoot,
    bool Shortcut,
    /// <summary>A folder with the name without a number already exists (in the Steam folder or at the target place of the additional copy).</summary>
    bool PlainFolderExists);

/// <summary>Result of the path choice: which call of <see cref="ModInstaller"/> with which values.</summary>
public sealed record InstallPlan(
    InstallWay Way,
    string? Folder,
    string? Root,
    bool Shortcut,
    string? ConfigFrom = null,
    string? ReplaceFolder = null,
    /// <summary>Remove the outdated entry of this folder beforehand.</summary>
    string? DropStale = null,
    /// <summary>Remember the self-chosen location for the next new mod (value <see cref="RememberedRoot"/>, null deletes it).</summary>
    bool RememberRoot = false,
    /// <summary>
    /// Location to remember: the location of the row "Speicherort", not
    /// <see cref="Root"/> - when replacing the copy without a number the folder stays, but the chosen location is remembered anyway.
    /// </summary>
    string? RememberedRoot = null);

/// <summary>Outcome of a flow with cancel.</summary>
public enum WorkResult
{
    Done,
    Cancelled,
    Failed,
}

/// <summary>
/// Install and reinstall. The work runs in the background, progress and
/// messages arrive on the UI thread. Cancelling is possible up to the point of no return (before 70 %).
/// </summary>
public sealed class InstallService(LauncherContext ctx, ModListService mods, Func<Task> refreshAsync)
{
    /// <summary>Facts from the disk for the path choice (in the background).</summary>
    public Task<InstallFacts> GatherAsync(ModVersion version, bool choiceVisible, bool addChosen, string? replaceTarget,
                                          string? locationRoot, string? pickedRoot, bool shortcut) => Task.Run(() =>
    {
        var copies = mods.PresentCopies(version);
        string? addRoot = locationRoot ?? ctx.Core.Steam.DefaultModRoot();
        bool plainExists = ctx.Core.Steam.FindModFolder(version.FolderName) != null
                           || (addRoot != null && Directory.Exists(Path.Combine(addRoot, version.FolderName)));
        return new InstallFacts(version, copies, choiceVisible, addChosen, replaceTarget, locationRoot, pickedRoot, shortcut, plainExists);
    });

    /// <summary>Executes a plan: busy, "Wird vorbereitet …", progress, cancel and error message.</summary>
    public async Task<WorkResult> InstallAsync(InstallPlan plan, ModVersion version)
    {
        if (plan.DropStale != null) mods.DropStaleEntry(plan.DropStale);
        if (plan.RememberRoot) ctx.Core.Location.Remembered = plan.RememberedRoot;

        var work = ctx.Busy.Work = new WorkCancel();
        ctx.Busy.Set(true);
        ctx.Status.Set(StatusKind.Busy, 0, Strings.Install_Preparing);
        var progress = ctx.Progress<(int percent, string status)>(r => { if (ctx.Busy.Work == work) OnInstallProgress(r.percent, r.status); });
        try
        {
            await Task.Run(() => Run(plan, version, progress, work));
            await refreshAsync();
            return WorkResult.Done;
        }
        catch (OperationCanceledException)
        {
            ctx.Status.ShowCancelled(Strings.Install_Cancelled);
            return WorkResult.Cancelled;
        }
        catch (Exception ex)
        {
            ctx.Status.ShowError(string.Format(Strings.Install_Failed, version.Name), ex);
            return WorkResult.Failed;
        }
        finally
        {
            ctx.Busy.Work = null;
            ctx.Busy.Set(false);
        }
    }

    private void Run(InstallPlan plan, ModVersion version, IProgress<(int percent, string status)> progress, WorkCancel work)
    {
        switch (plan.Way)
        {
            case InstallWay.Reinstall:
                new ModInstaller(ctx.Core, version, progress, false, plan.Folder, cancel: work).ReinstallMod();
                break;
            case InstallWay.AddCopy:
                new ModInstaller(ctx.Core, version, progress, plan.Shortcut, plan.Folder, plan.Root, work).InstallMod(plan.ConfigFrom);
                break;
            case InstallWay.ReplaceRenamed:
                new ModInstaller(ctx.Core, version, progress, false, plan.Folder, cancel: work).ReplaceRenamed(plan.ReplaceFolder!);
                break;
            default:
                new ModInstaller(ctx.Core, version, progress, plan.Shortcut, null, plan.Root, work).InstallMod();
                break;
        }
    }

    /// <summary>
    /// Progress of <see cref="ModInstaller"/>: a leading "✔ " reports completion (the bar shows the symbol),
    /// technical details after <see cref="ModInstaller.DetailsMark"/> go under "Details anzeigen".
    /// </summary>
    public void OnInstallProgress(int percent, string status)
    {
        string? details = null;
        int mark = status.IndexOf(ModInstaller.DetailsMark);
        if (mark >= 0)
        {
            details = status[(mark + 1)..];
            status = status[..mark];
        }
        var work = ctx.Busy.Work;
        if (status.StartsWith('✔'))
            ctx.Status.Set(StatusKind.Success, percent, status.TrimStart('✔', ' ') + $"\n{StatusViewModel.Sub}{Strings.Install_CanStart}",
                           details: details == null ? null : string.Format(Strings.Install_DetailsPlace, details));
        else if (work != null && !work.IsCancelled)   // after "Abbrechen" no late messages any more
            ctx.Status.Set(StatusKind.Busy, percent, status.Replace("\n", "\n" + StatusViewModel.Sub),
                           cancellable: !work.IsCommitted && percent < ModInstaller.CancelUntilPercent);
    }

    /// <summary>
    /// Version for "Neu installieren": the installed one if it is still in the version list (the ZIP may have been replaced under
    /// the same name), otherwise for the copy without a number the newest. Null without a version list.
    /// </summary>
    public static ModVersion? ReinstallVersion(ModEntry mod, IReadOnlyList<ModVersion> versions)
    {
        var state = mod.Selected;
        ModVersion? installed = state?.Name == null ? null
            : versions.FirstOrDefault(v => v.Name == state.Name
                  && string.Equals(v.FolderName, mod.FolderName, StringComparison.OrdinalIgnoreCase));
        if (installed != null) return installed;
        // Copy with a version number in the name: never put a different version into it
        bool plain = string.Equals(mod.SelectedFolder, mod.FolderName, StringComparison.OrdinalIgnoreCase);
        return plain ? mod.Latest : null;
    }

    /// <summary>Menu "Mod neu installieren" with confirmation question.</summary>
    public async Task ReinstallAsync(ModEntry mod, IReadOnlyList<ModVersion> versions)
    {
        if (ctx.IsBusy) return;
        try
        {
            string? folder = mod.SelectedFolder;
            bool present = await Task.Run(() => ctx.Core.Steam.FindModFolder(folder) != null && ctx.Core.Steam.TryFindModExe(folder) != null);
            if (!present)
            {
                await refreshAsync();
                ctx.Status.Set(StatusKind.Error, 0, string.Format(Strings.Mod_NotInstalledAnymore, mod.DisplayName));
                return;
            }
            ModVersion? version = ReinstallVersion(mod, versions);
            if (version == null) return;

            var state = ctx.Core.State.Get(folder);
            bool sameVersion = state != null && state.Name == version.Name;
            string? path = ctx.Core.Steam.FindModFolder(folder);
            int choice = await ctx.Dialogs.ShowReinstallAsync(
                mod.HasVersions ? string.Format(Strings.Install_ReinstallTitleVersion, mod.DisplayName, mod.SelectedLabel)
                                : string.Format(Strings.Install_ReinstallTitle, mod.DisplayName),
                version, sameVersion, path);
            if (choice != 2 || ctx.IsBusy) return;

            ctx.Busy.Set(true);
            ctx.Status.Set(StatusKind.Busy, 0, string.Format(Strings.Install_Reinstalling, mod.DisplayName));
            var work = ctx.Busy.Work = new WorkCancel();
            var progress = ctx.Progress<(int percent, string status)>(r => { if (ctx.Busy.Work == work) OnInstallProgress(r.percent, r.status); });
            try
            {
                await Task.Run(() => new ModInstaller(ctx.Core, version, progress, false, folder, cancel: work).ReinstallMod());
                await refreshAsync();
            }
            catch (OperationCanceledException)
            {
                ctx.Status.ShowCancelled(Strings.Install_ReinstallCancelled);
            }
            catch (Exception ex)
            {
                await refreshAsync();
                ctx.Status.ShowError(string.Format(Strings.Install_ReinstallFailed, mod.DisplayName), ex);
            }
            finally
            {
                ctx.Busy.Work = null;
                ctx.Busy.Set(false);
            }
        }
        catch (Exception ex)
        {
            ctx.Dialogs.Close(0);
            ctx.Busy.Set(false);
            ctx.Status.ShowError(string.Format(Strings.Install_ReinstallFailed, mod.DisplayName), ex);
        }
    }
}

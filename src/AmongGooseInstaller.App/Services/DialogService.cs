using AmongGooseInstaller.App.ViewModels;
using AmongGooseInstaller.Core.Launcher;
using AmongGooseInstaller.Core.Mods;
using AmongGooseInstaller.Core.Profiles;
using AmongGooseInstaller.Core.Text;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AmongGooseInstaller.App.Services;

/// <summary>Mod with an existing folder for "Launcher deinstallieren".</summary>
public sealed record ModToRemove(string Folder, string Path, long Size);

/// <summary>
/// The one dialog over the window. Result
/// 0 = cancel or Esc, 1 = second button, 2 = main button, <see cref="Interrupted"/> = displaced by an
/// error message (no button, no consequences). <see cref="Current"/> is the open dialog for the overlay.
/// </summary>
public sealed partial class DialogService : ObservableObject
{
    /// <summary>Result of a dialog that an error message displaced.</summary>
    public const int Interrupted = -1;

    private TaskCompletionSource<int>? _result;

    /// <summary>Open dialog or null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOpen))]
    public partial DialogViewModel? Current { get; private set; }

    public bool IsOpen => Current != null;

    /// <summary>Shows the dialog and returns the index of the button.</summary>
    public Task<int> ShowAsync(DialogRequest request, ReportButtonViewModel? reportButton = null)
    {
        // A still open dialog is displaced instead of its flow waiting forever (normally overlay and lock
        // prevent a second dialog)
        if (Current != null) Close(Interrupted);
        var tcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        _result = tcs;
        DialogViewModel? shown = null;
        // A button of an already closed dialog does not close the next one
        shown = new DialogViewModel(request, i => { if (ReferenceEquals(Current, shown)) Close(i); }) { ReportButton = reportButton };
        Current = shown;
        return tcs.Task;
    }

    /// <summary>Closes the open dialog with this result (Esc = 0).</summary>
    public void Close(int index)
    {
        Current = null;
        var tcs = _result;
        _result = null;
        tcs?.TrySetResult(index);
    }

    /// <summary>Shows a checkbox in the open dialog (initially off).</summary>
    public void ShowCheck(string text, string? sub, Action<bool> changed) => Current?.ShowCheck(text, sub, changed);

    // ── Dialogs ───────────────────────────────────────────────────────────

    /// <summary>"Mod neu installieren".</summary>
    public Task<int> ShowReinstallAsync(string title, ModVersion version, bool sameVersion, string? folderPath) => ShowAsync(new DialogRequest
    {
        Title = title,
        Badge = DialogIcon.Repair,
        Lead = Strings.Dialog_Reinstall_Lead,
        Lines =
        [
            new(DialogIcon.Download, sameVersion
                ? string.Format(Strings.Dialog_Reinstall_SameVersion, version.VersionLabel)
                : string.Format(Strings.Dialog_Reinstall_OtherVersion, version.VersionLabel),
                DialogColor.Cyan),
            new(DialogIcon.File, Strings.Dialog_Reinstall_Settings, DialogColor.Amber),
        ],
        Keep = Strings.Dialog_Reinstall_Keep,
        CancelText = Strings.Dialog_Cancel,
        PrimaryText = Strings.Dialog_Reinstall_Button,
        Details = string.Format(Strings.Dialog_Reinstall_Details, folderPath),
    });

    /// <summary>"Profil reparieren".</summary>
    public Task<int> ShowRepairAsync(string displayName, bool activeProfile, string storeDir) => ShowAsync(new DialogRequest
    {
        Title = string.Format(Strings.Dialog_Repair_Title, displayName),
        Badge = DialogIcon.Wrench,
        Lead = Strings.Dialog_Repair_Lead,
        Lines =
        [
            new(DialogIcon.File, activeProfile
                ? Strings.Dialog_Repair_LineActive
                : Strings.Dialog_Repair_LineOwn,
                DialogColor.Amber),
        ],
        Keep = Strings.Dialog_Repair_Keep,
        CancelText = Strings.Dialog_Cancel,
        PrimaryText = Strings.Dialog_Repair_Button,
        Details = string.Format(Strings.Dialog_Repair_Details, storeDir),
    });

    /// <summary>Two green rows: what happens with an own profile.</summary>
    private static IReadOnlyList<DialogLine> OwnProfileLines() =>
    [
        new(DialogIcon.Check, Strings.Dialog_OwnProfile_Line1, DialogColor.Green),
        new(DialogIcon.Check, Strings.Dialog_OwnProfile_Line2, DialogColor.Green),
    ];

    /// <summary>"Profil-Warnung", format unknown: 0 cancel, 1 start anyway, 2 with own profile.</summary>
    public Task<int> ShowProfileMismatchAsync(ProfileCheck check) => ShowAsync(new DialogRequest
    {
        Title = Strings.Dialog_ProfileMismatch_Title,
        Badge = DialogIcon.Shield,
        Lead = Strings.Dialog_ProfileMismatch_Lead,
        Lines = OwnProfileLines(),
        CancelText = Strings.Dialog_Cancel,
        SecondaryText = Strings.Dialog_ProfileMismatch_StartAnyway,
        PrimaryText = Strings.Dialog_ProfileMismatch_Button,
        Details = string.Format(Strings.Dialog_ProfileMismatch_Details,
            check.ProfileVersion, check.ProfileSource, check.ModVersion, check.ModName),
    });

    /// <summary>"Neues Profil nötig": 0 cancel, 2 start.</summary>
    public Task<int> ShowNewProfileAsync(string displayName, ProfilePlan plan) => ShowAsync(new DialogRequest
    {
        Title = Strings.Dialog_NewProfile_Title,
        Badge = DialogIcon.Shield,
        Lead = Strings.Dialog_NewProfile_Lead,
        Lines = OwnProfileLines(),
        CancelText = Strings.Dialog_Cancel,
        PrimaryText = Strings.Dialog_NewProfile_Button,
        Details = string.Format(Strings.Dialog_NewProfile_Details, plan.ActiveFormat, displayName, plan.NeededFormat),
    });

    /// <summary>"Einrichten" or "wieder einrichten".</summary>
    public Task<int> ShowSetupAsync(bool again, string installDir) => ShowAsync(new DialogRequest
    {
        Title = again
            ? string.Format(Strings.Dialog_Setup_TitleAgain, LauncherSetup.AppName)
            : string.Format(Strings.Dialog_Setup_Title, LauncherSetup.AppName),
        Badge = DialogIcon.Package,
        Lead = again
            ? Strings.Dialog_Setup_LeadAgain
            : string.Format(Strings.Dialog_Setup_Lead, LauncherSetup.AppName),
        Lines =
        [
            new(DialogIcon.Link, Strings.Dialog_Setup_LineLinks, DialogColor.Cyan),
            // Only Windows has a list of programs
            .. OperatingSystem.IsWindows() ? [new(DialogIcon.File, Strings.Dialog_Setup_LineList, DialogColor.Cyan)] : Array.Empty<DialogLine>(),
        ],
        Keep = Strings.Dialog_Setup_Keep,
        CancelText = Strings.Dialog_NotNow,
        PrimaryText = again ? Strings.Dialog_Setup_ButtonAgain : Strings.Dialog_Setup_Button,
        Details = string.Format(Strings.Dialog_Setup_Details, installDir),
    });

    /// <summary>"Eingerichtete Kopie aktualisieren".</summary>
    public Task<int> ShowNewerCopyAsync(string currentText, Version installed, bool running, string installedExe) => ShowAsync(new DialogRequest
    {
        Title = string.Format(Strings.Dialog_NewerCopy_Title, LauncherSetup.AppName),
        Badge = DialogIcon.Download,
        Lead = string.Format(Strings.Dialog_NewerCopy_Lead, currentText, installed.ToString(3)),
        Keep = Strings.Dialog_NewerCopy_Keep,
        Warn = running ? Strings.Dialog_NewerCopy_Warn : null,
        CancelText = Strings.Dialog_NotNow,
        PrimaryText = Strings.Dialog_NewerCopy_Button,
        Details = string.Format(Strings.Dialog_NewerCopy_Details, installedExe),
    });

    /// <summary>"Jetzt neu starten?" after a language change: 0 later, 2 restart.</summary>
    public Task<int> ShowLanguageRestartAsync() => ShowAsync(new DialogRequest
    {
        Title = Strings.Language_Restart_Title,
        Badge = DialogIcon.Repair,
        Lead = Strings.Language_Restart_Lead,
        Keep = Strings.Language_Restart_Keep,
        CancelText = Strings.Language_Restart_Later,
        PrimaryText = Strings.Language_Restart_Now,
    });

    /// <summary>"Deinstallieren gesperrt": only "Verstanden".</summary>
    public Task<int> ShowUninstallBlockedAsync() => ShowAsync(new DialogRequest
    {
        Title = Strings.Dialog_UninstallBlocked_Title,
        Badge = DialogIcon.Warn,
        Lead = Strings.Dialog_UninstallBlocked_Lead,
        PrimaryText = Strings.Dialog_Understood,
    });

    /// <summary>
    /// "Launcher deinstallieren" with the checkbox "Mods auch entfernen" if mods exist.
    /// Returns the result and whether the tick was set at closing.
    /// </summary>
    public async Task<(int Answer, bool WithMods)> ShowUninstallLauncherAsync(string installDir, IReadOnlyList<ModToRemove> mods)
    {
        long total = mods.Sum(m => m.Size);
        Task<int> dialog = ShowAsync(new DialogRequest
        {
            Title = string.Format(Strings.Dialog_UninstallLauncher_Title, LauncherSetup.AppName),
            Badge = DialogIcon.Trash,
            Danger = true,
            Lead = Strings.Dialog_Removal_Lead,
            Lines =
            [
                new(DialogIcon.Package, Strings.Dialog_UninstallLauncher_LineLauncher),
                new(DialogIcon.Link, Strings.Dialog_UninstallLauncher_LineLinks),
                .. OperatingSystem.IsWindows() ? [new(DialogIcon.File, Strings.Dialog_UninstallLauncher_LineList)] : Array.Empty<DialogLine>(),
            ],
            Keep = Strings.Dialog_Removal_Keep,
            Warn = Strings.Dialog_Removal_Warn,
            CancelText = Strings.Dialog_Cancel,
            PrimaryText = Strings.Dialog_UninstallLauncher_Button,
            PrimaryDanger = true,
            Details = string.Format(Strings.Dialog_UninstallLauncher_DetailsFolder, installDir)
                      + string.Concat(mods.Select(m => "\n" + string.Format(Strings.Dialog_UninstallLauncher_DetailsMod, m.Path))),
        });
        var shown = Current;
        bool withMods = false;
        if (mods.Count > 0 && shown != null)
        {
            ShowCheck(Strings.Dialog_UninstallLauncher_Check,
                mods.Count == 1
                    ? string.Format(Strings.Dialog_UninstallLauncher_CheckOne, ModUninstaller.FormatSize(total))
                    : string.Format(Strings.Dialog_UninstallLauncher_CheckMany, mods.Count, ModUninstaller.FormatSize(total)),
                on =>
                {
                    withMods = on;
                    shown.LinesAfter.Clear();
                    if (on)
                        foreach (var m in mods)
                            shown.LinesAfter.Add(new DialogLine(DialogIcon.Package, m.Folder, DialogColor.Red, ModUninstaller.FormatSize(m.Size)));
                    shown.PrimaryText = on ? Strings.Dialog_UninstallLauncher_ButtonAll : Strings.Dialog_UninstallLauncher_Button;
                });
        }
        int answer = await dialog;
        return (answer, withMods);
    }

    /// <summary>"Mod deinstallieren".</summary>
    public Task<int> ShowUninstallModAsync(string title, long size, bool hasLink, string details)
    {
        var lines = new List<DialogLine> { new(DialogIcon.Package, Strings.Dialog_UninstallMod_LineMod, DialogColor.Red, ModUninstaller.FormatSize(size)) };
        if (hasLink) lines.Add(new DialogLine(DialogIcon.Link, Strings.Dialog_UninstallMod_LineLink));
        return ShowAsync(new DialogRequest
        {
            Title = title,
            Badge = DialogIcon.Trash,
            Danger = true,
            Lead = Strings.Dialog_Removal_Lead,
            Lines = lines,
            Keep = Strings.Dialog_Removal_Keep,
            Warn = Strings.Dialog_Removal_Warn,
            CancelText = Strings.Dialog_Cancel,
            PrimaryText = Strings.Dialog_UninstallMod_Button,
            PrimaryDanger = true,
            Details = details,
        });
    }

    /// <summary>"Unerwarteter Fehler": "Problembericht kopieren" (copies, does not close) and "OK"/"Beenden".</summary>
    public Task<int> ShowCrashAsync(Exception? ex, bool fatal, bool busy, ReportButtonViewModel reportButton) => ShowAsync(new DialogRequest
    {
        Title = fatal ? Strings.Dialog_Crash_TitleFatal : Strings.Dialog_Crash_Title,
        Badge = DialogIcon.Warn,
        Danger = true,
        Lead = fatal
            ? Strings.Dialog_Crash_LeadFatal
            : busy ? Strings.Dialog_Crash_LeadBusy : Strings.Dialog_Crash_Lead,
        Keep = fatal ? Strings.Dialog_Crash_KeepFatal : Strings.Dialog_Crash_Keep,
        SecondaryText = reportButton.Label,
        PrimaryText = fatal ? Strings.Dialog_Crash_ButtonFatal : Strings.Dialog_Ok,
        Details = ex == null ? null : ex.GetType().Name + ": " + PlainError.Details(ex),
    }, reportButton);
}

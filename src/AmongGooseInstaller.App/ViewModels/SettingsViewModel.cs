using AmongGooseInstaller.App.Services;
using AmongGooseInstaller.Core.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AmongGooseInstaller.App.ViewModels;

/// <summary>
/// Settings behind the gear. Every change applies immediately; "Fertig" and Esc only close.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly LauncherContext _ctx;
    private readonly LocationService _location;
    private readonly SetupService _setup;
    private readonly UninstallLauncherService _uninstall;
    private readonly SteamWatcher _steam;
    private readonly InstallViewModel _install;
    private readonly Func<Task> _showWelcomeAgain;

    private bool _updating;
    private string? _locationError;   // chosen location was not allowed; the previous one stays
    private int _updateRun;
    private int _changeRun;   // last location choice; an outdated check is discarded

    public SettingsViewModel(LauncherContext ctx, LocationService location, SetupService setup, UninstallLauncherService uninstall,
                             SteamWatcher steam, InstallViewModel install, Func<Task> showWelcomeAgain)
    {
        _ctx = ctx;
        _location = location;
        _setup = setup;
        _uninstall = uninstall;
        _steam = steam;
        _install = install;
        _showWelcomeAgain = showWelcomeAgain;
        Location = new LocationViewModel(() => _ctx.Crash.Guard(ChangeLocationAsync), BackToDefault);
        ReportButton = new ReportButtonViewModel(ctx.Report, ctx.Delay, Strings.Settings_ReportButton);
    }

    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    /// <summary>"Version {v} · Änderungen gelten sofort."</summary>
    public string VersionText => string.Format(Strings.Settings_VersionText, _ctx.Core.Update.CurrentText);

    /// <summary>Path of the data folder (advanced).</summary>
    public string DataPath => _ctx.Core.Data.Directory;

    [ObservableProperty]
    public partial bool AdvancedOpen { get; set; }

    /// <summary>Launcher is set up (green tick) or not (amber info).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SetupTitle), nameof(SetupSub), nameof(ShowSetupButton))]
    public partial bool IsSetUp { get; private set; }

    public string SetupTitle => IsSetUp ? Strings.Settings_SetupTitleDone : Strings.Settings_SetupTitleNot;

    public string SetupSub => IsSetUp
        ? OperatingSystem.IsWindows() ? Strings.Settings_SetupSubDone : Strings.Settings_SetupSubDone_Linux
        : Strings.Settings_SetupSubNot;

    public static string UninstallSub =>
        OperatingSystem.IsWindows() ? Strings.Settings_Uninstall_Sub : Strings.Settings_Uninstall_Sub_Linux;

    /// <summary>"Einrichten …" only without setup; desktop icon and "Deinstallieren …" only with it.</summary>
    public bool ShowSetupButton => !IsSetUp;

    [ObservableProperty]
    public partial bool DesktopChecked { get; set; }

    [ObservableProperty]
    public partial bool ModShortcutChecked { get; set; }

    /// <summary>Language the player chose ("de" or "en"); it applies after a restart, so it may differ from the one in use.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LanguageGermanText), nameof(LanguageEnglishText))]
    public partial string ChosenLanguage { get; private set; } = UiLanguage.Current;

    /// <summary>Language names stay as they are in every language; a tick marks the chosen one.</summary>
    public string LanguageGermanText => (ChosenLanguage == UiLanguage.German ? "✔ " : "") + "Deutsch";

    public string LanguageEnglishText => (ChosenLanguage == UiLanguage.English ? "✔ " : "") + "English";

    public LocationViewModel Location { get; }

    public ReportButtonViewModel ReportButton { get; }

    partial void OnAdvancedOpenChanged(bool value)
    {
        if (!_updating) _ = _ctx.Crash.Guard(UpdateAsync);
    }

    partial void OnDesktopCheckedChanged(bool value)
    {
        if (_updating) return;
        _ = _ctx.Crash.Guard(async () =>
        {
            try { await Task.Run(() => _ctx.Core.Setup.SetDesktopLink(value)); }
            catch (Exception ex)
            {
                _ctx.Status.ShowError(value ? Strings.Settings_DesktopIconCreateFailed : Strings.Settings_DesktopIconRemoveFailed, ex);
            }
            await UpdateAsync();
        });
    }

    partial void OnModShortcutCheckedChanged(bool value)
    {
        if (_updating) return;
        _ctx.Core.Prefs.ModShortcut = value;
        _install.Sync(shortcut: value);
    }

    /// <summary>Gear: not during work and not if already open; "Erweiterte Optionen" closed.</summary>
    public async Task OpenAsync()
    {
        if (_ctx.IsBusy || IsOpen) return;
        _locationError = null;
        _updating = true;
        AdvancedOpen = false;
        _updating = false;
        ChosenLanguage = _ctx.Core.Prefs.Language ?? UiLanguage.Current;
        await UpdateAsync();
        IsOpen = true;
    }

    /// <summary>"Fertig" and Esc.</summary>
    [RelayCommand]
    public void Close() => IsOpen = false;

    /// <summary>Re-read state (file and drive access in the background).</summary>
    public async Task UpdateAsync()
    {
        int run = ++_updateRun;
        var setup = _ctx.Core.Setup;
        string? error = _locationError;
        var snapshot = await Task.Run(() =>
        {
            string? remembered = _location.Remembered;
            return (SetUp: setup.InstalledExists, Desktop: setup.HasDesktopLink, ModShortcut: _ctx.Core.Prefs.ModShortcut,
                    Location: _location.DescribeChoice(remembered));
        });
        if (run != _updateRun) return;
        _updating = true;
        IsSetUp = snapshot.SetUp;
        DesktopChecked = snapshot.Desktop;
        ModShortcutChecked = snapshot.ModShortcut;
        _updating = false;
        Location.Apply(snapshot.Location with
        {
            Message = error,
            MessageKind = error == null ? LocationMessageKind.None : LocationMessageKind.Error,
            Blocked = error != null,
        });
    }

    private async Task ChangeLocationAsync()
    {
        string? picked = await _ctx.FolderPicker.PickFolderAsync(LocationService.DialogTitle, Location.Path);
        if (picked == null) return;
        int run = ++_changeRun;
        string? originalExe = _steam.OriginalExe;
        var (isDefault, error) = await Task.Run(() =>
        {
            string? defaultRoot = _location.DefaultRoot();
            bool same = defaultRoot != null && _location.Same(picked, defaultRoot);
            return (same, same ? null : _location.CheckCustom(picked, originalExe));
        });
        // A blocked location is never remembered here; if "Zurück zum Steam-Ordner" came in during the check, that
        if (run != _changeRun) return;
        if (isDefault)
        {
            _locationError = null;
            await ApplyRememberedRootAsync(null);
        }
        else
        {
            _locationError = error == null ? null : string.Format(Strings.Settings_LocationKept, error);
            if (error == null) await ApplyRememberedRootAsync(picked);
        }
        await UpdateAsync();
    }

    private void BackToDefault() => _ = _ctx.Crash.Guard(async () =>
    {
        ++_changeRun;
        _locationError = null;
        await ApplyRememberedRootAsync(null);
        await UpdateAsync();
    });

    /// <summary>Remember the storage location and update the Installieren tab.</summary>
    private Task ApplyRememberedRootAsync(string? root)
    {
        _location.Remembered = root;
        _install.Sync(advancedOpen: root != null);
        return _install.ResetPickedRootAsync();
    }

    /// <summary>
    /// "Deutsch" / "English": remembers the language and offers a restart, because the texts are read once at the start.
    /// Not during work; then the language simply applies at the next start.
    /// </summary>
    [RelayCommand]
    private Task ChooseLanguageAsync(string? code) => _ctx.Crash.Guard(async () =>
    {
        if (!UiLanguage.IsKnown(code) || code == ChosenLanguage) return;
        _ctx.Core.Prefs.Language = code;
        if (_ctx.Core.Prefs.Language != code)
        {
            _ctx.Status.ShowError(Strings.Language_RestartFailed, new IOException("language.txt could not be written"));
            return;
        }
        ChosenLanguage = code!;
        _ctx.Core.Log.Write(string.Format(Strings.Log_LanguageChosen, code));
        Close();
        // Back to the language that is already showing: nothing to restart
        if (code == UiLanguage.Current || _ctx.IsBusy) return;
        int answer = await _ctx.Dialogs.ShowLanguageRestartAsync();
        if (answer == DialogService.Interrupted) return;
        if (answer != 2 || _ctx.IsBusy)
        {
            if (!_ctx.IsBusy) _ctx.Status.Set(StatusKind.Info, 0, Strings.Language_AppliesNextStart);
            return;
        }
        try { _setup.Restart(); }
        catch (Exception ex) { _ctx.Status.ShowError(Strings.Language_RestartFailed, ex); }
    });

    /// <summary>"Einrichten …": closes Settings and offers the setup dialog (as "wieder" if the Apps entry exists).</summary>
    [RelayCommand]
    private Task SetupAsync() => _ctx.Crash.Guard(async () =>
    {
        Close();
        if (_ctx.IsBusy) return;
        try { await _setup.OfferSetupAsync(again: _ctx.Core.Setup.IsRegistered, fromSettings: true); }
        catch (Exception ex) { _ctx.Status.ShowError(Strings.Main_SetupFailed, ex); }
    });

    /// <summary>"Anzeigen" (name "Willkommen-Seite anzeigen").</summary>
    [RelayCommand]
    private Task ShowWelcomeAsync() => _ctx.Crash.Guard(async () =>
    {
        Close();
        if (_ctx.IsBusy) return;
        try { await _showWelcomeAgain(); }
        catch (Exception ex) { _ctx.Status.ShowError(Strings.Settings_WelcomeFailed, ex); }
    });

    /// <summary>"Ordner öffnen": creates the data folder if it is missing, and opens it.</summary>
    [RelayCommand]
    private void OpenDataFolder()
    {
        string dir = _ctx.Core.Data.Directory;
        try
        {
            Directory.CreateDirectory(dir);
            _ctx.Core.Platform.Shell.Open(dir);
        }
        catch (Exception ex)
        {
            _ctx.Status.ShowError(Strings.Settings_FolderOpenFailed, ex, dir);
        }
    }

    /// <summary>"Deinstallieren …" (name "Launcher deinstallieren").</summary>
    [RelayCommand]
    private Task UninstallAsync() => _ctx.Crash.Guard(async () =>
    {
        Close();
        if (_ctx.IsBusy) return;
        try { await _uninstall.UninstallAsync(fromSettings: true); }
        catch (Exception ex) { _ctx.Status.ShowError(Strings.Main_UninstallIncomplete, ex); }
    });
}

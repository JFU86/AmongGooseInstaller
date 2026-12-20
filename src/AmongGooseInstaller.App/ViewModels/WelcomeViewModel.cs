using AmongGooseInstaller.App.Services;
using AmongGooseInstaller.Core.Launcher;
using AmongGooseInstaller.Core.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AmongGooseInstaller.App.ViewModels;

/// <summary>
/// Welcome. By default only everyday words are shown; the four settings are folded away under
/// "Erweiterte Optionen". Result "Los geht’s" or Esc.
/// </summary>
public sealed partial class WelcomeViewModel : ObservableObject
{
    public static string SetupSubDefault =>
        OperatingSystem.IsWindows() ? Strings.Welcome_SetupSubDefault : Strings.Welcome_SetupSubDefault_Linux;

    private readonly LauncherContext _ctx;
    private readonly LocationService _location;
    private readonly SetupService _setup;
    private readonly SteamWatcher _steam;
    private readonly InstallViewModel _install;

    private TaskCompletionSource<bool>? _result;   // true = Los geht's, false = Esc
    private string? _customRoot;                    // self-picked location, null = Steam folder
    private bool _updating;
    private bool _again;                            // opened from Settings, not at the first start
    private bool _installedExists;
    private int _locationRun;
    private readonly PendingWork _checks = new();   // location check running: "Los geht’s" and Esc wait for it

    public WelcomeViewModel(LauncherContext ctx, LocationService location, SetupService setup, SteamWatcher steam, InstallViewModel install)
    {
        _ctx = ctx;
        _location = location;
        _setup = setup;
        _steam = steam;
        _install = install;
        Location = new LocationViewModel(() => _ctx.Crash.Guard(ChangeLocationAsync), BackToDefault);
    }

    /// <summary>The chosen location is still being checked (free space, allowed).</summary>
    public bool IsChecking => _checks.IsRunning;

    public string Title => string.Format(Strings.Welcome_Title, LauncherSetup.AppName);

    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    [ObservableProperty]
    public partial bool AdvancedOpen { get; set; }

    [ObservableProperty]
    public partial bool SetupChecked { get; set; } = true;

    [ObservableProperty]
    public partial bool SetupEnabled { get; private set; } = true;

    [ObservableProperty]
    public partial string SetupSub { get; private set; } = SetupSubDefault;

    [ObservableProperty]
    public partial bool DesktopChecked { get; set; } = true;

    [ObservableProperty]
    public partial bool DesktopEnabled { get; private set; } = true;

    [ObservableProperty]
    public partial bool ModShortcutChecked { get; set; } = true;

    public LocationViewModel Location { get; }

    /// <summary>Chosen location is not allowed: "Los geht’s" locked.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GoEnabled))]
    public partial bool Blocked { get; private set; }

    public bool GoEnabled => !Blocked;

    /// <summary>Does anything deviate from the recommendation? Then cyan instead of green and the link "Empfohlene Einstellungen wiederherstellen".</summary>
    [ObservableProperty]
    public partial bool IsCustom { get; private set; }

    [ObservableProperty]
    public partial string SummaryHead { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<string> SummaryLines { get; private set; } = [];

    partial void OnAdvancedOpenChanged(bool value) => Update();
    partial void OnSetupCheckedChanged(bool value) => Update();
    partial void OnDesktopCheckedChanged(bool value) => Update();
    partial void OnModShortcutCheckedChanged(bool value) => Update();

    /// <summary>Shows the page and waits for "Los geht’s" or Esc; afterwards what is set applies.</summary>
    public async Task ShowAsync(bool again = false)
    {
        var setup = _ctx.Core.Setup;
        _again = again;
        _installedExists = await Task.Run(() => setup.InstalledExists);
        _updating = true;
        AdvancedOpen = false;
        _updating = false;
        Reset();
        if (again)
        {
            // Current state instead of the recommendation; "Empfohlene Einstellungen wiederherstellen" resets
            var (desktop, modShortcut, remembered) = await Task.Run(() =>
                (!setup.InstalledExists || setup.HasDesktopLink, _ctx.Core.Prefs.ModShortcut, _location.Remembered));
            _updating = true;
            DesktopChecked = desktop;
            ModShortcutChecked = modShortcut;
            _customRoot = remembered;
            _updating = false;
            Update();
        }

        var tcs = _result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        IsOpen = true;
        bool go = await tcs.Task;
        // Esc during the check: first wait for its result, otherwise a blocked location would count as allowed
        await _checks.WhenIdleAsync();
        IsOpen = false;

        // Storage location and desktop icon per mod always apply, even with Esc (a blocked location does not count)
        if (!Blocked) _location.Remembered = _customRoot;
        bool modShortcutOn = ModShortcutChecked;
        _ctx.Core.Prefs.ModShortcut = modShortcutOn;
        _install.Sync(shortcut: modShortcutOn, advancedOpen: _location.Remembered != null);
        await _install.ResetPickedRootAsync();

        if (again)
        {
            _again = false;
            bool desktopOn = DesktopChecked;
            if (!go) return;
            if (setup.InstalledExists)
            {
                // Already set up: only update the launcher's desktop icon
                if (desktopOn != setup.HasDesktopLink)
                {
                    try { setup.SetDesktopLink(desktopOn); }
                    catch (Exception ex) { _ctx.Status.ShowError(Strings.Welcome_DesktopIconFailed, ex); }
                }
                return;
            }
            if (SetupChecked) await _setup.RunSetupAsync(desktopOn);
            return;   // from Settings it never counts as "Nicht jetzt"
        }
        if (go && SetupChecked)
        {
            await _setup.RunSetupAsync(DesktopChecked);
            return;
        }
        // Without setup it counts like "Nicht jetzt"; later the small dialog asks
        _setup.Decline();
    }

    /// <summary>
    /// "Los geht’s" (not with a blocked location). The button waits until
    /// the check of the most recently chosen location has arrived, and only then decides.
    /// </summary>
    [RelayCommand]
    private Task GoAsync() => _ctx.Crash.Guard(async () =>
    {
        await _checks.WhenIdleAsync();
        if (Blocked) return;
        _result?.TrySetResult(true);
    });

    /// <summary>Esc: continue without setup, storage location and desktop icon per mod still apply.</summary>
    [RelayCommand]
    private void Escape() => _result?.TrySetResult(false);

    /// <summary>"Empfohlene Einstellungen wiederherstellen".</summary>
    [RelayCommand]
    private void Reset()
    {
        _updating = true;
        SetupChecked = true;
        DesktopChecked = true;
        ModShortcutChecked = true;
        _customRoot = null;
        _updating = false;
        Update();
    }

    private async Task ChangeLocationAsync()
    {
        string? picked = await _ctx.FolderPicker.PickFolderAsync(LocationService.DialogTitle, Location.Path);
        if (picked == null) return;
        // Already counts as a check: "Los geht’s" in this gap would otherwise still take the old location
        await _checks.RunAsync(async () =>
        {
            string? defaultRoot = await Task.Run(_location.DefaultRoot);
            _customRoot = defaultRoot != null && _location.Same(picked, defaultRoot) ? null : picked;
            Update();
        });
    }

    private void BackToDefault()
    {
        _customRoot = null;
        Update();
    }

    /// <summary>Switches, summary and storage location anew.</summary>
    private void Update()
    {
        if (_updating) return;

        // Without setup there would be no fixed location for the desktop icon to point to
        _updating = true;
        bool installed = _again && _installedExists;
        if (installed) SetupChecked = true;
        bool setup = SetupChecked;
        SetupEnabled = !installed;
        SetupSub = installed ? Strings.Welcome_SetupSubDone : SetupSubDefault;
        if (!setup) DesktopChecked = false;
        DesktopEnabled = setup;
        _updating = false;

        // Summary in everyday words (visible only when folded)
        IsCustom = !SetupChecked || !DesktopChecked || !ModShortcutChecked || _customRoot != null;
        SummaryHead = IsCustom ? Strings.Welcome_SummaryCustom : Strings.Welcome_SummaryRecommended;
        SummaryLines =
        [
            !setup
                ? Strings.Welcome_SumNoSetup
                : DesktopChecked
                    ? Strings.Welcome_SumDesktop
                    : Strings.Welcome_SumNoDesktop,
            _customRoot == null
                ? Strings.Welcome_SumModsSteam
                : string.Format(Strings.Welcome_SumModsCustom, _customRoot),
            ModShortcutChecked
                ? Strings.Welcome_SumShortcut
                : Strings.Welcome_SumNoShortcut,
        ];
        _ = _ctx.Crash.Guard(() => _checks.RunAsync(UpdateLocationAsync));
    }

    /// <summary>Storage location with free space and check (in the background).</summary>
    private async Task UpdateLocationAsync()
    {
        int run = ++_locationRun;
        string? root = _customRoot;
        string? originalExe = _steam.OriginalExe;
        var (state, error) = await Task.Run(() =>
            (_location.DescribeChoice(root), root == null ? null : _location.CheckCustom(root, originalExe)));
        if (run != _locationRun) return;
        Location.Apply(state with
        {
            Message = error,
            MessageKind = error == null ? LocationMessageKind.None : LocationMessageKind.Error,
            Blocked = error != null,
        });
        Blocked = error != null;
    }
}

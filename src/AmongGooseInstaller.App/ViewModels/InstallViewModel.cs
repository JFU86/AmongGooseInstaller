using System.Collections.ObjectModel;
using AmongGooseInstaller.App.Services;
using AmongGooseInstaller.Core.Data;
using AmongGooseInstaller.Core.Mods;
using AmongGooseInstaller.Core.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AmongGooseInstaller.App.ViewModels;

/// <summary>Entry of the version picker: version and whether exactly it is installed.</summary>
public sealed partial class VersionItemViewModel(ModVersion version) : ObservableObject
{
    public ModVersion Version { get; } = version;
    public string? Name => Version.Name;
    public string? Date => Version.Date;

    /// <summary>Right column of the version list: date and, if <c>mods.json</c> names it, the Among Us version.</summary>
    public string Info
    {
        get
        {
            var parts = new List<string>(2);
            if (!string.IsNullOrWhiteSpace(Version.Date)) parts.Add(Version.Date);
            if (!string.IsNullOrWhiteSpace(Version.AmongUs)) parts.Add("Among Us " + Version.AmongUs);
            return string.Join(" · ", parts);
        }
    }

    [ObservableProperty]
    public partial bool IsInstalled { get; set; }
}

/// <summary>What "Ersetzen oder zusätzlich?" shows.</summary>
public sealed record CopyChoice(bool Visible, string ButtonText, string? Lead = null, string? ReplaceText = null,
                                string? AddSub = null, string? ReplaceTarget = null);

/// <summary>
/// "Installieren" tab: version picker, replace or additional, storage location, desktop icon, install.
/// The choice of way is the pure function
/// <see cref="ChooseWay"/>; it is executed by the <see cref="InstallService"/>.
/// </summary>
public sealed partial class InstallViewModel : ObservableObject
{
    private readonly LauncherContext _ctx;
    private readonly ModListService _mods;
    private readonly LocationService _location;
    private readonly InstallService _install;
    private readonly SteamWatcher _steam;
    private readonly Func<Task> _loadManifestAsync;
    private readonly Action _showPlay;

    private bool _syncing;            // set values from outside without writing them back
    private string? _pickedRoot;      // self-picked location, null = suggestion
    private string? _locationRoot;    // location for the next installation, null = Steam folder or existing folder
    private bool _locationBlocked;    // chosen location is not allowed: installing is blocked
    private int _choiceRun;
    private int _locationRun;
    private readonly PendingWork _recalc = new();   // "Installieren" waits until the display matches the choice

    public InstallViewModel(LauncherContext ctx, ModListService mods, LocationService location, InstallService install,
                            SteamWatcher steam, Func<Task> loadManifestAsync, Action showPlay)
    {
        _ctx = ctx;
        _mods = mods;
        _location = location;
        _install = install;
        _steam = steam;
        _loadManifestAsync = loadManifestAsync;
        _showPlay = showPlay;
        Location = new LocationViewModel(() => _ctx.Crash.Guard(ChangeLocationAsync), BackToDefault, () => !_ctx.IsBusy);
        ctx.Busy.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(BusyState.IsBusy)) return;
            UpdateInstallLock();
            Location.NotifyCanActChanged();
        };
    }

    public ObservableCollection<VersionItemViewModel> Versions { get; } = [];

    [ObservableProperty]
    public partial VersionItemViewModel? SelectedVersion { get; set; }

    [ObservableProperty]
    public partial string DetailsDate { get; private set; } = "";

    /// <summary>The row with the date keeps its space even when empty.</summary>
    [ObservableProperty]
    public partial bool HasDetails { get; private set; }

    // ── Replace or additional ───────────────────────────────────────────

    [ObservableProperty]
    public partial bool ChoiceVisible { get; private set; }

    [ObservableProperty]
    public partial string CopyChoiceLead { get; private set; } = "";

    [ObservableProperty]
    public partial string ReplaceText { get; private set; } = "";

    [ObservableProperty]
    public partial string AddSub { get; private set; } = "";

    /// <summary>"Zusätzlich installieren" chosen (otherwise "{v} ersetzen").</summary>
    [ObservableProperty]
    public partial bool IsAddChosen { get; set; }

    /// <summary>Copy that "Ersetzen" affects.</summary>
    public string? ReplaceTarget { get; private set; }

    [ObservableProperty]
    public partial string InstallButtonText { get; private set; } = Strings.Common_Install;

    // ── Storage location, desktop icon ──────────────────────────────────

    public LocationViewModel Location { get; }

    /// <summary>"Erweiterte Optionen" expanded; anyone who has changed the location once sees it expanded.</summary>
    [ObservableProperty]
    public partial bool AdvancedOpen { get; set; }

    /// <summary>"Desktop-Symbol anlegen"; the choice also applies to the next mod.</summary>
    [ObservableProperty]
    public partial bool ShortcutChecked { get; set; }

    // ── Lock without Among Us, loading ──────────────────────────────────

    [ObservableProperty]
    public partial bool OriginalMissing { get; private set; }

    [ObservableProperty]
    public partial string OriginalMissingText { get; private set; } = "";

    [ObservableProperty]
    public partial string OriginalMissingButtonText { get; private set; } = "";

    [ObservableProperty]
    public partial bool InstallEnabled { get; private set; }

    [ObservableProperty]
    public partial bool VersionChoiceEnabled { get; private set; }

    [ObservableProperty]
    public partial bool RefreshEnabled { get; private set; } = true;

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    /// <summary>The tab is visible (for spinning "Neu laden" during work).</summary>
    [ObservableProperty]
    public partial bool IsActive { get; set; }

    /// <summary>
    /// "Neu laden" spins while loading or while work is running in this tab – only when the tab is visible:
    /// an animation in an invisible element still costs every frame.
    /// </summary>
    public bool IsSpinning => IsActive && (IsLoading || _ctx.IsBusy);

    partial void OnIsLoadingChanged(bool value) => UpdateInstallLock();

    partial void OnIsActiveChanged(bool value) => OnPropertyChanged(nameof(IsSpinning));

    partial void OnSelectedVersionChanged(VersionItemViewModel? value)
    {
        string? date = value?.Version.Date;
        bool hasDate = !string.IsNullOrWhiteSpace(date);
        DetailsDate = hasDate ? date! : "";
        HasDetails = hasDate;
        if (_syncing) return;
        _pickedRoot = null;   // other version: back to the suggestion
        _ = _ctx.Crash.Guard(UpdateCopyChoiceAsync);
    }

    partial void OnIsAddChosenChanged(bool value)
    {
        if (_syncing) return;
        ApplyButtonText();
        _pickedRoot = null;
        _ = _ctx.Crash.Guard(UpdateLocationAsync);
    }

    partial void OnShortcutCheckedChanged(bool value)
    {
        if (_syncing) return;
        _ctx.Core.Prefs.ModShortcut = value;
    }

    /// <summary>Take over values from Settings or Welcome without writing them back.</summary>
    public void Sync(bool? shortcut = null, bool? advancedOpen = null)
    {
        _syncing = true;
        try
        {
            if (shortcut is bool s) ShortcutChecked = s;
            if (advancedOpen is bool a) AdvancedOpen = a;
        }
        finally { _syncing = false; }
    }

    /// <summary>Forget the self-picked location and recompute the storage location (after Welcome and Settings).</summary>
    public Task ResetPickedRootAsync()
    {
        _pickedRoot = null;
        return UpdateLocationAsync();
    }

    /// <summary>New version list: select the first version.</summary>
    public async Task PopulateAsync(IReadOnlyList<ModVersion> versions)
    {
        _syncing = true;
        try
        {
            Versions.Clear();
            foreach (var v in versions) Versions.Add(new VersionItemViewModel(v));
            SelectedVersion = Versions.Count > 0 ? Versions[0] : null;
        }
        finally { _syncing = false; }
        _pickedRoot = null;
        await UpdateInstalledFlagsAsync();
        UpdateInstallLock();
    }

    /// <summary>Tick "installiert" in the version picker.</summary>
    public async Task UpdateInstalledFlagsAsync()
    {
        var items = Versions.ToList();
        var flags = await Task.Run(() => items.Select(i => _mods.InstalledCopy(i.Version) != null).ToList());
        for (int i = 0; i < items.Count; i++) items[i].IsInstalled = flags[i];
    }

    /// <summary>
    /// Switches here with the newest version of the mod and the matching way preselected.
    /// </summary>
    public Task GoInstallAsync(ModEntry? mod, bool addCopy) => _recalc.RunAsync(() => GoInstallCoreAsync(mod, addCopy));

    private async Task GoInstallCoreAsync(ModEntry? mod, bool addCopy)
    {
        if (mod != null)
        {
            ReplaceTarget = mod.Newest?.Folder;
            var item = Versions.FirstOrDefault(i => i.Version == mod.Latest);
            if (item != null)
            {
                _syncing = true;
                try { SelectedVersion = item; }
                finally { _syncing = false; }
                _pickedRoot = null;
            }
        }
        await UpdateCopyChoiceAsync();
        _syncing = true;
        try { IsAddChosen = addCopy; }
        finally { _syncing = false; }
        ApplyButtonText();
        _pickedRoot = null;
        await UpdateLocationAsync();
    }

    /// <summary>
    /// If the mod is already installed, the tab asks whether to replace or install additionally. If exactly this
    /// version is already there, there is only "Neu installieren".
    /// </summary>
    public static CopyChoice DescribeCopyChoice(ModVersion? version, IReadOnlyList<InstalledMod> copies, string? replaceTarget,
                                                long firstCopySize, bool addChosen)
    {
        if (version == null || copies.Count == 0) return new CopyChoice(false, Strings.Common_Install);
        if (copies.Any(c => c.Name == version.Name)) return new CopyChoice(false, Strings.Dialog_Reinstall_Button);

        InstalledMod target = copies.FirstOrDefault(c => string.Equals(c.Folder, replaceTarget, StringComparison.OrdinalIgnoreCase))
                              ?? copies[0];
        var labels = copies.Select(ModCopyInfo.Label).ToList();
        string lead = labels.Count == 1
            ? string.Format(Strings.Install_HaveOne, labels[0])
            : string.Format(Strings.Install_HaveMany, string.Join(", ", labels.Take(labels.Count - 1)), labels[^1]);
        string addSub = string.Format(Strings.Install_AddSub, ModUninstaller.FormatSize(firstCopySize > 0 ? firstCopySize : InstallLocation.DefaultModSize));
        return new CopyChoice(true, addChosen ? Strings.Install_AddOption : Strings.Common_Install, lead,
                              string.Format(Strings.Install_ReplaceText, ModCopyInfo.Label(target)), addSub, target.Folder);
    }

    /// <summary>Recompute the options "Ersetzen oder zusätzlich" and then the storage location.</summary>
    public Task UpdateCopyChoiceAsync() => _recalc.RunAsync(UpdateCopyChoiceCoreAsync);

    private async Task UpdateCopyChoiceCoreAsync()
    {
        int run = ++_choiceRun;
        var version = SelectedVersion?.Version;
        string? replaceTarget = ReplaceTarget;
        bool add = IsAddChosen;
        var choice = await Task.Run(() =>
        {
            List<InstalledMod> copies = version == null ? [] : _mods.PresentCopies(version);
            long size = copies.Count > 0 ? _ctx.Core.CopyInfo.SizeOf(copies[0]) : 0;
            return DescribeCopyChoice(version, copies, replaceTarget, size, add);
        });
        if (run != _choiceRun) return;   // meanwhile a different choice
        ChoiceVisible = choice.Visible;
        if (choice.Visible)
        {
            ReplaceTarget = choice.ReplaceTarget;
            CopyChoiceLead = choice.Lead!;
            ReplaceText = choice.ReplaceText!;
            AddSub = choice.AddSub!;
        }
        InstallButtonText = choice.ButtonText;
        await UpdateLocationAsync();
    }

    private void ApplyButtonText()
    {
        if (ChoiceVisible) InstallButtonText = IsAddChosen ? Strings.Install_AddOption : Strings.Common_Install;
    }

    /// <summary>Recompute the "Speicherort" row (in the background, reads drives).</summary>
    public Task UpdateLocationAsync() => _recalc.RunAsync(UpdateLocationCoreAsync);

    /// <summary>A recomputation of the choice or storage location is still running.</summary>
    public bool IsRecalculating => _recalc.IsRunning;

    private async Task UpdateLocationCoreAsync()
    {
        int run = ++_locationRun;
        var query = new LocationQuery(SelectedVersion?.Version, ChoiceVisible, IsAddChosen, ReplaceTarget, _pickedRoot, _steam.OriginalExe);
        var state = await Task.Run(() => _location.Evaluate(query));
        if (run != _locationRun) return;
        Location.Apply(state);
        _locationRoot = state.InstallRoot;
        _locationBlocked = state.Blocked;
        UpdateInstallLock();
    }

    /// <summary>Without Among Us from Steam, installing is blocked; the hint shows the way there.</summary>
    public void UpdateInstallLock()
    {
        bool locked = _steam.OriginalExe == null;
        bool busy = _ctx.IsBusy;
        OriginalMissing = locked;
        OriginalMissingText = _steam.SteamInstalled
            ? Strings.Install_OriginalMissingSteam
            : Strings.Install_OriginalMissingNoSteam;
        OriginalMissingButtonText = _steam.SteamInstalled ? Strings.Install_OriginalMissingButtonInstall : Strings.Install_OriginalMissingButtonDownload;
        InstallEnabled = !busy && !IsLoading && Versions.Count > 0 && !locked && !_locationBlocked;
        VersionChoiceEnabled = !busy && !IsLoading && Versions.Count > 0;
        RefreshEnabled = !busy && !IsLoading;
        OnPropertyChanged(nameof(IsSpinning));
    }

    [RelayCommand]
    private void OriginalMissingAction() =>
        _ctx.OpenUri(_steam.SteamInstalled ? ModEntry.SteamInstallUri : ModEntry.SteamDownloadUri);

    /// <summary>"Neu laden" (name "Liste neu laden").</summary>
    [RelayCommand]
    private Task RefreshAsync() => _ctx.Crash.Guard(_loadManifestAsync);

    private async Task ChangeLocationAsync()
    {
        string? picked = await _ctx.FolderPicker.PickFolderAsync(LocationService.DialogTitle, Location.Path);
        if (picked == null) return;
        _pickedRoot = picked;
        await UpdateLocationAsync();
    }

    private void BackToDefault()
    {
        _pickedRoot = _location.DefaultRoot();
        if (!IsAddChosen || !ChoiceVisible) _location.Remembered = null;
        _ = _ctx.Crash.Guard(UpdateLocationAsync);
    }

    /// <summary>
    /// The four ways: exactly this version → reinstall; "Zusätzlich" → own copy, without a number,
    /// if the name is free; replace a numbered copy → folder gets the new number; otherwise
    /// first installation at the chosen location or overwrite the copy without a number. A self-picked location is
    /// remembered for the next new mod.
    /// </summary>
    public static InstallPlan ChooseWay(InstallFacts f)
    {
        ModVersion selected = f.Version;
        InstalledMod? same = f.Copies.FirstOrDefault(c => c.Name == selected.Name);
        string? root = f.LocationRoot;
        bool add = f.ChoiceVisible && f.AddChosen;
        string? replace = f.ChoiceVisible && !add ? f.ReplaceTarget : null;
        bool remember = same == null && f.PickedRoot != null;
        // The location of the "Speicherort" row is remembered, even if the copy without a number stays in place
        string? remembered = remember ? root : null;

        if (same != null)
            return new InstallPlan(InstallWay.Reinstall, same.Folder, null, false);

        if (add)
        {
            bool plainFree = !f.Copies.Any(c => string.Equals(c.Folder, selected.FolderName, StringComparison.OrdinalIgnoreCase))
                             && !f.PlainFolderExists;
            string folder = plainFree ? selected.FolderName : ModInstaller.NumberedFolder(selected);
            string? configFrom = f.Copies.Count > 0 ? f.Copies[0].Folder : null;
            return new InstallPlan(InstallWay.AddCopy, folder, root, f.Shortcut, configFrom, DropStale: folder, RememberRoot: remember, RememberedRoot: remembered);
        }

        if (replace != null && !string.Equals(replace, selected.FolderName, StringComparison.OrdinalIgnoreCase))
            return new InstallPlan(InstallWay.ReplaceRenamed, ModInstaller.NumberedFolder(selected), root, false,
                                   ReplaceFolder: replace, RememberRoot: remember, RememberedRoot: remembered);

        bool first = f.Copies.Count == 0;
        return new InstallPlan(InstallWay.Install, null, first ? root : null, f.Shortcut,
                               DropStale: first ? selected.FolderName : null, RememberRoot: remember, RememberedRoot: remembered);
    }

    /// <summary>"Installieren": choose the way, run it, on success go to the Spielen tab.</summary>
    [RelayCommand]
    private Task InstallAsync() => _ctx.Crash.Guard(async () =>
    {
        if (_ctx.IsBusy) return;
        // A click must not see a half state: first wait until the most recently started recomputation
        // (with the current choice) has arrived.
        await _recalc.WhenIdleAsync();
        if (_ctx.IsBusy) return;
        var item = SelectedVersion;
        if (item == null) return;
        if (_steam.OriginalExe == null) return;   // blocked without Among Us from Steam

        var facts = await _install.GatherAsync(item.Version, ChoiceVisible, IsAddChosen, ReplaceTarget, _locationRoot, _pickedRoot, ShortcutChecked);
        bool same = facts.Copies.Any(c => c.Name == item.Version.Name);
        if (_locationBlocked && !same) return;
        if (_ctx.IsBusy) return;

        var plan = ChooseWay(facts);
        var result = await _install.InstallAsync(plan, item.Version);
        if (result == WorkResult.Done) _showPlay();   // straight to launching the freshly installed mod
    });
}

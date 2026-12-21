using AmongGooseInstaller.App.Services;
using AmongGooseInstaller.Core.Launcher;
using AmongGooseInstaller.Core.Mods;
using AmongGooseInstaller.Core.Net;
using AmongGooseInstaller.Core.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AmongGooseInstaller.App.ViewModels;

/// <summary>Tabs of the main window.</summary>
public enum MainTab
{
    Play,
    Install,
}

/// <summary>
/// Main window: assembles services and child view models and handles loading,
/// second start, closing during work and Esc. Knows no Avalonia; the window binds to the
/// properties and reports loading, closing and keys.
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    public const string WindowTitle = "Among Goose – Mod Launcher";

    private readonly IReadOnlyList<string> _args;
    private readonly string? _launchFolder;
    private readonly CancellationTokenSource _closed = new();

    private bool _ready;                  // loading is done: mods and state are loaded
    private string? _pendingSecondStart;  // second start that arrived before loading
    private bool _hasPendingSecondStart;
    private bool _loading;
    private int _refreshRun;

    /// <param name="args">Start arguments without the program path.</param>
    /// <param name="instance">Single instance from startup; null without a pipe (tests, self-test).</param>
    /// <param name="mutex">Mutex from startup, null if this launcher is not the only one.</param>
    public MainViewModel(LauncherContext ctx, IReadOnlyList<string> args, SingleInstance? instance = null, Mutex? mutex = null)
    {
        Context = ctx;
        _args = args;
        _launchFolder = StartArguments.LaunchFolderFrom(args.ToList());

        Steam = new SteamWatcher(ctx);
        Catalog = new ModCatalogService(ctx);
        ModList = new ModListService(ctx.Core);
        LocationService = new LocationService(ctx.Core, ModList);
        Sessions = new ProfileSessionService(ctx, Steam);
        Launch = new GameLaunchService(ctx, Steam, Sessions);
        InstallService = new InstallService(ctx, ModList, RefreshAllAsync);
        ProfileService = new ProfileService(ctx, RefreshModsAsync);
        UninstallService = new UninstallService(ctx, RefreshAllAsync);
        UpdateService = new LauncherUpdateService(ctx);
        InstanceService = new SingleInstanceService(ctx, instance, mutex);
        Setup = new SetupService(ctx, InstanceService);
        UninstallLauncher = new UninstallLauncherService(ctx);

        Header = new HeaderViewModel(ctx, Steam, () => _ = ctx.Crash.Guard(OpenSettingsAsync));
        UpdateBanner = new UpdateBannerViewModel(ctx, UpdateService);
        Install = new InstallViewModel(ctx, ModList, LocationService, InstallService, Steam, LoadManifestAsync, () => SelectedTab = MainTab.Play);
        Play = new PlayViewModel(ctx, Catalog, Launch, InstallService, ProfileService, UninstallService,
                                 (mod, add) => _ = ctx.Crash.Guard(() => GoInstallAsync(mod, add)), RefreshModsAsync, Header.OpenLink);
        Welcome = new WelcomeViewModel(ctx, LocationService, Setup, Steam, Install);
        Settings = new SettingsViewModel(ctx, LocationService, Setup, UninstallLauncher, Steam, Install, () => Welcome.ShowAsync(again: true));
        Startup = new StartupCoordinator(ctx, Setup, UninstallLauncher, () => Welcome.ShowAsync());

        ctx.Status.CancelRequested = CancelWork;
        Steam.InstallationChanged += () => _ = ctx.Crash.Guard(OnInstallationChangedAsync);
        Steam.Ticked += () => _ = ctx.Crash.Guard(Sessions.RecoverAsync);
        ctx.Busy.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(BusyState.IsBusy)) OnPropertyChanged(nameof(IsBusy)); };
        ctx.Dialogs.PropertyChanged += (_, _) => OnPropertyChanged(nameof(IsOverlayOpen));
        Welcome.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(WelcomeViewModel.IsOpen)) OnPropertyChanged(nameof(IsOverlayOpen)); };
        Settings.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SettingsViewModel.IsOpen)) OnPropertyChanged(nameof(IsOverlayOpen)); };
    }

    public string Title => WindowTitle;

    public LauncherContext Context { get; }
    public StatusViewModel Status => Context.Status;
    public DialogService Dialogs => Context.Dialogs;
    public BusyState Busy => Context.Busy;

    public SteamWatcher Steam { get; }
    public ModCatalogService Catalog { get; }
    public ModListService ModList { get; }
    public LocationService LocationService { get; }
    public ProfileSessionService Sessions { get; }
    public GameLaunchService Launch { get; }
    public InstallService InstallService { get; }
    public ProfileService ProfileService { get; }
    public UninstallService UninstallService { get; }
    public LauncherUpdateService UpdateService { get; }
    public SingleInstanceService InstanceService { get; }
    public SetupService Setup { get; }
    public UninstallLauncherService UninstallLauncher { get; }
    public StartupCoordinator Startup { get; }

    public HeaderViewModel Header { get; }
    public UpdateBannerViewModel UpdateBanner { get; }
    public PlayViewModel Play { get; }
    public InstallViewModel Install { get; }
    public WelcomeViewModel Welcome { get; }
    public SettingsViewModel Settings { get; }

    public bool IsBusy => Context.IsBusy;

    /// <summary>Dialog, Welcome or Settings is open.</summary>
    public bool IsOverlayOpen => Dialogs.IsOpen || Welcome.IsOpen || Settings.IsOpen;

    /// <summary>Loading is done (second starts are no longer remembered).</summary>
    public bool IsReady => _ready;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPlayTab), nameof(IsInstallTab))]
    public partial MainTab SelectedTab { get; set; }

    public bool IsPlayTab
    {
        get => SelectedTab == MainTab.Play;
        set { if (value) SelectedTab = MainTab.Play; }
    }

    public bool IsInstallTab
    {
        get => SelectedTab == MainTab.Install;
        set { if (value) SelectedTab = MainTab.Install; }
    }

    partial void OnSelectedTabChanged(MainTab value) => Install.IsActive = value == MainTab.Install;

    /// <summary>Window is loaded.</summary>
    public async Task InitializeAsync()
    {
        var core = Context.Core;
        // Known from the start: show it with the window, not only once the list is built
        Header.VersionText = " · v" + core.Update.CurrentText + " · " + HeaderViewModel.OsName;
        await Task.Run(core.State.Load);
        bool shortcut = core.Prefs.ModShortcut;
        // Anyone who has changed the storage location once sees it expanded – the deviation should not go unnoticed
        bool remembered = await Task.Run(() => core.Location.Remembered != null);
        Install.Sync(shortcut: shortcut, advancedOpen: remembered);
        Steam.Initialize(await Task.Run(Steam.Probe));
        _ = Steam.RunAsync(_closed.Token);
        await RefreshModsAsync();
        Install.UpdateInstallLock();

        // Start via desktop shortcut. It sets LaunchPreparing before its first pause; the switch back right
        // below therefore waits until the lock
        if (_launchFolder != null)
            _ = Context.Crash.Guard(() => Launch.LaunchAsync(_launchFolder, _launchFolder));
        else
            Status.Set(StatusKind.Info, 0, Strings.Main_Loading, indeterminate: true);

        _ = Context.Crash.Guard(Sessions.RecoverAsync);
        _ = Context.Crash.Guard(LoadManifestAsync);

        if (_launchFolder == null)   // started via shortcut: do not disturb
        {
            _ = Context.Crash.Guard(CheckLauncherUpdateAsync);
            // The startup flow first reads in the background: wait for it, so that a remembered second start does not
            // find Welcome or a startup dialog already open.
            await UntilStartupShownAsync();
        }

        _ready = true;
        if (_hasPendingSecondStart)
        {
            string? command = _pendingSecondStart;
            _pendingSecondStart = null;
            _hasPendingSecondStart = false;
            // Double-click on the icon of the mod that this start is already opening: do not start it again
            if (_launchFolder == null || command != SingleInstance.LaunchPrefix + _launchFolder)
                HandleCommand(command);
        }
    }

    /// <summary>
    /// Starts the startup flow and returns as soon as it shows its dialog or Welcome, gets by without a dialog
    /// or is done.
    /// </summary>
    private async Task UntilStartupShownAsync()
    {
        var shown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(IsOverlayOpen) && IsOverlayOpen) shown.TrySetResult();
        }
        PropertyChanged += OnChanged;
        try
        {
            var run = Context.Crash.Guard(() => Startup.RunAsync(_args, withoutDialog: () => shown.TrySetResult()));
            if (!IsOverlayOpen) await Task.WhenAny(run, shown.Task);
        }
        finally
        {
            PropertyChanged -= OnChanged;
        }
    }

    /// <summary>Checks launcher.json in the background; without internet the notice simply stays away.</summary>
    private async Task CheckLauncherUpdateAsync()
    {
        var manifest = await UpdateService.CheckAsync();
        if (manifest != null) UpdateBanner.Show(manifest);
    }

    /// <summary>Load the version list; also "Neu laden".</summary>
    public async Task LoadManifestAsync()
    {
        _loading = true;
        Install.IsLoading = true;
        try
        {
            var versions = await Catalog.LoadAsync();
            await Install.PopulateAsync(versions);
            await RefreshModsAsync();
            if (!IsBusy)
                Status.Set(StatusKind.Info, 0, Strings.Main_Ready);
        }
        catch (Exception ex)
        {
            if (!IsBusy)
                Status.Set(StatusKind.Error, 0, ManifestErrorText(ex), details: PlainError.Details(ex));
        }
        finally
        {
            _loading = false;
            Install.IsLoading = false;
        }
    }

    /// <summary>
    /// Message when <c>mods.json</c> could not be loaded: separated into GitHub refused, file broken
    /// and no network. Installed mods stay launchable in all cases.
    /// </summary>
    internal static string ManifestErrorText(Exception ex)
    {
        return ex switch
        {
            FeedRefusedException =>
                $"{Strings.Main_ManifestRefused}\n{StatusViewModel.Sub}{Strings.Main_ManifestRetryLaterSub}",
            ModCatalogException =>
                $"{ModCatalogException.Text}\n{StatusViewModel.Sub}{Strings.Main_ManifestBrokenSub}",
            HttpRequestException { StatusCode: >= System.Net.HttpStatusCode.InternalServerError } =>
                $"{Strings.Main_ManifestServer}\n{StatusViewModel.Sub}{Strings.Main_ManifestRetryLaterSub}",
            _ =>
                $"{Strings.Main_ManifestOffline}\n{StatusViewModel.Sub}{Strings.Main_ManifestOfflineSub}",
        };
    }

    /// <summary>Mod list anew (in the background), then "Ersetzen oder zusätzlich" and the storage location.</summary>
    public async Task RefreshModsAsync()
    {
        int run = ++_refreshRun;
        bool loading = _loading;
        var entries = await ModList.BuildAsync(Catalog.Versions, Steam.SteamInstalled, Steam.OriginalExe);
        if (run != _refreshRun) return;   // a newer refresh is on its way
        Play.Apply(entries, loading);
        Play.ApplyLinks(Catalog.Links);
        await Install.UpdateCopyChoiceAsync();
    }

    /// <summary>After install, reinstall and uninstall: ticks of the version picker and the list.</summary>
    public async Task RefreshAllAsync()
    {
        await Install.UpdateInstalledFlagsAsync();
        await RefreshModsAsync();
    }

    private async Task OnInstallationChangedAsync()
    {
        if (!IsBusy) await RefreshModsAsync();
        Install.UpdateInstallLock();
    }

    private Task GoInstallAsync(ModEntry mod, bool addCopy)
    {
        SelectedTab = MainTab.Install;
        return Install.GoInstallAsync(mod, addCopy);
    }

    /// <summary>Gear.</summary>
    public Task OpenSettingsAsync() => Settings.OpenAsync();

    /// <summary>"Einrichten" notice in the Spielen tab.</summary>
    [RelayCommand]
    private Task SetupHintAsync() => Context.Crash.Guard(async () =>
    {
        if (IsBusy) return;
        try { await Setup.RunSetupAsync(); }
        catch (Exception ex) { Status.ShowError(Strings.Main_SetupFailed, ex); }
    });

    /// <summary>"Abbrechen" in the status bar: stop waiting for Steam, cancel installation or update before the point of no return.</summary>
    public void CancelWork()
    {
        Busy.LaunchCts?.Cancel();
        // After the point of no return, cancelling no longer works: then also do not show "Wird abgebrochen"
        if (Busy.Work != null && Busy.Work.TryCancel())
            Status.Set(StatusKind.Busy, 0, Strings.Main_Cancelling, indeterminate: true);
    }

    /// <summary>
    /// Second start (Start menu, downloaded file, desktop icon of a mod, Windows → Apps).
    /// The window comes to the front; <c>launch:&lt;folder&gt;</c> starts the mod,
    /// <c>uninstall</c> asks as under Windows → Apps – each only if nothing else is running right now. Before loading
    /// the command is remembered.
    /// </summary>
    public void HandleCommand(string? command)
    {
        if (!_ready)
        {
            _pendingSecondStart = command;
            _hasPendingSecondStart = true;
            return;
        }
        Context.Window.BringToFront();

        bool uninstall = command == SingleInstance.UninstallCommand;
        string? folder = command != null && command.StartsWith(SingleInstance.LaunchPrefix, StringComparison.Ordinal)
            ? command[SingleInstance.LaunchPrefix.Length..]
            : null;
        Context.Core.Log.Write(uninstall ? Strings.Log_SecondStartUninstall
            : folder != null ? string.Format(Strings.Log_SecondStartLaunch, folder) : Strings.Log_SecondStartFront);
        if (!uninstall && folder == null) return;

        string what = uninstall ? Strings.Main_NotStartedUninstall : string.Format(Strings.Main_NotStartedMod, folder);
        bool dialogOpen = IsOverlayOpen;
        // A start that is still checking counts as busy
        if (IsBusy || Busy.LaunchPreparing || dialogOpen)
        {
            Status.Set(StatusKind.Info, 0, $"{what}\n{StatusViewModel.Sub}" + (dialogOpen
                ? (uninstall ? Strings.Main_SecondStartDialogUninstall : Strings.Main_SecondStartDialogMod)
                : (uninstall ? Strings.Main_SecondStartBusyUninstall : Strings.Main_SecondStartBusyMod)));
            return;
        }
        if (uninstall) _ = Context.Crash.Guard(UninstallFromSecondStartAsync);
        else _ = Context.Crash.Guard(() => Launch.LaunchAsync(folder, folder!));
    }

    /// <summary>Uninstall from Windows → Apps while the launcher is open; Cancel leaves the window open.</summary>
    private async Task UninstallFromSecondStartAsync()
    {
        try { await UninstallLauncher.UninstallAsync(fromSettings: true); }
        catch (Exception ex)
        {
            Dialogs.Close(0);
            Busy.Set(false);
            Status.ShowError(Strings.Main_UninstallIncomplete, ex);
        }
    }

    /// <summary>
    /// Close button and Alt+F4. During installation or update the
    /// work would die with the process in the middle of copying and leave half a mod behind: before the point of no return
    /// cancel, afterwards let it finish and only then close. false = window stays (for now) open.
    /// </summary>
    public bool RequestClose()
    {
        var work = Busy.Work;
        if (IsBusy && work != null)
        {
            Busy.CloseWhenIdle = true;
            if (work.TryCancel())
                Status.Set(StatusKind.Busy, 0, $"{Strings.Main_Cancelling}\n{StatusViewModel.Sub}{Strings.Main_ClosingAfter}", indeterminate: true);
            else if (work.IsCommitted)
                Status.Set(StatusKind.Busy, 0, $"{Strings.Main_Finishing}\n{StatusViewModel.Sub}{Strings.Main_FinishingSub}",
                           indeterminate: true);
            return false;
        }
        // Profile switch in the background: let it finish.
        // A game start that is just switching switches back instead of starting. Then the window closes.
        if (Context.IsClosingHeld)
        {
            Context.CloseWhenReleased = true;
            Busy.LaunchCts?.Cancel();
            Status.Set(StatusKind.Busy, 0, $"{Strings.Main_ProfileSwitching}\n{StatusViewModel.Sub}{Strings.Main_ClosingAfter}", indeterminate: true);
            return false;
        }
        return true;
    }

    /// <summary>Window is closed: stop the timer, cancel waiting for Steam and open work.</summary>
    public void OnClosed()
    {
        _closed.Cancel();
        Busy.LaunchCts?.Cancel();
        Busy.Work?.TryCancel();
    }

    /// <summary>
    /// Esc: first the dialog (result 0), otherwise Welcome (continue without setting up), otherwise close Settings.
    /// true if Esc did something.
    /// </summary>
    public bool HandleEscape()
    {
        if (Dialogs.IsOpen)
        {
            Dialogs.Close(0);
            return true;
        }
        if (Welcome.IsOpen)
        {
            Welcome.EscapeCommand.Execute(null);
            return true;
        }
        if (Settings.IsOpen)
        {
            Settings.Close();
            return true;
        }
        return false;
    }
}

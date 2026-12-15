using System.Text;
using AmongGooseInstaller.App.Services;
using AmongGooseInstaller.App.ViewModels;
using AmongGooseInstaller.Core;
using AmongGooseInstaller.Core.Launcher;
using AmongGooseInstaller.Core.Mods;
using AmongGooseInstaller.Core.Net;
using AmongGooseInstaller.Core.Platform;
using Avalonia.Threading;

namespace AmongGooseInstaller.App.Design;

/// <summary>
/// Sample data for the preview of the Avalonia extension in Visual Studio. The .axaml files refer here only via
/// <c>d:DataContext</c>; the XAML compiler removes <c>d:</c> properties in the build, the preview loads them in
/// design mode. So nothing from here is created in the real program (test: Views\DesignDataTests).
/// The Avalonia extension for Visual Studio is currently not installed (its community license requires
/// telemetry); the sample data stay anyway.
///
/// Structure as in the tests: real view models, fake platform (no registry, no Steam, no processes), network
/// only on 127.0.0.1 and never called. Mod folder and data folder are in a sample folder under %TEMP% that
/// is created only in design mode on first access.
/// </summary>
public static class DesignData
{
    private static readonly Lazy<Scene> WindowScene = new(() => new Scene(overlays: false));
    private static readonly Lazy<Scene> OverlayScene = new(() => new Scene(overlays: true));

    /// <summary>Number of sample scenes built; stays 0 in the real program.</summary>
    public static int Created { get; private set; }

    /// <summary>Whole main window: Play tab, update notice, progress with cancel.</summary>
    public static MainViewModel Main => WindowScene.Value.Main;

    /// <summary>Install tab with "Ersetzen oder zusätzlich" and expanded location.</summary>
    public static InstallViewModel Install => WindowScene.Value.Main.Install;

    /// <summary>Status bar: download running, with cancel.</summary>
    public static StatusViewModel Status => WindowScene.Value.Main.Status;

    /// <summary>Dialog "Mod neu installieren" with rows and expanded details.</summary>
    public static DialogViewModel? Dialog => OverlayScene.Value.Main.Dialogs.Current;

    public static WelcomeViewModel Welcome => OverlayScene.Value.Main.Welcome;

    public static SettingsViewModel Settings => OverlayScene.Value.Main.Settings;

    private sealed class Scene
    {
        public Scene(bool overlays)
        {
            Created++;
            string root = Path.Combine(Path.GetTempPath(), "AmongUsModLauncher.Design", overlays ? "Overlays" : "Window");
            var paths = new DesignPaths(root);
            var steam = new DesignSteam(Path.Combine(root, "Steam"));
            var platform = new PlatformServices
            {
                Paths = paths,
                Shortcuts = new DesignShortcuts(),
                Steam = steam,
                Registration = new DesignRegistration(),
                Game = new DesignGame(),
                SelfReplace = new DesignSelfReplace(),
                Shell = new DesignShell(),
                WindowEffects = new DesignEffects(),
                NativeMessage = new DesignMessage(),
                SystemInfo = new DesignSystem(),
            };
            var core = new LauncherCore(platform, version: new Version(2, 0, 0));
            core.Initialize();
            string original = Game(Path.Combine(steam.InstallPath!, "steamapps", "common", "Among Us"), "2026.9.29");
            File.WriteAllText(Path.Combine(steam.InstallPath!, "steamapps", "appmanifest_945360.acf"), "\"AppState\" {}");
            Directory.CreateDirectory(paths.GameProfileDirectory);

            const string Tor = "Among Us The Other Roles", Gmia = "Among Us The Other Roles GMIA", Tou = "Among Us Town Of Us";
            var tor480 = new ModVersion { Name = Tor + " 4.8.0", Folder = Tor, Drive = "design-tor-480-file", Date = "2026-10-02" };
            var tor481 = new ModVersion { Name = Tor + " 4.8.1", Folder = Tor, Drive = "design-tor-481-file", Date = "2026-12-01", AmongUs = "2026.12.1" };
            var gmia140 = new ModVersion { Name = Gmia + " 1.4.0", Folder = Gmia, Drive = "design-gmia-140-file", Date = "2026-05-01" };
            var gmia141 = new ModVersion { Name = Gmia + " 1.4.1", Folder = Gmia, Drive = "design-gmia-141-file", Date = "2026-07-11" };
            var other = new ModVersion { Name = Tou + " 5.2.0", Folder = Tou, Drive = "design-tou-520-file", Date = "2026-11-20" };
            string mods = Path.Combine(steam.InstallPath!, "steamapps", "common");
            Installed(core, mods, tor480.FolderName, tor480);
            Installed(core, mods, gmia141.FolderName, gmia141);
            Installed(core, mods, gmia140.FolderName + " (2)", gmia140);

            var ui = new DesignUi();
            Main = AppServices.CreateMain(core, new UiPlatform(ui, ui, ui, ui, null, ui), []);
            Main.Play.Apply(
            [
                ModEntry.CreateOriginal(true, original),
                ModEntry.Create(core, tor481.FolderName, tor481),
                ModEntry.Create(core, gmia141.FolderName, gmia141),
                ModEntry.Create(core, other.FolderName, other),
            ], loading: false);

            if (!overlays)
            {
                Main.UpdateBanner.Show(new LauncherManifest { Version = "2.1.0" });
                Main.Status.Set(StatusKind.Busy, 42, $"The Other Roles v4.8.1 is being downloaded …\n{StatusViewModel.Sub}18.4 MB of 43.9 MB",
                                cancellable: true);
                _ = Main.Install.PopulateAsync([tor481, gmia141, other]).ContinueWith(
                    _ => Dispatcher.UIThread.Post(() =>
                    {
                        Main.Install.AdvancedOpen = true;
                        _ = Main.Install.GoInstallAsync(ModEntry.Create(core, tor481.FolderName, tor481), addCopy: false);
                    }), TaskScheduler.Default);
                return;
            }

            _ = Main.Welcome.ShowAsync();
            Main.Welcome.AdvancedOpen = true;
            _ = Main.Settings.OpenAsync();
            Main.Settings.AdvancedOpen = true;
            _ = Main.Dialogs.ShowReinstallAsync("The Other Roles v4.8.0 neu installieren?", tor480, sameVersion: true,
                                                Path.Combine(mods, tor480.FolderName));
            if (Main.Dialogs.Current is { } dialog) dialog.DetailsOpen = true;
        }

        public MainViewModel Main { get; }

        private static void Installed(LauncherCore core, string root, string folder, ModVersion version)
        {
            core.State.Save(version, folder, root);
            Game(Path.Combine(root, folder), "2026.9.29");
        }

        private static string Game(string dir, string version)
        {
            Directory.CreateDirectory(Path.Combine(dir, "Among Us_Data"));
            string exe = Path.Combine(dir, "Among Us.exe");
            File.WriteAllText(exe, "exe");
            File.WriteAllBytes(Path.Combine(dir, "Among Us_Data", "globalgamemanagers"), [0, 1, .. Encoding.ASCII.GetBytes(" " + version + "\0 ")]);
            return exe;
        }
    }

    // ── Fake platform: none of it touches the system ──────────────────

    private sealed class DesignUi : IUiDispatcher, IClipboardService, IFolderPicker, IWindowActions, IDelay
    {
        public bool CheckAccess() => Dispatcher.UIThread.CheckAccess();
        public void Post(Action action) => Dispatcher.UIThread.Post(action);
        public Task SetTextAsync(string text) => Task.CompletedTask;
        public Task<string?> PickFolderAsync(string title, string? startFolder) => Task.FromResult<string?>(null);
        public void Minimize() { }
        public void BringToFront() { }
        public void Close() { }
        public void Shutdown() { }
        public Task Delay(TimeSpan time, CancellationToken cancel = default) => Task.Delay(Timeout.Infinite, cancel);
    }

    private sealed class DesignPaths(string root) : IPlatformPaths
    {
        public string DataDirectory { get; } = Path.Combine(root, "Data");
        public string TempDirectory { get; } = Path.Combine(root, "Temp");
        public StringComparison PathComparison => StringComparison.OrdinalIgnoreCase;
        public string InstallDirectory { get; } = Path.Combine(root, "Install");
        public string DesktopDirectory { get; } = Path.Combine(root, "Desktop");
        public string StartMenuDirectory { get; } = Path.Combine(root, "StartMenu");
        public string? DownloadsDirectory => null;
        public string GameProfileDirectory { get; } = Path.Combine(root, "GameProfile");
        public string UserProfileDirectory => @"C:\Users\Spieler";
        public string UserName => "Spieler";
        public string ExecutablePath { get; } = Path.Combine(root, "Exe", "AmongUsModInstaller.exe");
        public string WindowsDirectory => "";
        public IReadOnlyList<string> ProgramFilesDirectories => [];
        public string? TestRoot { get; } = root;
    }

    private sealed class DesignSteam(string installPath) : ISteamLocator
    {
        public string? InstallPath { get; } = installPath;
        public string ExecutableName => "steam.exe";
        public bool IsReady() => true;
        public bool IsProcessRunning() => true;
        public void Start(string executable, string workingDirectory) { }
    }

    private sealed class DesignShortcuts : IShortcuts
    {
        public void Create(string linkPath, ShortcutInfo info) { }
        public ShortcutInfo Read(string linkPath) => throw new FileNotFoundException(linkPath);
        public void Retarget(string linkPath, string newTarget, string workingDirectory) { }
        public void Delete(string linkPath) { }
    }

    private sealed class DesignRegistration : IAppRegistration
    {
        public string Location => "Design";
        public bool IsRegistered => false;
        public void Write(AppRegistrationEntry entry) { }
        public IReadOnlyDictionary<string, string>? Read() => null;
        public void Delete() { }
    }

    private sealed class DesignGame : IGameLauncher
    {
        public bool IsGameRunning() => false;
        public void StartGame(string gameExe, Action onExited) { }
    }

    private sealed class DesignSelfReplace : ISelfReplace
    {
        public void Start(string executable, string arguments, string workingDirectory) { }
        public bool WaitForExit(int processId, TimeSpan timeout) => true;
        public void DeleteSelfLater(string selfPath) { }
        public IReadOnlyList<int> FindRunning(string executablePath) => [];
        public bool CloseAndWait(int processId, TimeSpan timeout) => true;
        public int CurrentProcessId => 0;
    }

    private sealed class DesignShell : IShell
    {
        public void OpenFolder(string directory) { }
        public void Open(string uriOrPath) { }
    }

    private sealed class DesignEffects : IWindowEffects
    {
        public bool TryRoundCorners(nint windowHandle, int borderColor) => false;
        public void AllowAnyForeground() { }
    }

    private sealed class DesignMessage : INativeMessage
    {
        public void ShowError(string title, string text) { }
    }

    private sealed class DesignSystem : ISystemInfo
    {
        public string OperatingSystem => "Windows 11 (Beispiel)";
    }
}

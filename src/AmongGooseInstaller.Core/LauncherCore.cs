using AmongGooseInstaller.Core.Data;
using AmongGooseInstaller.Core.Launcher;
using AmongGooseInstaller.Core.Mods;
using AmongGooseInstaller.Core.Net;
using AmongGooseInstaller.Core.Platform;
using AmongGooseInstaller.Core.Profiles;
using AmongGooseInstaller.Core.Steam;

namespace AmongGooseInstaller.Core;

/// <summary>
/// All services of the core, connected through the platform layer, no static classes:
/// one instance per program run, in tests one per test folder.
/// </summary>
public sealed class LauncherCore : IDisposable
{
    static LauncherCore()
    {
        // code pages (ANSI names in ZIPs, character sets in the Content-Type) available from the start
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
    }

    public LauncherCore(PlatformServices platform, FileDownload? download = null, Version? version = null)
    {
        Platform = platform;
        Data = new LauncherData(platform.Paths);
        Log = new LauncherLog(Data, platform.Paths);
        Prefs = new LauncherPrefs(Data);
        State = new InstallState(Data);
        Steam = new SteamLibrary(platform.Steam, State, platform.Paths);
        Location = new InstallLocation(Data, platform.Paths, Steam);
        Download = download ?? new FileDownload();
        CopyInfo = new ModCopyInfo(Steam);
        Uninstaller = new ModUninstaller(Steam, State, platform.Shortcuts, platform.Paths);
        Repairer = new ProfileRepairer(platform.Paths.GameProfileDirectory);
        Profiles = new ProfileStore(platform.Paths.GameProfileDirectory, platform.Game.IsGameRunning);
        ProfileGuard = new ProfileGuard(Data, Repairer.ProfilePath, Steam, State);
        Update = new LauncherUpdate(platform.Paths, platform.SelfReplace, version);
        Setup = new LauncherSetup(platform, Data, Update);
    }

    public PlatformServices Platform { get; }
    public IPlatformPaths Paths => Platform.Paths;
    public LauncherData Data { get; }
    public LauncherLog Log { get; }
    public LauncherPrefs Prefs { get; }
    public InstallState State { get; }
    public SteamLibrary Steam { get; }
    public InstallLocation Location { get; }
    public FileDownload Download { get; }
    public ModCopyInfo CopyInfo { get; }
    public ModUninstaller Uninstaller { get; }
    public ProfileRepairer Repairer { get; }
    public ProfileStore Profiles { get; }
    public ProfileGuard ProfileGuard { get; }
    public LauncherUpdate Update { get; }
    public LauncherSetup Setup { get; }

    /// <summary>Start of <c>Main</c>: create the data folder, migrate old files next to the .exe.</summary>
    public void Initialize() => Data.Initialize();

    public void Dispose() => Download.Dispose();
}

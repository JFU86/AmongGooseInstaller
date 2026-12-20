using AmongGooseInstaller.Core.Platform.Linux;
using AmongGooseInstaller.Core.Platform.Windows;

namespace AmongGooseInstaller.Core.Platform;

/// <summary>All interfaces of the platform layer together; tests plug in their own parts.</summary>
public sealed class PlatformServices
{
    public required IPlatformPaths Paths { get; init; }
    public required IShortcuts Shortcuts { get; init; }
    public required ISteamLocator Steam { get; init; }
    public required IAppRegistration Registration { get; init; }
    public required IGameLauncher Game { get; init; }
    public required ISelfReplace SelfReplace { get; init; }
    public required IShell Shell { get; init; }
    public required IWindowEffects WindowEffects { get; init; }
    public required INativeMessage NativeMessage { get; init; }
    public required ISystemInfo SystemInfo { get; init; }

    /// <summary>
    /// Services of the running system. On Windows with the test redirection the Apps entry writes under
    /// <c>HKCU\Software\AmongUsModLauncherTest\Uninstall</c> instead of the real key.
    /// </summary>
    public static PlatformServices CreateDefault(IPlatformPaths paths)
    {
        if (!OperatingSystem.IsWindows())
        {
            return new PlatformServices
            {
                Paths = paths,
                Shortcuts = new LinuxShortcuts(Path.Combine(paths.DataDirectory, "icons")),
                Steam = new LinuxSteamLocator(paths.UserProfileDirectory),
                Registration = new LinuxAppRegistration(paths.DataDirectory),
                Game = new LinuxGameLauncher(paths.UserProfileDirectory),
                SelfReplace = new LinuxSelfReplace(),
                Shell = new LinuxShell(paths.UserProfileDirectory),
                WindowEffects = new LinuxWindowEffects(),
                NativeMessage = new LinuxNativeMessage(),
                SystemInfo = new LinuxSystemInfo(),
            };
        }
        return new PlatformServices
        {
            Paths = paths,
            Shortcuts = new WindowsShortcuts(),
            Steam = new WindowsSteamLocator(),
            Registration = new WindowsAppRegistration(paths.TestRoot == null ? WindowsAppRegistration.RealKey : WindowsAppRegistration.TestKey),
            Game = new WindowsGameLauncher(),
            SelfReplace = new WindowsSelfReplace(paths.PathComparison),
            Shell = new WindowsShell(paths.WindowsDirectory),
            WindowEffects = new WindowsWindowEffects(),
            NativeMessage = new WindowsNativeMessage(),
            SystemInfo = new WindowsSystemInfo(),
        };
    }
}

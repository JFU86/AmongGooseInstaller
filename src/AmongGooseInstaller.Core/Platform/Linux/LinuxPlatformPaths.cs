using System.Diagnostics;

namespace AmongGooseInstaller.Core.Platform.Linux;

/// <summary>Folders by the XDG rules. With a test folder the same layout as on Windows.</summary>
public sealed class LinuxPlatformPaths : IPlatformPaths
{
    public LinuxPlatformPaths(string? testRoot = null)
    {
        UserProfileDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        ExecutablePath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, ExecutableName);

        if (testRoot is null)
        {
            string share = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
                                                     Environment.SpecialFolderOption.DoNotVerify);
            DataDirectory = Path.Combine(share, "AmongUsModLauncher");
            TempDirectory = Path.GetTempPath();
            // Not below the data folder: uninstalling deletes the whole install folder
            InstallDirectory = Path.Combine(UserProfileDirectory, ".local", "opt", "AmongUsModLauncher");
            DesktopDirectory = XdgUserDir("DESKTOP") ?? Path.Combine(UserProfileDirectory, "Desktop");
            StartMenuDirectory = Path.Combine(share, "applications");
            DownloadsDirectory = XdgUserDir("DOWNLOAD");
            string steam = LinuxSteam.Find(UserProfileDirectory)?.Path ?? Path.Combine(share, "Steam");
            GameProfileDirectory = LinuxSteam.GameProfile(LinuxSteam.GameLibrary(steam));
        }
        else
        {
            var root = Path.GetFullPath(testRoot);
            TestRoot = root;
            DataDirectory = Path.Combine(root, "Data");
            TempDirectory = Path.Combine(root, "Temp");
            InstallDirectory = Path.Combine(root, "Install");
            DesktopDirectory = Path.Combine(root, "Desktop");
            StartMenuDirectory = Path.Combine(root, "StartMenu");
            DownloadsDirectory = Path.Combine(root, "Downloads");
            GameProfileDirectory = Path.Combine(root, "GameProfile");
            foreach (string dir in new[] { TempDirectory, DesktopDirectory, StartMenuDirectory, DownloadsDirectory })
                Directory.CreateDirectory(dir);
        }
    }

    public string DataDirectory { get; }
    public string TempDirectory { get; }
    public StringComparison PathComparison => StringComparison.Ordinal;
    public string InstallDirectory { get; }
    public string DesktopDirectory { get; }
    public string StartMenuDirectory { get; }
    public string? DownloadsDirectory { get; }
    public string GameProfileDirectory { get; }
    public string UserProfileDirectory { get; }
    public string UserName => Environment.UserName;
    public string ExecutablePath { get; }
    public string ExecutableName => "AmongUsModInstaller";
    public string ShortcutExtension => ".desktop";
    public string WindowsDirectory => "";
    public IReadOnlyList<string> ProgramFilesDirectories => [];
    public string? TestRoot { get; }

    /// <summary>Folder from xdg-user-dir (the desktop is called "Schreibtisch" on a German system); null without it.</summary>
    private static string? XdgUserDir(string name)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("xdg-user-dir", [name])
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
            });
            string? dir = p?.StandardOutput.ReadLine()?.Trim();
            return Path.IsPathRooted(dir) ? dir : null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException) { return null; }
    }
}

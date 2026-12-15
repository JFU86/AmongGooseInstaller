using System.Runtime.Versioning;

namespace AmongGooseInstaller.Core.Platform.Windows;

[SupportedOSPlatform("windows")]
public sealed class WindowsPlatformPaths : IPlatformPaths
{
    /// <summary>Subfolder in the user folder where Among Us stores its profile.</summary>
    public const string GameProfileSubPath = @"AppData\LocalLow\Innersloth\Among Us";

    public WindowsPlatformPaths(string? testRoot = null)
    {
        UserProfileDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        UserName = Environment.UserName;
        ExecutablePath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "AmongUsModInstaller.exe");
        WindowsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        ProgramFilesDirectories =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        ];

        if (testRoot is null)
        {
            string local = WindowsKnownFolders.LocalAppData
                           ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            DataDirectory = Path.Combine(local, "AmongUsModLauncher");
            TempDirectory = Path.GetTempPath();
            InstallDirectory = Path.Combine(local, "Programs", "AmongUsModLauncher");
            DesktopDirectory = WindowsKnownFolders.Desktop ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            StartMenuDirectory = WindowsKnownFolders.Programs ?? Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            DownloadsDirectory = WindowsKnownFolders.Downloads;
            GameProfileDirectory = Path.Combine(UserProfileDirectory, GameProfileSubPath);
        }
        else
        {
            // Test redirection: everything the launcher writes goes under one folder so that no test touches the real data
            var root = Path.GetFullPath(testRoot);
            TestRoot = root;
            DataDirectory = Path.Combine(root, "Data");
            TempDirectory = Path.Combine(root, "Temp");
            InstallDirectory = Path.Combine(root, "Install");
            DesktopDirectory = Path.Combine(root, "Desktop");
            StartMenuDirectory = Path.Combine(root, "StartMenu");
            DownloadsDirectory = Path.Combine(root, "Downloads");
            GameProfileDirectory = Path.Combine(root, "GameProfile");
            // Desktop, Start menu and Downloads always exist on Windows; in the test folder they are created
            foreach (string dir in new[] { TempDirectory, DesktopDirectory, StartMenuDirectory, DownloadsDirectory })
                Directory.CreateDirectory(dir);
        }
    }

    public string DataDirectory { get; }
    public string TempDirectory { get; }
    public StringComparison PathComparison => StringComparison.OrdinalIgnoreCase;
    public string InstallDirectory { get; }
    public string DesktopDirectory { get; }
    public string StartMenuDirectory { get; }
    public string? DownloadsDirectory { get; }
    public string GameProfileDirectory { get; }
    public string UserProfileDirectory { get; }
    public string UserName { get; }
    public string ExecutablePath { get; }
    public string WindowsDirectory { get; }
    public IReadOnlyList<string> ProgramFilesDirectories { get; }
    public string? TestRoot { get; }
}

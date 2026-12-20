namespace AmongGooseInstaller.Core.Platform;

/// <summary>
/// Folders and path rules of the system. With the test redirection set, all folders the launcher
/// writes to point below the test folder; Windows, program and user folders stay the real ones because they are only read
/// or compared.
/// </summary>
public interface IPlatformPaths
{
    /// <summary>Data folder of the launcher, on Windows <c>%LOCALAPPDATA%\AmongUsModLauncher</c>.</summary>
    string DataDirectory { get; }

    /// <summary>Folder for short-lived files.</summary>
    string TempDirectory { get; }

    /// <summary>Comparison of paths: on Windows case-insensitive.</summary>
    StringComparison PathComparison { get; }

    /// <summary>Fixed place of the set-up launcher, on Windows <c>%LOCALAPPDATA%\Programs\AmongUsModLauncher</c>.</summary>
    string InstallDirectory { get; }

    /// <summary>Desktop of the user.</summary>
    string DesktopDirectory { get; }

    /// <summary>Programs folder of the Start menu.</summary>
    string StartMenuDirectory { get; }

    /// <summary>Downloads folder or null if the system does not name it.</summary>
    string? DownloadsDirectory { get; }

    /// <summary>Folder of the game's profile file, on Windows <c>%USERPROFILE%\AppData\LocalLow\Innersloth\Among Us</c>.</summary>
    string GameProfileDirectory { get; }

    /// <summary>User folder (replaced by %USERPROFILE% in the log, only read).</summary>
    string UserProfileDirectory { get; }

    /// <summary>Sign-in name (replaced by %USERNAME% in the log).</summary>
    string UserName { get; }

    /// <summary>Running program file.</summary>
    string ExecutablePath { get; }

    /// <summary>File name of the set-up launcher.</summary>
    string ExecutableName => "AmongUsModInstaller.exe";

    /// <summary>Extension of shortcuts.</summary>
    string ShortcutExtension => ".lnk";

    /// <summary>Windows folder (<c>C:\Windows</c>), nothing may go there; empty where it does not exist.</summary>
    string WindowsDirectory { get; }

    /// <summary>Program Files folders (64 and 32 bit), only allowed there in a Steam library.</summary>
    IReadOnlyList<string> ProgramFilesDirectories { get; }

    /// <summary>Test folder of the redirection or null in normal operation.</summary>
    string? TestRoot { get; }
}

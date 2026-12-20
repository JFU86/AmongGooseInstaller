using System.Diagnostics;

namespace AmongGooseInstaller.Core.Platform.Linux;

/// <summary>Steam on Linux: system package, Flatpak or Snap.</summary>
public sealed class LinuxSteamLocator(string home) : ISteamLocator
{
    public string ExecutableName => LinuxSteam.ExecutableName;

    public string? InstallPath => LinuxSteam.Find(home)?.Path;

    public bool IsReady()
    {
        if (!IsProcessRunning()) return false;
        try
        {
            string registry = Path.Combine(home, ".steam", "registry.vdf");
            return LinuxSteam.IsSignedIn(File.Exists(registry) ? File.ReadAllText(registry) : null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>The real program, not the start script of the same name (its program file is the shell).</summary>
    public bool IsProcessRunning() => LinuxProcesses.WithExecutable(exe => Path.GetFileName(exe) == "steam").Count > 0;

    public void Start(string executable, string workingDirectory)
    {
        var start = LinuxSteam.Command(home) ?? new ProcessStartInfo(executable);
        start.WorkingDirectory = workingDirectory;
        using var _ = Process.Start(start);
    }
}

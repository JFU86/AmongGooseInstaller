using System.Diagnostics;
using System.Runtime.Versioning;

namespace AmongGooseInstaller.Core.Platform.Windows;

[SupportedOSPlatform("windows")]
public sealed class WindowsGameLauncher : IGameLauncher
{
    /// <summary>Process name of the game.</summary>
    public const string ProcessName = "Among Us";

    public bool IsGameRunning()
    {
        Process[] processes = Process.GetProcessesByName(ProcessName);
        foreach (var p in processes) p.Dispose();
        return processes.Length > 0;
    }

    public void StartGame(string gameExe, Action onExited)
    {
        var process = new Process
        {
            StartInfo = new ProcessStartInfo(gameExe)
            {
                WorkingDirectory = Path.GetDirectoryName(gameExe),
                UseShellExecute = false,
            },
            EnableRaisingEvents = true,
        };
        // Register before the start so that a game that exits immediately is also noticed
        process.Exited += (_, _) =>
        {
            process.Dispose();
            onExited();
        };
        process.Start();
    }
}

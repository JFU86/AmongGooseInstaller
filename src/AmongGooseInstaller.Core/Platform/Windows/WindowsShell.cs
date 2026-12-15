using System.Diagnostics;
using System.Runtime.Versioning;

namespace AmongGooseInstaller.Core.Platform.Windows;

[SupportedOSPlatform("windows")]
public sealed class WindowsShell(string windowsDirectory) : IShell
{
    public void OpenFolder(string directory)
    {
        string explorer = Path.Combine(windowsDirectory, "explorer.exe");
        using var _ = Process.Start(new ProcessStartInfo(explorer, $"\"{directory}\"") { UseShellExecute = false });
    }

    public void Open(string uriOrPath)
    {
        using var _ = Process.Start(new ProcessStartInfo(uriOrPath) { UseShellExecute = true });
    }
}

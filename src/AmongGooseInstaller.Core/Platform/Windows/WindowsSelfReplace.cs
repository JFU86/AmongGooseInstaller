using System.Diagnostics;
using System.Runtime.Versioning;

namespace AmongGooseInstaller.Core.Platform.Windows;

[SupportedOSPlatform("windows")]
public sealed class WindowsSelfReplace(StringComparison pathComparison = StringComparison.OrdinalIgnoreCase) : ISelfReplace
{
    public int CurrentProcessId => Environment.ProcessId;

    public void Start(string executable, string arguments, string workingDirectory)
    {
        using var _ = Process.Start(new ProcessStartInfo(executable, arguments)
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
        });
    }

    public bool WaitForExit(int processId, TimeSpan timeout)
    {
        try
        {
            using var p = Process.GetProcessById(processId);
            return p.WaitForExit(timeout);
        }
        catch (ArgumentException)
        {
            return true;   // process already ended
        }
    }

    public void DeleteSelfLater(string selfPath)
    {
        using var _ = Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping -n 3 127.0.0.1 >nul & del /f /q \"{selfPath}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            WindowStyle = ProcessWindowStyle.Hidden,
        });
    }

    public IReadOnlyList<int> FindRunning(string executablePath)
    {
        var list = new List<int>();
        int self = Environment.ProcessId;
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(executablePath)))
        {
            using (p)
            {
                try
                {
                    if (p.Id != self && SamePath(p.MainModule?.FileName, executablePath)) list.Add(p.Id);
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            }
        }
        return list;
    }

    public bool CloseAndWait(int processId, TimeSpan timeout)
    {
        try
        {
            using var p = Process.GetProcessById(processId);
            p.CloseMainWindow();
            return p.WaitForExit(timeout);
        }
        catch (ArgumentException)
        {
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private bool SamePath(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
        try
        {
            return string.Equals(Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar),
                                 Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar), pathComparison);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            return false;
        }
    }
}

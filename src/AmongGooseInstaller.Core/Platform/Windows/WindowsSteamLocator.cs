using System.Diagnostics;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace AmongGooseInstaller.Core.Platform.Windows;

/// <summary>Steam on Windows: registry HKLM 64 bit, then 32 bit; HKCU ActiveProcess.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsSteamLocator : ISteamLocator
{
    public string ExecutableName => "steam.exe";

    public string? InstallPath => GetSteamPath(RegistryView.Registry64) ?? GetSteamPath(RegistryView.Registry32);

    private static string? GetSteamPath(RegistryView view)
    {
        try
        {
            using var hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            using var key = hive.OpenSubKey(@"SOFTWARE\Valve\Steam");
            return key?.GetValue("InstallPath") as string;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    /// <summary>
    /// Steam is ready when it is running and a user is signed in
    /// (registry: HKCU\Software\Valve\Steam\ActiveProcess → pid and ActiveUser).
    /// </summary>
    public bool IsReady()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam\ActiveProcess");
            if (key == null) return false;
            int pid = ToInt(key.GetValue("pid", 0));
            int user = ToInt(key.GetValue("ActiveUser", 0));
            if (pid == 0 || user == 0) return false;
            try { Process.GetProcessById(pid).Dispose(); return true; }
            catch (ArgumentException) { return false; }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }

    /// <summary>Like <c>Convert.ToInt32</c> (DWORD as int, text as number).</summary>
    private static int ToInt(object? value) =>
        Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture);

    public bool IsProcessRunning()
    {
        foreach (var p in Process.GetProcessesByName("steam"))
        {
            p.Dispose();
            return true;
        }
        return false;
    }

    public void Start(string executable, string workingDirectory)
    {
        // Without arguments: starts Steam visibly; if Steam is running its window comes to the front
        // (Steam allows only one instance). No "-silent", otherwise a sign-in window would stay invisible.
        using var _ = Process.Start(new ProcessStartInfo(executable)
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
        });
    }
}

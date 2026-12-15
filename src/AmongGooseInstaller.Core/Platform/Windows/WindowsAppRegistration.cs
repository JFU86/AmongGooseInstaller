using System.Globalization;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace AmongGooseInstaller.Core.Platform.Windows;

/// <summary>Entry under HKCU\…\Uninstall, only for the signed-in user, without admin rights.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsAppRegistration(string keyPath) : IAppRegistration
{
    /// <summary>Registry key, the same one earlier launcher versions used.</summary>
    public const string RealKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\AmongUsModLauncher";

    /// <summary>Key with the test redirection. Writing tests only here.</summary>
    public const string TestKey = @"Software\AmongUsModLauncherTest\Uninstall";

    public string KeyPath { get; } = keyPath;

    public string Location => @"HKCU\" + KeyPath;

    public bool IsRegistered
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(KeyPath);
                return key != null;
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
                return false;
            }
        }
    }

    public void Write(AppRegistrationEntry entry)
    {
        using var key = Registry.CurrentUser.CreateSubKey(KeyPath);
        if (key == null) return;
        key.SetValue("DisplayName", entry.DisplayName);
        key.SetValue("DisplayVersion", entry.DisplayVersion);
        key.SetValue("Publisher", entry.Publisher);
        key.SetValue("DisplayIcon", entry.DisplayIcon);
        key.SetValue("InstallLocation", entry.InstallLocation);
        key.SetValue("UninstallString", entry.UninstallString);
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        key.SetValue("InstallDate", entry.InstallDate);
        key.SetValue("EstimatedSize", entry.EstimatedSizeKb, RegistryValueKind.DWord);
    }

    public IReadOnlyDictionary<string, string>? Read()
    {
        using var key = Registry.CurrentUser.OpenSubKey(KeyPath);
        if (key == null) return null;
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string name in key.GetValueNames())
            values[name] = key.GetValue(name) switch
            {
                int number => number.ToString(CultureInfo.InvariantCulture),
                long number => number.ToString(CultureInfo.InvariantCulture),
                string text => text,
                string[] lines => string.Join("\n", lines),
                byte[] bytes => Convert.ToHexString(bytes),
                null => "",
                var other => Convert.ToString(other, CultureInfo.InvariantCulture) ?? "",
            };
        return values;
    }

    public void Delete()
    {
        try { Registry.CurrentUser.DeleteSubKeyTree(KeyPath, false); }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException or ArgumentException) { }
    }
}

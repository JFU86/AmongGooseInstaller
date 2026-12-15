using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using AmongGooseInstaller.Core.Text;
using Microsoft.Win32;

namespace AmongGooseInstaller.Core.Platform.Windows;

/// <summary>
/// Windows name from the registry and, as a fallback, screen details for the problem report if the app supplies none
/// (<see cref="IScreenInfo"/>, without a window).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed partial class WindowsSystemInfo : ISystemInfo, IScreenInfo
{
    private const int SmCxScreen = 0, SmCyScreen = 1;

    public string OperatingSystem
    {
        get
        {
            using var hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            return Describe(key?.GetValue("ProductName") as string, key?.GetValue("DisplayVersion") as string,
                            key?.GetValue("CurrentBuild") as string, Environment.Is64BitOperatingSystem);
        }
    }

    /// <summary>
    /// Main screen without a window: <c>SystemParameters.PrimaryScreenWidth/Height</c> (pixels divided
    /// by the system scaling) and scaling 1, because there was no window whose DPI could be asked.
    /// </summary>
    public (double Width, double Height, double Scale) PrimaryScreen
    {
        get
        {
            uint dpi = GetDpiForSystem();
            double factor = dpi == 0 ? 1 : dpi / 96.0;
            return (GetSystemMetrics(SmCxScreen) / factor, GetSystemMetrics(SmCyScreen) / factor, 1);
        }
    }

    /// <summary>Text from the registry values.</summary>
    public static string Describe(string? productName, string? display, string? build, bool is64Bit)
    {
        string name = productName ?? "Windows";
        // Windows 11 still reports itself as "Windows 10" in the registry
        if (int.TryParse(build, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) && number >= 22000)
            name = name.Replace("Windows 10", "Windows 11", StringComparison.Ordinal);
        return name + (display != null ? " " + display : "") + (build != null ? " (Build " + build + ")" : "")
               + (is64Bit ? Strings.SystemInfo_Bit64 : Strings.SystemInfo_Bit32);
    }

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int index);

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForSystem();
}

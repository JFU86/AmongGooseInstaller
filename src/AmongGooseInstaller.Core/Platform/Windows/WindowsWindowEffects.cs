using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace AmongGooseInstaller.Core.Platform.Windows;

[SupportedOSPlatform("windows")]
public sealed partial class WindowsWindowEffects : IWindowEffects
{
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaBorderColor = 34;
    private const int DwmwcpRound = 2;
    private const int AsfwAny = -1;

    /// <summary>Border color: #2E3160 as COLORREF.</summary>
    public const int LauncherBorderColor = 0x0060312E;

    public bool TryRoundCorners(nint windowHandle, int borderColor)
    {
        try
        {
            int round = DwmwcpRound;
            if (DwmSetWindowAttribute(windowHandle, DwmwaWindowCornerPreference, ref round, sizeof(int)) != 0) return false;
            int border = borderColor;
            DwmSetWindowAttribute(windowHandle, DwmwaBorderColor, ref border, sizeof(int));
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    public void AllowAnyForeground() => AllowSetForegroundWindow(AsfwAny);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(int processId);
}

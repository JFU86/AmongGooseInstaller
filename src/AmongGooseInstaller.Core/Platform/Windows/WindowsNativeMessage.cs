using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace AmongGooseInstaller.Core.Platform.Windows;

[SupportedOSPlatform("windows")]
public sealed partial class WindowsNativeMessage : INativeMessage
{
    private const uint MbOk = 0x0, MbIconError = 0x10, MbIconWarning = 0x30, MbSetForeground = 0x10000;

    public void ShowError(string title, string text) => MessageBoxW(0, text, title, MbOk | MbIconError | MbSetForeground);

    public void ShowWarning(string title, string text) => MessageBoxW(0, text, title, MbOk | MbIconWarning | MbSetForeground);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBoxW(nint hWnd, string text, string caption, uint type);
}

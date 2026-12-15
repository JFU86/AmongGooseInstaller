using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace AmongGooseInstaller.Core.Platform.Windows;

/// <summary>
/// The EXE is a window application without a console of its own. For <c>--check-sources</c> it attaches to the console of the
/// caller (PowerShell, cmd) and writes there. If it runs with redirected output (pipe, file), that is used.
/// </summary>
[SupportedOSPlatform("windows")]
public static partial class WindowsConsole
{
    private const uint AttachParentProcess = 0xFFFFFFFF;
    private const uint GenericWrite = 0x40000000;
    private const uint FileShareWrite = 2;
    private const uint OpenExisting = 3;

    /// <summary>Writer for the caller's console or the redirected output; null if there is none.</summary>
    public static TextWriter? Open()
    {
        var utf8 = new UTF8Encoding(false);
        if (Console.IsOutputRedirected)
            return new StreamWriter(Console.OpenStandardOutput(), utf8) { AutoFlush = true };

        if (!AttachConsole(AttachParentProcess)) return null;
        SafeFileHandle handle = CreateFile("CONOUT$", GenericWrite, FileShareWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (handle.IsInvalid) return null;
        return new StreamWriter(new FileStream(handle, FileAccess.Write), utf8) { AutoFlush = true };
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachConsole(uint processId);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFile(string fileName, uint access, uint share, IntPtr security, uint disposition,
                                                     uint flags, IntPtr template);
}

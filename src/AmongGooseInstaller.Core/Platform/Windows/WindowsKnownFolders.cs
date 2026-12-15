using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace AmongGooseInstaller.Core.Platform.Windows;

/// <summary>Known folders via SHGetKnownFolderPath (also redirected folders, e.g. Desktop in OneDrive).</summary>
[SupportedOSPlatform("windows")]
public static partial class WindowsKnownFolders
{
    private static readonly Guid DesktopId = new("B4BFCC3A-DB2C-424C-B029-7FE99A87C641");
    private static readonly Guid ProgramsId = new("A77F5D77-2E2B-44C3-A6A2-ABA601054A51");
    private static readonly Guid DownloadsId = new("374DE290-123F-4565-9164-39C4925E467B");
    private static readonly Guid LocalAppDataId = new("F1B32785-6FBA-4FCF-9D55-7B8E7F157091");

    public static string? Desktop => Get(DesktopId);
    public static string? Programs => Get(ProgramsId);
    public static string? Downloads => Get(DownloadsId);
    public static string? LocalAppData => Get(LocalAppDataId);

    /// <summary>Path of the folder or null if Windows does not provide it.</summary>
    public static string? Get(Guid folderId)
    {
        nint path = 0;
        try
        {
            return SHGetKnownFolderPath(folderId, 0, 0, out path) == 0 ? Marshal.PtrToStringUni(path) : null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
        finally
        {
            if (path != 0) Marshal.FreeCoTaskMem(path);
        }
    }

    [LibraryImport("shell32.dll")]
    private static partial int SHGetKnownFolderPath(in Guid folderId, uint flags, nint token, out nint path);
}

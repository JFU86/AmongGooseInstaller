namespace AmongGooseInstaller.Core.Net;

/// <summary>
/// Google Drive only holds the files that are large or permanently linked: the mod ZIPs and the launcher EXE.
/// The IDs of the ZIPs are in <c>mods.json</c>, that of the EXE in <c>launcher.json</c> and
/// in <c>publishing\drive-ids.txt</c>. The two text files come from GitHub, see <see cref="FeedSource"/>.
/// </summary>
public static class DriveSource
{
    /// <summary>
    /// Base address of the download without sign-in. <c>confirm=t</c> skips the warning page for files over 100 MB
    /// (not officially documented; if Google returns an HTML page instead, it counts as "does not hand out
    /// the file"). For tests and the self-test it can be redirected through <see cref="FileDownload"/>.
    /// </summary>
    public const string DownloadBase = "https://drive.usercontent.google.com/download";

    /// <summary>The Drive ID of the launcher for this system from <c>publishing\drive-ids.txt</c> (for <c>--check-sources</c>).</summary>
    public static IReadOnlyList<(string Name, string Id)> AllIds() =>
        OperatingSystem.IsWindows() ? [("AmongUsModInstaller.exe", DriveIds.LauncherExe)]
        : DriveIds.LauncherLinux.Length > 0 ? [("AmongUsModInstaller", DriveIds.LauncherLinux)]
        : [];
}

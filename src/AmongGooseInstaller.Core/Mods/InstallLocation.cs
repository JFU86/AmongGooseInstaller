using System.Text;
using AmongGooseInstaller.Core.Data;
using AmongGooseInstaller.Core.Platform;
using AmongGooseInstaller.Core.Steam;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.Core.Mods;

/// <summary>
/// Storage location for mods chosen by the player: remember the last chosen location, check a location and
/// determine the free space. Without its own choice, steamapps\common of the Steam library applies.
/// </summary>
public sealed class InstallLocation(LauncherData data, IPlatformPaths paths, SteamLibrary steam)
{
    /// <summary>Rough size of a mod when there is no copy yet (1.5 GB).</summary>
    public const long DefaultModSize = 1610612736L;

    /// <summary>The mod's folder must not get longer than this, otherwise files in BepInEx exceed 260 characters.</summary>
    private const int MaxModFolderLength = 200;

    /// <summary>Longest name of a single folder (NTFS).</summary>
    private const int MaxSegmentLength = 255;

    /// <summary>Longest path Windows accepts with long paths.</summary>
    private const int MaxPathLength = 32766;

    private static string NotAFolder => Strings.InstallLocation_NotAFolder;

    private static readonly UTF8Encoding NoBom = new(false);

    private string RememberedPath => data.PathFor("mod-location.txt");

    /// <summary>Last chosen own location or null (then the Steam folder applies).</summary>
    public string? Remembered
    {
        get
        {
            try
            {
                string file = RememberedPath;
                if (!File.Exists(file)) return null;
                string path = File.ReadAllText(file, Encoding.UTF8).Trim();
                return path.Length == 0 ? null : path;
            }
            catch { return null; }
        }
        set
        {
            try
            {
                string file = RememberedPath;
                if (string.IsNullOrWhiteSpace(value)) { if (File.Exists(file)) File.Delete(file); }
                else File.WriteAllText(file, value, NoBom);
            }
            catch
            {
                // only a preselection - ignore write errors silently
            }
        }
    }

    /// <summary>Same folder? (case and trailing separator do not matter)</summary>
    public bool Same(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
        try
        {
            if (!IsValidPath(a) || !IsValidPath(b)) return false;
            return string.Equals(Normalize(a), Normalize(b), paths.PathComparison);
        }
        catch { return false; }
    }

    /// <summary>Free space on the drive of the location in bytes, -1 if unknown.</summary>
    public static long FreeBytes(string root)
    {
        try { return DriveOf(Path.GetFullPath(root)).AvailableFreeSpace; }
        catch { return -1; }
    }

    /// <summary>
    /// Checks whether mods may be installed in <paramref name="root"/>. Returns the reason
    /// for the user or null if the location is fine. <paramref name="modFolder"/> is the
    /// folder name of the mod (for the length check), <paramref name="originalExe"/> the Among Us.exe of the original.
    /// </summary>
    public string? Check(string? root, string? modFolder, string? originalExe)
    {
        string full;
        try
        {
            if (string.IsNullOrWhiteSpace(root) || !Path.IsPathRooted(root)) return NotAFolder;
            // GetFullPath does not throw for invalid characters and names that are too long, so check them first
            if (!IsValidPath(root)) return NotAFolder;
            full = Normalize(root);
            if (!IsValidPath(full)) return NotAFolder;
        }
        catch { return NotAFolder; }

        if (full.StartsWith(@"\\", StringComparison.Ordinal))
            return Strings.InstallLocation_NotLocal;
        try
        {
            var drive = DriveOf(full);
            if (drive.DriveType == DriveType.Network) return Strings.InstallLocation_DriveNotLocal;
            if (drive.DriveType == DriveType.CDRom) return Strings.InstallLocation_DriveReadOnly;
            if (!drive.IsReady) return string.Format(Strings.InstallLocation_DriveNotReady, drive.Name.TrimEnd(Path.DirectorySeparatorChar));
        }
        catch { }

        if (string.Equals(full, Path.GetPathRoot(full), paths.PathComparison))
            return Strings.InstallLocation_WholeDrive;
        if (IsInside(full, paths.WindowsDirectory))
            return Strings.InstallLocation_WindowsFolder;
        if (paths.ProgramFilesDirectories.Any(dir => IsInside(full, dir)) && !steam.IsInSteamLibrary(full))
            return Strings.InstallLocation_ProgramFiles;
        if (originalExe != null && IsInside(full, Path.GetDirectoryName(originalExe)))
            return Strings.InstallLocation_OriginalGame;
        if (InsideGameFolder(full))
            return Strings.InstallLocation_InsideGame;
        if (IsInside(full, paths.InstallDirectory) || IsInside(full, data.Directory))
            return Strings.InstallLocation_Launcher;
        if (!string.IsNullOrEmpty(modFolder) && Path.Combine(full, modFolder).Length > MaxModFolderLength)
            return Strings.InstallLocation_TooDeep;
        if (!CanWrite(full))
            return Strings.InstallLocation_NotWritable;
        return null;
    }

    /// <summary>
    /// Rejected paths: <c>"&lt;&gt;|</c> and control characters
    /// everywhere, <c>*?:</c> after the root, a name over 255 characters, a path from 32,767 characters.
    /// </summary>
    internal static bool IsValidPath(string path)
    {
        if (path.Length > MaxPathLength) return false;
        foreach (char c in path)
            if (c < 32 || c is '"' or '<' or '>' or '|') return false;
        string root = RootOf(path);
        string rest = path[root.Length..];
        if (rest.IndexOfAny(['*', '?', ':']) >= 0) return false;
        foreach (string segment in rest.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
            if (segment.Length > MaxSegmentLength) return false;
        return true;
    }

    /// <summary>Root like <c>Path.GetPathRoot</c>, without throwing.</summary>
    private static string RootOf(string path)
    {
        try { return Path.GetPathRoot(path) ?? ""; }
        catch (ArgumentException) { return ""; }
    }

    /// <summary>Drive of a full path. On Linux every folder can be its own mount, so the nearest existing one counts.</summary>
    private static DriveInfo DriveOf(string full)
    {
        if (OperatingSystem.IsWindows()) return new DriveInfo(Path.GetPathRoot(full)!);
        var dir = new DirectoryInfo(full);
        while (!dir.Exists && dir.Parent != null) dir = dir.Parent;
        return new DriveInfo(dir.FullName);
    }

    /// <summary>Full path without a trailing separator, except for a drive root ("D:\").</summary>
    private static string Normalize(string path)
    {
        string full = Path.GetFullPath(path);
        return full.Length > 3 ? full.TrimEnd(Path.DirectorySeparatorChar) : full;
    }

    /// <summary>Is <paramref name="path"/> equal to <paramref name="dir"/> or below it?</summary>
    private bool IsInside(string path, string? dir)
    {
        if (string.IsNullOrWhiteSpace(dir)) return false;
        try
        {
            string d = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar);
            return string.Equals(path, d, paths.PathComparison)
                || path.StartsWith(d + Path.DirectorySeparatorChar, paths.PathComparison);
        }
        catch { return false; }
    }

    /// <summary>Does the folder itself or one of its parent folders lie directly next to an Among Us.exe (game or mod folder)?</summary>
    private static bool InsideGameFolder(string path)
    {
        try
        {
            for (var dir = new DirectoryInfo(path); dir != null; dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "Among Us.exe"))) return true;
        }
        catch { }
        return false;
    }

    /// <summary>
    /// Probe: create a file and delete it again - in the folder itself or, as long as it does not exist yet,
    /// in the nearest existing parent folder (the check does not create folders).
    /// </summary>
    private static bool CanWrite(string dir)
    {
        try
        {
            var existing = new DirectoryInfo(dir);
            while (existing != null && !existing.Exists) existing = existing.Parent;
            if (existing == null) return false;
            string probe = Path.Combine(existing.FullName, ".amongus-launcher-probe-" + Guid.NewGuid().ToString("N")[..8]);
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch { return false; }
    }
}

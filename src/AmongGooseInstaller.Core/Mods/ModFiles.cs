using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;

namespace AmongGooseInstaller.Core.Mods;

/// <summary>File work when installing: unpack, resolve parent folder, copy, find game file, delete.</summary>
public static partial class ModFiles
{
    static ModFiles()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    /// <summary>
    /// Character set for names in ZIP entries without a UTF-8 flag: the ANSI code page of the system (an "Ä"
    /// written in code page 1252 arrives intact). .NET would otherwise take UTF-8. Entries with a UTF-8 flag are still
    /// read as UTF-8 by .NET.
    /// </summary>
    public static Encoding LegacyEntryNameEncoding
    {
        get
        {
            int codePage = OperatingSystem.IsWindows() ? (int)GetACP() : 437;
            try { return Encoding.GetEncoding(codePage); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException) { return Encoding.GetEncoding(437); }
        }
    }

    /// <summary>
    /// Unpack ZIP (built-in means - System.IO.Compression), names without a UTF-8 flag in <see cref="LegacyEntryNameEncoding"/>. On Windows
    /// .NET replaces characters invalid in entry names (<c>&lt; &gt; : " | ? *</c>, control characters) with "_"
    /// instead of aborting the installation; elsewhere <see cref="ExtractWithWindowsNames"/> does the same.
    /// </summary>
    public static void ExtractZip(string zipPath, string targetDir)
    {
        if (OperatingSystem.IsWindows()) ZipFile.ExtractToDirectory(zipPath, targetDir, LegacyEntryNameEncoding);
        else ExtractWithWindowsNames(zipPath, targetDir);
    }

    /// <summary>
    /// For Linux: the game runs under Proton and expects the names Windows would give. "\" separates folders
    /// (some Windows tools write it into archives), forbidden characters become "_". Entries outside the target folder are refused.
    /// </summary>
    internal static void ExtractWithWindowsNames(string zipPath, string targetDir)
    {
        string root = Path.GetFullPath(targetDir);
        Directory.CreateDirectory(root);
        using var archive = ZipFile.Open(zipPath, ZipArchiveMode.Read, LegacyEntryNameEncoding);
        foreach (var entry in archive.Entries)
        {
            string name = entry.FullName.Replace('\\', '/');
            string[] parts = [.. name.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(WindowsName)];
            if (parts.Contains("..")) throw new IOException("ZIP entry outside the target folder: " + entry.FullName);
            string path = Path.Combine([root, .. parts]);
            if (name.EndsWith('/') || parts.Length == 0)
            {
                Directory.CreateDirectory(path);
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            entry.ExtractToFile(path, overwrite: false);
        }
    }

    private static string WindowsName(string name) =>
        string.Concat(name.Select(c => ModVersion.InvalidFileNameChars.Contains(c) ? '_' : c));

    /// <summary>
    /// If the archive contains only a single folder at the top (and no files) and the
    /// Among Us.exe lies in it, that is a parent folder like "Among Us The Other Roles GMIA" - then
    /// its content is copied so that no duplicate subfolder arises in the target folder.
    /// Folders in which the game exe does not lie (e.g. only "BepInEx") are left untouched.
    /// </summary>
    public static DirectoryInfo UnwrapSingleFolder(string extractDir)
    {
        var root = new DirectoryInfo(extractDir);
        var dir = root;
        while (!File.Exists(Path.Combine(dir.FullName, "Among Us.exe")))
        {
            var subs = dir.GetDirectories();
            if (dir.GetFiles().Length != 0 || subs.Length != 1)
                return root;
            dir = subs[0];
        }
        return dir;
    }

    public static void CopyAll(DirectoryInfo source, DirectoryInfo target)
    {
        foreach (var file in source.GetFiles())
            file.CopyTo(Path.Combine(target.FullName, file.Name), overwrite: true);
        foreach (var subDir in source.GetDirectories())
            CopyAll(subDir, target.CreateSubdirectory(subDir.Name));
    }

    /// <summary>
    /// Looks for Among Us.exe: first directly in the target folder, otherwise in subfolders
    /// (some ZIP archives contain a parent folder, e.g. "Among Us The Other Roles GMIA").
    /// With several hits the one with the shortest path wins.
    /// </summary>
    public static string? TryFindGameExe(string installPath)
    {
        string direct = Path.Combine(installPath, "Among Us.exe");
        if (File.Exists(direct)) return direct;

        string? best = null;
        foreach (string f in Directory.EnumerateFiles(installPath, "Among Us.exe", SearchOption.AllDirectories))
            if (best == null || f.Length < best.Length) best = f;
        return best;
    }

    /// <summary>Deletes a folder including read-only files; true if it is gone afterwards.</summary>
    public static bool DeleteTree(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return true;
            foreach (string f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                try { File.SetAttributes(f, FileAttributes.Normal); } catch { }
            }
            Directory.Delete(dir, true);
            return true;
        }
        catch { return !Directory.Exists(dir); }
    }

    /// <summary>Total size of all files in the folder in bytes (for the confirmation dialog).</summary>
    public static long GetSize(string dir)
    {
        long total = 0;
        try
        {
            foreach (string f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                try { total += new FileInfo(f).Length; } catch { }
            }
        }
        catch { }
        return total;
    }

    [LibraryImport("kernel32.dll")]
    private static partial uint GetACP();
}

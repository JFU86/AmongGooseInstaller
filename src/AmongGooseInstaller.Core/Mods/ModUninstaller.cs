using AmongGooseInstaller.Core.Data;
using AmongGooseInstaller.Core.Platform;
using AmongGooseInstaller.Core.Steam;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.Core.Mods;

/// <summary>
/// Removes an installed mod: the mod folder under steamapps\common (permanently, not into the
/// recycle bin), the desktop shortcut and the entry in installed.json.
/// The original Among Us, saved games and the profile file stay untouched.
/// </summary>
public sealed class ModUninstaller(SteamLibrary steam, InstallState state, IShortcuts shortcuts, IPlatformPaths paths)
{
    public string ShortcutPath(string folderName) => Path.Combine(paths.DesktopDirectory, folderName + paths.ShortcutExtension);

    /// <summary>Total size of all files in the folder in bytes (for the confirmation dialog).</summary>
    public static long GetSize(string dir) => ModFiles.GetSize(dir);

    public void Uninstall(string folderName, IProgress<(int percent, string status)>? progress)
    {
        string dir = steam.FindModFolder(folderName)
                     ?? throw new PlainException(Strings.ModUninstaller_NotFound, folderName);

        // ── Delete files ──
        progress?.Report((2, Strings.ModUninstaller_Removing));
        var files = new List<string>(Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories));
        int failed = 0;
        string? firstFailed = null;
        int lastPercent = -1;

        for (int i = 0; i < files.Count; i++)
        {
            try
            {
                File.SetAttributes(files[i], FileAttributes.Normal);
                File.Delete(files[i]);
            }
            catch
            {
                failed++;
                firstFailed ??= files[i];
            }

            int percent = 5 + (int)(i * 90L / Math.Max(1, files.Count));
            if (percent != lastPercent)
            {
                lastPercent = percent;
                progress?.Report((percent, Strings.ModUninstaller_Removing));
            }
        }

        // ── Remove empty folders ──
        try { Directory.Delete(dir, true); }
        catch
        {
            if (failed == 0 && Directory.Exists(dir)) failed = 1;
            firstFailed ??= dir;
        }

        if (failed > 0 || Directory.Exists(dir))
            throw new PlainException(
                Strings.ModUninstaller_InUse,
                string.Format(Strings.ModUninstaller_InUse_Details, firstFailed));

        // ── Shortcut and state ──
        progress?.Report((97, Strings.ModInstaller_AlmostDone));
        RemoveShortcut(folderName);
        state.Remove(folderName);
        progress?.Report((100, Strings.ModUninstaller_Done));
    }

    /// <summary>
    /// Deletes the mod's desktop shortcut, but only if it comes from the launcher (--launch).
    /// true if a shortcut was deleted.
    /// </summary>
    public bool RemoveShortcut(string folderName)
    {
        try
        {
            string lnk = ShortcutPath(folderName);
            if (!File.Exists(lnk)) return false;
            string args = shortcuts.Read(lnk).Arguments;
            if (args.Contains("--launch", StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(lnk);
                return true;
            }
            return false;
        }
        catch { return false; /* the shortcut is only a nicety */ }
    }

    /// <summary>Size for display, e.g. "1,4 GB" or "350 MB".</summary>
    public static string FormatSize(long bytes) => PlayerFormat.ModSize(bytes);
}

using System.Diagnostics;
using System.Globalization;
using AmongGooseInstaller.Core.Data;
using AmongGooseInstaller.Core.Platform;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.Core.Launcher;

/// <summary>
/// Set up in a fixed place so that the launcher can be found again after the download:
/// %LOCALAPPDATA%\Programs\AmongUsModLauncher, shortcuts in the Start menu and on the desktop, and an
/// entry under Windows Settings → Apps (also used for uninstalling). All only for the signed-in
/// user, without admin rights. Mods, settings and profiles stay where they are.
/// </summary>
public sealed class LauncherSetup(PlatformServices platform, LauncherData data, LauncherUpdate update)
{
    public const string AppName = "Among Goose Mod Launcher";
    /// <summary>Name used by earlier launcher versions before the rename: shortcuts with this name are also removed when setting up and uninstalling.</summary>
    public const string LegacyAppName = "Among Us Mod Launcher";
    public const string Publisher = "Ayur";
    public const string AfterSetupArgument = "--after-setup";
    public const string UninstallArgument = "--uninstall";
    public const string CleanupArgument = "--cleanup-install";

    private const int MaxDeclines = 3;   // how often the launcher asks; after that only a notice

    private IPlatformPaths Paths => platform.Paths;

    /// <summary>For tests: waiting times (process end 15 s / 30 s, delete attempts 250 ms / 500 ms).</summary>
    internal TimeSpan OldCopyWait { get; set; } = TimeSpan.FromSeconds(15);
    internal TimeSpan OldCopyRetry { get; set; } = TimeSpan.FromMilliseconds(250);
    internal TimeSpan CleanupWait { get; set; } = TimeSpan.FromSeconds(30);
    internal TimeSpan CleanupRetry { get; set; } = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// Delete attempts for <c>&lt;data&gt;\native\</c> when uninstalling (<see cref="CleanupRetry"/> pause each). Fewer
    /// than for the install folder: if a still running downloaded copy holds its DLLs, it stays that way anyway.
    /// </summary>
    internal int NativeCleanupAttempts { get; set; } = 10;

    public string InstallDir => Paths.InstallDirectory;

    public string InstalledExe => Path.Combine(InstallDir, Paths.ExecutableName);

    public string CurrentExe => Paths.ExecutablePath;

    private string StartMenuLink => Path.Combine(Paths.StartMenuDirectory, AppName + Paths.ShortcutExtension);

    private string DesktopLink => Path.Combine(Paths.DesktopDirectory, AppName + Paths.ShortcutExtension);

    private string LegacyStartMenuLink => Path.Combine(Paths.StartMenuDirectory, LegacyAppName + Paths.ShortcutExtension);

    private string LegacyDesktopLink => Path.Combine(Paths.DesktopDirectory, LegacyAppName + Paths.ShortcutExtension);

    // ── State ─────────────────────────────────────────────────────────────

    /// <summary>Is the set-up launcher running (from the fixed place)?</summary>
    public bool IsInstalledCopy => SamePath(CurrentExe, InstalledExe);

    public bool InstalledExists => File.Exists(InstalledExe);

    /// <summary>Is there an icon of the launcher on the desktop?</summary>
    public bool HasDesktopLink => File.Exists(DesktopLink) || File.Exists(LegacyDesktopLink);

    /// <summary>Is there the entry under Windows → Apps?</summary>
    public bool IsRegistered => platform.Registration.IsRegistered;

    /// <summary>Version of the set-up launcher or null.</summary>
    public Version? InstalledVersion
    {
        get
        {
            try
            {
                string? text = FileVersionInfo.GetVersionInfo(InstalledExe).FileVersion;
                // A Linux program file carries no version resource, there the entry names the version
                if (!OperatingSystem.IsWindows()) text = platform.Registration.Read()?.GetValueOrDefault("DisplayVersion");
                if (!Version.TryParse(text, out var v)) return null;
                return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
            }
            catch { return null; }
        }
    }

    /// <summary>
    /// Is this file newer than the set-up launcher? Then it runs next to it in order to replace it.
    /// </summary>
    public bool IsNewerThanInstalled()
    {
        try
        {
            if (IsInstalledCopy || !InstalledExists) return false;
            if (SamePath(CurrentExe, update.UpdatePath)) return false;
            Version? installed = InstalledVersion;
            return installed != null && update.Current > installed;
        }
        catch { return false; }
    }

    // ── Not now ───────────────────────────────────────────────────────────

    private string DeclinePath => data.PathFor("setup-declined.txt");

    public int Declines
    {
        get
        {
            try
            {
                string path = DeclinePath;
                return File.Exists(path) && int.TryParse(File.ReadAllText(path).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : 0;
            }
            catch { return 0; }
        }
    }

    /// <summary>Should it still ask? After three times "Nicht jetzt" there is only the notice.</summary>
    public bool ShouldAsk => Declines < MaxDeclines;

    public void Decline()
    {
        try { File.WriteAllText(DeclinePath, (Declines + 1).ToString(CultureInfo.InvariantCulture)); } catch { }
    }

    // ── Set up ────────────────────────────────────────────────────────────

    /// <summary>
    /// Puts the launcher in the fixed place and sets up shortcuts and the Apps entry. The file is
    /// first copied as .part and then renamed, so that a half exe never lies in the fixed place.
    /// Desktop shortcuts of mods that point to <paramref name="sourceExe"/> point to the fixed place afterwards.
    /// Without <paramref name="desktopLink"/> there is only the Start menu entry.
    /// </summary>
    public void Install(string sourceExe, bool desktopLink = true)
    {
        Directory.CreateDirectory(InstallDir);
        if (!SamePath(sourceExe, InstalledExe))
        {
            string part = InstalledExe + ".part";
            File.Copy(sourceExe, part, true);
            if (File.Exists(InstalledExe))
            {
                try { File.Delete(InstalledExe); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    File.Delete(part);
                    throw new PlainException(Strings.Setup_OtherWindowOpen,
                                             InstallDir, ex);
                }
            }
            File.Move(part, InstalledExe);
        }

        // Replace old shortcuts (earlier name): a desktop icon from before stays as a new one.
        bool hadLegacyDesktop = File.Exists(LegacyDesktopLink);
        TryDelete(LegacyStartMenuLink);
        TryDelete(LegacyDesktopLink);
        CreateShortcut(StartMenuLink, InstalledExe, "", AppName);
        if (desktopLink || hadLegacyDesktop) CreateShortcut(DesktopLink, InstalledExe, "", AppName);
        WriteUninstallEntry();
        RepointModShortcuts(sourceExe);
    }

    /// <summary>Create or remove the icon of the set-up launcher on the desktop.</summary>
    public void SetDesktopLink(bool on)
    {
        if (on) CreateShortcut(DesktopLink, InstalledExe, "", AppName);
        else
        {
            if (File.Exists(DesktopLink)) File.Delete(DesktopLink);
            if (File.Exists(LegacyDesktopLink)) File.Delete(LegacyDesktopLink);
        }
    }

    /// <summary>For tests: date in the Apps entry (local).</summary>
    internal Func<DateTime> Now { get; set; } = () => DateTime.Now;

    /// <summary>The ten values of the Apps entry (the same as earlier launcher versions wrote).</summary>
    public AppRegistrationEntry UninstallEntry()
    {
        long kb = File.Exists(InstalledExe) ? new FileInfo(InstalledExe).Length / 1024 : 0;
        return new AppRegistrationEntry(
            DisplayName: AppName,
            DisplayVersion: update.CurrentText,
            Publisher: Publisher,
            DisplayIcon: InstalledExe + ",0",
            InstallLocation: InstallDir,
            UninstallString: $"\"{InstalledExe}\" {UninstallArgument}",
            InstallDate: Now().ToString("yyyyMMdd", CultureInfo.InvariantCulture),
            EstimatedSizeKb: (int)Math.Max(1, kb));
    }

    /// <summary>Writes the entry under Windows → Apps (also to refresh version and size).</summary>
    public void WriteUninstallEntry() => platform.Registration.Write(UninstallEntry());

    /// <summary>Switch desktop shortcuts of mods that point to the old exe to the fixed place.</summary>
    private void RepointModShortcuts(string oldExe)
    {
        if (SamePath(oldExe, InstalledExe)) return;
        // Retarget loads the shortcut, keeps arguments, icon and description and sets the working directory
        // explicitly to the target
        ForEachLauncherShortcut(oldExe, lnk => platform.Shortcuts.Retarget(lnk, InstalledExe, InstallDir));
    }

    // ── After setting up: old file ────────────────────────────────────────

    /// <summary>
    /// Deletes the old file that was used for setting up, but only if it lies in the Downloads folder,
    /// is exactly the same as the set-up one (SHA-256) and its process has ended.
    /// true if it was deleted.
    /// </summary>
    public bool TryDeleteOldCopy(string? oldExe, int oldPid)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(oldExe) || SamePath(oldExe, InstalledExe) || !File.Exists(oldExe)) return false;
            if (!IsInDownloads(oldExe)) return false;

            if (!platform.SelfReplace.WaitForExit(oldPid, OldCopyWait)) return false;

            if (!string.Equals(LauncherUpdate.Sha256Of(oldExe), LauncherUpdate.Sha256Of(InstalledExe), StringComparison.OrdinalIgnoreCase))
                return false;

            for (int i = 0; i < 20; i++)
            {
                try { File.Delete(oldExe); return true; }
                catch (IOException) { Thread.Sleep(OldCopyRetry); }
                catch (UnauthorizedAccessException) { return false; }
            }
            return false;
        }
        catch { return false; }
    }

    private bool IsInDownloads(string path)
    {
        string? downloads = Paths.DownloadsDirectory;
        if (downloads == null) return false;
        string full = Path.GetFullPath(path);
        string root = Path.GetFullPath(downloads).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return full.StartsWith(root, Paths.PathComparison);
    }

    // ── Newer copy ────────────────────────────────────────────────────────

    /// <summary>Is the set-up launcher running? Then it is closed before updating.</summary>
    public IReadOnlyList<int> RunningInstalled() => platform.SelfReplace.FindRunning(InstalledExe);

    /// <summary>Asks the set-up launcher to close and waits up to 10 seconds.</summary>
    public bool CloseRunningInstalled()
    {
        foreach (int pid in RunningInstalled())
            if (!platform.SelfReplace.CloseAndWait(pid, TimeSpan.FromSeconds(10))) return false;
        return true;
    }

    // ── Uninstall ─────────────────────────────────────────────────────────

    /// <summary>
    /// Removes shortcuts (Start menu, desktop and those of the mods) and the Apps entry and afterwards deletes
    /// the folder in the fixed place via a copy in the TEMP folder (a running exe cannot delete itself).
    /// This does not touch mods, installed.json and profiles.
    /// </summary>
    public void RemoveLauncher()
    {
        TryDelete(StartMenuLink);
        TryDelete(DesktopLink);
        TryDelete(LegacyStartMenuLink);
        TryDelete(LegacyDesktopLink);
        ForEachLauncherShortcut(InstalledExe, TryDelete);
        platform.Registration.Delete();

        if (!Directory.Exists(InstallDir)) return;
        string helper = Path.Combine(Paths.TempDirectory, "AmongUsModLauncher-cleanup-" + Guid.NewGuid().ToString("N")[..8] + ".exe");
        File.Copy(CurrentExe, helper, true);
        platform.SelfReplace.Start(helper,
            $"{CleanupArgument} \"{InstallDir}\" {platform.SelfReplace.CurrentProcessId.ToString(CultureInfo.InvariantCulture)}",
            Paths.TempDirectory);
    }

    /// <summary>
    /// Runs in the TEMP copy: waits for the launcher to end, deletes the fixed folder (only exactly that one)
    /// and has cmd remove its own file afterwards.
    /// </summary>
    public void RunCleanup(string dir, string pid)
    {
        try
        {
            if (int.TryParse(pid, out int id)) platform.SelfReplace.WaitForExit(id, CleanupWait);
            if (SamePath(dir, InstallDir))
            {
                for (int i = 0; i < 40 && Directory.Exists(dir); i++)
                {
                    try { Directory.Delete(dir, true); }
                    catch { Thread.Sleep(CleanupRetry); }
                }
                // 2.0: the unpacked native libraries belong to the program, not to the data
                DeleteNativeFolder();
            }
        }
        catch { }
        finally
        {
            try { platform.SelfReplace.DeleteSelfLater(CurrentExe); }
            catch { }
        }
    }

    /// <summary>Folder of the unpacked native libraries (<c>&lt;data&gt;\native</c>).</summary>
    public string NativeDirectory => Path.Combine(data.Directory, Startup.NativeLoader.NativeFolder);

    /// <summary>
    /// Deletes <see cref="NativeDirectory"/> after the uninstall. Only exactly this folder: it must lie directly
    /// in the data folder and be named <c>native</c>, and the data folder must not be a drive. A still running
    /// copy of the launcher holds its DLLs; then wait a few times and leave it (the next launcher cleans up
    /// old folders itself). true if the folder is gone afterwards.
    /// </summary>
    public bool DeleteNativeFolder()
    {
        try
        {
            string native = NativeDirectory;
            string dataDir = data.Directory;
            if (!Mods.InstallLocation.IsValidPath(native) || !Mods.InstallLocation.IsValidPath(dataDir)) return false;
            string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(native));
            string fullData = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataDir));
            string? root = Path.GetPathRoot(Path.GetFullPath(dataDir));
            if (string.IsNullOrEmpty(root) || string.Equals(fullData, Path.TrimEndingDirectorySeparator(root), Paths.PathComparison))
                return false;
            if (!SamePath(Path.GetDirectoryName(full), fullData)
                || !string.Equals(Path.GetFileName(full), Startup.NativeLoader.NativeFolder, Paths.PathComparison)) return false;

            for (int i = 0; i < NativeCleanupAttempts && Directory.Exists(full); i++)
            {
                try { Directory.Delete(full, true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Thread.Sleep(CleanupRetry); }
            }
            return !Directory.Exists(full);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    // ── Helpers ───────────────────────────────────────────────────────────

    /// <summary>Calls <paramref name="action"/> for every desktop shortcut with --launch that points to <paramref name="exe"/>.</summary>
    private void ForEachLauncherShortcut(string exe, Action<string> action)
    {
        string desktop = Paths.DesktopDirectory;
        if (!Directory.Exists(desktop)) return;
        foreach (string lnk in Directory.GetFiles(desktop, "*" + Paths.ShortcutExtension))
        {
            try
            {
                ShortcutInfo shortcut = platform.Shortcuts.Read(lnk);
                if (SamePath(shortcut.Target, exe)
                    && shortcut.Arguments.Contains("--launch", StringComparison.OrdinalIgnoreCase))
                    action(lnk);
            }
            catch { /* skip a single shortcut */ }
        }
    }

    private void CreateShortcut(string linkPath, string target, string args, string description)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(linkPath)!);
        platform.Shortcuts.Create(linkPath, new ShortcutInfo(
            Target: target,
            Arguments: args,
            WorkingDirectory: Path.GetDirectoryName(target)!,
            Description: description,
            IconPath: target,
            IconIndex: 0));
    }

    private static void TryDelete(string? path)
    {
        try { if (path != null && File.Exists(path)) File.Delete(path); } catch { }
    }

    public bool SamePath(string? a, string? b)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
            // Invalid paths never count as the same path
            if (!Mods.InstallLocation.IsValidPath(a) || !Mods.InstallLocation.IsValidPath(b)) return false;
            return string.Equals(Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar),
                                 Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar), Paths.PathComparison);
        }
        catch { return false; }
    }
}

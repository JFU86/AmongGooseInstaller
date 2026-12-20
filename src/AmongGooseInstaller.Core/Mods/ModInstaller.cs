using AmongGooseInstaller.Core.Data;
using AmongGooseInstaller.Core.Launcher;
using AmongGooseInstaller.Core.Net;
using AmongGooseInstaller.Core.Platform;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.Core.Mods;

/// <summary>Installing, reinstalling and replacing a mod version.</summary>
public sealed class ModInstaller
{
    private readonly LauncherCore _core;
    private readonly ModVersion _version;
    private readonly IProgress<(int percent, string status)>? _progress;
    private readonly bool _createShortcut;
    private readonly string _folder;           // target folder: without a number (first copy) or with a number (additional copy)
    private readonly string? _root;            // location chosen by the player for a new copy, null = Steam folder or previous location
    private readonly CancellationToken _cancel; // only takes effect until before copying into the mod folder
    private readonly WorkCancel? _work;        // point of no return (null: not cancellable)

    /// <summary>
    /// Up to this progress (download, unpack) cancelling is possible without anything changing in the mods.
    /// From 75 % the mod folder is touched; then the process runs to the end so that no half mod arises.
    /// </summary>
    public const int CancelUntilPercent = 70;

    /// <summary>Separates, in progress messages, the text for players from technical details (path).</summary>
    public const char DetailsMark = '\u0002';

    private static string AlmostDone => Strings.ModInstaller_AlmostDone;

    public ModInstaller(LauncherCore core, ModVersion version,
                        IProgress<(int percent, string status)>? progress,
                        bool createShortcut = true, string? folder = null, string? root = null,
                        WorkCancel? cancel = null)
    {
        _core = core;
        _work = cancel;
        _cancel = cancel?.Token ?? default;
        _version = version;
        _progress = progress;
        _createShortcut = createShortcut;
        _folder = string.IsNullOrWhiteSpace(folder) ? version.FolderName : folder;
        _root = string.IsNullOrWhiteSpace(root) ? null : root;
    }

    /// <summary>From here the mod folder is changed; a cancel before ends here, one after has no effect anymore.</summary>
    private void PointOfNoReturn()
    {
        _work?.Commit();
        _cancel.ThrowIfCancellationRequested();
    }

    /// <summary>Folder name of an additional copy: name of the mod plus version number, e.g. "Among Us The Other Roles 4.8.0".</summary>
    public static string NumberedFolder(ModVersion version) => version.FolderName + " " + version.VersionLabel;

    private string NewTempDir() =>
        Path.Combine(_core.Paths.TempDirectory, "AmongUsModInstall_" + Guid.NewGuid().ToString("N"));

    /// <summary>
    /// Installs into a new or existing folder (existing files are overwritten).
    /// With <paramref name="configFrom"/> the mod settings (BepInEx\config) are then taken over from that copy.
    /// </summary>
    public void InstallMod(string? configFrom = null)
    {
        string tempDir = NewTempDir();
        string zipPath = Path.Combine(tempDir, "mod.zip");
        string extractDir = Path.Combine(tempDir, "extracted");
        string? installPath = null;

        try
        {
            Directory.CreateDirectory(tempDir);
            Directory.CreateDirectory(extractDir);

            // Step 1: determine the install path (creates the folder if necessary)
            _progress?.Report((5, Strings.ModInstaller_Preparing));
            installPath = _core.Steam.FindInstallPath(_folder, _root);

            // Step 2: download the ZIP
            _progress?.Report((10, string.Format(Strings.ModInstaller_Downloading, _version.Name)));
            DownloadFile(zipPath);

            // Step 3: unpack the ZIP (built-in means - System.IO.Compression)
            _progress?.Report((60, Installing));
            ModFiles.ExtractZip(zipPath, extractDir);
            // Last chance to cancel: nothing in the mod files has changed yet (a new folder
            // is at most created empty and is removed again on cancel)
            PointOfNoReturn();

            // Step 4: copy files into the target folder
            _progress?.Report((80, Installing));
            ModFiles.CopyAll(ModFiles.UnwrapSingleFolder(extractDir), new DirectoryInfo(installPath));

            // Additional copy: take over the mod settings of the existing version
            string? configDir = configFrom == null ? null : _core.Steam.FindModFolder(configFrom);
            if (configDir != null)
            {
                _progress?.Report((88, AlmostDone));
                RestoreConfig(configDir, installPath);
            }

            // Step 5: desktop shortcut (optional)
            if (_createShortcut)
            {
                _progress?.Report((92, AlmostDone));
                CreateDesktopShortcut(installPath, _folder);
            }

            // Step 6: save the installation state
            _progress?.Report((97, AlmostDone));
            _core.State.Save(_version, _folder, _root);

            _progress?.Report((100, string.Format(Strings.ModInstaller_Done_Installed, _version.Name) + DetailsMark + installPath));
        }
        catch (OperationCanceledException)
        {
            // Cancelled: remove the just created, still empty mod folder again
            try
            {
                if (installPath != null && Directory.Exists(installPath) && !Directory.EnumerateFileSystemEntries(installPath).Any())
                    Directory.Delete(installPath);
            }
            catch { }
            throw;
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    // ── Reinstall (repair) ────────────────────────────────────────────────

    /// <summary>
    /// Replaces the mod folder completely with fresh files from the ZIP. Unlike InstallMod,
    /// no old or surplus files remain. Only BepInEx\config is kept
    /// (the players' mod settings). Order chosen so that an error never leaves a half mod:
    /// first download and unpack, then rename the old folder (fails as long as
    /// the game holds files open), refill, and on errors bring the old folder back.
    /// The desktop shortcut stays unchanged.
    /// </summary>
    public void ReinstallMod()
    {
        string modDir = _core.Steam.FindModFolder(_folder)
                        ?? throw new PlainException(Strings.ModInstaller_NotFound, _folder);

        string tempDir = NewTempDir();
        string zipPath = Path.Combine(tempDir, "mod.zip");
        string extractDir = Path.Combine(tempDir, "extracted");
        string oldDir = modDir + ".alt-" + Guid.NewGuid().ToString("N")[..8];

        try
        {
            Directory.CreateDirectory(tempDir);
            Directory.CreateDirectory(extractDir);

            // Step 1+2: download and unpack - up to here nothing in the mod folder has changed
            _progress?.Report((10, string.Format(Strings.ModInstaller_Downloading, _version.Name)));
            DownloadFile(zipPath);
            _progress?.Report((60, Installing));
            ModFiles.ExtractZip(zipPath, extractDir);
            PointOfNoReturn();   // last chance: nothing in the mod folder has changed yet
            DirectoryInfo source = ModFiles.UnwrapSingleFolder(extractDir);
            if (ModFiles.TryFindGameExe(source.FullName) == null) throw Incomplete();

            // Step 3: set the old folder aside
            if (_core.Platform.Game.IsGameRunning()) throw StillRunning();
            _progress?.Report((75, Installing));
            try { Directory.Move(modDir, oldDir); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw InUse(modDir, ex);
            }

            // Step 4: refill, restore settings - on errors restore the old folder
            try
            {
                _progress?.Report((80, Installing));
                ModFiles.CopyAll(source, Directory.CreateDirectory(modDir));
                _progress?.Report((92, AlmostDone));
                RestoreConfig(oldDir, modDir);
            }
            catch (Exception ex)
            {
                throw RollBack(modDir, oldDir, ex);
            }

            // Step 5: save state, delete the old folder
            _progress?.Report((97, AlmostDone));
            _core.State.Save(_version, _folder);
            string? leftover = ModFiles.DeleteTree(oldDir) ? null : oldDir;

            _progress?.Report((100, string.Format(Strings.ModInstaller_Done_Reinstalled, _version.Name) + DetailsMark + modDir +
                (leftover == null ? "" : "\n" + string.Format(Strings.ModInstaller_Done_Leftover, leftover))));
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    // ── Replace with a new folder name ────────────────────────────────────

    /// <summary>
    /// Replaces an additional copy (folder with version number) with the new version and renames it
    /// in the process, e.g. "… 4.8.0" → "… 4.9.1". As when replacing the first copy, the files are overwritten,
    /// mod settings stay. First download and unpack, then rename; if copying fails,
    /// the folder gets its old name back. Desktop shortcut and installed.json move along.
    /// </summary>
    public void ReplaceRenamed(string oldFolder)
    {
        string oldDir = _core.Steam.FindModFolder(oldFolder)
                        ?? throw new PlainException(Strings.ModInstaller_NotFound, oldFolder);
        string newDir = Path.Combine(Path.GetDirectoryName(oldDir)!, _folder);
        if (Directory.Exists(newDir))
            throw new PlainException(Strings.ModInstaller_AlreadyExists,
                string.Format(Strings.ModInstaller_AlreadyExists_Details, newDir));

        string tempDir = NewTempDir();
        string zipPath = Path.Combine(tempDir, "mod.zip");
        string extractDir = Path.Combine(tempDir, "extracted");
        try
        {
            Directory.CreateDirectory(tempDir);
            Directory.CreateDirectory(extractDir);

            _progress?.Report((10, string.Format(Strings.ModInstaller_Downloading, _version.Name)));
            DownloadFile(zipPath);
            _progress?.Report((60, Installing));
            ModFiles.ExtractZip(zipPath, extractDir);
            PointOfNoReturn();   // last chance: nothing in the mod folder has changed yet
            DirectoryInfo source = ModFiles.UnwrapSingleFolder(extractDir);
            if (ModFiles.TryFindGameExe(source.FullName) == null) throw Incomplete();

            if (_core.Platform.Game.IsGameRunning()) throw StillRunning();
            _progress?.Report((75, Installing));
            try { Directory.Move(oldDir, newDir); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw InUse(oldDir, ex);
            }

            try
            {
                _progress?.Report((80, Installing));
                ModFiles.CopyAll(source, new DirectoryInfo(newDir));
            }
            catch (Exception ex)
            {
                bool back = false;
                try { Directory.Move(newDir, oldDir); back = true; } catch { }
                throw new PlainException(back
                    ? string.Format(Strings.ModInstaller_ReplaceCopyFailed_Back, PlainError.Advice(ex))
                    : Strings.ModInstaller_ReplaceCopyFailed_NotBack,
                    back ? string.Format(Strings.ModInstaller_ReplaceCopyFailed_Back_Details, oldDir)
                         : string.Format(Strings.ModInstaller_ReplaceCopyFailed_NotBack_Details, newDir), ex);
            }

            // Move shortcut and installation state along
            _progress?.Report((94, AlmostDone));
            InstalledMod? old = _core.State.Get(oldFolder);
            bool hadShortcut = _core.Uninstaller.RemoveShortcut(oldFolder);
            _core.State.Remove(oldFolder);
            _core.State.Save(_version, _folder, old?.Root);
            if (old != null && old.Selected) _core.State.Select(_version.FolderName, _folder);
            if (hadShortcut)
            {
                try { CreateDesktopShortcut(newDir, _folder); } catch { /* the shortcut is only a nicety */ }
            }

            _progress?.Report((100, string.Format(Strings.ModInstaller_Done_Replaced, _version.Name) + DetailsMark + newDir));
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    /// <summary>Copies BepInEx\config from the old folder to the new one; existing files of the old installation win.</summary>
    private static void RestoreConfig(string oldDir, string newDir)
    {
        string? oldExe = ModFiles.TryFindGameExe(oldDir);
        string? newExe = ModFiles.TryFindGameExe(newDir);
        if (oldExe == null || newExe == null) return;

        var oldConfig = new DirectoryInfo(Path.Combine(Path.GetDirectoryName(oldExe)!, "BepInEx", "config"));
        if (!oldConfig.Exists) return;
        ModFiles.CopyAll(oldConfig, Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(newExe)!, "BepInEx", "config")));
    }

    /// <summary>Brings the old folder back and returns the error for the user.</summary>
    private static PlainException RollBack(string modDir, string oldDir, Exception reason)
    {
        bool restored = ModFiles.DeleteTree(modDir);
        if (restored)
        {
            try { Directory.Move(oldDir, modDir); }
            catch { restored = false; }
        }
        return restored
            ? new PlainException(string.Format(Strings.ModInstaller_RollBack_Restored, PlainError.Advice(reason)), modDir, reason)
            : new PlainException(string.Format(Strings.ModInstaller_RollBack_NotRestored, PlainError.Report),
                                 string.Format(Strings.ModInstaller_RollBack_NotRestored_Details, oldDir), reason);
    }

    // ── Errors in everyday language ───────────────────────────────────────

    private string Installing => string.Format(Strings.ModInstaller_Installing, _version.Name);

    private static PlainException Incomplete() => new(
        string.Format(Strings.ModInstaller_Incomplete, PlainError.Report), Strings.ModInstaller_Incomplete_Details);

    private static PlainException StillRunning() => new(
        Strings.ModInstaller_StillRunning);

    private static PlainException InUse(string dir, Exception ex) => new(
        Strings.ModInstaller_InUse, dir, ex);

    // ── Download ──────────────────────────────────────────────────────────

    // The only source is Google Drive (field "drive" of mods.json); all three ways (install, reinstall,
    // replace) go through this place, so also the checksum.
    private void DownloadFile(string destination)
    {
        _core.Download.DownloadFile(_version.Drive, destination,
            p =>
            {
                int mapped = p.Percent < 0 ? 10 : 10 + (int)(p.Percent * 0.45);
                _progress?.Report((mapped, string.Format(Strings.ModInstaller_Downloading, _version.Name) + "\n" + p.Describe()));
            },
            _cancel);
        VerifyChecksum(destination);
    }

    /// <summary>
    /// Checks the ZIP against <c>sha256</c> of mods.json (case-insensitive). If it does not match, the
    /// ZIP is deleted and the process aborted; if <c>sha256</c> is missing, there is no check.
    /// </summary>
    private void VerifyChecksum(string zipPath)
    {
        if (string.IsNullOrWhiteSpace(_version.Sha256)) return;
        string actual = LauncherUpdate.Sha256Of(zipPath);
        if (string.Equals(actual, _version.Sha256.Trim(), StringComparison.OrdinalIgnoreCase)) return;
        try { File.Delete(zipPath); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        throw new PlainException(Strings.ModInstaller_Corrupt,
            string.Format(Strings.ModInstaller_Corrupt_Details, _version.Sha256.Trim().ToLowerInvariant(), actual));
    }

    // ── Desktop shortcut ──────────────────────────────────────────────────

    private static string FindGameExe(string installPath) =>
        ModFiles.TryFindGameExe(installPath)
        ?? throw new PlainException(string.Format(Strings.ModInstaller_ExeMissing, PlainError.Report),
                                    string.Format(Strings.ModInstaller_ExeMissing_Details, installPath));

    /// <summary>
    /// The shortcut starts the launcher in launcher mode for this mod (checks/starts Steam and then starts the
    /// game); the icon comes from the game. One own shortcut per mod on the desktop.
    /// </summary>
    private void CreateDesktopShortcut(string installPath, string modFolderName)
    {
        string exePath = FindGameExe(installPath);
        string linkPath = Path.Combine(_core.Paths.DesktopDirectory, modFolderName + _core.Paths.ShortcutExtension);
        string launcher = _core.Paths.ExecutablePath;
        _core.Platform.Shortcuts.Create(linkPath, new ShortcutInfo(
            Target: launcher,
            Arguments: $"--launch \"{modFolderName}\"",
            WorkingDirectory: Path.GetDirectoryName(launcher)!,
            Description: modFolderName,
            IconPath: exePath,
            IconIndex: 0));
    }
}

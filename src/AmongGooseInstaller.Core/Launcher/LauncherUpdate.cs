using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using AmongGooseInstaller.Core.Net;
using AmongGooseInstaller.Core.Platform;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.Core.Launcher;

/// <summary>Entry of launcher.json on GitHub.</summary>
public sealed class LauncherManifest
{
    public string? Version { get; set; }   // e.g. "1.1.0"
    public string? File { get; set; }      // file name of the new .exe (the download goes via Drive)
    public string? Sha256 { get; set; }    // checksum of the .exe (hex)
    public string? Notes { get; set; }     // short text about the new version
    public string? Drive { get; set; }     // Google Drive ID of the .exe (older launchers ignore the field)
}

/// <summary>
/// Self-update of the launcher: check version, download new .exe, verify checksum, replace.
///
/// A running .exe cannot overwrite itself. So the new file is downloaded next to the
/// old one (AmongUsModInstaller.update.exe) and started with "--apply-update". It waits
/// until the old launcher has ended, copies itself over it (the old file stays as .bak)
/// and restarts the launcher.
/// </summary>
public sealed class LauncherUpdate(IPlatformPaths paths, ISelfReplace selfReplace, Version? current = null)
{
    public const string ApplyArgument = "--apply-update";

    private static string Broken => Strings.Update_Broken;

    /// <summary>For tests: waiting for the old launcher to end (30 s) and pause between the 40 copy attempts (500 ms).</summary>
    internal TimeSpan ExitWait { get; set; } = TimeSpan.FromSeconds(30);
    internal TimeSpan RetryPause { get; set; } = TimeSpan.FromMilliseconds(500);

    private string ExePath => paths.ExecutablePath;

    /// <summary>Path the update is downloaded to (next to the running .exe).</summary>
    public string UpdatePath => Path.Combine(Path.GetDirectoryName(ExePath)!,
        paths.ExecutableName.EndsWith(".exe", StringComparison.Ordinal) ? "AmongUsModInstaller.update.exe" : "AmongUsModInstaller.update");

    // ── Own version ───────────────────────────────────────────────────────

    /// <summary>Version of this launcher, three parts (build at least 0).</summary>
    public Version Current { get; } = ThreePart(current ?? (Assembly.GetEntryAssembly() ?? typeof(LauncherUpdate).Assembly).GetName().Version ?? new Version(0, 0, 0));

    public string CurrentText => Current.ToString(3);

    private static Version ThreePart(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    // ── Check ─────────────────────────────────────────────────────────────

    /// <summary>Downloads launcher.json (Linux: launcher-linux.json); returns the entry if it is newer than the running version, otherwise null.</summary>
    public async Task<LauncherManifest?> CheckForUpdateAsync(FileDownload download, CancellationToken cancel = default)
    {
        string json = await download.DownloadFeedStringAsync(FeedSource.OwnLauncherJson, cancel).ConfigureAwait(false);
        return Evaluate(json);
    }

    /// <summary>Evaluates the text of launcher.json (without network).</summary>
    public LauncherManifest? Evaluate(string json)
    {
        LauncherManifest m = Parse(json);
        if (!Version.TryParse(m.Version, out var available)) return null;
        return available > Current ? m : null;
    }

    public static LauncherManifest Parse(string json) => new()
    {
        Version = Extract(json, "version"),
        File = Extract(json, "file"),
        Sha256 = Extract(json, "sha256"),
        Notes = Extract(json, "notes"),
        Drive = Extract(json, "drive"),
    };

    // ── Download and verify ───────────────────────────────────────────────

    /// <summary>
    /// Downloads the new .exe to <paramref name="destPath"/> and checks the SHA-256 sum from launcher.json.
    /// With a wrong sum nothing is installed (file is deleted, exception). Download only from Drive (field
    /// <c>drive</c>, the ID of the EXE), with the same guard as the mods; without a usable <c>drive</c> the
    /// file counts as faulty.
    /// </summary>
    public static async Task DownloadAsync(FileDownload download, LauncherManifest m, string destPath,
                                           IProgress<DownloadProgress>? progress, CancellationToken cancel)
    {
        if (string.IsNullOrWhiteSpace(m.File))
            throw new PlainException(Broken, Strings.Update_Broken_NoFile);
        if (string.IsNullOrWhiteSpace(m.Sha256))
            throw new PlainException(Broken, Strings.Update_Broken_NoChecksum);
        string? driveId = FileDownload.ParseDriveId(m.Drive);
        if (driveId == null)
            throw new PlainException(Broken, Strings.Update_Broken_NoDriveId);

        string part = destPath + ".part";
        if (File.Exists(part)) File.Delete(part);

        try
        {
            await download.DownloadFileAsync(driveId, part, progress == null ? null : progress.Report, cancel)
                .ConfigureAwait(false);
        }
        catch
        {
            try { if (File.Exists(part)) File.Delete(part); } catch { }
            throw;
        }

        string actual = Sha256Of(part);
        if (!string.Equals(actual, m.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(part);
            throw new PlainException(Broken, Strings.Update_Broken_ChecksumMismatch);
        }

        if (File.Exists(destPath)) File.Delete(destPath);
        File.Move(part, destPath);
    }

    /// <summary>SHA-256 of a file as lowercase hex (like <c>Get-FileHash</c> with <c>.ToLower()</c>).</summary>
    public static string Sha256Of(string path)
    {
        using var fs = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(fs));
    }

    // ── Replace ───────────────────────────────────────────────────────────

    /// <summary>Starts the downloaded file in update mode; afterwards the old launcher must exit.</summary>
    public void StartApply(string updateExe, string targetExe) =>
        selfReplace.Start(updateExe, $"{ApplyArgument} \"{targetExe}\" {selfReplace.CurrentProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
                          Path.GetDirectoryName(updateExe)!);

    /// <summary>
    /// Update mode (runs in the new .exe): waits for the old launcher to end, copies itself
    /// over <paramref name="targetExe"/> (old file → .bak) and restarts the launcher.
    /// Returns an error message or null on success.
    /// </summary>
    public string? RunApply(string targetExe, string oldPid)
    {
        try
        {
            if (int.TryParse(oldPid, out int pid)) selfReplace.WaitForExit(pid, ExitWait);

            string self = ExePath;
            string bak = targetExe + ".bak";
            Exception? last = null;
            for (int i = 0; i < 40; i++)   // the file can still be locked briefly
            {
                try
                {
                    if (File.Exists(targetExe)) File.Copy(targetExe, bak, true);
                    File.Copy(self, targetExe, true);
                    last = null;
                    break;
                }
                catch (IOException ex) { last = ex; Thread.Sleep(RetryPause); }
                catch (UnauthorizedAccessException ex) { last = ex; Thread.Sleep(RetryPause); }
            }
            if (last != null) return last.Message;

            selfReplace.Start(targetExe, "", Path.GetDirectoryName(targetExe)!);
            return null;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    /// <summary>Cleans up leftovers of an earlier update (the update file runs during the update itself and can only be deleted afterwards).</summary>
    public void CleanupLeftovers()
    {
        try
        {
            if (File.Exists(UpdatePath)) File.Delete(UpdatePath);
            if (File.Exists(UpdatePath + ".part")) File.Delete(UpdatePath + ".part");
        }
        catch { /* will be tried again at the next start */ }
    }

    private static string? Extract(string json, string key)
    {
        Match m = Regex.Match(json, "\"" + key + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value.Replace("\\\"", "\"").Replace("\\\\", "\\") : null;
    }
}

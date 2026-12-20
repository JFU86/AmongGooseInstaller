using System.Globalization;
using System.Text;
using AmongGooseInstaller.Core.Data;
using AmongGooseInstaller.Core.Platform;
using AmongGooseInstaller.Core.Profiles;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.Core.Launcher;

/// <summary>
/// Problem report for the developers, to paste into a message: version, Windows, Steam, mods with
/// Among Us version and location, free space and the last log lines. Without passwords, profile
/// contents and Steam account name; the user folder appears as %USERPROFILE%.
/// The app supplies screen and scaling through <see cref="IScreenInfo"/>.
/// </summary>
public sealed class ProblemReport(LauncherCore core, IScreenInfo? screen)
{
    private const int LogLines = 40;

    /// <summary>For tests: clock (UTC).</summary>
    internal Func<DateTime> UtcNow { get; set; } = () => DateTime.UtcNow;

    public string Build()
    {
        var sb = new StringBuilder();
        sb.AppendLine(Strings.Report_Title);
        sb.AppendLine(string.Format(Strings.Report_Created, UtcNow().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)));
        sb.AppendLine("Launcher: " + core.Update.CurrentText + " · " + Safe(Setup));
        sb.AppendLine((OperatingSystem.IsWindows() ? "Windows: " : "Linux: ") + Safe(() => core.Platform.SystemInfo.OperatingSystem) + " · " + Safe(Screen));
        sb.AppendLine("Steam: " + Safe(Steam));
        sb.AppendLine(string.Format(Strings.Report_Original, Safe(Original)));
        sb.AppendLine("Mods:");
        foreach (string line in Safe(Mods).Split('\n')) sb.AppendLine("  " + line);
        sb.AppendLine(string.Format(Strings.Report_FreeSpace, Safe(FreeSpace)));
        sb.AppendLine();
        sb.AppendLine(Strings.Report_LastEntries);
        foreach (string line in core.Log.Tail(LogLines)) sb.AppendLine(line);
        return core.Log.Clean(sb.ToString());
    }

    private static string Safe(Func<string> part)
    {
        try { return part(); }
        catch (Exception ex) { return string.Format(Strings.Report_Unreadable, ex.GetType().Name); }
    }

    private string Setup()
    {
        if (core.Setup.IsInstalledCopy) return Strings.Report_SetupDone;
        return string.Format(core.Setup.InstalledExists ? Strings.Report_SetupCopyRunsFrom : Strings.Report_SetupNotDone,
                             Path.GetDirectoryName(core.Setup.CurrentExe));
    }

    /// <summary>
    /// "Bildschirm 2560×1440, Skalierung 150 %". Without details from the app the report uses those of the platform, if it
    /// has any (<see cref="Platform.Windows.WindowsSystemInfo"/>: without a window, with scaling 1).
    /// </summary>
    private string Screen()
    {
        IScreenInfo? info = screen ?? core.Platform.SystemInfo as IScreenInfo;
        if (info == null) throw new InvalidOperationException("No screen details.");
        var (width, height, scale) = info.PrimaryScreen;
        return Describe(width, height, scale);
    }

    /// <summary>Screen line: size in pixels (device-independent units times scaling), scaling in percent.</summary>
    public static string Describe(double width, double height, double scale) =>
        string.Format(Strings.Report_Screen, Math.Round(width * scale).ToString(PlayerFormat.Numbers),
                      Math.Round(height * scale).ToString(PlayerFormat.Numbers), Math.Round(scale * 100).ToString(PlayerFormat.Numbers));

    private string Steam()
    {
        if (!core.Steam.IsSteamInstalled()) return Strings.Report_NotFound;
        string? root = core.Steam.DefaultModRoot();
        string state = core.Steam.IsSteamReady() ? Strings.Report_SteamRunning : Strings.Report_SteamNotStarted;
        return root != null ? string.Format(Strings.Report_SteamWithLibrary, state, root) : state;
    }

    private string Original()
    {
        string? exe = core.Steam.TryFindOriginalExe();
        if (exe == null) return Strings.Report_NotFound;
        return (ProfileGuard.ReadGameVersion(exe) ?? Strings.Report_VersionUnknown) + " · " + Path.GetDirectoryName(exe);
    }

    private string Mods()
    {
        var lines = new List<string>();
        foreach (string folder in core.State.Folders())
        {
            InstalledMod? mod = core.State.Get(folder);
            if (mod == null) continue;
            string? dir = core.Steam.FindModFolder(folder);
            string? game = core.CopyInfo.GameVersionOf(mod);
            lines.Add($"{folder} · {(mod.Name == null ? Strings.Report_VersionUnknown : mod.VersionLabel)}"
                      + (game != null ? " · " + string.Format(Strings.Report_AmongUsVersion, game) : "")
                      + " · " + (dir ?? Strings.Report_FolderMissing));
        }
        return lines.Count == 0 ? Strings.Report_NoMods : string.Join("\n", lines);
    }

    private string FreeSpace()
    {
        var roots = new List<string>();
        void Add(string? path)
        {
            string? root = string.IsNullOrEmpty(path) ? null : Path.GetPathRoot(path);
            if (!string.IsNullOrEmpty(root) && !roots.Contains(root, StringComparer.OrdinalIgnoreCase)) roots.Add(root);
        }
        Add(core.Paths.TempDirectory);
        Add(core.Steam.DefaultModRoot());
        foreach (string folder in core.State.Folders()) Add(core.Steam.FindModFolder(folder));
        return string.Join(" · ", roots.Select(r =>
        {
            try { return r.TrimEnd(Path.DirectorySeparatorChar) + " " + PlayerFormat.DownloadSize(new DriveInfo(r).AvailableFreeSpace); }
            catch { return r.TrimEnd(Path.DirectorySeparatorChar) + " ?"; }
        }));
    }
}

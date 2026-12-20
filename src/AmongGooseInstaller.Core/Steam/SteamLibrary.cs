using AmongGooseInstaller.Core.Data;
using AmongGooseInstaller.Core.Platform;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.Core.Steam;

/// <summary>
/// Steam libraries, mod folders and the original game. Steam itself (registry,
/// process) is provided by <see cref="ISteamLocator"/>.
/// </summary>
public sealed class SteamLibrary(ISteamLocator locator, InstallState state, IPlatformPaths paths)
{
    /// <summary>Steam app ID of Among Us.</summary>
    public const string AmongUsAppId = "945360";

    private static readonly char Sep = Path.DirectorySeparatorChar;

    /// <summary>Wait between two checks in <see cref="EnsureSteamReady"/> (500 ms).</summary>
    internal TimeSpan PollInterval { get; set; } = TimeSpan.FromMilliseconds(500);

    // ── Library / mod folder ──────────────────────────────────────────────

    /// <summary>
    /// Returns the path the mod is to be installed to and creates it. Without
    /// <paramref name="root"/> the folder lies at the saved location of the copy, otherwise next to the
    /// normal "Among Us" folder in the Steam library.
    /// </summary>
    public string FindInstallPath(string targetFolderName, string? root = null) =>
        EnsureDirectory(Path.Combine(string.IsNullOrWhiteSpace(root) ? RootOf(targetFolderName) : root, targetFolderName));

    /// <summary>Default location for mods (steamapps\common of the library with Among Us), otherwise null.</summary>
    public string? DefaultModRoot()
    {
        try { return Path.GetFullPath(FindCommonPath()).TrimEnd(Sep); }
        catch { return null; }
    }

    /// <summary>
    /// Folder that contains the mod folder: the own location saved in installed.json,
    /// otherwise steamapps\common (throws if Steam is missing).
    /// </summary>
    private string RootOf(string folderName)
    {
        string? root = state.Get(folderName)?.Root;
        return string.IsNullOrWhiteSpace(root) ? FindCommonPath() : root;
    }

    /// <summary>Does the path lie in a Steam library (mods are also allowed there under C:\Program Files)?</summary>
    public bool IsInSteamLibrary(string path)
    {
        try
        {
            string full = Path.GetFullPath(path).TrimEnd(Sep) + Sep;
            foreach (string lib in Libraries())
                if (full.StartsWith(Path.GetFullPath(lib).TrimEnd(Sep) + Sep, paths.PathComparison))
                    return true;
        }
        catch { }
        return false;
    }

    /// <summary>
    /// Path to the Among Us.exe of an installed mod, otherwise null
    /// (mod not installed, folder deleted or Steam not found).
    /// </summary>
    public string? TryFindModExe(string? folderName)
    {
        try
        {
            string? dir = FindModFolder(folderName);
            return dir != null ? Mods.ModFiles.TryFindGameExe(dir) : null;
        }
        catch { return null; }
    }

    /// <summary>
    /// Path to the Among Us.exe of the original game, otherwise null. The game only counts as present if
    /// Steam also knows it (appmanifest_945360.acf) - a leftover folder is not enough.
    /// </summary>
    public string? TryFindOriginalExe()
    {
        try
        {
            foreach (string lib in Libraries())
            {
                string exe = Path.Combine(lib, "steamapps", "common", "Among Us", "Among Us.exe");
                if (File.Exists(exe) && File.Exists(Path.Combine(lib, "steamapps", "appmanifest_" + AmongUsAppId + ".acf")))
                    return exe;
            }
            return null;
        }
        catch { return null; }
    }

    /// <summary>Is Steam installed on the machine (registry entry and steam.exe present)?</summary>
    public bool IsSteamInstalled()
    {
        string? steamPath = locator.InstallPath;
        return steamPath != null && File.Exists(Path.Combine(steamPath, locator.ExecutableName));
    }

    /// <summary>Steam is running and a user is signed in.</summary>
    public bool IsSteamReady() => locator.IsReady();

    /// <summary>
    /// Existing folder of a mod (at its own location or under steamapps\common), otherwise null. Protects against returning anything other
    /// than a direct subfolder - above all never the original "Among Us".
    /// </summary>
    public string? FindModFolder(string? folderName)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(folderName)
                || folderName.IndexOfAny(Mods.ModVersion.InvalidFileNameChars) >= 0
                || folderName == "." || folderName == ".."
                || folderName.Equals("Among Us", StringComparison.OrdinalIgnoreCase))
                return null;

            string common = Path.GetFullPath(RootOf(folderName)).TrimEnd(Sep);
            string dir = Path.GetFullPath(Path.Combine(common, folderName));
            if (!string.Equals(Path.GetDirectoryName(dir), common, paths.PathComparison))
                return null;
            return Directory.Exists(dir) ? dir : null;
        }
        catch { return null; }
    }

    /// <summary>
    /// steamapps\common of the library for the mods: the library with Among Us, otherwise the one in which
    /// mods of the launcher already lie (so that installed mods stay visible even if the original is missing),
    /// otherwise the default library of Steam.
    /// </summary>
    private string FindCommonPath()
    {
        if (locator.InstallPath == null)
            throw new PlainException(Strings.Steam_NotFound,
                OperatingSystem.IsWindows() ? Strings.Steam_NotFound_NoRegistry : Strings.Steam_NotFound_NoFolder_Linux);

        List<string> libs = Libraries();
        foreach (string lib in libs)
        {
            string common = Path.Combine(lib, "steamapps", "common");
            if (Directory.Exists(Path.Combine(common, "Among Us"))
                || File.Exists(Path.Combine(lib, "steamapps", "appmanifest_" + AmongUsAppId + ".acf")))
                return common;
        }
        foreach (string lib in libs)
        {
            string common = Path.Combine(lib, "steamapps", "common");
            foreach (string folder in state.Folders())
                if (Directory.Exists(Path.Combine(common, folder)))
                    return common;
        }
        return Path.Combine(libs[0], "steamapps", "common");
    }

    /// <summary>All Steam libraries: first the default library, then those from libraryfolders.vdf.</summary>
    public List<string> Libraries()
    {
        var libs = new List<string>();
        string? steamPath = locator.InstallPath;
        if (steamPath == null) return libs;
        libs.Add(steamPath);
        string vdfPath = Path.Combine(steamPath, "steamapps", "libraryfolders.vdf");
        if (File.Exists(vdfPath))
            foreach (string lib in ParseLibraryFolders(vdfPath))
                if (!libs.Exists(l => string.Equals(Path.GetFullPath(l).TrimEnd(Sep), Path.GetFullPath(lib).TrimEnd(Sep),
                                                     paths.PathComparison)))
                    libs.Add(lib);
        return libs;
    }

    private static string EnsureDirectory(string path)
    {
        if (!Directory.Exists(path))
            Directory.CreateDirectory(path);
        return path;
    }

    // ── Steam status and start ────────────────────────────────────────────

    /// <summary>
    /// Makes sure Steam is ready: starts it if needed (with a visible window so that a
    /// necessary sign-in is possible) and waits up to <paramref name="timeoutSeconds"/> seconds.
    /// If Steam is already running but without sign-in (e.g. in the background), its window is brought to the front.
    /// <paramref name="onTick"/> receives the elapsed seconds and whether the Steam process is running.
    /// Throws OperationCanceledException on cancel and PlainException if Steam does not become ready in time.
    /// </summary>
    public void EnsureSteamReady(int timeoutSeconds, CancellationToken ct, Action<int, bool>? onTick)
    {
        if (locator.IsReady()) return;

        string? steamPath = locator.InstallPath;
        string? exe = steamPath == null ? null : Path.Combine(steamPath, locator.ExecutableName);
        if (exe == null || !File.Exists(exe))
            throw new PlainException(Strings.Steam_NotFound,
                string.Format(OperatingSystem.IsWindows() ? Strings.Steam_NotFound_ExeMissing : Strings.Steam_NotFound_FileMissing_Linux, exe ?? Strings.Steam_NoSteamPath));

        locator.Start(exe, steamPath!);

        var start = DateTime.UtcNow;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            int elapsed = (int)(DateTime.UtcNow - start).TotalSeconds;
            if (locator.IsReady()) return;
            if (elapsed >= timeoutSeconds)
                throw new PlainException(locator.IsProcessRunning()
                    ? Strings.Steam_NotLoggedIn
                    : Strings.Steam_NotStarting,
                    string.Format(Strings.Steam_NotReady_Details, timeoutSeconds.ToString(PlayerFormat.Numbers)));
            onTick?.Invoke(elapsed, locator.IsProcessRunning());
            ct.WaitHandle.WaitOne(PollInterval);
        }
    }

    // ── Library list ──────────────────────────────────────────────────────

    /// <summary>Paths from libraryfolders.vdf that exist (key "path" case-insensitive).</summary>
    internal static List<string> ParseLibraryFolders(string vdfPath)
    {
        var paths = new List<string>();
        try
        {
            string content = File.ReadAllText(vdfPath);
            int idx = 0;
            while (true)
            {
                int pathIdx = content.IndexOf("\"path\"", idx, StringComparison.OrdinalIgnoreCase);
                if (pathIdx < 0) break;
                int start = content.IndexOf('"', pathIdx + 6);
                if (start < 0) break;
                int end = content.IndexOf('"', start + 1);
                if (end < 0) break;
                string path = content.Substring(start + 1, end - start - 1).Replace("\\\\", "\\");
                if (Directory.Exists(path))
                    paths.Add(path);
                idx = end + 1;
            }
        }
        catch { }
        return paths;
    }
}

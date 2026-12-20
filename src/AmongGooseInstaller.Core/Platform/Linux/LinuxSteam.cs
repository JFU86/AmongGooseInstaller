using System.Diagnostics;
using System.Text.RegularExpressions;

namespace AmongGooseInstaller.Core.Platform.Linux;

/// <summary>How Steam was installed; decides how it is started.</summary>
public enum SteamPackage { System, Flatpak, Snap }

/// <summary>Where Steam and the Proton files of Among Us lie. Only reads files, so it can be tested on any system.</summary>
public static partial class LinuxSteam
{
    private const string AppId = Steam.SteamLibrary.AmongUsAppId;

    /// <summary>Start script in the Steam folder; its presence marks a real installation.</summary>
    public const string ExecutableName = "steam.sh";

    /// <summary>Steam folder and kind of package, null without Steam. System package first, then Flatpak, then Snap.</summary>
    public static (string Path, SteamPackage Package)? Find(string home)
    {
        (string Path, SteamPackage Package)[] candidates =
        [
            (Path.Combine(home, ".steam", "steam"), SteamPackage.System),
            (Path.Combine(home, ".steam", "debian-installation"), SteamPackage.System),
            (Path.Combine(home, ".local", "share", "Steam"), SteamPackage.System),
            (Path.Combine(home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam"), SteamPackage.Flatpak),
            (Path.Combine(home, "snap", "steam", "common", ".local", "share", "Steam"), SteamPackage.Snap),
        ];
        foreach (var candidate in candidates)
            if (File.Exists(Path.Combine(candidate.Path, ExecutableName)))
                return (RealPath(candidate.Path), candidate.Package);
        return null;
    }

    /// <summary>Call of Steam with these arguments, null without Steam. A running Steam takes them over.</summary>
    public static ProcessStartInfo? Command(string home, params string[] args)
    {
        if (Find(home) is not { } steam) return null;
        return steam.Package switch
        {
            SteamPackage.Flatpak => new ProcessStartInfo("flatpak", ["run", "com.valvesoftware.Steam", .. args]),
            SteamPackage.Snap => new ProcessStartInfo("snap", ["run", "steam", .. args]),
            // The command of the package prepares the environment; steam.sh only if it is missing
            _ => new ProcessStartInfo(new[] { "/usr/bin/steam", "/usr/games/steam" }.FirstOrDefault(File.Exists)
                                      ?? Path.Combine(steam.Path, ExecutableName), args),
        };
    }

    /// <summary>~/.steam/steam is a link; libraryfolders.vdf names the real folder, so that it must not count twice.</summary>
    private static string RealPath(string path)
    {
        try { return Directory.ResolveLinkTarget(path, returnFinalTarget: true)?.FullName ?? path; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return path; }
    }

    /// <summary>Library that contains Among Us, otherwise the Steam folder itself.</summary>
    public static string GameLibrary(string steamPath)
    {
        string manifest = Path.Combine("steamapps", "appmanifest_" + AppId + ".acf");
        if (File.Exists(Path.Combine(steamPath, manifest))) return steamPath;
        return Steam.SteamLibrary.ParseLibraryFolders(Path.Combine(steamPath, "steamapps", "libraryfolders.vdf"))
                   .Find(lib => File.Exists(Path.Combine(lib, manifest))) ?? steamPath;
    }

    /// <summary>Proton folder of Among Us (STEAM_COMPAT_DATA_PATH). Exists only after the first start through Steam.</summary>
    public static string CompatData(string library) => Path.Combine(library, "steamapps", "compatdata", AppId);

    /// <summary>Profile folder of the game inside the Proton prefix.</summary>
    public static string GameProfile(string library) =>
        Path.Combine(CompatData(library), "pfx", "drive_c", "users", "steamuser", "AppData", "LocalLow", "Innersloth", "Among Us");

    /// <summary>
    /// The Proton script Among Us was last started with, null if unknown. Proton notes its own folders in
    /// <c>config_info</c>; that also covers custom versions. Otherwise the newest Proton of the libraries.
    /// </summary>
    public static string? FindProton(string compatData, IEnumerable<string> libraries)
    {
        try
        {
            string info = Path.Combine(compatData, "config_info");
            if (File.Exists(info))
                foreach (string line in File.ReadLines(info))
                {
                    if (!Path.IsPathRooted(line)) continue;
                    for (var dir = new DirectoryInfo(line); dir != null; dir = dir.Parent)
                        if (File.Exists(Path.Combine(dir.FullName, "proton"))) return Path.Combine(dir.FullName, "proton");
                }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }

        return libraries.Select(lib => Path.Combine(lib, "steamapps", "common"))
            .Where(Directory.Exists)
            .SelectMany(common => Directory.GetDirectories(common, "Proton*"))
            .Where(dir => File.Exists(Path.Combine(dir, "proton")))
            .OrderByDescending(dir => ProtonVersion(Path.GetFileName(dir)))
            .Select(dir => Path.Combine(dir, "proton"))
            .FirstOrDefault();
    }

    /// <summary>"Proton 9.0 (Beta)" → 9.0; without a number (Experimental, Hotfix) 0.0, so that a stable version goes first.</summary>
    internal static Version ProtonVersion(string folder) =>
        Version.TryParse(VersionPattern().Match(folder).Value, out var v) ? v : new Version(0, 0);

    /// <summary>
    /// Signed in according to registry.vdf: false only if it names a user 0. Whether every Steam version writes
    /// <c>ActiveUser</c> is not documented; without it a running Steam counts as ready.
    /// </summary>
    public static bool IsSignedIn(string? registryVdf)
    {
        var match = ActiveUserPattern().Match(registryVdf ?? "");
        return !match.Success || match.Groups[1].Value != "0";
    }

    [GeneratedRegex(@"\d+\.\d+")]
    private static partial Regex VersionPattern();

    [GeneratedRegex(@"""ActiveUser""\s+""(\d+)""", RegexOptions.IgnoreCase)]
    private static partial Regex ActiveUserPattern();
}

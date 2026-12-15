using AmongGooseInstaller.Core.Data;
using AmongGooseInstaller.Core.Profiles;
using AmongGooseInstaller.Core.Steam;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.Core.Mods;

/// <summary>
/// Details of an installed copy for the mod list, without UI. Size and game version are cached per copy (key folder|installedAt),
/// so that not all files are counted on every refresh; the caches are locked because the
/// mod list is built in the background.
/// </summary>
public sealed class ModCopyInfo(SteamLibrary steam)
{
    private readonly Dictionary<string, long> _sizes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string?> _gameVersions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _gate = new();

    /// <summary>Version text of a copy, "unknown" (translated) without a name.</summary>
    public static string Label(InstalledMod copy) =>
        string.IsNullOrWhiteSpace(copy.Name) ? Strings.ModCopyInfo_Unknown : copy.VersionLabel;

    /// <summary>Size of a copy in bytes (cached, 0 if the folder is missing).</summary>
    public long SizeOf(InstalledMod copy)
    {
        string key = copy.Folder + "|" + copy.InstalledAt;
        lock (_gate)
            if (_sizes.TryGetValue(key, out long cached)) return cached;
        string? dir = steam.FindModFolder(copy.Folder);
        long size = dir == null ? 0 : ModFiles.GetSize(dir);
        lock (_gate) _sizes[key] = size;
        return size;
    }

    /// <summary>Among Us version a copy is based on (e.g. "2026.9.29"), null if not readable.</summary>
    public string? GameVersionOf(InstalledMod copy)
    {
        string key = copy.Folder + "|" + copy.InstalledAt;
        lock (_gate)
            if (_gameVersions.TryGetValue(key, out string? cached)) return cached;
        string? exe = steam.TryFindModExe(copy.Folder);
        string? version = exe == null ? null : ProfileGuard.ReadGameVersion(exe);
        lock (_gate) _gameVersions[key] = version;
        return version;
    }
}

using AmongGooseInstaller.Core;
using AmongGooseInstaller.Core.Data;
using AmongGooseInstaller.Core.Mods;
using AmongGooseInstaller.Core.Profiles;
using AmongGooseInstaller.Core.Steam;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.App.Services;

/// <summary>Color and kind of the label of a mod row.</summary>
public enum ModTag
{
    Ok,
    Update,
    Warn,
    Orig,
    Off,
}

/// <summary>
/// A row in the "Spielen" tab as pure data: a mod with all installed copies (one per version,
/// grouped by <c>ModVersion.FolderName</c>) or the original Among Us from Steam.
/// Created in the background because sizes and game versions read files.
/// </summary>
public sealed class ModEntry
{
    public const string SteamDownloadUri = "https://store.steampowered.com/about/";
    public const string ShopUri = "https://store.steampowered.com/app/" + SteamLibrary.AmongUsAppId + "/";
    public const string SteamInstallUri = "steam://install/" + SteamLibrary.AmongUsAppId;

    /// <summary>Folder name of the mod → icon in Assets\ModIcons\ (from the logos of the mod repos) if <c>mods.json</c> names no key.</summary>
    private static readonly Dictionary<string, string> Icons = new(StringComparer.OrdinalIgnoreCase)
    {
        { "Among Us The Other Roles", "tor.png" },
        { "Among Us The Other Roles GMIA", "gmia.png" },
    };

    /// <summary>Key <c>icon</c> of <c>mods.json</c> → built-in image; images are never loaded from the network.</summary>
    private static readonly Dictionary<string, string> IconKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        { "tor", "tor.png" },
        { "gmia", "gmia.png" },
    };

    public string FolderName { get; private init; } = "";   // name of the mod (folder of the first copy, without number)
    public string DisplayName { get; private init; } = "";
    public ModVersion? Latest { get; private init; }        // null if the mod is not in the list

    /// <summary>Address of the guide from <c>mods.json</c> in the language in use or null; also there for a mod that is not installed.</summary>
    public string? GuideUri => Latest?.LocalizedGuide;

    /// <summary>Installed copies, newest version first.</summary>
    public List<InstalledMod> Copies { get; } = [];
    public InstalledMod? Selected { get; private set; }
    public InstalledMod? Newest => Copies.Count > 0 ? Copies[0] : null;
    public string? SelectedFolder => Selected?.Folder;
    public string SelectedLabel => Selected == null ? "" : ModCopyInfo.Label(Selected);
    public bool HasVersions => Copies.Count > 1;

    public bool IsInstalled { get; private set; }
    public bool HasUpdate { get; private set; }
    public bool ShowInstall { get; private set; }
    public bool IsDim { get; private set; }
    public ModTag Tag { get; private set; } = ModTag.Ok;
    public string StatusText { get; private set; } = "";
    public string MetaText { get; private set; } = "";

    /// <summary>Size of the chosen copy for "{v} deinstallieren · {Größe}" (read only with several versions).</summary>
    public long SelectedSize { get; private set; }

    // Only for the original Among Us
    public bool IsOriginal { get; private init; }
    public string? OriginalExe { get; private init; }
    public bool HasOriginalAction => OriginalActionUri != null;
    public string? OriginalActionText { get; private set; }
    public string? OriginalActionUri { get; private set; }
    public bool HasSubText => SubText != null;
    public string? SubText { get; private set; }
    public string? SubLinkText { get; private set; }
    public string? SubLinkUri { get; private set; }

    /// <summary>File name of the icon under Assets\ModIcons\ or null; for the original the window loads the icon of the EXE.</summary>
    public string? IconName { get; private init; }

    /// <summary>Row of a mod from the version list or of an installed mod without an entry (<paramref name="latest"/> null).</summary>
    public static ModEntry Create(LauncherCore core, string modKey, ModVersion? latest)
    {
        var e = new ModEntry
        {
            FolderName = modKey,
            DisplayName = modKey,
            Latest = latest,
            IconName = IconFor(modKey, latest?.Icon),
        };

        foreach (var copy in core.State.CopiesOf(modKey))
            if (core.Steam.TryFindModExe(copy.Folder) != null)
                e.Copies.Add(copy);
        // Folder without a saved state (e.g. copied by hand): count as installed
        if (e.Copies.Count == 0 && core.Steam.TryFindModExe(modKey) != null)
            e.Copies.Add(new InstalledMod { Folder = modKey, Mod = modKey });

        e.IsInstalled = e.Copies.Count > 0;
        e.Selected = e.Copies.FirstOrDefault(c => c.Selected) ?? e.Newest;
        if (e.HasVersions && e.Selected != null) e.SelectedSize = core.CopyInfo.SizeOf(e.Selected);

        if (!e.IsInstalled)
        {
            e.StatusText = Strings.Mod_NotInstalledTag;
            e.Tag = ModTag.Off;
            e.IsDim = true;
            e.ShowInstall = true;
            e.MetaText = latest != null ? AvailableText(latest) : "";
            return e;
        }

        var newest = e.Newest!;
        bool latestInstalled = latest == null || e.Copies.Any(c => c.Name == latest.Name);
        if (!latestInstalled && newest.Name != null)
        {
            e.HasUpdate = true;
            e.Tag = ModTag.Update;
            e.StatusText = Strings.Mod_UpdateAvailableTag;
            e.MetaText = $"{ModCopyInfo.Label(newest)} → {latest!.VersionLabel}";
            return e;
        }

        e.StatusText = Strings.Mod_InstalledTag;
        if (e.HasVersions)
        {
            long total = e.Copies.Sum(core.CopyInfo.SizeOf);
            e.MetaText = string.Format(Strings.Mod_Versions, e.Copies.Count, ModUninstaller.FormatSize(total));
        }
        else
        {
            // Instead of the installation date the Among Us version of the mod: shows whether it matches the original
            string? game = core.CopyInfo.GameVersionOf(newest);
            e.MetaText = (newest.Name == null, game == null) switch
            {
                (true, true) => Strings.Mod_VersionUnknown,
                (true, false) => string.Format(Strings.Mod_VersionUnknownGame, game),
                (false, true) => string.Format(Strings.Mod_Version, ModCopyInfo.Label(newest)),
                _ => string.Format(Strings.Mod_VersionGame, ModCopyInfo.Label(newest), game),
            };
        }
        return e;
    }

    /// <summary>Image of the mod: the key from <c>mods.json</c>, otherwise the table folder → image, otherwise none.</summary>
    internal static string? IconFor(string modKey, string? iconKey) =>
        iconKey != null && IconKeys.TryGetValue(iconKey, out string? byKey) ? byKey
        : Icons.TryGetValue(modKey, out string? byFolder) ? byFolder
        : null;

    /// <summary>"Version 4.8.1 verfügbar · Among Us 2026.12.1" (the Among Us version only if <c>mods.json</c> names it).</summary>
    internal static string AvailableText(ModVersion latest) =>
        string.IsNullOrWhiteSpace(latest.AmongUs)
            ? string.Format(Strings.Mod_Available, latest.VersionLabel)
            : string.Format(Strings.Mod_AvailableGame, latest.VersionLabel, latest.AmongUs);

    /// <summary>Row of the original Among Us: present, missing, or Steam missing altogether.</summary>
    public static ModEntry CreateOriginal(bool steamInstalled, string? originalExe)
    {
        var e = new ModEntry
        {
            IsOriginal = true,
            FolderName = "Among Us",
            DisplayName = "Among Us (Original)",
            OriginalExe = originalExe,
        };
        if (originalExe != null)
        {
            string? version = ProfileGuard.ReadGameVersion(originalExe);
            e.IsInstalled = true;
            e.Tag = ModTag.Orig;
            e.StatusText = "STEAM";
            e.MetaText = string.IsNullOrWhiteSpace(version) ? Strings.Mod_VersionUnknown : string.Format(Strings.Mod_Version, version);
            return e;
        }

        e.Tag = ModTag.Warn;
        e.StatusText = Strings.Mod_NotInstalledTag;
        e.MetaText = Strings.Mod_OriginalBase;
        e.IsDim = true;
        e.SubLinkText = Strings.Mod_OpenShop;
        e.SubLinkUri = ShopUri;
        if (steamInstalled)
        {
            e.OriginalActionText = Strings.Mod_InstallInSteam;
            e.OriginalActionUri = SteamInstallUri;
            e.SubText = Strings.Mod_NotBought;
        }
        else
        {
            e.OriginalActionText = Strings.Mod_DownloadSteam;
            e.OriginalActionUri = SteamDownloadUri;
            e.SubText = Strings.Mod_NeedSteam;
        }
        return e;
    }
}

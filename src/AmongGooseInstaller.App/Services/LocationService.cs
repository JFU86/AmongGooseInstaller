using AmongGooseInstaller.Core;
using AmongGooseInstaller.Core.Data;
using AmongGooseInstaller.Core.Mods;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.App.Services;

/// <summary>Message under the location: red (location not allowed, blocks) or amber (too little space, warning only).</summary>
public enum LocationMessageKind
{
    None,
    Error,
    Warning,
}

/// <summary>What the row "Speicherort" shows and what applies when installing.</summary>
public sealed record LocationState
{
    /// <summary>"Erweiterte Optionen" and the location exist only with a chosen mod and a known location.</summary>
    public bool Available { get; init; }
    /// <summary>Replace and reinstall: the folder is fixed (display only, no "Ändern …").</summary>
    public bool Fixed { get; init; }
    public string Label { get; init; } = Strings.Location_Label;
    public string? Path { get; init; }
    public string? Sub { get; init; }
    public bool ShowDefaultLink { get; init; }
    public string? Message { get; init; }
    public LocationMessageKind MessageKind { get; init; }
    /// <summary>Location not allowed: installing blocked.</summary>
    public bool Blocked { get; init; }
    /// <summary>Location for the next installation, null = Steam folder or existing folder.</summary>
    public string? InstallRoot { get; init; }
}

/// <summary>Inputs for the row "Speicherort" in the Install tab.</summary>
public sealed record LocationQuery(
    ModVersion? Version,
    bool ChoiceVisible,
    bool AddChosen,
    string? ReplaceTarget,
    string? PickedRoot,
    string? OriginalExe);

/// <summary>
/// Location for mods: remembered location, Steam folder, check and free space. Reads file system and drives, so
/// the view models call it in the background.
/// </summary>
public sealed class LocationService(LauncherCore core, ModListService mods)
{
    /// <summary>Example folder name for checking a location before a mod is chosen.</summary>
    public const string SampleModFolder = "Among Us The Other Roles GMIA 0.0.0";

    public static string NoSteamText => Strings.Location_NoSteam;
    public static string DialogTitle => Strings.Location_PickerTitle;

    public string? DefaultRoot() => core.Steam.DefaultModRoot();

    public string? Remembered
    {
        get => core.Location.Remembered;
        set => core.Location.Remembered = value;
    }

    public bool Same(string? a, string? b) => core.Location.Same(a, b);

    /// <summary>Error text for an own location (example folder), null if allowed.</summary>
    public string? CheckCustom(string root, string? originalExe) => core.Location.Check(root, SampleModFolder, originalExe);

    /// <summary>Sub-line "{origin} · {free} frei" or only the origin if the space is not readable.</summary>
    public static string SubText(string origin, long free) =>
        free >= 0 ? string.Format(Strings.Location_SubFree, origin, ModUninstaller.FormatSize(free)) : origin;

    /// <summary>Row for welcome and settings: path, sub-line, link "Zurück zum Steam-Ordner".</summary>
    public LocationState DescribeChoice(string? customRoot)
    {
        string? defaultRoot = DefaultRoot();
        string? root = customRoot ?? defaultRoot;
        long free = root == null ? -1 : InstallLocation.FreeBytes(root);
        string origin = customRoot == null ? Strings.Location_OriginSteam : Strings.Location_OriginOwn;
        return new LocationState
        {
            Available = true,
            Path = root ?? NoSteamText,
            Sub = SubText(origin, free),
            ShowDefaultLink = customRoot != null && defaultRoot != null,
        };
    }

    /// <summary>
    /// Row "Speicherort" in the Install tab: when replacing and reinstalling the folder is fixed. For a
    /// new mod the last chosen location or the Steam folder is preselected, for an additional version the
    /// location of the existing copy. A location that is not allowed blocks installing, too little space gives only a warning.
    /// </summary>
    public LocationState Evaluate(LocationQuery q)
    {
        string? defaultRoot = DefaultRoot();
        string? remembered = Remembered;
        if (q.Version == null || (defaultRoot == null && q.PickedRoot == null && remembered == null))
            return new LocationState { Available = false };

        ModVersion version = q.Version;
        var copies = mods.PresentCopies(version);
        InstalledMod? same = copies.FirstOrDefault(c => c.Name == version.Name);
        bool add = q.ChoiceVisible && q.AddChosen;
        InstalledMod? fixedCopy = same ?? (q.ChoiceVisible && !add
            ? copies.FirstOrDefault(c => string.Equals(c.Folder, q.ReplaceTarget, StringComparison.OrdinalIgnoreCase))
            : null);

        if (fixedCopy != null)
        {
            return new LocationState
            {
                Available = true,
                Fixed = true,
                Label = string.Format(Strings.Location_Fixed, ModCopyInfo.Label(fixedCopy)),
                Path = core.Steam.FindModFolder(fixedCopy.Folder) ?? fixedCopy.Folder,
            };
        }

        string? copyRoot = add && copies.Count > 0 ? mods.RootOfCopy(copies[0]) : null;
        string root = q.PickedRoot ?? copyRoot ?? remembered ?? defaultRoot!;
        bool isDefault = defaultRoot != null && core.Location.Same(root, defaultRoot);

        string origin = isDefault ? Strings.Location_OriginSteam
                      : q.PickedRoot == null && copyRoot != null ? string.Format(Strings.Location_OriginOfCopy, ModCopyInfo.Label(copies[0]))
                      : Strings.Location_OriginOwn;
        long free = InstallLocation.FreeBytes(root);
        string folder = add ? ModInstaller.NumberedFolder(version) : version.FolderName;
        string? error = isDefault ? null : core.Location.Check(root, folder, q.OriginalExe);

        var state = new LocationState
        {
            Available = true,
            Label = Strings.Location_Label,
            Path = root,
            Sub = SubText(origin, free),
            ShowDefaultLink = !isDefault && defaultRoot != null,
        };
        if (error != null)
            return state with { Message = error, MessageKind = LocationMessageKind.Error, Blocked = true };

        long size = copies.Count > 0 ? core.CopyInfo.SizeOf(copies[0]) : 0;
        long needed = size > 0 ? size : InstallLocation.DefaultModSize;
        if (free >= 0 && free < needed)
        {
            string drive = (System.IO.Path.GetPathRoot(root) ?? root).TrimEnd('\\');
            state = state with
            {
                Message = string.Format(Strings.Location_LowSpace, drive, ModUninstaller.FormatSize(free), ModUninstaller.FormatSize(needed)),
                MessageKind = LocationMessageKind.Warning,
            };
        }
        return state with { InstallRoot = isDefault ? null : root };
    }
}

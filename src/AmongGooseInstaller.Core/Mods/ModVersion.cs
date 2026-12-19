using System.Text.RegularExpressions;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.Core.Mods;

/// <summary>
/// A version of a mod from <c>mods.json</c> (<see cref="ModCatalog"/>). The full <see cref="Name"/> is
/// "folder + space + version", e.g. "Among Us The Other Roles 4.8.1"; that is how it appears in <c>installed.json</c>.
/// </summary>
public sealed partial class ModVersion
{
    public string? Name { get; set; }    // e.g. "Among Us The Other Roles 4.8.1" (folder + " " + version)
    public string? Date { get; set; }    // ISO date, e.g. "2025-03-31"
    public string? Folder { get; set; }  // target folder of the mod (raw value from mods.json, overrides the derivation from Name)
    public string? Drive { get; set; }   // Google Drive ID of the ZIP (the only source)
    public string? Sha256 { get; set; }  // optional: checksum of the ZIP (64 hex characters); if missing, no check is made
    public string? AmongUs { get; set; } // optional: Among Us version the mod runs on, e.g. "2026.12.1"
    public string? Icon { get; set; }    // optional: key of a built-in image of the mod ("tor", "gmia"), the same on all versions
    public string? GuideDe { get; set; } // optional: https address of the German guide for the mod, the same on all versions
    public string? GuideEn { get; set; } // optional: https address of the English guide, likewise
    /// <summary>Address of the guide in the language in use; if that one is missing, the other one; null without a guide.</summary>
    public string? LocalizedGuide => UiLanguage.IsGerman ? GuideDe ?? GuideEn : GuideEn ?? GuideDe;

    /// <summary>Display version: the appended version part of the name ("1.4.1"), otherwise the whole name.</summary>
    public string VersionLabel
    {
        get
        {
            var m = TrailingVersion().Match(Name ?? "");
            return m.Success && m.Index > 0 ? m.Value.Trim() : (Name ?? "");
        }
    }

    /// <summary>
    /// Name of the target folder in the Steam library. All versions of a mod share
    /// one folder (update overwrites), different mods get their own folders.
    /// Without Folder it is derived from the name by dropping the appended
    /// version number: "Among Us The Other Roles GMIA 1.4.1" → "Among Us The Other Roles GMIA".
    /// </summary>
    public string FolderName
    {
        get
        {
            string raw = !string.IsNullOrWhiteSpace(Folder)
                ? Folder
                : SeparatedTrailingVersion().Replace(Name ?? "", "");
            if (string.IsNullOrWhiteSpace(raw)) raw = Name ?? "Mod";

            foreach (char c in InvalidFileNameChars)
                raw = raw.Replace(c, '_');
            raw = raw.Trim().TrimEnd('.');
            return raw.Length == 0 ? "Mod" : raw;
        }
    }

    /// <summary>
    /// Characters that must not appear in folder names: the Windows list
    /// (<c>Path.GetInvalidFileNameChars</c> on Windows), fixed so that folder names come out the same on all systems.
    /// </summary>
    internal static readonly char[] InvalidFileNameChars =
    [
        '"', '<', '>', '|', '\0',
        (char)1, (char)2, (char)3, (char)4, (char)5, (char)6, (char)7, (char)8, (char)9, (char)10,
        (char)11, (char)12, (char)13, (char)14, (char)15, (char)16, (char)17, (char)18, (char)19, (char)20,
        (char)21, (char)22, (char)23, (char)24, (char)25, (char)26, (char)27, (char)28, (char)29, (char)30,
        (char)31, ':', '*', '?', '\\', '/',
    ];

    [GeneratedRegex(@"[vV]?\d+(\.\d+)*\s*$")]
    private static partial Regex TrailingVersion();

    [GeneratedRegex(@"[\s_-]+[vV]?\d+(\.\d+)*\s*$")]
    private static partial Regex SeparatedTrailingVersion();
}

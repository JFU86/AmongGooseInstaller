using System.Text.Json;
using System.Text.RegularExpressions;
using AmongGooseInstaller.Core.Net;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.Core.Mods;

/// <summary>A link to the web from <c>mods.json</c> (<c>kind: link</c>), e.g. Shadow Saloon.</summary>
/// <param name="Name">Unique among the links (case-insensitive).</param>
/// <param name="Text">German line under the name (<c>text_de</c>), may be empty.</param>
/// <param name="TextEn">English line under the name (<c>text_en</c>), may be missing.</param>
/// <param name="Url">Absolute https address (checked once more when opening, <see cref="ModCatalog.IsHttps"/>).</param>
/// <param name="Icon">Key of a built-in image ("saloon") or empty.</param>
public sealed record CatalogLink(string Name, string Text, string Url, string? Icon, string? TextEn = null)
{
    /// <summary>The line in the language in use; if that one is missing, the line in the other language.</summary>
    public string LocalizedText => UiLanguage.IsGerman
        ? (!string.IsNullOrWhiteSpace(Text) ? Text : TextEn ?? "")
        : (!string.IsNullOrWhiteSpace(TextEn) ? TextEn : Text);
}

/// <summary>A mod from <c>mods.json</c> (<c>kind: mod</c>) with its valid versions, newest first.</summary>
public sealed record CatalogMod(string Folder, string? Icon, IReadOnlyList<ModVersion> Versions);

/// <summary><c>mods.json</c> as a whole is unusable (not JSON, no <c>entries</c>): "The mod list on the server is faulty."</summary>
public sealed class ModCatalogException(string details, Exception? inner = null)
    : PlainException(Text, details, inner)
{
    public static string Text => Strings.ModCatalog_ListBroken;
}

/// <summary>
/// <c>mods.json</c> from GitHub: mods with their versions and links to the web.
/// Each entry is read individually; a faulty one is skipped and listed in <see cref="Rejected"/> (the
/// caller writes it to the log), the rest stays valid. Only a file that is not JSON at all or has no
/// <c>entries</c> throws <see cref="ModCatalogException"/> (<c>JsonDocument</c>, keys case-insensitive,
/// comments and trailing commas allowed, unknown fields skipped).
/// </summary>
public sealed partial class ModCatalog
{
    public const string FileName = "mods.json";

    private const string OriginalFolder = "Among Us";

    private static readonly JsonDocumentOptions Options = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        MaxDepth = 16,
    };

    private ModCatalog(List<CatalogMod> mods, List<CatalogLink> links, List<string> rejected)
    {
        Mods = mods;
        Links = links;
        Rejected = rejected;
        Versions = [.. mods.SelectMany(m => m.Versions)];
    }

    public IReadOnlyList<CatalogMod> Mods { get; }
    public IReadOnlyList<CatalogLink> Links { get; }

    /// <summary>All versions of all mods, in the order of the file (newest first per mod).</summary>
    public IReadOnlyList<ModVersion> Versions { get; }

    /// <summary>Skipped entries and versions, one line each with location and reason (for the log).</summary>
    public IReadOnlyList<string> Rejected { get; }

    /// <summary>Downloads <c>mods.json</c> from GitHub and reads it. Network errors and <see cref="FeedRefusedException"/> pass through unchanged.</summary>
    public static async Task<ModCatalog> LoadAsync(FileDownload download, CancellationToken cancel = default)
    {
        string json = await download.DownloadFeedStringAsync(FeedSource.ModsJson, cancel).ConfigureAwait(false);
        return Parse(json);
    }

    /// <summary>Reads the text of <c>mods.json</c> (without network).</summary>
    public static ModCatalog Parse(string json)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json.TrimStart('﻿'), Options);
        }
        catch (JsonException ex)
        {
            throw new ModCatalogException(string.Format(Strings.ModCatalog_Detail_NotJson, ex.Message), ex);
        }

        using (doc)
        {
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new ModCatalogException(Strings.ModCatalog_Detail_NotObject);
            if (!TryGet(root, "entries", out JsonElement entries) || entries.ValueKind != JsonValueKind.Array)
                throw new ModCatalogException(Strings.ModCatalog_Detail_NoEntries);

            var mods = new List<CatalogMod>();
            var links = new List<CatalogLink>();
            var rejected = new List<string>();
            var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var linkNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            int index = 0;
            foreach (JsonElement entry in entries.EnumerateArray())
            {
                index++;
                string where = string.Format(Strings.ModCatalog_Where_Entry, index.ToString(System.Globalization.CultureInfo.InvariantCulture));
                if (entry.ValueKind != JsonValueKind.Object)
                {
                    rejected.Add(string.Format(Strings.ModCatalog_Rejected, where, Strings.ModCatalog_Problem_NotObject));
                    continue;
                }

                string? kind = TryText(entry, "kind", out string? kindError);
                if (kindError != null || kind == null)
                {
                    rejected.Add(string.Format(Strings.ModCatalog_Rejected, where, kindError ?? Strings.ModCatalog_Problem_KindMissing));
                    continue;
                }

                switch (kind)
                {
                    case "mod":
                        ReadMod(entry, where, folders, mods, rejected);
                        break;
                    case "link":
                        ReadLink(entry, where, linkNames, links, rejected);
                        break;
                    default:
                        rejected.Add(string.Format(Strings.ModCatalog_Rejected_UnknownKind, where, kind));
                        break;
                }
            }
            return new ModCatalog(mods, links, rejected);
        }
    }

    // ── Mods ──────────────────────────────────────────────────────────────

    private static void ReadMod(JsonElement entry, string where, HashSet<string> folders, List<CatalogMod> mods, List<string> rejected)
    {
        string? folder = TryText(entry, "folder", out string? error);
        if (error != null) { rejected.Add(string.Format(Strings.ModCatalog_Rejected, string.Format(Strings.ModCatalog_Where_ModUnnamed, where), error)); return; }
        string? folderProblem = FolderProblem(folder, folders);
        if (folderProblem != null) { rejected.Add(string.Format(Strings.ModCatalog_Rejected, string.Format(Strings.ModCatalog_Where_Mod, where, folder), folderProblem)); return; }
        where = string.Format(Strings.ModCatalog_Where_Mod, where, folder);

        string? icon = TryText(entry, "icon", out error);
        if (error != null) { rejected.Add(string.Format(Strings.ModCatalog_Rejected, where, error)); return; }
        // Optional addition: an unusable address only hides the guide instead of dropping the whole mod
        string? guideDe = ReadGuide(entry, "guide_de"), guideEn = ReadGuide(entry, "guide_en");

        if (!TryGet(entry, "versions", out JsonElement versionList) || versionList.ValueKind != JsonValueKind.Array)
        {
            rejected.Add(string.Format(Strings.ModCatalog_Rejected_VersionsMissing, where));
            return;
        }

        var versions = new List<ModVersion>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int index = 0;
        foreach (JsonElement item in versionList.EnumerateArray())
        {
            index++;
            string at = string.Format(Strings.ModCatalog_Where_Version, where, index.ToString(System.Globalization.CultureInfo.InvariantCulture));
            ModVersion? version = ReadVersion(item, folder!, icon, guideDe, guideEn, seen, out string? problem);
            if (version == null) rejected.Add(string.Format(Strings.ModCatalog_Rejected, at, problem));
            else versions.Add(version);
        }

        if (versions.Count == 0)
        {
            rejected.Add(string.Format(Strings.ModCatalog_Rejected_NoValidVersion, where));
            return;
        }
        folders.Add(folder!);
        mods.Add(new CatalogMod(folder!, string.IsNullOrWhiteSpace(icon) ? null : icon.Trim(), versions));
    }

    private static string? ReadGuide(JsonElement entry, string field)
    {
        string? uri = TryText(entry, field, out _);
        return IsHttps(uri) ? uri!.Trim() : null;
    }

    private static ModVersion? ReadVersion(JsonElement item, string folder, string? icon, string? guideDe, string? guideEn, HashSet<string> seen, out string? problem)
    {
        problem = null;
        if (item.ValueKind != JsonValueKind.Object) { problem = Strings.ModCatalog_Problem_NotObject; return null; }

        string? version = TryText(item, "version", out string? error);
        if (error != null) { problem = error; return null; }
        if (version == null || !VersionNumber().IsMatch(version))
        {
            problem = version == null ? Strings.ModCatalog_Problem_VersionMissing : string.Format(Strings.ModCatalog_Problem_VersionInvalid, version);
            return null;
        }
        if (!seen.Add(version)) { problem = string.Format(Strings.ModCatalog_Problem_VersionTaken, version); return null; }

        string? drive = TryText(item, "drive", out error);
        if (error != null) { problem = error; return null; }
        string? driveId = FileDownload.ParseDriveId(drive);
        if (driveId == null)
        {
            problem = drive == null ? Strings.ModCatalog_Problem_DriveMissing : Strings.ModCatalog_Problem_DriveInvalid;
            return null;
        }

        string? sha = TryText(item, "sha256", out error);
        if (error != null) { problem = error; return null; }
        if (sha != null && !Sha256Text().IsMatch(sha)) { problem = Strings.ModCatalog_Problem_ShaInvalid; return null; }

        string? amongUs = TryText(item, "amongUs", out error);
        if (error != null) { problem = error; return null; }
        string? date = TryText(item, "date", out error);
        if (error != null) { problem = error; return null; }

        var result = new ModVersion
        {
            Name = folder + " " + version,
            Folder = folder,
            Drive = driveId,
            Sha256 = sha?.ToLowerInvariant(),
            AmongUs = string.IsNullOrWhiteSpace(amongUs) ? null : amongUs.Trim(),
            Date = date,
            Icon = string.IsNullOrWhiteSpace(icon) ? null : icon.Trim(),
            GuideDe = guideDe,
            GuideEn = guideEn,
        };
        return result;
    }

    /// <summary>
    /// Why <paramref name="folder"/> does not work as a folder name, otherwise null. The value counts as a raw value letter for
    /// letter, like the previous start of the name (case counts).
    /// </summary>
    internal static string? FolderProblem(string? folder, HashSet<string> taken)
    {
        if (string.IsNullOrWhiteSpace(folder)) return Strings.ModCatalog_Problem_FolderMissing;
        if (folder.IndexOfAny(ModVersion.InvalidFileNameChars) >= 0) return Strings.ModCatalog_Problem_FolderChars;
        if (folder[0] is '.' or ' ' || folder[^1] is '.' or ' ') return Strings.ModCatalog_Problem_FolderEdges;
        if (folder.All(c => c == '.')) return Strings.ModCatalog_Problem_FolderDots;
        if (IsReservedName(folder)) return Strings.ModCatalog_Problem_FolderReserved;
        if (string.Equals(folder, OriginalFolder, StringComparison.OrdinalIgnoreCase)) return Strings.ModCatalog_Problem_FolderOriginal;
        if (taken.Contains(folder)) return Strings.ModCatalog_Problem_FolderTaken;
        // Probe: the folder name of the version must match the raw value exactly, otherwise no existing folder fits
        if (new ModVersion { Name = folder + " 1", Folder = folder }.FolderName != folder)
            return Strings.ModCatalog_Problem_FolderDiffers;
        return null;
    }

    private static bool IsReservedName(string folder)
    {
        string stem = folder.Split('.')[0].TrimEnd();
        return ReservedNames().IsMatch(stem);
    }

    // ── Links ─────────────────────────────────────────────────────────────

    private static void ReadLink(JsonElement entry, string where, HashSet<string> names, List<CatalogLink> links, List<string> rejected)
    {
        string? name = TryText(entry, "name", out string? error);
        if (error != null) { rejected.Add(string.Format(Strings.ModCatalog_Rejected, string.Format(Strings.ModCatalog_Where_LinkUnnamed, where), error)); return; }
        if (string.IsNullOrWhiteSpace(name)) { rejected.Add(string.Format(Strings.ModCatalog_Rejected_NameMissing, string.Format(Strings.ModCatalog_Where_LinkUnnamed, where))); return; }
        name = name.Trim();
        where = string.Format(Strings.ModCatalog_Where_Link, where, name);

        string? url = TryText(entry, "url", out error);
        if (error != null) { rejected.Add(string.Format(Strings.ModCatalog_Rejected, where, error)); return; }
        if (!IsHttps(url)) { rejected.Add(string.Format(Strings.ModCatalog_Rejected_UrlInvalid, where)); return; }

        string? text = TryText(entry, "text_de", out error);
        if (error != null) { rejected.Add(string.Format(Strings.ModCatalog_Rejected, where, error)); return; }
        // Optional addition: a field of the wrong kind is ignored instead of dropping the whole link
        string? textEn = TryText(entry, "text_en", out string? textEnError);
        if (textEnError != null) textEn = null;
        string? icon = TryText(entry, "icon", out error);
        if (error != null) { rejected.Add(string.Format(Strings.ModCatalog_Rejected, where, error)); return; }

        if (!names.Add(name)) { rejected.Add(string.Format(Strings.ModCatalog_Rejected_NameTaken, where)); return; }
        links.Add(new CatalogLink(name, text?.Trim() ?? "", url!.Trim(), string.IsNullOrWhiteSpace(icon) ? null : icon.Trim(),
                                 string.IsNullOrWhiteSpace(textEn) ? null : textEn.Trim()));
    }

    /// <summary>An absolute <c>https://</c> address with a host name (also checked once more when opening).</summary>
    public static bool IsHttps(string? url) =>
        !string.IsNullOrWhiteSpace(url)
        && Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri? uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && uri.Host.Length > 0;

    // ── JSON helpers ──────────────────────────────────────────────────────

    /// <summary>Field with the key case-insensitive; with a duplicate key the first one wins.</summary>
    private static bool TryGet(JsonElement obj, string name, out JsonElement value)
    {
        foreach (JsonProperty p in obj.EnumerateObject())
        {
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = p.Value;
                return true;
            }
        }
        value = default;
        return false;
    }

    /// <summary>Text of a field: null if it is missing or <c>null</c>; another type is an error.</summary>
    private static string? TryText(JsonElement obj, string name, out string? error)
    {
        error = null;
        if (!TryGet(obj, name, out JsonElement value) || value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind == JsonValueKind.String) return value.GetString();
        error = string.Format(Strings.ModCatalog_Problem_FieldNotText, name);
        return null;
    }

    [GeneratedRegex(@"^[0-9]+(\.[0-9]+)*\z")]
    private static partial Regex VersionNumber();

    [GeneratedRegex(@"^[0-9A-Fa-f]{64}\z")]
    private static partial Regex Sha256Text();

    [GeneratedRegex(@"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])\z", RegexOptions.IgnoreCase)]
    private static partial Regex ReservedNames();
}

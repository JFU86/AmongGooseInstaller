using AmongGooseInstaller.Core;
using AmongGooseInstaller.Core.Data;
using AmongGooseInstaller.Core.Mods;
using AmongGooseInstaller.Core.Net;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.App.Services;

/// <summary>
/// The <c>mods.json</c> from GitHub: versions of all mods and
/// links into the web. If loading fails, the last loaded list stays (initially empty, without links);
/// installed mods can still be started.
/// </summary>
public sealed class ModCatalogService(LauncherContext ctx)
{
    public IReadOnlyList<ModVersion> Versions { get; private set; } = [];

    /// <summary>
    /// Links of the last loaded list; <c>null</c> as long as no list has ever been loaded (then the
    /// built-in line applies). A loaded list without links yields an empty list.
    /// </summary>
    public IReadOnlyList<CatalogLink>? Links { get; private set; }

    /// <summary>
    /// Loads <c>mods.json</c>. Throws on network errors, <see cref="FeedRefusedException"/> (GitHub does not hand out the
    /// file) and <see cref="ModCatalogException"/> (file broken); the caller reports these separately. The last two
    /// cases and every skipped entry are in the log.
    /// </summary>
    public async Task<IReadOnlyList<ModVersion>> LoadAsync(CancellationToken cancel = default)
    {
        ModCatalog catalog;
        try
        {
            catalog = await Task.Run(() => ModCatalog.LoadAsync(ctx.Core.Download, cancel), cancel);
        }
        catch (Exception ex) when (ex is FeedRefusedException or ModCatalogException)
        {
            ctx.Core.Log.Write(string.Format(Strings.Log_ModsJsonLoadFailed, ex.GetType().Name, PlainError.Details(ex)));
            throw;
        }
        foreach (string line in catalog.Rejected) ctx.Core.Log.Write("mods.json: " + line);
        Versions = catalog.Versions;
        Links = catalog.Links;
        return Versions;
    }
}

/// <summary>
/// Mod list of the "Spielen" tab and questions about installed copies. The list is built in the
/// background because sizes and game versions read files.
/// </summary>
public sealed class ModListService(LauncherCore core)
{
    /// <summary>
    /// Original first, then the mods by name: those of <c>mods.json</c> and installed mods without an entry (e.g. before
    /// the list has loaded or without internet). By name, so the rows keep their place when the list arrives.
    /// </summary>
    public IReadOnlyList<ModEntry> Build(IReadOnlyList<ModVersion> versions, bool steamInstalled, string? originalExe)
    {
        var entries = new List<ModEntry> { ModEntry.CreateOriginal(steamInstalled, originalExe) };
        // The first version of a mod in mods.json is its newest
        var newest = new Dictionary<string, ModVersion>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in versions) newest.TryAdd(v.FolderName, v);

        var mods = newest.Keys.Concat(KnownMods()).Distinct(StringComparer.OrdinalIgnoreCase)
                              .OrderBy(m => m, StringComparer.OrdinalIgnoreCase);
        foreach (string mod in mods)
            entries.Add(ModEntry.Create(core, mod, newest.GetValueOrDefault(mod)));
        return entries;
    }

    public Task<IReadOnlyList<ModEntry>> BuildAsync(IReadOnlyList<ModVersion> versions, bool steamInstalled, string? originalExe) =>
        Task.Run(() => Build(versions, steamInstalled, originalExe));

    /// <summary>Names of the mods of which at least one copy is installed.</summary>
    public IEnumerable<string> KnownMods() =>
        core.State.Folders()
            .Where(f => core.Steam.TryFindModExe(f) != null)
            .Select(f => core.State.Get(f)?.ModKey)
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>Installed copies of a mod whose folder exists (newest first).</summary>
    public List<InstalledMod> PresentCopies(ModVersion version) =>
        core.State.CopiesOf(version.FolderName).Where(c => core.Steam.TryFindModExe(c.Folder) != null).ToList();

    /// <summary>Installed copy of exactly this version or null.</summary>
    public InstalledMod? InstalledCopy(ModVersion version) =>
        core.State.CopiesOf(version.FolderName)
            .FirstOrDefault(c => c.Name == version.Name && core.Steam.TryFindModExe(c.Folder) != null);

    /// <summary>Folder in which a copy lies, or null.</summary>
    public string? RootOfCopy(InstalledMod copy)
    {
        string? dir = core.Steam.FindModFolder(copy.Folder);
        return dir == null ? null : Path.GetDirectoryName(dir);
    }

    /// <summary>
    /// Entry in installed.json whose folder no longer exists (deleted or drive removed); remove it before a
    /// fresh installation under the same folder name - otherwise it would point to the old location.
    /// </summary>
    public void DropStaleEntry(string folder)
    {
        if (core.State.Get(folder) != null && core.Steam.FindModFolder(folder) == null)
            core.State.Remove(folder);
    }
}

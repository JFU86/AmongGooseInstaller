using System.Collections.ObjectModel;
using AmongGooseInstaller.App.Services;
using AmongGooseInstaller.Core.Data;
using AmongGooseInstaller.Core.Mods;
using AmongGooseInstaller.Core.Steam;
using AmongGooseInstaller.Core.Text;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AmongGooseInstaller.App.ViewModels;

/// <summary>
/// "Spielen" tab: mod list, empty text, "Einrichten" notice. The flows themselves live in the services.
/// </summary>
public sealed partial class PlayViewModel : ObservableObject
{
    public const string SteamDetailsUri = "steam://nav/games/details/" + SteamLibrary.AmongUsAppId;

    private readonly LauncherContext _ctx;
    private readonly ModCatalogService _catalog;
    private readonly GameLaunchService _launch;
    private readonly InstallService _install;
    private readonly ProfileService _profile;
    private readonly UninstallService _uninstall;
    private readonly Action<ModEntry, bool> _goInstall;
    private readonly Func<Task> _refreshAsync;
    private readonly Action<CatalogLink> _openLink;

    public PlayViewModel(LauncherContext ctx, ModCatalogService catalog, GameLaunchService launch, InstallService install,
                         ProfileService profile, UninstallService uninstall, Action<ModEntry, bool> goInstall, Func<Task> refreshAsync,
                         Action<CatalogLink>? openLink = null)
    {
        _ctx = ctx;
        _catalog = catalog;
        _launch = launch;
        _install = install;
        _profile = profile;
        _uninstall = uninstall;
        _goInstall = goInstall;
        _refreshAsync = refreshAsync;
        _openLink = openLink ?? (_ => { });
        Links = [new LinkRowViewModel(FallbackLink, _openLink)];
        ctx.Busy.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(BusyState.IsBusy)) return;
            foreach (var row in Rows) row.NotifyBusy();
        };
    }

    /// <summary>Original first, then the version list, then installed mods without an entry.</summary>
    public ObservableCollection<ModRowViewModel> Rows { get; } = [];

    /// <summary>
    /// The built-in row as long as no <c>mods.json</c> has been loaded. Once a list has been loaded,
    /// its links apply (even none); a failed reload keeps the last loaded ones.
    /// </summary>
    public static CatalogLink FallbackLink =>
        new("Shadow Saloon", Strings.Play_FallbackLinkText, "https://shadowsaloon.net", "saloon");

    /// <summary>Links to the web below the mod rows, in the order of <c>mods.json</c>.</summary>
    public ObservableCollection<LinkRowViewModel> Links { get; }

    /// <summary>Only the original in the list.</summary>
    [ObservableProperty]
    public partial bool ShowEmpty { get; private set; }

    [ObservableProperty]
    public partial string EmptyText { get; private set; } = "";

    /// <summary>
    /// From the start until the first rows arrive: the list shows a loading animation instead of the link rows
    /// alone (reading the install state and finding Steam takes a moment).
    /// </summary>
    [ObservableProperty]
    public partial bool IsStarting { get; private set; } = true;

    /// <summary>Take over new rows; <paramref name="loading"/>: the version list is loading right now.</summary>
    public void Apply(IReadOnlyList<ModEntry> entries, bool loading)
    {
        IsStarting = false;
        Rows.Clear();
        foreach (var e in entries)
            Rows.Add(new ModRowViewModel(this, _ctx.Busy, e, !e.IsOriginal && InstallService.ReinstallVersion(e, _catalog.Versions) != null));
        ShowEmpty = entries.Count == 1;
        EmptyText = loading
            ? Strings.Play_Loading
            : Strings.Play_Empty;
    }

    /// <summary>
    /// Take over the links from the most recently loaded list; <c>null</c> = no list has ever been loaded, then
    /// the built-in row stays.
    /// </summary>
    public void ApplyLinks(IReadOnlyList<CatalogLink>? links)
    {
        var wanted = links ?? [FallbackLink];
        // Do not rebuild if nothing is different (otherwise tab focus would not stay on the row)
        if (Links.Count == wanted.Count && Links.Zip(wanted).All(p => p.First.Link == p.Second)) return;
        Links.Clear();
        foreach (var link in wanted) Links.Add(new LinkRowViewModel(link, _openLink));
    }

    internal bool OpenUri(string uri) => _ctx.OpenUri(uri);

    internal void GoInstall(ModRowViewModel row, bool addCopy) => _goInstall(row.Entry, addCopy);

    /// <summary>"Starten": the original via Steam, a mod with its selected copy.</summary>
    internal Task PlayAsync(ModRowViewModel row) => _ctx.Crash.Guard(() =>
    {
        var mod = row.Entry;
        return mod.IsOriginal
            ? _launch.LaunchAsync(null, GameLaunchService.OriginalName)
            : _launch.LaunchAsync(mod.SelectedFolder, mod.HasVersions ? $"{mod.DisplayName} {mod.SelectedLabel}" : mod.DisplayName);
    });

    /// <summary>"Spieldateien ansehen": folder of Among Us.exe in the file manager (also during the game).</summary>
    internal Task ShowFilesAsync(ModRowViewModel row) => _ctx.Crash.Guard(async () =>
    {
        var mod = row.Entry;
        try
        {
            string? exe = await Task.Run(() => mod.IsOriginal ? _ctx.Core.Steam.TryFindOriginalExe() : _ctx.Core.Steam.TryFindModExe(mod.SelectedFolder));
            if (exe == null)
            {
                if (!_ctx.IsBusy) await _refreshAsync();
                _ctx.Status.Set(StatusKind.Error, 0, string.Format(Strings.Play_FilesNotFound, mod.DisplayName));
                return;
            }
            _ctx.Core.Platform.Shell.OpenFolder(Path.GetDirectoryName(exe)!);
        }
        catch (Exception ex)
        {
            _ctx.Status.ShowError(Strings.Play_FilesNotOpened, ex);
        }
    });

    internal Task ReinstallAsync(ModRowViewModel row) =>
        _ctx.Crash.Guard(() => row.ReinstallEnabled ? _install.ReinstallAsync(row.Entry, _catalog.Versions) : Task.CompletedTask);

    internal Task RepairAsync(ModRowViewModel row) => _ctx.Crash.Guard(() => _profile.ResetAsync(row.Entry));

    internal Task UninstallAsync(ModRowViewModel row) => _ctx.Crash.Guard(() => _uninstall.UninstallAsync(row.Entry));

    /// <summary>Version menu: remember the copy; the list only follows if nothing is running right now.</summary>
    internal Task SelectCopyAsync(ModRowViewModel row, InstalledMod copy) => _ctx.Crash.Guard(async () =>
    {
        _ctx.Core.State.Select(row.Entry.FolderName, copy.Folder);
        if (!_ctx.IsBusy) await _refreshAsync();
    });
}

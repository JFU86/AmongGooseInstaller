using AmongGooseInstaller.App.Services;
using AmongGooseInstaller.Core.Mods;
using AmongGooseInstaller.Core.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AmongGooseInstaller.App.ViewModels;

/// <summary>
/// Header area: Steam chip, version, links to the web, gear. The chip follows the <see cref="SteamWatcher"/>. The links come from <c>mods.json</c>
/// (Shadow Saloon first); until a list is loaded, the built-in row applies (<see cref="PlayViewModel.FallbackLink"/>).
/// </summary>
public sealed partial class HeaderViewModel : ObservableObject
{
    private readonly LauncherContext _ctx;
    private readonly Action _openSettings;

    public HeaderViewModel(LauncherContext ctx, SteamWatcher steam, Action openSettings)
    {
        _ctx = ctx;
        _openSettings = openSettings;
        steam.ChipChanged += () =>
        {
            SteamChipKind = steam.ChipKind;
            SteamChipText = steam.ChipText;
        };
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSteamStarting))]
    public partial SteamChipKind SteamChipKind { get; private set; } = SteamChipKind.NotRunning;

    [ObservableProperty]
    public partial string SteamChipText { get; private set; } = "";

    /// <summary>Dot in the chip blinks (0.9 s there and back).</summary>
    public bool IsSteamStarting => SteamChipKind == SteamChipKind.Starting;

    /// <summary>" · v2.0.0 · Windows" after the title, set on load.</summary>
    [ObservableProperty]
    public partial string VersionText { get; set; } = "";

    /// <summary>Operating system of this build in the subtitle (a product name, the same in every language).</summary>
    public static string OsName => OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsLinux() ? "Linux" : "macOS";

    /// <summary>
    /// Open a link: only the browser, the launcher stays open (no Steam, no minimizing). The address is checked
    /// for <c>https://</c> once more here, even if the <c>mods.json</c> reader already did.
    /// </summary>
    public void OpenLink(CatalogLink link)
    {
        if (!ModCatalog.IsHttps(link.Url))
        {
            _ctx.Status.Set(StatusKind.Error, 0, $"{string.Format(Strings.Header_LinkNotOpened, link.Name)}\n{StatusViewModel.Sub}{Strings.Header_LinkNotHttps}");
            return;
        }
        if (_ctx.OpenUri(link.Url.Trim()))
            _ctx.Status.Set(StatusKind.Success, 100, string.Format(Strings.Header_LinkOpened, link.Name));
    }

    /// <summary>Gear (name "Einstellungen").</summary>
    [RelayCommand]
    private void OpenSettings() => _openSettings();
}

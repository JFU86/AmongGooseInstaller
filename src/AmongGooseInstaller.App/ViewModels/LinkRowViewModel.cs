using AmongGooseInstaller.Core.Mods;
using AmongGooseInstaller.Core.Text;
using CommunityToolkit.Mvvm.Input;

namespace AmongGooseInstaller.App.ViewModels;

/// <summary>
/// A link row in the "Spielen" tab: same layout as a mod row, "Öffnen"
/// starts the browser. Button name "{name} im Browser öffnen", tooltip "{address without https://} im Browser öffnen",
/// label "WEBSEITE".
/// </summary>
public sealed partial class LinkRowViewModel(CatalogLink link, Action<CatalogLink> open)
{
    private const string Https = "https://";

    public CatalogLink Link { get; } = link;
    public string Name => Link.Name;
    public string Text => Link.LocalizedText;
    public string Tag => Strings.LinkRow_Tag;
    public string AutomationName => string.Format(Strings.LinkRow_OpenInBrowser, Link.Name);

    /// <summary>Address without the leading "https://".</summary>
    public string Tooltip
    {
        get
        {
            string url = Link.Url.Trim();
            if (url.StartsWith(Https, StringComparison.OrdinalIgnoreCase)) url = url[Https.Length..];
            return string.Format(Strings.LinkRow_OpenInBrowser, url);
        }
    }

    /// <summary>Built-in image "saloon"; any other key (or none) shows a generic web symbol.</summary>
    public bool HasSaloonImage => string.Equals(Link.Icon, "saloon", StringComparison.OrdinalIgnoreCase);

    public bool HasGenericIcon => !HasSaloonImage;

    [RelayCommand]
    private void Open() => open(Link);
}

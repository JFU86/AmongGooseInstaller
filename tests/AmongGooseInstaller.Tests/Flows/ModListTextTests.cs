using AmongGooseInstaller.App.Services;
using AmongGooseInstaller.App.ViewModels;
using AmongGooseInstaller.Core.Mods;
using AmongGooseInstaller.Core.Net;

namespace AmongGooseInstaller.Tests.Flows;

/// <summary>Texts for the mod list: error cases, Among Us version, image key.</summary>
public class ModListTextTests
{
    private static readonly string Sub = StatusViewModel.Sub.ToString();

    [Fact]
    public void Feed_Refused_Has_Its_Own_Text()
    {
        Assert.Equal($"Die Mod-Liste lässt sich gerade nicht laden.\n{Sub}Bitte später noch einmal versuchen. Installierte Mods kannst du trotzdem starten.",
                     MainViewModel.ManifestErrorText(new FeedRefusedException("Antwort 429")));
    }

    [Fact]
    public void A_Broken_File_Has_Its_Own_Text()
    {
        Assert.Equal($"Die Mod-Liste auf dem Server ist fehlerhaft.\n{Sub}Installierte Mods kannst du trotzdem starten. Versuche es später noch einmal.",
                     MainViewModel.ManifestErrorText(new ModCatalogException("no JSON")));
    }

    [Fact]
    public void A_Server_Error_Says_Try_Later()
    {
        string text = MainViewModel.ManifestErrorText(new HttpRequestException("x", null, System.Net.HttpStatusCode.BadGateway));

        Assert.StartsWith("Der Server antwortet gerade nicht richtig.", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Internetverbindung", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Anything_Else_Keeps_The_Old_Network_Text()
    {
        string text = MainViewModel.ManifestErrorText(new HttpRequestException("weg"));

        Assert.StartsWith("Keine Verbindung zum Mod-Server.", text, StringComparison.Ordinal);
        Assert.Contains("prüfe deine Internetverbindung", text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_Available_Text_Names_The_Among_Us_Version_Only_When_The_List_Has_It()
    {
        Assert.Equal("Version 4.8.1 verfügbar · Among Us 2026.12.1",
                     ModEntry.AvailableText(new ModVersion { Name = "Mod 4.8.1", Folder = "Mod", AmongUs = "2026.12.1" }));
        Assert.Equal("Version 4.8.1 verfügbar", ModEntry.AvailableText(new ModVersion { Name = "Mod 4.8.1", Folder = "Mod" }));
        Assert.Equal("Version 4.8.1 verfügbar", ModEntry.AvailableText(new ModVersion { Name = "Mod 4.8.1", Folder = "Mod", AmongUs = "  " }));
    }

    [Theory]
    [InlineData("Irgendeine Mod", "tor", "tor.png")]
    [InlineData("Irgendeine Mod", "GMIA", "gmia.png")]
    [InlineData("Irgendeine Mod", "unbekannt", null)]
    [InlineData("Irgendeine Mod", null, null)]
    [InlineData("Irgendeine Mod", "https://example.org/bild.png", null)]   // never an image from the network
    [InlineData("Among Us The Other Roles", null, "tor.png")]                // without a key the table folder → image applies
    [InlineData("Among Us The Other Roles", "gmia", "gmia.png")]             // the key takes precedence
    public void The_Icon_Key_Picks_A_Built_In_Image(string folder, string? key, string? expected) =>
        Assert.Equal(expected, ModEntry.IconFor(folder, key));
}

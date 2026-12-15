using AmongGooseInstaller.App.Services;
using AmongGooseInstaller.Core.Mods;

namespace AmongGooseInstaller.Tests.Flows;

/// <summary>Order of the mod rows: by name, before and after the list has loaded, so no row jumps.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public class ModOrderTests
{
    private static readonly ModVersion Tor = new() { Name = "Among Us The Other Roles 4.8.1", Folder = "Among Us The Other Roles", Drive = "order-tor" };
    private static readonly ModVersion Gmia = Flow.Gmia141;
    private static readonly ModVersion Zeta = new() { Name = "Among Us Zeta 1.0.0", Folder = "Among Us Zeta", Drive = "order-zeta" };

    [Fact]
    public Task Mods_Are_Sorted_By_Name_Before_And_After_The_List_Has_Loaded() => UiThread.Run(() =>
    {
        using var flow = new Flow();
        // installed.json lists GMIA before TOR, mods.json lists Zeta first
        flow.InstalledMod(Gmia.Folder!, Gmia);
        flow.InstalledMod(Tor.Folder!, Tor);
        var list = new ModListService(flow.Test.Core);

        var before = list.Build([], steamInstalled: false, originalExe: null).Skip(1).Select(e => e.FolderName);
        var after = list.Build([Zeta, Gmia, Tor], steamInstalled: false, originalExe: null).Skip(1).Select(e => e.FolderName);

        Assert.Equal(["Among Us The Other Roles", "Among Us The Other Roles GMIA"], before);
        Assert.Equal(["Among Us The Other Roles", "Among Us The Other Roles GMIA", "Among Us Zeta"], after);
    });
}

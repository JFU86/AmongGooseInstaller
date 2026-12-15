using AmongGooseInstaller.App.Services;
using AmongGooseInstaller.App.ViewModels;
using AmongGooseInstaller.Core.Data;
using AmongGooseInstaller.Core.Mods;

namespace AmongGooseInstaller.Tests.Flows;

/// <summary>Pure decisions without disk and window: start and path when installing.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public class DecisionTests
{
    private static readonly Version Current = new(2, 0, 0);

    private static StartupFacts Facts(string[]? args = null, bool updateFile = false, bool installedCopy = false, bool registered = false,
                                      bool installedExists = false, Version? installed = null, int declines = 0, bool shouldAsk = true) =>
        new(args ?? [], updateFile, installedCopy, registered, installedExists, installed, Current, declines, shouldAsk);

    [Fact]
    public void Startup_Uninstall_Argument_Wins_Over_Everything()
    {
        var d = StartupCoordinator.Decide(Facts(["--uninstall", "--after-setup", "x", "1"], updateFile: true, installedCopy: true));
        Assert.Equal(StartupStep.Uninstall, d.Step);
    }

    [Fact]
    public void Startup_After_Setup_Carries_Old_Exe_And_Pid()
    {
        var d = StartupCoordinator.Decide(Facts(["--after-setup", @"C:\Downloads\Alt.exe", "4711"], installedCopy: true, registered: true));
        Assert.Equal(new StartupDecision(StartupStep.AfterSetup, @"C:\Downloads\Alt.exe", "4711"), d);
    }

    [Fact]
    public void Startup_Update_File_Is_Never_Set_Up() =>
        Assert.Equal(StartupStep.None, StartupCoordinator.Decide(Facts(updateFile: true, registered: true)).Step);

    [Theory]
    [InlineData(true, StartupStep.RefreshRegistration)]
    [InlineData(false, StartupStep.None)]
    public void Startup_Installed_Copy_Only_Refreshes_The_Apps_Entry(bool registered, StartupStep expected) =>
        Assert.Equal(expected, StartupCoordinator.Decide(Facts(installedCopy: true, registered: registered, installedExists: true)).Step);

    [Fact]
    public void Startup_Older_Installed_Copy_Gets_The_Newer_Offer()
    {
        var d = StartupCoordinator.Decide(Facts(installedExists: true, installed: new Version(1, 3, 0), registered: true));
        Assert.Equal(StartupStep.OfferNewerCopy, d.Step);
        Assert.Equal(new Version(1, 3, 0), d.Installed);
    }

    [Theory]
    [InlineData("2.0.0")]
    [InlineData("2.1.0")]
    [InlineData(null)]
    public void Startup_Same_Or_Newer_Or_Unknown_Installed_Copy_Asks_Nothing(string? installed) =>
        Assert.Equal(StartupStep.None, StartupCoordinator.Decide(Facts(installedExists: true,
            installed: installed == null ? null : Version.Parse(installed))).Step);

    [Fact]
    public void Startup_Apps_Entry_Without_Exe_Offers_Setup_Again() =>
        Assert.Equal(StartupStep.OfferSetupAgain, StartupCoordinator.Decide(Facts(registered: true)).Step);

    [Theory]
    [InlineData(0, true, StartupStep.Welcome)]
    [InlineData(0, false, StartupStep.Welcome)]
    [InlineData(1, true, StartupStep.OfferSetup)]
    [InlineData(3, false, StartupStep.ShowHint)]
    public void Startup_First_Start_Welcome_Then_Dialog_Then_Hint(int declines, bool shouldAsk, StartupStep expected) =>
        Assert.Equal(expected, StartupCoordinator.Decide(Facts(declines: declines, shouldAsk: shouldAsk)).Step);

    // ── Paths when installing ─────────────────────────────────────────────

    private static InstalledMod Copy(string folder, ModVersion v) => new() { Folder = folder, Name = v.Name, Mod = Flow.ModFolder };

    private static InstallFacts Install(IReadOnlyList<InstalledMod> copies, bool choice = false, bool add = false, string? replace = null,
                                        string? root = null, string? picked = null, bool plainExists = false, ModVersion? version = null) =>
        new(version ?? Flow.Gmia141, copies, choice, add, replace, root, picked, true, plainExists);

    [Fact]
    public void Way_Same_Version_Reinstalls_In_Its_Folder_Without_Shortcut()
    {
        var plan = InstallViewModel.ChooseWay(Install([Copy("Kopie", Flow.Gmia141)], picked: @"D:\Mods"));
        Assert.Equal(new InstallPlan(InstallWay.Reinstall, "Kopie", null, false), plan);
    }

    [Fact]
    public void Way_Add_Uses_The_Plain_Name_When_Free_And_Takes_The_Settings_Of_The_Newest_Copy()
    {
        string numbered = Flow.ModFolder + " 1.4.0";
        var plan = InstallViewModel.ChooseWay(Install([Copy(numbered, Flow.Gmia140)], choice: true, add: true, root: @"D:\Mods", picked: @"D:\Mods"));
        Assert.Equal(new InstallPlan(InstallWay.AddCopy, Flow.ModFolder, @"D:\Mods", true, numbered, DropStale: Flow.ModFolder,
                                     RememberRoot: true, RememberedRoot: @"D:\Mods"), plan);
    }

    [Fact]
    public void Way_Add_Numbers_The_Folder_When_The_Plain_Name_Is_Taken()
    {
        var byCopy = InstallViewModel.ChooseWay(Install([Copy(Flow.ModFolder, Flow.Gmia140)], choice: true, add: true));
        Assert.Equal(InstallWay.AddCopy, byCopy.Way);
        Assert.Equal(Flow.ModFolder + " 1.4.1", byCopy.Folder);
        Assert.Equal(Flow.ModFolder, byCopy.ConfigFrom);

        var byDisk = InstallViewModel.ChooseWay(Install([Copy(Flow.ModFolder + " 1.4.0", Flow.Gmia140)], choice: true, add: true, plainExists: true));
        Assert.Equal(Flow.ModFolder + " 1.4.1", byDisk.Folder);
    }

    [Fact]
    public void Way_Replacing_A_Numbered_Copy_Renames_It_To_The_New_Number()
    {
        string numbered = Flow.ModFolder + " 1.4.0";
        var plan = InstallViewModel.ChooseWay(Install([Copy(numbered, Flow.Gmia140)], choice: true, replace: numbered, root: @"D:\Mods"));
        Assert.Equal(new InstallPlan(InstallWay.ReplaceRenamed, Flow.ModFolder + " 1.4.1", @"D:\Mods", false, ReplaceFolder: numbered), plan);
    }

    [Fact]
    public void Way_Replacing_The_Plain_Copy_Overwrites_It_In_Place()
    {
        var plan = InstallViewModel.ChooseWay(Install([Copy(Flow.ModFolder, Flow.Gmia140)], choice: true, replace: Flow.ModFolder, root: @"D:\Mods"));
        Assert.Equal(new InstallPlan(InstallWay.Install, null, null, true), plan);   // location stays the existing folder
    }

    [Fact]
    public void Way_First_Install_Goes_To_The_Chosen_Place_And_Remembers_A_Picked_One()
    {
        var plan = InstallViewModel.ChooseWay(Install([], root: @"D:\Mods Ä", picked: @"D:\Mods Ä"));
        Assert.Equal(new InstallPlan(InstallWay.Install, null, @"D:\Mods Ä", true, DropStale: Flow.ModFolder,
                                     RememberRoot: true, RememberedRoot: @"D:\Mods Ä"), plan);

        var proposed = InstallViewModel.ChooseWay(Install([]));
        Assert.False(proposed.RememberRoot);
        Assert.Null(proposed.Root);
    }

    [Fact]
    public void Way_Replacing_The_Plain_Copy_From_A_Picked_Place_Remembers_That_Place()
    {
        // The copy without a number stays at its location (Root null), but what is remembered is the
        // chosen location of the row "Speicherort" – not null
        var plan = InstallViewModel.ChooseWay(Install([Copy(Flow.ModFolder, Flow.Gmia140)], choice: false, root: @"E:\Mods", picked: @"E:\Mods"));
        Assert.Equal(InstallWay.Install, plan.Way);
        Assert.Null(plan.Root);
        Assert.True(plan.RememberRoot);
        Assert.Equal(@"E:\Mods", plan.RememberedRoot);

        // "Zurück zum Steam-Ordner": the suggestion is chosen (location null) – null is remembered, so it is deleted
        var back = InstallViewModel.ChooseWay(Install([], root: null, picked: @"C:\Steam\steamapps\common"));
        Assert.True(back.RememberRoot);
        Assert.Null(back.RememberedRoot);
    }

    [Fact]
    public void Copy_Choice_Texts_Follow_The_Installed_Versions()
    {
        Assert.Equal(new CopyChoice(false, "Installieren"), InstallViewModel.DescribeCopyChoice(Flow.Gmia141, [], null, 0, false));
        Assert.Equal(new CopyChoice(false, "Neu installieren"),
            InstallViewModel.DescribeCopyChoice(Flow.Gmia141, [Copy(Flow.ModFolder, Flow.Gmia141)], null, 0, false));

        var one = InstallViewModel.DescribeCopyChoice(Flow.Gmia141, [Copy(Flow.ModFolder, Flow.Gmia140)], null, 300L * 1024 * 1024, true);
        Assert.True(one.Visible);
        Assert.Equal("Du hast schon Version 1.4.0.", one.Lead);
        Assert.Equal("1.4.0 ersetzen", one.ReplaceText);
        Assert.Equal("Zusätzlich installieren", one.ButtonText);
        Assert.Equal("Beide Versionen bleiben spielbar. Braucht etwa 300 MB mehr Platz.", one.AddSub);
        Assert.Equal(Flow.ModFolder, one.ReplaceTarget);

        var v139 = new ModVersion { Name = "Among Us The Other Roles GMIA 1.3.9" };
        var v138 = new ModVersion { Name = "Among Us The Other Roles GMIA 1.3.8" };
        var three = InstallViewModel.DescribeCopyChoice(Flow.Gmia141,
            [Copy(Flow.ModFolder, Flow.Gmia140), Copy("B", v139), Copy("C", v138)], "B", 0, false);
        Assert.Equal("Du hast schon die Versionen 1.4.0, 1.3.9 und 1.3.8.", three.Lead);
        Assert.Equal("1.3.9 ersetzen", three.ReplaceText);
        Assert.Equal("Installieren", three.ButtonText);
    }

    [Fact]
    public void Steam_Wait_Text_Turns_To_Sign_In_After_Five_Seconds_Of_A_Running_Steam()
    {
        Assert.Equal("Steam wird gestartet …\n\u0001TOR startet, sobald Steam bereit ist (4 s von 60 s).", GameLaunchService.SteamWaitText("TOR", 4, true));
        Assert.StartsWith("Warte auf die Steam-Anmeldung …\n\u0001Melde dich", GameLaunchService.SteamWaitText("TOR", 5, true), StringComparison.Ordinal);
        Assert.StartsWith("Steam wird gestartet …", GameLaunchService.SteamWaitText("TOR", 30), StringComparison.Ordinal);
    }
}

using AmongGooseInstaller.Core.Platform;
using AmongGooseInstaller.Core.Platform.Windows;
using AmongGooseInstaller.Core.Text;
using Microsoft.Win32;

namespace AmongGooseInstaller.Tests.Core;

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public class SteamAndRegistryTests
{
    /// <summary>Steam in the test folder: default library plus a second one from libraryfolders.vdf.</summary>
    private static (string Steam, string Second) FakeSteamFolders(TestCore core, bool originalInSecond)
    {
        string steam = Path.Combine(core.Root, "Steam");
        string second = Path.Combine(core.Root, "Bibliothek Ä");
        Directory.CreateDirectory(Path.Combine(steam, "steamapps", "common"));
        Directory.CreateDirectory(Path.Combine(second, "steamapps", "common"));
        File.WriteAllText(Path.Combine(steam, "steam.exe"), "");
        File.WriteAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"),
            "\"libraryfolders\"\n{\n\t\"0\"\n\t{\n\t\t\"path\"\t\t\"" + steam.Replace("\\", "\\\\") + "\"\n\t}\n" +
            "\t\"1\"\n\t{\n\t\t\"PATH\"\t\t\"" + second.Replace("\\", "\\\\") + "\"\n\t}\n" +
            "\t\"2\"\n\t{\n\t\t\"path\"\t\t\"" + Path.Combine(core.Root, "missing").Replace("\\", "\\\\") + "\"\n\t}\n}\n");
        if (originalInSecond)
        {
            string game = Path.Combine(second, "steamapps", "common", "Among Us");
            Directory.CreateDirectory(game);
            File.WriteAllText(Path.Combine(game, "Among Us.exe"), "");
            File.WriteAllText(Path.Combine(second, "steamapps", "appmanifest_945360.acf"), "");
        }
        core.Steam.InstallPath = steam;
        return (steam, second);
    }

    [Fact]
    public void Libraries_Original_Game_And_Mod_Folders_Are_Found()
    {
        using var core = new TestCore();
        var (steam, second) = FakeSteamFolders(core, originalInSecond: true);
        var library = core.Core.Steam;

        Assert.Equal([steam, second], library.Libraries());
        Assert.True(library.IsSteamInstalled());
        Assert.Equal(Path.Combine(second, "steamapps", "common", "Among Us", "Among Us.exe"), library.TryFindOriginalExe());
        Assert.Equal(Path.Combine(second, "steamapps", "common"), library.DefaultModRoot());
        Assert.True(library.IsInSteamLibrary(Path.Combine(second, "steamapps", "common", "x")));
        Assert.False(library.IsInSteamLibrary(Path.Combine(core.Root, "Bibliothek")));

        string modDir = library.FindInstallPath("TOR");
        Assert.Equal(Path.Combine(second, "steamapps", "common", "TOR"), modDir);
        Assert.True(Directory.Exists(modDir));
        Assert.Equal(modDir, library.FindModFolder("TOR"));
        Assert.Null(library.TryFindModExe("TOR"));
        Assert.Null(library.FindModFolder("Among Us"));    // never the original
        Assert.Null(library.FindModFolder(@"..\Steam"));
        Assert.Null(library.FindModFolder("a:b"));
        Assert.Null(library.FindModFolder(" "));
    }

    [Fact]
    public void Without_Steam_The_Messages_Of_Version_1_Appear()
    {
        using var core = new TestCore();
        var library = core.Core.Steam;
        Assert.Empty(library.Libraries());
        Assert.False(library.IsSteamInstalled());
        Assert.Null(library.DefaultModRoot());
        Assert.Null(library.TryFindOriginalExe());
        var ex = Assert.Throws<PlainException>(() => library.FindInstallPath("TOR"));
        Assert.Equal("Steam wurde nicht gefunden. Ist Steam installiert?", ex.Message);
        Assert.Equal("Kein Steam-Eintrag in der Registry.", ex.Details);
        Assert.Equal(Path.Combine(core.Root, "eigen", "TOR"), library.FindInstallPath("TOR", Path.Combine(core.Root, "eigen")));
    }

    [Fact]
    public void Steam_Is_Started_And_Waited_For()
    {
        using var core = new TestCore();
        var (steam, _) = FakeSteamFolders(core, originalInSecond: false);
        core.Core.Steam.PollInterval = TimeSpan.FromMilliseconds(10);

        core.Steam.Ready = true;
        core.Core.Steam.EnsureSteamReady(5, TestContext.Current.CancellationToken, null);
        Assert.Empty(core.Steam.Started);

        core.Steam.Ready = false;
        core.Steam.ProcessRunning = true;
        var ex = Assert.Throws<PlainException>(() => core.Core.Steam.EnsureSteamReady(0, TestContext.Current.CancellationToken, null));
        Assert.StartsWith("Steam ist offen, aber du bist noch nicht angemeldet.", ex.Message, StringComparison.Ordinal);
        Assert.Equal("Steam nach 0 s nicht bereit.", ex.Details);
        Assert.Equal(Path.Combine(steam, "steam.exe") + "|" + steam, Assert.Single(core.Steam.Started));

        core.Steam.ProcessRunning = false;
        Assert.StartsWith("Steam startet nicht.", Assert.Throws<PlainException>(() =>
            core.Core.Steam.EnsureSteamReady(0, TestContext.Current.CancellationToken, null)).Message, StringComparison.Ordinal);

        using var cancel = new CancellationTokenSource();
        int ticks = 0;
        Assert.Throws<OperationCanceledException>(() =>
            core.Core.Steam.EnsureSteamReady(60, cancel.Token, (_, _) => { if (++ticks == 3) cancel.Cancel(); }));
    }

    [Fact]
    public void Test_Root_Uses_The_Test_Registry_Key()
    {
        using var temp = new TempFolder();
        Assert.Equal(WindowsAppRegistration.TestKey,
            ((WindowsAppRegistration)PlatformServices.CreateDefault(new WindowsPlatformPaths(temp.Path)).Registration).KeyPath);
    }
}

/// <summary>Writes to the registry, only under HKCU\Software\AmongUsModLauncherTest, everything is removed afterwards.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
[Collection(EnvironmentCollection.Name)]
public class AppRegistrationTests
{
    private const string TestParent = @"Software\AmongUsModLauncherTest";

    [Fact]
    public void Entry_Is_Written_Read_And_Removed_Under_The_Test_Key()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        var registration = new WindowsAppRegistration(WindowsAppRegistration.TestKey);
        try
        {
            Assert.False(registration.IsRegistered);
            Assert.Null(registration.Read());
            registration.Write(new AppRegistrationEntry("Among Goose Mod Launcher", "2.0.0", "Ayur", @"C:\x\a.exe,0", @"C:\x",
                "\"C:\\x\\a.exe\" --uninstall", "20261213", 4321));

            Assert.True(registration.IsRegistered);
            var values = registration.Read()!;
            Assert.Equal("Among Goose Mod Launcher", values["DisplayName"]);
            Assert.Equal("1", values["NoModify"]);
            Assert.Equal("1", values["NoRepair"]);
            Assert.Equal("4321", values["EstimatedSize"]);
            Assert.Equal("\"C:\\x\\a.exe\" --uninstall", values["UninstallString"]);
            Assert.Equal(10, values.Count);
            using (var key = Registry.CurrentUser.OpenSubKey(WindowsAppRegistration.TestKey)!)
                Assert.Equal(RegistryValueKind.DWord, key.GetValueKind("EstimatedSize"));

            registration.Delete();
            Assert.False(registration.IsRegistered);
            registration.Delete();   // twice is not an error
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(TestParent, false);
        }
        Assert.Null(Registry.CurrentUser.OpenSubKey(TestParent));
    }

    [Fact]
    public void Real_Entry_Is_Only_Read()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        var real = new WindowsAppRegistration(WindowsAppRegistration.RealKey);
        var values = real.Read();
        Assert.Equal(values != null, real.IsRegistered);
        if (values != null) Assert.True(values.ContainsKey("DisplayName"));
    }
}

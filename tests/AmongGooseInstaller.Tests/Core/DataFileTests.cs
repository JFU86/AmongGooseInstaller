using System.Text;
using AmongGooseInstaller.App.Services;
using AmongGooseInstaller.Core.Data;
using AmongGooseInstaller.Core.Mods;
using AmongGooseInstaller.Core.Profiles;

namespace AmongGooseInstaller.Tests.Core;

/// <summary>Files in the data folder byte-identical to what earlier launchers wrote, checked against golden files from the old code.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public class DataFileTests
{
    private static readonly DateTime GoldenLocal = new(2026, 12, 13, 19, 32, 44);

    private static string Dump(InstalledMod m) =>
        string.Join("|", m.Folder ?? "<null>", m.Name ?? "<null>", m.Date ?? "<null>", m.InstalledAt ?? "<null>",
                    m.Mod ?? "<null>", m.Selected ? "true" : "false", m.Root ?? "<null>", m.ModKey ?? "<null>", m.VersionLabel);

    private static (LauncherData Data, TempFolder Temp) NewData()
    {
        var temp = new TempFolder();
        return (new LauncherData(Path.Combine(temp.Path, "Data"), Path.Combine(temp.Path, "Exe")), temp);
    }

    [Fact]
    public void Installed_Json_Is_Written_Like_Version_1()
    {
        var (data, temp) = NewData();
        using var _ = temp;
        var state = new InstallState(data) { Now = () => GoldenLocal };
        state.Load();
        var tor480 = new ModVersion { Name = "Among Us The Other Roles 4.8.0", Date = "2025-02-23" };
        var gmia = new ModVersion { Name = "Among Us The Other Roles GMIA 1.4.1", Date = "2026-07-11" };
        var tor491 = new ModVersion { Name = "Among Us The Other Roles 4.9.1", Date = "2026-01-05" };
        var odd = new ModVersion { Name = "Mod \"Ä\" Spezial v2.0", Date = "2026-12-01", Folder = "Mod Ä Spezial" };

        // Order after removal and re-insertion counts
        state.Save(tor480);
        state.Save(gmia, gmia.FolderName, @"D:\Spiele\Among Us Mods");
        state.Save(tor491, ModInstaller.NumberedFolder(tor491), @"E:\Mods\Ordner ""mit"" Zeichen\");
        state.Select(tor480.FolderName, ModInstaller.NumberedFolder(tor491));
        state.Remove(gmia.FolderName);
        state.Save(odd, odd.FolderName, @"C:\Users\Spieler\Mods");
        state.Save(gmia, gmia.FolderName);
        state.Save(tor480);

        string file = data.PathFor("installed.json");
        Assert.Equal(Golden.Bytes(Golden.Generated("installed-current.json")), File.ReadAllBytes(file));
        Assert.Equal(File.ReadAllLines(Golden.Generated("installed-current.txt")), state.All().Select(Dump));

        state.Load();
        state.Write();
        Assert.Equal(Golden.Bytes(Golden.Generated("installed-current.roundtrip.json")), File.ReadAllBytes(file));
        Assert.Equal(File.ReadAllLines(Golden.Generated("installed-current.copies.txt")), state.CopiesOf(tor480.FolderName).Select(Dump));
    }

    /// <summary>Inputs rebuilt from the earlier read code (InstallState.Load), outputs from the old code.</summary>
    [Theory]
    [InlineData("legacy-12")]
    [InlineData("legacy-10")]
    [InlineData("legacy-mixed")]
    [InlineData("legacy-broken")]
    public void Old_Installed_Formats_Are_Read_Like_Version_1(string name)
    {
        var (data, temp) = NewData();
        using var _ = temp;
        string file = data.PathFor("installed.json");
        File.Copy(Golden.Generated(name + ".in.json"), file);
        var state = new InstallState(data);
        state.Load();

        Assert.Equal(File.ReadAllLines(Golden.Generated(name + ".txt")), state.All().Select(Dump));
        state.Write();
        Assert.Equal(Golden.Bytes(Golden.Generated(name + ".out.json")), File.ReadAllBytes(file));
    }

    [Fact]
    public void Real_Files_Of_The_Operator_Survive_Read_And_Write()
    {
        var (data, temp) = NewData();
        using var _ = temp;
        File.Copy(Golden.Operator("installed.json"), data.PathFor("installed.json"));
        var state = new InstallState(data);
        state.Load();
        Assert.Equal(2, state.Folders().Count);
        Assert.Equal("1.4.1", state.Get("Among Us The Other Roles GMIA")?.VersionLabel);
        state.Write();
        // The real file is still in an older format (without mod/selected/root); the current format is written as earlier launchers did
        Assert.Equal(Golden.Bytes(Golden.Generated("legacy-12.out.json")), File.ReadAllBytes(data.PathFor("installed.json")));

        File.Copy(Golden.Operator("profile.json"), data.PathFor("profile.json"));
        var guard = new ProfileGuard(data, Path.Combine(temp.Path, "settings.amogus"), null!, state);
        var saved = guard.LoadState()!;
        Assert.Equal("2026.9.29", saved.Version);
        Assert.Equal("2580|639317439757545016", saved.Fingerprint);
        guard.SaveState(saved);
        Assert.Equal(Golden.Bytes(Golden.Operator("profile.json")), File.ReadAllBytes(data.PathFor("profile.json")));
    }

    [Fact]
    public void Profile_Json_Is_Written_Like_Version_1()
    {
        var (data, temp) = NewData();
        using var _ = temp;
        var guard = new ProfileGuard(data, Path.Combine(temp.Path, "settings.amogus"), null!, new InstallState(data));
        guard.SaveState(new ProfileGuard.State("2026.9.29", "Among Us The Other Roles GMIA", "2580|639317439757545016"));
        Assert.Equal(Golden.Bytes(Golden.Generated("profile.json")), File.ReadAllBytes(data.PathFor("profile.json")));

        guard.SaveState(new ProfileGuard.State("2026.9.29", @"Mod ""Ä"" C:\Pfad", "2580|639317439757545016"));
        Assert.Equal(Golden.Bytes(Golden.Generated("profile-escaped.json")), File.ReadAllBytes(data.PathFor("profile.json")));
        var back = guard.LoadState()!;
        Assert.Equal(File.ReadAllText(Golden.Generated("profile-escaped.txt")), $"{back.Version}|{back.Source}|{back.Fingerprint}");
    }

    [Fact]
    public void Small_Files_Are_Written_Like_Version_1()
    {
        var (data, temp) = NewData();
        using var _ = temp;
        var prefs = new LauncherPrefs(data);
        Assert.True(prefs.ModShortcut);
        prefs.ModShortcut = false;
        Assert.Equal(Golden.Bytes(Golden.Generated("mod-shortcut.txt")), File.ReadAllBytes(data.PathFor("mod-shortcut.txt")));
        Assert.False(prefs.ModShortcut);
        prefs.ModShortcut = true;
        Assert.False(File.Exists(data.PathFor("mod-shortcut.txt")));

        var location = new InstallLocation(data, new TestPaths(temp.Path), null!);
        location.Remembered = @"D:\Spiele\Mods Ä";
        Assert.Equal(Golden.Bytes(Golden.Generated("mod-location.txt")), File.ReadAllBytes(data.PathFor("mod-location.txt")));
        Assert.Equal(@"D:\Spiele\Mods Ä", location.Remembered);
        location.Remembered = " ";
        Assert.Null(location.Remembered);
    }

    [Fact]
    public void Setup_Declines_Are_Counted_Like_Version_1()
    {
        using var core = new TestCore();
        var setup = core.Core.Setup;
        Assert.True(setup.ShouldAsk);
        setup.Decline();
        setup.Decline();
        Assert.Equal(Golden.Bytes(Golden.Generated("setup-declined.txt")), File.ReadAllBytes(core.Core.Data.PathFor("setup-declined.txt")));
        setup.Decline();
        Assert.False(setup.ShouldAsk);
    }

    [Fact]
    public void Log_Lines_Match_Version_1()
    {
        var (data, temp) = NewData();
        using var _ = temp;
        var log = new LauncherLog(data, @"C:\Users\Spieler", "Spieler") { UtcNow = () => new DateTime(2026, 12, 13, 18, 32, 45) };
        const string token = "geheimes-token-4711";   // a secret that Hide() replaces (not a real value)
        log.Hide(token);
        log.Write("Start: Launcher 1.3.0 · --launch \"Among Us The Other Roles\"");
        log.Write("Zeile eins\nZeile zwei\r\nZeile drei\n\n");
        log.Write($"Token {token} in https://cloud.misv.de");
        log.Write(null);
        Assert.Equal(Golden.Bytes(Golden.Generated("launcher.log")), File.ReadAllBytes(log.FilePath));
        Assert.Equal(File.ReadAllLines(Golden.Generated("launcher-tail.txt")), log.Tail(2));
        Assert.Equal(File.ReadAllText(Golden.Generated("launcher-clean.txt")),
            log.Clean(@"C:\USERS\SPIELER\Desktop und D:\Spieler\x und " + token));
        log.Error("Fehler", new IOException("kaputt"));
        Assert.Equal(["2026-12-13 18:32:45  Fehler", "                     System.IO.IOException: kaputt"], log.Tail(2));
    }

    [Fact]
    public void Log_Rotates_Above_One_Megabyte()
    {
        var (data, temp) = NewData();
        using var _ = temp;
        var log = new LauncherLog(data, "", "");
        File.WriteAllBytes(log.FilePath, new byte[1024 * 1024 + 1]);
        log.Write("neu");
        Assert.Equal(1024 * 1024 + 1, new FileInfo(Path.Combine(data.Directory, "launcher.old.log")).Length);
        Assert.EndsWith("  neu\r\n", File.ReadAllText(log.FilePath), StringComparison.Ordinal);
    }

    [Fact]
    public void Old_Files_Next_To_The_Exe_Are_Taken_Over_Once()
    {
        using var temp = new TempFolder();
        string exeDir = Path.Combine(temp.Path, "Exe");
        Directory.CreateDirectory(exeDir);
        File.Copy(Golden.Operator("installed.json"), Path.Combine(exeDir, "installed.json"));
        File.Copy(Golden.Operator("profile.json"), Path.Combine(exeDir, "profile.json"));
        File.WriteAllText(Path.Combine(exeDir, "launcher.log"), "alt");
        var data = new LauncherData(Path.Combine(temp.Path, "Data"), exeDir);

        data.Initialize();

        Assert.Equal(Golden.Bytes(Golden.Operator("installed.json")), File.ReadAllBytes(Path.Combine(data.Directory, "installed.json")));
        Assert.True(File.Exists(Path.Combine(data.Directory, "profile.json")));
        Assert.False(File.Exists(Path.Combine(data.Directory, "launcher.log")));   // not in the list, only comes with PathFor
        Assert.Equal(Golden.Bytes(Golden.Operator("migrated.txt")), File.ReadAllBytes(Path.Combine(data.Directory, LauncherData.MarkerFile)));
        Assert.True(File.Exists(Path.Combine(exeDir, "installed.json")));          // the old file stays in place

        // Deleted on purpose (repair profile): does not come back
        File.Delete(Path.Combine(data.Directory, "profile.json"));
        data.Initialize();
        Assert.False(File.Exists(Path.Combine(data.Directory, "profile.json")));

        // An existing file is never overwritten
        File.WriteAllText(Path.Combine(data.Directory, "installed.json"), "neu");
        data.PathFor("installed.json");
        Assert.Equal("neu", File.ReadAllText(Path.Combine(data.Directory, "installed.json")));

        // PathFor also takes over files outside the list
        data.PathFor("launcher.log");
        Assert.Equal("alt", File.ReadAllText(Path.Combine(data.Directory, "launcher.log")));
    }

    [Fact]
    public void Without_Data_Folder_The_Launcher_Keeps_Running()
    {
        using var temp = new TempFolder();
        string blocker = Path.Combine(temp.Path, "Data");
        File.WriteAllText(blocker, "a file, not a folder");
        var data = new LauncherData(blocker, temp.Path);
        data.Initialize();
        var state = new InstallState(data);
        state.Load();
        state.Save(new ModVersion { Name = "X 1.0" });   // write error silently ignored
        Assert.NotNull(state.Get("X"));
        new LauncherLog(data, "", "").Write("geht ins Leere");
    }
}

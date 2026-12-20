using System.Diagnostics;
using AmongGooseInstaller.Core.Platform;
using AmongGooseInstaller.Core.Platform.Linux;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.Tests;

/// <summary>
/// Linux side of the platform layer. Most of it only reads files and runs everywhere; what needs real processes or file
/// modes is skipped on Windows.
/// </summary>
public class LinuxPlatformTests
{
    private const string NeedsLinux = "Needs Linux.";
    public static bool OnWindows => OperatingSystem.IsWindows();

    /// <summary>Home folder with Steam; Among Us lies in a second library.</summary>
    private static (string Steam, string Library) FakeSteam(string home, params string[] steamFolder)
    {
        string steam = Path.Combine([home, .. steamFolder]);
        string library = Path.Combine(home, "games");
        Directory.CreateDirectory(Path.Combine(steam, "steamapps", "common"));
        Directory.CreateDirectory(Path.Combine(library, "steamapps", "common"));
        File.WriteAllText(Path.Combine(steam, "steam.sh"), "");
        File.WriteAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"), $"\"path\" \"{library.Replace("\\", "\\\\")}\"");
        File.WriteAllText(Path.Combine(library, "steamapps", "appmanifest_945360.acf"), "");
        return (steam, library);
    }

    private static string FakeProton(string library, string folder, string script = "")
    {
        string dir = Path.Combine(library, "steamapps", "common", folder);
        Directory.CreateDirectory(Path.Combine(dir, "files", "share", "fonts"));
        File.WriteAllText(Path.Combine(dir, "proton"), script);
        return Path.Combine(dir, "proton");
    }

    [Fact]
    public void Finds_Steam_As_System_Package_Before_Flatpak()
    {
        using var home = new TempFolder();
        Assert.Null(LinuxSteam.Find(home.Path));

        string flatpak = FakeSteam(home.Path, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam").Steam;
        Assert.Equal((flatpak, SteamPackage.Flatpak), LinuxSteam.Find(home.Path));

        string system = FakeSteam(home.Path, ".local", "share", "Steam").Steam;
        Assert.Equal((system, SteamPackage.System), LinuxSteam.Find(home.Path));
    }

    [Fact]
    public void Profile_Lies_In_The_Prefix_Of_The_Library_With_The_Game()
    {
        using var home = new TempFolder();
        var (steam, library) = FakeSteam(home.Path, ".local", "share", "Steam");

        Assert.Equal(library, LinuxSteam.GameLibrary(steam));
        Assert.Equal(Path.Combine(library, "steamapps", "compatdata", "945360", "pfx", "drive_c", "users", "steamuser",
                                  "AppData", "LocalLow", "Innersloth", "Among Us"),
                     LinuxSteam.GameProfile(library));
        // Without the game the Steam folder itself counts
        File.Delete(Path.Combine(library, "steamapps", "appmanifest_945360.acf"));
        Assert.Equal(steam, LinuxSteam.GameLibrary(steam));
    }

    [Fact]
    public void Proton_Comes_From_The_Last_Start_Of_The_Game_Otherwise_The_Newest()
    {
        using var home = new TempFolder();
        var (_, library) = FakeSteam(home.Path, ".local", "share", "Steam");
        string compatData = LinuxSteam.CompatData(library);
        Directory.CreateDirectory(compatData);
        Assert.Null(LinuxSteam.FindProton(compatData, [library]));

        string old = FakeProton(library, "Proton 9.0 (Beta)");
        FakeProton(library, "Proton - Experimental");
        string newest = FakeProton(library, "Proton 10.0");
        Assert.Equal(newest, LinuxSteam.FindProton(compatData, [library]));

        File.WriteAllText(Path.Combine(compatData, "config_info"),
                          "9.0-200\n" + Path.Combine(Path.GetDirectoryName(old)!, "files", "share", "fonts") + "\n");
        Assert.Equal(old, LinuxSteam.FindProton(compatData, [library]));
    }

    [Fact]
    public void Game_Starts_With_Proton_In_The_Prefix_Of_The_Real_Game()
    {
        using var home = new TempFolder();
        var (steam, library) = FakeSteam(home.Path, ".local", "share", "Steam");
        string game = Path.Combine(library, "steamapps", "common", "Among Us TOR", "Among Us.exe");

        Assert.Throws<PlainException>(() => LinuxGameLauncher.StartInfo(home.Path, game));   // never started with Proton

        string proton = FakeProton(library, "Proton 9.0");
        Directory.CreateDirectory(Path.Combine(LinuxSteam.CompatData(library), "pfx"));
        var start = LinuxGameLauncher.StartInfo(home.Path, game);
        Assert.Equal(proton, start.FileName);
        Assert.Equal(["run", game], start.ArgumentList);
        Assert.Equal(Path.GetDirectoryName(game), start.WorkingDirectory);
        Assert.Equal(steam, start.Environment["STEAM_COMPAT_CLIENT_INSTALL_PATH"]);
        Assert.Equal(LinuxSteam.CompatData(library), start.Environment["STEAM_COMPAT_DATA_PATH"]);
        Assert.Equal("winhttp=n,b", start.Environment["WINEDLLOVERRIDES"]);
        Assert.Equal("945360", start.Environment["SteamAppId"]);
    }

    [Fact]
    public void Sandboxed_Steam_Is_Refused_With_A_Plain_Message()
    {
        using var home = new TempFolder();
        FakeSteam(home.Path, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam");
        var ex = Assert.Throws<PlainException>(() => LinuxGameLauncher.StartInfo(home.Path, "/x/Among Us.exe"));
        Assert.Equal(Strings.Proton_Sandboxed, ex.Message);
    }

    [Theory]
    [InlineData("Among Us.exe", true)]
    [InlineData("/games/Among Us TOR/Among Us.exe", true)]
    [InlineData(@"Z:\games\Among Us\Among Us.exe", true)]
    [InlineData("/games/Not Among Us.exe", false)]
    [InlineData("/games/Among Us", false)]
    public void Recognizes_The_Game_By_Its_Argument(string arg, bool expected) =>
        Assert.Equal(expected, LinuxGameLauncher.IsGameArgument(arg));

    [Theory]
    [InlineData(null, true)]
    [InlineData("\"ActiveProcess\" { \"pid\" \"42\" }", true)]
    [InlineData("\"ActiveUser\"\t\t\"123456\"", true)]
    [InlineData("\"ActiveUser\"\t\t\"0\"", false)]
    public void Signed_In_Unless_The_Registry_Names_No_User(string? vdf, bool expected) =>
        Assert.Equal(expected, LinuxSteam.IsSignedIn(vdf));

    [Fact]
    public void Shortcut_Can_Be_Read_Back_And_Retargeted()
    {
        using var folder = new TempFolder();
        var shortcuts = new LinuxShortcuts(Path.Combine(folder.Path, "icons"));
        string link = Path.Combine(folder.Path, "Among Us TOR.desktop");
        var info = new ShortcutInfo("/home/ä b/Mod$Installer", "--launch \"Among Us 100% \\n\"", "/home/ä b", "Among Us TOR", "/x/Among Us.exe", 0);

        shortcuts.Create(link, info);
        Assert.Equal(info, shortcuts.Read(link));

        shortcuts.Retarget(link, "/opt/new", "/opt");
        Assert.Equal(info with { Target = "/opt/new", WorkingDirectory = "/opt" }, shortcuts.Read(link));
    }

    [Fact]
    public void Exec_Line_Follows_The_Desktop_Entry_Rules()
    {
        string text = LinuxShortcuts.Compose(new ShortcutInfo("/home/a b/x$y", "--launch \"Mod 100%\"", "/home/a b", "Mod", "i", 0), "icon");
        Assert.StartsWith("[Desktop Entry]\nType=Application\n", text);
        // $ is escaped for the quotes and its backslash once more for the file
        Assert.Contains("\nExec=\"/home/a b/x\\\\$y\" --launch \"Mod 100%%\"\n", text);
        Assert.Contains("\nIcon=icon\n", text);
    }

    [Fact]
    public void Registration_Keeps_The_Version()
    {
        using var folder = new TempFolder();
        var registration = new LinuxAppRegistration(folder.Path);
        Assert.Null(registration.Read());
        registration.Write(new AppRegistrationEntry("Launcher", "2.0.0", "Ayur", "", "/opt/x", "\"/opt/x/y\" --uninstall", "20261220", 5));
        Assert.Equal("2.0.0", registration.Read()!["DisplayVersion"]);
        registration.Delete();
        Assert.False(registration.IsRegistered);
    }

    [Fact]
    public void System_Name_Comes_From_Os_Release()
    {
        Assert.StartsWith("Linux Mint 22.1 (Kernel 6.8.0)", LinuxSystemInfo.Describe("NAME=\"Linux Mint\"\nPRETTY_NAME=\"Linux Mint 22.1\"\n", "6.8.0", true));
        Assert.StartsWith("Linux (Kernel 6.8.0)", LinuxSystemInfo.Describe("", "6.8.0", true));
    }

    [Theory]
    [InlineData("LANG", "de_DE.UTF-8", "de")]
    [InlineData("LANG", "en_US.UTF-8", "en")]
    [InlineData("LC_ALL", "de_AT", "de")]
    [InlineData("OTHER", "de_DE", "en")]
    public void Language_Comes_From_The_Locale(string name, string value, string expected) =>
        Assert.Equal(expected, UiLanguage.FromLocale(n => n == name ? value : null));

    // ── Only on Linux ─────────────────────────────────────────────────────

    [Fact(Skip = NeedsLinux, SkipWhen = nameof(OnWindows))]
    public void Game_Process_Is_Found_While_It_Runs_And_Its_End_Is_Reported()
    {
        using var home = new TempFolder();
        var (_, library) = FakeSteam(home.Path, ".local", "share", "Steam");
        string proton = FakeProton(library, "Proton 9.0", "#!/bin/sh\necho \"$WINEDLLOVERRIDES|$1|$2|$(pwd)\" > \"$STEAM_COMPAT_DATA_PATH/ran\"\nsleep 2\n");
        MakeExecutable(proton);
        string compatData = LinuxSteam.CompatData(library);
        Directory.CreateDirectory(Path.Combine(compatData, "pfx"));
        string mod = Path.Combine(library, "steamapps", "common", "Among Us TOR");
        Directory.CreateDirectory(mod);
        string exe = Path.Combine(mod, "Among Us.exe");

        var game = new LinuxGameLauncher(home.Path);
        Assert.False(game.IsGameRunning());
        using var ended = new ManualResetEventSlim();
        game.StartGame(exe, ended.Set);
        Assert.True(game.IsGameRunning());
        Assert.True(ended.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        Assert.False(game.IsGameRunning());
        Assert.Equal($"winhttp=n,b|run|{exe}|{mod}\n", File.ReadAllText(Path.Combine(compatData, "ran")));
    }

    [Fact(Skip = NeedsLinux, SkipWhen = nameof(OnWindows))]
    public void Finds_Other_Copies_And_Makes_A_Download_Executable()
    {
        using var folder = new TempFolder();
        string copy = Path.Combine(folder.Path, "steam");
        File.WriteAllBytes(copy, File.ReadAllBytes("/bin/sh"));   // not executable, like a download
        var self = new LinuxSelfReplace();
        self.Start(copy, "-c \"sleep 2; true\"", folder.Path);

        var running = self.FindRunning(copy);
        int id = Assert.Single(running);
        Assert.True(new LinuxSteamLocator(folder.Path).IsProcessRunning());
        Assert.False(self.CloseAndWait(id, TimeSpan.FromSeconds(5)));   // never ended by force
        self.DeleteSelfLater(copy);
        Assert.False(File.Exists(copy));
        Assert.True(self.WaitForExit(id, TimeSpan.FromSeconds(10)));
    }

    [Fact(Skip = NeedsLinux, SkipWhen = nameof(OnWindows))]
    public void Linked_Steam_Folder_Counts_As_The_Real_One()
    {
        using var home = new TempFolder();
        string steam = FakeSteam(home.Path, ".local", "share", "Steam").Steam;
        Directory.CreateDirectory(Path.Combine(home.Path, ".steam"));
        Directory.CreateSymbolicLink(Path.Combine(home.Path, ".steam", "steam"), steam);
        Assert.Equal((steam, SteamPackage.System), LinuxSteam.Find(home.Path));
    }

    [Fact]
    public void Steam_Addresses_Go_Directly_To_Steam()
    {
        const string uri = "steam://rungameid/945360";
        using var home = new TempFolder();
        Assert.Equal("xdg-open", LinuxShell.StartInfo(home.Path, uri).FileName);   // without Steam: the desktop decides

        FakeSteam(home.Path, ".steam", "debian-installation");
        var start = LinuxShell.StartInfo(home.Path, uri);
        Assert.StartsWith("steam", Path.GetFileName(start.FileName));
        Assert.Equal([uri], start.ArgumentList);
        Assert.Equal("xdg-open", LinuxShell.StartInfo(home.Path, "https://example.org").FileName);
    }

    [Fact]
    public void Steam_Addresses_Reach_A_Flatpak_Steam()
    {
        using var home = new TempFolder();
        FakeSteam(home.Path, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam");
        var start = LinuxShell.StartInfo(home.Path, "steam://install/945360");
        Assert.Equal("flatpak", start.FileName);
        Assert.Equal(["run", "com.valvesoftware.Steam", "steam://install/945360"], start.ArgumentList);
    }

    private static void MakeExecutable(string path)
    {
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, File.GetUnixFileMode(path) | UnixFileMode.UserExecute);
    }
}

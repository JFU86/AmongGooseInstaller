using System.Text;
using AmongGooseInstaller.Core.Mods;
using AmongGooseInstaller.Core.Profiles;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.Tests.Core;

/// <summary>Profile guard (game version of the profile) and profile switch including switching back, recovery and reset.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public class ProfileGuardAndStoreTests
{
    private static readonly UTF8Encoding NoBom = new(false);
    private static readonly DateTime Fixed = new(2026, 12, 13, 10, 0, 0);

    private static string Profile(int format, string extra = "")
    {
        string b64 = Convert.ToBase64String([(byte)format, 1, 2, 3, 4, 5, 250, 251]);
        return "{\"normalHostOptions\":\"" + b64.Replace("/", "\\/") + "\",\"normalSearchOptions\":\"" + b64 +
               "\",\"hideNSeekHostOptions\":\"" + b64 + "\",\"hideNSeekSearchOptions\":\"" + b64 + "\"" + extra + "}";
    }

    /// <summary>Game folder with Among Us.exe and the game version in globalgamemanagers (null: no version file).</summary>
    private static string Game(string dir, string? version)
    {
        Directory.CreateDirectory(Path.Combine(dir, "Among Us_Data"));
        string exe = Path.Combine(dir, "Among Us.exe");
        File.WriteAllText(exe, "exe");
        if (version != null)
            File.WriteAllBytes(Path.Combine(dir, "Among Us_Data", "globalgamemanagers"), [0, 1, .. Encoding.ASCII.GetBytes(" " + version + "\0 ")]);
        return exe;
    }

    /// <summary>Steam with the original (2026.9.29) and a mod (2024.11.26) at its own location.</summary>
    private static (string Original, string ModExe) Library(TestCore core)
    {
        string steam = Path.Combine(core.Root, "Steam");
        core.Steam.InstallPath = steam;
        string original = Game(Path.Combine(steam, "steamapps", "common", "Among Us"), "2026.9.29");
        File.WriteAllText(Path.Combine(steam, "steamapps", "appmanifest_945360.acf"), "\"AppState\" {}");

        string root = Path.Combine(core.Root, "Mods");
        core.Core.State.Save(new ModVersion { Name = "Alt 1.0" }, "Alt", root);
        string mod = Game(Path.Combine(root, "Alt"), "2024.11.26");
        Directory.CreateDirectory(core.Paths.GameProfileDirectory);
        return (original, mod);
    }

    [Fact]
    public void Check_Takes_The_Newest_Installed_Game_When_The_Writer_Is_Unknown()
    {
        using var core = new TestCore();
        var (_, mod) = Library(core);
        var guard = core.Core.ProfileGuard;

        // Without a profile there is nothing to break
        var none = guard.Check(mod, "Alt");
        Assert.False(none.Mismatch);
        Assert.Null(none.ModVersion);

        File.WriteAllText(core.Core.Repairer.ProfilePath, Profile(12), NoBom);
        var check = guard.Check(mod, "Alt");
        Assert.True(check.Mismatch);
        Assert.Equal(("2026.9.29", "Among Us (Original)", "2024.11.26", "Alt"), (check.ProfileVersion, check.ProfileSource, check.ModVersion, check.ModName));

        // A newer mod becomes the worst case
        string root = Path.Combine(core.Root, "Mods");
        core.Core.State.Save(new ModVersion { Name = "Neu 2.0" }, "Neu", root);
        string newer = Game(Path.Combine(root, "Neu"), "2027.1.5");
        check = guard.Check(mod, "Alt");
        Assert.Equal(("2027.1.5", "Neu"), (check.ProfileVersion, check.ProfileSource));
        Assert.False(guard.Check(newer, "Neu").Mismatch);   // equally old is no problem

        // Mod without a readable game version: no warning
        string unknown = Game(Path.Combine(root, "Ohne"), null);
        var noVersion = guard.Check(unknown, "Ohne");
        Assert.False(noVersion.Mismatch);
        Assert.Null(noVersion.ModVersion);
    }

    [Fact]
    public void Record_After_Session_Makes_The_Mod_The_Writer_Until_Someone_Else_Changes_The_Profile()
    {
        using var core = new TestCore();
        var (_, mod) = Library(core);
        var guard = core.Core.ProfileGuard;
        string profile = core.Core.Repairer.ProfilePath;
        string state = core.Core.Data.PathFor("profile.json");
        File.WriteAllText(profile, Profile(8), NoBom);

        // Profile unchanged (black screen): remember nothing
        string? before = guard.Fingerprint();
        guard.RecordAfterSession(mod, "Alt", before);
        Assert.False(File.Exists(state));

        // The game wrote the profile: the mod is now the writer, no warning despite a newer original
        File.WriteAllText(profile, Profile(8, ",\"neu\":1"), NoBom);
        guard.RecordAfterSession(mod, "Alt", before);
        string? now = guard.Fingerprint();
        Assert.Equal([.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(
            "{\r\n  \"version\": \"2024.11.26\",\r\n  \"source\": \"Alt\",\r\n  \"fingerprint\": \"" + now + "\"\r\n}")], File.ReadAllBytes(state));
        Assert.False(guard.Check(mod, "Alt").Mismatch);

        // Changed from outside (e.g. the original via Steam): the worst case again
        File.WriteAllText(profile, Profile(12, ",\"original\":true"), NoBom);
        var check = guard.Check(mod, "Alt");
        Assert.True(check.Mismatch);
        Assert.Equal("Among Us (Original)", check.ProfileSource);

        guard.ClearState();
        Assert.False(File.Exists(state));
    }

    private sealed class GameFlag
    {
        public bool Running { get; set; }
    }

    private static (ProfileStore Store, GameFlag Game) SwitchSetup(TempFolder temp)
    {
        var game = new GameFlag();
        var store = new ProfileStore(temp.Path, () => game.Running) { Now = () => Fixed };
        File.WriteAllText(store.ActivePath, Profile(12), NoBom);
        Directory.CreateDirectory(store.StoreDir);
        File.WriteAllText(store.SlotPath(8), Profile(8), NoBom);
        return (store, game);
    }

    [Fact]
    public void Older_Mod_Gets_Its_Profile_And_The_Normal_One_Comes_Back()
    {
        using var temp = new TempFolder();
        var (store, _) = SwitchSetup(temp);

        var plan = store.Plan("2024.11.26");
        Assert.Equal((ProfilePlanKind.Switch, true, store.SlotPath(8)), (plan.Kind, plan.Temporary, plan.SourcePath));

        var session = store.Begin("2024.11.26", false, false);
        Assert.True(session.Swapped);
        Assert.True(store.HasPending);
        Assert.Equal(Profile(8), File.ReadAllText(store.ActivePath));
        Assert.Equal(Profile(12), File.ReadAllText(Path.Combine(store.StoreDir, "normal.amogus")));
        Assert.Equal(Profile(12), File.ReadAllText(store.SlotPath(12)));   // active profile backed up beforehand

        File.WriteAllText(store.ActivePath, Profile(8, ",\"gespielt\":1"), NoBom);   // the game writes
        store.Finish(session);

        Assert.False(store.HasPending);
        Assert.Equal(Profile(12), File.ReadAllText(store.ActivePath));                         // switch back
        Assert.Equal(Profile(8, ",\"gespielt\":1"), File.ReadAllText(store.SlotPath(8)));     // change saved
        Assert.Equal(Profile(8), File.ReadAllText(store.PreviousPath(8)));                    // previous version stays
    }

    [Fact]
    public void Interrupted_Switch_Is_Finished_Later()
    {
        using var temp = new TempFolder();
        var (store, game) = SwitchSetup(temp);
        var session = store.Begin("2024.11.26", false, false);
        File.WriteAllText(store.ActivePath, Profile(8, ",\"gespielt\":1"), NoBom);

        // Switching back fails while the game is running; pending.json stays
        game.Running = true;
        Assert.Equal("Among Us läuft noch.", Assert.Throws<PlainException>(() => store.Finish(session)).Message);
        Assert.True(store.HasPending);

        var later = new ProfileStore(temp.Path, () => game.Running);
        Assert.False(later.TryRecover());   // game still running
        game.Running = false;
        Assert.True(later.TryRecover());

        Assert.False(later.HasPending);
        Assert.Equal(Profile(12), File.ReadAllText(later.ActivePath));
        Assert.Equal(Profile(8, ",\"gespielt\":1"), File.ReadAllText(later.SlotPath(8)));
        Assert.False(later.TryRecover());   // nothing left to do
    }

    [Fact]
    public void Profile_Of_Unknown_Origin_Is_Kept_As_Unexpected()
    {
        using var temp = new TempFolder();
        var (store, game) = SwitchSetup(temp);
        var session = store.Begin("2024.11.26", false, false);
        game.Running = true;
        Assert.Throws<PlainException>(() => store.Finish(session));
        game.Running = false;

        // While the launcher was closed, the original converted the profile (format 12 instead of the inserted 8)
        File.WriteAllText(store.ActivePath, Profile(12, ",\"original\":1"), NoBom);
        var later = new ProfileStore(temp.Path, () => false) { Now = () => Fixed };
        Assert.True(later.TryRecover());

        string unexpected = Path.Combine(later.StoreDir, "unexpected-20261213_100000_000.amogus");
        Assert.Equal(Profile(12, ",\"original\":1"), File.ReadAllText(unexpected));
        Assert.Equal(Profile(12), File.ReadAllText(later.ActivePath));
        Assert.Equal(Profile(8), File.ReadAllText(later.SlotPath(8)));   // saved profile untouched
    }

    [Fact]
    public void Reset_Keeps_The_Old_Profile_And_Moves_Only_The_Active_One()
    {
        using var temp = new TempFolder();
        var (store, game) = SwitchSetup(temp);
        store.Finish(store.Begin("2026.9.29", false, false));   // fits: creates format-12
        Assert.True(File.Exists(store.SlotPath(12)));

        // Game version with the active profile: the saved state becomes reset-…, the active one is cleared away
        bool moved = false;
        store.Reset("2026.9.29", () => moved = true);
        Assert.True(moved);
        Assert.False(File.Exists(store.SlotPath(12)));
        Assert.Equal(Profile(12), File.ReadAllText(Path.Combine(store.StoreDir, "reset-format-12-20261213_100000_000.amogus")));
        Assert.Contains(12, store.LoadState().Adopted);

        // Game version with its own profile: the active one stays
        moved = false;
        store.Reset("2024.11.26", () => moved = true);
        Assert.False(moved);
        Assert.False(File.Exists(store.SlotPath(8)));
        Assert.Equal(Profile(8), File.ReadAllText(Path.Combine(store.StoreDir, "reset-format-8-20261213_100000_000.amogus")));
        Assert.Equal(Profile(12), File.ReadAllText(store.ActivePath));
        Assert.Contains(8, store.LoadState().Adopted);

        game.Running = true;
        Assert.Equal("Among Us läuft noch. Beende das Spiel und versuche es noch einmal.",
            Assert.Throws<PlainException>(() => store.Reset("2026.9.29", () => { })).Message);
    }
}

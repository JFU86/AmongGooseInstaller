using System.Text;
using AmongGooseInstaller.Core.Icons;
using AmongGooseInstaller.Core.Mods;
using AmongGooseInstaller.Core.Profiles;

namespace AmongGooseInstaller.Tests.Core;

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public class ProfileAndLocationTests
{
    private static readonly UTF8Encoding NoBom = new(false);

    /// <summary>Profile file: format in the first byte, one key with \/ defused.</summary>
    private static string Profile(int format, string extra = "")
    {
        string b64 = Convert.ToBase64String([(byte)format, 1, 2, 3, 4, 5, 250, 251]);
        string escaped = b64.Replace("/", "\\/");
        return "{\"normalHostOptions\":\"" + escaped + "\",\"normalSearchOptions\":\"" + b64 +
               "\",\"hideNSeekHostOptions\":\"" + b64 + "\",\"hideNSeekSearchOptions\":\"" + b64 + "\"" + extra + "}";
    }

    [Fact]
    public void Pending_And_State_Files_Match_Version_1()
    {
        using var temp = new TempFolder();
        string dir = temp.Path;
        File.WriteAllText(Path.Combine(dir, "settings.amogus"), Profile(12), NoBom);
        File.WriteAllText(Path.Combine(dir, "settings.amogus.bak"), Profile(8, ",\"x\":1"), NoBom);
        var store = new ProfileStore(dir, () => false);

        ProfilePlan plan = store.Plan("2024.11.26");
        Assert.Equal(File.ReadAllText(Golden.Generated("profile-plan.txt")),
            $"{plan.Kind}|{plan.ActiveFormat}|{plan.NeededFormat}|{(plan.Temporary ? "True" : "False")}|{(plan.NeedsConfirmation ? "True" : "False")}|{Path.GetFileName(plan.SourcePath)}|{(plan.FromBackup ? "True" : "False")}");

        ProfileSession session = store.Begin("2024.11.26", false, false);
        Assert.Equal(Golden.Bytes(Golden.Generated("pending.json")), File.ReadAllBytes(Path.Combine(store.StoreDir, "pending.json")));
        Assert.Equal(Golden.Bytes(Golden.Generated("state-adopted.json")), File.ReadAllBytes(Path.Combine(store.StoreDir, "state.json")));
        Assert.Equal(Golden.Bytes(Golden.Operator("state.json")), File.ReadAllBytes(Path.Combine(store.StoreDir, "state.json")));
        store.Finish(session);
        Assert.False(store.HasPending);
        Assert.Equal(Profile(12), File.ReadAllText(store.ActivePath));   // normal profile back

        File.Delete(store.ActivePath);
        session = store.Begin("2024.11.26", false, false);
        Assert.Equal(Golden.Bytes(Golden.Generated("pending-noprofile.json")), File.ReadAllBytes(Path.Combine(store.StoreDir, "pending.json")));
        store.Finish(session);

        store.Learn("2025.3.25", 9);
        store.Learn("2025.10.15", 11);
        store.Learn("2025.9.3", 10);
        Assert.Equal(Golden.Bytes(Golden.Generated("state-formats.json")), File.ReadAllBytes(Path.Combine(store.StoreDir, "state.json")));
        Assert.Equal(11, store.KnownFormat("2025.10.15"));
        Assert.Equal(8, store.KnownFormat("2024.11.26"));
        store.Learn("2024.11.26", 9);   // fixed stored formats are never overwritten
        Assert.Equal(8, store.KnownFormat("2024.11.26"));

        File.Delete(Path.Combine(store.StoreDir, "state.json"));
        store.MarkAdopted(12);
        Assert.Equal(Golden.Bytes(Golden.Generated("state-empty.json")), File.ReadAllBytes(Path.Combine(store.StoreDir, "state.json")));

        var pending = store.ReadPendingFrom(Golden.Generated("pending.json"));
        Assert.True(pending.HadProfile);
        Assert.Equal(8, pending.NeededFormat);
        Assert.Equal("2024.11.26", pending.GameVersion);
    }

    [Fact]
    public void Profile_Lock_Keeps_A_Second_Launcher_Out()
    {
        using var temp = new TempFolder();
        File.WriteAllText(Path.Combine(temp.Path, "settings.amogus"), Profile(12), NoBom);
        var first = new ProfileStore(temp.Path, () => false);
        var second = new ProfileStore(temp.Path, () => false);
        var session = first.Begin("2026.9.29", false, false);
        var ex = Assert.Throws<AmongGooseInstaller.Core.Text.PlainException>(() => second.Begin("2026.9.29", false, false));
        Assert.StartsWith("Ein anderes Launcher-Fenster verwendet gerade dein Profil.", ex.Message, StringComparison.Ordinal);
        first.Finish(session);
        second.Finish(second.Begin("2026.9.29", false, false));
    }

    [Fact]
    public void Repair_Moves_The_Profile_Aside()
    {
        using var temp = new TempFolder();
        var repairer = new ProfileRepairer(temp.Path) { Now = () => new DateTime(2026, 12, 13, 8, 5, 3) };
        Assert.StartsWith("Profildatei existiert nicht – nichts zu tun.\n(", repairer.RepairProfile(), StringComparison.Ordinal);
        File.WriteAllText(repairer.ProfilePath, "a");
        File.WriteAllText(repairer.ProfilePath + ".bak", "alt");
        string text = repairer.RepairProfile();
        Assert.Equal("Profildatei umbenannt (nicht gelöscht).\nAmong Us erstellt sie beim nächsten Start neu.\n\nSicherung: " +
                     repairer.ProfilePath + ".20261213_080503.bak", text);
        Assert.False(File.Exists(repairer.ProfilePath));
    }

    private static InstallLocation Location(TestCore core) => core.Core.Location;

    /// <summary>Fixed paths from locations.txt (without those where a probe file would be written to C:\).</summary>
    [Fact]
    public void Location_Check_Matches_Version_1_For_Fixed_Paths()
    {
        using var core = new TestCore();
        var lines = File.ReadAllLines(Golden.Generated("locations.txt")).Where(l => l.StartsWith("Check|", StringComparison.Ordinal));
        int count = 0;
        foreach (var line in lines)
        {
            int last = line.LastIndexOf('|');
            string input = Unescape(line["Check|".Length..last]);
            string expected = line[(last + 1)..];
            if (input == @"\Mods") continue;   // would be on C:\, the tests skip the write probe there
            string? root = input == "<null>" ? null : input.Replace("<OUT>", core.Root);
            Assert.True(expected == (Location(core).Check(root, "Among Us The Other Roles", null) ?? "<null>"), line);
            count++;
        }
        Assert.True(count >= 30);
    }

    private static string Unescape(string s)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '\\' && i + 5 < s.Length + 1 && s[i + 1] == 'u' && i + 5 < s.Length
                && int.TryParse(s.AsSpan(i + 2, 4), System.Globalization.NumberStyles.HexNumber, null, out int code))
            {
                sb.Append((char)code);
                i += 5;
            }
            else sb.Append(s[i]);
        }
        return sb.ToString();
    }

    [Fact]
    public void Location_Check_Rejects_Invalid_Paths()
    {
        using var core = new TestCore();
        string baseDir = Path.Combine(core.Root, "lang");
        var location = Location(core);
        const string NotAFolder = "Das ist kein gültiger Ordner.";

        Assert.Null(location.Check(Path.Combine(baseDir, new string('s', 254), "x"), null, null));
        Assert.Equal(NotAFolder, location.Check(Path.Combine(baseDir, new string('s', 256), "x"), null, null));
        // 255 characters are the longest valid name
        Assert.Null(location.Check(Path.Combine(baseDir, new string('s', 255), "x"), null, null));

        // Long paths made of short names are accepted (31,900 yes, 32,900 no)
        var sb = new StringBuilder(baseDir);
        while (sb.Length < 600) sb.Append("\\kkkkkkkkk");
        Assert.Null(location.Check(sb.ToString(), null, null));
        while (sb.Length < 33000) sb.Append("\\kkkkkkkkk");
        Assert.Equal(NotAFolder, location.Check(sb.ToString(), null, null));

        // Mod folder over 200 characters: too deep
        Assert.Equal("Der Ordner liegt zu tief. Wähle einen weiter oben, etwa direkt auf dem Laufwerk.",
            location.Check(Path.Combine(baseDir, new string('b', 200 - baseDir.Length)), "Mod", null));
        Assert.False(Directory.Exists(baseDir));   // the check creates no folders
    }

    [Fact]
    public void Location_Check_Knows_Game_Launcher_And_Original_Folders()
    {
        using var core = new TestCore();
        var location = Location(core);
        string game = Path.Combine(core.Root, "Spiel");
        Directory.CreateDirectory(Path.Combine(game, "sub"));
        File.WriteAllText(Path.Combine(game, "Among Us.exe"), "");

        var expected = File.ReadAllLines(Golden.Generated("locations.txt")).Where(l => l.StartsWith("Game|", StringComparison.Ordinal) || l.StartsWith("Original|", StringComparison.Ordinal))
            .ToDictionary(l => l[..l.IndexOf('|')], l => l[(l.IndexOf('|') + 1)..]);
        Assert.Equal(expected["Game"], location.Check(Path.Combine(game, "sub", "neu"), "Mod", null));
        Assert.Equal(expected["Original"], location.Check(Path.Combine(game, "sub"), "Mod", Path.Combine(game, "Among Us.exe")));
        Assert.Equal("Hier liegt der Launcher selbst. Wähle einen anderen Ordner.", location.Check(Path.Combine(core.Paths.InstallDirectory, "x"), "Mod", null));
        Assert.Equal("Hier liegt der Launcher selbst. Wähle einen anderen Ordner.", location.Check(core.Paths.DataDirectory, "Mod", null));
        Assert.Null(location.Check(Path.Combine(core.Root, "Mods", "tiefer"), "Mod", null));
        Assert.Empty(Directory.GetFiles(core.Root, ".amongus-launcher-probe-*"));   // probe gone again
    }

    [Fact]
    public void Same_Folder_Matches_Version_1()
    {
        using var core = new TestCore();
        var location = Location(core);
        string same = File.ReadAllLines(Golden.Generated("locations.txt")).First(l => l.StartsWith("Same|", StringComparison.Ordinal));
        Assert.Equal(same, "Same|" + string.Join("|", location.Same(@"C:\Mods\", @"c:\mods"), location.Same(@"C:\", @"C:"),
            location.Same(null, "x"), location.Same(@"C:\a<b", @"C:\a<b"), location.Same(@"C:\a\..\b", @"C:\b")));
        string samePath = File.ReadAllLines(Golden.Generated("locations.txt")).First(l => l.StartsWith("SamePath|", StringComparison.Ordinal));
        var setup = core.Core.Setup;
        Assert.Equal(samePath, "SamePath|" + string.Join("|", setup.SamePath(@"C:\Mods\", @"c:\mods"), setup.SamePath(@"C:\a<b", @"C:\a<b"),
            setup.SamePath("", ""), setup.SamePath(@"C:\", @"C:\")));
    }

    [Fact]
    public void Zip_Names_Without_Utf8_Flag_Are_Read_Like_Version_1()
    {
        Assert.SkipUnless(ModFiles.LegacyEntryNameEncoding.CodePage == 1252,
            "Golden files come from a system with ANSI code page 1252");
        var expected = File.ReadAllLines(Golden.Generated("zip.txt"));
        var actual = new List<string>();
        using var temp = new TempFolder();
        foreach (string zip in new[] { "zip-oem.zip", "zip-ansi.zip", "zip-utf8.zip" })
        {
            string target = Path.Combine(temp.Path, zip);
            ModFiles.ExtractZip(Golden.Generated(zip), target);
            foreach (string f in Directory.GetFiles(target, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
                actual.Add(zip + "|" + Escape(f[(target.Length + 1)..]));
        }
        Assert.Equal(expected, actual);
        Assert.True(File.Exists(Path.Combine(temp.Path, "zip-ansi.zip", "Ä-ansi ü ß.txt")));
    }

    private static string Escape(string s)
    {
        var sb = new StringBuilder();
        foreach (char c in s) sb.Append(c < 128 ? c.ToString() : "\\u" + ((int)c).ToString("X4", System.Globalization.CultureInfo.InvariantCulture));
        return sb.ToString();
    }

    [Fact]
    public void Main_Icon_Of_A_Real_Program_Is_Read_As_Ico()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "notepad.exe exists only on Windows");
        string notepad = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "notepad.exe");
        byte[]? ico = PeIconReader.ReadMainIcon(notepad);
        Assert.NotNull(ico);
        Assert.Equal([0, 0, 1, 0], ico[..4]);
        int count = BitConverter.ToUInt16(ico, 4);
        Assert.True(count > 0);
        // Every image lies within the file and starts with PNG or a BITMAPINFOHEADER (40)
        for (int i = 0; i < count; i++)
        {
            int size = BitConverter.ToInt32(ico, 6 + i * 16 + 8);
            int offset = BitConverter.ToInt32(ico, 6 + i * 16 + 12);
            Assert.InRange(offset + size, 0, ico.Length);
            bool png = ico[offset] == 0x89 && ico[offset + 1] == (byte)'P';
            Assert.True(png || BitConverter.ToInt32(ico, offset) == 40, $"Bild {i}");
        }
    }

    [Fact]
    public void Broken_Or_Missing_Programs_Give_No_Icon()
    {
        using var temp = new TempFolder();
        string broken = Path.Combine(temp.Path, "kaputt.exe");
        File.WriteAllBytes(broken, [(byte)'M', (byte)'Z', .. new byte[100]]);
        Assert.Null(PeIconReader.ReadMainIcon(broken));
        Assert.Null(PeIconReader.ReadMainIcon(Path.Combine(temp.Path, "fehlt.exe")));
        Assert.Null(PeIconReader.ReadMainIcon(Encoding.ASCII.GetBytes("not a program")));

        // Real program, cut off in the middle of the resource part
        string notepad = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "notepad.exe");
        if (File.Exists(notepad))
        {
            byte[] bytes = File.ReadAllBytes(notepad);
            for (int cut = 64; cut < bytes.Length; cut += bytes.Length / 37)
                _ = PeIconReader.ReadMainIcon(bytes[..cut]);   // must not throw
        }
    }
}

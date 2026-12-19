using System.Text;
using AmongGooseInstaller.Core.Data;
using AmongGooseInstaller.Core.Mods;
using AmongGooseInstaller.Core.Net;

namespace AmongGooseInstaller.Tests.Core;

/// <summary>The reader of <c>mods.json</c>: rules for mods, versions and links.</summary>
public class ModCatalogTests
{
    private const string Tor = "Among Us The Other Roles";
    private const string Id = "1xPQ54EQRFVAoVHqvWyIFlA7PLujZYt9H";
    private static readonly string Sha = new('a', 64);

    private static string Version(string version = "4.8.1", string? drive = Id, string extra = "") =>
        "{\"version\":\"" + version + "\"" + (drive == null ? "" : $",\"drive\":\"{drive}\"") + extra + "}";

    private static string Mod(string folder = Tor, string versions = "", string extra = "") =>
        "{\"kind\":\"mod\",\"folder\":" + System.Text.Json.JsonSerializer.Serialize(folder) + extra + ",\"versions\":[" +
        (versions.Length == 0 ? Version() : versions) + "]}";

    private static string Link(string name = "Shadow Saloon", string? url = "https://shadowsaloon.net", string extra = "") =>
        "{\"kind\":\"link\",\"name\":\"" + name + "\"" + (url == null ? "" : $",\"url\":\"{url}\"") + extra + "}";

    private static string File(params string[] entries) => "{\"schema\":1,\"entries\":[" + string.Join(",", entries) + "]}";

    // ── valid file ───────────────────────────────────────────────────────

    [Fact]
    public void A_Valid_File_Becomes_Mods_Versions_And_Links()
    {
        string json = File(
            Mod(Tor, Version("4.8.1", Id, $",\"sha256\":\"{Sha.ToUpperInvariant()}\",\"amongUs\":\"2026.12.1\",\"date\":\"2026-12-15\",\"notes\":\"Runs on 2026.12.1\"") +
                     "," + Version("4.8.0", "1QAhQBKGd21nQtp5r4ZNiRdUbklxMD6LF"), ",\"icon\":\"tor\""),
            Mod("Among Us The Other Roles GMIA", Version("1.4.1")),
            Link(extra: ",\"text_de\":\"Spiele mit Freunden im Browser\",\"icon\":\"saloon\""));

        var catalog = ModCatalog.Parse(json);

        Assert.Empty(catalog.Rejected);
        Assert.Equal([Tor, "Among Us The Other Roles GMIA"], catalog.Mods.Select(m => m.Folder));
        Assert.Equal(["Among Us The Other Roles 4.8.1", "Among Us The Other Roles 4.8.0", "Among Us The Other Roles GMIA 1.4.1"],
                     catalog.Versions.Select(v => v.Name));   // the first version of a mod is the newest
        var newest = catalog.Versions[0];
        Assert.Equal(Tor, newest.Folder);
        Assert.Equal(Id, newest.Drive);
        Assert.Equal(Sha, newest.Sha256);                // stored in lowercase
        Assert.Equal("2026.12.1", newest.AmongUs);
        Assert.Equal("2026-12-15", newest.Date);
        Assert.Equal("tor", newest.Icon);
        Assert.Null(catalog.Versions[1].Sha256);
        var link = Assert.Single(catalog.Links);
        Assert.Equal(new CatalogLink("Shadow Saloon", "Spiele mit Freunden im Browser", "https://shadowsaloon.net", "saloon"), link);
    }

    [Fact]
    public void The_Full_Name_Matches_The_Name_In_installed_json_And_Gives_The_Same_Folder_And_Label()
    {
        var version = ModCatalog.Parse(File(Mod(Tor, Version("4.8.0")))).Versions.Single();

        // This is the name of the copy that launchers write to installed.json: full name from the list (folder + version of mods.json)
        Assert.Equal("Among Us The Other Roles 4.8.0", version.Name);
        Assert.Equal(Tor, version.FolderName);
        Assert.Equal("4.8.0", version.VersionLabel);
        Assert.Equal(Tor + " 4.8.0", ModInstaller.NumberedFolder(version));

        using var temp = new TempFolder();
        var data = new LauncherData(new TestPaths(temp.Path));
        data.Initialize();
        var state = new InstallState(data);
        state.Save(version, Tor);
        state.Load();
        var copy = state.CopiesOf(Tor).Single();
        Assert.Equal(version.Name, copy.Name);   // the same field that "Update verfügbar" compares
        Assert.Equal(Tor, copy.Mod);
    }

    [Fact]
    public void Keys_Are_Case_Insensitive_Comments_And_Trailing_Commas_Are_Allowed_And_Unknown_Fields_Are_Ignored()
    {
        string json = "// Kommentar vorn\n{ \"SCHEMA\": 7, \"Entries\": [ /* Mod */ {\"Kind\":\"mod\",\"FOLDER\":\"" + Tor + "\",\"unbekannt\":{\"a\":[1,2]},\n" +
                      "\"Versions\":[{\"VERSION\":\"1.0\",\"Drive\":\"" + Id + "\",\"AmongUs\":\"2026.1.1\",},],},\n" +
                      "{\"kind\":\"link\",\"NAME\":\"Seite\",\"URL\":\"https://example.org/x\",},], }";

        var catalog = ModCatalog.Parse(json);

        Assert.Empty(catalog.Rejected);
        Assert.Equal("2026.1.1", Assert.Single(catalog.Versions).AmongUs);
        Assert.Equal("Seite", Assert.Single(catalog.Links).Name);
    }

    [Theory]
    [InlineData("\" https://example.org/guide.html \"", "https://example.org/guide.html")]
    [InlineData("\"http://example.org/guide.html\"", null)]
    [InlineData("\"guide.html\"", null)]
    [InlineData("5", null)]
    [InlineData("null", null)]
    public void A_Guide_Applies_To_All_Versions_And_An_Unusable_One_Only_Drops_The_Guide(string value, string? expected)
    {
        var catalog = ModCatalog.Parse(File(Mod(Tor, Version("4.8.1") + "," + Version("4.8.0"), ",\"guide_de\":" + value + ",\"guide_en\":" + value)));

        Assert.Empty(catalog.Rejected);
        Assert.Equal([expected, expected], catalog.Versions.Select(v => v.GuideDe));
        Assert.Equal([expected, expected], catalog.Versions.Select(v => v.GuideEn));
    }

    [Fact]
    public void Old_Notes_Field_Is_Ignored()
    {
        // Older lists still carry "notes" per version; the field is skipped, the version stays valid
        string json = File(Mod(Tor, Version("1.0", Id, ",\"notes\":\"Line \\\"2\\\" with ä\"")));

        Assert.Equal("1.0", ModCatalog.Parse(json).Versions.Single().Name![(Tor.Length + 1)..]);
    }

    [Fact]
    public void A_File_With_A_Bom_Is_Read()
    {
        Assert.Single(ModCatalog.Parse("\uFEFF" + File(Mod())).Versions);
    }

    [Fact]
    public void The_Schema_Is_Read_But_Not_Enforced()
    {
        Assert.Single(ModCatalog.Parse("{\"schema\":99,\"entries\":[" + Mod() + "]}").Versions);
        Assert.Single(ModCatalog.Parse("{\"entries\":[" + Mod() + "]}").Versions);
    }

    // ── broken file ───────────────────────────────────────────────────────

    [Theory]
    [InlineData("")]
    [InlineData("no json")]
    [InlineData("{")]
    [InlineData("{\"entries\":[")]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("42")]
    [InlineData("{\"entries\":{}}")]
    [InlineData("{\"entries\":\"x\"}")]
    [InlineData("{\"Eintraege\":[]}")]
    public void A_File_That_Is_No_Json_Or_Has_No_Entries_Is_Broken(string json)
    {
        var ex = Assert.Throws<ModCatalogException>(() => ModCatalog.Parse(json));

        Assert.Equal("Die Mod-Liste auf dem Server ist fehlerhaft.", ex.Message);
        Assert.False(string.IsNullOrWhiteSpace(ex.Details));
    }

    [Fact]
    public void An_Empty_Entry_List_Is_A_Valid_List_Without_Anything()
    {
        var catalog = ModCatalog.Parse("{\"entries\":[]}");

        Assert.Empty(catalog.Mods);
        Assert.Empty(catalog.Links);
        Assert.Empty(catalog.Versions);
        Assert.Empty(catalog.Rejected);
    }

    // ── entries read individually ────────────────────────────────────────

    [Fact]
    public void One_Bad_Entry_Is_Skipped_And_Logged_And_The_Rest_Stays()
    {
        string json = File("42", "null", "{\"kind\":\"mod\"}", "{\"kind\":3}", "{\"folder\":\"x\"}", "{\"kind\":\"video\"}",
                           Mod(Tor), Link());

        var catalog = ModCatalog.Parse(json);

        Assert.Single(catalog.Mods);
        Assert.Single(catalog.Links);
        Assert.Equal(6, catalog.Rejected.Count);
        Assert.Contains(catalog.Rejected, r => r.Contains("Eintrag 1:", StringComparison.Ordinal) && r.Contains("kein Objekt", StringComparison.Ordinal));
        Assert.Contains(catalog.Rejected, r => r.Contains("unbekannte Art „video“", StringComparison.Ordinal));
        Assert.All(catalog.Rejected, r => Assert.EndsWith("übergangen.", r, StringComparison.Ordinal));
    }

    [Fact]
    public void An_Unknown_Kind_Is_Skipped()
    {
        var catalog = ModCatalog.Parse(File("{\"kind\":\"Mod\",\"folder\":\"A\",\"versions\":[" + Version() + "]}"));   // values count exactly

        Assert.Empty(catalog.Mods);
        Assert.Single(catalog.Rejected);
    }

    // ── mods: folder ────────────────────────────────────────────────────────

    [Theory]
    [InlineData("", "leer")]
    [InlineData("   ", "leer")]
    [InlineData("a/b", "nicht erlaubt")]
    [InlineData("a\\b", "nicht erlaubt")]
    [InlineData("a:b", "nicht erlaubt")]
    [InlineData("a*b", "nicht erlaubt")]
    [InlineData("a?b", "nicht erlaubt")]
    [InlineData("a\"b", "nicht erlaubt")]
    [InlineData("a<b", "nicht erlaubt")]
    [InlineData("a|b", "nicht erlaubt")]
    [InlineData("a\u0001b", "nicht erlaubt")]
    [InlineData(".Mod", "Punkt oder Leerzeichen")]
    [InlineData("Mod.", "Punkt oder Leerzeichen")]
    [InlineData(" Mod", "Punkt oder Leerzeichen")]
    [InlineData("Mod ", "Punkt oder Leerzeichen")]
    [InlineData("..", "Punkt")]
    [InlineData("...", "Punkt")]
    [InlineData("CON", "reservierter")]
    [InlineData("con", "reservierter")]
    [InlineData("Prn", "reservierter")]
    [InlineData("AUX", "reservierter")]
    [InlineData("NUL", "reservierter")]
    [InlineData("COM1", "reservierter")]
    [InlineData("com9", "reservierter")]
    [InlineData("LPT1", "reservierter")]
    [InlineData("lpt9", "reservierter")]
    [InlineData("CON.txt", "reservierter")]
    [InlineData("nul.tar.gz", "reservierter")]
    [InlineData("Among Us", "Original")]
    [InlineData("among us", "Original")]
    [InlineData("AMONG US", "Original")]
    public void A_Folder_That_Cannot_Be_Used_Rejects_The_Mod(string folder, string reason)
    {
        var catalog = ModCatalog.Parse(File(Mod(folder), Mod("Gute Mod")));

        Assert.Equal(["Gute Mod"], catalog.Mods.Select(m => m.Folder));
        var rejected = Assert.Single(catalog.Rejected);
        Assert.Contains(reason, rejected, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Among Us The Other Roles")]
    [InlineData("Among Us The Other Roles GMIA")]
    [InlineData("Among Us Town Of Us 2")]
    [InlineData("Mod ä ö ü ß")]
    [InlineData("CONSOLE")]       // only starts like a reserved name
    [InlineData("COM10")]
    [InlineData("Among Us 2")]
    [InlineData("A.B")]
    public void A_Usable_Folder_Is_Taken_Letter_For_Letter_And_Is_Its_Own_Folder_Name(string folder)
    {
        var version = ModCatalog.Parse(File(Mod(folder))).Versions.Single();

        Assert.Equal(folder, version.FolderName);   // last check rule: exactly the raw value
    }

    [Fact]
    public void A_Folder_That_An_Earlier_Entry_Has_Is_Rejected_Ignoring_Case()
    {
        var catalog = ModCatalog.Parse(File(Mod("Mod A", Version("1.0")), Mod("MOD a", Version("2.0")), Mod("Mod B")));

        Assert.Equal(["Mod A", "Mod B"], catalog.Mods.Select(m => m.Folder));
        Assert.Contains("früheren Mod", Assert.Single(catalog.Rejected), StringComparison.Ordinal);
    }

    [Fact]
    public void A_Rejected_Earlier_Entry_Does_Not_Block_The_Folder()
    {
        var catalog = ModCatalog.Parse(File("{\"kind\":\"mod\",\"folder\":\"Mod A\",\"versions\":[]}", Mod("Mod A")));

        Assert.Equal(["Mod A"], catalog.Mods.Select(m => m.Folder));
    }

    [Fact]
    public void A_Mod_Without_Folder_Or_Versions_Or_A_Valid_Version_Is_Rejected()
    {
        var catalog = ModCatalog.Parse(File(
            "{\"kind\":\"mod\",\"versions\":[" + Version() + "]}",
            "{\"kind\":\"mod\",\"folder\":\"A\"}",
            "{\"kind\":\"mod\",\"folder\":\"B\",\"versions\":{}}",
            "{\"kind\":\"mod\",\"folder\":\"C\",\"versions\":[]}",
            "{\"kind\":\"mod\",\"folder\":\"D\",\"versions\":[" + Version("x") + "]}",
            "{\"kind\":\"mod\",\"folder\":7,\"versions\":[" + Version() + "]}"));

        Assert.Empty(catalog.Mods);
        Assert.Equal(7, catalog.Rejected.Count);   // "D" reports the version and then "keine gültige Version"
    }

    // ── versions ───────────────────────────────────────────────────────────

    [Theory]
    [InlineData("4")]
    [InlineData("4.8")]
    [InlineData("4.8.1")]
    [InlineData("2026.12.1")]
    [InlineData("1.2.3.4")]
    [InlineData("007")]
    public void Valid_Version_Numbers(string version)
    {
        Assert.Equal(version, ModCatalog.Parse(File(Mod(Tor, Version(version)))).Versions.Single().VersionLabel);
    }

    [Theory]
    [InlineData("")]
    [InlineData("v4.8.1")]
    [InlineData("4.8.")]
    [InlineData(".8")]
    [InlineData("4..8")]
    [InlineData("4.8.1-beta")]
    [InlineData("4.8 1")]
    [InlineData(" 4.8")]
    [InlineData("4.8\\n")]            // the appended line break: \z instead of $
    [InlineData("\\u0664.8")]         // Arabic-Indic digit: ASCII digits only
    [InlineData("abc")]
    public void Invalid_Version_Numbers_Reject_The_Version(string version)
    {
        var catalog = ModCatalog.Parse(File(Mod(Tor, Version(version) + "," + Version("1.0"))));

        Assert.Equal(["1.0"], catalog.Versions.Select(v => v.VersionLabel));
        Assert.Single(catalog.Rejected);
    }

    [Fact]
    public void A_Number_As_Version_Is_Rejected()
    {
        var catalog = ModCatalog.Parse(File(Mod(Tor, "{\"version\":4.8,\"drive\":\"" + Id + "\"}" + "," + Version("1.0"))));

        Assert.Equal(["1.0"], catalog.Versions.Select(v => v.VersionLabel));
        Assert.Contains("kein Text", Assert.Single(catalog.Rejected), StringComparison.Ordinal);
    }

    [Fact]
    public void A_Duplicate_Version_In_The_Same_Mod_Is_Rejected_But_Not_In_Another_Mod()
    {
        var catalog = ModCatalog.Parse(File(Mod("Mod A", Version("1.0") + "," + Version("1.0", "1BBBBBBBBBBBBBBBBBB")), Mod("Mod B", Version("1.0"))));

        Assert.Equal(["Mod A 1.0", "Mod B 1.0"], catalog.Versions.Select(v => v.Name));
        Assert.Equal(Id, catalog.Versions[0].Drive);   // the first one stays
        Assert.Contains("schon", Assert.Single(catalog.Rejected), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("zu kurz")]
    [InlineData("has spaces and is long enough")]
    [InlineData("https://example.org/datei.zip")]
    [InlineData("kurz")]
    public void An_Unusable_Drive_Value_Rejects_The_Version(string? drive)
    {
        var catalog = ModCatalog.Parse(File(Mod(Tor, Version("2.0", drive) + "," + Version("1.0"))));

        Assert.Equal(["1.0"], catalog.Versions.Select(v => v.VersionLabel));
        Assert.Single(catalog.Rejected);
    }

    [Fact]
    public void A_Drive_Share_Link_Is_Reduced_To_The_File_Id()
    {
        var version = ModCatalog.Parse(File(Mod(Tor, Version("1.0", $"https://drive.google.com/file/d/{Id}/view?usp=sharing")))).Versions.Single();

        Assert.Equal(Id, version.Drive);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData("zz")]
    public void A_Checksum_That_Is_Not_64_Hex_Characters_Rejects_The_Version(string sha)
    {
        var catalog = ModCatalog.Parse(File(Mod(Tor, Version("2.0", Id, $",\"sha256\":\"{sha}\"") + "," + Version("1.0"))));

        Assert.Equal(["1.0"], catalog.Versions.Select(v => v.VersionLabel));
        Assert.Contains("64 Hex", Assert.Single(catalog.Rejected), StringComparison.Ordinal);
    }

    [Fact]
    public void A_Checksum_With_Too_Many_Or_Non_Hex_Characters_Is_Rejected()
    {
        var catalog = ModCatalog.Parse(File(Mod(Tor,
            Version("3.0", Id, $",\"sha256\":\"{Sha}a\"") + "," + Version("2.0", Id, $",\"sha256\":\"{new string('g', 64)}\"") + "," + Version("1.0", Id, ",\"sha256\":null"))));

        Assert.Equal(["1.0"], catalog.Versions.Select(v => v.VersionLabel));   // null counts as not given
        Assert.Equal(2, catalog.Rejected.Count);
    }

    [Fact]
    public void Optional_Fields_Of_The_Wrong_Type_Reject_The_Version()
    {
        var catalog = ModCatalog.Parse(File(Mod(Tor,
            Version("3.0", Id, ",\"sha256\":5") + "," + Version("2.0", Id, ",\"amongUs\":[1]") + "," + Version("1.0", Id, ",\"date\":true"))));

        Assert.Empty(catalog.Versions);
        Assert.Single(catalog.Rejected, r => r.Contains("keine gültige Version", StringComparison.Ordinal));
        Assert.Equal(4, catalog.Rejected.Count);
    }

    // ── links ──────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("http://shadowsaloon.net")]
    [InlineData("file:///C:/Windows/notepad.exe")]
    [InlineData("ftp://example.org/x")]
    [InlineData("shadowsaloon.net")]
    [InlineData("/relativ/pfad")]
    [InlineData("//example.org/x")]
    [InlineData("javascript:alert(1)")]
    [InlineData("steam://install/945360")]
    [InlineData("https://")]
    [InlineData("")]
    [InlineData(null)]
    public void A_Link_Without_An_Absolute_Https_Address_Is_Rejected(string? url)
    {
        var catalog = ModCatalog.Parse(File(Link("Seite", url), Link("Gute Seite")));

        Assert.Equal(["Gute Seite"], catalog.Links.Select(l => l.Name));
        Assert.Contains("https", Assert.Single(catalog.Rejected), StringComparison.Ordinal);
    }

    [Fact]
    public void A_Link_Needs_A_Name_And_Link_Names_Are_Unique_Ignoring_Case()
    {
        var catalog = ModCatalog.Parse(File(Link("", "https://a.example"), "{\"kind\":\"link\",\"url\":\"https://a.example\"}",
                                            Link("Seite", "https://a.example"), Link("SEITE", "https://b.example"), Link("Andere", "https://b.example")));

        Assert.Equal(["Seite", "Andere"], catalog.Links.Select(l => l.Name));
        Assert.Equal(3, catalog.Rejected.Count);
    }

    [Fact]
    public void A_Link_Without_Text_Or_Icon_Gets_An_Empty_Text_And_No_Icon()
    {
        var link = ModCatalog.Parse(File(Link("Seite", "https://example.org"))).Links.Single();

        Assert.Equal("", link.Text);
        Assert.Null(link.Icon);
    }

    [Fact]
    public void Links_And_Mods_Keep_Their_Own_Order()
    {
        var catalog = ModCatalog.Parse(File(Link("Zwei", "https://b.example"), Mod("Mod A"), Link("Eins", "https://a.example"), Mod("Mod B")));

        Assert.Equal(["Zwei", "Eins"], catalog.Links.Select(l => l.Name));   // order of the file
        Assert.Equal(["Mod A", "Mod B"], catalog.Mods.Select(m => m.Folder));
    }

    [Theory]
    [InlineData("https://shadowsaloon.net", true)]
    [InlineData("HTTPS://shadowsaloon.net/x?y=1", true)]
    [InlineData(" https://shadowsaloon.net ", true)]
    [InlineData("http://shadowsaloon.net", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("https:/x", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsHttps_Checks_The_Address_Again_Before_Opening(string? url, bool expected) =>
        Assert.Equal(expected, ModCatalog.IsHttps(url));

    // ── loading from GitHub ────────────────────────────────────────────────

    [Fact]
    public async Task Loading_Reads_The_mods_json_From_The_Feed_Address()
    {
        using var server = new LocalHttpServer(_ => Reply.Ok(Encoding.UTF8.GetBytes(File(Mod(Tor), Link())), "application/octet-stream"));
        using var download = new FileDownload(null, null, server.BaseUrl + "/drive", server.BaseUrl + "/feed");

        var catalog = await ModCatalog.LoadAsync(download, TestContext.Current.CancellationToken);

        Assert.Single(catalog.Versions);
        Assert.Equal("/feed/mods.json", Assert.Single(server.Requests).Path);
    }
}

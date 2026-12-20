using System.Security.Cryptography;
using System.Text;
using AmongGooseInstaller.App.Startup;
using AmongGooseInstaller.Core.Net;
using AmongGooseInstaller.Tests.Core;
using AmongGooseInstaller.Tests.Flows;

namespace AmongGooseInstaller.Tests.Startup;

/// <summary>The check <c>--check-sources</c>: both stages against a local server.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public class CheckSourcesTests
{
    private static readonly Version Own = new(2, 0, 0);
    private static readonly byte[] OwnExe = Encoding.ASCII.GetBytes("diese Datei");
    private static readonly string OwnSha = Convert.ToHexStringLower(SHA256.HashData(OwnExe));
    private static readonly (string, string)[] Ids = [("exe", Flow.UpdateExeId)];

    /// <summary>What the server serves (text files under <c>/feed/</c>, EXE and ZIP under the Drive IDs); <c>null</c> = 404.</summary>
    private sealed record Drive(string? Mods = null, string? Launcher = null, byte[]? Exe = null, byte[]? Zip = null, bool ZipPage = false);

    private static string LauncherJson(string version = "2.0.0", string? sha = null, string? drive = Flow.UpdateExeId) =>
        "{\"version\":\"" + version + "\",\"file\":\"AmongUsModInstaller.exe\",\"sha256\":\"" + (sha ?? OwnSha) + "\"" +
        (drive == null ? "" : ",\"drive\":\"" + drive + "\"") + "}";

    private static string ModsWithZip(string sha = "") => Flow.ModsJson([new Core_Version("Mod 1.0", "flow-zip-a", sha).V]);

    private sealed record Core_Version(string Name, string Drive, string Sha)
    {
        public AmongGooseInstaller.Core.Mods.ModVersion V => new() { Name = Name, Folder = "Mod", Drive = Drive, Sha256 = Sha.Length == 0 ? null : Sha };
    }

    private static Func<ReceivedRequest, Reply> Serve(Drive d) => r =>
    {
        Reply Text(string? s) => s == null ? Reply.Error(404, "Not Found") : Reply.Ok(Encoding.UTF8.GetBytes(s), "application/octet-stream");
        Reply Bytes(byte[]? b) => b == null ? Reply.Error(404, "Not Found") : Reply.Ok(b, "application/octet-stream");
        if (Flow.IsFeed(r, FeedSource.ModsJson)) return Text(d.Mods);
        if (Flow.IsFeed(r, FeedSource.OwnLauncherJson)) return Text(d.Launcher);
        if (Flow.IsFile(r, Flow.UpdateExeId)) return Bytes(d.Exe);
        if (Flow.IsFile(r, "flow-zip-a"))
            return d.ZipPage ? Reply.Ok(Encoding.UTF8.GetBytes("<html>Virenscan</html>"), "text/html; charset=utf-8") : Bytes(d.Zip);
        return Reply.Error(404, "Not Found");
    };

    private static async Task<(int Code, string Text)> Run(Drive d, bool afterUpload)
    {
        using var server = new LocalHttpServer(Serve(d));
        using var download = new FileDownload(null, null, server.BaseUrl + "/drive", server.BaseUrl + "/feed");
        using var temp = new TempFolder();
        string exe = Path.Combine(temp.Path, "own.exe");
        await File.WriteAllBytesAsync(exe, OwnExe, TestContext.Current.CancellationToken);
        var output = new StringWriter();

        int code = await CheckSources.RunAsync(afterUpload, download, Ids, Own, exe, temp.Path, output, TestContext.Current.CancellationToken);

        Assert.Empty(Directory.GetFiles(temp.Path, "*check-sources*"));   // the downloaded EXE does not stay behind
        return (code, output.ToString());
    }

    private static readonly byte[] Pk = [(byte)'P', (byte)'K', 3, 4, 0, 0];
    private static readonly string ZipSha = Convert.ToHexStringLower(SHA256.HashData(Pk));

    [Fact]
    public async Task Stage_One_Is_Green_When_Every_Source_Answers()
    {
        var (code, text) = await Run(new Drive("{}", "{}", [1, 2, 3]), afterUpload: false);

        Assert.Equal(0, code);
        Assert.Contains("OK     mods.json auf GitHub: erreichbar", text, StringComparison.Ordinal);
        Assert.Contains("OK     " + FeedSource.OwnLauncherJson + " auf GitHub: erreichbar", text, StringComparison.Ordinal);
        Assert.Contains("OK     exe: erreichbar", text, StringComparison.Ordinal);
        Assert.Contains("Ergebnis: alles gut", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Version 2.0.0", text, StringComparison.Ordinal);   // stage 2 does not run along
    }

    [Fact]
    public async Task Stage_One_Names_The_Feed_File_That_GitHub_Refuses()
    {
        var (code, text) = await Run(new Drive("{}", null, [1]), afterUpload: false);

        Assert.Equal(1, code);
        Assert.Contains("FEHLER " + FeedSource.OwnLauncherJson + " auf GitHub: ", text, StringComparison.Ordinal);
        Assert.Contains("Antwort 404 (Not Found)", text, StringComparison.Ordinal);
        Assert.Contains("Ergebnis: 1 Befund", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Stage_One_Names_The_Exe_Id_That_Drive_Refuses()
    {
        var (code, text) = await Run(new Drive("{}", "{}", null), afterUpload: false);

        Assert.Equal(1, code);
        Assert.Contains("FEHLER exe: ", text, StringComparison.Ordinal);
        Assert.Contains("Google Drive gibt die Datei gerade nicht heraus", text, StringComparison.Ordinal);
        Assert.Contains("Ergebnis: 1 Befund", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Stage_One_Finds_The_Warning_Page_Instead_Of_The_File()
    {
        using var server = new LocalHttpServer(_ => Reply.Ok(Encoding.UTF8.GetBytes("<html>Hinweis</html>"), "text/html"));
        using var download = new FileDownload(null, null, server.BaseUrl + "/drive", server.BaseUrl + "/feed");
        var output = new StringWriter();

        int code = await CheckSources.RunAsync(false, download, Ids, Own, "x", Path.GetTempPath(), output, TestContext.Current.CancellationToken);

        Assert.Equal(1, code);
        Assert.Equal(3, output.ToString().Split("FEHLER", StringSplitOptions.None).Length - 1);
        Assert.Contains("Hinweisseite (text/html)", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Stage_Two_Is_Green_With_A_Matching_Launcher_And_A_Good_List()
    {
        var (code, text) = await Run(new Drive(ModsWithZip(ZipSha), LauncherJson(), OwnExe, Pk), afterUpload: true);

        Assert.Equal(0, code);
        Assert.Contains("OK     launcher.json auf GitHub: Version 2.0.0", text, StringComparison.Ordinal);
        Assert.Contains("OK     EXE unter der Drive-ID: Prüfsumme " + OwnSha, text, StringComparison.Ordinal);
        Assert.Contains("OK     mods.json auf GitHub: 1 Mod, 0 Verweise, 1 ZIP mit Prüfsumme angefragt.", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Stage_Two_Fails_While_GitHub_Still_Has_The_Old_Version()
    {
        var (code, text) = await Run(new Drive("{}", LauncherJson("1.3.0"), OwnExe), afterUpload: true);

        Assert.Equal(1, code);
        Assert.Contains("FEHLER launcher.json auf GitHub nennt Version „1.3.0“, dieser Launcher ist 2.0.0.", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Stage_Two_Finds_A_Missing_Or_Unusable_Drive_Field()
    {
        foreach (string? drive in new string?[] { null, "kurz" })
        {
            var (code, text) = await Run(new Drive("{}", LauncherJson(drive: drive), OwnExe), afterUpload: true);

            Assert.Equal(1, code);
            Assert.Contains("kein brauchbares „drive“", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Stage_Two_Finds_A_Wrong_Checksum_And_A_Different_File()
    {
        var (code, text) = await Run(new Drive("{}", LauncherJson(sha: new string('0', 64)), OwnExe), afterUpload: true);
        Assert.Equal(1, code);
        Assert.Contains("hat die Prüfsumme " + OwnSha + ", die launcher.json nennt " + new string('0', 64), text, StringComparison.Ordinal);

        byte[] other = [9, 9, 9];
        (code, text) = await Run(new Drive("{}", LauncherJson(sha: Convert.ToHexStringLower(SHA256.HashData(other))), other), afterUpload: true);
        Assert.Equal(1, code);
        Assert.Contains("ist nicht diese Datei", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Stage_Two_Reports_A_Broken_List_And_Rejected_Entries()
    {
        var (code, text) = await Run(new Drive("no json", LauncherJson(), OwnExe), afterUpload: true);
        Assert.Equal(1, code);
        Assert.Contains("FEHLER mods.json auf GitHub lässt sich nicht lesen: Die Mod-Liste auf dem Server ist fehlerhaft.", text, StringComparison.Ordinal);

        (code, text) = await Run(new Drive("{\"entries\":[{\"kind\":\"link\",\"name\":\"X\",\"url\":\"http://x\"}]}", LauncherJson(), OwnExe), afterUpload: true);
        Assert.Equal(1, code);
        Assert.Contains("FEHLER mods.json: Eintrag 1", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Stage_Two_Finds_A_Zip_That_Is_No_Zip_And_A_Zip_Drive_Refuses()
    {
        var (code, text) = await Run(new Drive(ModsWithZip(ZipSha), LauncherJson(), OwnExe, [1, 2, 3, 4]), afterUpload: true);
        Assert.Equal(1, code);
        Assert.Contains("Mod 1.0: die Datei unter der Drive-ID ist keine ZIP", text, StringComparison.Ordinal);

        (code, text) = await Run(new Drive(ModsWithZip(ZipSha), LauncherJson(), OwnExe, ZipPage: true), afterUpload: true);
        Assert.Equal(1, code);
        Assert.Contains("Mod 1.0: ", text, StringComparison.Ordinal);
        Assert.Contains("Hinweisseite", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Versions_Without_A_Checksum_Are_Not_Probed()
    {
        var (code, text) = await Run(new Drive(ModsWithZip(""), LauncherJson(), OwnExe, Zip: null), afterUpload: true);

        Assert.Equal(0, code);   // the ZIP does not exist (404) but is not requested
        Assert.Contains("0 ZIPs mit Prüfsumme angefragt", text, StringComparison.Ordinal);
    }
}

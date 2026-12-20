using System.Net;
using System.Text;
using AmongGooseInstaller.Core.Launcher;
using AmongGooseInstaller.Core.Mods;
using AmongGooseInstaller.Core.Net;

namespace AmongGooseInstaller.Tests.Publishing;

/// <summary>
/// The two text files come from fixed GitHub addresses, the repo contains
/// <c>feed/mods.json</c> and <c>feed/launcher.json</c>, and <c>drive-ids.txt</c> now only lists the EXE.
/// </summary>
public class FeedFilesTests
{
    private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string source = "")
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Path.GetDirectoryName(source) ?? "" })
            for (var dir = start.Length == 0 ? null : new DirectoryInfo(start); dir != null; dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "publishing", "write-launcher-json.ps1"))) return dir.FullName;
        throw new InvalidOperationException("publishing\\write-launcher-json.ps1 not found");
    }

    private static string Feed(string file) => File.ReadAllText(Path.Combine(RepoRoot(), "feed", file), Encoding.UTF8);

    [Fact]
    public void The_Feed_Base_Is_The_Fixed_GitHub_Address()
    {
        Assert.Equal("https://raw.githubusercontent.com/JFU86/AmongGooseInstaller/main/feed", FeedSource.Base);
        Assert.Equal("https://raw.githubusercontent.com/JFU86/AmongGooseInstaller/main/feed/mods.json", FeedSource.Url(FeedSource.Base, FeedSource.ModsJson));
        Assert.Equal("http://x/feed/launcher.json", FeedSource.Url("http://x/feed/", FeedSource.LauncherJson));
        Assert.Equal(["mods.json", OperatingSystem.IsWindows() ? "launcher.json" : "launcher-linux.json"], FeedSource.AllFiles());
    }

    /// <summary>Remembers the addresses and answers like GitHub with <c>text/plain</c>.</summary>
    private sealed class RecordingHandler : HttpMessageHandler
    {
        public List<Uri> Uris { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Uris.Add(request.RequestUri!);
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}", Encoding.UTF8, "text/plain") };
            return Task.FromResult(response);
        }
    }

    [Fact]
    public async Task Without_A_Redirect_The_Download_Asks_GitHub_For_Both_Files_And_Never_Drive()
    {
        var handler = new RecordingHandler();
        using var download = new FileDownload(handler);

        await download.DownloadFeedStringAsync(FeedSource.ModsJson, TestContext.Current.CancellationToken);
        await download.ProbeFeedAsync(FeedSource.LauncherJson, 2, TestContext.Current.CancellationToken);

        Assert.Equal(["https://raw.githubusercontent.com/JFU86/AmongGooseInstaller/main/feed/mods.json",
                      "https://raw.githubusercontent.com/JFU86/AmongGooseInstaller/main/feed/launcher.json"],
                     handler.Uris.Select(u => u.AbsoluteUri));
    }

    [Fact]
    public void The_Feed_List_Holds_Tor_4_8_1_First_And_Is_Read_Without_Rejections()
    {
        ModCatalog catalog = ModCatalog.Parse(Feed("mods.json"));

        Assert.Empty(catalog.Rejected);
        Assert.Equal(["Among Us The Other Roles", "Among Us The Other Roles GMIA"], catalog.Mods.Select(m => m.Folder));
        Assert.Equal(["4.8.1", "4.8.0"], catalog.Mods[0].Versions.Select(v => v.VersionLabel));
        Assert.All(catalog.Versions, v => Assert.NotNull(FileDownload.ParseDriveId(v.Drive)));
        Assert.Equal("2026.12.1", catalog.Mods[0].Versions[0].AmongUs);
        Assert.Equal(["Shadow Saloon"], catalog.Links.Select(l => l.Name));
    }

    /// <summary>The addresses of the guides in the feed and the template lead to files that exist in <c>guides/</c>.</summary>
    [Theory]
    [InlineData("feed/mods.json")]
    [InlineData("publishing/mods.example.json")]
    public void Every_Mod_Has_A_German_And_An_English_Guide_That_Lie_In_The_Repo(string list)
    {
        const string pages = "https://jfu86.github.io/AmongGooseInstaller/";
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot(), list)));

        string[] guides = doc.RootElement.GetProperty("entries").EnumerateArray()
            .Where(e => e.GetProperty("kind").GetString() == "mod")
            .SelectMany(e => new[] { e.GetProperty("guide_de").GetString()!, e.GetProperty("guide_en").GetString()! }).ToArray();

        Assert.Equal(4, guides.Distinct().Count());
        Assert.Equal(["-de.html", "-en.html", "-de.html", "-en.html"], guides.Select(g => g[^8..]));
        Assert.All(guides, g =>
        {
            Assert.StartsWith(pages + "guides/", g, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(RepoRoot(), g[pages.Length..])), g);
        });
    }

    [Fact]
    public void The_Windows_And_Linux_Feed_Launchers_Name_Their_File_And_The_Same_Version()
    {
        LauncherManifest windows = LauncherUpdate.Parse(Feed("launcher.json"));
        LauncherManifest linux = LauncherUpdate.Parse(Feed("launcher-linux.json"));

        Assert.Equal("AmongUsModInstaller.exe", windows.File);
        Assert.Equal("AmongUsModInstaller", linux.File);
        Assert.All(new[] { windows, linux }, m =>
        {
            Assert.Matches("^[0-9a-f]{64}$", m.Sha256);
            Assert.True(Version.Parse(m.Version!) >= new Version(2, 0, 0));
        });
        Assert.Equal(windows.Version, linux.Version);
    }

    [Fact]
    public void Drive_Ids_Keeps_Only_The_Launcher_Files()
    {
        string[] lines = File.ReadAllLines(Path.Combine(RepoRoot(), "publishing", "drive-ids.txt"), Encoding.UTF8)
            .Where(l => l.Length > 0 && !l.StartsWith('#')).ToArray();

        Assert.StartsWith("exe=", lines[0], StringComparison.Ordinal);
        Assert.All(lines.Skip(1), l => Assert.StartsWith("linux=", l, StringComparison.Ordinal));
    }
}

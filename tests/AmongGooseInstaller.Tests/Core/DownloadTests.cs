using System.Net;
using System.Text;
using AmongGooseInstaller.Core.Net;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.Tests.Core;

/// <summary>Download via HttpClient against a server on 127.0.0.1 (network).</summary>
public class DownloadTests
{
    /// <summary>Watchdog with a 50 ms tick: notice after 200 ms, abort after 1 s without data.</summary>
    private static readonly DownloadTimings Fast = new(TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(200),
                                                        TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(250));

    private static readonly byte[] Body = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("Among Us Mod ", 40_000)));
    private const string DriveId = "1AbCdEfGhIjKlMnOp";

    private static FileDownload Client(LocalHttpServer server, DownloadTimings? timings = null) =>
        new(null, timings ?? Fast, server.BaseUrl + "/drive", server.BaseUrl + "/feed");

    private static bool IsDrive(ReceivedRequest r) => r.Path.StartsWith("/drive", StringComparison.Ordinal);

    private static ReceivedRequest Single(LocalHttpServer server) => Assert.Single(server.Requests);

    [Fact]
    public async Task Drive_Download_Reports_Progress_And_Writes_The_File()
    {
        using var server = new LocalHttpServer(_ => new Reply { Chunks = LocalHttpServer.Split(Body, 8), Pause = TimeSpan.FromMilliseconds(80) });
        using var temp = new TempFolder();
        using var download = Client(server);
        var reports = new List<DownloadProgress>();
        string file = Path.Combine(temp.Path, "mod.zip");

        await download.DownloadFileAsync(DriveId, file, reports.Add, TestContext.Current.CancellationToken);

        Assert.Equal(Body, File.ReadAllBytes(file));
        var request = Single(server);
        Assert.Equal($"/drive?id={DriveId}&export=download&confirm=t", request.Path);
        Assert.Null(request.Header("Authorization"));   // Drive is downloaded without credentials
        Assert.True(reports.Count >= 2, $"{reports.Count} Meldungen");
        Assert.Equal(100, reports[^1].Percent);   // last state always reported
        Assert.All(reports, r => Assert.Equal(Body.Length, r.Total));
    }

    [Fact]
    public async Task A_Share_Link_Is_Reduced_To_The_File_Id()
    {
        using var server = new LocalHttpServer(_ => Reply.Ok(Body));
        using var temp = new TempFolder();
        using var download = Client(server);

        await download.DownloadFileAsync($"https://drive.google.com/file/d/{DriveId}/view?usp=sharing", Path.Combine(temp.Path, "a.zip"), null,
                                         TestContext.Current.CancellationToken);

        Assert.Equal($"/drive?id={DriveId}&export=download&confirm=t", Single(server).Path);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("zu kurz")]
    public async Task Without_A_Usable_Id_Nothing_Is_Requested(string? id)
    {
        using var server = new LocalHttpServer(_ => Reply.Ok(Body));
        using var temp = new TempFolder();
        using var download = Client(server);

        await Assert.ThrowsAsync<DriveRefusedException>(() =>
            download.DownloadFileAsync(id, Path.Combine(temp.Path, "a.zip"), null, TestContext.Current.CancellationToken));

        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task Pause_Shows_A_Hint_And_The_Download_Goes_On()
    {
        // 2.5 s pause against "at least 1 s without data": 1.5 s headroom for a sluggish test machine
        using var server = new LocalHttpServer(_ => new Reply { Chunks = LocalHttpServer.Split(Body, 2), Pause = TimeSpan.FromMilliseconds(2500) });
        using var temp = new TempFolder();
        using var download = Client(server, Fast with { StallAfter = TimeSpan.FromSeconds(8) });
        var reports = new List<DownloadProgress>();

        await download.DownloadFileAsync(DriveId, Path.Combine(temp.Path, "a.zip"), p => { lock (reports) reports.Add(p); },
                                         TestContext.Current.CancellationToken);

        // During the pause the watchdog reports the same state with the time without data (notice "seit … s keine Daten")
        Assert.Contains(reports, r => r.IdleSeconds >= 1 && r.Received < Body.Length);
        Assert.Equal(Body.Length, reports[^1].Received);
    }

    [Fact]
    public async Task Hanging_Download_Stops_With_A_Stall_And_Leaves_The_File_To_The_Caller()
    {
        using var server = new LocalHttpServer(_ => new Reply { Chunks = LocalHttpServer.Split(Body, 4), HangAfter = 1 });
        using var temp = new TempFolder();
        using var download = Client(server);
        string file = Path.Combine(temp.Path, "a.zip");

        var ex = await Assert.ThrowsAsync<DownloadStalledException>(() =>
            download.DownloadFileAsync(DriveId, file, null, TestContext.Current.CancellationToken));

        Assert.Equal("Der Download ist stehen geblieben. Prüfe deine Internetverbindung und versuche es noch einmal.", ex.Message);
        Assert.StartsWith("Seit 1 s keine Daten bei ", ex.Details, StringComparison.Ordinal);
        Assert.Equal(ex.Message, PlainError.Advice(ex));
        // The partial file stays behind, closed; the caller cleans up
        Assert.Equal(LocalHttpServer.Split(Body, 4)[0].Length, new FileInfo(file).Length);
        Assert.Single(server.Requests);   // no second attempt, no second source
    }

    [Fact]
    public async Task Failed_Downloads_Leave_No_Files_Behind_The_Installer_And_The_Update()
    {
        var token = TestContext.Current.CancellationToken;
        using var server = new LocalHttpServer(_ => new Reply { Chunks = LocalHttpServer.Split(Body, 4), HangAfter = 1 });
        using var core = new TestCore(timings: Fast, driveBase: server.BaseUrl + "/drive", feedBase: server.BaseUrl + "/feed");

        // Update: the .part file is removed after the error
        string dest = core.Core.Update.UpdatePath;
        await Assert.ThrowsAsync<DownloadStalledException>(() => AmongGooseInstaller.Core.Launcher.LauncherUpdate.DownloadAsync(core.Core.Download,
            new AmongGooseInstaller.Core.Launcher.LauncherManifest { File = "a.exe", Sha256 = "00", Drive = DriveId }, dest, null, token));
        Assert.False(File.Exists(dest + ".part"));

        // Installer: the working folder including mod.zip is gone
        var mod = new AmongGooseInstaller.Core.Mods.ModVersion { Name = "Mod 1.0", Folder = "Mod", Drive = DriveId };
        Assert.Throws<DownloadStalledException>(() =>
            new AmongGooseInstaller.Core.Mods.ModInstaller(core.Core, mod, null, createShortcut: false, root: Path.Combine(core.Root, "Mods")).InstallMod());
        Assert.Empty(Directory.GetFileSystemEntries(core.Paths.TempDirectory));
    }

    [Fact]
    public async Task Server_Without_Answer_Stalls_Already_While_Connecting()
    {
        using var server = new LocalHttpServer(_ => new Reply { NoResponse = true });
        using var temp = new TempFolder();
        using var download = Client(server);

        await Assert.ThrowsAsync<DownloadStalledException>(() =>
            download.DownloadFileAsync(DriveId, Path.Combine(temp.Path, "a.zip"), null, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task User_Cancel_Stays_A_Cancel()
    {
        using var server = new LocalHttpServer(_ => new Reply { Chunks = LocalHttpServer.Split(Body, 4), HangAfter = 1 });
        using var temp = new TempFolder();
        using var download = Client(server, Fast with { StallAfter = TimeSpan.FromSeconds(30) });
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(400));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            download.DownloadFileAsync(DriveId, Path.Combine(temp.Path, "a.zip"), null, cancel.Token));

        Assert.Single(server.Requests);
    }

    [Theory]
    [InlineData(403, "Forbidden")]
    [InlineData(404, "Not Found")]
    [InlineData(429, "Too Many Requests")]
    public async Task Drive_Refusing_A_File_Is_Reported_As_Such_Without_A_File(int status, string reason)
    {
        using var server = new LocalHttpServer(_ => Reply.Error(status, reason));
        using var temp = new TempFolder();
        using var download = Client(server);
        string file = Path.Combine(temp.Path, "a.zip");

        var zip = await Assert.ThrowsAsync<DriveRefusedException>(() =>
            download.DownloadFileAsync(DriveId, file, null, TestContext.Current.CancellationToken));
        var text = await Assert.ThrowsAsync<FeedRefusedException>(() => download.DownloadFeedStringAsync(FeedSource.ModsJson, TestContext.Current.CancellationToken));

        Assert.Equal("Google Drive gibt die Datei gerade nicht heraus. Bitte später noch einmal versuchen.", zip.Message);
        Assert.Equal($"Antwort {status} ({reason})", zip.Reason);
        Assert.Equal(zip.Reason, zip.Details);
        Assert.Equal($"Antwort {status} ({reason})", text.Reason);
        Assert.Equal("Die Liste lässt sich gerade nicht laden. Bitte später noch einmal versuchen.", PlainError.Advice(text));
        Assert.DoesNotContain("Drive", text.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(file));   // no error page as mod.zip
        Assert.Equal(2, server.Requests.Count);   // one answer, no second route
    }

    [Theory]
    [InlineData(500, "Internal Server Error")]
    [InlineData(503, "Service Unavailable")]
    public async Task Server_Errors_Advise_Trying_Later_Instead_Of_The_Internet_Connection(int status, string reason)
    {
        using var server = new LocalHttpServer(_ => Reply.Error(status, reason));
        using var temp = new TempFolder();
        using var download = Client(server);

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() =>
            download.DownloadFileAsync(DriveId, Path.Combine(temp.Path, "a.zip"), null, TestContext.Current.CancellationToken));

        Assert.Equal((HttpStatusCode)status, ex.StatusCode);
        Assert.Equal(PlainError.ServerTrouble, PlainError.Advice(ex));
        Assert.Contains("später", PlainError.Advice(ex), StringComparison.Ordinal);
        Assert.DoesNotContain("Internetverbindung", PlainError.Advice(ex), StringComparison.Ordinal);
    }

    [Fact]
    public async Task No_Network_Keeps_Its_Message()
    {
        // Port 1 on 127.0.0.1: nothing listens, the connection is refused immediately
        // Longer stall timeout than Fast: Windows reports "refused" only after about a second
        using var download = new FileDownload(null, new DownloadTimings(TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(200),
                                                                         TimeSpan.FromSeconds(30), TimeSpan.FromMilliseconds(250)), "http://127.0.0.1:1/drive");
        using var temp = new TempFolder();

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() =>
            download.DownloadFileAsync(DriveId, Path.Combine(temp.Path, "a.zip"), null, TestContext.Current.CancellationToken));

        Assert.Equal(PlainError.Network, PlainError.Advice(ex));
        Assert.IsNotType<DriveRefusedException>(ex);
    }

    [Fact]
    public async Task Drive_Warning_Page_Is_Not_A_File_Neither_For_Files_Nor_For_Text()
    {
        using var server = new LocalHttpServer(_ => Reply.Ok(Encoding.UTF8.GetBytes("<html>Virus scan</html>"), "text/html; charset=utf-8"));
        using var temp = new TempFolder();
        using var download = Client(server);
        string file = Path.Combine(temp.Path, "a.zip");

        var zip = await Assert.ThrowsAsync<DriveRefusedException>(() =>
            download.DownloadFileAsync(DriveId, file, null, TestContext.Current.CancellationToken));
        var text = await Assert.ThrowsAsync<FeedRefusedException>(() => download.DownloadFeedStringAsync(FeedSource.ModsJson, TestContext.Current.CancellationToken));

        Assert.Equal("Hinweisseite (text/html) statt der Datei", zip.Reason);
        Assert.Equal(zip.Reason, text.Reason);
        Assert.False(File.Exists(file));
    }

    [Fact]
    public async Task Drive_Refusing_The_Launcher_Exe_Leaves_The_Launcher_As_It_Is()
    {
        using var server = new LocalHttpServer(_ => Reply.Error(403, "Forbidden"));
        using var core = new TestCore(timings: Fast, driveBase: server.BaseUrl + "/drive", feedBase: server.BaseUrl + "/feed");
        string dest = core.Core.Update.UpdatePath;

        await Assert.ThrowsAsync<DriveRefusedException>(() => AmongGooseInstaller.Core.Launcher.LauncherUpdate.DownloadAsync(core.Core.Download,
            new AmongGooseInstaller.Core.Launcher.LauncherManifest { File = "a.exe", Sha256 = "00", Drive = DriveId }, dest, null,
            TestContext.Current.CancellationToken));

        Assert.False(File.Exists(dest));
        Assert.False(File.Exists(dest + ".part"));
    }

    [Fact]
    public async Task Drive_Redirect_Is_Followed_Without_Credentials()
    {
        using var server = new LocalHttpServer(r => r.Path.StartsWith("/drive", StringComparison.Ordinal)
            ? new Reply { Status = 302, Reason = "Found", Headers = { ["Location"] = "/files/mod.zip" } }
            : r.Path.StartsWith("/files", StringComparison.Ordinal) ? Reply.Ok(Body) : Reply.Error(404, "Not Found"));
        using var temp = new TempFolder();
        using var download = Client(server);
        string file = Path.Combine(temp.Path, "a.zip");

        await download.DownloadFileAsync(DriveId, file, null, TestContext.Current.CancellationToken);

        Assert.Equal(Body, File.ReadAllBytes(file));
        Assert.StartsWith("/drive?", server.Requests[0].Path, StringComparison.Ordinal);
        Assert.Equal("/files/mod.zip", server.Requests[1].Path);
        Assert.All(server.Requests, r => Assert.Null(r.Header("Authorization")));
    }

    [Fact]
    public async Task A_Login_Request_Is_Answered_With_Nothing()
    {
        // 401 from Drive: server error, never an answer with credentials
        using var server = new LocalHttpServer(_ => new Reply { Status = 401, Reason = "Unauthorized", ContentType = "text/plain",
            Chunks = [Encoding.ASCII.GetBytes("login")], Headers = { ["WWW-Authenticate"] = "Basic realm=\"Google\"" } });
        using var temp = new TempFolder();
        using var download = Client(server);

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() =>
            download.DownloadFileAsync(DriveId, Path.Combine(temp.Path, "a.zip"), null, TestContext.Current.CancellationToken));

        Assert.Equal(HttpStatusCode.Unauthorized, ex.StatusCode);
        Assert.Single(server.Requests);
        Assert.Null(server.Requests[0].Header("Authorization"));
    }

    [Fact]
    public async Task Full_Disk_Is_A_Write_Error_Not_A_Network_Error()
    {
        using var server = new LocalHttpServer(_ => Reply.Ok(Body));
        using var temp = new TempFolder();
        using var download = Client(server);
        string file = Path.Combine(temp.Path, "a.zip");
        download.OpenDestination = path => new FullDiskStream(File.Create(path));

        var ex = await Assert.ThrowsAsync<IOException>(() =>
            download.DownloadFileAsync(DriveId, file, null, TestContext.Current.CancellationToken));

        Assert.IsNotType<HttpRequestException>(ex.InnerException);
        Assert.Equal("Auf dem Laufwerk ist nicht genug Platz frei. Schaffe Platz und versuche es noch einmal.", PlainError.Advice(ex));
        Assert.True(File.Exists(file));   // closed, the caller cleans up
        File.Delete(file);                // no longer locked
    }

    [Fact]
    public async Task Text_Files_Are_Always_Read_As_Utf8_Without_Bom()
    {
        // Drive sends no charset (measured 2026-12-15), GitHub text/plain; a different charset in the header does not change that either
        byte[] json = [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes("{\"name\": \"Mod ä\"}")];
        using var plain = new LocalHttpServer(_ => Reply.Ok(json, "application/octet-stream"));
        using var odd = new LocalHttpServer(_ => Reply.Ok(json, "application/json; charset=windows-1252"));
        using var one = Client(plain);
        using var two = Client(odd);

        Assert.Equal("{\"name\": \"Mod ä\"}", await one.DownloadFeedStringAsync(FeedSource.ModsJson, TestContext.Current.CancellationToken));
        Assert.Equal("{\"name\": \"Mod ä\"}", await two.DownloadFeedStringAsync(FeedSource.ModsJson, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Text_Files_Come_From_The_Feed_Address_Without_Credentials()
    {
        using var server = new LocalHttpServer(_ => Reply.Ok(Encoding.UTF8.GetBytes("{}"), "application/octet-stream"));
        using var download = Client(server);

        Assert.Equal("{}", await download.DownloadFeedStringAsync(FeedSource.LauncherJson, TestContext.Current.CancellationToken));

        var request = Single(server);
        Assert.Equal("/feed/launcher.json", request.Path);
        Assert.Null(request.Header("Authorization"));
    }

    [Fact]
    public async Task Text_File_Without_Answer_Times_Out_As_Network_Error()
    {
        using var server = new LocalHttpServer(_ => new Reply { NoResponse = true });
        using var download = Client(server);
        download.TextTimeout = TimeSpan.FromMilliseconds(300);

        var ex = await Assert.ThrowsAsync<TimeoutException>(() => download.DownloadFeedStringAsync(FeedSource.ModsJson, TestContext.Current.CancellationToken));
        Assert.Equal(PlainError.Network, PlainError.Advice(ex));
    }

    [Fact]
    public async Task Probe_Reads_Size_Type_And_The_First_Bytes_Only()
    {
        byte[] zip = [(byte)'P', (byte)'K', 3, 4, .. Body];
        using var server = new LocalHttpServer(_ => Reply.Ok(zip, "application/octet-stream"));
        using var download = Client(server);

        var probe = await download.ProbeAsync(DriveId, 4, TestContext.Current.CancellationToken);

        Assert.Equal(zip.Length, probe.Length);
        Assert.Equal("application/octet-stream", probe.ContentType);
        Assert.Equal(new byte[] { (byte)'P', (byte)'K', 3, 4 }, probe.Head);
    }

    [Theory]
    [InlineData(403)]
    [InlineData(404)]
    [InlineData(429)]
    public async Task Probe_Reports_A_Refusal_Like_A_Download(int status)
    {
        using var server = new LocalHttpServer(_ => Reply.Error(status, "Nein"));
        using var download = Client(server);

        await Assert.ThrowsAsync<DriveRefusedException>(() => download.ProbeAsync(DriveId, 4, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Probe_Reports_A_Warning_Page_As_A_Refusal()
    {
        using var server = new LocalHttpServer(_ => Reply.Ok(Encoding.UTF8.GetBytes("<html></html>"), "text/html"));
        using var download = Client(server);

        await Assert.ThrowsAsync<DriveRefusedException>(() => download.ProbeAsync(DriveId, 4, TestContext.Current.CancellationToken));
    }

    /// <summary>Does not write: error as with a full drive (ERROR_DISK_FULL).</summary>
    private sealed class FullDiskStream(Stream inner) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => 0;
        public override long Position { get => 0; set { } }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw Full();
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) => throw Full();
        private static IOException Full() => new("There is not enough space on the disk.") { HResult = unchecked((int)0x80070070) };

        protected override void Dispose(bool disposing)
        {
            if (disposing) inner.Dispose();
            base.Dispose(disposing);
        }
    }
}

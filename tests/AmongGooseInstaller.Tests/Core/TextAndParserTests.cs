using System.Globalization;
using System.Net;
using System.Net.Sockets;
using AmongGooseInstaller.Core.Data;
using AmongGooseInstaller.Core.Launcher;
using AmongGooseInstaller.Core.Mods;
using AmongGooseInstaller.Core.Net;
using AmongGooseInstaller.Core.Profiles;
using AmongGooseInstaller.Core.Steam;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.Tests.Core;

/// <summary>Numbers, error texts and readers against fixed expected outputs (under de-DE).</summary>
public class TextAndParserTests
{
    private static readonly string[] FormatLines = File.ReadAllLines(Golden.Generated("formats.txt"));
    private static readonly string[] ParserLines = File.ReadAllLines(Golden.Generated("parsers.txt"));

    private static double D(string s) => double.Parse(s, CultureInfo.InvariantCulture);

    [Fact]
    public void Sizes_Speeds_And_Remaining_Times_Match_Version_1()
    {
        int checkedLines = 0;
        foreach (var f in FormatLines.Select(l => l.Split('|')))
        {
            string actual = f[0] switch
            {
                "Size" => PlayerFormat.DownloadSize(long.Parse(f[1], CultureInfo.InvariantCulture)),
                "FormatSize" => ModUninstaller.FormatSize(long.Parse(f[1], CultureInfo.InvariantCulture)),
                "Speed" => PlayerFormat.Speed(D(f[1])),
                "Remaining" => PlayerFormat.Remaining(D(f[1])),
                _ => f[^1],
            };
            Assert.True(f[^1] == actual, $"{string.Join('|', f)} → {actual}");
            checkedLines++;
        }
        Assert.True(checkedLines > 100);
    }

    [Fact]
    public void Progress_Lines_And_Stall_Text_Match_Version_1()
    {
        foreach (var f in FormatLines.Where(l => l.StartsWith("Describe|", StringComparison.Ordinal)).Select(l => l.Split('|')))
        {
            var p = new DownloadProgress(long.Parse(f[1], CultureInfo.InvariantCulture), long.Parse(f[2], CultureInfo.InvariantCulture),
                                         D(f[3]), int.Parse(f[4], CultureInfo.InvariantCulture));
            Assert.Equal(int.Parse(f[5], CultureInfo.InvariantCulture), p.Percent);
            Assert.Equal(f[6], p.Describe());
        }
        var stalled = FormatLines.Where(l => l.StartsWith("Stalled|", StringComparison.Ordinal)).Select(l => l.Split('|')).ToList();
        var known = new DownloadStalledException(new DownloadProgress(671088640, 1503238553, 0, 30), null);
        var unknown = new DownloadStalledException(new DownloadProgress(5242880, -1, 0, 30), null);
        Assert.Equal(stalled[0][1], known.Message);
        Assert.Equal(stalled[0][2], known.Details);
        Assert.Equal(stalled[1][2], unknown.Details);
    }

    [Fact]
    public void German_Numbers_Do_Not_Depend_On_Installed_Cultures()
    {
        Assert.Equal(",", PlayerFormat.Numbers.NumberDecimalSeparator);
        Assert.Equal("1024,0 GB", PlayerFormat.DownloadSize(1099511627776));
        Assert.Equal("1023 MB", PlayerFormat.ModSize(1023L * 1024 * 1024));
        Assert.Equal("0 KB/s", PlayerFormat.Speed(-100));   // no "-0" as is usual on .NET Core
    }

    private static IOException Io(int hresult) => new("x") { HResult = hresult };

    [Fact]
    public void Advice_Texts_Match_Version_1()
    {
        var expected = File.ReadAllLines(Golden.Generated("errors.txt"))
            .Select(l => l.Split('|')).ToDictionary(f => f[0], f => f);
        var cases = new Dictionary<string, Exception>
        {
            ["Web"] = new WebException("404"),
            ["WebInner"] = new IOException("lesen", new WebException("x")),
            ["Socket"] = new IOException("lesen", new SocketException(10054)),
            ["InvalidData"] = new InvalidDataException("zip kaputt"),
            ["Unauthorized"] = new UnauthorizedAccessException("verboten"),
            ["DiskFull"] = Io(unchecked((int)0x80070070)),
            ["HandleDiskFull"] = Io(unchecked((int)0x80070027)),
            ["Sharing"] = Io(unchecked((int)0x80070020)),
            ["Lock"] = Io(unchecked((int)0x80070021)),
            ["FileNotFound"] = new FileNotFoundException("missing"),
            ["DirNotFound"] = new DirectoryNotFoundException("folder missing"),
            ["Io"] = new IOException("allgemein"),
            ["Other"] = new InvalidOperationException("anders"),
            ["AggregateOne"] = new AggregateException(new UnauthorizedAccessException("innen")),
            ["AggregateTwo"] = new AggregateException(new UnauthorizedAccessException("a"), new IOException("b")),
            ["Plain"] = new PlainException("Klartext.", "Details eins", new IOException("innen", new IOException("innen"))),
            ["PlainNoDetails"] = new PlainException("Klartext.", null, new IOException("innen")),
            ["PlainOnly"] = new PlainException("Klartext.", "  "),
            ["Dup"] = new Exception("gleich", new Exception("gleich", new Exception(" "))),
        };
        foreach (var (key, ex) in cases)
            Assert.True(expected[key][1] == PlainError.Advice(ex), key);

        // Details with own texts (messages from .NET itself differ between .NET versions)
        foreach (var key in new[] { "Plain", "PlainNoDetails", "PlainOnly", "Dup", "InvalidData", "Unauthorized" })
            Assert.Equal(expected[key][2], (PlainError.Details(cases[key]) ?? "<null>").Replace("\n", "\\n"));
        Assert.Equal(PlainError.Report, expected["Report"][1]);
        Assert.Equal(PlainError.Fallback, expected["Fallback"][1]);
    }

    [Fact]
    public void Network_Errors_Of_HttpClient_Get_The_Same_Advice_As_WebException()
    {
        string network = File.ReadAllLines(Golden.Generated("errors.txt")).First(l => l.StartsWith("Web|", StringComparison.Ordinal)).Split('|')[1];
        Assert.Equal(network, PlainError.Advice(new HttpRequestException("x")));
        Assert.Equal(network, PlainError.Advice(new IOException("lesen", new HttpRequestException("x"))));
        Assert.Equal(network, PlainError.Advice(new TimeoutException("x")));
        Assert.Equal(network, PlainError.Advice(new HttpRequestException("x", new IOException("abgerissen"))));
    }

    [Fact]
    public void Folder_Names_Version_Labels_And_Numbered_Folders_Match_Version_1()
    {
        string?[] names =
        [
            "Among Us The Other Roles GMIA 1.4.1", "Among Us The Other Roles 4.8.0", "TOR v4.9.1", "TOR_V4.9", "TOR-4.9",
            "1.0", "Mod", "Mod: \"Test\" <1.0>", "Mod.", "Mod 1.0 ", "  ", null, "Mod...", "A/B 2", "Mod 4.8.0-beta", "Mod\t1.2",
        ];
        var expected = ParserLines.Where(l => l.StartsWith("Name|", StringComparison.Ordinal)).ToList();
        Assert.Equal(names.Length, expected.Count);
        for (int i = 0; i < names.Length; i++)
        {
            var v = new ModVersion { Name = names[i] };
            Assert.Equal(expected[i], "Name|" + (names[i] ?? "<null>") + "|" + v.FolderName + "|" + v.VersionLabel + "|" + ModInstaller.NumberedFolder(v));
        }
        var folders = ParserLines.Where(l => l.StartsWith("Folder|", StringComparison.Ordinal)).ToList();
        Assert.Equal(folders[0], "Folder|" + new ModVersion { Name = "X 1.0", Folder = "Ordner: ?*" }.FolderName);
        Assert.Equal(folders[1], "Folder|" + new ModVersion { Name = "X 1.0", Folder = "  " }.FolderName);
    }

    [Fact]
    public void Launcher_Json_Reader_Matches_Version_1()
    {
        string[] launchers =
        [
            "{\r\n  \"version\": \"1.3.0\",\r\n  \"file\": \"AmongUsModInstaller.exe\",\r\n  \"sha256\": \"7038AD04\",\r\n  \"notes\": \"Text mit \\\"Zitat\\\" und \\\\ Pfad \\n neu\"\r\n}",
            "{\"VERSION\":\"2.0.0\",\"File\":\"a.exe\"}",
            "{\"version\": 2}",
            "{\"notes\": \"x\", \"version\": \"1.4\", \"version\": \"9.9\"}",
        ];
        var expected = ParserLines.Where(l => l.StartsWith("Launcher|", StringComparison.Ordinal)).ToList();
        for (int i = 0; i < launchers.Length; i++)
        {
            var m = LauncherUpdate.Parse(launchers[i]);
            Assert.Equal(expected[i], "Launcher|" + string.Join("|", m.Version ?? "<null>", m.File ?? "<null>", m.Sha256 ?? "<null>", m.Notes ?? "<null>"));
        }
    }

    [Fact]
    public void Newer_Launcher_Is_Offered_Only_Above_The_Own_Version()
    {
        var update = new LauncherUpdate(new TestPaths(Path.GetTempPath()), new FakeSelfReplace(), new Version(2, 0, 0, 7));
        Assert.Equal("2.0.0", update.CurrentText);
        Assert.Null(update.Evaluate("{\"version\": \"2.0.0\"}"));
        Assert.Null(update.Evaluate("{\"version\": \"1.9.9\"}"));
        Assert.Null(update.Evaluate("{\"version\": \"neu\"}"));
        Assert.Equal("2.0.1", update.Evaluate("{\"version\": \"2.0.1\", \"file\": \"a.exe\"}")?.Version);
        Assert.NotNull(update.Evaluate("{\"version\": \"2.0.0.1\"}"));   // four parts is greater than 2.0.0
    }

    [Fact]
    public void Drive_Ids_And_Urls_Match_Version_1()
    {
        string?[] drives =
        [
            null, "", "  ", "1AbCdEfGhIjKlMnOp", "short", "https://drive.google.com/file/d/1AbCdEfGhIjKlMnOp/view?usp=sharing",
            "https://drive.google.com/open?id=1AbCdEfGhIjKlMnOp", "https://x/uc?export=download&id=1AbCdEfGhIjKlMnOp&confirm=t",
            " 1AbCdEfGhIjKlMnOp ", "1AbCdEfGh!", "https://drive.google.com/file/d/short/view",
        ];
        var expected = ParserLines.Where(l => l.StartsWith("Drive|", StringComparison.Ordinal)).ToList();
        for (int i = 0; i < drives.Length; i++)
        {
            string? id = FileDownload.ParseDriveId(drives[i]);
            Assert.Equal(expected[i], "Drive|" + (drives[i] ?? "<null>") + "|" + (id ?? "<null>") + "|" + (id == null ? "" : FileDownload.DriveUrl(id)));
        }
        Assert.Contains("DriveUrl|" + FileDownload.DriveUrl("a b/c"), ParserLines);
    }

    [Fact]
    public void Newest_First_Order_Matches_Version_1()
    {
        var mods = new List<InstalledMod>
        {
            new() { Folder = "a", Name = "M 1.10", InstalledAt = "2025-01-01 00:00:00" },
            new() { Folder = "b", Name = "M 1.9", InstalledAt = "2026-01-01 00:00:00" },
            new() { Folder = "c", Name = "M v2", InstalledAt = "2024-01-01 00:00:00" },
            new() { Folder = "d", Name = "M", InstalledAt = "2027-01-01 00:00:00" },
            new() { Folder = "e", Name = null, InstalledAt = null },
            new() { Folder = "f", Name = "M 1.9", InstalledAt = "2026-06-01 00:00:00" },
        };
        mods.Sort(InstallState.CompareNewestFirst);
        Assert.Contains("Newest|" + string.Join(",", mods.Select(m => m.Folder)), ParserLines);
    }

    [Fact]
    public void Library_Folders_Reader_Matches_Version_1()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Paths in the file are Windows folders");
        var libs = SteamLibrary.ParseLibraryFolders(Golden.Generated("libraryfolders.vdf"));
        Assert.Contains("Vdf|" + string.Join(",", libs), ParserLines);
    }

    [Fact]
    public void Profile_Format_Reader_Matches_Version_1()
    {
        foreach (var f in File.ReadAllLines(Golden.Generated("profile-formats.txt")).Select(l => l.Split('|')))
        {
            int? format = ProfileStore.ReadFormat(Golden.Generated($"format-{f[0]}.amogus"));
            Assert.True(f[1] == (format?.ToString(CultureInfo.InvariantCulture) ?? "null"), f[0]);
        }
    }

    [Fact]
    public void Work_Cancel_Has_Three_States()
    {
        var open = new WorkCancel();
        Assert.False(open.IsCancelled || open.IsCommitted);
        Assert.True(open.TryCancel());
        Assert.True(open.IsCancelled && open.Token.IsCancellationRequested);
        Assert.False(open.TryCancel());
        Assert.Throws<OperationCanceledException>(open.Commit);

        var committed = new WorkCancel();
        committed.Commit();
        Assert.True(committed.IsCommitted);
        Assert.False(committed.TryCancel());
        Assert.False(committed.Token.IsCancellationRequested);
        committed.Commit();   // twice is allowed
    }

    [Fact]
    public void Start_Arguments_Are_Read_Like_Version_1()
    {
        Assert.Equal("TOR", StartArguments.LaunchFolderFrom(["--LAUNCH", "TOR"]));
        Assert.Equal("A", StartArguments.LaunchFolderFrom(["x", "--launch", "A", "--launch", "B"]));
        Assert.Null(StartArguments.LaunchFolderFrom(["--launch"]));
        Assert.Null(StartArguments.LaunchFolderFrom([]));

        string[] afterSetup = ["--after-setup", @"C:\Downloads\AmongUsModInstaller.exe", "1234"];
        Assert.Equal(@"C:\Downloads\AmongUsModInstaller.exe", StartArguments.ArgAfter(afterSetup, LauncherSetup.AfterSetupArgument));
        Assert.Equal("1234", StartArguments.ArgAfter(afterSetup, LauncherSetup.AfterSetupArgument, 2));
        Assert.Null(StartArguments.ArgAfter(afterSetup, LauncherSetup.AfterSetupArgument, 3));
        Assert.Equal("--Uninstall", StartArguments.ArgAfter(["--Uninstall"], LauncherSetup.UninstallArgument, 0));
        Assert.Null(StartArguments.ArgAfter(["--launch", "x"], LauncherSetup.UninstallArgument, 0));

        Assert.True(StartArguments.IsApplyUpdate(["--apply-update", "t", "1"]));
        Assert.False(StartArguments.IsApplyUpdate(["--apply-update", "t"]));
        Assert.False(StartArguments.IsApplyUpdate(["--APPLY-UPDATE", "t", "1"]));   // Args[0] exact
        Assert.False(StartArguments.IsApplyUpdate(["x", "--apply-update", "t", "1"]));
        Assert.True(StartArguments.IsCleanup(["--cleanup-install", "d", "1"]));
        Assert.True(StartArguments.IsAfterSetup(["--after-setup"]));
        Assert.False(StartArguments.IsAfterSetup(["--launch", "--after-setup"]));

        Assert.Equal(SingleInstance.UninstallCommand, SingleInstance.CommandFrom(["--launch", "A", "--UNINSTALL"]));
        Assert.Equal("launch:Mod Ä", SingleInstance.CommandFrom(["--launch", "Mod Ä"]));
        Assert.Null(SingleInstance.CommandFrom([]));
    }
}

using System.Globalization;
using System.IO.Compression;
using System.Text;
using AmongGooseInstaller.App.Services;
using AmongGooseInstaller.App.ViewModels;
using AmongGooseInstaller.Core.Mods;
using AmongGooseInstaller.Core.Net;
using AmongGooseInstaller.Tests.Core;

namespace AmongGooseInstaller.Tests.Flows;

/// <summary>
/// User interface without a window: the dispatcher forwards to the <see cref="UiThread"/> of the test (Post always comes
/// later, as in Avalonia), clipboard, folder picker and windows record, waiting times pass immediately –
/// except the Steam tick, which waits until cancelled (otherwise the loop would run without a pause) or, with
/// <see cref="SteamTicks"/>, is short.
/// </summary>
internal sealed class FakeUi : IUiDispatcher, IClipboardService, IFolderPicker, IWindowActions, IDelay
{
    private readonly UiThread _ui = UiThread.CurrentUi
        ?? throw new InvalidOperationException("Flow tests run on the UI thread: wrap the test in UiThread.RunAsync(…).");

    public bool CheckAccess() => _ui.IsCurrent;

    public void Post(Action action) => _ui.Post(_ => action(), null);

    /// <summary>Steam tick at short intervals instead of never (tests of the tick).</summary>
    public TimeSpan? SteamTicks { get; set; }

    public int ClipboardFailures { get; set; }
    public int ClipboardAttempts { get; private set; }
    public string? ClipboardText { get; private set; }

    public Task SetTextAsync(string text)
    {
        ClipboardAttempts++;
        if (ClipboardFailures-- > 0) throw new IOException("Zwischenablage belegt");
        ClipboardText = text;
        return Task.CompletedTask;
    }

    public Queue<string?> Picks { get; } = new();
    public List<string> PickTitles { get; } = [];

    /// <summary>The folder picker itself fails (unexpected UI error).</summary>
    public Exception? PickError { get; set; }

    public Task<string?> PickFolderAsync(string title, string? startFolder)
    {
        PickTitles.Add(title);
        if (PickError != null) return Task.FromException<string?>(PickError);
        return Task.FromResult(Picks.Count > 0 ? Picks.Dequeue() : null);
    }

    public int Minimized { get; private set; }
    public int Fronted { get; private set; }
    public int Closed { get; private set; }
    public int ShutDown { get; private set; }
    public void Minimize() => Minimized++;
    public void BringToFront() => Fronted++;
    public void Close() => Closed++;
    public void Shutdown() => ShutDown++;

    public List<TimeSpan> Delays { get; } = [];

    public Task Delay(TimeSpan time, CancellationToken cancel = default)
    {
        lock (Delays) Delays.Add(time);
        if (time != SteamWatcher.Interval) return Task.CompletedTask;
        return SteamTicks is TimeSpan tick ? Task.Delay(tick, cancel) : Task.Delay(Timeout.Infinite, cancel);
    }

    public UiPlatform Platform => new(this, this, this, this, null, this);
}

/// <summary>Core in the test folder, fake UI, a mod server on 127.0.0.1 and the assembled MainViewModel.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
internal sealed class Flow : IDisposable
{
    public const string ModFolder = "Among Us The Other Roles GMIA";
    public static readonly ModVersion Gmia141 = new() { Name = ModFolder + " 1.4.1", Folder = ModFolder, Drive = "flow-zip-gmia-141", Date = "2026-07-11" };
    public static readonly ModVersion Gmia140 = new() { Name = ModFolder + " 1.4.0", Folder = ModFolder, Drive = "flow-zip-gmia-140", Date = "2026-05-01" };

    /// <summary>Drive ID of the test servers for the update EXE (at least 10 characters, like real IDs).</summary>
    public const string UpdateExeId = "flow-update-exe";

    /// <summary>The request is for the text file <paramref name="file"/> of the feed (path <c>/feed/mods.json</c> or <c>/feed/launcher.json</c>).</summary>
    public static bool IsFeed(ReceivedRequest r, string file) => r.Path == "/feed/" + file;

    /// <summary>The request is for the Drive file with this ID (path <c>/drive?id=…&amp;export=download&amp;confirm=t</c>).</summary>
    public static bool IsFile(ReceivedRequest r, string id) => r.Path.StartsWith("/drive?id=" + id + "&", StringComparison.Ordinal);

    /// <summary>The request is for a mod ZIP (IDs of the test versions start with <c>flow-zip-</c>).</summary>
    public static bool IsZip(ReceivedRequest r) => r.Path.StartsWith("/drive?id=flow-zip-", StringComparison.Ordinal);

    /// <summary>Mod server: serves <c>mods.json</c> with these versions and a valid mod for every mod ZIP.</summary>
    public static Func<ReceivedRequest, Reply> Serve(params ModVersion[] versions) => r =>
        IsFeed(r, FeedSource.ModsJson) ? Reply.Ok(Encoding.UTF8.GetBytes(ModsJson(versions)), "application/octet-stream")
        : IsZip(r) ? Reply.Ok(ModZip("neu"))
        : Reply.Error(404, "Not Found");

    public Flow(Func<ReceivedRequest, Reply>? respond = null, IReadOnlyList<string>? args = null, Mutex? mutex = null)
    {
        if (respond != null) Server = new LocalHttpServer(respond);
        // Without a server: a separate one on 127.0.0.1 that closes every connection immediately – never network to the outside and
        // no assumption about what listens on a fixed port
        else _refusing = LocalHttpServer.Refusing();
        string baseUrl = (Server ?? _refusing!).BaseUrl;
        Test = new TestCore(timings: Timings, driveBase: baseUrl + "/drive", feedBase: baseUrl + "/feed");
        File.WriteAllText(Test.Paths.ExecutablePath, "launcher");
        Test.Core.Initialize();   // data folder as on the real start
        Main = AppServices.CreateMain(Test.Core, Ui.Platform, args ?? [], mutex: mutex);
    }

    private readonly LocalHttpServer? _refusing;

    /// <summary>Short ticks so that a hanging download does not hold up the test for long.</summary>
    public static readonly DownloadTimings Timings = new(TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(200),
                                                         TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(50));

    public TestCore Test { get; }
    public FakeUi Ui { get; } = new();
    public LocalHttpServer? Server { get; }
    public MainViewModel Main { get; }
    public LauncherContext Ctx => Main.Context;
    public StatusViewModel Status => Main.Status;

    /// <summary>Text of the status bar without the character for secondary lines.</summary>
    public string StatusText => Status.Message.Replace(StatusViewModel.Sub.ToString(), "", StringComparison.Ordinal);

    /// <summary>Steam in the test folder with the original (2026.9.29); Steam "runs".</summary>
    public string SteamWithOriginal(bool ready = true)
    {
        string steam = Path.Combine(Test.Root, "Steam");
        Directory.CreateDirectory(Path.Combine(steam, "steamapps", "common"));
        File.WriteAllText(Path.Combine(steam, "steam.exe"), "");
        string original = Game(Path.Combine(steam, "steamapps", "common", "Among Us"), "2026.9.29");
        File.WriteAllText(Path.Combine(steam, "steamapps", "appmanifest_945360.acf"), "\"AppState\" {}");
        Test.Steam.InstallPath = steam;
        Test.Steam.Ready = ready;
        Test.Steam.ProcessRunning = ready;
        Directory.CreateDirectory(Test.Paths.GameProfileDirectory);
        return original;
    }

    /// <summary>An installed mod (folder with Among Us.exe and game version) including its entry in installed.json.</summary>
    public string InstalledMod(string folder, ModVersion version, string? gameVersion = "2026.9.29", string? root = null)
    {
        root ??= Path.Combine(Test.Root, "Mods");
        Test.Core.State.Save(version, folder, root);
        return Game(Path.Combine(root, folder), gameVersion);
    }

    public static string Game(string dir, string? version)
    {
        Directory.CreateDirectory(Path.Combine(dir, "Among Us_Data"));
        string exe = Path.Combine(dir, "Among Us.exe");
        File.WriteAllText(exe, "exe");
        if (version != null)
            File.WriteAllBytes(Path.Combine(dir, "Among Us_Data", "globalgamemanagers"), [0, 1, .. Encoding.ASCII.GetBytes(" " + version + "\0 ")]);
        return exe;
    }

    /// <summary>ZIP like the real mods: one parent folder with Among Us.exe.</summary>
    public static byte[] ModZip(string marker)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true, ModFiles.LegacyEntryNameEncoding))
        {
            void Add(string name, string text)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open());
                w.Write(text);
            }
            Add(ModFolder + "/Among Us.exe", "exe " + marker);
            Add(ModFolder + "/BepInEx/config/mod.cfg", "neu " + marker);
        }
        return ms.ToArray();
    }

    /// <summary>
    /// Text of <c>mods.json</c> for test versions: one entry per mod (<c>Folder</c>) with the versions in the given
    /// order, then the <paramref name="links"/>. The version number is the name without the folder in front.
    /// </summary>
    public static string ModsJson(IEnumerable<ModVersion> versions, params object[] links)
    {
        var mods = versions.GroupBy(v => v.Folder!).Select(g => new
        {
            kind = "mod",
            folder = g.Key,
            versions = g.Select(v => new
            {
                version = v.Name![(g.Key.Length + 1)..],
                drive = v.Drive,
                sha256 = v.Sha256,
                amongUs = v.AmongUs,
                date = v.Date,
            }),
        });
        return System.Text.Json.JsonSerializer.Serialize(new { schema = 1, entries = mods.Cast<object>().Concat(links) });
    }

    public static object Link(string name, string url, string? text = null, string? icon = null) =>
        new { kind = "link", name, text, url, icon };

    /// <summary>Read the log, even if a flow in the background is writing to it right now.</summary>
    public string ReadLog()
    {
        for (int i = 0; ; i++)
        {
            try
            {
                using var stream = new FileStream(Test.Core.Log.FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                return reader.ReadToEnd();
            }
            catch (IOException) when (i < 20)
            {
                Thread.Sleep(25);
            }
        }
    }

    /// <summary>Waits until a condition holds (flows in the background), at most 10 s.</summary>
    public static async Task Until(Func<bool> condition, string what)
    {
        for (int i = 0; i < 400 && !condition(); i++) await Task.Delay(25, TestContext.Current.CancellationToken);
        Assert.True(condition(), "Nicht eingetreten: " + what);
    }

    public void Dispose()
    {
        Main.OnClosed();
        Test.Dispose();
        Server?.Dispose();
        _refusing?.Dispose();
    }
}

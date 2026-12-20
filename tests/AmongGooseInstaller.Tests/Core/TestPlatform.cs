using AmongGooseInstaller.Core;
using AmongGooseInstaller.Core.Net;
using AmongGooseInstaller.Core.Platform;
using AmongGooseInstaller.Core.Platform.Linux;
using AmongGooseInstaller.Core.Platform.Windows;

namespace AmongGooseInstaller.Tests.Core;

/// <summary>Folders as on Windows, all under one test folder. Windows and program folders are the real ones (only compared).</summary>
internal sealed class TestPaths(string root) : IPlatformPaths
{
    public string Root { get; } = root;
    public string DataDirectory { get; set; } = Path.Combine(root, "Data");
    public string TempDirectory { get; set; } = Path.Combine(root, "Temp");
    public StringComparison PathComparison => StringComparison.OrdinalIgnoreCase;
    public string InstallDirectory { get; set; } = Path.Combine(root, "Install");
    public string DesktopDirectory { get; set; } = Path.Combine(root, "Desktop");
    public string StartMenuDirectory { get; set; } = Path.Combine(root, "StartMenu");
    public string? DownloadsDirectory { get; set; } = Path.Combine(root, "Downloads");
    public string GameProfileDirectory { get; set; } = Path.Combine(root, "GameProfile");
    public string UserProfileDirectory { get; set; } = @"C:\Users\Spieler";
    public string UserName { get; set; } = "Spieler";
    public string ExecutablePath { get; set; } = Path.Combine(root, "Exe", "AmongUsModInstaller.exe");
    public string WindowsDirectory { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    public IReadOnlyList<string> ProgramFilesDirectories { get; set; } =
    [
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
    ];
    public string? TestRoot => Root;

    public TestPaths Create()
    {
        foreach (var dir in new[] { TempDirectory, DesktopDirectory, StartMenuDirectory, DownloadsDirectory!, Path.GetDirectoryName(ExecutablePath)! })
            Directory.CreateDirectory(dir);
        return this;
    }
}

internal sealed class FakeSteam : ISteamLocator
{
    public string? InstallPath { get; set; }
    public string ExecutableName => "steam.exe";
    public bool Ready { get; set; }
    public bool ProcessRunning { get; set; }
    public List<string> Started { get; } = [];
    /// <summary>
    /// Runs along with every "ready?" query (from the background) and may change the answer, e.g. to cancel
    /// exactly then or to hold up a query.
    /// </summary>
    public Func<bool, bool>? OnReadyAsked { get; set; }
    public bool IsReady() => OnReadyAsked is { } hook ? hook(Ready) : Ready;
    public bool IsProcessRunning() => ProcessRunning;
    public void Start(string executable, string workingDirectory) => Started.Add(executable + "|" + workingDirectory);
}

internal sealed class FakeRegistration : IAppRegistration
{
    public AppRegistrationEntry? Entry { get; private set; }
    public string Location => "Test";
    public bool IsRegistered => Entry != null;
    /// <summary>Writing to the registry fails.</summary>
    public bool FailWrite { get; set; }
    public int Writes { get; private set; }
    public void Write(AppRegistrationEntry entry)
    {
        if (FailWrite) throw new UnauthorizedAccessException("Access to the Apps entry denied.");
        Writes++;
        Entry = entry;
    }
    public IReadOnlyDictionary<string, string>? Read() => Entry == null ? null : new Dictionary<string, string> { ["DisplayName"] = Entry.DisplayName };
    public void Delete() => Entry = null;
}

/// <summary>Game start without a process: only recorded if <see cref="AllowStart"/> is set; <see cref="Exit"/> reports the end.</summary>
internal sealed class FakeGame : IGameLauncher
{
    public bool Running { get; set; }
    public bool AllowStart { get; set; }
    public List<string> Started { get; } = [];
    public Action? OnExited { get; private set; }
    public bool IsGameRunning() => Running;

    public void StartGame(string gameExe, Action onExited)
    {
        if (!AllowStart) throw new InvalidOperationException("Tests do not start a game");
        Started.Add(gameExe);
        OnExited = onExited;
    }

    /// <summary>The "game" ends.</summary>
    public void Exit()
    {
        Running = false;
        OnExited?.Invoke();
    }
}

internal sealed class FakeSelfReplace : ISelfReplace
{
    public List<string> Started { get; } = [];
    public List<string> SelfDeletes { get; } = [];
    public int CurrentProcessId => 4242;
    public void Start(string executable, string arguments, string workingDirectory) => Started.Add($"{executable}|{arguments}|{workingDirectory}");
    public bool WaitForExit(int processId, TimeSpan timeout) => true;
    public void DeleteSelfLater(string selfPath) => SelfDeletes.Add(selfPath);
    /// <summary>Process IDs that count as a running set-up launcher.</summary>
    public List<int> Running { get; } = [];
    /// <summary>Whether a running launcher can be closed.</summary>
    public bool CloseSucceeds { get; set; } = true;
    public List<int> CloseRequests { get; } = [];
    public IReadOnlyList<int> FindRunning(string executablePath) => [.. Running];
    public bool CloseAndWait(int processId, TimeSpan timeout)
    {
        CloseRequests.Add(processId);
        if (CloseSucceeds) Running.Remove(processId);
        return CloseSucceeds;
    }
}

internal sealed class FakeShell : IShell
{
    public List<string> Opened { get; } = [];
    public void OpenFolder(string directory) => Opened.Add("folder:" + directory);
    public void Open(string uriOrPath) => Opened.Add(uriOrPath);
}

internal sealed class FakeEffects : IWindowEffects
{
    public int Allowed { get; private set; }
    public bool TryRoundCorners(nint windowHandle, int borderColor) => false;
    public void AllowAnyForeground() => Allowed++;
}

internal sealed class FakeSystem : ISystemInfo
{
    public string OperatingSystem => "Windows 11 Pro 24H2 (Build 26100), 64 Bit";
}

internal sealed class FakeMessage : INativeMessage
{
    public void ShowError(string title, string text) { }
}

/// <summary>Core with test folder, real shortcuts (in the test folder) and an otherwise faked platform.</summary>
internal sealed class TestCore : IDisposable
{
    private readonly TempFolder _temp = new();

    /// <summary>Shortcuts of the system the tests run on.</summary>
    public static IShortcuts RealShortcuts(IPlatformPaths paths) =>
        OperatingSystem.IsWindows() ? new WindowsShortcuts() : new LinuxShortcuts(Path.Combine(paths.DataDirectory, "icons"));

    public TestCore(HttpMessageHandler? handler = null, DownloadTimings? timings = null, string? driveBase = null,
                    string? feedBase = null)
    {
        Paths = new TestPaths(_temp.Path).Create();
        Platform = new PlatformServices
        {
            Paths = Paths,
            Shortcuts = RealShortcuts(Paths),
            Steam = Steam,
            Registration = Registration,
            Game = Game,
            SelfReplace = SelfReplace,
            Shell = Shell,
            WindowEffects = new FakeEffects(),
            NativeMessage = new FakeMessage(),
            SystemInfo = new FakeSystem(),
        };
        Core = new LauncherCore(Platform, new FileDownload(handler, timings, driveBase, feedBase), new Version(2, 0, 0));
    }

    public string Root => _temp.Path;
    public TestPaths Paths { get; }
    public FakeSteam Steam { get; } = new();
    public FakeRegistration Registration { get; } = new();
    public FakeGame Game { get; } = new();
    public FakeSelfReplace SelfReplace { get; } = new();
    public FakeShell Shell { get; } = new();
    public PlatformServices Platform { get; }
    public LauncherCore Core { get; }

    public void Dispose()
    {
        Core.Dispose();
        _temp.Dispose();
    }
}

internal static class Golden
{
    public static string Dir => Path.Combine(AppContext.BaseDirectory, "Golden");
    public static string Generated(string name) => Path.Combine(Dir, "Generated", name);
    public static string Operator(string name) => Path.Combine(Dir, "Operator", name);
    public static byte[] Bytes(string path) => File.ReadAllBytes(path);

    /// <summary>Lines of a golden text file (UTF-8 without BOM, CRLF), split at the separator |.</summary>
    public static IEnumerable<string[]> Rows(string name, string kind) =>
        File.ReadAllLines(Generated(name)).Select(l => l.Split('|')).Where(f => f[0] == kind);
}

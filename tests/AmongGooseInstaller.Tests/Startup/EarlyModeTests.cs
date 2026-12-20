using System.Diagnostics;
using AmongGooseInstaller.App.Startup;
using AmongGooseInstaller.Core.Launcher;
using AmongGooseInstaller.Core.Platform;
using AmongGooseInstaller.Core.Platform.Windows;
using AmongGooseInstaller.Tests.Core;

namespace AmongGooseInstaller.Tests.Startup;

/// <summary>Message window without Avalonia that only records (with kind: error or warning).</summary>
internal sealed class RecordingMessage : INativeMessage
{
    public List<(string Title, string Text)> Shown { get; } = [];
    public List<string> Kinds { get; } = [];
    public void ShowError(string title, string text) => Add("Fehler", title, text);
    public void ShowWarning(string title, string text) => Add("Warnung", title, text);

    private void Add(string kind, string title, string text)
    {
        lock (Shown)
        {
            Shown.Add((title, text));
            Kinds.Add(kind);
        }
    }
}

/// <summary>Real waiting for processes (as in update mode), starting only recorded.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
internal sealed class WaitingSelfReplace : ISelfReplace
{
    private readonly WindowsSelfReplace _real = new();
    public List<string> Started { get; } = [];

    /// <summary>Set as soon as the wait for the old launcher is over (the copy attempts follow).</summary>
    public ManualResetEventSlim Waited { get; } = new();

    public int CurrentProcessId => Environment.ProcessId;
    public void Start(string executable, string arguments, string workingDirectory) => Started.Add($"{executable}|{arguments}|{workingDirectory}");

    public bool WaitForExit(int processId, TimeSpan timeout)
    {
        bool ended = _real.WaitForExit(processId, timeout);
        Waited.Set();
        return ended;
    }

    public void DeleteSelfLater(string selfPath) { }
    public IReadOnlyList<int> FindRunning(string executablePath) => [];
    public bool CloseAndWait(int processId, TimeSpan timeout) => true;
}

/// <summary>
/// <c>--apply-update</c> and <c>--cleanup-install</c> in the test folder: throwaway target, invented ended processes,
/// shortened waiting times, locked files.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public class EarlyModeTests
{
    /// <summary>
    /// Small invisible process that ends immediately. The returned object holds a handle to it: as long as it is
    /// open, Windows does not reuse its ID, so it surely belongs to no running process. Release only at the end of the test
    /// (<c>using</c>). <c>RunApply</c> then does not wait, as with an ended or unknown ID
    /// (<c>GetProcessById</c> throws <c>ArgumentException</c> or <c>WaitForExit</c> returns immediately).
    /// </summary>
    private static Process EndedProcess()
    {
        var p = Process.Start(new ProcessStartInfo("cmd.exe", "/c exit 0") { CreateNoWindow = true, UseShellExecute = false })!;
        p.WaitForExit();
        return p;
    }

    private static string Pid(Process process) => process.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static Process Sleeper() =>
        Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 30 127.0.0.1 >nul") { CreateNoWindow = true, UseShellExecute = false })!;

    private static (TestCore Core, LauncherUpdate Update, WaitingSelfReplace Self, string Target) Setup()
    {
        var core = new TestCore();
        File.WriteAllText(core.Paths.ExecutablePath, "neu");   // the running update file
        string target = Path.Combine(core.Root, "Ziel", "AmongUsModInstaller.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllText(target, "alt");
        var self = new WaitingSelfReplace();
        var update = new LauncherUpdate(core.Paths, self, new Version(2, 0, 0))
        {
            ExitWait = TimeSpan.FromSeconds(30),
            RetryPause = TimeSpan.FromMilliseconds(10),
        };
        return (core, update, self, target);
    }

    [Fact]
    public void Apply_Update_With_An_Ended_Process_Replaces_The_Target_Keeps_A_Backup_And_Starts_It()
    {
        var (core, update, self, target) = Setup();
        using var _ = core;
        var message = new RecordingMessage();
        using var ended = EndedProcess();
        var watch = Stopwatch.StartNew();

        Assert.Equal(0, EarlyModes.ApplyUpdate(update, message, target, Pid(ended)));

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"wartete {watch.Elapsed}");
        Assert.Equal("neu", File.ReadAllText(target));
        Assert.Equal("alt", File.ReadAllText(target + ".bak"));
        Assert.Equal($"{target}||{Path.GetDirectoryName(target)}", Assert.Single(self.Started));
        Assert.Empty(message.Shown);
        // EarlyModes and RunApply create nothing in the data folder. That Main touches neither the error trap nor native
        // libraries beforehand is not checked by this test (it calls EarlyModes directly): StartPlanTests show that for the
        // decision and the AOT evidence on the test EXE (the update process unpacks nothing).
        Assert.False(Directory.Exists(core.Paths.DataDirectory));
    }

    [Fact]
    public void Apply_Update_Waits_For_The_Old_Launcher_At_Most_The_Exit_Wait_Then_Copies()
    {
        var (core, update, self, target) = Setup();
        using var _ = core;
        update.ExitWait = TimeSpan.FromMilliseconds(400);
        using var running = Sleeper();
        try
        {
            var watch = Stopwatch.StartNew();
            Assert.Null(update.RunApply(target, running.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            Assert.True(watch.Elapsed >= TimeSpan.FromMilliseconds(350), $"waited only {watch.Elapsed}");
            Assert.Equal("neu", File.ReadAllText(target));
            Assert.Single(self.Started);
        }
        finally
        {
            running.Kill();
            running.WaitForExit();
        }
    }

    [Fact]
    public void Apply_Update_Retries_A_Locked_Target_And_Then_Shows_The_Message_Of_1_3_0()
    {
        var (core, update, self, target) = Setup();
        using var _ = core;
        var message = new RecordingMessage();
        int code;
        using (new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var watch = Stopwatch.StartNew();
            code = EarlyModes.ApplyUpdate(update, message, target, "no-pid");
            // 40 attempts with 10 ms pause each
            Assert.True(watch.Elapsed >= TimeSpan.FromMilliseconds(350), $"only {watch.Elapsed}");
        }
        Assert.Equal(1, code);
        var (title, text) = Assert.Single(message.Shown);
        // Warning icon (MessageBoxImage.Warning)
        Assert.Equal("Warnung", Assert.Single(message.Kinds));
        Assert.Equal("Among Goose – Mod Launcher", title);
        Assert.StartsWith("Das Update konnte nicht installiert werden.\n\nDein bisheriger Launcher bleibt, wie er ist. Starte ihn bitte noch einmal.\n\nDetails: ",
            text, StringComparison.Ordinal);
        Assert.True(text.Length > EarlyModes.ApplyFailedText.Length, "Error text missing");
        Assert.Equal("alt", File.ReadAllText(target));
        Assert.Empty(self.Started);
    }

    [Fact]
    public async Task Apply_Update_Succeeds_When_The_Lock_Ends_During_The_Retries()
    {
        var (core, update, self, target) = Setup();
        using var _ = core;
        using var ended = EndedProcess();
        // 40 attempts × 250 ms = 10 s headroom; the lock ends 200 ms after the wait, i.e. during the attempts
        update.RetryPause = TimeSpan.FromMilliseconds(250);
        var locked = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.None);
        var release = Task.Run(async () =>
        {
            self.Waited.Wait(TestContext.Current.CancellationToken);
            await Task.Delay(200, TestContext.Current.CancellationToken);
            await locked.DisposeAsync();
        }, TestContext.Current.CancellationToken);

        var watch = Stopwatch.StartNew();
        Assert.Null(update.RunApply(target, Pid(ended)));
        Assert.True(watch.Elapsed >= TimeSpan.FromMilliseconds(150), $"no attempt failed, only {watch.Elapsed}");
        await release;
        Assert.Equal("neu", File.ReadAllText(target));
        Assert.Equal("alt", File.ReadAllText(target + ".bak"));
        Assert.Single(self.Started);
    }

    [Fact]
    public void Cleanup_Deletes_The_Install_Folder_And_Native_But_Keeps_Data_Profiles_And_Mods()
    {
        using var core = new TestCore();
        var setup = core.Core.Setup;
        Directory.CreateDirectory(core.Paths.InstallDirectory);
        File.WriteAllText(setup.InstalledExe, "exe");
        string native = Path.Combine(core.Paths.DataDirectory, "native", "0123456789abcdef");
        Directory.CreateDirectory(native);
        File.WriteAllText(Path.Combine(native, "libSkiaSharp.dll"), "dll");
        File.WriteAllText(Path.Combine(core.Paths.DataDirectory, "native", ".lock"), "");
        string installed = Path.Combine(core.Paths.DataDirectory, "installed.json");
        File.WriteAllText(installed, "{}");
        string mod = Path.Combine(core.Root, "Mods", "TOR", "Among Us.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(mod)!);
        File.WriteAllText(mod, "mod");

        Assert.Equal(0, EarlyModes.Cleanup(setup, core.Paths.InstallDirectory, "4242"));

        Assert.False(Directory.Exists(core.Paths.InstallDirectory));
        Assert.False(Directory.Exists(setup.NativeDirectory));
        Assert.Equal(Path.Combine(core.Paths.DataDirectory, "native"), setup.NativeDirectory);
        Assert.True(File.Exists(installed));
        Assert.True(File.Exists(mod));
        Assert.Equal([core.Paths.ExecutablePath], core.SelfReplace.SelfDeletes);
    }

    [Fact]
    public void Cleanup_Gives_Up_On_Native_Held_By_A_Running_Copy_Without_Crashing()
    {
        using var core = new TestCore();
        var setup = core.Core.Setup;
        setup.CleanupRetry = TimeSpan.FromMilliseconds(20);
        setup.NativeCleanupAttempts = 5;
        Directory.CreateDirectory(core.Paths.InstallDirectory);
        string dll = Path.Combine(core.Paths.DataDirectory, "native", "0123456789abcdef", "libHarfBuzzSharp.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(dll)!);
        File.WriteAllText(dll, "dll");

        using (new FileStream(dll, FileMode.Open, FileAccess.Read, FileShare.None))   // like a loaded DLL
        {
            var watch = Stopwatch.StartNew();
            setup.RunCleanup(core.Paths.InstallDirectory, "4242");
            Assert.True(watch.Elapsed >= TimeSpan.FromMilliseconds(90), $"only {watch.Elapsed}");   // 5 × 20 ms
            Assert.False(Directory.Exists(core.Paths.InstallDirectory));
            Assert.True(File.Exists(dll));
            Assert.Single(core.SelfReplace.SelfDeletes);   // the TEMP copy deletes itself anyway
        }
        // If the copy is closed, it works
        Assert.True(setup.DeleteNativeFolder());
        Assert.False(Directory.Exists(setup.NativeDirectory));
    }

    [Fact]
    public void Cleanup_With_A_Foreign_Folder_Touches_Neither_It_Nor_Native()
    {
        using var core = new TestCore();
        var setup = core.Core.Setup;
        string foreign = Path.Combine(core.Root, "Fremd");
        Directory.CreateDirectory(foreign);
        Directory.CreateDirectory(Path.Combine(core.Paths.DataDirectory, "native"));

        setup.RunCleanup(foreign, "4242");

        Assert.True(Directory.Exists(foreign));
        Assert.True(Directory.Exists(setup.NativeDirectory));
    }

    [Fact]
    public void Native_Folder_Is_Never_Deleted_From_A_Drive_Root()
    {
        using var temp = new TempFolder();
        var paths = new TestPaths(temp.Path) { DataDirectory = Path.GetPathRoot(temp.Path)! }.Create();
        var platform = new PlatformServices
        {
            Paths = paths,
            Shortcuts = TestCore.RealShortcuts(paths),
            Steam = new FakeSteam(),
            Registration = new FakeRegistration(),
            Game = new FakeGame(),
            SelfReplace = new FakeSelfReplace(),
            Shell = new FakeShell(),
            WindowEffects = new FakeEffects(),
            NativeMessage = new FakeMessage(),
            SystemInfo = new FakeSystem(),
        };
        using var core = new AmongGooseInstaller.Core.LauncherCore(platform, version: new Version(2, 0, 0));
        Assert.False(core.Setup.DeleteNativeFolder());
    }
}

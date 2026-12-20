using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using AmongGooseInstaller.Core.Data;
using AmongGooseInstaller.Core.Platform;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.Core.Launcher;

/// <summary>
/// Only one launcher at a time (per Windows session). Two windows could otherwise change the profile
/// or install the same mod at the same time. A second start passes a command over a named pipe to
/// the first one and exits: <see cref="LaunchPrefix"/> + folder (desktop icon of a mod),
/// <see cref="UninstallCommand"/> (Windows → Apps) or nothing (just come to the front).
/// <see cref="SecondStart"/> reports the command, the app decides.
/// </summary>
public sealed class SingleInstance
{
    public const string DefaultMutexName = @"Local\AmongUsModLauncher.Instance";
    /// <summary>On Linux every terminal is its own session, so the name must hold across sessions.</summary>
    private const string LinuxMutexName = @"Global\AmongUsModLauncher.Instance";
    public const string LaunchPrefix = "launch:";
    public const string UninstallCommand = "uninstall";

    /// <summary>Suffix for mutex and pipe names with test redirection: a test run never hands over to a real launcher.</summary>
    public const string TestSuffix = ".Test";

    private readonly LauncherLog _log;
    private readonly IWindowEffects _effects;

    /// <summary>Real names (the same as in earlier launcher versions, so that they find each other), regardless of a test redirection; the app uses the constructor with paths.</summary>
    public SingleInstance(LauncherLog log, IWindowEffects effects, string userName)
        : this(log, effects, DefaultMutexName, DefaultPipeName(userName))
    {
    }

    /// <summary>Names from the paths: with a test folder (<see cref="IPlatformPaths.TestRoot"/>) with <see cref="TestSuffix"/>.</summary>
    public SingleInstance(LauncherLog log, IWindowEffects effects, IPlatformPaths paths)
        : this(log, effects, MutexNameFor(paths), PipeNameFor(paths))
    {
    }

    /// <summary>Mutex name for these paths.</summary>
    public static string MutexNameFor(IPlatformPaths paths) =>
        (OperatingSystem.IsWindows() ? DefaultMutexName : LinuxMutexName) + (paths.TestRoot == null ? "" : TestSuffix);

    /// <summary>Pipe name for these paths.</summary>
    public static string PipeNameFor(IPlatformPaths paths) =>
        DefaultPipeName(paths.UserName) + (paths.TestRoot == null ? "" : TestSuffix);

    /// <summary>For tests: own names, so that a running real launcher does not interfere.</summary>
    internal SingleInstance(LauncherLog log, IWindowEffects effects, string mutexName, string pipeName)
    {
        _log = log;
        _effects = effects;
        MutexName = mutexName;
        PipeName = pipeName;
    }

    public string MutexName { get; }
    public string PipeName { get; }

    /// <summary>Pipe name (as in earlier launcher versions): AmongUsModLauncher-&lt;session&gt;-&lt;user&gt;.</summary>
    public static string DefaultPipeName(string userName)
    {
        if (!OperatingSystem.IsWindows()) return "AmongUsModLauncher-" + userName;
        using var self = Process.GetCurrentProcess();
        return "AmongUsModLauncher-" + self.SessionId.ToString(System.Globalization.CultureInfo.InvariantCulture) + "-" + userName;
    }

    /// <summary>Second start with a command (or null: just come to the front). Runs on the "SingleInstance" thread.</summary>
    public event Action<string?>? SecondStart;

    /// <summary>
    /// Claims the role of the only launcher; null if one is already running. <paramref name="waitMs"/>
    /// waits for the previous one to end (after setting up, the new copy starts before the old one is closed).
    /// </summary>
    public Mutex? Claim(int waitMs)
    {
        var mutex = new Mutex(false, MutexName);
        try
        {
            if (mutex.WaitOne(waitMs)) return mutex;
        }
        catch (AbandonedMutexException)
        {
            return mutex;   // the previous launcher ended without releasing: the role belongs to us now
        }
        mutex.Dispose();
        return null;
    }

    /// <summary>Command for the running launcher from the start arguments of this second start.</summary>
    public static string? CommandFrom(IList<string> args)
    {
        foreach (string arg in args)
            if (string.Equals(arg, LauncherSetup.UninstallArgument, StringComparison.OrdinalIgnoreCase))
                return UninstallCommand;
        string? folder = StartArguments.LaunchFolderFrom(args);
        return folder == null ? null : LaunchPrefix + folder;
    }

    /// <summary>Second start: hand the command (or nothing) to the running launcher and allow it the foreground.</summary>
    public void HandOver(string? command)
    {
        try
        {
            _effects.AllowAnyForeground();
            using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            pipe.Connect(3000);
            byte[] data = new UTF8Encoding(false).GetBytes((command ?? "") + "\n");
            pipe.Write(data, 0, data.Length);
            pipe.Flush();
        }
        catch (Exception ex)
        {
            _log.Write(string.Format(Strings.Log_SecondStartHandoverFailed, ex.Message));
        }
    }

    /// <summary>Waits in the background for second starts and reports them through <see cref="SecondStart"/>.</summary>
    public void Listen()
    {
        var thread = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    using var pipe = new NamedPipeServerStream(PipeName, PipeDirection.In, 1);
                    pipe.WaitForConnection();
                    var buffer = new byte[1024];
                    var text = new StringBuilder();
                    int read;
                    while (text.Length < 1024 && (read = pipe.Read(buffer, 0, buffer.Length)) > 0)
                        text.Append(Encoding.UTF8.GetString(buffer, 0, read));
                    string command = text.ToString().Split('\n')[0].Trim();
                    SecondStart?.Invoke(command.Length == 0 ? null : command);
                }
                catch (Exception ex)
                {
                    _log.Write(string.Format(Strings.Log_SecondStartWaitFailed, ex.Message));
                    Thread.Sleep(1000);
                }
            }
        })
        { IsBackground = true, Name = "SingleInstance" };
        thread.Start();
    }
}

using AmongGooseInstaller.App.Startup;
using AmongGooseInstaller.Core;
using AmongGooseInstaller.Core.Launcher;
using AmongGooseInstaller.Core.Platform;
using AmongGooseInstaller.Core.Startup;
using AmongGooseInstaller.Core.Text;
using Avalonia;
using Avalonia.Rendering.Composition;

namespace AmongGooseInstaller.App;

/// <summary>What the start prepared for the window (core, error trap, single instance).</summary>
/// <param name="Mutex">Mutex of the single instance; null if another launcher holds it (after setup).</param>
/// <param name="ClaimLater">After setup without a mutex: retry the role every 2 s.</param>
/// <param name="Inbox">With a mutex: listens on the pipe since the mutex and collects commands until the window takes them.</param>
internal sealed record StartSession(LauncherCore Core, ErrorTraps Traps, SingleInstance Instance, Mutex? Mutex, bool ClaimLater,
                                    Services.SecondStartInbox? Inbox);

internal static class Program
{
    /// <summary>Title of the message windows ("Among Goose – Mod Launcher").</summary>
    public const string Title = "Among Goose – Mod Launcher";

    /// <summary>What the start prepared for the window; null in the self-test and in tests.</summary>
    internal static StartSession? Session { get; private set; }

    /// <summary>
    /// Order: <c>--apply-update</c> and <c>--cleanup-install</c> (without Avalonia, without mutex, without
    /// native libraries), error trap, native libraries, <c>--selftest</c>, LauncherData, single instance, window.
    /// </summary>
    [STAThread]
    public static int Main(string[] args)
    {
        var message = NativeMessage.CreateDefault();
        LauncherCore? core = null;
        try
        {
            var paths = PlatformPaths.CreateDefault();
            var plan = StartPlan.Decide(args);

            // The core creates nothing on construction; only Initialize writes into the data folder
            core = new LauncherCore(PlatformServices.CreateDefault(paths));
            // Language of all texts: the stored choice, on the first start the Windows display language
            UiLanguage.Apply(UiLanguage.Choose(core.Prefs.Language));
            switch (plan.Mode)
            {
                case StartMode.ApplyUpdate: return EarlyModes.ApplyUpdate(core.Update, message, plan.Target!, plan.Pid!);
                case StartMode.Cleanup: return EarlyModes.Cleanup(core.Setup, plan.Target!, plan.Pid!);
                case StartMode.CheckSources: return CheckSources.Run(core, plan.AfterUpload);
            }

            // Error trap before everything else; in the self-test only into the log, never a message window that would block it
            var traps = new ErrorTraps(core.Log, plan.Mode == StartMode.SelfTest ? new LogOnlyMessage() : message);
            traps.AttachProcess();

            NativeStartup.Result native;
            try
            {
                native = NativeStartup.Load(paths);
            }
            catch (Exception ex) when (StartupProblem(ex) is { } text)
            {
                message.ShowError(Title, text);
                return 1;
            }

            if (plan.Mode == StartMode.SelfTest)
                return SelfTest.Run(paths, native, BuildAvaloniaApp);

            // Create the data folder and take over old files next to the EXE, only then write to the log
            core.Initialize();

            // Only one launcher: a second start brings the open window to the front and passes on the mod of the desktop icon
            // or the uninstall. After setup the old copy still runs briefly - wait for it.
            var instance = Services.AppServices.CreateSingleInstance(core);
            Mutex? mutex = instance.Claim(plan.MutexWaitMs);
            bool claimLater = false;
            Services.SecondStartInbox? inbox = null;
            if (mutex != null)
            {
                // Listen on the pipe at once before the window is shown: a second start waits only 3 s for the
                // connection, building the window can take longer. Until then the inbox collects the commands.
                inbox = Services.SecondStartInbox.Listen(instance);
            }
            else
            {
                switch (plan.WhenMutexTaken(args, core.Setup.IsNewerThanInstalled))
                {
                    case WithoutMutex.ClaimLater:
                        if (!plan.Restart) core.Log.Write(Strings.Log_Start_AfterSetupPrevOpen);
                        claimLater = true;
                        break;
                    case WithoutMutex.RunBesideInstalled:
                        core.Log.Write(Strings.Log_Start_RunBesideInstalled);
                        break;
                    default:
                        instance.HandOver(SingleInstance.CommandFrom(args));
                        return 0;
                }
            }

            // Only here into the log: a second start that only hands over writes nothing
            NativeStartup.Log(core.Log, native);
            core.Log.Write(args.Length > 0
                ? string.Format(Strings.Log_Start_WithArgs, core.Update.CurrentText, string.Join(" ", args))
                : string.Format(Strings.Log_Start, core.Update.CurrentText));
            // Clean up the AmongUsModInstaller.update.exe downloaded by an older launcher and its .part
            core.Update.CleanupLeftovers();

            Session = new StartSession(core, traps, instance, mutex, claimLater, inbox);
            try
            {
                return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            }
            catch (Exception ex)
            {
                // Errors while building the window: it is not loaded, so report with the native message window
                core.Log.Error(Strings.Log_OpenWindowFailed, ex);
                message.ShowError(Title, ErrorTraps.OpenFailedText);
                return 1;
            }
        }
        catch (Exception ex)
        {
            // Error before the window (paths, data folder, single instance). No ex.Message: the .NET text is English
            try { core?.Log.Error(Strings.Log_StartFailed, ex); }
            catch (Exception) { /* continue to the message without a log */ }
            if (core is null) UiLanguage.Apply(UiLanguage.Detect()); // failed before the stored language was applied
            message.ShowError(Title, Strings.Startup_Crashed);
            return 1;
        }
    }

    /// <summary>Text in plain language per cause; null = no expected start error.</summary>
    private static string? StartupProblem(Exception ex) => ex switch
    {
        InvalidDataException => Strings.Startup_Damaged,
        NativeLoadException => Strings.Startup_NativeLoad,
        TimeoutException => Strings.Startup_AlreadyStarting,
        IOException or UnauthorizedAccessException => Strings.Startup_NoSpace,
        _ => null,
    };

    /// <summary>Software rendering without ANGLE; draw only the changed regions (CPU load).</summary>
    public static AppBuilder BuildAvaloniaApp()
    {
        var builder = AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new Win32PlatformOptions { RenderingMode = [Win32RenderingMode.Software] })
            .With(new X11PlatformOptions { RenderingMode = [X11RenderingMode.Software] })
            // Draw changed regions individually instead of merged into one large rectangle (Steam pulse on top, shimmer
            // at the bottom); with 60 frames/s (Platform\RenderRate.cs) the CPU load drops from about 50 % to 8 % of one core
            .With(new CompositionOptions { UseRegionDirtyRectClipping = true })
            .LogToTrace();
        return OperatingSystem.IsWindows() ? builder : builder.WithInterFont();
    }

    /// <summary>In the self-test: no message windows, the error is in the log.</summary>
    private sealed class LogOnlyMessage : INativeMessage
    {
        public void ShowError(string title, string text) { }
        public void ShowWarning(string title, string text) { }
    }
}

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Threading;
using AmongGooseInstaller.App.Platform;
using AmongGooseInstaller.App.Services;
using AmongGooseInstaller.App.Views;
using AmongGooseInstaller.App.ViewModels;
using AmongGooseInstaller.Core;
using AmongGooseInstaller.Core.Launcher;

namespace AmongGooseInstaller.App;

public partial class App : Application
{
    /// <summary>In the self-test the window opens and closes again at once.</summary>
    internal static bool SelfTestWindow { get; set; }

    internal const int SelfTestTimeoutCode = 3;
    internal static readonly TimeSpan SelfTestTimeout = TimeSpan.FromSeconds(20);

    /// <summary>Self-test: frame rate of the timer, read after <c>Opened</c> (and the reset there); null = not readable.</summary>
    internal static int? SelfTestRenderFps { get; private set; }

    /// <summary>Self-test: frame rate of Avalonia before the first setting (0 = not read).</summary>
    internal static int SelfTestInitialFps { get; private set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        // Segoe UI on Windows, Inter (embedded) otherwise
        Resources["UiFont"] = OperatingSystem.IsWindows()
            ? new FontFamily("Segoe UI")
            : new FontFamily("fonts:Inter#Inter");
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop && !Avalonia.Controls.Design.IsDesignMode)
        {
            // Font size from the Windows setting, before the window
            AmongGooseInstaller.App.Styles.MessageFont.Apply(Resources);
            var window = new MainWindow();
            // 60 frames/s instead of the highest refresh rate of the screens (CPU load, Platform\RenderRate.cs);
            // into the log at start and only if Avalonia had reset the rate
            Action<string>? log = Program.Session is { } started ? started.Core.Log.Write : null;
            var rate = RenderRate.Attach(window, log);
            if (SelfTestWindow)
            {
                SelfTestInitialFps = rate.Initial;
                // After the reset at Opened (attached earlier, so it runs before) read the actual rate
                window.Opened += (_, _) => Dispatcher.UIThread.Post(() =>
                {
                    SelfTestRenderFps = RenderRate.ReadCurrent();
                    desktop.Shutdown(0);
                }, DispatcherPriority.Background);
                // If the window never reports in, the self-test ends anyway
                DispatcherTimer.RunOnce(() => desktop.Shutdown(SelfTestTimeoutCode), SelfTestTimeout);
            }
            else if (Program.Session is { } session)
            {
                // Trap of the UI thread before the build; until the window is loaded, a message window reports
                // exit code 1 like the other start errors in Main
                session.Traps.Shutdown = () => desktop.Shutdown(1);
                session.Traps.AttachDispatcher();
                var vm = Compose(window, session.Core, desktop.Args ?? [], session.Instance, session.Mutex);
                session.Traps.AttachWindow(vm.Context.Crash, () => window.IsLoaded);
                var stop = ConnectInstance(vm, session.ClaimLater, session.Inbox);
                // On exit: write "Ende" to the log and release the mutex (only with a mutex)
                desktop.Exit += (_, _) =>
                {
                    stop.Cancel();
                    vm.InstanceService.Release();
                };
            }
            desktop.MainWindow = window;
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// Attach the flows to the window: Avalonia implementation of the UI interfaces, MainViewModel as
    /// DataContext, loading on open through the error trap (required). The mutex from the start goes to the
    /// single instance (required), otherwise this launcher would count as a second copy.
    /// </summary>
    internal static MainViewModel Compose(MainWindow window, LauncherCore core, IReadOnlyList<string> args,
                                          SingleInstance? instance, Mutex? mutex)
    {
        var ui = new WindowPlatform(window);
        var vm = AppServices.CreateMain(core, ui.ToUiPlatform(), args, instance, mutex: mutex);
        window.Effects = core.Platform.WindowEffects;
        window.DataContext = vm;
        window.Opened += (_, _) => _ = vm.Context.Crash.Guard(vm.InitializeAsync);
        return vm;
    }

    /// <summary>
    /// Accept second starts: with a mutex take over the commands from
    /// <paramref name="inbox"/> (Main has been listening on the pipe since the mutex) or, without it, listen on the
    /// pipe now; after setup without a mutex, retry the role every 2 s. A command before loading is remembered in the
    /// MainViewModel. The result ends the retrying at program end.
    /// </summary>
    internal static CancellationTokenSource ConnectInstance(MainViewModel vm, bool claimLater, SecondStartInbox? inbox = null)
    {
        var stop = new CancellationTokenSource();
        if (vm.InstanceService.OwnsInstance && inbox != null)
            vm.InstanceService.Deliver(inbox, vm.HandleCommand);
        else if (vm.InstanceService.OwnsInstance)
            vm.InstanceService.Listen(vm.HandleCommand);
        else if (claimLater)
            _ = vm.Context.Crash.Guard(() => vm.InstanceService.ClaimLaterAsync(vm.HandleCommand, stop.Token));
        return stop;
    }
}

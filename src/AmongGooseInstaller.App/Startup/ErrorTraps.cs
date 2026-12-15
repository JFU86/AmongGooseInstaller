using AmongGooseInstaller.App.Services;
using AmongGooseInstaller.Core.Data;
using AmongGooseInstaller.Core.Platform;
using AmongGooseInstaller.Core.Text;
using Avalonia.Threading;

namespace AmongGooseInstaller.App.Startup;

/// <summary>
/// Error traps of the process (UI exceptions, fatal exceptions and unobserved tasks). Until the window is loaded, a message window without Avalonia reports
/// (<see cref="INativeMessage"/>); after that the <see cref="CrashHandler"/> takes over with the fatal dialog and "copy problem report".
/// </summary>
internal sealed class ErrorTraps(LauncherLog log, INativeMessage message) : IDisposable
{
    /// <summary>Error in the UI before the window is loaded (verbatim).</summary>
    public static string OpenFailedText => Strings.Startup_OpenFailed;

    /// <summary>Fatal error without a loaded window (verbatim).</summary>
    public static string FatalText => Strings.Startup_Fatal;

    private CrashHandler? _crash;
    private Func<bool> _windowLoaded = () => false;
    private bool _process, _dispatcher;

    /// <summary>End the program if the window did not open; set by the app.</summary>
    public Action Shutdown { get; set; } = () => { };

    /// <summary>
    /// UI thread of Avalonia, fetched only on first use: before Avalonia started, an access bound the
    /// dispatcher to a thread without a platform.
    /// </summary>
    private static Dispatcher Ui => Dispatcher.UIThread;

    /// <summary>Trap for errors on foreign threads and unobserved tasks; right at the start of <c>Main</c>.</summary>
    public void AttachProcess()
    {
        if (_process) return;
        _process = true;
        AppDomain.CurrentDomain.UnhandledException += OnProcessException;
        TaskScheduler.UnobservedTaskException += OnUnobserved;
    }

    /// <summary>Trap for the UI thread; only once Avalonia runs.</summary>
    public void AttachDispatcher()
    {
        if (_dispatcher) return;
        _dispatcher = true;
        Ui.UnhandledException += OnDispatcherException;
    }

    /// <summary>From now on the fatal dialog reports in the window as soon as <paramref name="windowLoaded"/> is true.</summary>
    public void AttachWindow(CrashHandler crash, Func<bool> windowLoaded)
    {
        _crash = crash;
        _windowLoaded = windowLoaded;
    }

    private bool WindowReady => _crash != null && _windowLoaded();

    private void OnDispatcherException(object? sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        HandleUiException(e.Exception);
    }

    /// <summary>
    /// Error in the UI: if the window is not loaded yet, there is nothing that could keep running - message
    /// and end, otherwise an invisible launcher would remain to which every further start only hands over. Otherwise the fatal dialog,
    /// the launcher keeps running (debouncing in the <see cref="CrashHandler"/>).
    /// </summary>
    internal void HandleUiException(Exception ex)
    {
        if (!WindowReady)
        {
            log.Error(Strings.Log_OpenWindowFailed, ex);
            message.ShowError(Program.Title, OpenFailedText);
            Shutdown();
            return;
        }
        _crash!.HandleUiException(ex);
    }

    private void OnProcessException(object? sender, UnhandledExceptionEventArgs e) => HandleFatal(e.ExceptionObject as Exception);

    /// <summary>
    /// Error outside the UI ends the program. Show the fatal dialog first so that the report can be copied:
    /// on the UI thread with an own message loop (<see cref="DispatcherFrame"/>) until the dialog is closed. Without a
    /// loaded window a message window. A begun profile switch is reset on the next start.
    /// </summary>
    internal void HandleFatal(Exception? ex)
    {
        try
        {
            if (!WindowReady)
            {
                log.Error(Strings.Log_Fatal, ex ?? new InvalidOperationException("Unknown error"));
                message.ShowError(Program.Title, FatalText);
                return;
            }
            // Logging is done in the CrashHandler
            var crash = _crash!;
            if (Ui.CheckAccess()) ShowFatalInFrame(crash, ex);
            else Ui.Invoke(() => ShowFatalInFrame(crash, ex), DispatcherPriority.Send);
        }
        catch
        {
            // the program ends anyway
        }
    }

    private void ShowFatalInFrame(CrashHandler crash, Exception? ex)
    {
        var frame = new DispatcherFrame();
        var dispatcher = Ui;
        // Bring the end of the loop onto the UI thread so that the loop wakes up
        crash.HandleFatalAsync(ex).ContinueWith(_ => dispatcher.Post(() => frame.Continue = false, DispatcherPriority.Send),
                                                 TaskScheduler.Default);
        dispatcher.PushFrame(frame);
    }

    private void OnUnobserved(object? sender, UnobservedTaskExceptionEventArgs e) => HandleUnobserved(e);

    /// <summary>Error of a background task that nobody awaited: only log it.</summary>
    internal void HandleUnobserved(UnobservedTaskExceptionEventArgs e)
    {
        log.Error(Strings.Log_UnobservedTask, e.Exception);
        e.SetObserved();
    }

    public void Dispose()
    {
        if (_process)
        {
            AppDomain.CurrentDomain.UnhandledException -= OnProcessException;
            TaskScheduler.UnobservedTaskException -= OnUnobserved;
            _process = false;
        }
        if (_dispatcher)
        {
            Ui.UnhandledException -= OnDispatcherException;
            _dispatcher = false;
        }
    }
}

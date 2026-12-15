using AmongGooseInstaller.App.ViewModels;
using AmongGooseInstaller.Core;
using AmongGooseInstaller.Core.Platform;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.App.Services;

/// <summary>What the window hands to the flows: dispatcher, clipboard, folder picker, window actions, screen.</summary>
public sealed record UiPlatform(
    IUiDispatcher Dispatcher,
    IClipboardService Clipboard,
    IFolderPicker FolderPicker,
    IWindowActions Window,
    IScreenInfo? Screen = null,
    IDelay? Delay = null);

/// <summary>
/// Shared state and shared services of all flows of a program run: core, mod server,
/// status bar, dialog, lock, error trap. One instance per window, in tests one per test.
/// </summary>
public sealed class LauncherContext
{
    public LauncherContext(LauncherCore core, UiPlatform ui)
    {
        Core = core;
        Ui = ui.Dispatcher;
        Window = ui.Window;
        FolderPicker = ui.FolderPicker;
        Delay = ui.Delay ?? SystemDelay.Instance;
        Status = new StatusViewModel(Ui, core.Log);
        Dialogs = new DialogService();
        Busy = new BusyState(Ui, Window);
        Report = new ReportService(core, ui.Clipboard, Delay, ui.Screen);
        Crash = new CrashHandler(Dialogs, Busy, Report, Delay, core.Log);
    }

    public LauncherCore Core { get; }
    public IUiDispatcher Ui { get; }
    public IWindowActions Window { get; }
    public IFolderPicker FolderPicker { get; }
    public IDelay Delay { get; }
    public StatusViewModel Status { get; }
    public DialogService Dialogs { get; }
    public BusyState Busy { get; }
    public ReportService Report { get; }
    public CrashHandler Crash { get; }

    public bool IsBusy => Busy.IsBusy;

    /// <summary>Opens a fixed address (Steam protocol or web page) with the default program.</summary>
    public bool OpenUri(string uri)
    {
        try
        {
            Core.Platform.Shell.Open(uri);
            return true;
        }
        catch (Exception ex)
        {
            Status.ShowError(Strings.Context_PageOpenFailed, ex, uri);
            return false;
        }
    }

    /// <summary>Progress that arrives on the UI thread.</summary>
    public IProgress<T> Progress<T>(Action<T> handler) => new UiProgress<T>(Ui, handler);

    // ── Profiles: one after another and not closing in the middle of a switch ─────────

    private readonly SemaphoreSlim _profileGate = new(1, 1);
    private int _closeHolds;

    /// <summary>
    /// Runs work on <c>ProfileStore</c> and <c>ProfileGuard</c> in the background, only one at a time:
    /// <c>ProfileStore</c> is not thread-safe (field <c>_lock</c>). While
    /// it runs, the window does not close (<see cref="HoldCloseAsync{T}"/>). Call only from the UI thread.
    /// </summary>
    public Task<T> RunProfileAsync<T>(Func<T> work) => HoldCloseAsync(async () =>
    {
        await _profileGate.WaitAsync();
        try { return await Task.Run(work); }
        finally { _profileGate.Release(); }
    });

    /// <inheritdoc cref="RunProfileAsync{T}(Func{T})"/>
    public Task RunProfileAsync(Action work) => RunProfileAsync(() =>
    {
        work();
        return true;
    });

    /// <summary>A profile switch is running: the window stays open until it is finished or taken back.</summary>
    public bool IsClosingHeld => _closeHolds > 0;

    /// <summary>For tests: how many flows are currently holding back the closing.</summary>
    internal int CloseHolds => _closeHolds;

    /// <summary>The window was closed during a profile switch: close as soon as it is done.</summary>
    public bool CloseWhenReleased { get; set; }

    /// <summary>
    /// Holds back the closing until <paramref name="work"/> is done. If the window ended the process in the middle of the
    /// switch, a half-switched profile would stay until the next start. Call only from the UI thread.
    /// </summary>
    public async Task<T> HoldCloseAsync<T>(Func<Task<T>> work)
    {
        _closeHolds++;
        try { return await work(); }
        finally
        {
            if (--_closeHolds == 0 && CloseWhenReleased)
            {
                CloseWhenReleased = false;
                Ui.Post(Window.Close);
            }
        }
    }

    private sealed class UiProgress<T>(IUiDispatcher ui, Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => ui.Post(() => handler(value));
    }
}

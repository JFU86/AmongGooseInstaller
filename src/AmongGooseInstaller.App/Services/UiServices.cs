namespace AmongGooseInstaller.App.Services;

/// <summary>
/// Brings work onto the UI thread. View models and services know no Avalonia dispatcher; the implementation with
/// <c>Dispatcher.UIThread</c> comes with the window, tests use one that executes at once.
/// </summary>
public interface IUiDispatcher
{
    /// <summary>true on the UI thread (always in tests).</summary>
    bool CheckAccess();

    /// <summary>Execute later on the UI thread.</summary>
    void Post(Action action);
}

/// <summary>Clipboard; throws if it is currently busy.</summary>
public interface IClipboardService
{
    Task SetTextAsync(string text);
}

/// <summary>Folder picker of the system (Avalonia: <c>StorageProvider.OpenFolderPickerAsync</c>); null on cancel.</summary>
public interface IFolderPicker
{
    Task<string?> PickFolderAsync(string title, string? startFolder);
}

/// <summary>What the flows do with the window: minimize, bring to front, close, end program.</summary>
public interface IWindowActions
{
    /// <summary>At game start: the launcher waits at the bottom in the taskbar.</summary>
    void Minimize();

    /// <summary>After the game and on the second start: restore the window, show it and bring it to the front.</summary>
    void BringToFront();

    /// <summary>Like the close button: runs through <c>MainViewModel.RequestClose</c>, which can refuse during work.</summary>
    void Close();

    /// <summary>End the program at once, e.g. before the restart after an update.</summary>
    void Shutdown();
}

/// <summary>Waiting times of the flows (2 s tick, game end, "✔ Kopiert"); tests replace them so that nothing really waits.</summary>
public interface IDelay
{
    Task Delay(TimeSpan time, CancellationToken cancel = default);
}

/// <summary>Real waiting time via <see cref="Task.Delay(TimeSpan, CancellationToken)"/>.</summary>
public sealed class SystemDelay : IDelay
{
    public static SystemDelay Instance { get; } = new();

    public Task Delay(TimeSpan time, CancellationToken cancel = default) => Task.Delay(time, cancel);
}

/// <summary>
/// Without a window (self-test of the composition): executes at once, no clipboard, no folder picker,
/// window actions without effect. The real window brings its own implementations.
/// </summary>
public sealed class HeadlessUi : IUiDispatcher, IClipboardService, IFolderPicker, IWindowActions
{
    public bool CheckAccess() => true;

    public void Post(Action action) => action();

    public Task SetTextAsync(string text) => throw new InvalidOperationException("No clipboard without a window.");

    public Task<string?> PickFolderAsync(string title, string? startFolder) => Task.FromResult<string?>(null);

    public void Minimize() { }

    public void BringToFront() { }

    public void Close() { }

    public void Shutdown() { }
}

using AmongGooseInstaller.App.Services;
using AmongGooseInstaller.Core.Platform;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace AmongGooseInstaller.App.Platform;

/// <summary>
/// UI interfaces of the flows for the real window: dispatcher, clipboard, folder picker,
/// window actions and screen. Tests use their own fakes (tests\…\Flows, tests\…\Views).
/// </summary>
public sealed class WindowPlatform(Window window)
    : IUiDispatcher, IClipboardService, IFolderPicker, IWindowActions, IScreenInfo
{
    /// <summary>Finished composition for <see cref="AppServices.CreateMain"/>.</summary>
    public UiPlatform ToUiPlatform() => new(this, this, this, this, this, SystemDelay.Instance);

    // ── Dispatcher ───────────────────────────────────────────────────────────

    public bool CheckAccess() => Dispatcher.UIThread.CheckAccess();

    public void Post(Action action) => Dispatcher.UIThread.Post(action);

    // ── Clipboard ────────────────────────────────────────────────────────────

    /// <summary>Throws if the clipboard is missing or busy; the caller reports "not copied".</summary>
    public async Task SetTextAsync(string text)
    {
        var clipboard = window.Clipboard ?? throw new InvalidOperationException("No clipboard.");
        await clipboard.SetTextAsync(text);
    }

    // ── Folder picker ────────────────────────────────────────────────────────

    public async Task<string?> PickFolderAsync(string title, string? startFolder)
    {
        var storage = window.StorageProvider;
        if (!storage.CanPickFolder) return null;
        var options = new FolderPickerOpenOptions { Title = title, AllowMultiple = false };
        if (!string.IsNullOrEmpty(startFolder) && Directory.Exists(startFolder))
            options.SuggestedStartLocation = await storage.TryGetFolderFromPathAsync(startFolder);
        var picked = await storage.OpenFolderPickerAsync(options);
        return picked.Count == 0 ? null : picked[0].TryGetLocalPath();
    }

    // ── Window ───────────────────────────────────────────────────────────────

    public void Minimize() => window.WindowState = WindowState.Minimized;

    /// <summary>
    /// Restore, show, bring to front (Topmost trick against the focus lock of Windows). The second start
    /// allows the foreground before it sends over the pipe (<c>SingleInstance.HandOver</c>);
    /// in the own process <c>AllowSetForegroundWindow</c> has no effect.
    /// </summary>
    public void BringToFront()
    {
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Show();
        window.Topmost = true;
        window.Activate();
        window.Topmost = false;
    }

    /// <summary>Like the close button: <c>Closing</c> asks <c>MainViewModel.RequestClose</c>.</summary>
    public void Close() => window.Close();

    public void Shutdown()
    {
        if (Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.Shutdown();
        else
            window.Close();
    }

    // ── Screen (problem report) ──────────────────────────────────────────────

    /// <summary>Main screen in device-independent units and its scaling.</summary>
    public (double Width, double Height, double Scale) PrimaryScreen
    {
        get
        {
            var screen = window.Screens.Primary ?? window.Screens.ScreenFromWindow(window);
            if (screen == null) return (0, 0, 1);
            double scale = screen.Scaling <= 0 ? 1 : screen.Scaling;
            return (screen.Bounds.Width / scale, screen.Bounds.Height / scale, scale);
        }
    }
}

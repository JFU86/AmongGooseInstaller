using AmongGooseInstaller.App.ViewModels;
using AmongGooseInstaller.Core;
using AmongGooseInstaller.Core.Launcher;
using AmongGooseInstaller.Core.Net;

namespace AmongGooseInstaller.App.Services;

/// <summary>
/// Assembles the flows for one program run. The window provides the Avalonia implementation of the
/// UI interfaces; tests and the self-test use <see cref="HeadlessUi"/> or fakes.
/// </summary>
public static class AppServices
{
    public static UiPlatform Headless()
    {
        var ui = new HeadlessUi();
        return new UiPlatform(ui, ui, ui, ui);
    }

    /// <summary>
    /// Single instance for this program run. With a test folder, mutex and pipe get ".Test" appended, so that a
    /// test run never talks to the real launcher.
    /// </summary>
    public static SingleInstance CreateSingleInstance(LauncherCore core) =>
        new(core.Log, core.Platform.WindowEffects, core.Platform.Paths);

    /// <param name="args">Start arguments without the program path.</param>
    /// <param name="instance">Single instance from the start; null without a pipe.</param>
    /// <param name="mutex">
    /// Mutex that the start claimed with <c>SingleInstance.Claim</c>; null if another launcher holds it
    /// (then this one counts as a second copy, dialog "Nicht jetzt"). Must be registered here.
    /// </param>
    public static MainViewModel CreateMain(LauncherCore core, UiPlatform ui, IReadOnlyList<string> args,
                                           SingleInstance? instance = null, Mutex? mutex = null) =>
        new(new LauncherContext(core, ui), args, instance, mutex);
}

using AmongGooseInstaller.Core.Launcher;
using AmongGooseInstaller.Core.Platform;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.App.Startup;

/// <summary>
/// The two modes that run before everything else: without Avalonia, without mutex
/// and without native libraries, so that an update or cleanup copy never gets in the way of a running launcher
/// and holds no DLLs from <c>&lt;Data&gt;\native\</c>.
/// </summary>
internal static class EarlyModes
{
    /// <summary>Message on a failed update; the error text follows after it.</summary>
    public static string ApplyFailedText => Strings.Startup_UpdateFailed;

    /// <summary>
    /// Update mode: the new EXE waits for the old launcher, copies itself over it (old file as .bak) and
    /// starts it. If that fails, message with a warning symbol. Exit code 0 on success, otherwise 1.
    /// </summary>
    public static int ApplyUpdate(LauncherUpdate update, INativeMessage message, string target, string pid)
    {
        string? error = update.RunApply(target, pid);
        if (error == null) return 0;
        message.ShowWarning(Program.Title, ApplyFailedText + error);
        return 1;
    }

    /// <summary>Cleanup mode of the TEMP copy after uninstalling; never reports anything.</summary>
    public static int Cleanup(LauncherSetup setup, string dir, string pid)
    {
        setup.RunCleanup(dir, pid);
        return 0;
    }
}

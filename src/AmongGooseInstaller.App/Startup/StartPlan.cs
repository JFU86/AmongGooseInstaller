using AmongGooseInstaller.Core.Launcher;

namespace AmongGooseInstaller.App.Startup;

/// <summary>What <c>Main</c> does with the start arguments.</summary>
internal enum StartMode
{
    /// <summary><c>--apply-update "&lt;target&gt;" &lt;pid&gt;</c>: without Avalonia, without mutex, without native libraries.</summary>
    ApplyUpdate,
    /// <summary><c>--cleanup-install "&lt;folder&gt;" &lt;pid&gt;</c>: likewise without Avalonia, mutex and native libraries.</summary>
    Cleanup,
    /// <summary><c>--selftest</c>: checks of the published EXE, no mutex.</summary>
    SelfTest,
    /// <summary>
    /// <c>--check-sources</c> [<c>--after-upload</c>]: checks the sources (GitHub and Drive) without a window, like
    /// <c>--apply-update</c> without Avalonia, mutex and native libraries.
    /// </summary>
    CheckSources,
    /// <summary>Normal start with single instance and window.</summary>
    Window,
}

/// <summary>What a start does that does not get the mutex.</summary>
internal enum WithoutMutex
{
    /// <summary>After setup: start anyway and retry the role every 2 s.</summary>
    ClaimLater,
    /// <summary>Newer downloaded file: run next to the set-up launcher to replace it.</summary>
    RunBesideInstalled,
    /// <summary>Give the command through the pipe to the running launcher and end.</summary>
    HandOver,
}

/// <summary>
/// Order in <c>Main</c> as a pure function so that it can be checked without starting a process:
/// <c>--apply-update</c>, <c>--cleanup-install</c>, <c>--after-setup</c> and <c>--restart</c> count only exactly in first place
/// (case counts, the first two with at least three arguments); <c>--uninstall</c> and
/// <c>--launch</c> are searched anywhere and ignoring case (<see cref="SingleInstance.CommandFrom"/>).
/// </summary>
internal sealed record StartPlan(StartMode Mode, string? Target = null, string? Pid = null, bool AfterSetup = false, bool AfterUpload = false, bool Restart = false)
{
    /// <summary>Wait time for the mutex after setup: the previous launcher is then still open for a moment.</summary>
    public const int AfterSetupMutexWaitMs = 20000;

    public static StartPlan Decide(IReadOnlyList<string> args)
    {
        var list = args as IList<string> ?? [.. args];
        if (StartArguments.IsApplyUpdate(list)) return new StartPlan(StartMode.ApplyUpdate, args[1], args[2]);
        if (StartArguments.IsCleanup(list)) return new StartPlan(StartMode.Cleanup, args[1], args[2]);
        if (args.Count > 0 && args[0] == SelfTest.Argument) return new StartPlan(StartMode.SelfTest);
        if (args.Count > 0 && args[0] == CheckSources.Argument)
            return new StartPlan(StartMode.CheckSources, AfterUpload: list.Skip(1).Contains(CheckSources.AfterUploadArgument));
        return new StartPlan(StartMode.Window, AfterSetup: StartArguments.IsAfterSetup(list), Restart: StartArguments.IsRestart(list));
    }

    /// <summary>How long the start waits for the mutex: 20 s after setup or restart, otherwise not at all.</summary>
    public int MutexWaitMs => AfterSetup || Restart ? AfterSetupMutexWaitMs : 0;

    /// <summary>
    /// No mutex: after setup run anyway; without arguments and newer than the set-up launcher run next to it;
    /// otherwise hand over. <paramref name="isNewerThanInstalled"/> is asked only without arguments (reads files).
    /// </summary>
    public WithoutMutex WhenMutexTaken(IReadOnlyList<string> args, Func<bool> isNewerThanInstalled)
    {
        if (AfterSetup || Restart) return WithoutMutex.ClaimLater;
        if (args.Count == 0 && isNewerThanInstalled()) return WithoutMutex.RunBesideInstalled;
        return WithoutMutex.HandOver;
    }
}

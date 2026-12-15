using AmongGooseInstaller.Core.Launcher;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.App.Services;

/// <summary>What is to be done at start (not by shortcut) for the setup.</summary>
public enum StartupStep
{
    /// <summary><c>--uninstall</c>: offer to uninstall as under Windows → Apps.</summary>
    Uninstall,
    /// <summary><c>--after-setup "&lt;oldExe&gt;" &lt;pid&gt;</c>: report success, clean up the old file.</summary>
    AfterSetup,
    /// <summary>Nothing (update file, set-up copy without an Apps entry, set-up launcher of the same age or newer).</summary>
    None,
    /// <summary>Set-up copy: keep version and size in the Apps entry current (after an update).</summary>
    RefreshRegistration,
    /// <summary>This file is newer than the set-up launcher.</summary>
    OfferNewerCopy,
    /// <summary>Dialog "wieder einrichten": Apps entry present, EXE missing.</summary>
    OfferSetupAgain,
    /// <summary>First start: welcome.</summary>
    Welcome,
    /// <summary>Dialog "einrichten".</summary>
    OfferSetup,
    /// <summary>After three times "Nicht jetzt": only the notice.</summary>
    ShowHint,
}

/// <summary>What the start knows about itself (arguments without program path).</summary>
public sealed record StartupFacts(
    IReadOnlyList<string> Args,
    bool IsUpdateFile,
    bool IsInstalledCopy,
    bool IsRegistered,
    bool InstalledExists,
    Version? InstalledVersion,
    Version Current,
    int Declines,
    bool ShouldAsk);

/// <summary>Decision with the values the step needs.</summary>
public sealed record StartupDecision(StartupStep Step, string? OldExe = null, string? OldPid = null, Version? Installed = null);

/// <summary>
/// Decision tree at start as a pure function
/// <see cref="Decide"/> and its execution. Does not run with <c>--launch</c>.
/// </summary>
public sealed class StartupCoordinator(LauncherContext ctx, SetupService setup, UninstallLauncherService uninstall, Func<Task> showWelcomeAsync)
{
    /// <summary>
    /// Order: <c>--uninstall</c> → <c>--after-setup</c> → update file → set-up copy → set-up
    /// EXE present (older) → Apps entry without EXE ("wieder") → first start / setup / notice.
    /// </summary>
    public static StartupDecision Decide(StartupFacts f)
    {
        var args = f.Args.ToList();
        if (StartArguments.ArgAfter(args, LauncherSetup.UninstallArgument, 0) != null)
            return new StartupDecision(StartupStep.Uninstall);

        string? oldExe = StartArguments.ArgAfter(args, LauncherSetup.AfterSetupArgument);
        if (oldExe != null)
            return new StartupDecision(StartupStep.AfterSetup, oldExe, StartArguments.ArgAfter(args, LauncherSetup.AfterSetupArgument, 2));

        // The update file runs only briefly while updating, it is never set up
        if (f.IsUpdateFile) return new StartupDecision(StartupStep.None);

        if (f.IsInstalledCopy)
            return new StartupDecision(f.IsRegistered ? StartupStep.RefreshRegistration : StartupStep.None);

        if (f.InstalledExists)
            return f.InstalledVersion != null && f.Current > f.InstalledVersion
                ? new StartupDecision(StartupStep.OfferNewerCopy, Installed: f.InstalledVersion)
                : new StartupDecision(StartupStep.None);

        if (f.IsRegistered) return new StartupDecision(StartupStep.OfferSetupAgain);

        if (f.Declines == 0) return new StartupDecision(StartupStep.Welcome);
        return new StartupDecision(f.ShouldAsk ? StartupStep.OfferSetup : StartupStep.ShowHint);
    }

    /// <summary>Facts from disk and registry (in the background).</summary>
    public StartupFacts Gather(IReadOnlyList<string> args)
    {
        var s = ctx.Core.Setup;
        return new StartupFacts(args, s.SamePath(s.CurrentExe, ctx.Core.Update.UpdatePath), s.IsInstalledCopy, s.IsRegistered,
                                s.InstalledExists, s.InstalledVersion, ctx.Core.Update.Current, s.Declines, s.ShouldAsk);
    }

    /// <summary>Steps that never show a dialog or welcome.</summary>
    public static bool ShowsNothing(StartupStep step) =>
        step is StartupStep.None or StartupStep.RefreshRegistration or StartupStep.AfterSetup or StartupStep.ShowHint;

    /// <summary>
    /// At start: report completion after setup, offer to uninstall or ask whether to set up.
    /// <paramref name="withoutDialog"/> reports that the chosen step shows no dialog (a remembered second
    /// start then does not have to wait).
    /// </summary>
    public async Task RunAsync(IReadOnlyList<string> args, Action? withoutDialog = null)
    {
        try
        {
            var facts = await Task.Run(() => Gather(args));
            var d = Decide(facts);
            if (ShowsNothing(d.Step)) withoutDialog?.Invoke();
            switch (d.Step)
            {
                case StartupStep.Uninstall: await uninstall.UninstallAsync(); break;
                case StartupStep.AfterSetup: await setup.AfterSetupAsync(d.OldExe!, d.OldPid); break;
                case StartupStep.RefreshRegistration: await Task.Run(ctx.Core.Setup.WriteUninstallEntry); break;
                case StartupStep.OfferNewerCopy: await setup.OfferNewerCopyAsync(d.Installed!); break;
                case StartupStep.OfferSetupAgain: await setup.OfferSetupAsync(again: true); break;
                case StartupStep.Welcome: await showWelcomeAsync(); break;
                case StartupStep.OfferSetup: await setup.OfferSetupAsync(again: false); break;
                case StartupStep.ShowHint: setup.SetupHintVisible = true; break;
            }
        }
        catch (Exception ex)
        {
            ctx.Dialogs.Close(0);
            ctx.Status.ShowError(Strings.Setup_Failed, ex);
        }
    }
}

using AmongGooseInstaller.App.Services;
using AmongGooseInstaller.App.ViewModels;
using AmongGooseInstaller.Core.Launcher;
using AmongGooseInstaller.Tests.Core;

namespace AmongGooseInstaller.Tests.Flows;

/// <summary>
/// Start flow, set up, D6 "neuere Kopie", completion after setting up and uninstalling the launcher –
/// all in the test folder, registry only faked.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public class StartupSetupTests
{
    private static readonly Version Installed = new(1, 3, 0);

    // ── D6 "Eingerichteten Launcher aktualisieren?" ───────────────────────

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Newer_Copy_Not_Now_Hands_Over_Only_Without_The_Instance(bool ownsInstance) => UiThread.RunAsync(async () =>
    {
        using var mutex = ownsInstance ? new Mutex() : null;
        using var flow = new Flow(mutex: mutex);
        Assert.Equal(ownsInstance, flow.Main.InstanceService.OwnsInstance);

        var offer = flow.Main.Setup.OfferNewerCopyAsync(Installed);
        await Flow.Until(() => flow.Main.Dialogs.IsOpen, "D6");
        var dialog = flow.Main.Dialogs.Current!;
        Assert.Equal("Eingerichteten Among Goose Mod Launcher aktualisieren?", dialog.Title);
        Assert.Null(dialog.Warn);   // set-up launcher is not running
        dialog.CancelButtonCommand.Execute(null);
        await offer;

        // Without the mutex this launcher is the second copy: hand over to the running one and exit
        Assert.Equal(ownsInstance ? 0 : 1, flow.Ui.ShutDown);
        Assert.Empty(flow.Test.SelfReplace.Started);
        Assert.False(flow.Ctx.IsBusy);
    });

    [Fact]
    public Task Newer_Copy_Pushed_Aside_By_An_Error_Decides_Nothing() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        var offer = flow.Main.Setup.OfferNewerCopyAsync(Installed);
        await Flow.Until(() => flow.Main.Dialogs.IsOpen, "D6");
        _ = flow.Main.Dialogs.ShowAsync(new DialogRequest { Title = "Fehler", Badge = DialogIcon.Warn, PrimaryText = "OK" });
        await offer;

        Assert.Equal(0, flow.Ui.ShutDown);
        Assert.Empty(flow.Test.SelfReplace.Started);
    });

    [Fact]
    public Task Newer_Copy_Update_Closes_The_Running_One_And_Applies_Itself() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        flow.Test.SelfReplace.Running.Add(77);
        var setup = flow.Test.Core.Setup;

        var offer = flow.Main.Setup.OfferNewerCopyAsync(Installed);
        await Flow.Until(() => flow.Main.Dialogs.IsOpen, "D6");
        Assert.Equal("Der eingerichtete Launcher ist gerade geöffnet und wird dafür geschlossen.", flow.Main.Dialogs.Current!.Warn);
        flow.Main.Dialogs.Current.PrimaryCommand.Execute(null);
        await offer;

        Assert.Equal([77], flow.Test.SelfReplace.CloseRequests);
        Assert.Equal("Der eingerichtete Launcher wird aktualisiert.\nEr startet gleich neu …", flow.StatusText);
        Assert.Equal($"{setup.CurrentExe}|{LauncherUpdate.ApplyArgument} \"{setup.InstalledExe}\" 4242|{Path.GetDirectoryName(setup.CurrentExe)}",
                     Assert.Single(flow.Test.SelfReplace.Started));
        Assert.Equal(1, flow.Ui.ShutDown);
    });

    [Fact]
    public Task Newer_Copy_Update_Stops_When_The_Running_One_Does_Not_Close() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        flow.Test.SelfReplace.Running.Add(77);
        flow.Test.SelfReplace.CloseSucceeds = false;

        var offer = flow.Main.Setup.OfferNewerCopyAsync(Installed);
        await Flow.Until(() => flow.Main.Dialogs.IsOpen, "D6");
        flow.Main.Dialogs.Current!.PrimaryCommand.Execute(null);
        await offer;

        Assert.Equal(StatusKind.Error, flow.Status.Kind);
        Assert.Equal("Der eingerichtete Launcher ließ sich nicht schließen.\nSchließe ihn selbst und starte diese Datei noch einmal.", flow.StatusText);
        Assert.False(flow.Ctx.IsBusy);
        Assert.Empty(flow.Test.SelfReplace.Started);
        Assert.Equal(0, flow.Ui.ShutDown);
    });

    [Fact]
    public Task Newer_Copy_Update_While_Busy_Counts_As_Not_Now() => UiThread.RunAsync(async () =>
    {
        using var mutex = new Mutex();
        using var flow = new Flow(mutex: mutex);
        var offer = flow.Main.Setup.OfferNewerCopyAsync(Installed);
        await Flow.Until(() => flow.Main.Dialogs.IsOpen, "D6");
        flow.Ctx.Busy.Set(true);
        flow.Main.Dialogs.Current!.PrimaryCommand.Execute(null);
        await offer;

        Assert.Empty(flow.Test.SelfReplace.CloseRequests);
        Assert.Empty(flow.Test.SelfReplace.Started);
        Assert.Equal(0, flow.Ui.ShutDown);
    });

    // ── After setting up ──────────────────────────────────────────────────

    [Theory]
    [InlineData("same", "")]
    [InlineData("different", "\nDie heruntergeladene Datei brauchst du nicht mehr und kannst sie löschen.")]
    [InlineData("missing", "")]
    public Task After_Setup_Mentions_The_Old_File_Only_When_It_Stays(string old, string extra) => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        var setup = flow.Test.Core.Setup;
        Directory.CreateDirectory(setup.InstallDir);
        File.WriteAllText(setup.InstalledExe, "launcher");
        string oldExe = Path.Combine(flow.Test.Paths.DownloadsDirectory!, "AmongUsModInstaller.exe");
        if (old != "missing") File.WriteAllText(oldExe, old == "same" ? "launcher" : "older");
        flow.Main.Setup.SetupHintVisible = true;

        await flow.Main.Setup.AfterSetupAsync(oldExe, "1234");

        Assert.False(flow.Main.Setup.SetupHintVisible);
        Assert.Equal(StatusKind.Success, flow.Status.Kind);
        Assert.Equal($"Der Launcher ist eingerichtet.\nDu findest ihn im Startmenü unter „{LauncherSetup.AppName}“.{extra}", flow.StatusText);
        Assert.Equal(old == "different", File.Exists(oldExe));
        Assert.Equal(old == "different", flow.Status.HasDetails);
    });

    // ── Uninstall launcher ────────────────────────────────────────────────

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Uninstall_Launcher_Removes_Links_Entry_And_Folder_And_Optionally_The_Mods(bool withMods) => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        flow.SteamWithOriginal();
        string modExe = flow.InstalledMod(Flow.ModFolder, Flow.Gmia140);
        var setup = flow.Test.Core.Setup;
        setup.Install(setup.CurrentExe, desktopLink: true);
        Assert.True(flow.Test.Registration.IsRegistered);
        Assert.True(setup.HasDesktopLink);

        var run = flow.Main.UninstallLauncher.UninstallAsync();
        await Flow.Until(() => flow.Main.Dialogs.IsOpen, "D8");
        var dialog = flow.Main.Dialogs.Current!;
        Assert.True(dialog.HasCheck);
        dialog.IsChecked = withMods;
        dialog.PrimaryCommand.Execute(null);
        await run;

        Assert.False(flow.Test.Registration.IsRegistered);
        Assert.False(setup.HasDesktopLink);
        Assert.Empty(Directory.GetFiles(flow.Test.Paths.StartMenuDirectory, "*.lnk"));
        // The folder at the fixed location is deleted by the copy in the TEMP folder after this launcher is closed
        string started = Assert.Single(flow.Test.SelfReplace.Started);
        Assert.StartsWith(Path.Combine(flow.Test.Paths.TempDirectory, "AmongUsModLauncher-cleanup-"), started, StringComparison.Ordinal);
        Assert.Contains($"|{LauncherSetup.CleanupArgument} \"{setup.InstallDir}\" 4242|", started, StringComparison.Ordinal);
        Assert.Equal(withMods ? "Der Launcher ist deinstalliert.\nDie Mods sind ebenfalls entfernt." : "Der Launcher ist deinstalliert.\nDie Mods bleiben installiert.",
                     flow.StatusText);
        Assert.Equal(!withMods, File.Exists(modExe));
        Assert.Equal(!withMods, flow.Test.Core.State.Get(Flow.ModFolder) != null);
        Assert.Contains(UninstallLauncherService.ShutdownDelay, flow.Ui.Delays);
        Assert.Equal(1, flow.Ui.ShutDown);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Uninstall_Launcher_Is_Blocked_While_The_Game_Runs(bool fromSettings) => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        flow.Test.Game.Running = true;

        var run = flow.Main.UninstallLauncher.UninstallAsync(fromSettings);
        await Flow.Until(() => flow.Main.Dialogs.IsOpen, "D7");
        Assert.Equal("Erst Among Us schließen", flow.Main.Dialogs.Current!.Title);
        flow.Main.Dialogs.Current.PrimaryCommand.Execute(null);
        await run;

        // From Windows → Apps "Verstanden" closes the window, from the settings it does not
        Assert.Equal(fromSettings ? 0 : 1, flow.Ui.Closed);
        Assert.Empty(flow.Test.SelfReplace.Started);
    });

    // ── Start flow ────────────────────────────────────────────────────────

    private static async Task<(int WithoutDialog, Task Run)> Start(Flow flow, params string[] args)
    {
        int withoutDialog = 0;
        var run = flow.Main.Startup.RunAsync(args, () => withoutDialog++);
        await Flow.Until(() => run.IsCompleted || flow.Main.IsOverlayOpen, "Start shows something or is done");
        return (withoutDialog, run);
    }

    [Fact]
    public Task Startup_Uninstall_Argument_Offers_Uninstalling_And_Cancel_Closes() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        var (withoutDialog, run) = await Start(flow, LauncherSetup.UninstallArgument);
        Assert.Equal(0, withoutDialog);
        Assert.EndsWith("deinstallieren?", flow.Main.Dialogs.Current!.Title, StringComparison.Ordinal);
        flow.Main.Dialogs.Current.CancelButtonCommand.Execute(null);
        await run;
        Assert.Equal(1, flow.Ui.Closed);
    });

    [Fact]
    public Task Startup_After_Setup_Reports_Without_A_Dialog() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        var (withoutDialog, run) = await Start(flow, LauncherSetup.AfterSetupArgument, Path.Combine(flow.Test.Root, "weg.exe"), "1");
        await run;
        Assert.Equal(1, withoutDialog);
        Assert.Equal($"Der Launcher ist eingerichtet.\nDu findest ihn im Startmenü unter „{LauncherSetup.AppName}“.", flow.StatusText);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Startup_Installed_Copy_Refreshes_Only_An_Existing_Apps_Entry(bool registered) => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        var setup = flow.Test.Core.Setup;
        flow.Test.Paths.ExecutablePath = setup.InstalledExe;
        if (registered) setup.WriteUninstallEntry();
        int before = flow.Test.Registration.Writes;

        var (withoutDialog, run) = await Start(flow);
        await run;

        Assert.Equal(1, withoutDialog);
        Assert.Equal(registered ? before + 1 : before, flow.Test.Registration.Writes);
        Assert.False(flow.Main.IsOverlayOpen);
    });

    [Fact]
    public Task Startup_Error_Says_The_Launcher_Could_Not_Be_Set_Up() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        var setup = flow.Test.Core.Setup;
        flow.Test.Paths.ExecutablePath = setup.InstalledExe;
        setup.WriteUninstallEntry();
        flow.Test.Registration.FailWrite = true;

        var (_, run) = await Start(flow);
        await run;

        Assert.Equal(StatusKind.Error, flow.Status.Kind);
        Assert.Equal("Der Launcher konnte nicht eingerichtet werden.", flow.Status.Lines[0].Text);
        Assert.False(flow.Main.Dialogs.IsOpen);
    });

    [Fact]
    public Task Startup_Apps_Entry_Without_The_Launcher_Offers_Setup_Again() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        flow.Test.Core.Setup.WriteUninstallEntry();
        var (withoutDialog, run) = await Start(flow);
        Assert.Equal(0, withoutDialog);
        Assert.Equal($"{LauncherSetup.AppName} wieder einrichten?", flow.Main.Dialogs.Current!.Title);
        flow.Main.Dialogs.Current.CancelButtonCommand.Execute(null);
        await run;
        Assert.Equal(0, flow.Test.Core.Setup.Declines);   // "again" never counts as a decline
    });

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public Task Startup_First_Start_Welcome_Then_Dialog_Then_Hint(int declines) => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        for (int i = 0; i < declines; i++) flow.Test.Core.Setup.Decline();

        var (withoutDialog, run) = await Start(flow);
        switch (declines)
        {
            case 0:
                Assert.True(flow.Main.Welcome.IsOpen);
                flow.Main.Welcome.EscapeCommand.Execute(null);
                break;
            case 1:
                Assert.Equal($"{LauncherSetup.AppName} einrichten?", flow.Main.Dialogs.Current!.Title);
                flow.Main.Dialogs.Current.CancelButtonCommand.Execute(null);
                break;
        }
        await run;

        Assert.Equal(declines == 3 ? 1 : 0, withoutDialog);
        Assert.Equal(declines == 3, flow.Main.Setup.SetupHintVisible);
        Assert.Equal(declines == 3 ? 3 : declines + 1, flow.Test.Core.Setup.Declines);
    });

    // ── Remembered second start only after the start flow ─────────────────

    [Fact]
    public Task Second_Start_Before_Loading_Finds_The_Welcome_Open() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        flow.Main.HandleCommand(SingleInstance.LaunchPrefix + "TOR");
        var messages = Record(flow);

        await flow.Main.InitializeAsync();

        Assert.True(flow.Main.Welcome.IsOpen);
        // "Keine Verbindung" from the parallel loading can overwrite the message afterwards: record all messages
        Assert.Contains("TOR wurde nicht gestartet.\nSchließe zuerst den offenen Dialog und starte die Mod dann hier.", messages);
        Assert.Contains("Zweiter Start über das Symbol von TOR", flow.ReadLog(), StringComparison.Ordinal);
        flow.Main.Welcome.EscapeCommand.Execute(null);
    });

    [Fact]
    public Task Second_Start_Before_Loading_Finds_The_Setup_Dialog_Open() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        flow.Test.Core.Setup.Decline();
        flow.Main.HandleCommand(SingleInstance.UninstallCommand);
        var messages = Record(flow);

        await flow.Main.InitializeAsync();

        Assert.Equal($"{LauncherSetup.AppName} einrichten?", flow.Main.Dialogs.Current!.Title);
        Assert.Contains("Das Deinstallieren wurde nicht gestartet.\nSchließe zuerst den offenen Dialog und versuche es dann noch einmal.", messages);
        flow.Main.Dialogs.Close(0);
    });

    [Fact]
    public Task Second_Start_Before_Loading_Runs_When_The_Startup_Shows_Nothing() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        for (int i = 0; i < 3; i++) flow.Test.Core.Setup.Decline();   // only the hint is left
        flow.Main.HandleCommand(SingleInstance.LaunchPrefix + "TOR");
        // "Keine Verbindung" from loading can overwrite the message afterwards: record all messages
        var messages = Record(flow);

        await flow.Main.InitializeAsync();

        Assert.False(flow.Main.IsOverlayOpen);
        await Flow.Until(() => messages.Any(m => m.StartsWith("TOR ist nicht installiert.", StringComparison.Ordinal)), "Start via shortcut attempted");
        Assert.DoesNotContain(messages, m => m.StartsWith("TOR wurde nicht gestartet.", StringComparison.Ordinal));
    });

    /// <summary>Records every status message so that a later message does not hide the checked one.</summary>
    private static List<string> Record(Flow flow)
    {
        var messages = new List<string>();
        flow.Status.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(StatusViewModel.Message)) messages.Add(flow.StatusText); };
        return messages;
    }

    // ── Loading without a server ──────────────────────────────────────────

    [Fact]
    public Task Initialize_Without_Server_Still_Lists_An_Installed_Mod() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        for (int i = 0; i < 3; i++) flow.Test.Core.Setup.Decline();
        flow.SteamWithOriginal();
        flow.InstalledMod(Flow.ModFolder, Flow.Gmia140);

        await flow.Main.InitializeAsync();
        await Flow.Until(() => flow.Status.Message.StartsWith("Keine Verbindung", StringComparison.Ordinal), "Message without server");

        var row = Assert.Single(flow.Main.Play.Rows, r => !r.IsOriginal);
        Assert.Equal(Flow.ModFolder, row.Entry.FolderName);
        Assert.True(row.Entry.IsInstalled);
        Assert.False(flow.Main.Play.ShowEmpty);
        Assert.False(flow.Main.Install.InstallEnabled);
    });
}

using System.Security.Cryptography;
using System.Text;
using AmongGooseInstaller.App.Services;
using AmongGooseInstaller.App.ViewModels;
using AmongGooseInstaller.Core.Launcher;
using AmongGooseInstaller.Core.Mods;
using AmongGooseInstaller.Core.Net;
using AmongGooseInstaller.Tests.Core;

namespace AmongGooseInstaller.Tests.Flows;

/// <summary>Flows with test folder and 127.0.0.1: install, start, update, set up, uninstall.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public class FlowTests
{
    private static Func<ReceivedRequest, Reply> Zip(string marker) =>
        r => Flow.IsZip(r) ? Reply.Ok(Flow.ModZip(marker)) : Reply.Error(404, "Not Found");

    // ── Install ───────────────────────────────────────────────────────────

    [Fact]
    public Task Install_First_Mod_Goes_To_The_Chosen_Place_And_Reports_Success() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow(Zip("1"));
        string root = Path.Combine(flow.Test.Root, "Mods Ä");
        int refreshed = 0;
        var service = new InstallService(flow.Ctx, flow.Main.ModList, () => { refreshed++; return Task.CompletedTask; });
        var busySeen = new List<bool>();
        flow.Ctx.Busy.PropertyChanged += (_, _) => busySeen.Add(flow.Ctx.IsBusy);

        var plan = InstallViewModel.ChooseWay(new InstallFacts(Flow.Gmia141, [], false, false, null, root, root, false, false));
        var result = await service.InstallAsync(plan, Flow.Gmia141);

        Assert.Equal(WorkResult.Done, result);
        Assert.Equal("exe 1", File.ReadAllText(Path.Combine(root, Flow.ModFolder, "Among Us.exe")));
        Assert.Equal(StatusKind.Success, flow.Status.Kind);
        Assert.Equal($"{Flow.Gmia141.Name} ist installiert.\nDu kannst die Mod jetzt starten.", flow.StatusText);
        Assert.Equal("Ort: " + Path.Combine(root, Flow.ModFolder), flow.Status.Details);
        Assert.Equal(root, flow.Test.Core.Location.Remembered);   // a self-chosen location is remembered
        Assert.Equal(1, refreshed);
        Assert.Equal([true, false], busySeen.Distinct());
        Assert.False(flow.Ctx.IsBusy);
        Assert.Null(flow.Ctx.Busy.Work);
    });

    private static ModVersion WithSha(ModVersion v, string? sha) => new()
    {
        Name = v.Name, Folder = v.Folder, Drive = v.Drive, Date = v.Date, Sha256 = sha,
    };

    [Fact]
    public Task Install_Checks_The_Checksum_Of_The_Zip_Ignoring_Case() => UiThread.RunAsync(async () =>
    {
        byte[] zip = Flow.ModZip("1");
        string sha = Convert.ToHexString(SHA256.HashData(zip));   // uppercase
        using var flow = new Flow(Zip("1"));
        var service = new InstallService(flow.Ctx, flow.Main.ModList, () => Task.CompletedTask);
        var plan = new InstallPlan(InstallWay.Install, null, Path.Combine(flow.Test.Root, "Mods"), false);

        var result = await service.InstallAsync(plan, WithSha(Flow.Gmia141, sha));

        Assert.Equal(WorkResult.Done, result);
        Assert.True(File.Exists(Path.Combine(flow.Test.Root, "Mods", Flow.ModFolder, "Among Us.exe")));
    });

    [Fact]
    public Task Install_With_A_Wrong_Checksum_Stops_Deletes_The_Zip_And_Names_Both_Sums() => UiThread.RunAsync(async () =>
    {
        string wrong = new('0', 64);
        using var flow = new Flow(Zip("1"));
        var service = new InstallService(flow.Ctx, flow.Main.ModList, () => Task.CompletedTask);
        string root = Path.Combine(flow.Test.Root, "Mods");

        var result = await service.InstallAsync(new InstallPlan(InstallWay.Install, null, root, false), WithSha(Flow.Gmia141, wrong));

        Assert.Equal(WorkResult.Failed, result);
        Assert.Equal(StatusKind.Error, flow.Status.Kind);
        Assert.Contains("Die heruntergeladene Datei ist beschädigt. Bitte noch einmal versuchen.", flow.StatusText, StringComparison.Ordinal);
        Assert.Contains(wrong, flow.Status.Details, StringComparison.Ordinal);
        Assert.Contains(Convert.ToHexStringLower(SHA256.HashData(Flow.ModZip("1"))), flow.Status.Details, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(root, Flow.ModFolder, "Among Us.exe")));
        Assert.Empty(Directory.EnumerateFiles(flow.Test.Root, "*.zip", SearchOption.AllDirectories));   // the damaged ZIP is gone
    });

    [Fact]
    public Task Install_Without_A_Checksum_Does_Not_Check() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow(Zip("1"));
        var service = new InstallService(flow.Ctx, flow.Main.ModList, () => Task.CompletedTask);
        var plan = new InstallPlan(InstallWay.Install, null, Path.Combine(flow.Test.Root, "Mods"), false);

        Assert.Equal(WorkResult.Done, await service.InstallAsync(plan, WithSha(Flow.Gmia141, null)));
    });

    [Fact]
    public Task Install_Failure_Shows_Plain_Text_And_Unlocks() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow(_ => Reply.Error(500, "Server Error"));
        var service = new InstallService(flow.Ctx, flow.Main.ModList, () => Task.CompletedTask);
        var plan = new InstallPlan(InstallWay.Install, null, Path.Combine(flow.Test.Root, "Mods"), false);

        var result = await service.InstallAsync(plan, Flow.Gmia141);

        Assert.Equal(WorkResult.Failed, result);
        Assert.Equal(StatusKind.Error, flow.Status.Kind);
        Assert.Equal($"{Flow.Gmia141.Name} konnte nicht installiert werden.", flow.Status.Lines[0].Text);
        Assert.True(flow.Status.HasDetails);
        Assert.False(flow.Ctx.IsBusy);
        string dir = Path.Combine(flow.Test.Root, "Mods", Flow.ModFolder);
        // No half mod. The empty folder stays after a network error (ModInstaller only cleans up on cancel)
        Assert.False(File.Exists(Path.Combine(dir, "Among Us.exe")));
        Assert.Null(flow.Test.Core.State.Get(Flow.ModFolder));
    });

    [Fact]
    public Task Install_Cancel_From_The_Status_Bar_Stops_Before_The_Point_Of_No_Return() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow(_ => new Reply { Chunks = LocalHttpServer.Split(Flow.ModZip("1"), 3), HangAfter = 1 });
        var service = new InstallService(flow.Ctx, flow.Main.ModList, () => Task.CompletedTask);
        string root = Path.Combine(flow.Test.Root, "Mods");

        var run = service.InstallAsync(new InstallPlan(InstallWay.Install, null, root, false), Flow.Gmia141);
        await Flow.Until(() => flow.Status.CanCancel, "Cancel offered");
        flow.Status.CancelCommand.Execute(null);   // calls MainViewModel.CancelWork

        Assert.Equal(WorkResult.Cancelled, await run);
        Assert.Equal("Installation abgebrochen.\nAn deinen Mods hat sich nichts geändert.", flow.StatusText);
        Assert.False(flow.Ctx.IsBusy);
        Assert.False(Directory.Exists(Path.Combine(root, Flow.ModFolder)));
    });

    // ── Start ─────────────────────────────────────────────────────────────

    [Fact]
    public Task Launch_Of_A_Missing_Mod_Or_While_The_Game_Runs_Says_What_To_Do() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        flow.SteamWithOriginal();

        await flow.Main.Launch.LaunchAsync("Fehlt", "Fehlt");
        Assert.Equal("Fehlt ist nicht installiert.\nInstalliere die Mod im Reiter „Installieren“.", flow.StatusText);

        flow.InstalledMod("Alt", Flow.Gmia140);
        flow.Test.Game.Running = true;
        await flow.Main.Launch.LaunchAsync("Alt", "Alt");
        Assert.Equal("Among Us läuft bereits.\nBeende das Spiel und starte dann noch einmal.", flow.StatusText);
        Assert.False(flow.Ctx.IsBusy);
        Assert.Empty(flow.Test.Game.Started);
    });

    [Fact]
    public Task Launch_Starts_The_Mod_Minimizes_Stays_Locked_And_Comes_Back_When_The_Game_Ends() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        flow.SteamWithOriginal();
        string exe = flow.InstalledMod("Alt", Flow.Gmia140);
        flow.Test.Game.AllowStart = true;

        await flow.Main.Launch.LaunchAsync("Alt", "Alt 1.4.0");

        Assert.Equal([exe], flow.Test.Game.Started);
        Assert.Equal(1, flow.Ui.Minimized);
        Assert.True(flow.Ctx.IsBusy);   // no double start while the game is running
        Assert.Equal(StatusKind.Success, flow.Status.Kind);
        Assert.StartsWith("Alt 1.4.0 wird gestartet.\n", flow.StatusText, StringComparison.Ordinal);
        Assert.EndsWith("Der Launcher wartet unten in der Taskleiste und kommt zurück, sobald das Spiel beendet ist.", flow.StatusText, StringComparison.Ordinal);

        flow.Test.Game.Exit();
        await Flow.Until(() => !flow.Ctx.IsBusy, "Game end handled");
        await Flow.Until(() => flow.Ui.Fronted == 1, "Window to the front");
        Assert.StartsWith("Alt 1.4.0 wurde beendet.\n", flow.StatusText, StringComparison.Ordinal);
        Assert.Contains(ProfileSessionService.ExitSettle, flow.Ui.Delays);
    });

    [Fact]
    public Task Launch_The_Original_Goes_Through_Steam() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        flow.SteamWithOriginal();
        flow.Test.Game.Running = false;

        await flow.Main.Launch.LaunchAsync(null, GameLaunchService.OriginalName);

        Assert.Contains(GameLaunchService.RunOriginalUri, flow.Test.Shell.Opened);
        Assert.Empty(flow.Test.Game.Started);
        // The game never gets going: after the waiting time it counts as ended
        await Flow.Until(() => !flow.Ctx.IsBusy, "End detected");
        Assert.Equal(GameLaunchService.SteamGameWaitSeconds, flow.Ui.Delays.Count(d => d == GameLaunchService.SteamGamePoll));
    });

    [Fact]
    public Task Launch_Without_Steam_Fails_Plainly_And_Unlocks() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        flow.SteamWithOriginal(ready: false);
        File.Delete(Path.Combine(flow.Test.Steam.InstallPath!, "steam.exe"));
        flow.InstalledMod("Alt", Flow.Gmia140);
        flow.Test.Game.AllowStart = true;

        await flow.Main.Launch.LaunchAsync("Alt", "Alt");

        Assert.Equal("Alt konnte nicht gestartet werden.", flow.Status.Lines[0].Text);
        Assert.False(flow.Ctx.IsBusy);
        Assert.Empty(flow.Test.Game.Started);
        Assert.Equal(SteamChipKind.NotRunning, flow.Main.Header.SteamChipKind);
    });

    [Fact]
    public Task Launch_Waiting_For_Steam_Can_Be_Cancelled() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        flow.SteamWithOriginal(ready: false);
        flow.InstalledMod("Alt", Flow.Gmia140);
        flow.Test.Game.AllowStart = true;

        var run = flow.Main.Launch.LaunchAsync("Alt", "Alt");
        await Flow.Until(() => flow.Status.CanCancel, "Waiting for Steam");
        Assert.Equal("Steam startet …", flow.Main.Header.SteamChipText);
        Assert.StartsWith("Steam wird gestartet …\nAlt startet, sobald Steam bereit ist (", flow.StatusText, StringComparison.Ordinal);
        Assert.NotEmpty(flow.Test.Steam.Started);

        flow.Main.CancelWork();
        await run;
        Assert.Equal("Start abgebrochen.", flow.StatusText);
        Assert.False(flow.Ctx.IsBusy);
        Assert.Empty(flow.Test.Game.Started);
        Assert.Equal("Steam nicht gestartet", flow.Main.Header.SteamChipText);
    });

    // ── Update, set up, uninstall ─────────────────────────────────────────

    [Fact]
    public Task Update_Downloads_Checks_And_Restarts_Through_The_New_File() => UiThread.RunAsync(async () =>
    {
        byte[] exe = Encoding.ASCII.GetBytes("neuer Launcher");
        string hash = Convert.ToHexStringLower(SHA256.HashData(exe));
        using var flow = new Flow(r => Flow.IsFeed(r, FeedSource.OwnLauncherJson)
            ? Reply.Ok(Encoding.UTF8.GetBytes($"{{\"version\":\"2.1.0\",\"file\":\"Neu.exe\",\"sha256\":\"{hash}\",\"notes\":\"Schneller\",\"drive\":\"{Flow.UpdateExeId}\"}}"), "application/octet-stream")
            : Flow.IsFile(r, Flow.UpdateExeId) ? Reply.Ok(exe) : Reply.Error(404, "Not Found"));

        var manifest = await flow.Main.UpdateService.CheckAsync();
        Assert.NotNull(manifest);
        flow.Main.UpdateBanner.Show(manifest);
        Assert.Equal("Neue Launcher-Version 2.1.0 verfügbar", flow.Main.UpdateBanner.Title);
        Assert.Equal("Du hast 2.0.0", flow.Main.UpdateBanner.Sub);

        await flow.Main.UpdateBanner.NowCommand.ExecuteAsync(null);

        Assert.Equal("Launcher 2.1.0 ist installiert.\nDer Launcher startet jetzt neu …", flow.StatusText);
        Assert.Equal(exe, File.ReadAllBytes(flow.Test.Core.Update.UpdatePath));
        Assert.Single(flow.Test.SelfReplace.Started);
        Assert.StartsWith(flow.Test.Core.Update.UpdatePath + "|--apply-update", flow.Test.SelfReplace.Started[0], StringComparison.Ordinal);
        Assert.Equal(1, flow.Ui.ShutDown);
    });

    [Fact]
    public Task Update_With_A_Wrong_Checksum_Keeps_The_Launcher() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow(r => Reply.Ok(Encoding.ASCII.GetBytes("kaputt")));
        var manifest = new LauncherManifest { Version = "2.1.0", File = "Neu.exe", Sha256 = new string('0', 64), Drive = Flow.UpdateExeId };

        await flow.Main.UpdateService.UpdateNowAsync(manifest);

        Assert.Equal("Das Update konnte nicht geladen werden. Dein Launcher bleibt, wie er ist.", flow.Status.Lines[0].Text);
        Assert.Empty(flow.Test.SelfReplace.Started);
        Assert.Equal(0, flow.Ui.ShutDown);
        Assert.False(flow.Ctx.IsBusy);
    });

    [Fact]
    public Task Update_Check_Without_Server_Shows_No_Banner() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        Assert.Null(await flow.Main.UpdateService.CheckAsync());
        Assert.False(flow.Main.UpdateBanner.IsVisible);
    });

    [Theory]
    [InlineData(403, "Antwort 403")]
    [InlineData(429, "Antwort 429")]
    public Task Update_Check_That_The_Feed_Refuses_Writes_The_Reason_To_The_Log(int code, string reason) => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow(_ => Reply.Error(code, "Refused"));

        Assert.Null(await flow.Main.UpdateService.CheckAsync());

        string log = flow.ReadLog();
        Assert.Contains("Die Prüfung auf ein Launcher-Update ist gescheitert: FeedRefusedException", log, StringComparison.Ordinal);
        Assert.Contains(reason, log, StringComparison.Ordinal);
        Assert.False(flow.Main.UpdateBanner.IsVisible);
    });

    [Fact]
    public Task Setup_Installs_The_Launcher_And_Restarts_From_There() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        var setup = flow.Test.Core.Setup;

        await flow.Main.Setup.RunSetupAsync(desktopLink: false);

        Assert.True(File.Exists(setup.InstalledExe));
        Assert.True(flow.Test.Registration.IsRegistered);
        Assert.Equal($"{setup.InstalledExe}|--after-setup \"{flow.Test.Paths.ExecutablePath}\" 4242|{setup.InstallDir}", Assert.Single(flow.Test.SelfReplace.Started));
        Assert.Equal(1, flow.Ui.ShutDown);
    });

    [Fact]
    public Task Setup_Dialog_Not_Now_Counts_As_A_Decline() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        var offer = flow.Main.Setup.OfferSetupAsync(again: false);
        Assert.Equal($"{LauncherSetup.AppName} einrichten?", flow.Main.Dialogs.Current!.Title);
        flow.Main.Dialogs.Close(0);
        await offer;

        Assert.Equal(1, flow.Test.Core.Setup.Declines);
        Assert.Empty(flow.Test.SelfReplace.Started);
    });

    [Fact]
    public Task Uninstall_Mod_Asks_Removes_And_Reports() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        flow.SteamWithOriginal();
        flow.InstalledMod(Flow.ModFolder, Flow.Gmia140);
        var entries = await flow.Main.ModList.BuildAsync([], true, null);
        var mod = entries.Single(e => !e.IsOriginal);

        var run = flow.Main.UninstallService.UninstallAsync(mod);
        await Flow.Until(() => flow.Main.Dialogs.IsOpen, "Question");
        Assert.Equal($"{mod.DisplayName} deinstallieren?", flow.Main.Dialogs.Current!.Title);
        flow.Main.Dialogs.Current.PrimaryCommand.Execute(null);
        await run;

        Assert.False(Directory.Exists(Path.Combine(flow.Test.Root, "Mods", Flow.ModFolder)));
        Assert.Equal($"{mod.DisplayName} ist entfernt.\nDu kannst die Mod jederzeit im Reiter Installieren wieder installieren.", flow.StatusText);
        Assert.False(flow.Ctx.IsBusy);
    });

    [Fact]
    public Task Uninstall_Mod_Cancelled_Leaves_Everything() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        flow.SteamWithOriginal();
        string exe = flow.InstalledMod(Flow.ModFolder, Flow.Gmia140);
        var mod = (await flow.Main.ModList.BuildAsync([], true, null)).Single(e => !e.IsOriginal);

        var run = flow.Main.UninstallService.UninstallAsync(mod);
        await Flow.Until(() => flow.Main.Dialogs.IsOpen, "Question");
        Assert.True(flow.Main.HandleEscape());
        await run;

        Assert.True(File.Exists(exe));
        Assert.False(flow.Ctx.IsBusy);
    });

    [Fact]
    public Task Reinstall_From_The_Menu_Asks_And_Replaces_The_Files() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow(Zip("2"));
        string original = flow.SteamWithOriginal();
        string common = Path.GetDirectoryName(Path.GetDirectoryName(original))!;
        flow.InstalledMod(Flow.ModFolder, Flow.Gmia141, root: common);
        var mod = (await flow.Main.ModList.BuildAsync([Flow.Gmia141], true, original)).Single(e => !e.IsOriginal);
        Assert.Same(Flow.Gmia141, InstallService.ReinstallVersion(mod, [Flow.Gmia141]));

        var run = flow.Main.InstallService.ReinstallAsync(mod, [Flow.Gmia141]);
        await Flow.Until(() => flow.Main.Dialogs.IsOpen, "Question D1");
        Assert.Equal($"{mod.DisplayName} neu installieren?", flow.Main.Dialogs.Current!.Title);
        flow.Main.Dialogs.Current.PrimaryCommand.Execute(null);
        await run;

        Assert.Equal("exe 2", File.ReadAllText(Path.Combine(common, Flow.ModFolder, "Among Us.exe")));
        Assert.Equal(StatusKind.Success, flow.Status.Kind);
        Assert.False(flow.Ctx.IsBusy);
    });

    [Fact]
    public Task Repair_Profile_Cancelled_Changes_Nothing() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        flow.SteamWithOriginal();
        flow.InstalledMod(Flow.ModFolder, Flow.Gmia140);
        var mod = (await flow.Main.ModList.BuildAsync([], true, null)).Single(e => !e.IsOriginal);
        flow.Status.Set(StatusKind.Info, 0, "vorher");

        var run = flow.Main.ProfileService.ResetAsync(mod);
        await Flow.Until(() => flow.Main.Dialogs.IsOpen, "Question D2");
        Assert.Equal($"Profil für {mod.DisplayName} reparieren?", flow.Main.Dialogs.Current!.Title);
        flow.Main.HandleEscape();
        await run;

        Assert.Equal("vorher", flow.Status.Message);
        Assert.False(flow.Ctx.IsBusy);
    });
}

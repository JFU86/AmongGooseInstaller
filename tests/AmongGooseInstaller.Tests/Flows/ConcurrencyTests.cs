using System.Text;
using AmongGooseInstaller.App.Services;
using AmongGooseInstaller.App.ViewModels;
using AmongGooseInstaller.Core.Mods;
using AmongGooseInstaller.Core.Profiles;
using AmongGooseInstaller.Tests.Core;

namespace AmongGooseInstaller.Tests.Flows;

/// <summary>
/// What used to run one after another on the UI thread and now runs in the background: profile only one after another, clicks
/// during a recalculation, cancelling and closing in the middle of a profile switch, Steam tick.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public class ConcurrencyTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private static Func<ReceivedRequest, Reply> Server(params ModVersion[] versions) => Flow.Serve(versions);

    /// <summary>An open switch-back that began without a profile: catching up only means deleting pending.json.</summary>
    private static void PendingWithoutProfile(Flow flow) =>
        flow.Test.Core.Profiles.WritePending(new ProfileStore.Pending { HadProfile = false });

    /// <summary>An open switch-back whose backup is missing: every attempt fails with the same message.</summary>
    private static void PendingWithMissingBackup(Flow flow) =>
        flow.Test.Core.Profiles.WritePending(new ProfileStore.Pending { HadProfile = true, NormalHash = "missing" });

    /// <summary>Keeps the profile queue occupied until <paramref name="release"/> is set (call on the UI thread).</summary>
    private static Task Occupy(Flow flow, ManualResetEventSlim release) =>
        flow.Ctx.RunProfileAsync(() => { release.Wait(Wait); });

    // ── Profile only one after another ────────────────────────────────────

    [Fact]
    public Task Launch_From_A_Shortcut_With_An_Open_Switch_Back_Recovers_Inside_The_Launch_Only() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow(args: ["--launch", "Alt"]);
        flow.SteamWithOriginal();
        string exe = flow.InstalledMod("Alt", Flow.Gmia140);
        flow.Test.Game.AllowStart = true;
        PendingWithoutProfile(flow);
        Assert.True(flow.Test.Core.Profiles.HasPending);

        await flow.Main.InitializeAsync();
        // The start sets its lock before the first pause; the switch-back on loading gives it precedence
        Assert.True(flow.Ctx.Busy.LaunchPreparing || flow.Ctx.IsBusy);
        var parallel = flow.Main.Sessions.RecoverAsync();   // like the tick in the middle of the start
        Assert.True(parallel.IsCompleted);

        await Flow.Until(() => flow.Test.Game.Started.Count == 1, "Mod started");
        Assert.Equal([exe], flow.Test.Game.Started);
        Assert.False(flow.Test.Core.Profiles.HasPending);
        Assert.StartsWith("Alt wird gestartet.\n", flow.StatusText, StringComparison.Ordinal);
        Assert.Null(flow.Main.Sessions.ProfileError);
        Assert.False(flow.Main.Dialogs.IsOpen);
        Assert.DoesNotContain("Unerwarteter Fehler", flow.ReadLog(), StringComparison.Ordinal);
    });

    [Fact]
    public Task Recover_Skips_While_A_Previous_Attempt_Runs_And_Reports_Success_Once() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        PendingWithoutProfile(flow);
        using var release = new ManualResetEventSlim();
        try
        {
            var held = Occupy(flow, release);
            var first = flow.Main.Sessions.RecoverAsync();
            Assert.False(first.IsCompleted);   // waits for the profile queue
            var second = flow.Main.Sessions.RecoverAsync();
            Assert.True(second.IsCompleted);   // already running: skipped
            flow.Status.Set(StatusKind.Info, 0, "vorher");

            release.Set();
            await held;
            await first;
        }
        finally { release.Set(); }

        Assert.False(flow.Test.Core.Profiles.HasPending);
        Assert.Equal("Dein Profil ist wieder da.\nDie Änderungen aus dem letzten Spiel sind gespeichert.", flow.StatusText);
    });

    [Fact]
    public Task Recover_Reports_The_Same_Error_Once_And_Stays_Quiet_When_A_Launch_Began() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        PendingWithMissingBackup(flow);

        await flow.Main.Sessions.RecoverAsync();
        Assert.StartsWith("Dein Profil konnte noch nicht zurückgeholt werden.", flow.Status.Lines[0].Text, StringComparison.Ordinal);
        Assert.NotNull(flow.Main.Sessions.ProfileError);

        // The tick every two seconds: the same error does not come again
        flow.Status.Set(StatusKind.Info, 0, "vorher");
        await flow.Main.Sessions.RecoverAsync();
        await flow.Main.Sessions.RecoverAsync();
        Assert.Equal("vorher", flow.StatusText);

        // While the attempt waits for the profile queue, a start begins: it reports itself
        using var release = new ManualResetEventSlim();
        try
        {
            var held = Occupy(flow, release);
            var run = flow.Main.Sessions.RecoverAsync();
            flow.Ctx.Busy.LaunchPreparing = true;
            release.Set();
            await held;
            await run;
        }
        finally
        {
            release.Set();
            flow.Ctx.Busy.LaunchPreparing = false;
        }
        Assert.Equal("vorher", flow.StatusText);
    });

    [Fact]
    public Task Repair_Locks_The_Launcher_Until_The_Profile_Is_Reset() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        flow.SteamWithOriginal();
        flow.InstalledMod(Flow.ModFolder, Flow.Gmia140);
        var mod = (await flow.Main.ModList.BuildAsync([], true, null)).Single(e => !e.IsOriginal);

        var run = flow.Main.ProfileService.ResetAsync(mod);
        await Flow.Until(() => flow.Main.Dialogs.IsOpen, "Question D2");
        using var release = new ManualResetEventSlim();
        try
        {
            var held = Occupy(flow, release);
            flow.Main.Dialogs.Current!.PrimaryCommand.Execute(null);
            await Flow.Until(() => flow.Ctx.IsBusy, "locked");
            Assert.False(run.IsCompleted);
            // Locked: no start, no second repair, no switch-back in between
            await flow.Main.Launch.LaunchAsync(Flow.ModFolder, "GMIA");
            Assert.Empty(flow.Test.Game.Started);
            Assert.True(flow.Main.ProfileService.ResetAsync(mod).IsCompleted);
            Assert.True(flow.Main.Sessions.RecoverAsync().IsCompleted);

            release.Set();
            await held;
            await run;
        }
        finally { release.Set(); }

        Assert.False(flow.Ctx.IsBusy);
        Assert.StartsWith($"Das Profil für {mod.DisplayName} ist zurückgesetzt.", flow.StatusText, StringComparison.Ordinal);
    });

    // ── Cancelling and closing in the middle of the start ─────────────────

    [Fact]
    public Task Cancel_Arriving_While_The_Steam_Chip_Updates_Does_Not_Switch_The_Profile() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        flow.SteamWithOriginal();
        string exe = flow.InstalledMod("Alt", Flow.Gmia140);
        flow.Test.Game.AllowStart = true;
        // "Abbrechen" exactly in the query whether Steam is ready (the waiting itself is already over then)
        flow.Test.Steam.OnReadyAsked = ready => { flow.Ctx.Busy.LaunchCts?.Cancel(); return ready; };

        await flow.Main.Launch.LaunchAsync("Alt", "Alt");

        Assert.Equal("Start abgebrochen.", flow.StatusText);
        Assert.False(flow.Ctx.IsBusy);
        Assert.Empty(flow.Test.Game.Started);
        Assert.False(flow.Test.Core.Profiles.HasPending);

        // The profile did not stay locked: the next start works
        flow.Test.Steam.OnReadyAsked = null;
        await flow.Main.Launch.LaunchAsync("Alt", "Alt");
        Assert.Equal([exe], flow.Test.Game.Started);
    });

    [Fact]
    public Task Close_During_The_Profile_Switch_Switches_Back_Instead_Of_Starting_Then_Closes() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        flow.SteamWithOriginal();
        string exe = flow.InstalledMod("Alt", Flow.Gmia140);
        flow.Test.Game.AllowStart = true;
        using var release = new ManualResetEventSlim();
        int asked = 0;
        Task? held = null;
        // As soon as Steam counts as ready, something else occupies the profile queue: the switch waits behind it
        flow.Test.Steam.OnReadyAsked = ready =>
        {
            if (Interlocked.Increment(ref asked) == 1) flow.Ui.Post(() => held = Occupy(flow, release));
            return ready;
        };
        try
        {
            var launch = flow.Main.Launch.LaunchAsync("Alt", "Alt");
            // Occupied (1), the start holds the close (1), its switch waits in the queue (1)
            await Flow.Until(() => flow.Ctx.CloseHolds == 3, "Switch waits");

            Assert.False(flow.Main.RequestClose());
            Assert.True(flow.Ctx.Busy.LaunchCts!.IsCancellationRequested);
            Assert.Equal("Dein Profil wird gerade gewechselt …\nDanach schließt sich der Launcher.", flow.StatusText);
            Assert.Equal(0, flow.Ui.Closed);

            release.Set();
            await held!;
            await launch;
        }
        finally { release.Set(); }

        Assert.Empty(flow.Test.Game.Started);   // switched, but not started: back immediately
        Assert.False(flow.Ctx.IsBusy);
        Assert.False(flow.Ctx.IsClosingHeld);
        Assert.Equal("Start abgebrochen.", flow.StatusText);
        await Flow.Until(() => flow.Ui.Closed == 1, "closed afterwards");

        // Finish released the profile
        flow.Test.Steam.OnReadyAsked = null;
        await flow.Main.Launch.LaunchAsync("Alt", "Alt");
        Assert.Equal([exe], flow.Test.Game.Started);
    });

    // ── Clicks during a recalculation ─────────────────────────────────────

    [Fact]
    public Task Install_Clicked_While_The_Picked_Place_Is_Checked_Waits_And_Respects_The_Block() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow(Server(Flow.Gmia141));
        string original = flow.SteamWithOriginal();
        flow.Main.Steam.Initialize(flow.Main.Steam.Probe());
        await flow.Main.LoadManifestAsync();
        var install = flow.Main.Install;
        await Flow.Until(() => install.InstallEnabled, "Install unlocked");

        // Folder of the original: locked, but only the check in the background knows that
        flow.Ui.Picks.Enqueue(Path.GetDirectoryName(original));
        var change = install.Location.ChangeCommand.ExecuteAsync(null);
        Assert.True(install.IsRecalculating);
        var click = install.InstallCommand.ExecuteAsync(null);
        await change;
        await click;

        Assert.Equal("Hier liegt dein originales Among Us. Wähle einen anderen Ordner.", install.Location.Message);
        Assert.False(install.InstallEnabled);
        Assert.DoesNotContain(flow.Server!.Requests, Flow.IsZip);
        Assert.Null(flow.Test.Core.State.Get(Flow.ModFolder));
        Assert.False(flow.Ctx.IsBusy);
    });

    [Fact]
    public Task Welcome_Go_While_The_Place_Is_Checked_Waits_And_Stays_Open_When_Blocked() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        string original = flow.SteamWithOriginal();
        flow.Main.Steam.Initialize(flow.Main.Steam.Probe());
        var welcome = flow.Main.Welcome;
        var shown = welcome.ShowAsync();
        await Flow.Until(() => welcome.IsOpen && !welcome.IsChecking, "Welcome open");

        flow.Ui.Picks.Enqueue(Path.GetDirectoryName(original));
        var change = welcome.Location.ChangeCommand.ExecuteAsync(null);
        Assert.True(welcome.IsChecking);
        var go = welcome.GoCommand.ExecuteAsync(null);
        await change;
        await go;

        Assert.True(welcome.Blocked);
        Assert.True(welcome.IsOpen);
        Assert.False(shown.IsCompleted);
        Assert.Empty(flow.Test.SelfReplace.Started);

        welcome.EscapeCommand.Execute(null);
        await shown;
        Assert.Null(flow.Test.Core.Location.Remembered);   // a locked location is never remembered
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Welcome_Esc_While_The_Place_Is_Checked_Keeps_Only_An_Allowed_Place(bool blocked) => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        string original = flow.SteamWithOriginal();
        flow.Main.Steam.Initialize(flow.Main.Steam.Probe());
        string own = Path.Combine(flow.Test.Root, "Eigene Mods");
        Directory.CreateDirectory(own);
        var welcome = flow.Main.Welcome;
        var shown = welcome.ShowAsync();
        await Flow.Until(() => welcome.IsOpen && !welcome.IsChecking, "Welcome open");

        flow.Ui.Picks.Enqueue(blocked ? Path.GetDirectoryName(original) : own);
        var change = welcome.Location.ChangeCommand.ExecuteAsync(null);
        Assert.True(welcome.IsChecking);
        welcome.EscapeCommand.Execute(null);
        await change;
        await shown;

        Assert.Equal(blocked ? null : own, flow.Test.Core.Location.Remembered);
        Assert.Equal(1, flow.Test.Core.Setup.Declines);
    });

    [Fact]
    public Task Settings_Back_To_Steam_During_A_Check_Wins_Over_The_Older_Pick() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        flow.SteamWithOriginal();
        flow.Main.Steam.Initialize(flow.Main.Steam.Probe());
        var settings = flow.Main.Settings;
        await flow.Main.OpenSettingsAsync();
        string own = Path.Combine(flow.Test.Root, "Eigene Mods");
        Directory.CreateDirectory(own);

        flow.Ui.Picks.Enqueue(own);
        var change = settings.Location.ChangeCommand.ExecuteAsync(null);
        settings.Location.BackToDefaultCommand.Execute(null);
        await change;
        await Flow.Until(() => !flow.Main.Install.IsRecalculating, "Install tab updated");

        Assert.Null(flow.Test.Core.Location.Remembered);
        Assert.Null(settings.Location.Message);
    });

    [Fact]
    public Task Folder_Picker_Failure_Shows_The_Crash_Dialog_Instead_Of_Getting_Lost() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        flow.Ui.PickError = new InvalidOperationException("Ordnerwahl kaputt");

        await flow.Main.Install.Location.ChangeCommand.ExecuteAsync(null);

        Assert.Equal("Da ist etwas schiefgelaufen", flow.Main.Dialogs.Current!.Title);
        Assert.Contains("Ordnerwahl kaputt", flow.Main.Dialogs.Current.Details, StringComparison.Ordinal);
    });

    // ── Commands without their own lock ───────────────────────────────────

    [Fact]
    public Task Mod_Row_Install_Commands_Are_Disabled_While_Busy() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        flow.SteamWithOriginal();
        flow.InstalledMod(Flow.ModFolder, Flow.Gmia140);
        flow.Main.Steam.Initialize(flow.Main.Steam.Probe());
        await flow.Main.RefreshModsAsync();
        var row = flow.Main.Play.Rows.Single(r => !r.IsOriginal);
        Assert.True(row.InstallAnotherCommand.CanExecute(null));

        flow.Ctx.Busy.Set(true);
        Assert.False(row.GoInstallCommand.CanExecute(null));
        Assert.False(row.InstallAnotherCommand.CanExecute(null));
        Assert.False(row.UpdateFromMenuCommand.CanExecute(null));
        row.InstallAnotherCommand.Execute(null);   // triggered anyway (keyboard): stays without effect
        Assert.NotEqual(MainTab.Install, flow.Main.SelectedTab);

        flow.Ctx.Busy.Set(false);
        Assert.True(row.GoInstallCommand.CanExecute(null));
        Assert.True(row.InstallAnotherCommand.CanExecute(null));
        Assert.True(row.UpdateFromMenuCommand.CanExecute(null));
    });

    // ── Steam tick (counter) ──────────────────────────────────────────────

    [Fact]
    public Task Steam_Tick_Does_Not_Overwrite_Starting() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        flow.SteamWithOriginal();
        var steam = flow.Main.Steam;
        steam.Initialize(steam.Probe());
        int ticks = 0;
        steam.Ticked += () => ticks++;
        flow.Ui.SteamTicks = TimeSpan.FromMilliseconds(10);
        using var cts = new CancellationTokenSource();
        var loop = steam.RunAsync(cts.Token);

        steam.SetStarting();
        await Flow.Until(() => ticks >= 3, "three ticks");
        Assert.Equal(SteamChipKind.Starting, steam.ChipKind);
        Assert.Equal("Steam startet …", steam.ChipText);

        // A check of the tick can overtake the one from StopStartingAsync; then it pulls the chip along
        await steam.StopStartingAsync();
        await Flow.Until(() => steam.ChipText == "Steam läuft", "Chip back");
        await cts.CancelAsync();
        await loop;
    });

    private static bool OriginalListed(Flow flow) => flow.Main.Play.Rows.Single(r => r.IsOriginal).Entry.IsInstalled;

    [Fact]
    public Task Steam_Tick_Refreshes_The_List_Only_Without_Work() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        string original = flow.SteamWithOriginal();
        var steam = flow.Main.Steam;
        steam.Initialize(new SteamProbe(true, null, true));   // original not seen yet
        await flow.Main.RefreshModsAsync();
        Assert.False(OriginalListed(flow));
        int ticks = 0;
        steam.Ticked += () => ticks++;
        flow.Ui.SteamTicks = TimeSpan.FromMilliseconds(10);
        using var cts = new CancellationTokenSource();
        var loop = steam.RunAsync(cts.Token);

        // Without work: the original appears in the list
        await Flow.Until(() => OriginalListed(flow), "Original in the list");

        // With work: installing is locked, the list stays put
        flow.Ctx.Busy.Set(true);
        File.Delete(original);
        await Flow.Until(() => flow.Main.Install.OriginalMissing, "Install locked");
        int seen = ticks;
        await Flow.Until(() => ticks >= seen + 3, "more ticks");
        Assert.True(OriginalListed(flow));

        await cts.CancelAsync();
        await loop;
        flow.Ctx.Busy.Set(false);
    });

    [Fact]
    public Task Steam_Older_Probe_Arriving_Late_Is_Dropped() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        flow.SteamWithOriginal(ready: false);
        var steam = flow.Main.Steam;
        steam.Initialize(steam.Probe());
        Assert.Equal("Steam nicht gestartet", steam.ChipText);
        using var asked = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        int calls = 0;
        flow.Test.Steam.OnReadyAsked = ready =>
        {
            if (Interlocked.Increment(ref calls) != 1) return ready;
            asked.Set();
            release.Wait(Wait);
            return false;   // the old answer: Steam was not ready yet
        };
        try
        {
            var older = steam.RefreshAsync();
            await Flow.Until(() => asked.IsSet, "first query hangs");

            flow.Test.Steam.Ready = true;
            await steam.RefreshAsync();
            Assert.Equal("Steam läuft", steam.ChipText);

            release.Set();
            await older;
        }
        finally { release.Set(); }
        Assert.Equal("Steam läuft", steam.ChipText);
    });
}

using System.Text;
using AmongGooseInstaller.App.Services;
using AmongGooseInstaller.App.ViewModels;
using AmongGooseInstaller.Core.Launcher;
using AmongGooseInstaller.Core.Mods;
using AmongGooseInstaller.Core.Net;
using AmongGooseInstaller.Tests.Core;

namespace AmongGooseInstaller.Tests.Flows;

/// <summary>Main window without a window: loading, second start, closing during work, Esc, tabs, mod list, welcome, settings.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public class MainViewModelTests
{
    private static Func<ReceivedRequest, Reply> Server(params ModVersion[] versions) => Flow.Serve(versions);

    [Fact]
    public Task Initialize_Loads_The_List_And_Opens_Welcome_On_First_Start() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow(Server(Flow.Gmia141, Flow.Gmia140));
        flow.SteamWithOriginal();

        var init = flow.Main.InitializeAsync();
        // Version and system are there right away, not only once the list is built
        Assert.Equal(" · v2.0.0 · " + (OperatingSystem.IsWindows() ? "Windows" : "Linux"), flow.Main.Header.VersionText);
        await init;
        await Flow.Until(() => flow.Status.Message == "Bereit. Mod auswählen und starten.", "List loaded");
        await Flow.Until(() => flow.Main.Welcome.IsOpen, "Welcome");

        Assert.Equal("Steam läuft", flow.Main.Header.SteamChipText);
        Assert.True(flow.Main.Play.Rows[0].IsOriginal);
        var gmia = flow.Main.Play.Rows[1];
        Assert.Equal(Flow.ModFolder, gmia.Entry.FolderName);
        Assert.True(gmia.ShowInstall);
        Assert.False(flow.Main.Play.ShowEmpty);
        Assert.Equal(2, flow.Main.Install.Versions.Count);
        Assert.Same(flow.Main.Install.Versions[0], flow.Main.Install.SelectedVersion);
        Assert.Equal("Installieren", flow.Main.Install.InstallButtonText);
        Assert.True(flow.Main.Install.InstallEnabled);
        Assert.True(flow.Main.IsOverlayOpen);

        // Esc: continue without setting up, counts as "Nicht jetzt"
        Assert.True(flow.Main.HandleEscape());
        await Flow.Until(() => flow.Test.Core.Setup.Declines == 1, "Refusal remembered");
        Assert.False(flow.Main.Welcome.IsOpen);
    });

    [Fact]
    public Task Initialize_Without_Server_Says_Installed_Mods_Still_Start() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow(args: ["--launch", "Fehlt"]);
        flow.SteamWithOriginal();
        await flow.Main.InitializeAsync();
        await Flow.Until(() => flow.Status.Message.StartsWith("Keine Verbindung", StringComparison.Ordinal), "Message without server");

        Assert.Equal("Keine Verbindung zum Mod-Server.\nInstallierte Mods kannst du trotzdem starten. Zum Installieren prüfe deine " +
                     "Internetverbindung und lade die Liste im Reiter Installieren neu.", flow.StatusText);
        Assert.True(flow.Status.HasDetails);
        Assert.True(flow.Main.Play.ShowEmpty);
        Assert.Equal("Keine Mods in der Liste. Lade die Liste im Reiter Installieren neu.", flow.Main.Play.EmptyText);
        Assert.False(flow.Main.Install.InstallEnabled);
    });

    [Fact]
    public Task Second_Start_Before_Loading_Is_Kept_And_Handled_Afterwards() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow(args: ["--launch", "Fehlt"]);
        flow.Main.HandleCommand(null);
        Assert.Equal(0, flow.Ui.Fronted);

        await flow.Main.InitializeAsync();
        Assert.Equal(1, flow.Ui.Fronted);
        string log = flow.ReadLog();
        Assert.True(log.Contains("Zweiter Start: Fenster nach vorn", StringComparison.Ordinal), log);
    });

    [Fact]
    public Task Second_Start_For_The_Mod_This_Start_Already_Opens_Is_Ignored() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow(args: ["--launch", "Fehlt"]);
        flow.Main.HandleCommand(SingleInstance.LaunchPrefix + "Fehlt");
        await flow.Main.InitializeAsync();
        Assert.Equal(0, flow.Ui.Fronted);
    });

    [Fact]
    public Task Second_Start_While_Busy_Or_With_A_Dialog_Explains_Why_Nothing_Happens() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow(args: ["--launch", "Fehlt"]);
        await flow.Main.InitializeAsync();
        // Start via icon and loading are done (the message "nicht installiert" then overrides "Keine Verbindung")
        await Flow.Until(() => !flow.Ctx.Busy.LaunchPreparing && !flow.Main.Install.IsLoading, "Start via shortcut and loading done");

        flow.Ctx.Busy.Set(true);
        flow.Main.HandleCommand(SingleInstance.LaunchPrefix + "TOR");
        Assert.Equal("TOR wurde nicht gestartet.\nDer Launcher ist gerade beschäftigt. Starte die Mod, sobald er fertig ist.", flow.StatusText);
        flow.Main.HandleCommand(SingleInstance.UninstallCommand);
        Assert.Equal("Das Deinstallieren wurde nicht gestartet.\nDer Launcher ist gerade beschäftigt. Versuche es noch einmal, sobald er fertig ist.", flow.StatusText);
        flow.Ctx.Busy.Set(false);

        _ = flow.Main.Dialogs.ShowAsync(new DialogRequest { Title = "Offen", Badge = DialogIcon.Warn, PrimaryText = "OK" });
        flow.Main.HandleCommand(SingleInstance.UninstallCommand);
        Assert.Equal("Das Deinstallieren wurde nicht gestartet.\nSchließe zuerst den offenen Dialog und versuche es dann noch einmal.", flow.StatusText);
        flow.Main.HandleCommand(SingleInstance.LaunchPrefix + "TOR");
        Assert.Equal("TOR wurde nicht gestartet.\nSchließe zuerst den offenen Dialog und starte die Mod dann hier.", flow.StatusText);
        Assert.Equal(4, flow.Ui.Fronted);
    });

    [Fact]
    public Task Second_Start_From_Windows_Apps_Asks_To_Uninstall() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow(args: ["--launch", "Fehlt"]);
        await flow.Main.InitializeAsync();
        // As long as the start via icon is still checking, the launcher counts as busy
        await Flow.Until(() => !flow.Ctx.Busy.LaunchPreparing, "Start via shortcut done");

        flow.Main.HandleCommand(SingleInstance.UninstallCommand);
        await Flow.Until(() => flow.Main.Dialogs.IsOpen, "Question");
        // Not set up: D8 "deinstallieren?"; Cancel leaves the window open
        Assert.EndsWith("deinstallieren?", flow.Main.Dialogs.Current!.Title, StringComparison.Ordinal);
        flow.Main.Dialogs.Close(0);
        await Flow.Until(() => !flow.Main.Dialogs.IsOpen, "closed");
        Assert.Equal(0, flow.Ui.ShutDown);
    });

    [Fact]
    public Task Close_While_Idle_Closes() => UiThread.Run(() =>
    {
        using var flow = new Flow();
        Assert.True(flow.Main.RequestClose());
        Assert.False(flow.Ctx.Busy.CloseWhenIdle);
    });

    [Fact]
    public Task Close_During_Install_Cancels_First_Then_Closes() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        var work = flow.Ctx.Busy.Work = new WorkCancel();
        flow.Ctx.Busy.Set(true);

        Assert.False(flow.Main.RequestClose());
        Assert.True(work.IsCancelled);
        Assert.Equal("Wird abgebrochen …\nDanach schließt sich der Launcher.", flow.StatusText);
        Assert.True(flow.Status.IsIndeterminate);
        Assert.Equal(0, flow.Ui.Closed);

        flow.Ctx.Busy.Work = null;
        flow.Ctx.Busy.Set(false);
        Assert.Equal(0, flow.Ui.Closed);   // like Dispatcher.Post: only when the UI thread is free again
        await Flow.Until(() => flow.Ui.Closed == 1, "closed");
    });

    [Fact]
    public Task Close_After_The_Point_Of_No_Return_Lets_The_Install_Finish() => UiThread.Run(() =>
    {
        using var flow = new Flow();
        var work = flow.Ctx.Busy.Work = new WorkCancel();
        work.Commit();
        flow.Ctx.Busy.Set(true);

        Assert.False(flow.Main.RequestClose());
        Assert.False(work.IsCancelled);
        Assert.Equal("Wird noch fertig installiert …\nDanach schließt sich der Launcher. So bleibt keine halbe Mod zurück.", flow.StatusText);

        // Cancel no longer takes effect now and does not report that either
        flow.Main.CancelWork();
        Assert.StartsWith("Wird noch fertig installiert", flow.StatusText, StringComparison.Ordinal);
    });

    [Fact]
    public Task Close_While_The_Game_Runs_Closes_Right_Away() => UiThread.Run(() =>
    {
        using var flow = new Flow();
        flow.Ctx.Busy.Set(true);   // game running: no work that would leave a half mod behind
        Assert.True(flow.Main.RequestClose());
    });

    [Fact]
    public Task Esc_Closes_Dialog_First_Then_Settings() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        await flow.Main.OpenSettingsAsync();
        Assert.True(flow.Main.Settings.IsOpen);
        var dialog = flow.Main.Dialogs.ShowAsync(new DialogRequest { Title = "Oben", Badge = DialogIcon.Warn, PrimaryText = "OK" });

        Assert.True(flow.Main.HandleEscape());
        Assert.Equal(0, await dialog);
        Assert.True(flow.Main.Settings.IsOpen);
        Assert.True(flow.Main.HandleEscape());
        Assert.False(flow.Main.Settings.IsOpen);
        Assert.False(flow.Main.IsOverlayOpen);
    });

    [Fact]
    public Task Settings_Do_Not_Open_During_Work() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        flow.Ctx.Busy.Set(true);
        await flow.Main.OpenSettingsAsync();
        Assert.False(flow.Main.Settings.IsOpen);
    });

    [Fact]
    public Task Mod_Row_With_Two_Copies_Offers_Version_Menu_And_Selects_A_Copy() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        flow.SteamWithOriginal();
        flow.InstalledMod(Flow.ModFolder, Flow.Gmia140);
        flow.InstalledMod(Flow.ModFolder + " 1.4.1", Flow.Gmia141);
        flow.Main.Steam.Initialize(flow.Main.Steam.Probe());

        await flow.Main.RefreshModsAsync();
        var row = flow.Main.Play.Rows.Single(r => !r.IsOriginal);
        Assert.True(row.HasVersions);
        Assert.Equal(2, row.CopyItems.Count);
        var selected = row.CopyItems.Single(c => c.IsSelected);
        var other = row.CopyItems.Single(c => !c.IsSelected);
        Assert.Equal($"Spieldateien {selected.Label} ansehen", row.FilesHeader);
        Assert.Equal($"{selected.Label} neu installieren", row.ReinstallHeader);
        Assert.StartsWith($"{selected.Label} deinstallieren · ", row.UninstallHeader, StringComparison.Ordinal);
        Assert.StartsWith("  installiert ", other.When, StringComparison.Ordinal);
        Assert.False(row.ReinstallEnabled);   // without a version list
        Assert.Equal(ModRowViewModel.ReinstallUnavailableTip, row.ReinstallTip);

        other.SelectCommand.Execute(other.Copy);
        await Flow.Until(() => flow.Main.Play.Rows.Single(r => !r.IsOriginal).SelectedLabel == other.Label, "other copy chosen");
    });

    [Fact]
    public Task Mod_Row_Opens_Its_Files_And_Says_When_They_Are_Gone() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        flow.SteamWithOriginal();
        string exe = flow.InstalledMod(Flow.ModFolder, Flow.Gmia140);
        flow.Main.Steam.Initialize(flow.Main.Steam.Probe());
        await flow.Main.RefreshModsAsync();
        var row = flow.Main.Play.Rows.Single(r => !r.IsOriginal);

        await row.ShowFilesCommand.ExecuteAsync(null);
        Assert.Contains("folder:" + Path.GetDirectoryName(exe), flow.Test.Shell.Opened);

        Directory.Delete(Path.GetDirectoryName(exe)!, true);
        await row.ShowFilesCommand.ExecuteAsync(null);
        Assert.Equal($"Die Spieldateien von {row.DisplayName} wurden nicht gefunden.", flow.StatusText);
    });

    [Fact]
    public Task Before_A_List_Was_Loaded_The_Built_In_Saloon_Row_Opens_The_Browser_Only() => UiThread.Run(() =>
    {
        using var flow = new Flow();
        var row = Assert.Single(flow.Main.Play.Links);
        Assert.Equal("Shadow Saloon", row.Name);
        Assert.Equal("Shadow Saloon im Browser öffnen", row.AutomationName);
        Assert.Equal("shadowsaloon.net im Browser öffnen", row.Tooltip);
        Assert.True(row.HasSaloonImage);

        row.OpenCommand.Execute(null);

        Assert.Equal(["https://shadowsaloon.net"], flow.Test.Shell.Opened);
        Assert.Equal("Shadow Saloon wird im Browser geöffnet.", flow.StatusText);
        Assert.Equal(0, flow.Ui.Minimized);
    });

    [Fact]
    public Task The_Links_Of_The_Loaded_List_Replace_The_Saloon_Row_And_Stay_After_A_Failed_Reload() => UiThread.RunAsync(async () =>
    {
        bool broken = false;
        string json = Flow.ModsJson([Flow.Gmia141],
            Flow.Link("Wiki", "https://example.org/wiki", "Anleitungen", "unbekannt"), Flow.Link("Zweite", "https://example.org/z"));
        using var flow = new Flow(r => Flow.IsFeed(r, FeedSource.ModsJson)
            ? (broken ? Reply.Error(404, "Not Found") : Reply.Ok(Encoding.UTF8.GetBytes(json), "application/octet-stream"))
            : Reply.Error(404, "Not Found"));

        await flow.Main.Catalog.LoadAsync();
        await flow.Main.RefreshModsAsync();

        Assert.Equal(["Wiki", "Zweite"], flow.Main.Play.Links.Select(l => l.Name));
        Assert.False(flow.Main.Play.Links[0].HasSaloonImage);
        Assert.True(flow.Main.Play.Links[0].HasGenericIcon);
        flow.Main.Play.Links[1].OpenCommand.Execute(null);
        Assert.Equal(["https://example.org/z"], flow.Test.Shell.Opened);

        broken = true;
        await Assert.ThrowsAsync<FeedRefusedException>(() => flow.Main.Catalog.LoadAsync(TestContext.Current.CancellationToken));
        await flow.Main.RefreshModsAsync();
        Assert.Equal(["Wiki", "Zweite"], flow.Main.Play.Links.Select(l => l.Name));   // most recently loaded ones stay
    });

    [Fact]
    public Task A_Refresh_Before_Any_Successful_Load_Keeps_The_Built_In_Saloon_Row() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();   // the server closes every connection: the list cannot be loaded

        await flow.Main.RefreshModsAsync();

        Assert.Equal(["Shadow Saloon"], flow.Main.Play.Links.Select(l => l.Name));
    });

    [Fact]
    public Task A_Broken_List_Shows_The_Broken_Text_And_Logs_It() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow(r => Flow.IsFeed(r, FeedSource.ModsJson) ? Reply.Ok(Encoding.UTF8.GetBytes("{}"), "application/octet-stream") : Reply.Error(404, "x"));

        await flow.Main.LoadManifestAsync();

        Assert.Equal(StatusKind.Error, flow.Status.Kind);
        Assert.StartsWith("Die Mod-Liste auf dem Server ist fehlerhaft.", flow.StatusText, StringComparison.Ordinal);
        Assert.Contains("kein Feld „entries“", flow.Status.Details, StringComparison.Ordinal);
        Assert.Contains("mods.json lässt sich nicht laden: ModCatalogException", flow.ReadLog(), StringComparison.Ordinal);
    });

    [Fact]
    public Task A_List_That_The_Feed_Refuses_Shows_The_List_Text_And_Logs_The_Reason() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow(_ => Reply.Error(429, "Too Many Requests"));

        await flow.Main.LoadManifestAsync();

        Assert.StartsWith("Die Mod-Liste lässt sich gerade nicht laden.", flow.StatusText, StringComparison.Ordinal);
        Assert.Contains("Antwort 429", flow.ReadLog(), StringComparison.Ordinal);
    });

    [Fact]
    public Task A_Server_Error_For_The_List_Says_Try_Later_Not_Check_Your_Internet() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow(_ => Reply.Error(503, "Unavailable"));

        await flow.Main.LoadManifestAsync();

        Assert.StartsWith("Der Server antwortet gerade nicht richtig.", flow.StatusText, StringComparison.Ordinal);
        Assert.DoesNotContain("Internetverbindung", flow.StatusText, StringComparison.Ordinal);
    });

    [Fact]
    public Task Rejected_Entries_Of_A_List_Are_Logged_And_The_Rest_Stays() => UiThread.RunAsync(async () =>
    {
        string json = "{\"entries\":[{\"kind\":\"link\",\"name\":\"X\",\"url\":\"http://x\"}," +
                      Flow.ModsJson([Flow.Gmia141])[(Flow.ModsJson([Flow.Gmia141]).IndexOf('[') + 1)..];
        using var flow = new Flow(r => Flow.IsFeed(r, FeedSource.ModsJson) ? Reply.Ok(Encoding.UTF8.GetBytes(json), "application/octet-stream") : Reply.Error(404, "x"));

        await flow.Main.LoadManifestAsync();

        string log = flow.ReadLog();
        Assert.Contains("mods.json: Eintrag 1 (link „X“)", log, StringComparison.Ordinal);
        Assert.Equal(["Among Us The Other Roles GMIA 1.4.1"], flow.Main.Catalog.Versions.Select(v => v.Name));
    });

    [Fact]
    public Task A_Loaded_List_Without_Links_Shows_No_Link_Row() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow(Server(Flow.Gmia141));

        await flow.Main.Catalog.LoadAsync();
        await flow.Main.RefreshModsAsync();

        Assert.Empty(flow.Main.Play.Links);
    });

    [Fact]
    public Task A_Link_That_Is_Not_Https_Is_Not_Opened() => UiThread.Run(() =>
    {
        using var flow = new Flow();

        flow.Main.Header.OpenLink(new CatalogLink("Evil", "", "http://example.org", null));

        Assert.Empty(flow.Test.Shell.Opened);
    });

    [Fact]
    public Task Install_Tab_Adds_A_Second_Copy_And_Switches_To_Play() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow(Server(Flow.Gmia141, Flow.Gmia140));
        flow.SteamWithOriginal();
        string steamCommon = Path.Combine(flow.Test.Steam.InstallPath!, "steamapps", "common");
        flow.InstalledMod(Flow.ModFolder, Flow.Gmia140, root: steamCommon);
        flow.Main.Steam.Initialize(flow.Main.Steam.Probe());
        await flow.Main.LoadManifestAsync();
        var mod = flow.Main.Play.Rows.Single(r => !r.IsOriginal);
        Assert.True(mod.HasUpdate);

        mod.InstallAnotherCommand.Execute(null);
        await Flow.Until(() => flow.Main.SelectedTab == MainTab.Install && flow.Main.Install.ChoiceVisible && flow.Main.Install.IsAddChosen, "Install tab");
        var install = flow.Main.Install;
        Assert.Equal("Du hast schon Version 1.4.0.", install.CopyChoiceLead);
        Assert.Equal("1.4.0 ersetzen", install.ReplaceText);
        Assert.Equal("Zusätzlich installieren", install.InstallButtonText);
        install.IsAddChosen = false;
        Assert.Equal("Installieren", install.InstallButtonText);
        install.IsAddChosen = true;
        await Flow.Until(() => install.InstallEnabled, "Install unlocked");

        await install.InstallCommand.ExecuteAsync(null);

        Assert.Equal(MainTab.Play, flow.Main.SelectedTab);
        Assert.True(File.Exists(Path.Combine(steamCommon, Flow.ModFolder + " 1.4.1", "Among Us.exe")));
        Assert.True(File.Exists(Path.Combine(steamCommon, Flow.ModFolder, "Among Us.exe")));   // old copy stays
        Assert.True(flow.Main.Play.Rows.Single(r => !r.IsOriginal).HasVersions);
    });

    [Fact]
    public Task Install_Is_Locked_Without_Among_Us_And_Points_To_Steam() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        flow.Main.Steam.Initialize(new SteamProbe(false, null, false));
        flow.Main.Install.UpdateInstallLock();
        Assert.True(flow.Main.Install.OriginalMissing);
        Assert.Equal("Zum Installieren von Mods braucht es Steam und Among Us aus dem Steam-Shop.", flow.Main.Install.OriginalMissingText);
        Assert.Equal("Steam herunterladen", flow.Main.Install.OriginalMissingButtonText);
        Assert.Equal("Steam nicht installiert", flow.Main.Header.SteamChipText);

        flow.Main.Steam.Apply(new SteamProbe(true, null, true));
        await Flow.Until(() => flow.Main.Install.OriginalMissingButtonText == "In Steam installieren", "Steam present");
        Assert.Equal("Zum Installieren von Mods braucht es Among Us aus Steam.", flow.Main.Install.OriginalMissingText);
        flow.Main.Install.OriginalMissingActionCommand.Execute(null);
        Assert.Equal([ModEntry.SteamInstallUri], flow.Test.Shell.Opened);
    });

    [Fact]
    public Task Welcome_Shows_Recommendation_And_Keeps_Changed_Settings_On_Esc() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        flow.SteamWithOriginal();
        flow.Main.Steam.Initialize(flow.Main.Steam.Probe());
        var welcome = flow.Main.Welcome;

        var shown = welcome.ShowAsync();
        await Flow.Until(() => welcome.IsOpen, "Welcome open");
        Assert.Equal("Willkommen beim Among Goose Mod Launcher", welcome.Title);
        Assert.False(welcome.IsCustom);
        Assert.Equal("Empfohlen – alles ist schon eingestellt:", welcome.SummaryHead);
        Assert.Equal("Du findest den Launcher im Startmenü und auf dem Desktop.", welcome.SummaryLines[0]);

        welcome.ModShortcutChecked = false;
        welcome.SetupChecked = false;
        Assert.True(welcome.IsCustom);
        Assert.False(welcome.DesktopChecked);   // without setting up no desktop icon
        Assert.False(welcome.DesktopEnabled);
        Assert.Equal("Der Launcher wird nicht eingerichtet. Du startest ihn weiter über die heruntergeladene Datei.", welcome.SummaryLines[0]);
        Assert.Equal("Mods bekommen kein Symbol auf dem Desktop.", welcome.SummaryLines[2]);

        welcome.EscapeCommand.Execute(null);
        await shown;
        Assert.False(flow.Test.Core.Prefs.ModShortcut);
        Assert.False(flow.Main.Install.ShortcutChecked);
        Assert.Equal(1, flow.Test.Core.Setup.Declines);
        Assert.Empty(flow.Test.SelfReplace.Started);
    });

    [Fact]
    public Task Welcome_Go_Sets_The_Launcher_Up() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        var shown = flow.Main.Welcome.ShowAsync();
        await Flow.Until(() => flow.Main.Welcome.IsOpen, "Welcome open");

        flow.Main.Welcome.GoCommand.Execute(null);
        await shown;
        Assert.Single(flow.Test.SelfReplace.Started);
        Assert.Equal(1, flow.Ui.ShutDown);
        Assert.Equal(0, flow.Test.Core.Setup.Declines);
    });

    [Fact]
    public Task Settings_Show_The_State_And_Apply_Changes_At_Once() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        flow.SteamWithOriginal();
        flow.Main.Steam.Initialize(flow.Main.Steam.Probe());
        var settings = flow.Main.Settings;

        await flow.Main.OpenSettingsAsync();
        Assert.Equal("Noch nicht eingerichtet", settings.SetupTitle);
        Assert.True(settings.ShowSetupButton);
        Assert.Equal("Version 2.0.0 · Änderungen gelten sofort.", settings.VersionText);

        settings.ModShortcutChecked = !settings.ModShortcutChecked;
        Assert.Equal(settings.ModShortcutChecked, flow.Test.Core.Prefs.ModShortcut);
        Assert.Equal(settings.ModShortcutChecked, flow.Main.Install.ShortcutChecked);

        string own = Path.Combine(flow.Test.Root, "Eigene Mods");
        Directory.CreateDirectory(own);
        flow.Ui.Picks.Enqueue(own);
        await settings.Location.ChangeCommand.ExecuteAsync(null);
        Assert.Equal(LocationService.DialogTitle, flow.Ui.PickTitles.Single());
        Assert.Null(settings.Location.Message);
        Assert.Equal(own, flow.Test.Core.Location.Remembered);
        Assert.True(flow.Main.Install.AdvancedOpen);

        settings.Location.BackToDefaultCommand.Execute(null);
        await Flow.Until(() => flow.Test.Core.Location.Remembered == null, "back to the suggestion");

        settings.OpenDataFolderCommand.Execute(null);
        Assert.Contains(flow.Test.Core.Data.Directory, flow.Test.Shell.Opened);
    });
}

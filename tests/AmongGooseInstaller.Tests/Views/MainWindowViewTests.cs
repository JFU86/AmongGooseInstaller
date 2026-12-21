using AmongGooseInstaller.App.Services;
using AmongGooseInstaller.App.ViewModels;
using AmongGooseInstaller.App.Views;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;

namespace AmongGooseInstaller.Tests.Views;

/// <summary>Main window without overlays: header, tabs, play, install, status bar, update hint, menus.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public class MainWindowViewTests
{
    [AvaloniaFact]
    public void Play_Tab_Shows_Every_Row_State()
    {
        BindingErrors.Start();
        using var s = new ViewScene().WithRows().Show();
        s.Main.UpdateBanner.Show(new AmongGooseInstaller.Core.Launcher.LauncherManifest { Version = "2.1.0" });
        s.Main.Status.Set(StatusKind.Info, 0, "Bereit. Mod auswählen und starten.");
        ViewScene.Pump();

        var rows = ViewScene.All<ModRowView>(s.Window).ToList();
        Assert.Equal(4, rows.Count);
        // Original: Steam label, start; TOR: update; GMIA: two versions; Town Of Us: not installed
        Assert.Equal("STEAM", ViewScene.FindIn<TextBlock>(rows[0], "StatusTagText").Text);
        Assert.True(ViewScene.FindIn<Button>(rows[0], "PlayButton").IsEffectivelyVisible);
        Assert.True(ViewScene.FindIn<Button>(rows[1], "UpdateButton").IsEffectivelyVisible);
        Assert.Equal("UPDATE VERFÜGBAR", ViewScene.FindIn<TextBlock>(rows[1], "StatusTagText").Text);
        Assert.True(ViewScene.FindIn<Button>(rows[2], "VersionButton").IsEffectivelyVisible);
        Assert.True(ViewScene.FindIn<Button>(rows[3], "InstallButton").IsEffectivelyVisible);
        Assert.False(ViewScene.FindIn<Button>(rows[3], "PlayButton").IsEffectivelyVisible);
        Assert.Contains("dim", ViewScene.FindIn<Border>(rows[3], "Row").Classes);
        // Dimmed tile and dark tile with image: the class styles prevail
        Assert.Equal(Avalonia.Media.Color.Parse("#0AFFFFFF"), Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(ViewScene.FindIn<Border>(rows[3], "Tile").Background).Color);
        Assert.Equal(Avalonia.Media.Color.Parse("#0C0A18"), Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(ViewScene.FindIn<Border>(rows[2], "Tile").Background).Color);
        Assert.True(s.Visible("OpenLinkButton"));
        Assert.True(s.Visible("UpdateNowButton"));
        Assert.Equal("Shadow Saloon im Browser öffnen", ViewScene.NameOf(s.Find<Button>("OpenLinkButton")));

        // Mod icons from the assets, the original from the EXE (no real one here, hence package icon)
        Assert.NotNull(ViewScene.FindIn<Image>(rows[1], "TileImage").Source);
        Assert.NotNull(ViewScene.FindIn<Image>(rows[2], "TileImage").Source);

        ViewShots.Save(s.Window, "01-play", "Play tab: original, update, two versions, not installed; update hint; ready");
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public void Play_Tab_Shows_Several_Links_With_Their_Own_Images_Names_And_Tooltips()
    {
        BindingErrors.Start();
        using var s = new ViewScene().WithRows().Show();
        s.Main.Play.ApplyLinks(
        [
            new("Shadow Saloon", "Spiele mit Freunden im Browser", "https://shadowsaloon.net", "saloon"),
            new("Wiki", "Anleitungen zu den Mods", "https://example.org/wiki", null),
            new("Forum", "", "https://example.org/forum", "unbekannt"),
        ]);
        ViewScene.Pump();

        var buttons = ViewScene.All<Button>(s.Window, "OpenLinkButton").ToList();
        Assert.Equal(["Shadow Saloon im Browser öffnen", "Wiki im Browser öffnen", "Forum im Browser öffnen"], buttons.Select(ViewScene.NameOf));
        Assert.All(buttons, b => Assert.True(b.IsEffectivelyVisible));
        Assert.Equal("example.org/wiki im Browser öffnen", Avalonia.Controls.ToolTip.GetTip(buttons[1]));
        // Rows one below the other in the order of the list, below the mod rows
        var y = buttons.Select(b => Avalonia.VisualExtensions.TranslatePoint(b, default, s.Window)!.Value.Y).ToList();
        Assert.True(y[0] < y[1] && y[1] < y[2], string.Join(", ", y));
        double lastMod = ViewScene.All<ModRowView>(s.Window).Max(r => Avalonia.VisualExtensions.TranslatePoint(r, default, s.Window)!.Value.Y);
        Assert.True(lastMod < y[0]);
        // Only "saloon" shows the built-in image; the other two the generic web symbol
        var tiles = ViewScene.All<Border>(ViewScene.FindIn<Control>(s.Window, "LinksList"))
            .Where(b => b.IsEffectivelyVisible && b.Width == 46).ToList();
        Assert.Equal(3, tiles.Count);
        Assert.Equal(1, tiles.Count(b => b.Background is Avalonia.Media.ImageBrush));

        ViewShots.Save(s.Window, "01b-play-links", "Play tab: three links below the mods (Saloon image, general web icon)");
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public void Original_Missing_Shows_Action_And_Shop_Link()
    {
        BindingErrors.Start();
        using var s = new ViewScene(original: false).WithRows().Show();
        var original = ViewScene.All<ModRowView>(s.Window).First();
        var action = ViewScene.FindIn<Button>(original, "OriginalActionButton");
        Assert.True(action.IsEffectivelyVisible);
        Assert.Equal("In Steam installieren", action.Content as string ?? ViewScene.NameOf(action));
        var link = ViewScene.FindIn<HyperlinkButton>(original, "SubLink");
        Assert.Equal("Shop-Seite öffnen", ViewScene.NameOf(link));
        AssertInlineLinkOnBaseline(s.Window, ViewScene.FindIn<TextBlock>(original, "SubLine"));
        // Between text ("… Steam-Shop: ") and link a separate Run with a space (WPF whitespace between inlines)
        var inlines = ViewScene.FindIn<TextBlock>(original, "SubLine").Inlines!.ToList();
        Assert.Equal("Noch nicht gekauft? Among Us gibt es im Steam-Shop: ", Assert.IsType<Avalonia.Controls.Documents.Run>(inlines[0]).Text);
        Assert.Equal(" ", Assert.IsType<Avalonia.Controls.Documents.Run>(inlines[1]).Text);
        Assert.IsType<Avalonia.Controls.Documents.InlineUIContainer>(inlines[2]);
        ViewShots.Save(s.Window, "02-play-original-missing", "Original missing: \"In Steam installieren\" and link to the shop page");

        using var noSteam = new ViewScene(steam: false).WithRows().Show();
        var row = ViewScene.All<ModRowView>(noSteam.Window).First();
        Assert.Equal("Steam herunterladen", ViewScene.NameOf(ViewScene.FindIn<Button>(row, "OriginalActionButton")));
        ViewShots.Save(noSteam.Window, "03-play-no-steam", "Without Steam: \"Steam herunterladen\"");
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public void Empty_And_Loading_List_Show_Their_Text()
    {
        BindingErrors.Start();
        using var s = new ViewScene(mods: false).Show();
        // Before the first rows: loading animation, no link row alone
        Assert.True(s.Visible("StartingPanel"));
        Assert.True(s.Find<StackPanel>("StartingPanel").Children.OfType<ProgressBar>().Single().IsIndeterminate);
        Assert.False(s.Visible("LinksList"));
        ViewShots.Save(s.Window, "04-play-starting", "Start before the first rows");
        AmongGooseInstaller.App.Services.ModEntry[] onlyOriginal = [AmongGooseInstaller.App.Services.ModEntry.CreateOriginal(true, s.OriginalExe)];
        s.Main.Play.Apply(onlyOriginal, loading: true);
        ViewScene.Pump();
        Assert.False(s.Visible("StartingPanel"));
        Assert.False(s.Find<StackPanel>("StartingPanel").Children.OfType<ProgressBar>().Single().IsIndeterminate);
        Assert.True(s.Visible("LinksList"));
        s.Main.Status.Set(StatusKind.Info, 0, "Mods werden geladen …", indeterminate: true);
        ViewScene.Pump();
        Assert.True(s.Visible("ModsEmptyText"));
        Assert.Equal(s.Main.Play.EmptyText, s.Find<TextBlock>("ModsEmptyText").Text);
        // Status kind Info: bar invisible, hence not indeterminate (otherwise the animation would run hidden)
        Assert.False(s.Find<ProgressBar>("StatusProgress").IsEffectivelyVisible);
        Assert.False(s.Find<ProgressBar>("StatusProgress").IsIndeterminate);
        ViewShots.Save(s.Window, "04-play-loading", "List loading: empty text, status line \"Mods werden geladen …\"");

        s.Main.Play.Apply(onlyOriginal, loading: false);
        s.Main.Status.Set(StatusKind.Info, 0, "Bereit. Mod auswählen und starten.");
        ViewScene.Pump();
        Assert.True(s.Visible("ModsEmptyText"));
        ViewShots.Save(s.Window, "05-play-empty", "Empty list");
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public void Steam_Chip_Follows_The_Watcher()
    {
        BindingErrors.Start();
        using var s = new ViewScene().WithRows().Show();
        var chip = s.Find<Border>("SteamChip");
        var text = s.Find<TextBlock>("SteamChipText");

        s.Main.Steam.Apply(new SteamProbe(true, s.OriginalExe, true));
        ViewScene.Pump();
        Assert.Contains("ready", chip.Classes);
        Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(chip));
        Assert.Equal(text.Text, ViewScene.NameOf(chip));
        ViewShots.Save(s.Window, "06-steam-ready", "Steam ready");

        s.Main.Steam.SetStarting();
        ViewScene.Pump();
        Assert.Contains("starting", chip.Classes);
        Assert.Contains("pulse", s.Find<Control>("SteamDot").Classes);
        ViewShots.Save(s.Window, "07-steam-starting", "Steam starting (dot pulses)");

        s.Test.Steam.Ready = false;
        ViewScene.Run(s.Main.Steam.StopStartingAsync());
        ViewScene.Pump();
        Assert.DoesNotContain("ready", chip.Classes);
        Assert.DoesNotContain("starting", chip.Classes);
        ViewShots.Save(s.Window, "08-steam-off", "Steam not running");
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public void Status_Bar_Shows_Every_Kind()
    {
        BindingErrors.Start();
        using var s = new ViewScene().WithRows().Show();
        var root = s.Find<Control>("StatusRoot");
        var status = s.Main.Status;

        status.Set(StatusKind.Busy, 42, $"The Other Roles v4.8.1 wird heruntergeladen …\n{StatusViewModel.Sub}18,4 MB von 43,9 MB", cancellable: true);
        ViewScene.Pump();
        Assert.Contains("busy", root.Classes);
        Assert.True(s.Visible("CancelButton"));
        Assert.Equal("42 %", s.Find<TextBlock>("PercentText").Text);
        Assert.Equal("Fortschritt", ViewScene.NameOf(s.Find<ProgressBar>("StatusProgress")));
        Assert.Contains("running", s.Find<ProgressBar>("StatusProgress").Classes);
        // Class styles take effect (no local values before): bar instead of line
        Assert.True(s.Find<ProgressBar>("StatusProgress").IsEffectivelyVisible);
        Assert.False(s.Find<Border>("StatusLine").IsVisible);
        Assert.Contains("spin", s.Find<Control>("StatusSpin").Classes);
        Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(s.Find<TextBlock>("StatusText")));
        Assert.Equal("The Other Roles v4.8.1 wird heruntergeladen …" + Environment.NewLine + "18,4 MB von 43,9 MB", ViewScene.NameOf(s.Find<TextBlock>("StatusText")));
        ViewShots.Save(s.Window, "10-status-busy", "Busy 42 % with cancel and secondary line");

        status.Set(StatusKind.Busy, 0, "Wird vorbereitet …", indeterminate: true);
        ViewScene.Pump();
        Assert.True(s.Find<ProgressBar>("StatusProgress").IsIndeterminate);
        Assert.Equal("", s.Find<TextBlock>("PercentText").Text);
        Assert.False(s.Visible("CancelButton"));
        ViewShots.Save(s.Window, "11-status-indeterminate", "Busy indeterminate");

        status.Set(StatusKind.Success, 0, $"The Other Roles v4.8.1 ist installiert.\n{StatusViewModel.Sub}Ordner: D:\\Spiele\\Among Us The Other Roles v4.8.1");
        ViewScene.Pump();
        Assert.Contains("success", root.Classes);
        Assert.False(s.Find<ProgressBar>("StatusProgress").IsEffectivelyVisible);
        Assert.Equal(2, s.Find<Border>("StatusLine").Height);
        Assert.False(s.Find<Border>("StatusGlow").IsVisible);
        ViewShots.Save(s.Window, "12-status-success", "Success with path in monospace");

        status.Set(StatusKind.Warning, 0, "Die Liste ist veraltet.");
        ViewScene.Pump();
        Assert.Contains("warning", root.Classes);
        ViewShots.Save(s.Window, "13-status-warning", "Warning (new in 2.0)");

        status.Set(StatusKind.Error, 0, $"Keine Verbindung zum Mod-Server.\n{StatusViewModel.Sub}Installierte Mods kannst du trotzdem starten.",
                   details: "HttpRequestException: Verbindung abgelehnt (127.0.0.1)");
        ViewScene.Pump();
        Assert.Contains("error", root.Classes);
        Assert.True(s.Find<Border>("StatusGlow").IsVisible);
        Assert.True(s.Visible("StatusDetailsLink"));
        Assert.False(s.Visible("StatusDetailsBox"));
        ViewShots.Save(s.Window, "14-status-error", "Error with details link");

        s.Click(s.Find<Control>("StatusDetailsLink"));
        Assert.True(status.DetailsOpen);
        Assert.True(s.Visible("StatusDetailsBox"));
        var box = s.Find<TextBox>("StatusDetailsBox");
        Assert.Equal("Details", ViewScene.NameOf(box));
        Assert.True(box.IsReadOnly);
        ViewShots.Save(s.Window, "15-status-error-details", "Error with open details");
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public void Details_Box_Has_A_German_Context_Menu()
    {
        using var s = new ViewScene().WithRows().Show();
        s.Main.Status.Set(StatusKind.Error, 0, "Fehler", details: "Zeile 1\nZeile 2");
        ViewScene.Pump();
        s.Click(s.Find<Control>("StatusDetailsLink"));
        var box = s.Find<TextBox>("StatusDetailsBox");
        Assert.Null(box.ContextFlyout);
        var menu = Assert.IsType<ContextMenu>(box.ContextMenu);
        Assert.Equal(["Kopieren", "Alles markieren"], menu.Items.OfType<MenuItem>().Select(i => i.Header as string));
    }

    [AvaloniaFact]
    public void Progress_Jumps_To_Zero_And_Animates_Upwards()
    {
        using var s = new ViewScene().WithRows().Show();
        var bar = s.Find<ProgressBar>("StatusProgress");
        s.Main.Status.Set(StatusKind.Busy, 80, "Lädt …");
        Assert.True(Styles.StylePreview.PumpUntil(() => Math.Abs(bar.Value - 80) < 0.01, 3000), "Bar does not reach 80");
        s.Main.Status.Set(StatusKind.Busy, 0, "Neu …");
        ViewScene.Pump(1);
        Assert.Equal(0, bar.Value);   // at 0 immediately, without rewind
        s.Main.Status.Set(StatusKind.Busy, 50, "Lädt …");
        ViewScene.Pump(1);
        Assert.True(bar.Value < 50, "Rise should be smooth (350 ms)");
        Assert.True(Styles.StylePreview.PumpUntil(() => Math.Abs(bar.Value - 50) < 0.01, 3000));
    }

    [AvaloniaFact]
    public void Install_Tab_Shows_Choice_Location_And_Messages()
    {
        BindingErrors.Start();
        using var s = new ViewScene().WithRows().WithVersions().Show();
        s.Click(s.Find<RadioButton>("TabInstall"));
        Assert.True(s.Main.IsInstallTab);
        Assert.True(s.Visible("InstallButton"));
        Assert.False(s.Visible("PlayPage"));

        var install = s.Main.Install;
        install.SelectedVersion = install.Versions.First(v => v.Version == ViewScene.Tor481);
        Assert.True(Styles.StylePreview.PumpUntil(() => !install.IsRecalculating && install.ChoiceVisible, 5000), "Choice replace/additional missing");
        Assert.True(s.Visible("CopyChoicePanel"));
        Assert.True(s.Find<RadioButton>("ReplaceOption").IsChecked);
        ViewShots.Save(s.Window, "20-install-replace", "Install: replace (default)");

        s.Click(s.Find<RadioButton>("AddOption"));
        Assert.True(install.IsAddChosen);
        Assert.True(s.Find<RadioButton>("AddOption").IsChecked);
        s.Click(s.Find<Control>("AdvancedToggle"));
        Assert.True(Styles.StylePreview.PumpUntil(() => !install.IsRecalculating && s.Visible("LocationPanel"), 5000), "Storage location missing");
        Assert.True(s.Visible("LocationChangeButton"));
        ViewShots.Save(s.Window, "21-install-add-location", "Install: additional, location expanded");

        install.Location.Apply(new LocationState
        {
            Available = true, Label = "Speicherort", Path = @"C:\Programme\Mods", Sub = "Eigener Ort · 12 GB frei",
            ShowDefaultLink = true, Message = "Hier darf der Launcher nicht schreiben. Wähle einen anderen Ordner.",
            MessageKind = LocationMessageKind.Error, Blocked = true,
        });
        ViewScene.Pump();
        Assert.True(s.Visible("LocationMessage"));
        Assert.Contains("error", s.Find<Control>("LocationBox").Classes);
        Assert.Equal("Zurück zum Steam-Ordner", ViewScene.NameOf(s.Find<Control>("LocationDefaultLink")));
        ViewShots.Save(s.Window, "22-install-location-error", "Location refused (red) with link back");

        install.Location.Apply(new LocationState
        {
            Available = true, Label = "Speicherort", Path = @"D:\Mods", Sub = "Eigener Ort · 1 GB frei",
            ShowDefaultLink = true, Message = "Hier ist wenig Platz frei.", MessageKind = LocationMessageKind.Warning,
        });
        ViewScene.Pump();
        Assert.Contains("warning", s.Find<Control>("LocationBox").Classes);
        ViewShots.Save(s.Window, "23-install-location-warning", "Location with warning (amber)");
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public void Install_Tab_Without_Original_Shows_The_Hint()
    {
        BindingErrors.Start();
        using var s = new ViewScene(original: false).WithRows().WithVersions().Show();
        s.Main.SelectedTab = MainTab.Install;
        s.Main.Install.UpdateInstallLock();
        ViewScene.Pump();
        Assert.True(s.Visible("OriginalMissingHint"));
        ViewShots.Save(s.Window, "24-install-original-missing", "Install without original: hint");
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public void The_Book_Button_Opens_The_Guide_And_Is_Missing_Without_One()
    {
        BindingErrors.Start();
        using var s = new ViewScene().WithRows().WithVersions().Show();
        var rows = ViewScene.All<ModRowView>(s.Window).ToList();

        // Original and Town Of Us have no guide; TOR (update) and GMIA (two versions) are the rows with the most buttons
        Assert.Equal([false, true, true, false], rows.Select(r => ViewScene.FindIn<Button>(r, "GuideButton").IsEffectivelyVisible));
        var button = ViewScene.FindIn<Button>(rows[2], "GuideButton");
        Assert.Equal("Anleitung im Browser öffnen: Among Us The Other Roles GMIA", ViewScene.NameOf(button));
        s.Click(button);
        Assert.Equal(["https://example.org/gmia-de.html"], s.Test.Shell.Opened);
        ViewShots.Save(s.Window, "25-play-guide", "Rows with a guide");
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public void Mod_Menu_And_Version_Menu_Show_Their_Entries()
    {
        BindingErrors.Start();
        using var s = new ViewScene().WithRows().WithVersions().Show();
        var rows = ViewScene.All<ModRowView>(s.Window).ToList();

        // TOR (one version): short entries, separator, uninstall
        s.Click(ViewScene.FindIn<Button>(rows[1], "MoreButton"));
        var menu = Assert.IsType<ContextMenu>(rows[1].OpenMenu);
        Assert.True(menu.IsOpen);
        Assert.Equal(["Spieldateien ansehen", "Mod neu installieren", "Profil reparieren", "-", "Deinstallieren"], Entries(menu));
        Assert.Equal(PlacementMode.BottomEdgeAlignedRight, menu.Placement);
        ShotOfMenu(menu, "30-menu-mod", "Mod menu (one version)");
        menu.Close();
        ViewScene.Pump();

        // GMIA (two versions): entries with version, size when uninstalling
        s.Click(ViewScene.FindIn<Button>(rows[2], "MoreButton"));
        menu = rows[2].OpenMenu!;
        var entries = Entries(menu);
        Assert.StartsWith("Spieldateien 1.4.1 ansehen", entries[0]);
        Assert.StartsWith("1.4.1 neu installieren", entries[1]);
        Assert.StartsWith("1.4.1 deinstallieren · ", entries[^1]);
        ShotOfMenu(menu, "31-menu-mod-versions", "Mod menu with two versions");
        menu.Close();
        ViewScene.Pump();

        // Version menu: copies with date, selected one with check mark, separator, "Weitere Version installieren …"
        s.Click(ViewScene.FindIn<Button>(rows[2], "VersionButton"));
        menu = rows[2].OpenMenu!;
        entries = Entries(menu);
        Assert.Equal("Weitere Version installieren …", entries[^1]);
        Assert.Contains("-", entries);
        // Names of the copies with separators: "{Version}, installiert {Datum}", the selected one with ", gewählt"
        var copyNames = menu.Items.OfType<MenuItem>().Take(2).Select(i => AutomationProperties.GetName(i)).ToList();
        Assert.All(copyNames, n => Assert.Matches(@"^\S.*, installiert \d{4}-\d{2}-\d{2}(, gewählt)?$", n));
        Assert.Single(copyNames, n => n!.EndsWith(", gewählt", StringComparison.Ordinal));
        // Each copy entry hands its copy to the command (without it the click selects nothing)
        Assert.Equal(((ModRowViewModel)rows[2].DataContext!).CopyItems.Select(c => (object)c.Copy), menu.Items.OfType<MenuItem>().Take(2).Select(i => i.CommandParameter));
        ShotOfMenu(menu, "32-menu-versions", "Version menu");
        menu.Close();
        ViewScene.Pump();

        // Original: game files and Steam
        s.Click(ViewScene.FindIn<Button>(rows[0], "MoreButton"));
        menu = rows[0].OpenMenu!;
        Assert.Equal(["Spieldateien ansehen", "In Steam öffnen"], Entries(menu));
        menu.Close();
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public void Reinstall_Is_Disabled_With_Tooltip_When_Version_Is_Not_Listed()
    {
        // Mod that is (no longer) in the list: no version to reinstall
        using var s = new ViewScene().Show();
        s.Main.Play.Apply([AmongGooseInstaller.App.Services.ModEntry.Create(s.Test.Core, ViewScene.Gmia141.FolderName, null)], loading: false);
        ViewScene.Pump();
        var rows = ViewScene.All<ModRowView>(s.Window).ToList();
        s.Click(ViewScene.FindIn<Button>(rows[0], "MoreButton"));
        var item = rows[0].OpenMenu!.Items.OfType<MenuItem>().Single(i => (i.Header as string)?.EndsWith("neu installieren", StringComparison.Ordinal) == true);
        Assert.False(item.IsEnabled);
        Assert.Equal(ModRowViewModel.ReinstallUnavailableTip, ToolTip.GetTip(item));
        Assert.True(ToolTip.GetShowOnDisabled(item));
        rows[0].OpenMenu!.Close();
    }

    [AvaloniaFact]
    public void Tabs_Switch_With_Mouse_And_Arrow_Keys()
    {
        using var s = new ViewScene().WithRows().Show();
        Assert.Equal("Spielen", ViewScene.NameOf(s.Find<RadioButton>("TabPlay")));
        Assert.Equal("Installieren", ViewScene.NameOf(s.Find<RadioButton>("TabInstall")));
        s.Click(s.Find<RadioButton>("TabInstall"));
        Assert.True(s.Main.IsInstallTab);
        s.Find<RadioButton>("TabInstall").Focus(NavigationMethod.Tab);
        s.Key(Key.Left);
        Assert.True(s.Main.IsPlayTab);
        s.Key(Key.Right);
        Assert.True(s.Main.IsInstallTab);
    }

    [AvaloniaFact]
    public void Caption_Buttons_Minimize_And_Close_Through_The_ViewModel()
    {
        using var s = new ViewScene().WithRows().Show();
        var header = s.Window.Header;
        Assert.True(header.CloseButton.Focusable);
        Assert.True(header.MinimizeButton.Focusable);
        Assert.Equal("Minimieren", ViewScene.NameOf(header.MinimizeButton));
        Assert.Equal("Schließen", ViewScene.NameOf(header.CloseButton));
        Assert.Equal("Einstellungen", ViewScene.NameOf(header.SettingsButton));
        s.Click(header.MinimizeButton);
        Assert.Equal(WindowState.Minimized, s.Window.WindowState);
        s.Window.WindowState = WindowState.Normal;
        ViewScene.Pump();

        // Closing asks the flows (OnClosing → RequestClose): during an installation the window stays open
        var work = s.Main.Context.Busy.Work = new AmongGooseInstaller.Core.Mods.WorkCancel();
        s.Main.Context.Busy.Set(true);
        bool closed = false;
        s.Window.Closed += (_, _) => closed = true;
        s.Click(header.CloseButton);
        Assert.False(closed);
        Assert.True(s.Window.IsVisible);
        Assert.True(work.IsCancelled);
        Assert.True(s.Main.Context.Busy.CloseWhenIdle);

        // Without work the button closes the window
        s.Main.Context.Busy.Work = null;
        s.Main.Context.Busy.CloseWhenIdle = false;
        s.Main.Context.Busy.Set(false);
        s.Click(header.CloseButton);
        Assert.True(closed);
        Assert.False(s.Window.IsVisible);
    }

    /// <summary>Maximum height and moving up as a pure calculation.</summary>
    [Fact]
    public void Work_Area_Math_Limits_Height_And_Moves_The_Window_Up()
    {
        var area = new Avalonia.PixelRect(0, 0, 1920, 1040);
        Assert.Equal(1040, MainWindow.MaxHeightFor(area, 1));
        Assert.Equal(832, MainWindow.MaxHeightFor(area, 1.25));
        Assert.Equal(693, MainWindow.MaxHeightFor(area, 1.5));    // 693.33 rounded down
        Assert.Equal(1040, MainWindow.MaxHeightFor(area, 0));     // unknown scale counts as 1

        Assert.Null(MainWindow.TopOnScreen(100, 900, area));      // fits
        Assert.Null(MainWindow.TopOnScreen(140, 900, area));      // ends exactly
        Assert.Equal(140, MainWindow.TopOnScreen(300, 900, area)); // sticks out: up, until flush at the bottom
        Assert.Equal(0, MainWindow.TopOnScreen(300, 1200, area)); // higher than the area: flush at the top

        var second = new Avalonia.PixelRect(1920, 200, 1280, 984);   // second screen, area begins at Y 200
        Assert.Equal(784, MainWindow.TopOnScreen(900, 400, second));
        Assert.Equal(200, MainWindow.TopOnScreen(900, 2000, second));
    }

    /// <summary>
    /// Maximum height before the first display: at the first layout it is already set, not only
    /// after Opened.
    /// </summary>
    [AvaloniaFact]
    public void Max_Height_Is_Set_Before_The_Window_Opens()
    {
        using var s = new ViewScene().WithRows();
        var window = new MainWindow { DataContext = s.Main };
        double atFirstLayout = double.NaN, atOpened = double.NaN;
        window.LayoutUpdated += (_, _) => { if (double.IsNaN(atFirstLayout)) atFirstLayout = window.MaxHeight; };
        window.Opened += (_, _) => atOpened = window.MaxHeight;
        Assert.True(double.IsPositiveInfinity(window.MaxHeight));
        window.Show();
        ViewScene.Pump();
        try
        {
            var screen = window.Screens.ScreenFromWindow(window) ?? window.Screens.Primary;
            Assert.NotNull(screen);
            double expected = MainWindow.MaxHeightFor(screen!.WorkingArea, screen.Scaling);
            Assert.Equal(expected, atFirstLayout);
            Assert.Equal(expected, atOpened);
            Assert.True(window.Bounds.Height <= expected);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>
    /// "Ändern …" and "Zurück zum Steam-Ordner" are locked during work, afterwards
    /// free again.
    /// </summary>
    [AvaloniaFact]
    public void Location_Buttons_Are_Disabled_While_Busy()
    {
        using var s = new ViewScene().WithRows().WithVersions().Show();
        s.Main.SelectedTab = MainTab.Install;
        var install = s.Main.Install;
        install.AdvancedOpen = true;
        install.Location.Apply(new LocationState
        {
            Available = true, Label = "Speicherort", Path = @"D:\Mods", Sub = "Eigener Ort · 12 GB frei", ShowDefaultLink = true,
        });
        ViewScene.Pump();
        var change = s.Find<Button>("LocationChangeButton");
        var back = s.Find<HyperlinkButton>("LocationDefaultLink");
        Assert.True(change.IsEffectivelyVisible && back.IsEffectivelyVisible);
        Assert.True(change.IsEffectivelyEnabled && back.IsEffectivelyEnabled);

        s.Main.Context.Busy.Set(true);
        ViewScene.Pump();
        Assert.False(change.IsEffectivelyEnabled);
        Assert.False(back.IsEffectivelyEnabled);
        Assert.False(install.Location.ChangeCommand.CanExecute(null));
        Assert.False(install.Location.BackToDefaultCommand.CanExecute(null));

        s.Main.Context.Busy.Set(false);
        ViewScene.Pump();
        Assert.True(change.IsEffectivelyEnabled);
        Assert.True(back.IsEffectivelyEnabled);
    }

    /// <summary>Without date and notes the area is invisible and also takes no clicks.</summary>
    [AvaloniaFact]
    public void Empty_Details_Panel_Takes_No_Clicks()
    {
        using var s = new ViewScene().WithRows().WithVersions().Show();
        s.Main.SelectedTab = MainTab.Install;
        var install = s.Main.Install;
        install.SelectedVersion = install.Versions.First(v => v.Version == ViewScene.Tor481);
        ViewScene.Pump();
        var panel = s.Find<Border>("DetailsPanel");
        Assert.True(install.HasDetails);
        Assert.Equal(1, panel.Opacity);
        Assert.True(panel.IsHitTestVisible);

        install.SelectedVersion = install.Versions.First(v => v.Version == ViewScene.Tor480);   // without notes, with date
        install.SelectedVersion = null;
        ViewScene.Pump();
        Assert.False(install.HasDetails);
        Assert.Equal(0, panel.Opacity);
        Assert.False(panel.IsHitTestVisible);
        var center = Avalonia.VisualExtensions.TranslatePoint(panel, new Avalonia.Point(panel.Bounds.Width / 2, panel.Bounds.Height / 2), s.Window)!.Value;
        var hit = s.Window.InputHitTest(center) as Avalonia.Visual;
        Assert.False(hit != null && (ReferenceEquals(hit, panel) || panel.IsVisualAncestorOf(hit)), "Click lands in the empty area");
    }

    [AvaloniaFact]
    public void Play_Tab_Reloads_The_List_Like_The_Install_Tab_And_Is_Locked_During_Work()
    {
        BindingErrors.Start();
        using var s = new ViewScene(mods: false).Show();
        Assert.False(s.Visible("PlayRefreshButton"));   // not while starting
        s.WithRows();
        ViewScene.Pump();
        var button = s.Find<Button>("PlayRefreshButton");
        Assert.True(button.IsEffectivelyVisible);
        Assert.Equal("Liste neu laden", ViewScene.NameOf(button));
        Assert.Same(s.Main.Install.RefreshCommand, button.Command);
        Assert.True(button.IsEnabled);

        s.Main.Context.Busy.Set(true);
        s.Main.Install.UpdateInstallLock();
        ViewScene.Pump();
        Assert.False(button.IsEnabled);
        s.Main.Context.Busy.Set(false);
        s.Main.Install.UpdateInstallLock();
        ViewScene.Pump();
        ViewShots.Save(s.Window, "06-play-reload", "Reload button next to the tabs");

        // Installieren has its own button: the one next to the tabs goes away there
        s.Main.SelectedTab = MainTab.Install;
        ViewScene.Pump();
        Assert.False(button.IsEffectivelyVisible);
        ViewShots.Save(s.Window, "07-install-no-tab-reload", "Install tab without the reload button next to the tabs");
        BindingErrors.AssertNone();
    }

    /// <summary>
    /// At rest no animation runs, not even in invisible elements (indeterminate bar with
    /// "Mods werden geladen …", reload icon in the covered tab). Control: in the visible tab it spins.
    /// </summary>
    [AvaloniaFact]
    public void No_Animation_Runs_At_Rest_Or_Out_Of_Sight()
    {
        using var s = new ViewScene().WithRows().WithVersions().Show();
        s.Main.Status.Set(StatusKind.Info, 0, "Bereit. Mod auswählen und starten.");
        ViewScene.Pump(5);
        Assert.Empty(Animated(s.Window));

        // Loading with indeterminate progress, status kind Info: bar invisible, hence not indeterminate
        s.Main.Status.Set(StatusKind.Info, 0, "Mods werden geladen …", indeterminate: true);
        s.Main.Install.IsLoading = true;
        ViewScene.Pump(5);
        Assert.False(s.Find<ProgressBar>("StatusProgress").IsIndeterminate);
        // Only "Neu laden" of the visible tab Spielen spins
        Assert.Contains("PlayRefreshSpin", Animated(s.Window));
        Assert.All(Animated(s.Window), n => Assert.Equal("PlayRefreshSpin", n));

        // Tab Install visible: its "Neu laden" spins, the one of the covered tab Spielen stands still
        s.Main.SelectedTab = MainTab.Install;
        ViewScene.Pump(5);
        Assert.Contains("RefreshSpin", Animated(s.Window));
        Assert.DoesNotContain("PlayRefreshSpin", Animated(s.Window));
        s.Main.Install.IsLoading = false;
        s.Main.SelectedTab = MainTab.Play;

        // Work with an indeterminate bar: visible and animated
        s.Main.Status.Set(StatusKind.Busy, 0, "Wird vorbereitet …", indeterminate: true);
        ViewScene.Pump(5);
        Assert.True(s.Find<ProgressBar>("StatusProgress").IsIndeterminate);
        Assert.Contains("Indeterminate", Animated(s.Window));

        s.Main.Status.Set(StatusKind.Success, 0, "Fertig.");
        ViewScene.Pump(5);
        Assert.Empty(Animated(s.Window));
    }

    /// <summary>Names of the elements (or types) that currently have a value with priority Animation attached, also on their transforms.</summary>
    private static List<string> Animated(Avalonia.Visual root)
    {
        var found = new List<string>();
        foreach (var v in root.GetVisualDescendants().Prepend(root))
        {
            var objects = new List<Avalonia.AvaloniaObject> { v };
            if (v.RenderTransform is Avalonia.Media.TransformGroup group) objects.AddRange(group.Children);
            else if (v.RenderTransform is Avalonia.AvaloniaObject t) objects.Add(t);
            foreach (var o in objects)
                foreach (var p in Avalonia.AvaloniaPropertyRegistry.Instance.GetRegistered(o))
                    if (Avalonia.Diagnostics.AvaloniaObjectExtensions.GetDiagnostic(o, p).Priority == Avalonia.Data.BindingPriority.Animation)
                        found.Add((v as Avalonia.StyledElement)?.Name ?? v.GetType().Name);
        }
        return found;
    }

    [AvaloniaFact]
    public void Every_Operable_Element_Has_A_Unique_Name_And_Is_Reachable_By_Tab()
    {
        using var s = new ViewScene().WithRows().WithVersions().Show();
        s.Main.UpdateBanner.Show(new AmongGooseInstaller.Core.Launcher.LauncherManifest { Version = "2.1.0" });
        s.Main.Status.Set(StatusKind.Error, 0, "Fehler", details: "x");
        ViewScene.Pump();
        AssertNamed(ViewScene.Operable(s.Window), "Spielen");

        s.Window.Header.SettingsButton.Focus(NavigationMethod.Tab);
        var ring = s.TabRing();
        var names = ring.Select(ViewScene.NameOf).ToList();
        // Order: header, tabs, update hint, rows, links (Shadow Saloon), status bar; minimize/close included (a gap)
        int Index(string n) => names.FindIndex(x => x == n);
        Assert.True(Index("Einstellungen") >= 0 && Index("Minimieren") >= 0 && Index("Schließen") >= 0, string.Join(" › ", names));
        Assert.True(Index("Spielen") < Index("Launcher jetzt aktualisieren"), string.Join(" › ", names));
        Assert.True(Index("Launcher jetzt aktualisieren") < Index("Starten: Among Us (Original)"), string.Join(" › ", names));
        Assert.True(Index("Starten: Among Us (Original)") < Index("Shadow Saloon im Browser öffnen"), string.Join(" › ", names));
        Assert.True(Index("Shadow Saloon im Browser öffnen") < Index("Details anzeigen"), string.Join(" › ", names));
        Assert.DoesNotContain(ring, c => c is ScrollViewer);

        s.Main.SelectedTab = MainTab.Install;
        ViewScene.Pump();
        AssertNamed(ViewScene.Operable(s.Window), "Installieren");
    }

    /// <summary>
    /// Link in running text (InlineUIContainer): capital letters of text and link start at the same height (±1 px,
    /// same baseline as a plain hyperlink), and descenders of the text are not cut off.
    /// </summary>
    internal static void AssertInlineLinkOnBaseline(Window window, TextBlock line)
    {
        using var frame = Styles.StylePreview.Capture(window);
        var origin = Avalonia.VisualExtensions.TranslatePoint(line, new Avalonia.Point(0, 0), window)!.Value;
        int x0 = (int)origin.X, y0 = (int)origin.Y - 4, x1 = (int)(origin.X + line.Bounds.Width), y1 = (int)(origin.Y + line.Bounds.Height) + 4;
        int textTop = int.MaxValue, textBottom = -1, linkTop = int.MaxValue;
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                var c = Styles.StylePreview.Pixel(frame, x, y);
                bool cyan = c.G > 150 && c.B > 140 && c.R < 140;
                bool muted = !cyan && c.B > 120 && c.R > 90 && c.B - c.R < 60;
                if (cyan) linkTop = Math.Min(linkTop, y);
                if (muted) { textTop = Math.Min(textTop, y); textBottom = Math.Max(textBottom, y); }
            }
        Assert.True(Math.Abs(linkTop - textTop) <= 1, $"Link beginnt bei {linkTop}, Text bei {textTop}");
        // Descenders (g, p): at least 11 px from the top edge of capitals to the bottom edge at 12 px font
        Assert.True(textBottom - textTop >= 11, $"Text {textTop}–{textBottom}: descenders cut off?");
    }

    internal static void AssertNamed(IEnumerable<Control> controls, string where)
    {
        var list = controls.ToList();
        Assert.NotEmpty(list);
        var unnamed = list.Where(c => string.IsNullOrWhiteSpace(ViewScene.NameOf(c))).Select(c => $"{c.GetType().Name} {c.Name}").ToList();
        Assert.True(unnamed.Count == 0, $"{where}: without name: {string.Join(", ", unnamed)}");
        var twice = list.GroupBy(ViewScene.NameOf).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Assert.True(twice.Count == 0, $"{where}: doppelte Namen: {string.Join(", ", twice)}");
    }

    private static List<string> Entries(ContextMenu menu) =>
        menu.Items.Select(i => i switch
        {
            Separator => "-",
            MenuItem m => m.Header switch
            {
                string text => text,
                Control c => string.Concat(c.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text)),
                _ => "",
            },
            _ => "?",
        }).ToList();

    private static void ShotOfMenu(ContextMenu menu, string name, string title)
    {
        ViewScene.Pump();
        if (TopLevel.GetTopLevel(menu) is { } top && top.IsVisible) ViewShots.Save(top, name, title);
    }
}

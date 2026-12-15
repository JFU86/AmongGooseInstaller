using AmongGooseInstaller.App.Services;
using AmongGooseInstaller.App.ViewModels;
using AmongGooseInstaller.Core.Profiles;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace AmongGooseInstaller.Tests.Views;

/// <summary>Dialogs D1–D10, welcome and settings in the window: content, start focus, tab cycle, Esc, focus return.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public class OverlayViewTests
{
    public static TheoryData<string> Dialogs => ["D1", "D1b", "D2", "D3", "D4", "D5", "D5b", "D6", "D7", "D8", "D8b", "D9", "D10", "D10f"];

    /// <summary>Opens a dialog like the flows; returns the task with the result.</summary>
    private static Task<int> Open(ViewScene s, string which)
    {
        var d = s.Main.Dialogs;
        string mods = Path.Combine(s.Test.Root, "Steam", "steamapps", "common");
        switch (which)
        {
            case "D1": return d.ShowReinstallAsync("Among Us The Other Roles neu installieren?", ViewScene.Tor480, true, Path.Combine(mods, ViewScene.Tor480.FolderName));
            case "D1b": return d.ShowReinstallAsync("Among Us The Other Roles GMIA 1.4.0 neu installieren?", ViewScene.Gmia141, false, Path.Combine(mods, "x"));
            case "D2": return d.ShowRepairAsync("Among Us The Other Roles", true, Path.Combine(s.Test.Root, "LauncherProfiles"));
            case "D3":
                return d.ShowProfileMismatchAsync(new ProfileCheck
                    { Mismatch = true, ProfileVersion = "2026.9.29", ProfileSource = "Among Us", ModVersion = "2025.3.25", ModName = "The Other Roles" });
            case "D4": return d.ShowNewProfileAsync("The Other Roles", new ProfilePlan { Kind = ProfilePlanKind.NewProfile, ActiveFormat = 7, NeededFormat = 5 });
            case "D5": return d.ShowSetupAsync(false, Path.Combine(s.Test.Root, "Programs", "AmongUsModLauncher"));
            case "D5b": return d.ShowSetupAsync(true, Path.Combine(s.Test.Root, "Programs", "AmongUsModLauncher"));
            case "D6": return d.ShowNewerCopyAsync("2.1.0", new Version(2, 0, 0), true, Path.Combine(s.Test.Root, "Programs", "AmongUsModInstaller.exe"));
            case "D7": return d.ShowUninstallBlockedAsync();
            case "D8":
            case "D8b":
            {
                var task = d.ShowUninstallLauncherAsync(Path.Combine(s.Test.Root, "Programs"),
                [
                    new ModToRemove("Among Us The Other Roles v4.8.0", Path.Combine(mods, "a"), 412_000_000),
                    new ModToRemove("Among Us The Other Roles GMIA 1.4.1", Path.Combine(mods, "b"), 398_000_000),
                ]);
                ViewScene.Pump();
                if (which == "D8b") d.Current!.IsChecked = true;
                return task.ContinueWith(t => t.Result.Answer, TaskScheduler.Default);
            }
            case "D9": return d.ShowUninstallModAsync("Among Us The Other Roles v4.8.0 deinstallieren?", 412_000_000, true, "Ordner: " + mods);
            case "D10":
            case "D10f":
                return d.ShowCrashAsync(new InvalidOperationException("Zustand kaputt"), fatal: which == "D10f", busy: true,
                                        new ReportButtonViewModel(s.Main.Context.Report, s.Ui, "Problembericht kopieren"));
            default: throw new ArgumentOutOfRangeException(nameof(which));
        }
    }

    [AvaloniaTheory]
    [MemberData(nameof(Dialogs))]
    public void Dialog_Shows_Content_Focus_Ring_And_Escape(string which)
    {
        BindingErrors.Start();
        using var s = new ViewScene().WithRows().Show();
        var before = s.Window.Header.SettingsButton;
        before.Focus(NavigationMethod.Tab);
        s.Key(Key.LeftShift);   // last input keyboard

        var result = Open(s, which);
        ViewScene.Pump(5);
        var vm = s.Main.Dialogs.Current!;
        Assert.True(s.Visible("DialogCard"));
        Assert.Equal(vm.Title, s.Find<TextBlock>("DialogTitle").Text);
        Assert.Equal(vm.HasCancel, s.Visible("DialogCancel"));
        Assert.Equal(vm.HasSecondary, s.Visible("DialogSecondary"));
        Assert.Equal(vm.HasKeep, s.Visible("DialogKeep"));
        Assert.Equal(vm.HasWarn, s.Visible("DialogWarn"));
        Assert.Equal(vm.HasCheck, s.Visible("DialogCheck"));
        Assert.Equal(vm.Danger, s.Find<Control>("DialogCard").Classes.Contains("danger"));

        // Start focus: Cancel, if present (D10: main button); visible focus ring, because by keyboard
        string start = vm.FocusPrimary ? "DialogPrimary" : "DialogCancel";
        Assert.Same(s.Find<Button>(start), s.Focused);
        AssertFocusRing((Control)s.Focused!);

        ViewShots.Save(s.Window, "40-dialog-" + which, vm.Title);

        // Tab stays in the card; all buttons named and unique
        var card = s.Find<Control>("DialogCard");
        var ring = s.TabRing();
        Assert.All(ring, c => Assert.True(card.IsVisualAncestorOf(c), $"{c.GetType().Name} {c.Name} lies outside the card"));
        Assert.Contains(s.Find<Button>("DialogPrimary"), ring);
        MainWindowViewTests.AssertNamed(ViewScene.Operable(card), which);

        if (vm.HasDetails)
        {
            s.Click(s.Find<Control>("DialogDetailsLink"));
            Assert.True(s.Visible("DialogDetailsBox"));
            Assert.Equal("Details", ViewScene.NameOf(s.Find<TextBox>("DialogDetailsBox")));
            ViewShots.Save(s.Window, "41-dialog-" + which + "-details", vm.Title + " – Details offen");
        }

        // Esc: result 0, focus back on the gear
        s.Key(Key.Escape);
        Assert.True(Styles.StylePreview.PumpUntil(() => result.IsCompleted, 3000));
        Assert.Equal(0, result.Result);
        Assert.False(s.Visible("DialogCard"));
        Assert.True(Styles.StylePreview.PumpUntil(() => ReferenceEquals(s.Focused, before), 2000), "Focus not back: " + s.FocusedName);
        BindingErrors.AssertNone();
    }

    /// <summary>Focus by keyboard: pseudo-class :focus-visible and the focus frame of the template is really visible.</summary>
    internal static void AssertFocusRing(Control focused)
    {
        Assert.Contains(":focus-visible", focused.Classes);
        var ring = focused.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Classes.Contains("FocusRing"));
        Assert.True(ring != null, $"{focused.Name}: template without focus frame");
        Assert.True(ring!.IsEffectivelyVisible, $"{focused.Name}: Fokusrahmen unsichtbar");
    }

    [AvaloniaFact]
    public void D8_Check_Adds_Rows_And_Renames_The_Primary_Button()
    {
        using var s = new ViewScene().WithRows().Show();
        _ = Open(s, "D8");
        ViewScene.Pump(5);
        Assert.Equal("Launcher entfernen", s.Main.Dialogs.Current!.PrimaryText);
        s.Click(s.Find<CheckBox>("DialogCheck"));
        Assert.True(s.Main.Dialogs.Current!.IsChecked);
        Assert.Equal("Alles endgültig löschen", s.Main.Dialogs.Current.PrimaryText);
        Assert.Equal(2, s.Main.Dialogs.Current.LinesAfter.Count);
        Assert.True(s.Visible("DialogItemsAfter"));
        s.Key(Key.Escape);
    }

    [AvaloniaFact]
    public void D10_Report_Button_Copies_And_Announces_Politely()
    {
        using var s = new ViewScene().WithRows().Show();
        var result = Open(s, "D10");
        ViewScene.Pump(5);
        var secondary = s.Find<Button>("DialogSecondary");
        Assert.Equal("Problembericht kopieren", ViewScene.NameOf(secondary));
        Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(secondary));
        var peer = ControlAutomationPeer.CreatePeerForElement(secondary);
        var changed = new List<string>();
        peer.PropertyChanged += (_, e) => changed.Add(e.Property.ToString() ?? "");

        s.Click(secondary);
        Assert.True(Styles.StylePreview.PumpUntil(() => s.Ui.ClipboardText != null, 3000), "Report not copied");
        Assert.Equal("✔ Kopiert", secondary.Content);
        Assert.Equal("Problembericht kopiert", ViewScene.NameOf(secondary));
        Assert.Equal(AutomationLiveSetting.Polite, peer.GetLiveSetting());
        Assert.NotEmpty(changed);   // the name changed: Windows reports that for live regions as LiveRegionChanged
        Assert.False(result.IsCompleted);   // copying does not close
        s.Click(s.Find<Button>("DialogPrimary"));
        Assert.True(Styles.StylePreview.PumpUntil(() => result.IsCompleted, 3000));
        Assert.Equal(2, result.Result);
    }

    /// <summary>
    /// D10 with "✔ Kopiert", then D3 in the same overlay: the second button shows "Trotzdem starten" with a matching
    /// name (before, the code-behind set content and name locally and overwrote the bindings permanently).
    /// </summary>
    [AvaloniaFact]
    public void Secondary_Button_Of_D3_After_D10_Shows_Its_Own_Text_And_Name()
    {
        BindingErrors.Start();
        using var s = new ViewScene().WithRows().Show();
        var crash = Open(s, "D10");
        ViewScene.Pump(5);
        var secondary = s.Find<Button>("DialogSecondary");
        s.Click(secondary);
        Assert.True(Styles.StylePreview.PumpUntil(() => ViewScene.NameOf(secondary) == "Problembericht kopiert", 3000), ViewScene.NameOf(secondary));
        Assert.Equal("✔ Kopiert", secondary.Content);

        var d3 = Open(s, "D3");   // displaces D10
        ViewScene.Pump(5);
        Assert.Equal(-1, crash.Result);
        Assert.Equal("Trotzdem starten", secondary.Content);
        Assert.Equal("Trotzdem starten", ViewScene.NameOf(secondary));
        Assert.Equal(AutomationLiveSetting.Off, AutomationProperties.GetLiveSetting(secondary));
        s.Click(secondary);
        Assert.True(Styles.StylePreview.PumpUntil(() => d3.IsCompleted, 3000));
        Assert.Equal(1, d3.Result);

        // And D10 again: label of the report button, polite announcement
        _ = Open(s, "D10");
        ViewScene.Pump(5);
        Assert.Equal("Problembericht kopieren", secondary.Content);
        Assert.Equal("Problembericht kopieren", ViewScene.NameOf(secondary));
        Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(secondary));
        s.Main.Dialogs.Close(0);
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public void A_Second_Dialog_Replaces_The_First_And_Focus_Still_Returns()
    {
        using var s = new ViewScene().WithRows().Show();
        s.Window.Header.SettingsButton.Focus(NavigationMethod.Tab);
        var first = Open(s, "D1");
        ViewScene.Pump(5);
        var second = Open(s, "D10");
        ViewScene.Pump(5);
        Assert.Equal(-1, first.Result);
        Assert.Same(s.Find<Button>("DialogPrimary"), s.Focused);
        s.Key(Key.Escape);
        Assert.True(Styles.StylePreview.PumpUntil(() => second.IsCompleted, 3000));
        Assert.True(Styles.StylePreview.PumpUntil(() => ReferenceEquals(s.Focused, s.Window.Header.SettingsButton), 2000), s.FocusedName);
    }

    [AvaloniaFact]
    public void Welcome_Shows_Summary_Settings_And_Returns_Focus()
    {
        BindingErrors.Start();
        using var s = new ViewScene().WithRows().Show();
        var tab = s.Find<RadioButton>("TabPlay");
        tab.Focus(NavigationMethod.Tab);
        s.Key(Key.LeftShift);

        var shown = s.Main.Welcome.ShowAsync();
        Assert.True(Styles.StylePreview.PumpUntil(() => s.Visible("WelcomeCard") && !s.Main.Welcome.IsChecking, 5000));
        ViewScene.Pump(5);
        Assert.Same(s.Find<Button>("WelcomeGo"), s.Focused);
        Assert.Equal("Willkommen beim Among Goose Mod Launcher", s.Find<TextBlock>("WelcomeTitle").Text);
        Assert.True(s.Visible("WelcomeSummary"));
        Assert.False(s.Visible("WelcomeSettings"));
        Assert.Equal(3, s.Main.Welcome.SummaryLines.Count);
        ViewShots.Save(s.Window, "50-welcome", "Welcome, collapsed (recommendation)");

        s.Main.Welcome.ModShortcutChecked = false;
        ViewScene.Pump(5);
        Assert.True(Styles.StylePreview.PumpUntil(() => s.Visible("WelcomeResetLink"), 3000));
        ViewShots.Save(s.Window, "51-welcome-custom", "Welcome, own settings with link back");

        s.Click(s.Find<Control>("WelcomeAdvanced"));
        Assert.True(s.Main.Welcome.AdvancedOpen);
        Assert.True(Styles.StylePreview.PumpUntil(() => s.Visible("WelcomeSettings") && s.Visible("WelcomeHint"), 3000));
        var card = s.Find<Control>("WelcomeCard");
        MainWindowViewTests.AssertNamed(ViewScene.Operable(card), "Willkommen");
        ViewShots.Save(s.Window, "52-welcome-advanced", "Welcome, advanced options open");

        s.Find<Button>("WelcomeGo").Focus(NavigationMethod.Tab);
        var ring = s.TabRing();
        Assert.All(ring, c => Assert.True(card.IsVisualAncestorOf(c), $"{c.GetType().Name} {c.Name} outside"));

        s.Key(Key.Escape);
        Assert.True(Styles.StylePreview.PumpUntil(() => shown.IsCompleted, 5000));
        Assert.False(s.Visible("WelcomeCard"));
        Assert.True(Styles.StylePreview.PumpUntil(() => ReferenceEquals(s.Focused, tab), 2000), "Focus not back: " + s.FocusedName);
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public void Settings_Open_By_Keyboard_Show_Every_Section_And_Return_Focus()
    {
        BindingErrors.Start();
        using var s = new ViewScene().WithRows().Show();
        var gear = s.Window.Header.SettingsButton;
        gear.Focus(NavigationMethod.Tab);
        s.Key(Key.Enter);
        Assert.True(Styles.StylePreview.PumpUntil(() => s.Visible("SettingsCard"), 5000), "Settings not open");
        ViewScene.Pump(5);
        Assert.Same(s.Find<Button>("SettingsDone"), s.Focused);
        Assert.Equal("Fertig", ViewScene.NameOf(s.Find<Button>("SettingsDone")));
        Assert.True(s.Visible("SettingsSetupButton"));   // not set up
        Assert.False(s.Visible("SettingsDesktopLine"));
        Assert.Equal("Version 2.0.0 · Änderungen gelten sofort.", s.Find<TextBlock>("SettingsVersion").Text);
        ViewShots.Save(s.Window, "60-settings", "Settings (not set up)");

        s.Click(s.Find<Control>("SettingsAdvanced"));
        Assert.True(Styles.StylePreview.PumpUntil(() => s.Visible("SettingsAdvancedPanel"), 3000));
        Assert.True(s.Visible("SettingsDataFolderButton"));
        var card = s.Find<Control>("SettingsCard");
        MainWindowViewTests.AssertNamed(ViewScene.Operable(card), "Einstellungen");
        ViewShots.Save(s.Window, "61-settings-advanced", "Settings, advanced options open");

        s.Find<Button>("SettingsDone").Focus(NavigationMethod.Tab);
        var ring = s.TabRing();
        Assert.All(ring, c => Assert.True(card.IsVisualAncestorOf(c), $"{c.GetType().Name} {c.Name} outside"));

        // Copy report: feedback as a polite announcement
        var report = s.Find<Button>("SettingsReportButton");
        Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(report));
        s.Click(report);
        Assert.True(Styles.StylePreview.PumpUntil(() => ViewScene.NameOf(report) == "Problembericht kopiert", 3000), ViewScene.NameOf(report));

        s.Key(Key.Escape);
        Assert.False(s.Main.Settings.IsOpen);
        Assert.True(Styles.StylePreview.PumpUntil(() => ReferenceEquals(s.Focused, gear), 2000), "Focus not back: " + s.FocusedName);
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public void Escape_Closes_Dialog_Before_Settings()
    {
        using var s = new ViewScene().WithRows().Show();
        ViewScene.Run(s.Main.Settings.OpenAsync());
        _ = Open(s, "D7");
        ViewScene.Pump(5);
        s.Key(Key.Escape);
        Assert.False(s.Main.Dialogs.IsOpen);
        Assert.True(s.Main.Settings.IsOpen);
        Assert.True(Styles.StylePreview.PumpUntil(() => ReferenceEquals(s.Focused, s.Find<Button>("SettingsDone")), 2000), s.FocusedName);
        s.Key(Key.Escape);
        Assert.False(s.Main.Settings.IsOpen);
    }

    /// <summary>"Los geht's" locked (location not allowed): start focus on the first operable element of the card.</summary>
    [AvaloniaFact]
    public void Welcome_Start_Focus_Falls_Back_When_Go_Is_Disabled()
    {
        using var s = new ViewScene().WithRows().Show();
        s.Find<RadioButton>("TabPlay").Focus(NavigationMethod.Tab);
        s.Key(Key.LeftShift);
        s.Test.Core.Location.Remembered = Path.GetPathRoot(s.Test.Root);   // whole drive: locked
        _ = s.Main.Welcome.ShowAsync(again: true);
        Assert.True(Styles.StylePreview.PumpUntil(() => s.Visible("WelcomeCard") && !s.Main.Welcome.IsChecking, 5000));
        ViewScene.Pump(5);
        Assert.True(s.Main.Welcome.Blocked);
        var go = s.Find<Button>("WelcomeGo");
        Assert.False(go.IsEffectivelyEnabled);
        var card = s.Find<Control>("WelcomeCard");
        var focused = Assert.IsAssignableFrom<Control>(s.Focused);
        Assert.True(card.IsVisualAncestorOf(focused), "Focus outside: " + s.FocusedName);
        Assert.True(focused.IsEffectivelyEnabled);
        Assert.Same(App.Views.MainWindow.FirstFocusable(card), focused);
        s.Key(Key.Escape);
    }

    /// <summary>WindowChrome, title bar 36 px: even with an open overlay the window can be dragged at the top.</summary>
    [AvaloniaFact]
    public void Window_Can_Be_Dragged_At_The_Top_While_An_Overlay_Is_Open()
    {
        using var s = new ViewScene().WithRows().Show();
        int drags = 0;
        s.Window.MoveDrag = _ => drags++;
        ViewScene.Run(s.Main.Settings.OpenAsync());
        ViewScene.Pump(5);
        s.Window.MouseDown(new Point(300, 10), MouseButton.Left);
        s.Window.MouseUp(new Point(300, 10), MouseButton.Left);
        Assert.Equal(1, drags);
        s.Window.MouseDown(new Point(300, 60), MouseButton.Left);   // below the title bar: no dragging
        s.Window.MouseUp(new Point(300, 60), MouseButton.Left);
        Assert.Equal(1, drags);
        Assert.True(s.Main.Settings.IsOpen);
    }

    /// <summary>
    /// With an open overlay screen readers do not reach the window below. The automation tree from the
    /// window then contains only the card; after closing everything is back.
    /// </summary>
    [AvaloniaFact]
    public void Overlays_Hide_What_Lies_Beneath_From_Screen_Readers()
    {
        using var s = new ViewScene().WithRows().Show();
        const string play = "Starten: Among Us (Original)";
        Assert.Contains(play, Reachable(s.Window));

        ViewScene.Run(s.Main.Settings.OpenAsync());
        ViewScene.Pump(5);
        var names = Reachable(s.Window);
        Assert.DoesNotContain(play, names);
        Assert.DoesNotContain("Minimieren", names);   // title bar
        Assert.Contains("Fertig", names);

        var task = Open(s, "D7");   // Dialog over the settings: the settings disappear too
        ViewScene.Pump(5);
        names = Reachable(s.Window);
        Assert.DoesNotContain("Fertig", names);
        Assert.Contains(s.Main.Dialogs.Current!.PrimaryText, names);

        s.Main.Dialogs.Close(0);
        ViewScene.Pump(5);
        Assert.Contains("Fertig", Reachable(s.Window));
        s.Main.Settings.Close();
        ViewScene.Pump(5);
        Assert.Contains(play, Reachable(s.Window));
        Assert.True(task.IsCompleted);
    }

    /// <summary>Also with the welcome: the window below disappears, a dialog above also covers the welcome.</summary>
    [AvaloniaFact]
    public void Welcome_Hides_What_Lies_Beneath_From_Screen_Readers()
    {
        using var s = new ViewScene().WithRows().Show();
        const string play = "Starten: Among Us (Original)";

        var shown = s.Main.Welcome.ShowAsync();
        Assert.True(Styles.StylePreview.PumpUntil(() => s.Visible("WelcomeCard") && !s.Main.Welcome.IsChecking, 5000));
        ViewScene.Pump(5);
        var names = Reachable(s.Window);
        Assert.DoesNotContain(play, names);
        string go = AutomationProperties.GetName(s.Find<Button>("WelcomeGo")) is { Length: > 0 } n ? n : (string)s.Find<Button>("WelcomeGo").Content!;
        Assert.Contains(go, names);

        var task = Open(s, "D7");
        ViewScene.Pump(5);
        names = Reachable(s.Window);
        Assert.DoesNotContain(go, names);
        Assert.Contains(s.Main.Dialogs.Current!.PrimaryText, names);

        s.Main.Dialogs.Close(0);
        ViewScene.Pump(5);
        Assert.Contains(go, Reachable(s.Window));
        s.Key(Key.Escape);
        Assert.True(Styles.StylePreview.PumpUntil(() => shown.IsCompleted, 5000));
        ViewScene.Pump(5);
        Assert.Contains(play, Reachable(s.Window));
        Assert.True(task.IsCompleted);
    }

    /// <summary>Names of all elements a screen reader reaches via the automation tree from the window.</summary>
    private static HashSet<string> Reachable(Window window)
    {
        var names = new HashSet<string>();
        var stack = new Stack<AutomationPeer>([ControlAutomationPeer.CreatePeerForElement(window)]);
        while (stack.Count > 0)
        {
            var peer = stack.Pop();
            if (peer.GetName() is { Length: > 0 } name) names.Add(name);
            foreach (var child in peer.GetChildren()) stack.Push(child);
        }
        return names;
    }

    [AvaloniaFact]
    public void Overlay_Backdrop_Blocks_The_Mouse()
    {
        using var s = new ViewScene().WithRows().Show();
        ViewScene.Run(s.Main.Settings.OpenAsync());
        ViewScene.Pump(5);
        var tab = s.Find<RadioButton>("TabInstall");
        s.Click(tab);   // lies under the dimming
        Assert.True(s.Main.IsPlayTab);
    }
}

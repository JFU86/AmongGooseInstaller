using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using AmongGooseInstaller.App.Services;
using AmongGooseInstaller.App.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Data;
using Avalonia.Diagnostics;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using Path = Avalonia.Controls.Shapes.Path;

namespace AmongGooseInstaller.Tests.Views;

/// <summary>
/// Colored icons: the base style <c>Path.IconPath</c> sets Stroke via a class and thus has
/// the priority StyleTrigger; a style with only type and name has the lower priority Style and loses,
/// even if it is closer to the element. The views therefore take <c>.IconPath</c> into their selectors.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public class IconColorTests
{
    internal static void AssertBrush(string key, IBrush? actual, string what)
    {
        var expected = Assert.IsAssignableFrom<ISolidColorBrush>(Application.Current!.FindResource(key));
        var got = Assert.IsAssignableFrom<ISolidColorBrush>(actual);
        Assert.True(expected.Color == got.Color, $"{what}: {got.Color} statt {key} ({expected.Color})");
    }

    /// <summary>Proof of the mechanism on Avalonia 12.2.1: name alone loses against the class, with a class the closer style wins.</summary>
    [AvaloniaFact]
    public void Class_Selector_Outranks_Name_Selector_And_Closer_Class_Selector_Wins()
    {
        var byName = new Path { Name = "ByName", Classes = { "IconPath" }, Data = Geometry.Parse("M0,0 L10,10") };
        var byClass = new Path { Name = "ByClass", Classes = { "IconPath" }, Data = Geometry.Parse("M0,0 L10,10") };
        var panel = new StackPanel { Children = { byName, byClass } };
        panel.Styles.Add(new Style(x => x.OfType<Path>().Name("ByName")) { Setters = { new Setter(Shape.StrokeProperty, Brushes.Red) } });
        panel.Styles.Add(new Style(x => x.OfType<Path>().Name("ByClass").Class("IconPath")) { Setters = { new Setter(Shape.StrokeProperty, Brushes.Red) } });
        var window = new Window { Content = panel, Foreground = Brushes.White };
        window.Show();
        ViewScene.Pump();

        // Base style (App, class) beats the closer style without a class: Stroke stays the font color
        Assert.Equal(BindingPriority.StyleTrigger, byName.GetDiagnostic(Shape.StrokeProperty).Priority);
        Assert.NotEqual(Colors.Red, Assert.IsAssignableFrom<ISolidColorBrush>(byName.Stroke).Color);
        // Same priority: the closer style wins
        Assert.Equal(Colors.Red, Assert.IsAssignableFrom<ISolidColorBrush>(byClass.Stroke).Color);
        window.Close();
    }

    [AvaloniaFact]
    public void Tile_Icon_Is_Red_And_Faint_When_Dim()
    {
        using var s = new ViewScene().WithRows().Show();
        var rows = ViewScene.All<App.Views.ModRowView>(s.Window).ToList();
        var original = ViewScene.FindIn<Path>(rows[0], "TileIcon");
        Assert.True(original.IsEffectivelyVisible);   // test folder: no real EXE, hence package icon
        AssertBrush("RedBrush", original.Stroke, "Tile original");
        AssertBrush("FaintBrush", ViewScene.FindIn<Path>(rows[3], "TileIcon").Stroke, "Tile dimmed");
    }

    [AvaloniaFact]
    public void Status_Icon_Has_The_Color_Of_Its_Kind()
    {
        using var s = new ViewScene().WithRows().Show();
        var icon = s.Find<Path>("StatusIcon");
        (StatusKind Kind, string Brush)[] kinds =
            [(StatusKind.Info, "CyanBrush"), (StatusKind.Busy, "CyanBrush"), (StatusKind.Success, "GreenBrush"),
             (StatusKind.Error, "RedBrush"), (StatusKind.Warning, "AmberBrush"), (StatusKind.Info, "CyanBrush")];
        foreach (var (kind, brush) in kinds)
        {
            s.Main.Status.Set(kind, 10, "Meldung");
            ViewScene.Pump();
            AssertBrush(brush, icon.Stroke, "Statussymbol " + kind);
        }
    }

    [AvaloniaFact]
    public void Dialog_Badge_Is_Amber_And_Red_When_Dangerous()
    {
        using var s = new ViewScene().WithRows().Show();
        _ = s.Main.Dialogs.ShowUninstallBlockedAsync();
        ViewScene.Pump(5);
        Assert.False(s.Main.Dialogs.Current!.Danger);
        AssertBrush("AmberBrush", s.Find<Path>("DialogBadgeIcon").Stroke, "Badge D7");
        s.Main.Dialogs.Close(0);
        ViewScene.Pump();

        _ = s.Main.Dialogs.ShowUninstallModAsync("Mod deinstallieren?", 1000, true, "Ordner: x");
        ViewScene.Pump(5);
        Assert.True(s.Main.Dialogs.Current!.Danger);
        AssertBrush("RedBrush", s.Find<Path>("DialogBadgeIcon").Stroke, "Badge D9");
        s.Main.Dialogs.Close(0);
    }

    [AvaloniaFact]
    public void Settings_Setup_Icon_Is_Amber_Then_Green()
    {
        using var s = new ViewScene().WithRows().Show();
        ViewScene.Run(s.Main.Settings.OpenAsync());
        ViewScene.Pump(5);
        AssertBrush("AmberBrush", s.Find<Path>("SettingsSetupIcon").Stroke, "not set up");

        string exe = s.Test.Core.Setup.InstalledExe;
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(exe)!);
        File.WriteAllText(exe, "launcher");
        ViewScene.Run(s.Main.Settings.UpdateAsync());
        ViewScene.Pump();
        Assert.True(s.Main.Settings.IsSetUp);
        AssertBrush("GreenBrush", s.Find<Path>("SettingsSetupIcon").Stroke, "set up");
    }

    [AvaloniaFact]
    public void Location_Message_Icon_Is_Red_Or_Amber()
    {
        using var s = new ViewScene().WithRows().WithVersions().Show();
        s.Main.SelectedTab = MainTab.Install;
        var location = s.Main.Install.Location;
        location.Apply(new LocationState { Available = true, Label = "Speicherort", Path = @"C:\Programme\Mods", Message = "Verboten.", MessageKind = LocationMessageKind.Error, Blocked = true });
        ViewScene.Pump();
        var icon = s.Find<Path>("LocationMessageIcon");
        AssertBrush("MenuRedBrush", icon.Stroke, "Message error");
        AssertBrush("MenuRedBrush", s.Find<TextBlock>("LocationMessageText").Foreground, "Message text error");
        location.Apply(new LocationState { Available = true, Label = "Speicherort", Path = @"D:\Mods", Message = "Wenig Platz.", MessageKind = LocationMessageKind.Warning });
        ViewScene.Pump();
        AssertBrush("AmberBrush", icon.Stroke, "Message warning");
    }

    /// <summary>
    /// Guard for new cases: no style of a view without a class or pseudo-class may set stroke properties of a
    /// path with the class IconPath – it would silently lose against the base style.
    /// </summary>
    [Fact]
    public void No_Classless_View_Style_Sets_Stroke_Of_An_IconPath()
    {
        XNamespace av = "https://github.com/avaloniaui";
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        string[] iconProps = ["Stroke", "StrokeThickness", "StrokeLineCap", "StrokeJoin"];
        var found = new List<string>();
        string views = System.IO.Path.Combine(SourceRoot(), "src", "AmongGooseInstaller.App", "Views");
        foreach (string file in Directory.GetFiles(views, "*.axaml", SearchOption.AllDirectories))
        {
            var doc = XDocument.Load(file);
            foreach (var style in doc.Descendants(av + "Style"))
            {
                string sel = (string?)style.Attribute("Selector") ?? "";
                if (sel.StartsWith('^') || sel.Contains("/template/", StringComparison.Ordinal)) continue;
                if (sel.Contains('.') || Regex.IsMatch(sel, @":(?!is\()")) continue;   // with class or pseudo-class: StyleTrigger
                var props = style.Elements(av + "Setter").Select(e => (string?)e.Attribute("Property")).ToHashSet();
                if (!iconProps.Any(props.Contains)) continue;
                string[] parts = sel.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var target = Regex.Match(parts[^1], @"^(\w*)(?:#(\w+))?$");
                var ancestor = parts.Length > 1 ? Regex.Match(parts[0], @"^(\w*)(?:#(\w+))?$") : null;
                foreach (var e in doc.Descendants())
                {
                    if (!Matches(e, target)) continue;
                    if (ancestor != null && !e.Ancestors().Any(a => Matches(a, ancestor))) continue;
                    if (((string?)e.Attribute("Classes") ?? "").Split(' ').Contains("IconPath"))
                        found.Add($"{System.IO.Path.GetFileName(file)}: {sel} → {(string?)e.Attribute(x + "Name") ?? e.Name.LocalName}");
                }
            }
        }
        Assert.True(found.Count == 0, "Style without a class loses against Path.IconPath (put .IconPath into the selector):\n" + string.Join("\n", found));

        bool Matches(XElement e, Match m) =>
            (m.Groups[1].Value.Length == 0 || e.Name == av + m.Groups[1].Value)
            && (!m.Groups[2].Success || (string?)e.Attribute(x + "Name") == m.Groups[2].Value)
            && e.Name != av + "Style" && e.Name != av + "Setter";
    }

    internal static string SourceRoot([CallerFilePath] string here = "") =>
        System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(here)!, "..", "..", ".."));
}

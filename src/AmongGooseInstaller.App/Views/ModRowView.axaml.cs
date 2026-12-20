using System.Collections.Concurrent;
using Path = Avalonia.Controls.Shapes.Path;
using AmongGooseInstaller.App.ViewModels;
using AmongGooseInstaller.Core.Icons;
using AmongGooseInstaller.Core.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;

namespace AmongGooseInstaller.App.Views;

/// <summary>
/// Mod row: load icon, open the menu behind ⋯ and the version picker (icon of Among Us.exe via <c>OriginalIcon</c>).
/// </summary>
public partial class ModRowView : UserControl
{
    // Read icons once per file, not on every rebuild of the list
    private static readonly ConcurrentDictionary<string, Bitmap?> IconCache = new(StringComparer.OrdinalIgnoreCase);

    public ModRowView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => UpdateIcon();
    }

    private ModRowViewModel? RowVm => DataContext as ModRowViewModel;

    /// <summary>For tests: most recently opened menu.</summary>
    internal ContextMenu? OpenMenu { get; private set; }

    // ── Icon ─────────────────────────────────────────────────────────────────

    private void UpdateIcon()
    {
        ShowImage(null);
        var row = RowVm;
        if (row == null) return;
        if (row.IconName != null)
        {
            ShowImage(LoadAsset(row.IconName), 38);
            return;
        }
        if (!row.IsOriginal || string.IsNullOrEmpty(row.OriginalExe)) return;
        string exe = row.OriginalExe;
        if (IconCache.TryGetValue(exe, out var cached))
        {
            ShowImage(cached, 34);
            return;
        }
        // Read the icon of Among Us.exe in the background (PeIconReader, without System.Drawing); fallback: package icon
        _ = Task.Run(() =>
        {
            var bmp = ReadExeIcon(exe);
            IconCache[exe] = bmp;
            Dispatcher.UIThread.Post(() =>
            {
                if (ReferenceEquals(RowVm, row)) ShowImage(bmp, 34);
            });
        });
    }

    private void ShowImage(Bitmap? bmp, double size = 38)
    {
        TileImage.Source = bmp;
        TileImage.Width = TileImage.Height = size;
        TileImage.IsVisible = bmp != null;
        TileGlyph.IsVisible = bmp == null;
        Tile.Classes.Set("hasIcon", bmp != null);
    }

    private static Bitmap? LoadAsset(string name) => IconCache.GetOrAdd("asset:" + name, _ =>
    {
        try
        {
            using var s = AssetLoader.Open(new Uri($"avares://AmongUsModInstaller/Assets/ModIcons/{name}"));
            return new Bitmap(s);
        }
        catch (Exception)
        {
            return null;
        }
    });

    internal static Bitmap? ReadExeIcon(string exe)
    {
        try
        {
            byte[]? ico = PeIconReader.ReadMainIcon(exe);
            if (ico == null) return null;
            using var ms = new MemoryStream(ico);
            return new Bitmap(ms);
        }
        catch (Exception)
        {
            return null;
        }
    }

    // ── Menus ────────────────────────────────────────────────────────────────

    private void OnMoreClick(object? sender, RoutedEventArgs e)
    {
        var row = RowVm;
        if (row == null || sender is not Control button) return;
        var menu = NewMenu();
        // "View game files" and "Open in Steam" also during work
        menu.Items.Add(Item(row.FilesHeader, "IconFolder", "CyanBrush", row.ShowFilesCommand));
        if (row.IsOriginal)
        {
            menu.Items.Add(Item(Strings.ModRow_Menu_OpenInSteam, "IconLink", "CyanBrush", row.OpenInSteamCommand));
        }
        else
        {
            var reinstall = Item(row.ReinstallHeader, "IconRepair", "CyanBrush", row.ReinstallCommand, row.ReinstallEnabled);
            if (row.ReinstallTip != null)
            {
                ToolTip.SetTip(reinstall, row.ReinstallTip);
                ToolTip.SetShowOnDisabled(reinstall, true);
            }
            menu.Items.Add(reinstall);
            menu.Items.Add(Item(Strings.Dialog_Repair_Button, "IconWrench", "CyanBrush", row.RepairCommand, row.CanAct));
            menu.Items.Add(Separator());
            var uninstall = Item(row.UninstallHeader, "IconTrash", "MenuRedBrush", row.UninstallCommand, row.CanAct);
            uninstall.Foreground = Brush("MenuRedBrush");
            menu.Items.Add(uninstall);
        }
        Show(menu, button);
    }

    private void OnVersionClick(object? sender, RoutedEventArgs e)
    {
        var row = RowVm;
        if (row == null || sender is not Control button) return;
        var menu = NewMenu();
        foreach (var copy in row.CopyItems)
        {
            var header = new StackPanel { Orientation = Orientation.Horizontal };
            header.Children.Add(new TextBlock
            {
                Text = copy.Label, FontWeight = copy.IsSelected ? FontWeight.SemiBold : FontWeight.Normal,
            });
            if (copy.When != null)
                header.Children.Add(new TextBlock
                {
                    Text = copy.When, FontSize = 12, VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Brush("MenuSubBrush"),
                });
            var item = new MenuItem { Header = header, Command = copy.SelectCommand, CommandParameter = copy.Copy, Theme = ItemTheme() };
            AutomationProperties_SetName(item, CopyItemName(copy));
            if (copy.IsSelected) item.Icon = Icon("IconCheck", "CyanBrush");
            menu.Items.Add(item);
        }
        menu.Items.Add(Separator());
        menu.Items.Add(Item(Strings.ModRow_Menu_InstallAnother, "IconDownload", "CyanBrush", row.InstallAnotherCommand));
        if (row.HasUpdateMenu)
        {
            var update = Item(row.UpdateMenuText!, "IconRepair", "AmberBrush", row.UpdateFromMenuCommand);
            update.Foreground = Brush("AmberBrush");
            menu.Items.Add(update);
        }
        Show(menu, button);
    }

    /// <summary>Name of an entry in the version menu, e.g. "Copy 2, installed 2026-10-02, selected".</summary>
    internal static string CopyItemName(CopyItemViewModel copy) =>
        string.Join(", ", new[] { copy.Label, copy.When?.Trim(), copy.IsSelected ? Strings.ModRow_CopySelected : null }.Where(p => !string.IsNullOrEmpty(p)));

    private static void AutomationProperties_SetName(MenuItem item, string name) =>
        Avalonia.Automation.AutomationProperties.SetName(item, name);

    private void Show(ContextMenu menu, Control button)
    {
        // Right-aligned below the button, above it when there is little space (distance 4)
        menu.PlacementTarget = button;
        menu.Placement = PlacementMode.BottomEdgeAlignedRight;
        menu.VerticalOffset = 4;
        OpenMenu = menu;
        menu.Open(button);
    }

    private static ContextMenu NewMenu() => new() { Theme = Res<ControlTheme>("DarkMenu") };

    private static ControlTheme? ItemTheme() => Res<ControlTheme>("DarkMenuItem");

    private static Separator Separator() => new() { Theme = Res<ControlTheme>("DarkMenuSeparator") };

    private static MenuItem Item(string header, string icon, string iconBrush, System.Windows.Input.ICommand command, bool enabled = true)
    {
        var item = new MenuItem
        {
            Header = header, Command = command, Theme = ItemTheme(), Icon = Icon(icon, iconBrush),
        };
        if (!enabled) item.IsEnabled = false;
        return item;
    }

    private static Path Icon(string geometry, string brush)
    {
        var path = new Path { Data = Res<Geometry>(geometry), Stroke = Brush(brush) };
        path.Classes.Add("IconPath");
        return path;
    }

    private static IBrush? Brush(string key) => Res<IBrush>(key);

    private static T? Res<T>(string key) where T : class => Conv.FindResource(key) as T;
}

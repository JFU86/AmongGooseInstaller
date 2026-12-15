using AmongGooseInstaller.App.ViewModels;
using AmongGooseInstaller.Core.Mods;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Platform;
using Path = Avalonia.Controls.Shapes.Path;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AmongGooseInstaller.Tests.Styles;

/// <summary>One state in the preview window: name (label) and how it is set on the control.</summary>
internal sealed record PreviewState(string Name, Action<Control> Apply);

/// <summary>One kind of control: a preview window with one cell per state.</summary>
internal sealed record PreviewKind(string File, string Title, Func<Control> Create, IReadOnlyList<PreviewState> States);

/// <summary>
/// Preview window for the styles: every kind in every state side by side, pseudo-classes set by hand
/// (headless knows no real mouse). The WPF counterpart in the scratchpad builds the same arrangement for the original design.
/// </summary>
internal static class StylePreview
{
    public static readonly PreviewState Normal = new("normal", _ => { });
    public static readonly PreviewState PointerOver = new("pointerover", c => Pseudo(c, ":pointerover"));
    public static readonly PreviewState Pressed = new("pressed", c => Pseudo(c, ":pointerover", ":pressed"));
    public static readonly PreviewState Disabled = new("disabled", c => c.IsEnabled = false);
    public static readonly PreviewState Checked = new("checked", c => ((ToggleButton)c).IsChecked = true);
    public static readonly PreviewState CheckedOver = new("checked+pointerover", c =>
    {
        ((ToggleButton)c).IsChecked = true;
        Pseudo(c, ":pointerover");
    });
    public static readonly PreviewState CheckedDisabled = new("checked+disabled", c =>
    {
        ((ToggleButton)c).IsChecked = true;
        c.IsEnabled = false;
    });
    public static readonly PreviewState FocusVisible = new("focus-visible", c => Pseudo(c, ":focus", ":focus-visible"));
    public static readonly PreviewState Focus = new("focus", c => Pseudo(c, ":focus"));

    public static T Resource<T>(string key) where T : class =>
        Application.Current!.FindResource(key) as T ?? throw new InvalidOperationException($"Resource {key} missing");

    public static ControlTheme Theme(string key) => Resource<ControlTheme>(key);

    public static void Pseudo(Control c, params string[] names)
    {
        foreach (string name in names) ((IPseudoClasses)c.Classes).Set(name, true);
    }

    /// <summary>
    /// Icon as in the WPF counterpart (<c>Width = Height = size</c>, <c>Stretch Uniform</c>, stroke 2 from IconPath),
    /// by the rule (<see cref="UniformLikeWpf"/>).
    /// </summary>
    public static Path Icon(string key, double size = 18, string? brush = null)
    {
        var path = new Path { Data = Resource<Geometry>(key), Stretch = Stretch.Uniform };
        if (!double.IsNaN(size)) UniformLikeWpf(path, size, size, 2);
        path.Classes.Add("IconPath");
        if (brush != null) path.Stroke = Resource<IBrush>(brush);
        return path;
    }

    /// <summary>
    /// WPF stretches a path with a stroke to (width − stroke) × (height − stroke) and aligns the stretched shape by
    /// its alignment; Avalonia stretches without the stroke and draws at the top left. It becomes equal with the size of the
    /// stretched shape and a margin larger by half the stroke width.
    /// </summary>
    public static void UniformLikeWpf(Path path, double width, double height, double stroke)
    {
        Rect b = path.Data!.Bounds;
        double scale = Math.Min((width - stroke) / b.Width, (height - stroke) / b.Height);
        path.Stretch = Stretch.Uniform;
        path.Width = b.Width * scale;
        path.Height = b.Height * scale;
        path.Margin = new Thickness(stroke / 2);
    }

    public static VersionItemViewModel Version(string name, string date, bool installed) =>
        new(new ModVersion { Name = name, Date = date }) { IsInstalled = installed };

    /// <summary>Window with one cell per state; the states are set after showing.</summary>
    public static (Window Window, List<Control> Controls) Show(PreviewKind kind)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 24 };
        var controls = new List<Control>();
        foreach (PreviewState state in kind.States)
        {
            Control control = kind.Create();
            controls.Add(control);
            var cell = new StackPanel { Spacing = 10, VerticalAlignment = VerticalAlignment.Top };
            cell.Children.Add(new TextBlock
            {
                Text = state.Name,
                FontSize = (double)Application.Current!.FindResource("UiFontSize")!,
                Foreground = Resource<IBrush>("FaintBrush"),
            });
            // As in the WPF counterpart: cell aligned left, control in its own size
            cell.Children.Add(new Panel { HorizontalAlignment = HorizontalAlignment.Left, Children = { control } });
            row.Children.Add(cell);
        }
        var window = new Window
        {
            SizeToContent = SizeToContent.WidthAndHeight,
            Background = Resource<IBrush>("BgBrush"),
            Foreground = Resource<IBrush>("TextBrush"),
            FontFamily = Resource<FontFamily>("UiFont"),
            FontSize = (double)Application.Current!.FindResource("UiFontSize")!,
            Content = new Border { Padding = new Thickness(20), Child = row },
        };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        for (int i = 0; i < kind.States.Count; i++) kind.States[i].Apply(controls[i]);
        Dispatcher.UIThread.RunJobs();
        return (window, controls);
    }

    public static WriteableBitmap Capture(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        return window.CaptureRenderedFrame() ?? throw new InvalidOperationException("Kein Bild");
    }

    /// <summary>Color of a pixel; <paramref name="at"/> in coordinates of the control.</summary>
    public static Color PixelAt(WriteableBitmap frame, Window window, Control control, Point at)
    {
        Point p = control.TranslatePoint(at, window) ?? throw new InvalidOperationException("Nicht im Fenster");
        return Pixel(frame, (int)Math.Floor(p.X), (int)Math.Floor(p.Y));
    }

    public static Color Pixel(WriteableBitmap frame, int x, int y)
    {
        using ILockedFramebuffer fb = frame.Lock();
        int value = System.Runtime.InteropServices.Marshal.ReadInt32(fb.Address, y * fb.RowBytes + x * 4);
        byte b0 = (byte)value, b1 = (byte)(value >> 8), b2 = (byte)(value >> 16), a = (byte)(value >> 24);
        return fb.Format == PixelFormat.Rgba8888 ? Color.FromArgb(a, b0, b1, b2) : Color.FromArgb(a, b2, b1, b0);
    }

    /// <summary>Semi-transparent color over an opaque one (as WPF and Skia blend).</summary>
    public static Color Over(string top, string bottom)
    {
        Color t = Color.Parse(top), b = Color.Parse(bottom);
        double a = t.A / 255.0;
        byte Mix(byte f, byte g) => (byte)Math.Round(f * a + g * (1 - a));
        return Color.FromRgb(Mix(t.R, b.R), Mix(t.G, b.G), Mix(t.B, b.B));
    }

    public static void AssertColor(Color expected, Color actual, int tolerance = 3, string? what = null)
    {
        bool ok = Math.Abs(expected.R - actual.R) <= tolerance && Math.Abs(expected.G - actual.G) <= tolerance
                  && Math.Abs(expected.B - actual.B) <= tolerance;
        Assert.True(ok, $"{what}: erwartet {expected}, gemessen {actual} (Toleranz {tolerance})");
    }

    public static T Descendant<T>(Control c, string? name = null) where T : Control =>
        c.GetVisualDescendants().OfType<T>().First(x => name == null || x.Name == name);

    /// <summary>Like <see cref="Descendant{T}(Control, string?)"/>, also searches the content of open popups of the template.</summary>
    public static T Descendant<T>(Control c, string name, bool popups) where T : Control
    {
        IEnumerable<Visual> all = c.GetVisualDescendants();
        if (popups)
            all = all.Concat(c.GetVisualDescendants().OfType<Popup>().Where(p => p.Child != null)
                .SelectMany(p => p.Child!.GetSelfAndVisualDescendants()));
        return all.OfType<T>().First(x => x.Name == name);
    }

    /// <summary>
    /// Runs frame tick and dispatcher until <paramref name="done"/> holds (at most <paramref name="timeoutMs"/>).
    /// Avalonia.Headless 12.2.1 has no controllable clock: tick (HeadlessRenderTimer) and animation time
    /// (MediaContext) each read a Stopwatch, and animations run via a DispatcherTimer that
    /// <c>RunJobs</c> does not trigger (after two ticks the pulse stood still). Hence a real dispatcher loop of 10 ms each
    /// (PushFrame) and waiting for the result instead of fixed waiting times with Thread.Sleep.
    /// </summary>
    public static bool PumpUntil(Func<bool> done, int timeoutMs = 5000)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < timeoutMs)
        {
            var frame = new DispatcherFrame();
            DispatcherTimer.RunOnce(() => frame.Continue = false, TimeSpan.FromMilliseconds(10));
            Dispatcher.UIThread.PushFrame(frame);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
            Dispatcher.UIThread.RunJobs();
            if (done()) return true;
        }
        return done();
    }

    private static Button Button(string theme, object content, double width = double.NaN) =>
        double.IsNaN(width) ? new() { Theme = Theme(theme), Content = content } : new() { Theme = Theme(theme), Content = content, Width = width };

    private static TextBlock Caption(string text) => new() { Text = text, FontSize = 14, VerticalAlignment = VerticalAlignment.Center };

    /// <summary>All kinds in the order of Theme.xaml.</summary>
    public static IReadOnlyList<PreviewKind> Kinds { get; } =
    [
        new("01-primary-button", "PrimaryButton", () => Button("PrimaryButton", "Installieren", 180),
            [Normal, PointerOver, Pressed, Disabled, FocusVisible]),
        new("02-primary-small-button", "PrimarySmallButton", () => Button("PrimarySmallButton", "Starten", 120),
            [Normal, PointerOver, Pressed, Disabled, FocusVisible]),
        new("03-danger-button", "DangerButton", () => Button("DangerButton", "Profil reparieren", 200),
            [Normal, PointerOver, Pressed, Disabled, FocusVisible]),
        new("04-icon-button", "IconButton", () => Button("IconButton", Icon("IconRefresh")),
            [Normal, PointerOver, Disabled, FocusVisible]),
        new("05-caption-button", "CaptionButton", () => Button("CaptionButton", Caption("—")),
            [Normal, PointerOver]),
        new("06-settings-caption-button", "SettingsCaptionButton", () => Button("SettingsCaptionButton", Icon("IconGear", 16)),
            [Normal, PointerOver, Disabled, FocusVisible]),
        new("07-close-caption-button", "CloseCaptionButton", () => Button("CloseCaptionButton", Caption("✕")),
            [Normal, PointerOver]),
        new("08-more-button", "MoreButton", () => Button("MoreButton", Icon("IconMore")),
            [Normal, PointerOver, Disabled, FocusVisible]),
        new("09-solid-danger-button", "SolidDangerButton", () => Button("SolidDangerButton", "Endgültig löschen"),
            [Normal, PointerOver, Pressed, FocusVisible]),
        new("10-outline-button", "OutlineButton", () => new Button
            {
                Theme = Theme("OutlineButton"), Content = "Später", Height = 36,
                Foreground = Resource<IBrush>("MutedBrush"), Background = Brushes.Transparent,
                BorderBrush = Resource<IBrush>("LineStrongBrush"),
            },
            [Normal, PointerOver, Pressed, Disabled, FocusVisible]),
        new("11-ghost-button", "GhostButton", () => Button("GhostButton", "Aktualisieren"),
            [Normal, PointerOver, Pressed, Disabled, FocusVisible]),
        new("12-amber-button", "AmberButton", () => Button("AmberButton", "Installieren"),
            [Normal, PointerOver, Pressed, Disabled, FocusVisible]),
        new("13-cancel-button", "CancelButton", () => Button("CancelButton", "Abbrechen"),
            [Normal, PointerOver, Pressed, Disabled, FocusVisible]),
        new("14-select-button", "SelectButton", () => Button("SelectButton", new TextBlock { Text = "v4.8.1", VerticalAlignment = VerticalAlignment.Center }),
            [Normal, PointerOver, Disabled, FocusVisible]),
        new("15-link-button", "LinkButton", () => Button("LinkButton", "Details anzeigen"),
            [Normal, PointerOver, Disabled, FocusVisible]),
        new("16-advanced-toggle", "AdvancedToggle", () => new ToggleButton { Theme = Theme("AdvancedToggle"), Content = "Erweiterte Optionen" },
            [Normal, Checked, Disabled, FocusVisible]),
        new("17-tab-button", "TabButton", () => new RadioButton
            {
                Theme = Theme("TabButton"), Width = 150,
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 8,
                    Children = { Icon("IconPlay", 16), new TextBlock { Text = "Spielen" } },
                },
            },
            [Normal, PointerOver, Checked, CheckedOver, FocusVisible]),
        new("18-switch-box", "SwitchBox", () => new CheckBox { Theme = Theme("SwitchBox"), Content = "Desktop-Symbol" },
            [Normal, PointerOver, Checked, Disabled, CheckedDisabled, FocusVisible]),
        new("19-option-radio", "OptionRadio", () => new RadioButton
            {
                Theme = Theme("OptionRadio"), Width = 220, GroupName = Guid.NewGuid().ToString(),
                Content = new TextBlock { Text = "Ersetzen", FontWeight = FontWeight.SemiBold },
            },
            [Normal, PointerOver, Checked, CheckedOver, FocusVisible]),
        new("20-dialog-check", "DialogCheck", () => new CheckBox { Theme = Theme("DialogCheck"), Content = "Mods auch entfernen", Width = 230 },
            [Normal, PointerOver, Checked, CheckedOver, FocusVisible]),
        new("21-version-combo", "VersionCombo", () => new ComboBox
            {
                Theme = Theme("VersionCombo"), Width = 260,
                ItemsSource = new[] { Version("The Other Roles 4.8.1", "2026-12-01", true), Version("The Other Roles 4.8.0", "2026-10-02", false) },
                SelectedIndex = 0,
            },
            [Normal, PointerOver, Focus, new("dropdownopen", c => Pseudo(c, ":dropdownopen")), Disabled]),
        new("22-version-item", "VersionItemContainer", () => new ComboBoxItem
            {
                Theme = Theme("VersionItemContainer"), Width = 330,
                Content = Version("The Other Roles 4.8.1", "2026-12-01", true),
                ContentTemplate = Resource<Avalonia.Controls.Templates.IDataTemplate>("VersionItemTemplate"),
            },
            [Normal, new("selected", c => ((ComboBoxItem)c).IsSelected = true), new("highlighted", c => Pseudo(c, ":pointerover")),
             new("not installed", c => ((VersionItemViewModel)((ComboBoxItem)c).Content!).IsInstalled = false)]),
        new("23-dark-menu", "DarkMenu, DarkMenuItem, DarkMenuSeparator", CreateMenu, [Normal]),
        new("24-overlay-scroll", "OverlayScroll, SlimScrollBar, ScrollThumb, ScrollPageButton", CreateScroll,
            [Normal, new("thumb pointerover", c => Pseudo(Descendant<Thumb>(c), ":pointerover"))]),
        new("25-status-progress", "StatusProgress", () => new ProgressBar { Theme = Theme("StatusProgress"), Width = 260, Value = 40 },
            [Normal, new("running", c => c.Classes.Add("running")), new("indeterminate", c => ((ProgressBar)c).IsIndeterminate = true),
             new("green", c => ((ProgressBar)c).Foreground = Resource<IBrush>("GreenBarBrush")),
             new("red", c => ((ProgressBar)c).Foreground = Resource<IBrush>("RedBrush"))]),
        new("26-details-box", "DetailsBox", () => new TextBox
            {
                Theme = Theme("DetailsBox"), Width = 300,
                Text = "System.IO.IOException: The process cannot access the file.\nC:\\Program Files (x86)\\Steam\\steamapps\\common\\Among Us\\BepInEx\\core",
            },
            [Normal, PointerOver, Focus]),
        new("27-cards", "CardShadow, Card, CardTitle, CardText, SettingsSection, TagBorder, TagText", CreateCards, [Normal]),
        new("28-icons", "IconPath with all icons", CreateIcons, [Normal]),
    ];

    private static Control CreateMenu()
    {
        MenuItem Item(string header, string icon, string brush)
        {
            var path = Icon(icon, double.NaN, brush);
            path.Stretch = Stretch.None;
            return new MenuItem { Theme = Theme("DarkMenuItem"), Header = header, Icon = path };
        }
        var menu = new ContextMenu { Theme = Theme("DarkMenu") };
        MenuItem highlighted = Item("Spieldateien ansehen", "IconFolder", "CyanBrush");
        menu.Items.Add(highlighted);
        menu.Items.Add(Item("Profil reparieren", "IconRepair", "CyanBrush"));
        var disabled = Item("Neu installieren (gesperrt)", "IconWrench", "CyanBrush");
        disabled.IsEnabled = false;
        menu.Items.Add(disabled);
        menu.Items.Add(new Separator { Theme = Theme("DarkMenuSeparator") });
        var red = Item("Deinstallieren", "IconTrash", "MenuRedBrush");
        red.Foreground = Resource<IBrush>("MenuRedBrush");
        menu.Items.Add(red);
        menu.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => Pseudo(highlighted, ":selected"));
        return menu;
    }

    private static Control CreateScroll()
    {
        var lines = new StackPanel();
        for (int i = 1; i <= 12; i++)
            lines.Children.Add(new TextBlock { Text = $"Line {i} with some text", Margin = new Thickness(0, 2) });
        return new ScrollViewer
        {
            Theme = Theme("OverlayScroll"), Width = 220, Height = 120,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = lines,
        };
    }

    private static Control CreateCards()
    {
        var shadow = new Border();
        shadow.Classes.Add("CardShadow");
        var title = new TextBlock { Text = "Speicherort" };
        title.Classes.Add("CardTitle");
        var text = new TextBlock { Text = "Hier landet die Mod. Ändere den Ort nur, wenn die Platte voll ist." };
        text.Classes.Add("CardText");
        var section = new TextBlock { Text = "DESKTOP UND STARTMENÜ" };
        section.Classes.Add("SettingsSection");
        var tagText = new TextBlock { Text = "INSTALLIERT", Foreground = Resource<IBrush>("GreenBrush") };
        tagText.Classes.Add("TagText");
        var tag = new Border { Background = new SolidColorBrush(Color.Parse("#1F3DDC84")), Child = tagText, HorizontalAlignment = HorizontalAlignment.Left };
        tag.Classes.Add("TagBorder");
        var card = new Border { Child = new StackPanel { Children = { title, text, section, tag } } };
        card.Classes.Add("Card");
        return new Grid { Width = 320, Margin = new Thickness(0, 0, 0, 14), Children = { shadow, card } };
    }

    private static Control CreateIcons()
    {
        string[] keys =
        [
            "IconDownload", "IconRefresh", "IconPackage", "IconWrench", "IconRepair", "IconPlay", "IconTrash", "IconFolder",
            "IconLink", "IconFile", "IconGear", "IconMore", "IconChevron", "IconCheck", "IconCalendar", "IconStatusInfo",
            "IconStatusOk", "IconStatusError", "IconStatusBusy", "IconWarn", "IconShield",
        ];
        var panel = new WrapPanel { Width = 520 };
        foreach (string key in keys)
        {
            bool small = key is "IconChevron" or "IconCheck" or "IconCalendar" or "IconWarn" or "IconShield" || key.StartsWith("IconStatus", StringComparison.Ordinal);
            var path = Icon(key, double.NaN);
            path.Stretch = Stretch.None;
            TextElement.SetForeground(path, Resource<IBrush>("CyanBrush"));
            panel.Children.Add(new Border
            {
                Width = 40, Height = 40, Margin = new Thickness(0, 0, 8, 8),
                Child = new Viewbox { Width = 24, Height = 24, Child = new Border { Width = small ? 16 : 24, Height = small ? 16 : 24, Child = path } },
            });
        }
        return panel;
    }

}

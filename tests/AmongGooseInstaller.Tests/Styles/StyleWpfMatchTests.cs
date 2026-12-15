using System.Text.RegularExpressions;
using AmongGooseInstaller.App.Styles;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using static AmongGooseInstaller.Tests.Styles.StylePreview;
using Path = Avalonia.Controls.Shapes.Path;

namespace AmongGooseInstaller.Tests.Styles;

/// <summary>
/// Comparison with the original design after the check: position and size of stretched paths, line height, version list, clipping,
/// access keys, colors of further buttons. Expected values come from the WPF images of the throwaway renderer
/// (real <c>Theme.xaml</c>, <c>TextFormattingMode Display</c>) or from the colors in <c>Theme.xaml</c>.
/// </summary>
public class StyleWpfMatchTests
{
    private const string Bg = "#0B0C1E";

    // ── Paths with Stretch Uniform ─────────────────────────────────────────────

    [AvaloniaFact]
    public void SelectButton_Chevron_Has_Wpf_Size_And_Position()
    {
        var (window, c) = Show(Kind("14-select-button"));
        using WriteableBitmap frame = Capture(window);
        Control button = c[0];
        ContentPresenter text = Descendant<ContentPresenter>(button, "PART_ContentPresenter");
        double textRight = text.TranslatePoint(new Point(text.Bounds.Width, 0), button)!.Value.X;

        Rect ink = Ink(frame, window, button, new Rect(textRight + 2, 2, button.Bounds.Width - textRight - 4, 36), p => Luma(p) > 110);
        // WPF (14-select-button.png): 14 × 8 px, rows 16 … 23 of the button, 8 px right of the text
        Assert.Equal(14, ink.Width, 0);
        Assert.Equal(8, ink.Height, 0);
        Assert.Equal(16, ink.Y, 0);
        Assert.Equal(textRight + 8, ink.X, 0);
    }

    [AvaloniaFact]
    public void DialogCheck_Tick_Stays_Inside_Box_Like_Wpf()
    {
        var (window, c) = Show(Kind("20-dialog-check"));
        using WriteableBitmap frame = Capture(window);
        Border box = Descendant<Border>(c[2], "Box");
        // White on red: green above 150. WPF (20-dialog-check.png): columns 1 … 14, rows 4 … 14 of the 18 checkbox
        // (before, it stuck out of the checkbox at the top right with row 1 and column 16). Edges ±1 because of anti-aliasing
        Rect ink = Ink(frame, window, box, new Rect(-3, -3, 24, 24), p => p.G > 150);
        AssertNear(new Rect(1, 4, 14, 11), ink, 1);
        Assert.True(ink.Right <= 16 && ink.Top >= 3, $"Check mark sticks out of the box: {ink}");
    }

    [AvaloniaFact]
    public void IconButton_Symbol_Of_18_Is_18_Like_Wpf()
    {
        var (window, c) = Show(Kind("04-icon-button"));
        using WriteableBitmap frame = Capture(window);
        // Rule (StylePreview.UniformLikeWpf); WPF (04-icon-button.png): columns and rows 13 … 30 of the 44 button
        Rect ink = Ink(frame, window, c[0], new Rect(2, 2, 40, 40), p => Luma(p) > 90);
        Assert.Equal(new Rect(13, 13, 18, 18), ink);
    }

    // ── Line height like WPF Display ───────────────────────────────────────────

    [AvaloniaTheory]
    [InlineData(12, 15)]
    [InlineData(12.5, 17)]
    [InlineData(13, 17)]
    [InlineData(13.5, 19)]
    [InlineData(14.5, 20)]
    [InlineData(15, 20)]
    [InlineData(17, 23)]
    [InlineData(31, 42)]
    public void TextBlock_Line_Height_Like_Wpf_Display(double size, double wpfLine)
    {
        if (!OperatingSystem.IsWindows()) return; // Segoe UI only on Windows; otherwise Inter with its own line height
        var text = new TextBlock { Text = "Zeile Äg 1\nZeile Äg 2\nZeile Äg 3", FontSize = size, FontWeight = FontWeight.SemiBold };
        var window = new Window { FontFamily = Resource<FontFamily>("UiFont"), SizeToContent = SizeToContent.WidthAndHeight, Content = text };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(wpfLine * 3, text.Bounds.Height, 3);
    }

    [AvaloniaFact]
    public void Line_Height_Leaves_Other_Fonts_And_Local_Values_Alone()
    {
        var mono = new TextBlock { Text = "C:\\Pfad", FontFamily = Resource<FontFamily>("MonoFont"), FontSize = 12 };
        var inter = new TextBlock { Text = "Arial", FontFamily = new FontFamily("Arial"), FontSize = 12 };
        var local = new TextBlock { Text = "Lokal", FontFamily = new FontFamily("Segoe UI"), FontSize = 12, LineHeight = 30 };
        var window = new Window { Content = new StackPanel { Children = { mono, inter, local } } };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.True(double.IsNaN(mono.LineHeight));
        Assert.True(double.IsNaN(inter.LineHeight));
        Assert.Equal(30, local.LineHeight);

        // Font size changes later: line height follows
        var later = new TextBlock { Text = "Später", FontFamily = new FontFamily("Segoe UI"), FontSize = 12 };
        ((StackPanel)window.Content!).Children.Add(later);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(15, later.LineHeight);
        later.FontSize = 13.5;
        Assert.Equal(19, later.LineHeight);
    }

    [AvaloniaFact]
    public void Line_Height_Follows_Scaling_Like_Wpf()
    {
        // Measured in WPF (VisualTreeHelper.SetRootDpi): font size × scale rounded to whole pixels
        var segoe = new FontFamily("Segoe UI");
        Assert.Equal(15, WpfLineHeight.For(segoe, 12, 1));
        Assert.Equal(25 / 1.5, WpfLineHeight.For(segoe, 12, 1.5), 3);
        Assert.Equal(21 / 1.25, WpfLineHeight.For(segoe, 12.5, 1.25), 3);
        Assert.Equal(28 / 1.5, WpfLineHeight.For(segoe, 13, 1.5), 3);
        Assert.Equal(16, WpfLineHeight.For(segoe, 12, 2));
        Assert.True(double.IsNaN(WpfLineHeight.For(segoe, 100, 1)));
        Assert.True(double.IsNaN(WpfLineHeight.For(new FontFamily("Inter"), 12, 1)));

        var text = new TextBlock { Text = "Skalierung", FontFamily = segoe, FontSize = 12 };
        var window = new Window { Content = text };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(15, text.LineHeight);
        window.SetRenderScaling(1.5);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(25 / 1.5, text.LineHeight, 3);
    }

    [AvaloniaFact]
    public void Scroll_Lines_Sit_On_Wpf_Rows()
    {
        if (!OperatingSystem.IsWindows()) return;
        var (window, _) = Show(Kind("24-overlay-scroll"));
        using WriteableBitmap frame = Capture(window);
        // Top edges of the text "Zeile n …" in 24-overlay-scroll.png of the original design: distance 19 (before 20). The text
        // itself sits 1 px lower in the line at 12 px than with WPF hinting (deviation)
        int[] wpf = [50, 69, 88, 107, 126, 145];
        var tops = new List<int>();
        bool inText = false;
        for (int y = 40; y < 165; y++)
        {
            bool hit = false;
            for (int x = 20; x < 200 && !hit; x++) hit = Pixel(frame, x, y).R > 120;
            if (hit && !inText) tops.Add(y);
            inText = hit;
        }
        Assert.True(tops.Count >= 6, string.Join(",", tops));
        Assert.Equal(wpf.Select(t => t - wpf[0]), tops.Take(6).Select(t => t - tops[0]));
        Assert.InRange(tops[0], wpf[0], wpf[0] + 1);
    }

    // ── Version list ───────────────────────────────────────────────────────────

    [AvaloniaFact]
    public void VersionCombo_Opens_Left_Aligned_Below_And_Fades_In()
    {
        var combo = new ComboBox
        {
            Theme = Theme("VersionCombo"), Width = 260,
            ItemsSource = new[] { Version("The Other Roles 4.8.1", "2026-12-01", true), Version("The Other Roles 4.8.0", "2026-10-02", false) },
            SelectedIndex = 0,
        };
        var window = new Window
        {
            Width = 600, Height = 500, Background = Resource<IBrush>("BgBrush"),
            Content = new Panel { Margin = new Thickness(170, 40, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Children = { combo } },
        };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var sinceOpen = System.Diagnostics.Stopwatch.StartNew();
        combo.IsDropDownOpen = true;
        Dispatcher.UIThread.RunJobs();

        Border drop = Descendant<Border>(combo, "DropDown", popups: true);
        Assert.True(drop.IsEffectivelyVisible);
        PixelPoint field = combo.PointToScreen(new Point(0, combo.Bounds.Height));
        PixelPoint list = drop.PointToScreen(new Point(0, 0));
        // Original: Placement Bottom (left-aligned in WPF), VerticalOffset 6; list as wide as the field
        Assert.Equal(field.X, list.X);
        Assert.Equal(field.Y + 6, list.Y);
        Assert.Equal(combo.Bounds.Width, drop.Bounds.Width);

        // PopupAnimation Fade: 150 ms linear from 0 to 1. The animation clock runs in real time from opening
        // (Avalonia 12 offers no public clock to stop it). Therefore first check the animation itself and the
        // intermediate value only if verifiably less than the duration has passed since opening; if the
        // machine stalls longer, this one measurement is not meaningful, instead of failing
        double opacity = drop.Opacity;
        long elapsed = sinceOpen.ElapsedMilliseconds;
        var fade = Theme("VersionCombo").Children.OfType<Style>()
            .Single(st => st.Selector?.ToString()?.Contains(":dropdownopen", StringComparison.Ordinal) == true
                          && st.Selector.ToString()!.EndsWith("Border#DropDown", StringComparison.Ordinal))
            .Animations.OfType<Avalonia.Animation.Animation>().Single();
        Assert.Equal(TimeSpan.FromMilliseconds(150), fade.Duration);
        Assert.Equal([(0.0, 0.0), (1.0, 1.0)], fade.Children.Select(k => (k.Cue.CueValue, Convert.ToDouble(k.Setters.OfType<Setter>().Single(x => x.Property == Visual.OpacityProperty).Value, System.Globalization.CultureInfo.InvariantCulture))));
        if (elapsed < 140) Assert.True(opacity < 1, $"Fade-in missing: opacity {opacity} after {elapsed} ms");
        Assert.True(PumpUntil(() => drop.Opacity >= 1), $"Fade-in does not end: opacity {drop.Opacity}");
    }

    // ── Clipping content that is too large ─────────────────────────────────────

    [AvaloniaFact]
    public void Too_Wide_Content_Is_Clipped_Inside_The_Button()
    {
        const string text = "Ein viel zu langer Knopftext, der nicht hineinpasst";
        var outline = new Button
        {
            Theme = Theme("OutlineButton"), Width = 90, Content = text,
            Foreground = Resource<IBrush>("TextBrush"), BorderBrush = Resource<IBrush>("LineStrongBrush"),
        };
        var primary = new Button { Theme = Theme("PrimaryButton"), Width = 90, Content = text };
        var link = new Button { Theme = Theme("LinkButton"), Width = 60, Content = text };
        var select = new Button { Theme = Theme("SelectButton"), Width = 70, Content = text };
        var window = new Window
        {
            Width = 700, Height = 400, Background = Resource<IBrush>("BgBrush"), FontFamily = Resource<FontFamily>("UiFont"),
            Content = new StackPanel { Margin = new Thickness(300, 30, 0, 0), Spacing = 40, Children = { outline, primary, link, select } },
        };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        using WriteableBitmap frame = Capture(window);

        foreach (var (name, b) in new[] { ("OutlineButton", outline), ("PrimaryButton", primary), ("LinkButton", link), ("SelectButton", select) })
        {
            // Left and right of the button (outside of glow and focus ring) only window background
            foreach (double x in new[] { -60.0, -30, b.Bounds.Width + 30, b.Bounds.Width + 60 })
                for (double y = 2; y < b.Bounds.Height - 2; y += 1)
                    AssertColor(Color.Parse(Bg), PixelAt(frame, window, b, new Point(x, y)), 2, $"{name} at {x},{y}");
        }
        Assert.True(Descendant<ContentPresenter>(outline, "PART_ContentPresenter").ClipToBounds);
        Assert.False(outline.ClipToBounds);
    }

    // ── Underscore in menu items ───────────────────────────────────────────────

    [AvaloniaFact]
    public void Menu_Header_Shows_Underscore_Like_Wpf()
    {
        var item = new MenuItem { Theme = Theme("DarkMenuItem"), Header = "The_Other_Roles 4.8.1 neu installieren" };
        // As in preview window 23: the menu as the content of the window
        var window = new Window { Content = new ContextMenu { Theme = Theme("DarkMenu"), Items = { item } } };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        ContentPresenter presenter = Descendant<ContentPresenter>(item, "PART_HeaderPresenter");
        Assert.False(presenter.RecognizesAccessKey);
        TextBlock header = presenter.GetVisualDescendants().OfType<TextBlock>().Single();
        Assert.IsNotType<AccessText>(header);
        Assert.Equal("The_Other_Roles 4.8.1 neu installieren", header.Text);
    }

    // ── Colors of further buttons ──────────────────────────────────────────────

    [AvaloniaFact]
    public void PrimarySmallButton_Colors()
    {
        var (window, c) = Show(Kind("02-primary-small-button"));
        using WriteableBitmap frame = Capture(window);
        Assert.Equal(40, c[0].Bounds.Height);
        Point left = new(8, 20);
        AssertColor(Color.FromRgb(58, 218, 202), PixelAt(frame, window, c[0], left), 4, "normal");
        AssertColor(Color.FromRgb(74, 221, 207), PixelAt(frame, window, c[1], left), 4, "pointerover");
        AssertColor(Color.Parse("#1D2049"), PixelAt(frame, window, c[3], left), 2, "disabled");
    }

    [AvaloniaFact]
    public void MoreButton_Colors()
    {
        var (window, c) = Show(Kind("08-more-button"));
        using WriteableBitmap frame = Capture(window);
        AssertColor(Over("#0AFFFFFF", Bg), PixelAt(frame, window, c[0], new Point(5, 20)), 2, "Fill");
        AssertColor(Over("#1FFFFFFF", Bg), PixelAt(frame, window, c[0], new Point(20, 0.5)), 5, "Border");
        AssertColor(Over("#143FE0D0", Bg), PixelAt(frame, window, c[1], new Point(5, 20)), 2, "Fill pointerover");
        AssertColor(Over("#8C3FE0D0", Bg), PixelAt(frame, window, c[1], new Point(20, 0.5)), 5, "Border pointerover");
        Assert.Equal(Color.Parse("#3FE0D0"), ((ISolidColorBrush)Descendant<Path>(c[1]).Stroke!).Color);
        Assert.Equal(0.4, Descendant<Border>(c[2], "Bd").Opacity);
    }

    [AvaloniaFact]
    public void SolidDangerButton_Colors_And_Shadow()
    {
        var (window, c) = Show(Kind("09-solid-danger-button"));
        using WriteableBitmap frame = Capture(window);
        double h = c[0].Bounds.Height, w = c[0].Bounds.Width;
        // Gradient #D63445 → #B8283A, middle
        AssertColor(Color.FromRgb(199, 46, 63), PixelAt(frame, window, c[0], new Point(8, h / 2)), 4, "normal");
        AssertColor(Color.FromRgb(204, 67, 82), PixelAt(frame, window, c[1], new Point(8, h / 2)), 4, "pointerover");
        Assert.Equal(0.88, Descendant<Border>(c[2], "Bd").Opacity);
        // Red shadow, offset downward (direction 315°, depth 4). WPF: 1 px below the button (54,12,29), 1 px
        // above it (30,12,29); 16 px below background
        Color below = PixelAt(frame, window, c[0], new Point(w / 2, h + 0.5));
        Color above = PixelAt(frame, window, c[0], new Point(w / 2, -0.5));
        Assert.True(below.R is >= 44 and <= 64 && below.R > below.G + 25, $"Schatten unten: {below}");
        Assert.True(above.R is >= 20 and <= 38, $"Schatten oben: {above}");
        Assert.True(below.R > above.R + 15, $"Shadow not offset downwards: top {above}, bottom {below}");
        AssertColor(Color.Parse(Bg), PixelAt(frame, window, c[0], new Point(w / 2, h + 16)), 2, "16 px below");
    }

    [AvaloniaFact]
    public void OutlineButton_Colors()
    {
        var (window, c) = Show(Kind("10-outline-button"));
        using WriteableBitmap frame = Capture(window);
        Point fill = new(5, 18);
        AssertColor(Color.Parse(Bg), PixelAt(frame, window, c[0], fill), 1, "normal");
        AssertColor(Over("#1FFFFFFF", Bg), PixelAt(frame, window, c[0], new Point(0.5, 18)), 3, "Border");
        // Overlay in the font color (#9497BF): 12 % above, 22 % pressed
        AssertColor(Over("#1F9497BF", Bg), PixelAt(frame, window, c[1], fill), 2, "pointerover");
        AssertColor(Over("#389497BF", Bg), PixelAt(frame, window, c[2], fill), 2, "pressed");
        Assert.Equal(0.45, Descendant<Panel>(c[3], "Root").Opacity);
    }

    [AvaloniaTheory]
    [InlineData("11-ghost-button", "#0F3FE0D0", "#3FE0D0", "#993FE0D0")]
    [InlineData("12-amber-button", "#12F5B942", "#F5B942", "#A6F5B942")]
    public void Ghost_And_Amber_Colors(string file, string background, string foreground, string border)
    {
        var (window, c) = Show(Kind(file));
        using WriteableBitmap frame = Capture(window);
        Point fill = new(5, 20);
        Color normal = Over(background, Bg);
        AssertColor(normal, PixelAt(frame, window, c[0], fill), 2, "normal");
        AssertColor(Over(border, Bg), PixelAt(frame, window, c[0], new Point(20, 0.5)), 4, "Border");
        AssertColor(Over("#1F" + foreground[1..], normal.ToString()), PixelAt(frame, window, c[1], fill), 2, "pointerover");
        AssertColor(Over("#38" + foreground[1..], normal.ToString()), PixelAt(frame, window, c[2], fill), 2, "pressed");
    }

    [AvaloniaFact]
    public void CancelButton_Colors()
    {
        var (window, c) = Show(Kind("13-cancel-button"));
        using WriteableBitmap frame = Capture(window);
        Assert.Equal(26, c[0].Bounds.Height);
        Point fill = new(4, 13);
        Color normal = Over("#0F3FE0D0", Bg);
        AssertColor(normal, PixelAt(frame, window, c[0], fill), 2, "normal");
        AssertColor(Over("#1F3FE0D0", normal.ToString()), PixelAt(frame, window, c[1], fill), 2, "pointerover");
        // Original: own template without triggers for pressed and disabled
        AssertColor(Over("#1F3FE0D0", normal.ToString()), PixelAt(frame, window, c[2], fill), 2, "pressed like pointerover");
        AssertColor(normal, PixelAt(frame, window, c[3], fill), 2, "disabled like normal");
    }

    [AvaloniaFact]
    public void SelectButton_Colors()
    {
        var (window, c) = Show(Kind("14-select-button"));
        using WriteableBitmap frame = Capture(window);
        AssertColor(Color.Parse("#121433"), PixelAt(frame, window, c[0], new Point(5, 20)), 1, "Fill");
        AssertColor(Color.Parse("#7478A8"), PixelAt(frame, window, c[0], new Point(0.5, 20)), 2, "Border");
        AssertColor(Color.Parse("#3FE0D0"), PixelAt(frame, window, c[1], new Point(0.5, 20)), 2, "Border pointerover");
        Assert.Equal(0.45, Descendant<Border>(c[2], "Bd").Opacity);
    }

    [AvaloniaFact]
    public void LinkButton_Hover_Lightens_Text()
    {
        var (window, c) = Show(Kind("15-link-button"));
        using WriteableBitmap frame = Capture(window);
        // Brightest pixel of the text = font color (WPF: #3FE0D0 normal, #8CF0E6 hover)
        AssertColor(Color.Parse("#3FE0D0"), Brightest(frame, window, c[0]), 3, "normal");
        AssertColor(Color.Parse("#8CF0E6"), Brightest(frame, window, c[1]), 3, "pointerover");
        Assert.Equal(0.5, c[2].Opacity);
    }

    // ── Rotation ends ──────────────────────────────────────────────────────────

    [AvaloniaFact]
    public void Spin_Returns_To_Zero_When_Class_Is_Removed()
    {
        var icon = new Decorator { Width = 10, Height = 10, Child = new Border() };
        var window = new Window { Width = 100, Height = 100, Content = icon };
        window.Show();
        icon.Classes.Add("spin");
        Assert.True(PumpUntil(() => icon.RenderTransform is { } t && t.Value != Matrix.Identity), "does not rotate");

        icon.Classes.Remove("spin");
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        Dispatcher.UIThread.RunJobs();
        Assert.True(icon.RenderTransform is null || icon.RenderTransform.Value == Matrix.Identity,
            $"stays rotated: {icon.RenderTransform?.Value}");
    }

    // ── Base font ──────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(-12, 96u, 12)]
    [InlineData(-15, 96u, 15)]  // "Text vergrößern" 125 %
    [InlineData(-18, 144u, 12)] // 150 % scale
    [InlineData(-17, 120u, 13)] // WPF calculates in integers: 17 · 96 / 120 = 13.6 → 13
    [InlineData(-12, 0u, 12)]
    public void Message_Font_Size_Like_Wpf(int height, uint dpi, double expected) =>
        Assert.Equal(expected, MessageFont.FromLogFontHeight(height, dpi));

    [AvaloniaFact]
    public void Message_Font_Size_From_System()
    {
        double size = MessageFont.MessageFontSize();
        Assert.True(size is >= 8 and <= 40 && size == Math.Floor(size), $"Meldungsschrift {size}");
        var resources = new ResourceDictionary();
        Assert.Equal(size, MessageFont.Apply(resources));
        Assert.Equal(size, resources["UiFontSize"]);
    }

    // ── Style check of the self-test ───────────────────────────────────────────

    [AvaloniaFact]
    public void SelfCheck_Finds_And_Measures_All_Themes_And_Class_Styles()
    {
        // At least the 31 from Theme.xaml; building blocks of the views come in addition
        string result = StyleSelfCheck.Run();
        Match m = Regex.Match(result, @"^(\d+) ControlThemes, (\d+) class styles");
        Assert.True(m.Success, result);
        Assert.True(int.Parse(m.Groups[1].Value) >= StyleSelfCheck.ExpectedThemes, result);
        Assert.True(int.Parse(m.Groups[2].Value) >= 9, result);
    }

    // ── Helpers ────────────────────────────────────────────────────────────────

    private static PreviewKind Kind(string file) => Kinds.Single(k => k.File == file);

    private static void AssertNear(Rect expected, Rect actual, double tolerance)
    {
        bool ok = Math.Abs(expected.Left - actual.Left) <= tolerance && Math.Abs(expected.Top - actual.Top) <= tolerance
                  && Math.Abs(expected.Right - actual.Right) <= tolerance && Math.Abs(expected.Bottom - actual.Bottom) <= tolerance;
        Assert.True(ok, $"erwartet {expected}, gemessen {actual} (Toleranz {tolerance})");
    }

    private static int Luma(Color p) => (p.R * 299 + p.G * 587 + p.B * 114) / 1000;

    /// <summary>Smallest rectangle (pixels, coordinates of <paramref name="c"/>) of all hits in <paramref name="area"/>.</summary>
    private static Rect Ink(WriteableBitmap frame, Window window, Control c, Rect area, Func<Color, bool> hit)
    {
        Point origin = c.TranslatePoint(new Point(0, 0), window)!.Value;
        int ox = (int)Math.Floor(origin.X), oy = (int)Math.Floor(origin.Y);
        int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
        for (int y = (int)area.Top; y < (int)area.Bottom; y++)
            for (int x = (int)area.Left; x < (int)area.Right; x++)
                if (hit(Pixel(frame, ox + x, oy + y)))
                {
                    minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
                    minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
                }
        Assert.True(minX != int.MaxValue, "nothing found");
        return new Rect(minX, minY, maxX - minX + 1, maxY - minY + 1);
    }

    private static Color Brightest(WriteableBitmap frame, Window window, Control c)
    {
        Color best = default;
        for (int y = 0; y < (int)c.Bounds.Height; y++)
            for (int x = 0; x < (int)c.Bounds.Width; x++)
            {
                Color p = PixelAt(frame, window, c, new Point(x + 0.5, y + 0.5));
                if (p.G > best.G) best = p;
            }
        return best;
    }
}

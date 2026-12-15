using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.VisualTree;
using Path = Avalonia.Controls.Shapes.Path;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using static AmongGooseInstaller.Tests.Styles.StylePreview;

namespace AmongGooseInstaller.Tests.Styles;

/// <summary>
/// Checks of the styles that always run: colors of single pixels in the states from Themes\Theme.xaml
/// focus ring only with keyboard focus, space for hidden parts, animations run.
/// </summary>
public class StyleTests
{
    private const string Bg = "#0B0C1E";

    /// <summary>All templates from Theme.xaml as ControlTheme under the old key.</summary>
    [AvaloniaTheory]
    [InlineData("PrimaryButton", typeof(Button))]
    [InlineData("PrimarySmallButton", typeof(Button))]
    [InlineData("DangerButton", typeof(Button))]
    [InlineData("IconButton", typeof(Button))]
    [InlineData("CaptionButton", typeof(Button))]
    [InlineData("SettingsCaptionButton", typeof(Button))]
    [InlineData("CloseCaptionButton", typeof(Button))]
    [InlineData("MoreButton", typeof(Button))]
    [InlineData("SolidDangerButton", typeof(Button))]
    [InlineData("OutlineButton", typeof(Button))]
    [InlineData("GhostButton", typeof(Button))]
    [InlineData("AmberButton", typeof(Button))]
    [InlineData("CancelButton", typeof(Button))]
    [InlineData("SelectButton", typeof(Button))]
    [InlineData("LinkButton", typeof(Button))]
    [InlineData("AdvancedToggle", typeof(ToggleButton))]
    [InlineData("TabButton", typeof(RadioButton))]
    [InlineData("OptionRadio", typeof(RadioButton))]
    [InlineData("SwitchBox", typeof(CheckBox))]
    [InlineData("DialogCheck", typeof(CheckBox))]
    [InlineData("VersionCombo", typeof(ComboBox))]
    [InlineData("VersionItemContainer", typeof(ComboBoxItem))]
    [InlineData("DarkMenu", typeof(ContextMenu))]
    [InlineData("DarkMenuItem", typeof(MenuItem))]
    [InlineData("DarkMenuSeparator", typeof(Separator))]
    [InlineData("ScrollPageButton", typeof(RepeatButton))]
    [InlineData("ScrollThumb", typeof(Thumb))]
    [InlineData("SlimScrollBar", typeof(ScrollBar))]
    [InlineData("OverlayScroll", typeof(ScrollViewer))]
    [InlineData("StatusProgress", typeof(ProgressBar))]
    [InlineData("DetailsBox", typeof(TextBox))]
    public void ControlTheme_Exists_Under_Old_Key(string key, Type target)
    {
        ControlTheme theme = Theme(key);
        Assert.Equal(target, theme.TargetType);
    }

    [AvaloniaFact]
    public void Resources_Keep_Colors_And_Geometries()
    {
        Assert.Equal(Color.Parse("#0B0C1E"), Resource<SolidColorBrush>("BgBrush").Color);
        Assert.Equal(Color.Parse("#8C3FE0D0"), Resource<SolidColorBrush>("CyanBorderBrush").Color);
        Assert.Equal(Color.Parse("#7478A8"), Resource<SolidColorBrush>("FieldBorderBrush").Color);
        Assert.Equal(Color.Parse("#ABAED6"), Resource<SolidColorBrush>("MenuSubBrush").Color);
        var bar = Resource<LinearGradientBrush>("CyanBarBrush");
        Assert.Equal(RelativeUnit.Relative, bar.EndPoint.Unit);
        Assert.Equal(new Point(1, 0), bar.EndPoint.Point);
        Assert.IsType<StreamGeometry>(Resource<Geometry>("IconGear"));
        Assert.Equal(12d, (double)Application.Current!.FindResource("UiFontSize")!);
        Assert.Equal(OperatingSystem.IsWindows() ? "Segoe UI" : "Inter", Resource<FontFamily>("UiFont").Name);
    }

    [AvaloniaFact]
    public void PrimaryButton_States_Have_Theme_Colors()
    {
        var (window, c) = Show(Kind("01-primary-button"));
        using WriteableBitmap frame = Capture(window);
        Point left = new(10, 23);   // left of the text, middle of height 46

        // Gradient #5BF0E1 → #3FE0D0 (0.45) → #12A89C, in the middle just below the second stop
        AssertColor(Color.FromRgb(58, 218, 202), PixelAt(frame, window, c[0], left), 4, "normal");
        // above it: white surface at 8 %
        AssertColor(Color.FromRgb(74, 221, 207), PixelAt(frame, window, c[1], left), 4, "pointerover");
        // pressed: surface 88 % over the window background, glow below
        Color pressed = PixelAt(frame, window, c[2], left);
        Assert.True(pressed.G < 205 && pressed.G > 180, $"pressed: {pressed}");
        AssertColor(Color.Parse("#1D2049"), PixelAt(frame, window, c[3], left), 2, "disabled");
        // Glow under the button: cyan tinted, disabled not
        Color glow = PixelAt(frame, window, c[0], new Point(90, 50));
        Assert.True(glow.G > glow.R + 20, $"Glow missing: {glow}");
        AssertColor(Color.Parse(Bg), PixelAt(frame, window, c[3], new Point(90, 50)), 2, "disabled without glow");
    }

    [AvaloniaFact]
    public void DangerButton_States_Have_Theme_Colors()
    {
        var (window, c) = Show(Kind("03-danger-button"));
        using WriteableBitmap frame = Capture(window);
        Point left = new(10, 23);

        AssertColor(Over("#0FFF4757", Bg), PixelAt(frame, window, c[0], left), 2, "normal");
        AssertColor(Over("#24FF4757", Bg), PixelAt(frame, window, c[1], left), 2, "pointerover");
        AssertColor(Over("#33FF4757", Bg), PixelAt(frame, window, c[2], left), 2, "pressed");
        // Border fully red on hover
        AssertColor(Color.Parse("#FF4757"), PixelAt(frame, window, c[1], new Point(100, 0.5)), 6, "pointerover border");
    }

    [AvaloniaFact]
    public void FocusRing_Shows_Only_On_Keyboard_Focus()
    {
        var (window, c) = Show(Kind("03-danger-button"));
        using WriteableBitmap frame = Capture(window);
        // Frame 1.5 px, 3 px outside: the outer pixel on the left at half height is fully cyan
        AssertColor(Color.Parse("#3FE0D0"), PixelAt(frame, window, c[4], new Point(-2.5, 23)), 8, "focus-visible");
        AssertColor(Color.Parse(Bg), PixelAt(frame, window, c[0], new Point(-2.5, 23)), 2, "without focus");

        // :focus alone (mouse) shows no frame, like FocusVisualStyle in WPF
        var button = (Button)c[0];
        Pseudo(button, ":focus");
        Dispatcher.UIThread.RunJobs();
        using WriteableBitmap after = Capture(window);
        AssertColor(Color.Parse(Bg), PixelAt(after, window, button, new Point(-2.5, 23)), 2, ":focus without :focus-visible");
    }

    [AvaloniaFact]
    public void FocusRing_Follows_Real_Tab_Focus()
    {
        var first = new Button { Theme = Theme("OutlineButton"), Content = "Erster" };
        var second = new Button { Theme = Theme("GhostButton"), Content = "Zweiter" };
        var window = new Window
        {
            Width = 300, Height = 120, Background = Resource<IBrush>("BgBrush"),
            Content = new StackPanel { Margin = new Thickness(20), Spacing = 12, Children = { first, second } },
        };
        window.Show();
        first.Focus();
        window.KeyPress(Avalonia.Input.Key.Tab, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Tab, null);
        window.KeyRelease(Avalonia.Input.Key.Tab, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Tab, null);
        Dispatcher.UIThread.RunJobs();

        Assert.True(second.IsFocused);
        Assert.True(Descendant<Border>(second, "FocusRing").IsVisible);
        Assert.False(Descendant<Border>(first, "FocusRing").IsVisible);
    }

    [AvaloniaFact]
    public void Caption_Buttons_Hover_Colors()
    {
        var (w1, close) = Show(Kind("07-close-caption-button"));
        using (WriteableBitmap f = Capture(w1))
        {
            AssertColor(Color.Parse("#E81123"), PixelAt(f, w1, close[1], new Point(5, 5)), 1, "Close pointerover");
            AssertColor(Color.Parse(Bg), PixelAt(f, w1, close[0], new Point(5, 5)), 1, "Close normal");
        }
        var (w2, caption) = Show(Kind("05-caption-button"));
        using (WriteableBitmap f = Capture(w2))
            AssertColor(Over("#14FFFFFF", Bg), PixelAt(f, w2, caption[1], new Point(5, 5)), 2, "Minimize pointerover");
        Assert.False(caption[0].Focusable);
        var (_, settings) = Show(Kind("06-settings-caption-button"));
        Assert.True(settings[0].Focusable);
        Assert.Equal(0.45, settings[2].Opacity);
    }

    [AvaloniaFact]
    public void IconButton_Hover_Turns_Icon_Cyan()
    {
        var (window, c) = Show(Kind("04-icon-button"));
        Path icon = Descendant<Path>(c[1]);
        Assert.Equal(Color.Parse("#3FE0D0"), ((ISolidColorBrush)icon.Stroke!).Color);
        Assert.Equal(Color.Parse("#9497BF"), ((ISolidColorBrush)Descendant<Path>(c[0]).Stroke!).Color);
        using WriteableBitmap frame = Capture(window);
        AssertColor(Color.Parse("#121433"), PixelAt(frame, window, c[0], new Point(6, 22)), 1, "Fill InputBrush");
    }

    [AvaloniaFact]
    public void AdvancedToggle_Chevron_Turns_When_Open()
    {
        var (_, c) = Show(Kind("16-advanced-toggle"));
        Assert.Null(Descendant<Path>(c[0], "Chevron").RenderTransform);
        Assert.Equal(-1, Descendant<Path>(c[1], "Chevron").RenderTransform!.Value.M11, 3);
    }

    [AvaloniaFact]
    public void Tab_And_Switch_Checked_Colors()
    {
        var (w1, tabs) = Show(Kind("17-tab-button"));
        using (WriteableBitmap f = Capture(w1))
        {
            AssertColor(Over("#1F3FE0D0", Bg), PixelAt(f, w1, tabs[2], new Point(6, 19)), 2, "Tab selected");
            AssertColor(Color.Parse(Bg), PixelAt(f, w1, tabs[0], new Point(6, 19)), 1, "Tab normal");
        }
        Assert.Equal(Color.Parse("#ECEDFA"), ((ISolidColorBrush)((RadioButton)tabs[1]).Foreground!).Color);
        Assert.Equal(Color.Parse("#3FE0D0"), ((ISolidColorBrush)((RadioButton)tabs[3]).Foreground!).Color);

        var (w2, sw) = Show(Kind("18-switch-box"));
        using (WriteableBitmap f = Capture(w2))
        {
            double mid = sw[0].Bounds.Height / 2;
            AssertColor(Color.Parse("#9497BF"), PixelAt(f, w2, sw[0], new Point(11, mid)), 2, "Switch off, knob");
            AssertColor(Color.Parse("#3FE0D0"), PixelAt(f, w2, sw[2], new Point(28, mid)), 2, "Switch on, knob");
        }
        Assert.Equal(0.5, sw[3].Opacity);
    }

    [AvaloniaFact]
    public void OptionRadio_And_DialogCheck_Checked_Colors_And_Hidden_Parts()
    {
        var (w1, radio) = Show(Kind("19-option-radio"));
        using (WriteableBitmap f = Capture(w1))
        {
            // Dot: border 1 + gap 12 + half of 18
            AssertColor(Color.Parse("#3FE0D0"), PixelAt(f, w1, radio[2], new Point(22, 21)), 3, "Dot selected");
            AssertColor(Color.Parse("#121433"), PixelAt(f, w1, radio[0], new Point(22, 21)), 2, "no dot");
        }
        // Visibility.Hidden: invisible, space stays, takes no mouse
        Ellipse dot = Descendant<Ellipse>(radio[0], "Dot");
        Assert.Equal(0, dot.Opacity);
        Assert.False(dot.IsHitTestVisible);
        Assert.Equal(8, dot.Bounds.Width);

        var (w2, check) = Show(Kind("20-dialog-check"));
        using (WriteableBitmap f = Capture(w2))
        {
            AssertColor(Color.Parse("#FF4757"), PixelAt(f, w2, check[2], new Point(16, 15)), 3, "Box checked");
            AssertColor(Over("#0FFF4757", Bg), PixelAt(f, w2, check[2], new Point(100, 4)), 2, "Fill selected");
        }
        Assert.Equal(0, Descendant<Path>(check[0], "Tick").Opacity);
        Assert.Equal(1, Descendant<Path>(check[2], "Tick").Opacity);
    }

    [AvaloniaFact]
    public void VersionCombo_Border_Follows_State()
    {
        var (window, c) = Show(Kind("21-version-combo"));
        using WriteableBitmap frame = Capture(window);
        AssertColor(Color.Parse("#7478A8"), PixelAt(frame, window, c[0], new Point(0.5, 22)), 2, "normal");
        AssertColor(Over("#8C3FE0D0", Bg), PixelAt(frame, window, c[1], new Point(0.5, 22)), 5, "pointerover");
        AssertColor(Color.Parse("#3FE0D0"), PixelAt(frame, window, c[2], new Point(0.5, 22)), 2, "focus");
        Assert.Equal(0.55, c[4].Opacity);
        // Chevron turns by 180° when opening, otherwise not
        Assert.Equal(-1, Descendant<Path>(c[3], "Chevron").RenderTransform!.Value.M11, 3);
        Assert.Null(Descendant<Path>(c[0], "Chevron").RenderTransform);
        // Selected version in the closed field
        Assert.Contains(c[0].GetVisualDescendantsText(), t => t == "The Other Roles 4.8.1");
    }

    [AvaloniaFact]
    public void VersionItem_Shows_Check_And_Tag_Only_When_Installed()
    {
        var (window, c) = Show(Kind("22-version-item"));
        using WriteableBitmap frame = Capture(window);
        AssertColor(Over("#1A3FE0D0", Bg), PixelAt(frame, window, c[1], new Point(4, 18)), 2, "selected");
        AssertColor(Over("#0FFFFFFF", Bg), PixelAt(frame, window, c[2], new Point(4, 18)), 2, "checked");
        Assert.Equal(1, Descendant<Path>(c[0]).Opacity);
        Assert.Equal(0, Descendant<Path>(c[3]).Opacity);
        Assert.False(c[3].GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("TagBorder")).IsVisible);
        Assert.True(c[0].GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("TagBorder")).IsVisible);
    }

    [AvaloniaFact]
    public void Menu_Item_Highlight_And_Disabled()
    {
        var (window, c) = Show(Kind("23-dark-menu"));
        Dispatcher.UIThread.RunJobs();
        using WriteableBitmap frame = Capture(window);
        MenuItem[] items = c[0].MenuItems();
        Border bd = Descendant<Border>(items[0], "Bd");
        AssertColor(Over("#1FFFFFFF", "#1B1E48"), PixelAt(frame, window, bd, new Point(bd.Bounds.Width - 6, bd.Bounds.Height / 2)), 2, "checked");
        AssertColor(Color.Parse("#3FE0D0"), PixelAt(frame, window, bd, new Point(bd.Bounds.Width - 0.75, bd.Bounds.Height / 2)), 10, "checked border");
        AssertColor(Color.Parse("#1B1E48"), PixelAt(frame, window, Descendant<Border>(items[1], "Bd"), new Point(items[1].Bounds.Width - 6, 10)), 1, "normal");
        Assert.Equal(0.4, Descendant<StackPanel>(items[2], "Row").Opacity);
    }

    [AvaloniaFact]
    public void OverlayScroll_Has_Slim_Thumb_Over_Content()
    {
        var (window, c) = Show(Kind("24-overlay-scroll"));
        using WriteableBitmap frame = Capture(window);
        Thumb normal = Descendant<Thumb>(c[0]), over = Descendant<Thumb>(c[1]);
        Assert.Equal(6, normal.Bounds.Width);
        Assert.True(normal.Bounds.Height >= 24);
        AssertColor(Color.Parse("#6A70C0"), PixelAt(frame, window, normal, new Point(3, normal.Bounds.Height / 2)), 1, "Thumb");
        AssertColor(Color.Parse("#8A90DA"), PixelAt(frame, window, over, new Point(3, over.Bounds.Height / 2)), 1, "Thumb pointerover");
        // The bar lies over the content: the content keeps the full width
        var presenter = Descendant<ScrollContentPresenter>(c[0]);
        Assert.Equal(220, presenter.Bounds.Width);
    }

    [AvaloniaFact]
    public void StatusProgress_Shows_Value_And_Runs_Animations()
    {
        var (window, c) = Show(Kind("25-status-progress"));
        using WriteableBitmap frame = Capture(window);
        // 40 % of 260 = 104 px: gradient #12A89C → #3FE0D0 across the width of the bar, the track behind it
        AssertColor(Color.FromRgb(41, 196, 182), PixelAt(frame, window, c[0], new Point(52, 3)), 4, "Bar middle");
        AssertColor(Color.Parse("#1C1F4A"), PixelAt(frame, window, c[0], new Point(200, 3)), 1, "Track");
        Assert.Equal(104, Descendant<Border>(c[0], "PART_Indicator").Bounds.Width, 0);
        AssertColor(Color.Parse("#FF4757"), PixelAt(frame, window, c[4], new Point(52, 3)), 1, "red");
        Assert.False(Descendant<Border>(c[2], "PART_Indicator").IsVisible);
        Assert.True(Descendant<Rectangle>(c[1], "Shimmer").IsVisible);
        Assert.False(Descendant<Rectangle>(c[0], "Shimmer").IsVisible);

        // Animations keep running: moving bar and shimmer change with time (without a fixed waiting time)
        Border runner = Descendant<Border>(c[2], "Indeterminate");
        double x1 = ((TranslateTransform)runner.RenderTransform!).X;
        RelativePoint start1 = ((ILinearGradientBrush)Descendant<Rectangle>(c[1], "Shimmer").Fill!).StartPoint;
        Assert.True(PumpUntil(() => ((TranslateTransform)runner.RenderTransform!).X != x1), "Balken steht");
        Assert.True(PumpUntil(() => ((ILinearGradientBrush)Descendant<Rectangle>(c[1], "Shimmer").Fill!).StartPoint != start1), "Schimmer steht");
    }

    [AvaloniaFact]
    public void Pulse_And_Spin_Classes_Animate()
    {
        var dot = new Ellipse { Width = 8, Height = 8, Fill = Brushes.Cyan };
        var icon = new Decorator { Width = 10, Height = 10, Child = new Border() };
        var path = new Path { Data = Resource<Geometry>("IconChevron") };
        var window = new Window { Width = 100, Height = 100, Content = new StackPanel { Children = { dot, icon, path } } };
        window.Show();
        dot.Classes.Add("pulse");
        icon.Classes.Add("spin");
        Assert.True(PumpUntil(() => dot.Opacity < 0.95), $"Puls: Opacity {dot.Opacity}");
        Assert.True(dot.Opacity >= 0.25, $"Puls unter 0,25: {dot.Opacity}");
        Assert.True(PumpUntil(() => icon.RenderTransform is { } t && t.Value != Matrix.Identity), "does not rotate");
        // other elements get no Transform pushed under, otherwise RenderTransform setters do not work
        Assert.Null(path.RenderTransform);

        dot.Classes.Remove("pulse");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(1, dot.Opacity);
    }

    [AvaloniaFact]
    public void DetailsBox_Border_And_Font()
    {
        var (window, c) = Show(Kind("26-details-box"));
        using WriteableBitmap frame = Capture(window);
        AssertColor(Over("#1FFFFFFF", Bg), PixelAt(frame, window, c[0], new Point(0.5, 30)), 2, "Border normal");
        AssertColor(Over("#1FFFFFFF", Bg), PixelAt(frame, window, c[1], new Point(0.5, 30)), 2, "Border pointerover");
        AssertColor(Color.Parse("#3FE0D0"), PixelAt(frame, window, c[2], new Point(0.5, 30)), 2, "Border with focus");
        AssertColor(Color.Parse(Bg), PixelAt(frame, window, c[2], new Point(3, 3)), 1, "Fill with focus");
        var box = (TextBox)c[0];
        Assert.Same(Resource<FontFamily>("MonoFont"), box.FontFamily);
        Assert.Equal(140, box.MaxHeight);
        Assert.True(box.IsReadOnly);
    }

    [AvaloniaFact]
    public void Card_Classes_And_IconPath_Stroke()
    {
        var (window, c) = Show(Kind("27-cards"));
        using WriteableBitmap frame = Capture(window);
        Border card = c[0].GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("Card"));
        Assert.Equal(new CornerRadius(14), card.CornerRadius);
        Assert.Equal(new Thickness(18), card.Padding);
        // Shadow like the original design (27-cards.png, area 4,10,4,-6, blur 22, 28 % black): strong and wide at the bottom,
        // weak at the sides, none on top
        double cw = card.Bounds.Width, ch = card.Bounds.Height;
        AssertColor(Color.FromRgb(9, 9, 24), PixelAt(frame, window, card, new Point(cw / 2, ch + 1.5)), 2, "1 px below the card");
        AssertColor(Color.FromRgb(10, 10, 26), PixelAt(frame, window, card, new Point(cw / 2, ch + 7.5)), 2, "7 px below");
        AssertColor(Color.FromRgb(10, 11, 28), PixelAt(frame, window, card, new Point(cw / 2, ch + 11.5)), 2, "11 px below");
        AssertColor(Color.Parse(Bg), PixelAt(frame, window, card, new Point(cw / 2, ch + 24)), 1, "24 px below");
        AssertColor(Color.FromRgb(10, 11, 28), PixelAt(frame, window, card, new Point(-2.5, ch / 2)), 2, "left");
        AssertColor(Color.Parse(Bg), PixelAt(frame, window, card, new Point(cw / 2, -3)), 1, "top");

        var path = new Path { Data = Resource<Geometry>("IconCheck") };
        path.Classes.Add("IconPath");
        var host = new Button { Theme = Theme("MoreButton"), Content = path };
        var w = new Window { Content = host };
        w.Show();
        Assert.Equal(2, path.StrokeThickness);
        Assert.Equal(PenLineCap.Round, path.StrokeLineCap);
        Assert.Equal(Color.Parse("#9497BF"), ((ISolidColorBrush)path.Stroke!).Color);
    }

    private static PreviewKind Kind(string file) => Kinds.Single(k => k.File == file);
}

internal static class StyleTestExtensions
{
    public static IEnumerable<string> GetVisualDescendantsText(this Control c) =>
        Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(c).OfType<TextBlock>().Select(t => t.Text ?? "");

    public static MenuItem[] MenuItems(this Control c) =>
        Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(c).OfType<MenuItem>().ToArray();
}

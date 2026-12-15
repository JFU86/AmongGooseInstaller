using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace AmongGooseInstaller.App.Styles;

/// <summary>
/// Line height with grid-fitted font metrics (the behavior of WPF <c>TextFormattingMode Display</c>): the metrics of
/// the font at the pixel size instead of the ideal ones Avalonia (Skia) uses. With Segoe UI 12 a line is 15 px high
/// instead of 16 (windows with height to content would grow 1 px per line). The values were measured and do not depend on the
/// font weight. Applies to Segoe UI only; other fonts (Inter, monospace) keep their line height.
/// The style in <c>Text.axaml</c> switches this on for every <see cref="TextBlock"/>; a locally set
/// <see cref="TextBlock.LineHeight"/> wins.
/// </summary>
public sealed class WpfLineHeight
{
    private WpfLineHeight() { }

    /// <summary>
    /// Grid-fitted line height of Segoe UI per pixel size 8 … 64 (index = pixel size − 8).
    /// Measured on <c>TextBlock.DesiredSize</c> with ten lines.
    /// </summary>
    private static readonly int[] SegoeUiDisplay =
    [
        11, 12, 12, 13, 15, 17, 19, 20, 21, 23, 25, 25, 28, 30, 30, 31, 32, 35, 36, 37, 38, 40, 41, 42, 45, 45, 46, 47,
        48, 50, 51, 52, 54, 55, 57, 59, 60, 61, 62, 62, 65, 66, 67, 68, 70, 71, 72, 74, 74, 76, 77, 78, 81, 82, 84,
        85, 86,
    ];

    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<WpfLineHeight, TextBlock, bool>("IsEnabled");

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TopLevel, object> Watched = new();

    static WpfLineHeight()
    {
        IsEnabledProperty.Changed.AddClassHandler<TextBlock>(OnIsEnabledChanged);
    }

    public static bool GetIsEnabled(TextBlock element) => element.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(TextBlock element, bool value) => element.SetValue(IsEnabledProperty, value);

    /// <summary>
    /// Line height in device-independent pixels, or <see cref="double.NaN"/> (Avalonia calculates it itself).
    /// The font size is rounded on scaling to whole pixels (12 at 150 % → 18 px → 25 px line →
    /// 16.67); measured at 100 %, 125 %, 150 % and 200 %.
    /// </summary>
    public static double For(FontFamily? family, double fontSize, double scaling)
    {
        if (family is null || !IsSegoeUi(family.Name) || scaling <= 0 || double.IsNaN(fontSize)) return double.NaN;
        int px = (int)Math.Round(fontSize * scaling, MidpointRounding.AwayFromZero);
        int index = px - 8;
        return index >= 0 && index < SegoeUiDisplay.Length ? SegoeUiDisplay[index] / scaling : double.NaN;
    }

    private static bool IsSegoeUi(string name)
    {
        int comma = name.IndexOf(',', StringComparison.Ordinal);
        return (comma < 0 ? name : name[..comma]).Trim().Equals("Segoe UI", StringComparison.OrdinalIgnoreCase);
    }

    private static void OnIsEnabledChanged(TextBlock text, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.GetNewValue<bool>())
        {
            text.PropertyChanged += OnTextPropertyChanged;
            text.AttachedToVisualTree += OnAttachedToVisualTree;
            Update(text);
        }
        else
        {
            text.PropertyChanged -= OnTextPropertyChanged;
            text.AttachedToVisualTree -= OnAttachedToVisualTree;
            text.SetValue(TextBlock.LineHeightProperty, double.NaN, BindingPriority.Style);
        }
    }

    private static void OnTextPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == TextBlock.FontSizeProperty || e.Property == TextBlock.FontFamilyProperty)
            Update((TextBlock)sender!);
    }

    private static void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e) => Update((TextBlock)sender!);

    private static void Update(TextBlock text)
    {
        TopLevel? top = TopLevel.GetTopLevel(text);
        if (top != null) Watch(top);
        double scaling = top?.RenderScaling ?? 1;
        double height = For(text.FontFamily, text.FontSize, scaling);
        // Style precedence: a locally set value (LineHeight in the window) wins
        if (!height.Equals(text.LineHeight)) text.SetValue(TextBlock.LineHeightProperty, height, BindingPriority.Style);
    }

    /// <summary>When the window moves to a screen with a different scaling, every line is recalculated.</summary>
    private static void Watch(TopLevel top)
    {
        if (Watched.TryGetValue(top, out _)) return;
        Watched.Add(top, new object());
        top.ScalingChanged += (_, _) =>
        {
            foreach (TextBlock text in top.GetVisualDescendants().OfType<TextBlock>())
                if (GetIsEnabled(text)) Update(text);
        };
    }
}

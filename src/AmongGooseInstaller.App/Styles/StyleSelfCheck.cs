using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using AvaloniaStyles = Avalonia.Styling.Styles;
using Path = Avalonia.Controls.Shapes.Path;

namespace AmongGooseInstaller.App.Styles;

/// <summary>
/// Style check for the self-test of the AOT EXE (<c>--selftest</c>) and the tests: finds all ControlThemes and
/// class styles from the own styles (<c>/Styles/*.axaml</c>) via the application resources, applies each theme to a matching
/// control in a window that is never shown and measures it. Covers what can only go wrong after trimming:
/// <c>StaticResource</c> across StyleIncludes, <c>BasedOn</c> on the Fluent TextBox, a theme set by a style on
/// a template part (<c>PART_ScrollViewer</c>), the setter for <see cref="WpfLineHeight"/>.
/// Must run on the UI thread after App.axaml has loaded.
/// </summary>
public static partial class StyleSelfCheck
{
    /// <summary>Number of ControlThemes expected.</summary>
    public const int ExpectedThemes = 31;

    public static string Run()
    {
        Application app = Application.Current ?? throw new InvalidOperationException("No application");
        List<AvaloniaStyles> own = OwnStyles(app);
        if (own.Count == 0) throw new InvalidOperationException("No own styles loaded");

        var themes = new List<(object Key, ControlTheme Theme)>();
        foreach (AvaloniaStyles styles in own)
            foreach (object key in styles.Resources.Keys)
                if (styles.Resources.TryGetResource(key, null, out object? value) && value is ControlTheme theme)
                    themes.Add((key, theme));
        if (themes.Count < ExpectedThemes)
            throw new InvalidOperationException($"{themes.Count} ControlThemes found, expected {ExpectedThemes}");

        var window = new Window { Width = 800, Height = 600 };
        var host = new StackPanel();
        window.Content = host;
        try
        {
            foreach (var (key, theme) in themes)
            {
                // Look up via the application, like Theme="{StaticResource …}" in the window
                if (!ReferenceEquals(app.FindResource(key), theme))
                    throw new InvalidOperationException($"{key}: not found through the application");
                Control control = Create(theme.TargetType ?? throw new InvalidOperationException($"{key}: without TargetType"), key);
                control.Theme = theme;
                Measure(host, control);
                if (!control.GetVisualChildren().Any())
                    throw new InvalidOperationException($"{key}: template not applied");
                if (control is not Thumb && (control.DesiredSize.Width <= 0 || control.DesiredSize.Height <= 0))
                    throw new InvalidOperationException($"{key}: without size ({control.DesiredSize})");
                host.Children.Remove(control);
            }

            CheckSpecialCases(app, host);
            int classes = CheckClassStyles(own, host);
            string lineHeight = CheckLineHeight(app, host);
            return $"{themes.Count} ControlThemes, {classes} class styles, {lineHeight}";
        }
        finally
        {
            // Do not close: Close before the lifetime starts would otherwise end the dispatcher (self-test "Fenster")
            window.Content = null;
        }
    }

    /// <summary>
    /// The own styles from App.axaml. Compiled XAML inserts the loaded
    /// <see cref="AvaloniaStyles"/> for every StyleInclude right away (without a source); FluentTheme is a separate type and does not count.
    /// </summary>
    private static List<AvaloniaStyles> OwnStyles(Application app) =>
        app.Styles.Select(s => s is StyleInclude include ? include.Loaded : s)
            .OfType<AvaloniaStyles>().Where(s => s.GetType() == typeof(AvaloniaStyles)).ToList();

    private static void Measure(Panel host, Control control)
    {
        host.Children.Add(control);
        host.Measure(new Size(800, 600));
        host.Arrange(new Rect(0, 0, 800, 600));
    }

    /// <summary>One control per target type; without reflection (AOT).</summary>
    private static Control Create(Type type, object key)
    {
        if (type == typeof(Button)) return new Button { Content = "Sample" };
        if (type == typeof(HyperlinkButton)) return new HyperlinkButton { Content = "Sample" };
        if (type == typeof(ToggleButton)) return new ToggleButton { Content = "Sample" };
        if (type == typeof(RadioButton)) return new RadioButton { Content = "Sample" };
        if (type == typeof(CheckBox)) return new CheckBox { Content = "Sample" };
        if (type == typeof(ComboBox)) return new ComboBox { Width = 200, ItemsSource = new[] { "Sample" }, SelectedIndex = 0 };
        if (type == typeof(ComboBoxItem)) return new ComboBoxItem { Content = "Sample" };
        if (type == typeof(ContextMenu)) return new ContextMenu { Items = { new MenuItem { Header = "Sample" } } };
        if (type == typeof(MenuItem)) return new MenuItem { Header = "Sample" };
        if (type == typeof(Separator)) return new Separator();
        if (type == typeof(RepeatButton)) return new RepeatButton { Width = 6, Height = 20 };
        if (type == typeof(Thumb)) return new Thumb();
        if (type == typeof(ScrollBar)) return new ScrollBar { Orientation = Orientation.Vertical, Height = 100, Maximum = 100, ViewportSize = 20 };
        if (type == typeof(ScrollViewer)) return new ScrollViewer { Height = 50, Content = new TextBlock { Text = "Sample\nSample\nSample\nSample" } };
        if (type == typeof(ProgressBar)) return new ProgressBar { Width = 200, Value = 40 };
        if (type == typeof(TextBox)) return new TextBox { Width = 200, Text = "Sample" };
        throw new InvalidOperationException($"{key}: no sample control for {type.Name}");
    }

    /// <summary>What crosses file boundaries and Fluent: resources from Colors.axaml, BasedOn, theme by style.</summary>
    private static void CheckSpecialCases(Application app, Panel host)
    {
        var select = new Button { Theme = (ControlTheme)app.FindResource("SelectButton")!, Content = "v1" };
        Measure(host, select);
        Path chevron = select.GetVisualDescendants().OfType<Path>().FirstOrDefault(p => p.Name == "Chevron")
                       ?? throw new InvalidOperationException("SelectButton: Chevron missing");
        if (chevron.Data is null || chevron.Bounds.Width <= 0)
            throw new InvalidOperationException("SelectButton: IconChevron from Colors.axaml not resolved");
        host.Children.Remove(select);

        var details = new TextBox { Theme = (ControlTheme)app.FindResource("DetailsBox")!, Width = 300, Text = "Sample" };
        Measure(host, details);
        if (!details.GetVisualDescendants().Any(v => v is Visual { Name: "PART_TextPresenter" }))
            throw new InvalidOperationException("DetailsBox: template of the Fluent TextBox (BasedOn) missing");
        ScrollViewer scroll = details.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault(s => s.Name == "PART_ScrollViewer")
                              ?? throw new InvalidOperationException("DetailsBox: PART_ScrollViewer missing");
        if (!ReferenceEquals(scroll.Theme, app.FindResource("OverlayScroll")))
            throw new InvalidOperationException("DetailsBox: OverlayScroll not set on PART_ScrollViewer");
        host.Children.Remove(details);
    }

    [GeneratedRegex(@"^(\w+)\.([\w-]+)$")]
    private static partial Regex SimpleClassSelector();

    /// <summary>
    /// Every style of the form <c>Type.Class</c> with fixed setters: an element with the class must carry the values.
    /// Styles without fixed setters (animation or binding only) do not count.
    /// </summary>
    private static int CheckClassStyles(List<AvaloniaStyles> own, Panel host)
    {
        int count = 0;
        foreach (Style style in own.SelectMany(s => s).OfType<Style>())
        {
            Match match = SimpleClassSelector().Match(style.Selector?.ToString() ?? "");
            if (!match.Success) continue;
            var setters = style.Setters.OfType<Setter>()
                .Where(s => s.Property != null && s.Value is not BindingBase && s.Value is not null).ToList();
            if (setters.Count == 0) continue;
            Control? element = match.Groups[1].Value switch
            {
                "Border" => new Border(),
                "TextBlock" => new TextBlock { Text = "Sample" },
                "Path" => new Path(),
                "Grid" => new Grid(),
                "Ellipse" => new Avalonia.Controls.Shapes.Ellipse(),
                "Decorator" => new Decorator(),
                _ => null,
            };
            if (element is null) continue; // building blocks of other types (views) are not checked by this list
            element.Classes.Add(match.Groups[2].Value);
            Measure(host, element);
            foreach (Setter setter in setters)
            {
                object? actual = element.GetValue(setter.Property!);
                if (!Equals(actual, setter.Value))
                    throw new InvalidOperationException($"{style.Selector}: {setter.Property!.Name} is {actual}, expected {setter.Value}");
            }
            host.Children.Remove(element);
            count++;
        }
        if (count == 0) throw new InvalidOperationException("No class styles found");
        return count;
    }

    /// <summary>Line height with grid-fitted metrics (Text.axaml): on Windows with Segoe UI 12 → 15 px.</summary>
    private static string CheckLineHeight(Application app, Panel host)
    {
        if (app.FindResource("UiFont") is not FontFamily font || !font.Name.StartsWith("Segoe UI", StringComparison.OrdinalIgnoreCase))
            return "Line height: other font, unchanged";
        var text = new TextBlock { Text = "Sample\nSample", FontFamily = font, FontSize = 12 };
        Measure(host, text);
        double expected = WpfLineHeight.For(font, 12, TopLevel.GetTopLevel(text)?.RenderScaling ?? 1);
        if (!text.LineHeight.Equals(expected))
            throw new InvalidOperationException($"Line height {text.LineHeight}, expected {expected}");
        host.Children.Remove(text);
        return $"Line height Segoe UI 12 = {expected:0.##}";
    }
}

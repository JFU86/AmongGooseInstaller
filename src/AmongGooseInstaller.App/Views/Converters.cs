using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;

namespace AmongGooseInstaller.App.Views;

/// <summary>
/// Small converters for the bindings of the views (enums and resources). Without reflection so that they run under Native AOT.
/// </summary>
public static class Conv
{
    /// <summary>
    /// true if the value (as text) equals one of the entries in the parameter, separated by commas; "!" at the start
    /// inverts the result. Example: <c>ConverterParameter=Update,Warn</c>.
    /// </summary>
    public static IValueConverter Is { get; } = new IsConverter();

    /// <summary>
    /// Resource whose key is formed by the parameter with the value: <c>{0}</c> stands for the value
    /// (<c>Icon{0}</c> + <c>DialogIcon.Warn</c> → <c>IconWarn</c>), or a mapping <c>value=key;…;*=key</c>.
    /// </summary>
    public static IValueConverter Resource { get; } = new ResourceConverter();

    /// <summary>Text from a mapping <c>value=text;…;*=text</c>; spaces in the text are kept.</summary>
    public static IValueConverter Text { get; } = new TextConverter();

    /// <summary>Number from a mapping <c>value=number;…;*=number</c> (widths, stroke widths).</summary>
    public static IValueConverter Number { get; } = new NumberConverter();

    /// <summary>Name of the selected version or empty (no binding error when nothing is selected).</summary>
    public static IValueConverter VersionName { get; } =
        new FuncValueConverter<AmongGooseInstaller.App.ViewModels.VersionItemViewModel?, string>(v => v?.Name ?? "");

    internal static string? Map(object? value, string spec)
    {
        string text = value?.ToString() ?? "";
        if (!spec.Contains('=')) return string.Format(CultureInfo.InvariantCulture, spec, text);
        string? fallback = null;
        foreach (string pair in spec.Split(';'))
        {
            int eq = pair.IndexOf('=');
            if (eq < 0) continue;
            string key = pair[..eq].Trim();
            string result = pair[(eq + 1)..];
            if (key == "*") fallback = result;
            else if (key.Split(',').Any(k => string.Equals(k.Trim(), text, StringComparison.Ordinal))) return result;
        }
        return fallback;
    }

    internal static object? FindResource(string key) =>
        Application.Current != null && Application.Current.TryFindResource(key, out object? value) ? value : null;

    private sealed class IsConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            string spec = parameter as string ?? "";
            bool negate = spec.StartsWith('!');
            if (negate) spec = spec[1..];
            string text = value?.ToString() ?? "";
            bool hit = spec.Split(',').Any(s => string.Equals(s.Trim(), text, StringComparison.Ordinal));
            return hit != negate;
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    private sealed class ResourceConverter : IValueConverter
    {
        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            string? key = Map(value, parameter as string ?? "{0}");
            return key == null ? null : FindResource(key);
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    private sealed class TextConverter : IValueConverter
    {
        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            Map(value, parameter as string ?? "") ?? "";

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    private sealed class NumberConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            string? text = Map(value, parameter as string ?? "");
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : 0d;
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}

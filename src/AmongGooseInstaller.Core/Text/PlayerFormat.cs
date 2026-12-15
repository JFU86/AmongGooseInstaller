using System.Globalization;

namespace AmongGooseInstaller.Core.Text;

/// <summary>
/// Numbers and sizes for players: German with a comma as decimal separator ("1,4 GB"),
/// English with a point ("1.4 GB"); no thousands separator in either. Runs with <c>InvariantGlobalization</c>, so the
/// number format is fixed here and follows <see cref="UiLanguage"/>.
/// The two size formats stay separate: <see cref="DownloadSize"/> (with KB level, truncated)
/// for downloads and free space, <see cref="ModSize"/> (without KB level, rounded) for mod sizes.
/// </summary>
public static class PlayerFormat
{
    private static readonly NumberFormatInfo GermanNumbers = CreateGerman();

    /// <summary>Number format of the language in use, without depending on installed cultures.</summary>
    public static NumberFormatInfo Numbers => UiLanguage.IsGerman ? GermanNumbers : NumberFormatInfo.InvariantInfo;

    private static NumberFormatInfo CreateGerman()
    {
        var numbers = (NumberFormatInfo)CultureInfo.InvariantCulture.NumberFormat.Clone();
        numbers.NumberDecimalSeparator = ",";
        numbers.NumberGroupSeparator = ".";
        numbers.PercentDecimalSeparator = ",";
        numbers.PercentGroupSeparator = ".";
        numbers.CurrencyDecimalSeparator = ",";
        numbers.CurrencyGroupSeparator = ".";
        return NumberFormatInfo.ReadOnly(numbers);
    }

    /// <summary>"640 MB", "1,4 GB", "850 KB".</summary>
    public static string DownloadSize(long bytes)
    {
        if (bytes >= 1024L * 1024 * 1024) return Text(bytes / (1024.0 * 1024 * 1024), "0.0") + " GB";
        if (bytes >= 1024L * 1024) return (bytes / (1024 * 1024)).ToString(Numbers) + " MB";
        return Math.Max(0, bytes / 1024).ToString(Numbers) + " KB";
    }

    /// <summary>"12 MB/s", "2,5 MB/s", "850 KB/s".</summary>
    public static string Speed(double bytesPerSecond)
    {
        double mb = bytesPerSecond / (1024 * 1024);
        if (mb >= 10) return Text(Math.Round(mb), null) + " MB/s";
        if (mb >= 1) return Text(mb, "0.0") + " MB/s";
        return Text(Math.Round(bytesPerSecond / 1024), null) + " KB/s";
    }

    /// <summary>Remaining time, roughly rounded: "a few seconds", "about 40 seconds", "about 1 minute", "about 3 minutes".</summary>
    public static string Remaining(double seconds)
    {
        if (seconds < 10) return Strings.Remaining_FewSeconds;
        if (seconds < 50) return string.Format(Strings.Remaining_Seconds, Text(Math.Ceiling(seconds / 10) * 10, null));
        if (seconds < 90) return Strings.Remaining_OneMinute;
        return string.Format(Strings.Remaining_Minutes, Text(Math.Round(seconds / 60), null));
    }

    /// <summary>Size of a mod, e.g. "1,4 GB" or "350 MB".</summary>
    public static string ModSize(long bytes)
    {
        double gb = bytes / (1024.0 * 1024 * 1024);
        if (gb >= 1) return Text(gb, "0.0") + " GB";
        return Text(bytes / (1024.0 * 1024), "0") + " MB";
    }

    /// <summary>
    /// Decimal number without a negative zero: .NET writes values that round to zero as "-0"
    /// (e.g. -0.3 with "0"). A minus in front of only zeros is therefore dropped.
    /// </summary>
    private static string Text(double value, string? format)
    {
        string text = format == null ? value.ToString(Numbers) : value.ToString(format, Numbers);
        return text.Length > 1 && text[0] == '-' && text.AsSpan(1).TrimStart("0" + Numbers.NumberDecimalSeparator).IsEmpty ? text[1..] : text;
    }
}

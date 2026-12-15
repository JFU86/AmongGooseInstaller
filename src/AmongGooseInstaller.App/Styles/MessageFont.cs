using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia.Controls;

namespace AmongGooseInstaller.App.Styles;

/// <summary>
/// Base font size of the system message font (like <c>SystemFonts.MessageFontSize</c> in WPF). That is
/// the message font from <c>SPI_GETNONCLIENTMETRICS</c> (<c>lfMessageFont.lfHeight</c>), converted with the
/// system DPI; it follows the Windows setting "Make text bigger" (100 % → 12, 125 % → 15).
/// Call before the main window is loaded, because <c>UiFontSize</c> is read via <c>StaticResource</c>.
/// </summary>
public static class MessageFont
{
    /// <summary>Default without Windows or when the query fails (Segoe UI 9 pt at 96 DPI).</summary>
    public const double DefaultSize = 12;

    /// <summary>Sets <c>UiFontSize</c> in the application resources to <see cref="MessageFontSize"/>.</summary>
    public static double Apply(IResourceDictionary resources)
    {
        double size = MessageFontSize();
        resources["UiFontSize"] = size;
        return size;
    }

    /// <summary>Size of the message font in device-independent pixels, calculated like <c>SystemFonts.MessageFontSize</c>.</summary>
    public static double MessageFontSize()
    {
        if (!OperatingSystem.IsWindows()) return DefaultSize;
        try
        {
            var metrics = new NonClientMetrics { Size = (uint)Unsafe.SizeOf<NonClientMetrics>() };
            if (SystemParametersInfoW(SpiGetNonClientMetrics, metrics.Size, ref metrics, 0) == 0) return DefaultSize;
            return FromLogFontHeight(metrics.MessageFont.Height, GetDpiForSystem());
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return DefaultSize;
        }
    }

    /// <summary>
    /// Same as <c>SystemFonts.ConvertFontHeight</c>: <c>(double)(Math.Abs(height) * 96 / dpi)</c> in integers, so
    /// truncated; DPI 0 gives 12.
    /// </summary>
    public static double FromLogFontHeight(int height, uint dpi) =>
        dpi == 0 || height == 0 ? DefaultSize : (double)(Math.Abs(height) * 96 / (int)dpi);

    private const uint SpiGetNonClientMetrics = 0x0029;

    // Blittable fields only (no char, no bool): no runtime marshalling, AOT-compatible, no unsafe
    [StructLayout(LayoutKind.Sequential)]
    private struct LogFont
    {
        public int Height, Width, Escapement, Orientation, Weight;
        public byte Italic, Underline, StrikeOut, CharSet, OutPrecision, ClipPrecision, Quality, PitchAndFamily;
        public FaceName Face;
    }

    [InlineArray(32)]
    private struct FaceName
    {
        private ushort _first;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NonClientMetrics
    {
        public uint Size;
        public int BorderWidth, ScrollWidth, ScrollHeight, CaptionWidth, CaptionHeight;
        public LogFont CaptionFont;
        public int SmallCaptionWidth, SmallCaptionHeight;
        public LogFont SmallCaptionFont;
        public int MenuWidth, MenuHeight;
        public LogFont MenuFont, StatusFont, MessageFont;
        public int PaddedBorderWidth;
    }

#pragma warning disable SYSLIB1054 // LibraryImport would need AllowUnsafeBlocks in the app project; the signature is blittable
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int SystemParametersInfoW(uint action, uint param, ref NonClientMetrics metrics, uint winIni);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetDpiForSystem();
#pragma warning restore SYSLIB1054
}

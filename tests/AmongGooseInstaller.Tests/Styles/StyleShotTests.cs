using System.Net;
using System.Text;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;

namespace AmongGooseInstaller.Tests.Styles;

/// <summary>
/// Renders every preview window from <see cref="StylePreview.Kinds"/>. If <c>LAUNCHER_SHOTS</c> is set (folder), the
/// images land there as PNG, plus a contact sheet <c>index.html</c>; if images of
/// the original design with the same name lie next to it in <c>..\wpf-shots</c>, they are shown below for comparison.
/// </summary>
public class StyleShotTests
{
    public static TheoryData<string> KindFiles()
    {
        var data = new TheoryData<string>();
        foreach (PreviewKind kind in StylePreview.Kinds) data.Add(kind.File);
        return data;
    }

    [AvaloniaTheory]
    [MemberData(nameof(KindFiles))]
    public void Preview_Renders(string file)
    {
        PreviewKind kind = StylePreview.Kinds.Single(k => k.File == file);
        var (window, controls) = StylePreview.Show(kind);

        using WriteableBitmap frame = StylePreview.Capture(window);

        Assert.All(controls, c => Assert.True(c.Bounds.Width > 0 && c.Bounds.Height > 0, $"{file}: control without size"));
        string? dir = Environment.GetEnvironmentVariable("LAUNCHER_SHOTS");
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
            frame.Save(Path.Combine(dir, file + ".png"), PngBitmapEncoderOptions.Default);
            WriteIndex(dir);
        }
        window.Close();
    }

    /// <summary>Contact sheet: every kind with label, Avalonia on top, original design (WPF) below, if present.</summary>
    private static void WriteIndex(string dir)
    {
        var html = new StringBuilder();
        html.AppendLine("<!DOCTYPE html><html lang=\"de\"><head><meta charset=\"utf-8\"><title>E4 Stile – Kontaktbogen</title>");
        html.AppendLine("<style>body{background:#202230;color:#ECEDFA;font:14px 'Segoe UI',sans-serif;margin:24px}"
                        + "h2{font-size:16px;margin:28px 0 4px}p{color:#9497BF;margin:0 0 8px}figure{margin:0 0 10px}"
                        + "figcaption{color:#9497BF;font-size:12px;margin-bottom:4px}img{display:block;image-rendering:pixelated}</style></head><body>");
        html.AppendLine("<h1>Styles: headless images (Avalonia 12) and original design (WPF)</h1>");
        html.AppendLine("<p>States from left to right as labelled. Pseudo-classes set by hand.</p>");
        string wpfDir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(dir).TrimEnd('\\'))!, "wpf-shots");
        foreach (PreviewKind kind in StylePreview.Kinds)
        {
            html.Append("<h2>").Append(WebUtility.HtmlEncode(kind.File)).AppendLine("</h2>");
            html.Append("<p>").Append(WebUtility.HtmlEncode(kind.Title)).AppendLine("</p>");
            if (File.Exists(Path.Combine(dir, kind.File + ".png")))
                html.Append("<figure><figcaption>Avalonia 2.0</figcaption><img src=\"").Append(kind.File).AppendLine(".png\"></figure>");
            if (File.Exists(Path.Combine(wpfDir, kind.File + ".png")))
                html.Append("<figure><figcaption>WPF original (Theme.xaml)</figcaption><img src=\"../wpf-shots/").Append(kind.File).AppendLine(".png\"></figure>");
        }
        html.AppendLine("</body></html>");
        File.WriteAllText(Path.Combine(dir, "index.html"), html.ToString());
    }
}

using AmongGooseInstaller.App;
using AmongGooseInstaller.App.Views;
using AmongGooseInstaller.Tests;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;

[assembly: AvaloniaTestApplication(typeof(HeadlessApp))]

namespace AmongGooseInstaller.Tests;

public static class HeadlessApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App.App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

public class MainWindowTests
{
    [AvaloniaFact]
    public void Window_Shows_Title_And_Accessible_Caption_Buttons()
    {
        var window = new MainWindow();
        window.Show();

        Assert.Equal("Among Goose – Mod Launcher", window.Title);
        Assert.Equal("Schließen", Avalonia.Automation.AutomationProperties.GetName(window.Header.CloseButton));
        Assert.Equal("Minimieren", Avalonia.Automation.AutomationProperties.GetName(window.Header.MinimizeButton));
        Assert.Equal(WindowDecorations.BorderOnly, window.WindowDecorations);
    }

    [AvaloniaFact]
    public void Window_Renders()
    {
        var window = new MainWindow();
        window.Show();

        using WriteableBitmap? frame = window.CaptureRenderedFrame();

        Assert.NotNull(frame);
        Assert.Equal(680, frame!.PixelSize.Width);
    }
}

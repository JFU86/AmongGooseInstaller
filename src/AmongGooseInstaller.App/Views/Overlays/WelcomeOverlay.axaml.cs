using Avalonia.Controls;

namespace AmongGooseInstaller.App.Views.Overlays;

public partial class WelcomeOverlay : UserControl
{
    public WelcomeOverlay() => InitializeComponent();

    internal Button StartFocus => WelcomeGo;
}

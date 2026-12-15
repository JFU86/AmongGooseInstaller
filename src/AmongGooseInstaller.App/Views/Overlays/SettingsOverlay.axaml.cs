using Avalonia.Controls;

namespace AmongGooseInstaller.App.Views.Overlays;

public partial class SettingsOverlay : UserControl
{
    public SettingsOverlay() => InitializeComponent();

    internal Button StartFocus => SettingsDone;
}

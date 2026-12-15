using AmongGooseInstaller.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AmongGooseInstaller.App.Views;

public partial class InstallView : UserControl
{
    public InstallView() => InitializeComponent();

    // Two ways, one value in the view model (Replace = IsAddChosen false); also when chosen with the arrow keys
    private void OnReplaceChecked(object? sender, RoutedEventArgs e)
    {
        if (ReplaceOption.IsChecked == true && DataContext is InstallViewModel vm) vm.IsAddChosen = false;
    }

    private void OnAddChecked(object? sender, RoutedEventArgs e)
    {
        if (AddOption.IsChecked == true && DataContext is InstallViewModel vm) vm.IsAddChosen = true;
    }
}

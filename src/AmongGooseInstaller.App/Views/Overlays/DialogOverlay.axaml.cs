using AmongGooseInstaller.App.ViewModels;
using Avalonia.Automation;
using Avalonia.Controls;

namespace AmongGooseInstaller.App.Views.Overlays;

public partial class DialogOverlay : UserControl
{
    public DialogOverlay()
    {
        InitializeComponent();
        // The second button announces the feedback of the report button ("✔ Copied") politely (name +
        // live region). Label and name come via bindings from the view model
        // (SecondaryText, SecondaryName); here only the live setting, which changes per dialog
        DataContextChanged += (_, _) => AutomationProperties.SetLiveSetting(DialogSecondary,
            (DataContext as DialogViewModel)?.ReportButton == null ? AutomationLiveSetting.Off : AutomationLiveSetting.Polite);
    }

    /// <summary>Button that gets the focus on opening: Cancel as the safe default, otherwise the main button.</summary>
    internal Button StartFocus => DataContext is DialogViewModel { FocusPrimary: false } ? DialogCancel : DialogPrimary;

    internal Border Card => DialogCard;
}

using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;

namespace AmongGooseInstaller.App.Views;

/// <summary>
/// Frame whose content screen readers cannot reach while an overlay lies above it (overlays are
/// modal for automation as well). The mouse is already blocked by the overlay's background, the keyboard by the tab cycle
/// of the card; without this frame a screen reader in reading mode would still run through the window below.
/// With <see cref="IsCovered"/> the automation node reports no children and announces every change
/// (ChildrenChanged) so that UIA re-reads the tree.
/// </summary>
public class AutomationGate : Border
{
    public static readonly StyledProperty<bool> IsCoveredProperty =
        AvaloniaProperty.Register<AutomationGate, bool>(nameof(IsCovered));

    /// <summary>An overlay lies above: take the content out of the automation tree.</summary>
    public bool IsCovered
    {
        get => GetValue(IsCoveredProperty);
        set => SetValue(IsCoveredProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(Border);

    protected override AutomationPeer OnCreateAutomationPeer() => new GatePeer(this);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsCoveredProperty && ControlAutomationPeer.FromElement(this) is GatePeer peer)
            peer.Refresh();
    }

    // Like Border itself (NoneAutomationPeer): no own element for screen readers, only a carrier of the children
    private sealed class GatePeer(AutomationGate owner) : NoneAutomationPeer(owner)
    {
        protected override IReadOnlyList<AutomationPeer>? GetChildrenCore() =>
            owner.IsCovered ? [] : base.GetChildrenCore();

        internal void Refresh() => InvalidateChildren();
    }
}

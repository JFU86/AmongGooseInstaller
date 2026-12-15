using AmongGooseInstaller.Core.Mods;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AmongGooseInstaller.App.Services;

/// <summary>
/// "The launcher is working".
/// While installing, starting or deleting, the buttons of the mod rows except the menu are locked.
/// </summary>
public sealed partial class BusyState(IUiDispatcher dispatcher, IWindowActions window) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAct))]
    public partial bool IsBusy { get; private set; }

    /// <summary>false while installing, starting or deleting.</summary>
    public bool CanAct => !IsBusy;

    /// <summary>Installation or update that can be cancelled right now.</summary>
    public WorkCancel? Work { get; set; }

    /// <summary>Cancel waiting for Steam at game start.</summary>
    public CancellationTokenSource? LaunchCts { get; set; }

    /// <summary>The window was closed during an installation: close as soon as the work is done.</summary>
    public bool CloseWhenIdle { get; set; }

    /// <summary>
    /// A game start still checks mod, game and profile before it locks. Until then the
    /// switch back (<c>RecoverAsync</c>) and a second start wait.
    /// </summary>
    public bool LaunchPreparing { get; set; }

    public void Set(bool busy)
    {
        IsBusy = busy;
        if (!busy && CloseWhenIdle)
            dispatcher.Post(() => { if (!IsBusy) window.Close(); });
    }
}

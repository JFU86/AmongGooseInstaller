using AmongGooseInstaller.App.Services;
using AmongGooseInstaller.Core.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AmongGooseInstaller.App.ViewModels;

/// <summary>
/// "Speicherort" row – a building block for the Installieren tab, Welcome and Settings: path, subline,
/// "Zurück zum Steam-Ordner", "Ändern …", red or amber message. What "Ändern …" and the link do is decided by the
/// page that holds it.
/// </summary>
public sealed partial class LocationViewModel : ObservableObject
{
    private readonly Func<Task> _change;
    private readonly Action _backToDefault;
    private readonly Func<bool> _canAct;

    public LocationViewModel(Func<Task> change, Action backToDefault, Func<bool>? canAct = null)
    {
        _change = change;
        _backToDefault = backToDefault;
        _canAct = canAct ?? (() => true);
    }

    [ObservableProperty]
    public partial bool IsAvailable { get; private set; }

    [ObservableProperty]
    public partial string Label { get; private set; } = Strings.Location_Label;

    [ObservableProperty]
    public partial string? Path { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSub))]
    public partial string? Sub { get; private set; }

    public bool HasSub => Sub != null;

    /// <summary>Folder is fixed: no subline, no "Ändern …", field without background.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowChange))]
    public partial bool IsFixed { get; private set; }

    public bool ShowChange => !IsFixed;

    /// <summary>Link visible and reachable by Tab; empty and invisible otherwise.</summary>
    [ObservableProperty]
    public partial bool ShowDefaultLink { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    public partial string? Message { get; private set; }

    [ObservableProperty]
    public partial LocationMessageKind MessageKind { get; private set; }

    public bool HasMessage => Message != null;

    /// <summary>Location not allowed: red folder icon.</summary>
    [ObservableProperty]
    public partial bool IsBlocked { get; private set; }

    public void Apply(LocationState state)
    {
        IsAvailable = state.Available;
        Label = state.Label;
        Path = state.Path;
        IsFixed = state.Fixed;
        Sub = state.Fixed ? null : state.Sub;
        ShowDefaultLink = !state.Fixed && state.ShowDefaultLink;
        Message = state.Message;
        MessageKind = state.Message == null ? LocationMessageKind.None : state.MessageKind;
        IsBlocked = state.Blocked;
    }

    /// <summary>
    /// "Ändern …" and "Zurück zum Steam-Ordner" may act: in the Installieren tab not during work.
    /// </summary>
    public bool CanAct => _canAct();

    /// <summary>Lock changed: re-read the enabled state of the buttons.</summary>
    internal void NotifyCanActChanged()
    {
        OnPropertyChanged(nameof(CanAct));
        ChangeCommand.NotifyCanExecuteChanged();
        BackToDefaultCommand.NotifyCanExecuteChanged();
    }

    /// <summary>"Ändern …" (name "Speicherort ändern").</summary>
    [RelayCommand(CanExecute = nameof(CanAct))]
    private Task ChangeAsync() => CanAct ? _change() : Task.CompletedTask;

    /// <summary>"Zurück zum Steam-Ordner".</summary>
    [RelayCommand(CanExecute = nameof(CanAct))]
    private void BackToDefault()
    {
        if (CanAct) _backToDefault();
    }
}

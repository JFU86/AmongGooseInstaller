using System.Collections.ObjectModel;
using System.ComponentModel;
using AmongGooseInstaller.Core.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AmongGooseInstaller.App.ViewModels;

/// <summary>Icons of the dialogs.</summary>
public enum DialogIcon
{
    Warn,
    Repair,
    Wrench,
    Shield,
    Package,
    Download,
    Trash,
    Link,
    File,
    Check,
}

/// <summary>Color of a row icon.</summary>
public enum DialogColor
{
    Cyan,
    Amber,
    Red,
    Green,
}

/// <summary>Row in the dialog: icon, text, optionally a value on the right (e.g. size). Without a color it is red.</summary>
public sealed record DialogLine(DialogIcon Icon, string Text, DialogColor Color = DialogColor.Red, string? Side = null);

/// <summary>Content of a dialog.</summary>
public sealed record DialogRequest
{
    public required string Title { get; init; }
    public required DialogIcon Badge { get; init; }
    /// <summary>Red instead of amber (card, badge).</summary>
    public bool Danger { get; init; }
    public string? Lead { get; init; }
    public IReadOnlyList<DialogLine> Lines { get; init; } = [];
    /// <summary>Green box "stays intact".</summary>
    public string? Keep { get; init; }
    /// <summary>Red warning text below the box.</summary>
    public string? Warn { get; init; }
    public string? CancelText { get; init; }
    public string? SecondaryText { get; init; }
    public required string PrimaryText { get; init; }
    /// <summary>Main button red.</summary>
    public bool PrimaryDanger { get; init; }
    public string? Details { get; init; }
}

/// <summary>
/// Open dialog for the overlay. Buttons return 0 = cancel, 1 = second button, 2 = main button; the
/// <see cref="Services.DialogService"/> closes it and hands the result to the waiting flow.
/// </summary>
public sealed partial class DialogViewModel : ObservableObject
{
    private readonly Action<int> _close;
    private Action<bool>? _checkChanged;

    public DialogViewModel(DialogRequest request, Action<int> close)
    {
        _close = close;
        Request = request;
        Lines = new ObservableCollection<DialogLine>(request.Lines);
        PrimaryText = request.PrimaryText;
        string? details = string.IsNullOrWhiteSpace(request.Details) ? null : request.Details.Trim();
        Details = details;
    }

    public DialogRequest Request { get; }

    public string Title => Request.Title;
    public DialogIcon Badge => Request.Badge;
    public bool Danger => Request.Danger;
    public string? Lead => Request.Lead;
    public bool HasLead => !string.IsNullOrEmpty(Request.Lead);
    public ObservableCollection<DialogLine> Lines { get; }

    /// <summary>Rows below the checkbox (one per mod when "Mods auch entfernen" is on).</summary>
    public ObservableCollection<DialogLine> LinesAfter { get; } = [];

    public string? Keep => Request.Keep;
    public bool HasKeep => !string.IsNullOrEmpty(Request.Keep);
    public string? Warn => Request.Warn;
    public bool HasWarn => !string.IsNullOrEmpty(Request.Warn);
    public string? CancelText => Request.CancelText;
    public bool HasCancel => !string.IsNullOrEmpty(Request.CancelText);
    /// <summary>Label of the second button; in the problem-report dialog: text of the report button ("✔ Kopiert" during the feedback).</summary>
    public string? SecondaryText => ReportButton?.Text ?? Request.SecondaryText;

    /// <summary>Name of the second button for screen readers; in the problem-report dialog "Problembericht kopiert" during the feedback.</summary>
    public string? SecondaryName => ReportButton?.SpokenName ?? SecondaryText;

    public bool HasSecondary => !string.IsNullOrEmpty(Request.SecondaryText);
    public bool PrimaryDanger => Request.PrimaryDanger;

    /// <summary>Initial focus: "Abbrechen" if present (safe default), otherwise the main button; in the problem-report dialog always the main button.</summary>
    public bool FocusPrimary => !HasCancel || ReportButton != null;

    [ObservableProperty]
    public partial string PrimaryText { get; set; }

    public string? Details { get; }
    public bool HasDetails => Details != null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailsLinkText))]
    public partial bool DetailsOpen { get; set; }

    public string DetailsLinkText => DetailsOpen ? Strings.Dialog_DetailsHide : Strings.Dialog_DetailsShow;

    [ObservableProperty]
    public partial bool HasCheck { get; private set; }

    [ObservableProperty]
    public partial string CheckText { get; private set; } = "";

    [ObservableProperty]
    public partial string? CheckSub { get; private set; }

    [ObservableProperty]
    public partial bool IsChecked { get; set; }

    /// <summary>Problem-report dialog: the second button copies the problem report instead of closing the dialog.</summary>
    public ReportButtonViewModel? ReportButton
    {
        get => _reportButton;
        init
        {
            _reportButton = value;
            if (value != null) value.PropertyChanged += OnReportChanged;
        }
    }

    private readonly ReportButtonViewModel? _reportButton;

    // Via the properties instead of code-behind: locally set content would override the binding permanently,
    // a later dialog in the same overlay would then still show the report text
    private void OnReportChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ReportButtonViewModel.Text) or nameof(ReportButtonViewModel.SpokenName))
        {
            OnPropertyChanged(nameof(SecondaryText));
            OnPropertyChanged(nameof(SecondaryName));
        }
    }

    [RelayCommand]
    private void CancelButton() => _close(0);

    [RelayCommand]
    private void Secondary()
    {
        if (ReportButton != null)
        {
            ReportButton.CopyCommand.Execute(null);
            return;
        }
        _close(1);
    }

    [RelayCommand]
    private void Primary() => _close(2);

    [RelayCommand]
    private void ToggleDetails() => DetailsOpen = !DetailsOpen;

    /// <summary>Show a checkbox (initially off); <paramref name="changed"/> runs on every change.</summary>
    internal void ShowCheck(string text, string? sub, Action<bool> changed)
    {
        _checkChanged = null;
        CheckText = text;
        CheckSub = string.IsNullOrEmpty(sub) ? null : sub;
        IsChecked = false;
        _checkChanged = changed;
        HasCheck = true;
    }

    partial void OnIsCheckedChanged(bool value) => _checkChanged?.Invoke(value);
}

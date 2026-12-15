using AmongGooseInstaller.App.Services;
using AmongGooseInstaller.Core.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AmongGooseInstaller.App.ViewModels;

/// <summary>
/// Button "Bericht kopieren" (Settings) or "Problembericht kopieren" (problem-report dialog): shows "✔ Kopiert" or
/// "Nicht kopiert" for 2 s, carries its own name for screen readers (polite live region) meanwhile and then returns
/// to the label – only if nothing else is there in the meantime.
/// </summary>
public sealed partial class ReportButtonViewModel : ObservableObject
{
    public static readonly TimeSpan FeedbackTime = TimeSpan.FromSeconds(2);

    private readonly ReportService _report;
    private readonly IDelay _delay;

    public ReportButtonViewModel(ReportService report, IDelay delay, string label)
    {
        _report = report;
        _delay = delay;
        Label = label;
        Text = label;
    }

    public string Label { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SpokenName))]
    public partial string Text { get; private set; }

    /// <summary>"Problembericht kopiert" or "… nicht kopiert" during the feedback, otherwise null (name from the text).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SpokenName))]
    public partial string? AccessibleName { get; private set; }

    /// <summary>Name of the button for screen readers: the feedback, otherwise the label.</summary>
    public string SpokenName => AccessibleName ?? Text;

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task CopyAsync()
    {
        bool copied = await _report.CopyAsync();
        string shown = copied ? Strings.Report_Copied : Strings.Report_NotCopied;
        Text = shown;
        AccessibleName = copied ? Strings.Report_CopiedName : Strings.Report_NotCopiedName;

        await _delay.Delay(FeedbackTime);
        if (Text != shown) return;
        Text = Label;
        AccessibleName = null;
    }
}

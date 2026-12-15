using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using AmongGooseInstaller.App.Services;
using AmongGooseInstaller.Core.Data;
using AmongGooseInstaller.Core.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AmongGooseInstaller.App.ViewModels;

/// <summary>Kind of message in the status bar: color, icon, line on top.</summary>
public enum StatusKind
{
    Info,
    /// <summary>Work is running: progress bar instead of line, spinning icon.</summary>
    Busy,
    Success,
    /// <summary>Amber; not used by the existing flows yet.</summary>
    Warning,
    Error,
}

/// <summary>
/// A line of the status text: dimmed sub-line (marker <see cref="StatusViewModel.Sub"/>) or normal line,
/// whose part from a drive path onward is in monospace.
/// </summary>
public sealed record StatusLine(string Text, string? PathPart, bool Muted);

/// <summary>
/// Status bar at the bottom. Every new message goes into the log once, while working only the first line.
/// </summary>
public sealed partial class StatusViewModel : ObservableObject
{
    /// <summary>Start of a dimmed sub-line in the status text.</summary>
    public const char Sub = '\u0001';

    private static readonly Regex PathStart = new(@"[A-Za-z]:\\", RegexOptions.CultureInvariant);

    private readonly IUiDispatcher _dispatcher;
    private readonly LauncherLog _log;
    private string? _lastLogged;

    public StatusViewModel(IUiDispatcher dispatcher, LauncherLog log)
    {
        _dispatcher = dispatcher;
        _log = log;
    }

    [ObservableProperty]
    public partial StatusKind Kind { get; private set; } = StatusKind.Info;

    /// <summary>0–100, clamped.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PercentText))]
    public partial int Percent { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PercentText))]
    public partial bool IsIndeterminate { get; private set; }

    /// <summary>"Abbrechen" button visible (the flows work out "before 70 % and not committed" themselves).</summary>
    [ObservableProperty]
    public partial bool CanCancel { get; private set; }

    /// <summary>Text as passed, with markers; for tests and log.</summary>
    [ObservableProperty]
    public partial string Message { get; private set; } = "";

    public ObservableCollection<StatusLine> Lines { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDetails))]
    public partial string? Details { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailsLinkText))]
    public partial bool DetailsOpen { get; private set; }

    public bool HasDetails => Details != null;

    public string DetailsLinkText => DetailsOpen ? Strings.Dialog_DetailsHide : Strings.Dialog_DetailsShow;

    public string PercentText => Percent > 0 && !IsIndeterminate ? $"{Percent} %" : "";

    /// <summary>Called by "Abbrechen"; set by the MainViewModel.</summary>
    public Action? CancelRequested { get; set; }

    [RelayCommand]
    private void Cancel() => CancelRequested?.Invoke();

    [RelayCommand]
    private void ToggleDetails() => DetailsOpen = !DetailsOpen;

    /// <param name="details">Technical (cause, paths): only under "Details anzeigen".</param>
    public void Set(StatusKind kind, int percent, string message,
                    bool indeterminate = false, bool cancellable = false, string? details = null)
    {
        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.Post(() => Set(kind, percent, message, indeterminate, cancellable, details));
            return;
        }

        Kind = kind;
        Percent = Math.Max(0, Math.Min(100, percent));
        IsIndeterminate = indeterminate;
        CanCancel = cancellable;
        Message = message ?? "";
        Lines.Clear();
        foreach (var line in Split(Message)) Lines.Add(line);
        SetDetails(details);
        LogStatus(kind, message, details);
    }

    /// <summary>Error in everyday language: what did not work, what one can do; the cause under details.</summary>
    public void ShowError(string what, Exception ex, string? extraDetails = null)
    {
        _log.Error(Strings.Log_Cause, ex);
        string? details = PlainError.Details(ex);
        if (!string.IsNullOrWhiteSpace(extraDetails))
            details = string.IsNullOrWhiteSpace(details) ? extraDetails : extraDetails + "\n" + details;
        Set(StatusKind.Error, 0, $"{what}\n{SubLines(PlainError.Advice(ex))}", details: details);
    }

    /// <summary>After "Abbrechen" during download or unpacking: nothing was changed.</summary>
    public void ShowCancelled(string what) =>
        Set(StatusKind.Info, 0, $"{what}\n{Sub}{Strings.Status_NothingChanged}");

    /// <summary>Every line as a dimmed sub-line.</summary>
    public static string SubLines(string message) =>
        string.Join("\n", message.Replace("\r\n", "\n").Split('\n').Select(l => Sub + l));

    /// <summary>Status text line by line: sub-lines dimmed, paths from the drive letter onward in monospace.</summary>
    public static IEnumerable<StatusLine> Split(string? message)
    {
        foreach (string line in (message ?? "").Replace("\r\n", "\n").Split('\n'))
        {
            if (line.Length > 0 && line[0] == Sub)
            {
                yield return new StatusLine(line[1..], null, true);
                continue;
            }
            Match m = PathStart.Match(line);
            yield return m.Success
                ? new StatusLine(line[..m.Index], line[m.Index..], false)
                : new StatusLine(line, null, false);
        }
    }

    /// <summary>Details: closed on new content, stay open as long as they are equal.</summary>
    private void SetDetails(string? details)
    {
        details = string.IsNullOrWhiteSpace(details) ? null : details.Trim();
        if (details == null)
        {
            Details = null;
            DetailsOpen = false;
            return;
        }
        if (Details == details) return;
        Details = details;
        DetailsOpen = false;
    }

    /// <summary>Every new message goes into the log once; while working only the first line (not every progress step).</summary>
    private void LogStatus(StatusKind kind, string? message, string? details)
    {
        string text = (message ?? "").Replace(Sub.ToString(), "");
        if (kind == StatusKind.Busy) text = text.Split('\n')[0];
        else text = text.Replace("\n", " · ");
        if (kind == StatusKind.Error)
            text = string.Format(Strings.Log_StatusError, text) + (string.IsNullOrWhiteSpace(details) ? "" : string.Format(Strings.Log_StatusErrorDetails, details));
        if (text == _lastLogged) return;
        _lastLogged = text;
        _log.Write(text);
    }
}

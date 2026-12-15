using AmongGooseInstaller.App.ViewModels;
using AmongGooseInstaller.Core.Data;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.App.Services;

/// <summary>
/// Unexpected errors.
/// Every command of the view models runs through <see cref="Guard"/>; whatever the flows do not catch themselves ends here
/// as a message instead of a crash. The message windows before the window exists (not loaded) are handled in the start.
/// </summary>
public sealed class CrashHandler(DialogService dialogs, BusyState busy, ReportService report, IDelay delay, LauncherLog log)
{
    private string? _lastErrorKey;
    private DateTime _lastErrorAt;
    private int _errorRepeats;

    private bool _crashShowing;
    private bool _crashFatal;
    private int _crashGeneration;

    /// <summary>For tests: time (UTC) of the debouncing.</summary>
    internal Func<DateTime> UtcNow { get; set; } = () => DateTime.UtcNow;

    /// <summary>Runs a command; an error that gets through is reported like an error in the UI.</summary>
    public async Task Guard(Func<Task> body)
    {
        try { await body(); }
        catch (Exception ex) { HandleUiException(ex); }
    }

    /// <summary>
    /// Error in the UI: report it, the launcher keeps running. The same error in quick succession (under 10 s)
    /// is logged in full only once, after that the first three repetitions and every hundredth.
    /// </summary>
    public void HandleUiException(Exception ex)
    {
        string key = ex.GetType().FullName + "|" + ex.Message + "|" + (ex.StackTrace ?? "").Split('\n')[0];
        DateTime now = UtcNow();
        if (key == _lastErrorKey && (now - _lastErrorAt).TotalSeconds < 10)
        {
            _errorRepeats++;
            if (_errorRepeats <= 3 || _errorRepeats % 100 == 0)
                log.Write(string.Format(Strings.Log_SameErrorAgain, _errorRepeats + 1, ex.GetType().Name));
        }
        else
        {
            _errorRepeats = 0;
            log.Error(Strings.Log_UnexpectedError, ex);
        }
        _lastErrorKey = key;
        _lastErrorAt = now;
        _ = ShowCrashAsync(ex, fatal: false);
    }

    /// <summary>Error outside the UI: log it and show "must be closed"; the program ends afterwards.</summary>
    public Task HandleFatalAsync(Exception? ex)
    {
        log.Error(Strings.Log_UnexpectedErrorFatal, ex ?? new InvalidOperationException("Unknown error"));
        return ShowCrashAsync(ex, fatal: true);
    }

    /// <summary>
    /// The fatal message. An error while it is open is only logged; a fatal error does however displace
    /// an open "keeps running" message, otherwise the launcher would end while it says the opposite.
    /// </summary>
    public async Task ShowCrashAsync(Exception? ex, bool fatal)
    {
        if (_crashShowing && (_crashFatal || !fatal)) return;
        int generation = ++_crashGeneration;
        _crashShowing = true;
        _crashFatal = fatal;
        try
        {
            if (dialogs.IsOpen) dialogs.Close(DialogService.Interrupted);
            var button = new ReportButtonViewModel(report, delay, Strings.Crash_CopyReport);
            await dialogs.ShowCrashAsync(ex, fatal, busy.IsBusy, button);
        }
        finally
        {
            if (generation == _crashGeneration) _crashShowing = false;
        }
    }
}

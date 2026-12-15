using AmongGooseInstaller.Core;
using AmongGooseInstaller.Core.Launcher;
using AmongGooseInstaller.Core.Platform;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.App.Services;

/// <summary>
/// "Problem melden": build the report and put it on the clipboard.
/// The clipboard can be briefly busy with another program: up to five attempts at 80 ms intervals.
/// </summary>
public sealed class ReportService(LauncherCore core, IClipboardService clipboard, IDelay delay, IScreenInfo? screen)
{
    public const int Attempts = 5;
    public static readonly TimeSpan RetryPause = TimeSpan.FromMilliseconds(80);

    /// <summary>Report; if building fails entirely, one line with the cleaned error.</summary>
    public string Build()
    {
        try { return new ProblemReport(core, screen).Build(); }
        catch (Exception ex) { return string.Format(Strings.Report_Incomplete, core.Log.Clean(ex.ToString())); }
    }

    /// <summary>true if the report is on the clipboard. The report is built in the background (reads files).</summary>
    public async Task<bool> CopyAsync()
    {
        string report = await Task.Run(Build);
        bool copied = false;
        for (int i = 0; i < Attempts && !copied; i++)
        {
            try
            {
                await clipboard.SetTextAsync(report);
                copied = true;
            }
            catch (Exception)
            {
                await delay.Delay(RetryPause);
            }
        }
        core.Log.Write(copied ? Strings.Log_ReportCopied : Strings.Log_ReportClipboardFailed);
        return copied;
    }
}

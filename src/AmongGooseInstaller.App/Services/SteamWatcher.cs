using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.App.Services;

/// <summary>State of the Steam chip at the top: green, amber, cyan blinking.</summary>
public enum SteamChipKind
{
    Ready,
    NotRunning,
    Starting,
}

/// <summary>What is checked every two seconds.</summary>
public sealed record SteamProbe(bool SteamInstalled, string? OriginalExe, bool SteamReady);

/// <summary>
/// Steam monitoring. Steam or
/// Among Us may have been installed or removed in the meantime; then <see cref="InstallationChanged"/> reports it.
/// The query (registry, files, processes) runs in the background.
/// </summary>
public sealed class SteamWatcher(LauncherContext ctx)
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);

    public bool SteamInstalled { get; private set; } = true;
    public string? OriginalExe { get; private set; }

    /// <summary>At game start Steam is waited for: the chip shows "Steam startet …" and stays so.</summary>
    public bool Starting { get; private set; }

    public SteamChipKind ChipKind { get; private set; } = SteamChipKind.NotRunning;
    public string ChipText { get; private set; } = "";

    /// <summary>Chip has changed (on the UI thread).</summary>
    public event Action? ChipChanged;

    /// <summary>Steam or the original came or went: refresh the list (not during work) and block/unblock installing.</summary>
    public event Action? InstallationChanged;

    /// <summary>After every tick.</summary>
    public event Action? Ticked;

    public SteamProbe Probe() => new(ctx.Core.Steam.IsSteamInstalled(), ctx.Core.Steam.TryFindOriginalExe(), ctx.Core.Steam.IsSteamReady());

    /// <summary>First state when the window loads, without an event.</summary>
    public void Initialize(SteamProbe probe)
    {
        SteamInstalled = probe.SteamInstalled;
        OriginalExe = probe.OriginalExe;
        ApplyChip(probe.SteamReady);
    }

    private int _probeRun;

    /// <summary>
    /// Check once and update the chip. Tick, game end and game start check
    /// independently of each other; if an older check arrives after a newer one, it is discarded (counter per query).
    /// </summary>
    public async Task RefreshAsync()
    {
        int run = ++_probeRun;
        var probe = await Task.Run(Probe);
        if (run != _probeRun) return;
        Apply(probe);
    }

    /// <summary>Take over the result of a check (on the UI thread).</summary>
    public void Apply(SteamProbe probe)
    {
        if (probe.SteamInstalled != SteamInstalled || !string.Equals(probe.OriginalExe, OriginalExe, StringComparison.OrdinalIgnoreCase))
        {
            SteamInstalled = probe.SteamInstalled;
            OriginalExe = probe.OriginalExe;
            InstallationChanged?.Invoke();
        }
        ApplyChip(probe.SteamReady);
    }

    public void SetStarting()
    {
        Starting = true;
        SetChip(SteamChipKind.Starting, Strings.Steam_Starting);
    }

    /// <summary>Waiting for Steam is over: the chip jumps back to the real state.</summary>
    public Task StopStartingAsync()
    {
        Starting = false;
        return RefreshAsync();
    }

    /// <summary>Tick every two seconds until the window is closed.</summary>
    public async Task RunAsync(CancellationToken cancel)
    {
        while (!cancel.IsCancellationRequested)
        {
            try { await ctx.Delay.Delay(Interval, cancel); }
            catch (OperationCanceledException) { return; }
            await ctx.Crash.Guard(async () =>
            {
                await RefreshAsync();
                Ticked?.Invoke();
            });
        }
    }

    private void ApplyChip(bool steamReady)
    {
        if (Starting) return;
        if (!SteamInstalled) SetChip(SteamChipKind.NotRunning, Strings.Steam_NotInstalled);
        else if (steamReady) SetChip(SteamChipKind.Ready, Strings.Steam_Running);
        else SetChip(SteamChipKind.NotRunning, Strings.Steam_NotStarted);
    }

    private void SetChip(SteamChipKind kind, string text)
    {
        if (kind == ChipKind && text == ChipText) return;
        ChipKind = kind;
        ChipText = text;
        ChipChanged?.Invoke();
    }
}

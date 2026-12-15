namespace AmongGooseInstaller.Core.Platform;

/// <summary>Rounded corners, border color, allow foreground (Windows: DWM and user32; Linux: nothing).</summary>
public interface IWindowEffects
{
    /// <summary>
    /// Rounded corners and border color (COLORREF 0x00BBGGRR) of the system. true if the system can do rounded corners; then
    /// the app draws no border of its own.
    /// </summary>
    bool TryRoundCorners(nint windowHandle, int borderColor);

    /// <summary>Allows any process to bring its window to the front (second start, ASFW_ANY).</summary>
    void AllowAnyForeground();
}

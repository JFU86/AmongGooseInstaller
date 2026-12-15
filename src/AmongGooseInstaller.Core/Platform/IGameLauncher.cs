namespace AmongGooseInstaller.Core.Platform;

/// <summary>Start the game of a copy, find a running game.</summary>
public interface IGameLauncher
{
    /// <summary>Is any Among Us running (original or mod)?</summary>
    bool IsGameRunning();

    /// <summary>
    /// Starts the game file directly in its own folder. <paramref name="onExited"/> is registered before the start so that
    /// a game that exits immediately is also noticed; it runs on a pool thread.
    /// </summary>
    void StartGame(string gameExe, Action onExited);
}

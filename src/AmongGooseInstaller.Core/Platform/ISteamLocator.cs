namespace AmongGooseInstaller.Core.Platform;

/// <summary>Where Steam is, whether it is running and signed in, and starting Steam.</summary>
public interface ISteamLocator
{
    /// <summary>Installation folder of Steam or null (Windows: HKLM\SOFTWARE\Valve\Steam, InstallPath).</summary>
    string? InstallPath { get; }

    /// <summary>Name of the program file in the Steam folder.</summary>
    string ExecutableName { get; }

    /// <summary>Steam is running and a user is signed in.</summary>
    bool IsReady();

    /// <summary>A Steam process is running (even without sign-in).</summary>
    bool IsProcessRunning();

    /// <summary>Starts Steam visibly without arguments; if Steam is running its window comes to the front.</summary>
    void Start(string executable, string workingDirectory);
}

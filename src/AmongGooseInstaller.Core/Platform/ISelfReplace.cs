namespace AmongGooseInstaller.Core.Platform;

/// <summary>Replace the running program file, delete itself, find and close other copies of the launcher.</summary>
public interface ISelfReplace
{
    /// <summary>Starts a program file without a shell (<c>UseShellExecute = false</c>).</summary>
    void Start(string executable, string arguments, string workingDirectory);

    /// <summary>Waits until the process has ended; true if it has ended or is not (or no longer) running.</summary>
    bool WaitForExit(int processId, TimeSpan timeout);

    /// <summary>Id of the own process.</summary>
    int CurrentProcessId { get; }

    /// <summary>Has the own file deleted after the process ends (Windows: cmd with ping and del).</summary>
    void DeleteSelfLater(string selfPath);

    /// <summary>Ids of other running processes from exactly this program file.</summary>
    IReadOnlyList<int> FindRunning(string executablePath);

    /// <summary>Asks the process to close its window and waits; false if it does not end in time.</summary>
    bool CloseAndWait(int processId, TimeSpan timeout);
}

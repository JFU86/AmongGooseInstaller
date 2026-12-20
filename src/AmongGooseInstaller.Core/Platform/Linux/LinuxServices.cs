using System.Diagnostics;
using System.Globalization;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.Core.Platform.Linux;

/// <summary>
/// Open folders and addresses with the default programs of the desktop. steam:// goes directly to Steam: through xdg-open
/// the start of the original was lost on Linux Mint without an error.
/// </summary>
public sealed class LinuxShell(string home) : IShell
{
    public void OpenFolder(string directory) => Open(directory);

    public void Open(string uriOrPath)
    {
        using var _ = Process.Start(StartInfo(home, uriOrPath));
    }

    internal static ProcessStartInfo StartInfo(string home, string uriOrPath) =>
        (uriOrPath.StartsWith("steam://", StringComparison.Ordinal) ? LinuxSteam.Command(home, uriOrPath) : null)
        ?? new ProcessStartInfo("xdg-open", [uriOrPath]);
}

/// <summary>No rounded corners from the system: the app draws its own border.</summary>
public sealed class LinuxWindowEffects : IWindowEffects
{
    public bool TryRoundCorners(nint windowHandle, int borderColor) => false;
    public void AllowAnyForeground() { }
}

/// <summary>Message window through zenity (Cinnamon, GNOME) or kdialog (KDE), otherwise on the console.</summary>
public sealed class LinuxNativeMessage : INativeMessage
{
    public void ShowError(string title, string text)
    {
        if (Run("zenity", "--error", "--no-markup", "--title", title, "--text", text)) return;
        if (Run("kdialog", "--title", title, "--error", text)) return;
        Console.Error.WriteLine($"{title}: {text}");
    }

    private static bool Run(string program, params string[] args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(program, args) { UseShellExecute = false });
            p?.WaitForExit();
            return p != null;
        }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }
}

public sealed class LinuxSystemInfo : ISystemInfo
{
    public string OperatingSystem
    {
        get
        {
            string release = "";
            try { release = File.ReadAllText("/etc/os-release"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return Describe(release, Environment.OSVersion.Version.ToString(3), Environment.Is64BitOperatingSystem);
        }
    }

    internal static string Describe(string osRelease, string kernel, bool is64Bit)
    {
        const string key = "PRETTY_NAME=";
        string? line = osRelease.Split('\n').FirstOrDefault(l => l.StartsWith(key, StringComparison.Ordinal));
        string name = line == null ? "Linux" : line[key.Length..].Trim().Trim('"');
        return $"{name} (Kernel {kernel})" + (is64Bit ? Strings.SystemInfo_Bit64 : Strings.SystemInfo_Bit32);
    }
}

/// <summary>Linux has no list of installed programs for single files; a text file in the data folder keeps the entry.</summary>
public sealed class LinuxAppRegistration(string dataDirectory) : IAppRegistration
{
    public string Location => Path.Combine(dataDirectory, "installed-launcher.txt");

    public bool IsRegistered => File.Exists(Location);

    public void Write(AppRegistrationEntry entry) => File.WriteAllLines(Location,
    [
        "DisplayName=" + entry.DisplayName,
        "DisplayVersion=" + entry.DisplayVersion,
        "Publisher=" + entry.Publisher,
        "InstallLocation=" + entry.InstallLocation,
        "UninstallString=" + entry.UninstallString,
        "InstallDate=" + entry.InstallDate,
        "EstimatedSize=" + entry.EstimatedSizeKb.ToString(CultureInfo.InvariantCulture),
    ]);

    public IReadOnlyDictionary<string, string>? Read() => !IsRegistered
        ? null
        : File.ReadLines(Location).Select(l => l.Split('=', 2)).Where(p => p.Length == 2).ToDictionary(p => p[0], p => p[1]);

    public void Delete() => File.Delete(Location);
}

public sealed class LinuxSelfReplace : ISelfReplace
{
    public int CurrentProcessId => Environment.ProcessId;

    public void Start(string executable, string arguments, string workingDirectory)
    {
        // A downloaded file is not executable yet
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(executable, File.GetUnixFileMode(executable) | UnixFileMode.UserExecute);
        using var _ = Process.Start(new ProcessStartInfo(executable, arguments)
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
        });
    }

    public bool WaitForExit(int processId, TimeSpan timeout)
    {
        try
        {
            using var p = Process.GetProcessById(processId);
            return p.WaitForExit(timeout);
        }
        catch (ArgumentException) { return true; }
    }

    /// <summary>Linux can delete a running program file.</summary>
    public void DeleteSelfLater(string selfPath) => File.Delete(selfPath);

    public IReadOnlyList<int> FindRunning(string executablePath) =>
        LinuxProcesses.WithExecutable(exe => exe == Path.GetFullPath(executablePath));

    /// <summary>There is no gentle way to close a foreign window, and a signal could interrupt a profile switch: the player closes it.</summary>
    public bool CloseAndWait(int processId, TimeSpan timeout) => WaitForExit(processId, TimeSpan.Zero);
}

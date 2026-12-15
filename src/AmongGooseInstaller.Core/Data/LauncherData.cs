using AmongGooseInstaller.Core.Platform;

namespace AmongGooseInstaller.Core.Data;

/// <summary>
/// Folder for the launcher's state (installed.json, profile.json):
/// %LOCALAPPDATA%\AmongUsModLauncher. Earlier the files lay next to the .exe - then the state was
/// lost as soon as someone moved the .exe or started another copy.
///
/// Migration: if a file is missing in the new folder and still lies next to the running .exe, it is
/// copied over once (the old one stays, in case someone goes back to an older launcher version).
/// migrated.txt remembers the migrated names, so that a file deleted on purpose later
/// (e.g. profile.json after "Profil reparieren") does not come back from the old location.
///
/// The folder is not created as a side effect of first access to a static class. Here
/// <c>Main</c> calls <see cref="Initialize"/> explicitly; <see cref="PathFor"/> also migrates
/// individually, in case a file is only needed later.
/// </summary>
public sealed class LauncherData(string directory, string exeDirectory)
{
    /// <summary>Files that older launchers put next to the .exe.</summary>
    public static IReadOnlyList<string> LegacyFiles { get; } =
        ["installed.json", "profile.json", "mod-location.txt", "mod-shortcut.txt", "setup-declined.txt"];

    public const string MarkerFile = "migrated.txt";

    private readonly Lock _gate = new();

    public LauncherData(IPlatformPaths paths)
        : this(paths.DataDirectory, Path.GetDirectoryName(paths.ExecutablePath) ?? AppContext.BaseDirectory)
    {
    }

    /// <summary>Data folder.</summary>
    public string Directory { get; } = directory;

    /// <summary>Folder of the running .exe from which old files are migrated.</summary>
    public string ExeDirectory { get; } = exeDirectory;

    /// <summary>Creates the data folder and migrates the known old files next to the .exe.</summary>
    public void Initialize()
    {
        foreach (string name in LegacyFiles) PathFor(name);
    }

    /// <summary>Path of a state file in the data folder; creates the folder and migrates the old file.</summary>
    public string PathFor(string fileName)
    {
        string path = Path.Combine(Directory, fileName);
        lock (_gate)
        {
            try
            {
                System.IO.Directory.CreateDirectory(Directory);
                if (!File.Exists(path)) MigrateFromExeFolder(fileName, path);
            }
            catch
            {
                // without a data folder the launcher keeps working without remembered state
            }
        }
        return path;
    }

    private void MigrateFromExeFolder(string fileName, string target)
    {
        string marker = Path.Combine(Directory, MarkerFile);
        if (File.Exists(marker) && File.ReadAllLines(marker).Any(l => l.Trim().Equals(fileName, StringComparison.OrdinalIgnoreCase)))
            return;

        string old = Path.Combine(ExeDirectory, fileName);
        if (!File.Exists(old)) return;

        File.Copy(old, target);
        File.AppendAllText(marker, fileName + Environment.NewLine);
    }
}

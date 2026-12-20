namespace AmongGooseInstaller.Core.Platform.Linux;

/// <summary>Running processes from /proc.</summary>
internal static class LinuxProcesses
{
    /// <summary>Ids of the processes whose program file matches (scripts count as their interpreter).</summary>
    public static List<int> WithExecutable(Func<string, bool> match) =>
        Find(dir => new FileInfo(Path.Combine(dir, "exe")).LinkTarget is { } exe && match(exe));

    /// <summary>Ids of the processes of which one start argument matches.</summary>
    public static List<int> WithArgument(Func<string, bool> match) =>
        Find(dir => File.ReadAllText(Path.Combine(dir, "cmdline")).Split('\0').Any(match));

    private static List<int> Find(Func<string, bool> match)
    {
        var ids = new List<int>();
        foreach (string dir in Directory.EnumerateDirectories("/proc"))
        {
            if (!int.TryParse(Path.GetFileName(dir), out int id) || id == Environment.ProcessId) continue;
            try { if (match(dir)) ids.Add(id); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* ended or of another user */ }
        }
        return ids;
    }
}

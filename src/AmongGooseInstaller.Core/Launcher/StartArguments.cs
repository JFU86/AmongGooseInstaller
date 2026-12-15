namespace AmongGooseInstaller.Core.Launcher;

/// <summary>
/// Evaluation of the start arguments. Arguments without the program path, the way <c>Main</c> gets them.
/// </summary>
public static class StartArguments
{
    public const string LaunchArgument = "--launch";

    /// <summary>
    /// <c>--restart &lt;pid&gt;</c>: the launcher started itself again after a language change. Like <c>--after-setup</c> it
    /// waits for the previous launcher to end, but says nothing about it.
    /// </summary>
    public const string RestartArgument = "--restart";

    /// <summary>Folder name after --launch (case-insensitive), otherwise null; a trailing --launch does not count.</summary>
    public static string? LaunchFolderFrom(IList<string> args)
    {
        for (int i = 0; i < args.Count - 1; i++)
            if (string.Equals(args[i], LaunchArgument, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        return null;
    }

    /// <summary>
    /// Value <paramref name="offset"/> places after the first <paramref name="name"/>; with offset 0 the argument
    /// itself (to check whether it occurs). null if the argument is missing or nothing follows it.
    /// </summary>
    public static string? ArgAfter(IList<string> args, string name, int offset = 1)
    {
        for (int i = 0; i < args.Count; i++)
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                return i + offset < args.Count ? args[i + offset] : null;
        return null;
    }

    /// <summary>Update mode: exactly "--apply-update" in first place (case counts) and at least three arguments.</summary>
    public static bool IsApplyUpdate(IList<string> args) =>
        args.Count >= 3 && args[0] == LauncherUpdate.ApplyArgument;

    /// <summary>Cleanup mode of the TEMP copy after uninstalling, rules as for update mode.</summary>
    public static bool IsCleanup(IList<string> args) =>
        args.Count >= 3 && args[0] == LauncherSetup.CleanupArgument;

    /// <summary>After setting up: "--after-setup" in first place, then wait 20 s for the previous launcher.</summary>
    public static bool IsAfterSetup(IList<string> args) =>
        args.Count > 0 && args[0] == LauncherSetup.AfterSetupArgument;

    /// <summary>After a language change: "--restart" in first place (case counts).</summary>
    public static bool IsRestart(IList<string> args) =>
        args.Count > 0 && args[0] == RestartArgument;
}

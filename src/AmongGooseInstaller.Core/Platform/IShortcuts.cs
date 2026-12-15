using AmongGooseInstaller.Core.Platform.Windows;

namespace AmongGooseInstaller.Core.Platform;

/// <summary>Content of a shortcut, the way earlier launcher versions write and read it.</summary>
public sealed record ShortcutInfo(
    string Target, string Arguments, string WorkingDirectory, string Description, string IconPath, int IconIndex)
{
    /// <summary>Compares paths by the rules of the system (Windows stores the target in the
    /// spelling of the file system, e.g. <c>C:\Windows</c> instead of <c>C:\WINDOWS</c>), everything else exactly.</summary>
    public bool SameAs(ShortcutInfo other, StringComparison pathComparison) =>
        string.Equals(Target, other.Target, pathComparison)
        && string.Equals(WorkingDirectory, other.WorkingDirectory, pathComparison)
        && string.Equals(IconPath, other.IconPath, pathComparison)
        && Arguments == other.Arguments
        && Description == other.Description
        && IconIndex == other.IconIndex;
}

/// <summary>Create, read, redirect and delete shortcuts (Windows: .lnk, Linux: .desktop later).</summary>
public interface IShortcuts
{
    void Create(string linkPath, ShortcutInfo info);
    ShortcutInfo Read(string linkPath);

    /// <summary>Redirects an existing shortcut. Arguments, description and icon stay;
    /// the working directory is set explicitly because changing the target can otherwise upset it.</summary>
    void Retarget(string linkPath, string newTarget, string workingDirectory);

    void Delete(string linkPath);
}

public static class Shortcuts
{
    public static IShortcuts CreateDefault() =>
        OperatingSystem.IsWindows()
            ? new WindowsShortcuts()
            : throw new PlatformNotSupportedException("The Linux side of the platform layer follows in part B (L1).");
}

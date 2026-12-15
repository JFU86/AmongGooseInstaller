namespace AmongGooseInstaller.Core.Platform;

/// <summary>Values of the entry under Windows → Apps, exactly the ten values earlier launcher versions wrote.</summary>
public sealed record AppRegistrationEntry(
    string DisplayName,
    string DisplayVersion,
    string Publisher,
    string DisplayIcon,
    string InstallLocation,
    string UninstallString,
    string InstallDate,
    int EstimatedSizeKb);

/// <summary>Write, check, read, delete the entry in "Apps" (Windows: registry, Linux: .desktop later).</summary>
public interface IAppRegistration
{
    /// <summary>Location of the entry for log and problem report, e.g. the registry key.</summary>
    string Location { get; }

    bool IsRegistered { get; }

    void Write(AppRegistrationEntry entry);

    /// <summary>All values of the entry as text (numbers decimal), null without an entry.</summary>
    IReadOnlyDictionary<string, string>? Read();

    void Delete();
}

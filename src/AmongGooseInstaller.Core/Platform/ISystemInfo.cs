namespace AmongGooseInstaller.Core.Platform;

/// <summary>Details about the system for the problem report.</summary>
public interface ISystemInfo
{
    /// <summary>e.g. "Windows 11 Pro 24H2 (Build 26100), 64 Bit".</summary>
    string OperatingSystem { get; }
}

/// <summary>Screen and scaling; supplied by the app (Avalonia), Core knows no window.</summary>
public interface IScreenInfo
{
    /// <summary>Main screen in device-independent units and the scaling (1 = 100 %).</summary>
    (double Width, double Height, double Scale) PrimaryScreen { get; }
}

using AmongGooseInstaller.Core.Platform.Windows;

namespace AmongGooseInstaller.Core.Platform;

public static class PlatformPaths
{
    /// <summary>Name of the environment variable for the test folder. Only takes effect in builds with LAUNCHER_TEST_ROOT.</summary>
    public const string TestRootVariable = "AMONGUSMODLAUNCHER_ROOT";

    /// <summary>Whether this build reads the test variable at all (Debug or -p:LauncherTestRoot=true).</summary>
    public static bool TestRootEnabled =>
#if LAUNCHER_TEST_ROOT
        true;
#else
        false;
#endif

    public static IPlatformPaths CreateDefault()
    {
        string? testRoot = null;
#if LAUNCHER_TEST_ROOT
        testRoot = Environment.GetEnvironmentVariable(TestRootVariable);
        if (string.IsNullOrWhiteSpace(testRoot)) testRoot = null;
#endif
        if (OperatingSystem.IsWindows()) return new WindowsPlatformPaths(testRoot);
        throw new PlatformNotSupportedException("The Linux side of the platform layer follows in part B (L1).");
    }
}

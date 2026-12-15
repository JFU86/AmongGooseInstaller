using AmongGooseInstaller.Core.Platform;
using AmongGooseInstaller.Core.Platform.Windows;

namespace AmongGooseInstaller.Tests;

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
[Collection(EnvironmentCollection.Name)]
public class PlatformPathsTests
{
    [Fact]
    public void Default_Data_Directory_Is_The_One_Of_Version_1()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        var paths = new WindowsPlatformPaths();

        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AmongUsModLauncher"),
            paths.DataDirectory);
        Assert.Equal(StringComparison.OrdinalIgnoreCase, paths.PathComparison);
    }

    [Fact]
    public void Test_Root_Redirects_Data_And_Temp()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var temp = new TempFolder();
        var paths = new WindowsPlatformPaths(temp.Path);

        Assert.Equal(Path.Combine(temp.Path, "Data"), paths.DataDirectory);
        Assert.Equal(Path.Combine(temp.Path, "Temp"), paths.TempDirectory);
        Assert.True(Directory.Exists(paths.TempDirectory));
    }

    [Fact]
    public void Create_Default_Follows_The_Test_Variable_In_Test_Builds()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        Assert.SkipUnless(PlatformPaths.TestRootEnabled, "Build without test folder redirect (Release)");
        using var temp = new TempFolder();
        var before = Environment.GetEnvironmentVariable(PlatformPaths.TestRootVariable);
        try
        {
            Environment.SetEnvironmentVariable(PlatformPaths.TestRootVariable, temp.Path);
            Assert.Equal(Path.Combine(temp.Path, "Data"), PlatformPaths.CreateDefault().DataDirectory);
        }
        finally
        {
            Environment.SetEnvironmentVariable(PlatformPaths.TestRootVariable, before);
        }
    }
}

/// <summary>Tests that set environment variables do not run in parallel with others.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class EnvironmentCollection
{
    public const string Name = "Umgebung";
}

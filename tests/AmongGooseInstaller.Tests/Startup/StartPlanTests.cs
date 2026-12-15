using AmongGooseInstaller.App.Services;
using AmongGooseInstaller.App.Startup;
using AmongGooseInstaller.Core.Launcher;

namespace AmongGooseInstaller.Tests.Startup;

/// <summary>Start arguments: order in Main as a pure function.</summary>
public class StartPlanTests
{
    [Fact]
    public void Apply_Update_Counts_Only_Exactly_At_The_Start_With_Three_Arguments()
    {
        var plan = StartPlan.Decide(["--apply-update", @"C:\Ziel\AmongUsModInstaller.exe", "1234"]);
        Assert.Equal(new StartPlan(StartMode.ApplyUpdate, @"C:\Ziel\AmongUsModInstaller.exe", "1234"), plan);
        // More arguments do not disturb (Length >= 3)
        Assert.Equal(StartMode.ApplyUpdate, StartPlan.Decide(["--apply-update", "x", "1", "mehr"]).Mode);

        // Too few arguments, different spelling or not in first place: normal start
        Assert.Equal(StartMode.Window, StartPlan.Decide(["--apply-update", "x"]).Mode);
        Assert.Equal(StartMode.Window, StartPlan.Decide(["--Apply-Update", "x", "1"]).Mode);
        Assert.Equal(StartMode.Window, StartPlan.Decide(["--launch", "--apply-update", "x", "1"]).Mode);
    }

    [Fact]
    public void Cleanup_Counts_Only_Exactly_At_The_Start_With_Three_Arguments()
    {
        Assert.Equal(new StartPlan(StartMode.Cleanup, @"C:\Programs\AmongUsModLauncher", "77"),
            StartPlan.Decide(["--cleanup-install", @"C:\Programs\AmongUsModLauncher", "77"]));
        Assert.Equal(StartMode.Window, StartPlan.Decide(["--cleanup-install", "x"]).Mode);
        Assert.Equal(StartMode.Window, StartPlan.Decide(["--CLEANUP-INSTALL", "x", "1"]).Mode);
        Assert.Equal(StartMode.Window, StartPlan.Decide(["a", "--cleanup-install", "x", "1"]).Mode);
    }

    [Fact]
    public void After_Setup_Waits_For_The_Mutex_Only_When_Exactly_First()
    {
        var plan = StartPlan.Decide(["--after-setup", @"C:\Downloads\AmongUsModInstaller.exe", "55"]);
        Assert.Equal(StartMode.Window, plan.Mode);
        Assert.True(plan.AfterSetup);
        Assert.Equal(20000, plan.MutexWaitMs);

        Assert.False(StartPlan.Decide(["--After-Setup", "x", "55"]).AfterSetup);
        Assert.False(StartPlan.Decide(["--launch", "TOR", "--after-setup", "x"]).AfterSetup);
        Assert.Equal(0, StartPlan.Decide([]).MutexWaitMs);

        // The window, in contrast, searches --after-setup everywhere and case-insensitively
        var facts = new StartupFacts(["x", "--AFTER-SETUP", "alt.exe", "55"], false, true, true, true, null, new Version(2, 0, 0), 0, true);
        Assert.Equal(new StartupDecision(StartupStep.AfterSetup, "alt.exe", "55"), StartupCoordinator.Decide(facts));
    }

    [Fact]
    public void Check_Sources_Is_Its_Own_Mode_Only_As_The_First_Argument_And_Reads_After_Upload()
    {
        Assert.Equal(new StartPlan(StartMode.CheckSources), StartPlan.Decide(["--check-sources"]));
        Assert.False(StartPlan.Decide(["--check-sources"]).AfterUpload);
        Assert.True(StartPlan.Decide(["--check-sources", "--after-upload"]).AfterUpload);
        Assert.False(StartPlan.Decide(["--check-sources", "--After-Upload"]).AfterUpload);

        Assert.Equal(StartMode.Window, StartPlan.Decide(["--launch", "--check-sources"]).Mode);
        Assert.Equal(StartMode.Window, StartPlan.Decide(["--Check-Sources"]).Mode);
        Assert.Equal(StartMode.Window, StartPlan.Decide(["--after-upload"]).Mode);
    }

    [Fact]
    public void Selftest_Is_Its_Own_Mode()
    {
        Assert.Equal(StartMode.SelfTest, StartPlan.Decide(["--selftest"]).Mode);
        Assert.Equal(StartMode.Window, StartPlan.Decide(["--launch", "--selftest"]).Mode);
    }

    [Fact]
    public void Uninstall_And_Launch_Are_Found_Anywhere_Ignoring_Case()
    {
        Assert.Equal(SingleInstance.UninstallCommand, SingleInstance.CommandFrom(["x", "--UNINSTALL"]));
        Assert.Equal(SingleInstance.UninstallCommand, SingleInstance.CommandFrom(["--Launch", "TOR", "--uninstall"]));
        Assert.Equal("launch:Among Us TOR", SingleInstance.CommandFrom(["egal", "--LAUNCH", "Among Us TOR"]));
        Assert.Null(SingleInstance.CommandFrom(["--launch"]));   // without a value it does not count
        Assert.Null(SingleInstance.CommandFrom([]));
        Assert.Equal(StartMode.Window, StartPlan.Decide(["--uninstall"]).Mode);

        var facts = new StartupFacts(["--launch", "x", "--Uninstall"], false, false, false, false, null, new Version(2, 0, 0), 0, true);
        Assert.Equal(StartupStep.Uninstall, StartupCoordinator.Decide(facts).Step);
    }

    [Fact]
    public void Without_Mutex_After_Setup_Claims_Later_A_Newer_File_Runs_Beside_Else_Hands_Over()
    {
        int asked = 0;
        bool Newer() { asked++; return true; }
        bool Older() { asked++; return false; }

        Assert.Equal(WithoutMutex.ClaimLater, StartPlan.Decide(["--after-setup", "x", "1"]).WhenMutexTaken(["--after-setup", "x", "1"], Newer));
        Assert.Equal(0, asked);

        var plain = StartPlan.Decide([]);
        Assert.Equal(WithoutMutex.RunBesideInstalled, plain.WhenMutexTaken([], Newer));
        Assert.Equal(WithoutMutex.HandOver, plain.WhenMutexTaken([], Older));
        Assert.Equal(2, asked);

        // With arguments (mod icon, apps) a newer file also hands over without looking
        string[] launch = ["--launch", "TOR"];
        Assert.Equal(WithoutMutex.HandOver, StartPlan.Decide(launch).WhenMutexTaken(launch, Newer));
        Assert.Equal(2, asked);
    }
}

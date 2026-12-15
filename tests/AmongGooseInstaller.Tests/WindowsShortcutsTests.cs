using AmongGooseInstaller.Core.Platform;
using AmongGooseInstaller.Core.Platform.Windows;

namespace AmongGooseInstaller.Tests;

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public class WindowsShortcutsTests
{
    private static readonly string Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    private static readonly string System32 = Environment.GetFolderPath(Environment.SpecialFolder.System);

    private static ShortcutInfo Sample => new(Path.Combine(Windows, "notepad.exe"), "--launch \"TOR 4.8.1\" Ä",
        Windows, "Among Us with Mod äöü", Path.Combine(System32, "shell32.dll"), 3);

    private static void AssertSame(ShortcutInfo expected, ShortcutInfo actual) =>
        Assert.True(actual.SameAs(expected, StringComparison.OrdinalIgnoreCase), $"erwartet {expected}, gelesen {actual}");

    [Fact]
    public void Same_As_Ignores_Case_Only_In_Paths()
    {
        Assert.True(Sample.SameAs(Sample with { Target = Sample.Target.ToUpperInvariant() }, StringComparison.OrdinalIgnoreCase));
        Assert.False(Sample.SameAs(Sample with { Description = Sample.Description.ToUpperInvariant() }, StringComparison.OrdinalIgnoreCase));
        Assert.False(Sample.SameAs(Sample with { Target = Sample.Target.ToUpperInvariant() }, StringComparison.Ordinal));
    }

    [Fact]
    public void Create_Then_Read_Gives_The_Same_Values()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var temp = new TempFolder();
        var link = Path.Combine(temp.Path, "a.lnk");
        var shortcuts = new WindowsShortcuts();

        shortcuts.Create(link, Sample);

        AssertSame(Sample, shortcuts.Read(link));
    }

    [Fact]
    public void Retarget_Keeps_Arguments_Description_Icon_And_Sets_Working_Directory()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var temp = new TempFolder();
        var link = Path.Combine(temp.Path, "a.lnk");
        var shortcuts = new WindowsShortcuts();
        shortcuts.Create(link, Sample);

        shortcuts.Retarget(link, Path.Combine(System32, "cmd.exe"), Windows);

        // Without an explicit working directory it would jump to System32 here
        AssertSame(Sample with { Target = Path.Combine(System32, "cmd.exe") }, shortcuts.Read(link));
    }

    [Fact]
    public async Task Works_From_Thread_Pool()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var temp = new TempFolder();
        var link = Path.Combine(temp.Path, "b.lnk");

        var read = await Task.Run(() =>
        {
            var shortcuts = new WindowsShortcuts();
            shortcuts.Create(link, Sample);
            return shortcuts.Read(link);
        }, TestContext.Current.CancellationToken);

        AssertSame(Sample, read);
    }

    [Fact]
    public void Delete_Removes_The_File_And_Ignores_Missing()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var temp = new TempFolder();
        var link = Path.Combine(temp.Path, "c.lnk");
        var shortcuts = new WindowsShortcuts();
        shortcuts.Create(link, Sample);

        shortcuts.Delete(link);
        shortcuts.Delete(link);

        Assert.False(File.Exists(link));
    }
}

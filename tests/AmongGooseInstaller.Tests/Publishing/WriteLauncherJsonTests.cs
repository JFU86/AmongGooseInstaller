using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using AmongGooseInstaller.Core.Launcher;
using AmongGooseInstaller.Tests.Core;

namespace AmongGooseInstaller.Tests.Publishing;

/// <summary>
/// <c>publishing\write-launcher-json.ps1</c> writes <c>launcher.json</c> so that a running
/// older launcher detects and verifies the update, never downgrades and takes no test EXE. Runs with Windows PowerShell like the target <c>WriteLauncherJson</c> in the
/// app project. The input is the built <c>AmongUsModInstaller.dll</c>: it carries the same version resource
/// (from <c>src\Directory.Build.props</c>) as the published EXE.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public class WriteLauncherJsonTests
{
    /// <summary>Root of the repo: above the output folder or, with <c>--artifacts-path</c> outside, above this source file.</summary>
    private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string source = "")
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Path.GetDirectoryName(source) ?? "" })
            for (var dir = start.Length == 0 ? null : new DirectoryInfo(start); dir != null; dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "publishing", "write-launcher-json.ps1"))) return dir.FullName;
        throw new InvalidOperationException("publishing\\write-launcher-json.ps1 not found");
    }

    private static string BuiltAppFile() => typeof(AmongGooseInstaller.App.Program).Assembly.Location;

    /// <summary>Version of the built file, three parts as in the script (from <c>src\Directory.Build.props</c>).</summary>
    private static string BuiltVersion()
    {
        var info = FileVersionInfo.GetVersionInfo(BuiltAppFile());
        return $"{info.FileMajorPart}.{info.FileMinorPart}.{info.FileBuildPart}";
    }

    /// <summary>
    /// Whether Windows PowerShell is there and runs scripts fully. If it is missing or the language is restricted
    /// (e.g. by a policy), the tests are skipped instead of failing.
    /// </summary>
    private static readonly Lazy<string?> SkipReason = new(() =>
    {
        if (!OperatingSystem.IsWindows()) return "Windows PowerShell gibt es nur unter Windows";
        try
        {
            var info = new ProcessStartInfo("powershell.exe")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            foreach (var arg in new[] { "-NoProfile", "-Command", "$ExecutionContext.SessionState.LanguageMode" })
                info.ArgumentList.Add(arg);
            using var p = Process.Start(info);
            if (p == null) return "powershell.exe cannot be started";
            string mode = p.StandardOutput.ReadToEnd().Trim();
            p.WaitForExit(30_000);
            return mode == "FullLanguage" ? null : $"Windows PowerShell runs in language mode \"{mode}\"";
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            return $"powershell.exe missing ({ex.Message})";
        }
    });

    private static void SkipWithoutPowerShell()
    {
        if (SkipReason.Value is { } reason) Assert.Skip(reason);
    }

    private static (int Code, string Output) Run(string exe, string? version, string outDir)
    {
        string script = Path.Combine(RepoRoot(), "publishing", "write-launcher-json.ps1");
        var info = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true,
        };
        foreach (var arg in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script, "-Exe", exe, "-Out", outDir })
            info.ArgumentList.Add(arg);
        if (version != null) { info.ArgumentList.Add("-Version"); info.ArgumentList.Add(version); }
        using var p = Process.Start(info)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        Assert.True(p.WaitForExit(60_000), "PowerShell hangs");
        return (p.ExitCode, stdout.Result + stderr.Result);
    }

    private static string Manifest(string version) =>
        "{\r\n" +
        $"  \"version\": \"{version}\",\r\n" +
        "  \"file\": \"AmongUsModInstaller.exe\",\r\n" +
        "  \"sha256\": \"alt\",\r\n" +
        "  \"notes\": \"alt\"\r\n" +
        "}\r\n";

    private static string Lower(byte[] hash) => Convert.ToHexString(hash).ToLowerInvariant();

    /// <summary>The Drive ID of the EXE as <c>publishing\drive-ids.txt</c> lists it.</summary>
    private static string ExeDriveId() =>
        System.Text.RegularExpressions.Regex.Match(File.ReadAllText(Path.Combine(RepoRoot(), "publishing", "drive-ids.txt")), @"(?m)^exe=(\S+)").Groups[1].Value;

    [Theory]
    [InlineData(null)]                                 // file missing
    [InlineData("mods=1KeAGxm6Aco8g2szSkxFTOmqEVOPbV1K7\r\n")]   // line exe= missing
    [InlineData("exe=kurz\r\n")]                       // ID unusable
    public async Task Aborts_Without_A_Usable_Exe_Id_And_Writes_Nothing(string? idsText)
    {
        SkipWithoutPowerShell();
        using var temp = new TempFolder();
        // The script in a separate publishing folder so that drive-ids.txt can be missing or different there
        string publishing = Path.Combine(temp.Path, "publishing");
        Directory.CreateDirectory(publishing);
        File.Copy(Path.Combine(RepoRoot(), "publishing", "write-launcher-json.ps1"), Path.Combine(publishing, "write-launcher-json.ps1"));
        if (idsText != null) File.WriteAllText(Path.Combine(publishing, "drive-ids.txt"), idsText);
        string exe = Path.Combine(temp.Path, "AmongUsModInstaller.exe");
        File.WriteAllText(exe, "x");
        string outDir = Path.Combine(temp.Path, "release");

        var info = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var arg in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", Path.Combine(publishing, "write-launcher-json.ps1"),
                                    "-Exe", exe, "-Out", outDir, "-Version", "2.0.0" })
            info.ArgumentList.Add(arg);
        using var p = Process.Start(info)!;
        var stdout = p.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var stderr = p.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        Assert.True(p.WaitForExit(60_000), "PowerShell hangs");

        Assert.NotEqual(0, p.ExitCode);
        Assert.Contains("drive-ids.txt", await stdout + await stderr, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(outDir, "launcher.json")));
    }

    [Fact]
    public void Writes_exe_and_json_in_the_format_1_3_0_reads()
    {
        SkipWithoutPowerShell();
        using var temp = new TempFolder();
        string input = Path.Combine(temp.Path, "publish", "AmongUsModInstaller.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(input)!);
        File.Copy(BuiltAppFile(), input);
        string outDir = Path.Combine(temp.Path, "release");
        string version = BuiltVersion();

        var (code, output) = Run(input, version, outDir);
        Assert.True(code == 0, output);

        // The .exe sits next to it under a fixed name, byte for byte the published one
        string copied = Path.Combine(outDir, "AmongUsModInstaller.exe");
        Assert.Equal(File.ReadAllBytes(input), File.ReadAllBytes(copied));

        // Exactly the format older launchers read: UTF-8 without BOM, CRLF, order version, file, sha256, notes, drive (new, older launchers ignore it); checksum in lowercase hex
        string hash = Lower(SHA256.HashData(File.ReadAllBytes(copied)));
        string expected = "{\r\n" +
                          $"  \"version\": \"{version}\",\r\n" +
                          "  \"file\": \"AmongUsModInstaller.exe\",\r\n" +
                          $"  \"sha256\": \"{hash}\",\r\n" +
                          "  \"notes\": \"\",\r\n" +
                          $"  \"drive\": \"{ExeDriveId()}\"\r\n" +
                          "}\r\n";
        byte[] bytes = File.ReadAllBytes(Path.Combine(outDir, "launcher.json"));
        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, "BOM");
        Assert.Equal(expected, Encoding.UTF8.GetString(bytes));

        // Reader like earlier launchers (same expression in Core): the new version is newer than the running launcher
        var update = new LauncherUpdate(new TestPaths(temp.Path), new FakeSelfReplace(), new Version(1, 3, 0));
        var manifest = update.Evaluate(Encoding.UTF8.GetString(bytes));
        Assert.NotNull(manifest);
        Assert.Equal(version, manifest.Version);
        Assert.Equal("AmongUsModInstaller.exe", manifest.File);
        Assert.Equal("", manifest.Notes);
        Assert.Equal(ExeDriveId(), manifest.Drive);   // older launchers do not know the field and read the rest unchanged
        // Check like earlier launchers: checksum of the file against sha256.Trim(), case-insensitive
        Assert.Equal(LauncherUpdate.Sha256Of(copied), manifest.Sha256!.Trim(), StringComparer.OrdinalIgnoreCase);
        // An equally old or newer version sees no update
        Assert.Null(new LauncherUpdate(new TestPaths(temp.Path), new FakeSelfReplace(), Version.Parse(version))
            .Evaluate(Encoding.UTF8.GetString(bytes)));
    }

    [Theory]
    [InlineData("exe=1234567890abc\r\n", false)]                           // before the first upload: only the file
    [InlineData("exe=1234567890abc\r\nlinux=linux-id-12345\r\n", true)]
    public void Linux_Gets_Its_Own_File_Json_And_Id(string ids, bool withJson)
    {
        SkipWithoutPowerShell();
        using var temp = new TempFolder();
        string publishing = Path.Combine(temp.Path, "publishing");
        Directory.CreateDirectory(publishing);
        string script = Path.Combine(publishing, "write-launcher-json.ps1");
        File.Copy(Path.Combine(RepoRoot(), "publishing", "write-launcher-json.ps1"), script);
        File.WriteAllText(Path.Combine(publishing, "drive-ids.txt"), ids);
        string input = Path.Combine(temp.Path, "AmongUsModInstaller");
        File.WriteAllText(input, "linux file");   // no version resource
        string outDir = Path.Combine(temp.Path, "release");

        var info = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true };
        foreach (var arg in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script, "-Exe", input, "-Out", outDir, "-Version", "2.1.0", "-Linux" })
            info.ArgumentList.Add(arg);
        using var p = Process.Start(info)!;
        Assert.True(p.WaitForExit(60_000), "PowerShell hangs");

        Assert.Equal(0, p.ExitCode);
        Assert.Equal("linux file", File.ReadAllText(Path.Combine(outDir, "AmongUsModInstaller")));
        Assert.False(File.Exists(Path.Combine(outDir, "launcher.json")));
        string json = Path.Combine(outDir, "launcher-linux.json");
        Assert.Equal(withJson, File.Exists(json));
        if (!withJson) return;
        var manifest = LauncherUpdate.Parse(File.ReadAllText(json));
        Assert.Equal("2.1.0", manifest.Version);
        Assert.Equal("AmongUsModInstaller", manifest.File);
        Assert.Equal("linux-id-12345", manifest.Drive);
        Assert.Equal(LauncherUpdate.Sha256Of(input), manifest.Sha256);
    }

    [Fact]
    public void Version_comes_from_the_version_resource()
    {
        SkipWithoutPowerShell();
        using var temp = new TempFolder();
        string outDir = Path.Combine(temp.Path, "release");

        var (code, output) = Run(BuiltAppFile(), null, outDir);
        Assert.True(code == 0, output);

        Assert.Contains($"\"version\": \"{BuiltVersion()}\",", File.ReadAllText(Path.Combine(outDir, "launcher.json")));
    }

    [Fact]
    public void Higher_version_in_the_target_stops_without_writing_same_or_lower_is_replaced()
    {
        SkipWithoutPowerShell();
        using var temp = new TempFolder();
        string outDir = Path.Combine(temp.Path, "release");
        Directory.CreateDirectory(outDir);
        string json = Path.Combine(outDir, "launcher.json");
        string exe = Path.Combine(outDir, "AmongUsModInstaller.exe");
        var built = Version.Parse(BuiltVersion());

        // Higher (like release\ with 2.0.0): abort, nothing changed
        string higher = new Version(built.Major, built.Minor, built.Build + 1).ToString(3);
        File.WriteAllText(json, Manifest(higher));
        File.WriteAllText(exe, "alte exe");
        var (code, output) = Run(BuiltAppFile(), null, outDir);
        Assert.NotEqual(0, code);
        Assert.Contains("does not downgrade", output);
        Assert.Equal(Manifest(higher), File.ReadAllText(json));
        Assert.Equal("alte exe", File.ReadAllText(exe));

        // Equal (e.g. a rebuild of the same version, as long as release\ contains it): is replaced
        File.WriteAllText(json, Manifest(built.ToString(3)));
        (code, output) = Run(BuiltAppFile(), null, outDir);
        Assert.True(code == 0, output);
        Assert.Equal(File.ReadAllBytes(BuiltAppFile()), File.ReadAllBytes(exe));

        // Lower (older version → new version): is replaced
        File.WriteAllText(json, Manifest("1.3.0"));
        (code, output) = Run(BuiltAppFile(), null, outDir);
        Assert.True(code == 0, output);
        Assert.Contains($"\"version\": \"{built.ToString(3)}\",", File.ReadAllText(json));
    }

    [Fact]
    public void Test_root_exe_stops_without_writing()
    {
        SkipWithoutPowerShell();
        using var temp = new TempFolder();
        string outDir = Path.Combine(temp.Path, "release");

        // Valid version resource, but the name of the test variable as UTF-16 in the content, as in a test EXE
        string testExe = Path.Combine(temp.Path, "testroot", "AmongUsModInstaller.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(testExe)!);
        File.WriteAllBytes(testExe, [.. File.ReadAllBytes(BuiltAppFile()), .. Encoding.Unicode.GetBytes("AMONGUSMODLAUNCHER_ROOT")]);

        var (code, output) = Run(testExe, null, outDir);
        Assert.NotEqual(0, code);
        Assert.Contains("test EXE", output);
        Assert.False(File.Exists(Path.Combine(outDir, "launcher.json")));
        Assert.False(File.Exists(Path.Combine(outDir, "AmongUsModInstaller.exe")));
    }

    [Fact]
    public void Revision_above_zero_stops_without_writing()
    {
        SkipWithoutPowerShell();
        using var temp = new TempFolder();
        string outDir = Path.Combine(temp.Path, "release");

        // Copy of the built file, in the text "FileVersion" of the version resource the fourth part 0 → 1 (same
        // length, the file stays readable); the script reads exactly this text (FileVersionInfo.FileVersion)
        string fileVersion = FileVersionInfo.GetVersionInfo(BuiltAppFile()).FileVersion!;
        Assert.EndsWith(".0", fileVersion);
        string patchedVersion = fileVersion[..^1] + "1";
        byte[] bytes = File.ReadAllBytes(BuiltAppFile());
        int key = IndexOf(bytes, Encoding.Unicode.GetBytes("FileVersion\0"), 0);
        Assert.True(key >= 0, "Key FileVersion not found");
        byte[] oldValue = Encoding.Unicode.GetBytes(fileVersion + "\0");
        int value = IndexOf(bytes, oldValue, key);
        Assert.True(value >= 0 && value - key < 64, "Value of FileVersion not directly after the key");
        Encoding.Unicode.GetBytes(patchedVersion).CopyTo(bytes, value);
        string revisionExe = Path.Combine(temp.Path, "revision", "AmongUsModInstaller.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(revisionExe)!);
        File.WriteAllBytes(revisionExe, bytes);
        Assert.Equal(patchedVersion, FileVersionInfo.GetVersionInfo(revisionExe).FileVersion);

        var (code, output) = Run(revisionExe, null, outDir);
        Assert.NotEqual(0, code);
        Assert.Contains("fourth part", output);
        Assert.False(File.Exists(Path.Combine(outDir, "launcher.json")));
        Assert.False(File.Exists(Path.Combine(outDir, "AmongUsModInstaller.exe")));
    }

    private static int IndexOf(byte[] haystack, byte[] needle, int start)
    {
        int found = haystack.AsSpan(start).IndexOf(needle);
        return found < 0 ? -1 : start + found;
    }

    [Fact]
    public void Wrong_expected_version_or_missing_resource_stops_without_writing()
    {
        SkipWithoutPowerShell();
        using var temp = new TempFolder();
        string outDir = Path.Combine(temp.Path, "release");

        var (code, _) = Run(BuiltAppFile(), "9.9.9", outDir);
        Assert.NotEqual(0, code);
        Assert.False(File.Exists(Path.Combine(outDir, "launcher.json")));

        string plain = Path.Combine(temp.Path, "ohne-version.exe");
        File.WriteAllText(plain, "no version resource");
        (code, _) = Run(plain, null, outDir);
        Assert.NotEqual(0, code);
        Assert.False(File.Exists(Path.Combine(outDir, "launcher.json")));
    }
}

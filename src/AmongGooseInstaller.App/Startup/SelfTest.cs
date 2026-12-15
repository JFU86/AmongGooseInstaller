using System.Diagnostics;
using System.Text;
using AmongGooseInstaller.App.Services;
using AmongGooseInstaller.App.Styles;
using AmongGooseInstaller.App.ViewModels;
using AmongGooseInstaller.Core;
using AmongGooseInstaller.Core.Platform;
using AmongGooseInstaller.Core.Text;
using Avalonia;
using Microsoft.Win32;

namespace AmongGooseInstaller.App.Startup;

/// <summary>
/// Hidden argument <c>--selftest</c>: checks in the published EXE what tests with JIT do not
/// show (COM, trimming, native libraries). Result in the exit code (0 = all good) and in
/// <c>&lt;TEMP&gt;\AmongUsModLauncher-selftest.log</c>. Grows with every stage.
/// </summary>
internal static class SelfTest
{
    public const string Argument = "--selftest";

    public static int Run(IPlatformPaths paths, NativeStartup.Result native, Func<AppBuilder> buildApp)
    {
        var log = new StringBuilder();
        var failed = 0;
        void Check(string name, Func<string> action)
        {
            var watch = Stopwatch.StartNew();
            try
            {
                var result = action();
                log.AppendLine($"OK     {name} ({watch.ElapsedMilliseconds} ms): {result}");
            }
            catch (Exception ex)
            {
                failed++;
                log.AppendLine(string.Format("{0} {1}: {2}: {3}", Strings.Check_Error, name, ex.GetType().Name, ex.Message));
            }
        }

        log.AppendLine(string.Format(Strings.SelfTest_Header, DateTime.UtcNow, typeof(SelfTest).Assembly.GetName().Version));
        log.AppendLine(string.Format(Strings.SelfTest_DataFolder, paths.DataDirectory));

        Check(Strings.SelfTest_Name_Native, () => CheckNative(native, paths.PathComparison));

        Check(Strings.SelfTest_Name_Zip, () => CoreChecks.Zip(paths.TempDirectory));
        Check(Strings.SelfTest_Name_Numbers, CoreChecks.Numbers);
        Check(Strings.SelfTest_Name_Languages, CoreChecks.Language);
        Check(Strings.SelfTest_Name_Download, () => CoreChecks.Download(paths.TempDirectory));

        if (OperatingSystem.IsWindows())
        {
            Check(Strings.SelfTest_Name_Icon, CoreChecks.Icon);
            Check(Strings.SelfTest_Name_Registration, () => CoreChecks.Registration(paths));
            Check(Strings.SelfTest_Name_Shortcut, () => CheckShortcut(paths));
            Check(Strings.SelfTest_Name_Registry, () =>
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall");
                return key is null ? throw new InvalidOperationException("Uninstall key missing") : string.Format(Strings.SelfTest_Registry_Result, key.SubKeyCount);
            });
        }

        Check(Strings.SelfTest_Name_ViewModels, () => CheckViewModels(paths));
        Check(Strings.SelfTest_Name_VersionResource, CheckVersionResource);
        Check(Strings.SelfTest_Name_StartArgs, CheckStartPlan);

        // Styles after loading App.axaml, before the main window, on the UI thread (Styles\StyleSelfCheck.cs)
        string? styles = null;
        Exception? stylesError = null;
        Check(Strings.SelfTest_Name_Window, () =>
        {
            App.SelfTestWindow = true;
            var code = buildApp()
                .AfterSetup(_ =>
                {
                    try { styles = StyleSelfCheck.Run(); }
                    catch (Exception ex) { stylesError = ex; }
                })
                .StartWithClassicDesktopLifetime([]);
            return code switch
            {
                0 => Strings.SelfTest_Window_Result,
                App.SelfTestTimeoutCode => throw new TimeoutException($"Window did not open within {App.SelfTestTimeout.TotalSeconds:F0} s"),
                _ => throw new InvalidOperationException($"Exit code {code}"),
            };
        });
        // Read after Opened through the same access (UnsafeAccessor), not just "setting worked"
        Check(Strings.SelfTest_Name_FrameRate, () => App.SelfTestRenderFps switch
        {
            Platform.RenderRate.FramesPerSecond =>
                string.Format(Strings.SelfTest_FrameRate_Result, Platform.RenderRate.FramesPerSecond, App.SelfTestInitialFps),
            null => throw new InvalidOperationException("Frame rate not readable: private Avalonia API not found or window not opened"),
            { } other => throw new InvalidOperationException($"{other} frames/s after opening instead of {Platform.RenderRate.FramesPerSecond}"),
        });
        Check(Strings.SelfTest_Name_Styles, () => stylesError is not null
            ? throw new InvalidOperationException(stylesError.Message, stylesError)
            : styles ?? throw new InvalidOperationException("did not run"));

        log.AppendLine(failed == 0 ? Strings.Check_ResultOk : string.Format(Strings.SelfTest_Result_Failed, failed));
        try
        {
            File.WriteAllText(Path.Combine(paths.TempDirectory, "AmongUsModLauncher-selftest.log"), log.ToString());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 2;
        }
        return failed == 0 ? 0 : 1;
    }

    /// <summary>
    /// Assemble the flows without a window (CommunityToolkit commands and properties after trimming), answer a
    /// dialog with Esc, compute start decision and install path. No Steam, no network, no files.
    /// </summary>
    private static string CheckViewModels(IPlatformPaths paths)
    {
        var core = new LauncherCore(PlatformServices.CreateDefault(paths));
        var main = AppServices.CreateMain(core, AppServices.Headless(), []);
        int changes = 0;
        main.Status.PropertyChanged += (_, _) => changes++;
        main.Status.Set(StatusKind.Busy, 40, "Self-test …", cancellable: true);
        if (main.Status.PercentText != "40 %" || changes == 0) throw new InvalidOperationException($"Status {main.Status.PercentText}, {changes} notifications");

        var answer = main.Dialogs.ShowAsync(new DialogRequest { Title = "Self-test", Badge = DialogIcon.Check, PrimaryText = "OK" });
        if (!main.IsOverlayOpen || !main.HandleEscape() || !answer.IsCompleted || answer.Result != 0)
            throw new InvalidOperationException("Dialog could not be closed with Esc");

        main.SelectedTab = MainTab.Install;
        if (!main.Install.IsActive || !main.RequestClose()) throw new InvalidOperationException("Tab or close is wrong");

        var step = StartupCoordinator.Decide(new StartupFacts([], false, false, false, false, null, new Version(2, 0, 0), 0, true)).Step;
        if (step != StartupStep.Welcome) throw new InvalidOperationException($"Start decision {step}");
        return string.Format(Strings.SelfTest_ViewModels_Result, step);
    }

    /// <summary>
    /// The EXE carries a Win32 version resource; <c>LauncherSetup.InstalledVersion</c> reads it via
    /// <see cref="FileVersionInfo"/>. Without it the dialog for updating the set-up copy would never appear.
    /// </summary>
    private static string CheckVersionResource()
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Path of the EXE unknown");
        var info = FileVersionInfo.GetVersionInfo(exe);
        if (!Version.TryParse(info.FileVersion, out var file)) throw new InvalidOperationException($"FileVersion „{info.FileVersion}“ in {exe}");
        var own = typeof(SelfTest).Assembly.GetName().Version ?? new Version(0, 0, 0);
        if (file.Major != own.Major || file.Minor != own.Minor || Math.Max(0, file.Build) != Math.Max(0, own.Build))
            throw new InvalidOperationException($"FileVersion {file}, Assembly {own}");
        return $"FileVersion {info.FileVersion}, ProductVersion {info.ProductVersion}";
    }

    /// <summary>Order in Main after trimming (pure function, no processes).</summary>
    private static string CheckStartPlan()
    {
        var update = StartPlan.Decide(["--apply-update", "C:\\x.exe", "1"]);
        var cleanup = StartPlan.Decide(["--cleanup-install", "C:\\d", "1"]);
        var setup = StartPlan.Decide(["--after-setup", "C:\\a.exe", "1"]);
        var upper = StartPlan.Decide(["--APPLY-UPDATE", "C:\\x.exe", "1"]);
        if (update.Mode != StartMode.ApplyUpdate || cleanup.Mode != StartMode.Cleanup || !setup.AfterSetup
            || setup.MutexWaitMs != StartPlan.AfterSetupMutexWaitMs || upper.Mode != StartMode.Window)
            throw new InvalidOperationException($"{update}, {cleanup}, {setup}, {upper}");
        return Strings.SelfTest_StartPlan_Result;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static string CheckShortcut(IPlatformPaths paths)
    {
        var shortcuts = Shortcuts.CreateDefault();
        var link = Path.Combine(paths.TempDirectory, $"AmongUsModLauncher-selftest-{Environment.ProcessId}.lnk");
        var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        try
        {
            var written = new ShortcutInfo(Path.Combine(windows, "notepad.exe"), "--launch \"Mod Ä\"", windows,
                "Self-test äöü", Path.Combine(system, "shell32.dll"), 3);
            shortcuts.Create(link, written);
            var read = shortcuts.Read(link);
            if (!read.SameAs(written, paths.PathComparison)) throw new InvalidOperationException($"read {read}, written {written}");

            shortcuts.Retarget(link, Path.Combine(system, "cmd.exe"), windows);
            var moved = shortcuts.Read(link);
            if (!moved.SameAs(written with { Target = Path.Combine(system, "cmd.exe") }, paths.PathComparison))
                throw new InvalidOperationException($"after retargeting {moved}");
            return Strings.SelfTest_Shortcut_Result;
        }
        finally
        {
            // An error during cleanup must not hide the actual finding
            try { shortcuts.Delete(link); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static string CheckNative(NativeStartup.Result native, StringComparison pathComparison)
    {
        var bundle = NativeStartup.Bundle;
        if (bundle.IsEmpty)
        {
            // In a published EXE (with RuntimeIdentifier) something must be embedded
            return NativeBundleInfo.RuntimeIdentifier.Length == 0
                ? Strings.SelfTest_Native_None
                : throw new InvalidOperationException($"nothing embedded although built for {NativeBundleInfo.RuntimeIdentifier}");
        }

        // The loaded modules must come from the unpacked folder, not from anywhere else
        var modules = Process.GetCurrentProcess().Modules.Cast<ProcessModule>().ToList();
        foreach (var file in bundle.Files)
        {
            var module = modules.FirstOrDefault(m => string.Equals(m.ModuleName, file.Name, StringComparison.OrdinalIgnoreCase))
                         ?? throw new InvalidOperationException($"{file.Name} is not loaded");
            if (!string.Equals(Path.GetDirectoryName(module.FileName), native.Directory, pathComparison))
                throw new InvalidOperationException($"{file.Name} comes from {module.FileName}");
        }
        return string.Format(native.Extracted ? Strings.SelfTest_Native_Extracted : Strings.SelfTest_Native_Present,
                             bundle.Files.Count, native.Directory,
                             native.Elapsed.TotalMilliseconds.ToString("F0"), native.LockWait.TotalMilliseconds.ToString("F0"));
    }
}

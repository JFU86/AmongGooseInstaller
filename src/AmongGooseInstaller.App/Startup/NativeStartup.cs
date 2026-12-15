using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using AmongGooseInstaller.Core.Data;
using AmongGooseInstaller.Core.Platform;
using AmongGooseInstaller.Core.Startup;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.App.Startup;

/// <summary>Connects the NativeLoader with the libraries embedded in this EXE (NativeBundle.targets).</summary>
internal static class NativeStartup
{
    public static NativeBundle Bundle { get; } = new(
        NativeBundleInfo.FolderName,
        NativeBundleInfo.Files,
        name => Assembly.GetExecutingAssembly().GetManifestResourceStream("native/" + name)
                ?? throw new InvalidDataException($"Embedded file {name} is missing."));

    /// <summary>Result for self-test and log. <c>Failures</c>: folders that failed before the used one.</summary>
    public sealed record Result(string Directory, bool Extracted, TimeSpan LockWait, TimeSpan Elapsed, IReadOnlyList<string> Failures);

    /// <summary>Unpacks and loads; first in the data folder, on errors in TEMP. <c>Directory</c> is "" without embedding.</summary>
    public static Result Load(IPlatformPaths paths)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var loader = new NativeLoader(Bundle, path => NativeLibrary.Load(path));
        var dir = loader.Prepare([paths.DataDirectory, Path.Combine(paths.TempDirectory, "AmongUsModLauncher")]);
        return new Result(dir, loader.LastExtracted, loader.LastLockWait, watch.Elapsed, loader.LastFailures);
    }

    /// <summary>
    /// Writes the result into the log (only possible after <c>LauncherData.Initialize</c>): folder, load and wait time
    /// and, if the data folder did not work, the fallback to TEMP with the reason.
    /// </summary>
    public static void Log(LauncherLog log, Result native)
    {
        if (native.Directory.Length == 0) return;   // nothing embedded (build without RuntimeIdentifier)
        log.Write(string.Format(native.Extracted ? Strings.Log_Native_Extracted : Strings.Log_Native_Present, native.Directory,
                                native.Elapsed.TotalMilliseconds.ToString("F0", CultureInfo.InvariantCulture),
                                native.LockWait.TotalMilliseconds.ToString("F0", CultureInfo.InvariantCulture)));
        foreach (var failure in native.Failures)
            log.Write(string.Format(Strings.Log_Native_Fallback, failure));
    }
}

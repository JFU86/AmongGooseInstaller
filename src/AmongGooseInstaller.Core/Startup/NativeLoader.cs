using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace AmongGooseInstaller.Core.Startup;

/// <summary>
/// Unpacks the embedded native libraries to <c>&lt;root&gt;\native\&lt;checksum&gt;\</c> and loads them by
/// full path. Everything happens under a lock file: check, unpack, load and
/// clean up. This way no second start (not even another version) deletes a folder before its files are loaded.
/// </summary>
public sealed partial class NativeLoader
{
    public const string NativeFolder = "native";
    private const string LockFile = ".lock";
    private const int MaxAlternatives = 5;

    private readonly NativeBundle _bundle;
    private readonly Action<string> _load;
    private readonly TimeSpan _lockTimeout;
    private readonly Action? _afterWriteForTests;

    /// <param name="load">Loads a library by full path (in the program <c>NativeLibrary.Load</c>).</param>
    /// <param name="afterWriteForTests">Tests only: runs after writing, before renaming, to force an
    /// overlap of two starts.</param>
    public NativeLoader(NativeBundle bundle, Action<string> load, TimeSpan? lockTimeout = null, Action? afterWriteForTests = null)
    {
        _bundle = bundle;
        _load = load;
        // Longer than the retry when renaming (up to 19.5 s), so that a second start does not give up before
        _lockTimeout = lockTimeout ?? TimeSpan.FromSeconds(25);
        _afterWriteForTests = afterWriteForTests;
    }

    /// <summary>How long the last call waited at the lock (for self-test and log).</summary>
    public TimeSpan LastLockWait { get; private set; }

    /// <summary>Whether the last call had to unpack or found a finished folder.</summary>
    public bool LastExtracted { get; private set; }

    /// <summary>Failed roots of the last <see cref="Prepare(IEnumerable{string})"/> with reason (for the log).</summary>
    public IReadOnlyList<string> LastFailures { get; private set; } = [];

    /// <summary>
    /// Tries the roots in turn (data folder, then TEMP) and returns the folder it was loaded from.
    /// If all fail, the last exception is thrown; the caller reports it through <c>INativeMessage</c>.
    /// </summary>
    public string Prepare(IEnumerable<string> roots)
    {
        LastFailures = [];
        if (_bundle.IsEmpty) return "";
        Exception? last = null;
        var failures = new List<string>();
        foreach (var root in roots)
        {
            try
            {
                var dir = Prepare(root);
                LastFailures = failures;
                return dir;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException or InvalidDataException)
            {
                last = ex;
                failures.Add($"{root}: {ex.GetType().Name}: {ex.Message}");
            }
        }
        LastFailures = failures;
        throw last ?? new IOException("No folder was given for the native libraries.");
    }

    /// <summary>Unpacks and loads under <paramref name="root"/>\native.</summary>
    public string Prepare(string root)
    {
        if (_bundle.IsEmpty) return "";
        var nativeRoot = Path.Combine(root, NativeFolder);
        Directory.CreateDirectory(nativeRoot);

        using var gate = AcquireLock(Path.Combine(nativeRoot, LockFile));
        LastExtracted = false;
        var dir = FindOrExtract(nativeRoot, damaged: null);
        try
        {
            LoadAll(dir);
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        {
            // An existing folder is otherwise only recognized by its size. If it does not load, recompute the checksums:
            // damaged -> unpack again; intact -> real load error, which the caller reports.
            if (MatchesChecksums(dir)) throw new NativeLoadException(ex);
            dir = FindOrExtract(nativeRoot, damaged: dir);
            try
            {
                LoadAll(dir);
            }
            catch (Exception again) when (again is DllNotFoundException or BadImageFormatException)
            {
                throw new NativeLoadException(again);
            }
        }
        // Cleanup is a side matter: an error there must never abort the start, the DLLs are already loaded
        try
        {
            CleanUp(nativeRoot, keep: dir);
        }
        catch (Exception)
        {
        }
        return dir;
    }

    private void LoadAll(string dir)
    {
        foreach (var file in _bundle.Files) _load(Path.Combine(dir, file.Name));
    }

    private bool MatchesChecksums(string dir) => _bundle.Files.All(f =>
    {
        var path = Path.Combine(dir, f.Name);
        if (!File.Exists(path)) return false;
        using var stream = File.OpenRead(path);
        return string.Equals(Convert.ToHexString(SHA256.HashData(stream)), f.Sha256, StringComparison.OrdinalIgnoreCase);
    });

    private FileStream AcquireLock(string path)
    {
        var watch = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                LastLockWait = watch.Elapsed;
                return stream;
            }
            catch (IOException) when (watch.Elapsed < _lockTimeout)
            {
                Thread.Sleep(50);
            }
            catch (IOException ex)
            {
                throw new TimeoutException("The lock for the native libraries was not released.", ex);
            }
        }
    }

    /// <param name="damaged">A folder that looks complete but does not load: is not chosen again.</param>
    private string FindOrExtract(string nativeRoot, string? damaged)
    {
        for (int i = 0; i <= MaxAlternatives; i++)
        {
            var dir = Path.Combine(nativeRoot, i == 0 ? _bundle.FolderName : $"{_bundle.FolderName}-{i}");
            var isDamaged = string.Equals(dir, damaged, StringComparison.OrdinalIgnoreCase);
            // After a load error only adopt folders with correct checksums, otherwise go on to the next name
            if (!isDamaged && IsComplete(dir) && (damaged is null || MatchesChecksums(dir))) return dir;
            if (Directory.Exists(dir) && !TryDelete(dir))
                continue; // incomplete and not deletable (a DLL from it is loaded): next name
            Extract(dir);
            return dir;
        }
        throw new IOException("No free folder for the native libraries.");
    }

    /// <summary>Complete means: every file there and with the expected size. The checksum is only checked when unpacking.</summary>
    private bool IsComplete(string dir) =>
        Directory.Exists(dir) && _bundle.Files.All(f =>
        {
            var info = new FileInfo(Path.Combine(dir, f.Name));
            return info.Exists && info.Length == f.Size;
        });

    private void Extract(string target)
    {
        var temp = $"{target}.tmp-{Environment.ProcessId}";
        if (Directory.Exists(temp)) Directory.Delete(temp, true);
        Directory.CreateDirectory(temp);
        foreach (var file in _bundle.Files)
        {
            using var source = _bundle.Open(file.Name);
            var path = Path.Combine(temp, file.Name);
            using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                var buffer = new byte[81920];
                int read;
                long size = 0;
                while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                {
                    output.Write(buffer, 0, read);
                    hash.AppendData(buffer, 0, read);
                    size += read;
                }
                var actual = Convert.ToHexString(hash.GetHashAndReset());
                if (size != file.Size || !string.Equals(actual, file.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Embedded file {file.Name} is damaged.");
            }
        }
        _afterWriteForTests?.Invoke();
        MoveWithRetry(temp, target, Directory.Move, attempts: 40, delay: TimeSpan.FromMilliseconds(500));
        LastExtracted = true;
    }

    /// <summary>An antivirus scanner can hold a freshly written DLL briefly; retry a few times.</summary>
    internal static void MoveWithRetry(string from, string to, Action<string, string> move, int attempts, TimeSpan delay)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                move(from, to);
                return;
            }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && attempt < attempts)
            {
                Thread.Sleep(delay);
            }
        }
    }

    /// <summary>Deletes old version folders and orphaned unpack folders of ended processes; everything else stays.</summary>
    private static void CleanUp(string nativeRoot, string keep)
    {
        foreach (var dir in Directory.GetDirectories(nativeRoot))
        {
            if (string.Equals(dir, keep, StringComparison.OrdinalIgnoreCase)) continue;
            var name = Path.GetFileName(dir);
            if (VersionFolder().IsMatch(name))
            {
                TryDelete(dir);
                continue;
            }
            var temp = TempFolder().Match(name);
            if (temp.Success && int.TryParse(temp.Groups[1].Value, out var pid) && !IsRunning(pid))
                TryDelete(dir);
        }
    }

    private static bool IsRunning(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        catch (Win32Exception)
        {
            // Process of another account (e.g. a service took over the PID): count as running, the folder stays
            return true;
        }
    }

    private static bool TryDelete(string dir)
    {
        try
        {
            Directory.Delete(dir, true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    [GeneratedRegex("^[0-9A-F]{16}(-[0-9])?$")]
    private static partial Regex VersionFolder();

    [GeneratedRegex(@"^[0-9A-F]{16}(?:-[0-9])?\.tmp-([0-9]+)$")]
    private static partial Regex TempFolder();
}

/// <summary>The libraries are intact but cannot be loaded (e.g. missing system parts).</summary>
public sealed class NativeLoadException(Exception inner)
    : Exception("The native libraries could not be loaded.", inner);

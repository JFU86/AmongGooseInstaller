namespace AmongGooseInstaller.Core.Startup;

/// <summary>An embedded native library with the expected values from the build.</summary>
public sealed record NativeFile(string Name, long Size, string Sha256);

/// <summary>
/// The native libraries embedded in the EXE. <see cref="FolderName"/> is formed at build time from the
/// checksums; a new version of the libraries thus gets a new folder.
/// </summary>
public sealed class NativeBundle
{
    public NativeBundle(string folderName, IReadOnlyList<NativeFile> files, Func<string, Stream> open)
    {
        FolderName = folderName;
        Files = files;
        Open = open;
    }

    public string FolderName { get; }
    public IReadOnlyList<NativeFile> Files { get; }

    /// <summary>Opens the embedded content of a file.</summary>
    public Func<string, Stream> Open { get; }

    public bool IsEmpty => Files.Count == 0;
}

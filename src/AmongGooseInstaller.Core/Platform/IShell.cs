namespace AmongGooseInstaller.Core.Platform;

/// <summary>Open folders in the file manager, open addresses with the default program.</summary>
public interface IShell
{
    /// <summary>Opens the folder in the file manager (Windows: explorer.exe "&lt;folder&gt;").</summary>
    void OpenFolder(string directory);

    /// <summary>Opens an address or file with the default program (Steam protocol, web page, data folder).</summary>
    void Open(string uriOrPath);
}

using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;

namespace AmongGooseInstaller.Core.Platform.Windows;

/// <summary>
/// Shortcuts through the shell interface IShellLinkW. Runs on the UI thread (STA) and on pool threads (MTA)
/// the same. Used instead of WScript.Shell, which does not work under Native AOT.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed partial class WindowsShortcuts : IShortcuts
{
    private const uint ClsctxInprocServer = 0x1;
    private const uint StgmRead = 0x0, StgmReadWrite = 0x2;
    private const uint SlgpRawPath = 0x4;
    private const int BufferChars = 1024;

    private static readonly Guid ClsidShellLink = new("00021401-0000-0000-C000-000000000046");
    private static readonly StrategyBasedComWrappers ComWrappers = new();

    /// <summary>
    /// Creates the shortcut or overwrites it. An existing one is loaded first, like
    /// <c>WScript.Shell.CreateShortcut</c> does: values not set here (hotkey, window style)
    /// are kept.
    /// </summary>
    public void Create(string linkPath, ShortcutInfo info)
    {
        var link = CreateLink();
        if (File.Exists(linkPath)) ((IPersistFile)link).Load(linkPath, StgmReadWrite);
        link.SetPath(info.Target);
        link.SetWorkingDirectory(info.WorkingDirectory);
        link.SetArguments(info.Arguments);
        link.SetDescription(info.Description);
        link.SetIconLocation(info.IconPath, info.IconIndex);
        ((IPersistFile)link).Save(linkPath, true);
    }

    public ShortcutInfo Read(string linkPath)
    {
        var link = CreateLink();
        ((IPersistFile)link).Load(linkPath, StgmRead);
        int iconIndex = 0;
        // SLGP_RAWPATH returns environment variables unresolved (%SystemRoot%\…); resolved like the target Windows starts
        string target = Environment.ExpandEnvironmentVariables(ReadBuffer((b, n) => link.GetPath(b, n, 0, SlgpRawPath)));
        string arguments = ReadBuffer(link.GetArguments);
        string workDir = ReadBuffer(link.GetWorkingDirectory);
        string description = ReadBuffer(link.GetDescription);
        string iconPath = ReadBuffer((b, n) => link.GetIconLocation(b, n, out iconIndex));
        return new ShortcutInfo(target, arguments, workDir, description, iconPath, iconIndex);
    }

    public void Retarget(string linkPath, string newTarget, string workingDirectory)
    {
        var link = CreateLink();
        var file = (IPersistFile)link;
        file.Load(linkPath, StgmReadWrite);
        link.SetPath(newTarget);
        link.SetWorkingDirectory(workingDirectory);
        file.Save(null, true);
    }

    public void Delete(string linkPath)
    {
        if (File.Exists(linkPath)) File.Delete(linkPath);
    }

    private static IShellLinkW CreateLink()
    {
        Guid iid = typeof(IShellLinkW).GUID;
        Marshal.ThrowExceptionForHR(CoCreateInstance(ClsidShellLink, 0, ClsctxInprocServer, iid, out nint unknown));
        try
        {
            return (IShellLinkW)ComWrappers.GetOrCreateObjectForComInstance(unknown, CreateObjectFlags.UniqueInstance);
        }
        finally
        {
            Marshal.Release(unknown);
        }
    }

    private static string ReadBuffer(Action<nint, int> read)
    {
        nint buffer = Marshal.AllocHGlobal(BufferChars * sizeof(char));
        try
        {
            Marshal.WriteInt16(buffer, 0);
            read(buffer, BufferChars);
            return Marshal.PtrToStringUni(buffer) ?? "";
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint result);
}

// Order of the methods = order of the slots in the shell interface; do not reorder.
[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("000214F9-0000-0000-C000-000000000046")]
internal partial interface IShellLinkW
{
    void GetPath(nint file, int chars, nint findData, uint flags);
    void GetIDList(out nint idList);
    void SetIDList(nint idList);
    void GetDescription(nint name, int chars);
    void SetDescription(string name);
    void GetWorkingDirectory(nint dir, int chars);
    void SetWorkingDirectory(string dir);
    void GetArguments(nint args, int chars);
    void SetArguments(string args);
    void GetHotkey(out ushort hotkey);
    void SetHotkey(ushort hotkey);
    void GetShowCmd(out int showCmd);
    void SetShowCmd(int showCmd);
    void GetIconLocation(nint iconPath, int chars, out int icon);
    void SetIconLocation(string iconPath, int icon);
    void SetRelativePath(string relPath, uint reserved);
    void Resolve(nint hwnd, uint flags);
    void SetPath(string file);
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("0000010c-0000-0000-C000-000000000046")]
internal partial interface IPersist
{
    void GetClassID(out Guid classId);
}

// Must inherit from IPersist, otherwise the slot GetClassID is missing and all further calls land wrong.
[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("0000010b-0000-0000-C000-000000000046")]
internal partial interface IPersistFile : IPersist
{
    [PreserveSig] int IsDirty();
    void Load(string fileName, uint mode);
    void Save(string? fileName, [MarshalAs(UnmanagedType.Bool)] bool remember);
    void SaveCompleted(string fileName);
    void GetCurFile(out nint fileName);
}

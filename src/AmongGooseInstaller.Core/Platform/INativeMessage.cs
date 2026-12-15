using AmongGooseInstaller.Core.Platform.Windows;

namespace AmongGooseInstaller.Core.Platform;

/// <summary>Error message without Avalonia: when updating if the window does not open, on a crash before the window.</summary>
public interface INativeMessage
{
    void ShowError(string title, string text);

    /// <summary>Warning (failed update); without its own implementation like an error.</summary>
    void ShowWarning(string title, string text) => ShowError(title, text);
}

public static class NativeMessage
{
    public static INativeMessage CreateDefault() =>
        OperatingSystem.IsWindows() ? new WindowsNativeMessage() : new SilentNativeMessage();

    /// <summary>Linux will get zenity/kdialog later; until then only the log.</summary>
    private sealed class SilentNativeMessage : INativeMessage
    {
        public void ShowError(string title, string text) { }
    }
}

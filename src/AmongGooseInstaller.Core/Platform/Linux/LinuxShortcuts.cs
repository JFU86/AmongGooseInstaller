using System.Reflection;
using System.Text;
using AmongGooseInstaller.Core.Icons;

namespace AmongGooseInstaller.Core.Platform.Linux;

/// <summary>
/// Shortcuts as .desktop files. The values of <see cref="ShortcutInfo"/> are also stored in own X- keys, so that reading
/// does not have to take the Exec line apart.
/// </summary>
public sealed class LinuxShortcuts(string iconDirectory) : IShortcuts
{
    private const string Prefix = "X-AmongGoose-";

    public void Create(string linkPath, ShortcutInfo info)
    {
        string icon = ExtractIcon(info.IconPath, Path.GetFileNameWithoutExtension(linkPath)) ?? "applications-games";
        File.WriteAllText(linkPath, Compose(info, icon));
        // Without the executable bit the desktop shows the file as untrusted instead of starting it
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(linkPath, File.GetUnixFileMode(linkPath) | UnixFileMode.UserExecute);
    }

    internal static string Compose(ShortcutInfo info, string icon)
    {
        var text = new StringBuilder("[Desktop Entry]\nType=Application\nTerminal=false\nCategories=Game;\n");
        void Line(string key, string value) => text.Append(key).Append('=').Append(Escape(value)).Append('\n');
        Line("Name", info.Description);
        Line("Exec", $"\"{Quote(info.Target)}\" {Quote(info.Arguments)}".TrimEnd());
        Line("Path", info.WorkingDirectory);
        Line("Icon", icon);
        Line(Prefix + "Target", info.Target);
        Line(Prefix + "Arguments", info.Arguments);
        Line(Prefix + "IconPath", info.IconPath);
        return text.ToString();
    }

    public ShortcutInfo Read(string linkPath)
    {
        var values = new Dictionary<string, string>();
        foreach (string line in File.ReadLines(linkPath))
        {
            int eq = line.IndexOf('=');
            if (eq > 0) values[line[..eq]] = Unescape(line[(eq + 1)..]);
        }
        string Get(string key) => values.GetValueOrDefault(key, "");
        return new ShortcutInfo(Get(Prefix + "Target"), Get(Prefix + "Arguments"), Get("Path"), Get("Name"), Get(Prefix + "IconPath"), 0);
    }

    public void Retarget(string linkPath, string newTarget, string workingDirectory) =>
        Create(linkPath, Read(linkPath) with { Target = newTarget, WorkingDirectory = workingDirectory });

    public void Delete(string linkPath) => File.Delete(linkPath);

    /// <summary>The desktop cannot read icons from an .exe: the game's is extracted, the launcher brings its own along.</summary>
    private string? ExtractIcon(string source, string name)
    {
        try
        {
            bool game = source.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
            byte[]? bytes = game ? PeIconReader.ReadMainIcon(source) : LauncherIcon();
            if (bytes == null) return null;
            Directory.CreateDirectory(iconDirectory);
            string path = Path.Combine(iconDirectory, name + (game ? ".ico" : ".png"));
            File.WriteAllBytes(path, bytes);
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Embedded by the app project in Linux builds.</summary>
    private static byte[]? LauncherIcon()
    {
        using var stream = Assembly.GetEntryAssembly()?.GetManifestResourceStream("launcher.png");
        if (stream == null) return null;
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    /// <summary>Inside double quotes of an Exec line these characters need a backslash, the percent sign is doubled.</summary>
    private static string Quote(string s) =>
        s.Replace("\\", "\\\\").Replace("$", "\\$").Replace("`", "\\`").Replace("%", "%%");

    private static string Escape(string s) => s.Replace("\\", "\\\\").Replace("\r", "").Replace("\n", "\\n");

    private static string Unescape(string s)
    {
        var text = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] != '\\' || i + 1 == s.Length) text.Append(s[i]);
            else text.Append(s[++i] == 'n' ? '\n' : s[i]);
        }
        return text.ToString();
    }
}

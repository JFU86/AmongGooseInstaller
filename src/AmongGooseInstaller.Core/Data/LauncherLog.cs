using System.Globalization;
using System.Text;
using AmongGooseInstaller.Core.Platform;

namespace AmongGooseInstaller.Core.Data;

/// <summary>
/// Log launcher.log in the data folder: one line per step (start, install, game start, messages,
/// errors with cause). Above 1 MB it becomes launcher.old.log and a new one starts. Paths in the user folder
/// appear as %USERPROFILE%, never secrets. Write errors are ignored.
/// </summary>
public sealed class LauncherLog(LauncherData data, string userProfile, string userName)
{
    private const long MaxBytes = 1024 * 1024;
    private const string Indent = "                     ";   // width of timestamp and gap
    private static readonly UTF8Encoding NoBom = new(false);
    private readonly Lock _gate = new();
    private readonly List<string> _secrets = [];

    public LauncherLog(LauncherData data, IPlatformPaths paths) : this(data, paths.UserProfileDirectory, paths.UserName)
    {
    }

    /// <summary>For tests: clock for the timestamp (UTC).</summary>
    internal Func<DateTime> UtcNow { get; set; } = () => DateTime.UtcNow;

    public string FilePath => data.PathFor("launcher.log");
    private string OldPath => Path.Combine(data.Directory, "launcher.old.log");

    /// <summary>Text that must appear neither in the log nor in the problem report.</summary>
    public void Hide(string? secret)
    {
        if (string.IsNullOrEmpty(secret)) return;
        lock (_gate) _secrets.Add(secret);
    }

    public void Write(string? text)
    {
        try
        {
            string stamp = UtcNow().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            string body = Clean(text ?? "").Replace("\r\n", "\n").TrimEnd('\n').Replace("\n", "\r\n" + Indent);
            lock (_gate)
            {
                string path = FilePath;
                var info = new FileInfo(path);
                if (info.Exists && info.Length > MaxBytes)
                {
                    File.Copy(path, OldPath, true);
                    File.Delete(path);
                }
                File.AppendAllText(path, stamp + "  " + body + "\r\n", NoBom);
            }
        }
        catch
        {
            // without a log the launcher works just the same
        }
    }

    /// <summary>Error with cause; the exception text as <c>Exception.ToString()</c>.</summary>
    public void Error(string what, Exception ex) => Write(what + "\n" + ex);

    /// <summary>Replace the user folder with %USERPROFILE%, remove secrets.</summary>
    public string Clean(string? text)
    {
        if (string.IsNullOrEmpty(text)) return text ?? "";
        lock (_gate)
            foreach (string secret in _secrets) text = text.Replace(secret, "***", StringComparison.Ordinal);
        if (!string.IsNullOrEmpty(userProfile)) text = ReplaceIgnoreCase(text, userProfile, "%USERPROFILE%");
        if (!string.IsNullOrEmpty(userName)) text = ReplaceIgnoreCase(text, "\\" + userName + "\\", "\\%USERNAME%\\");
        return text;
    }

    /// <summary>The last lines of the log (also while it is being written).</summary>
    public List<string> Tail(int count)
    {
        try
        {
            lock (_gate)
            {
                using var stream = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                var lines = reader.ReadToEnd().Replace("\r\n", "\n").Split('\n').Where(l => l.Length > 0).ToList();
                return lines.Skip(Math.Max(0, lines.Count - count)).ToList();
            }
        }
        catch
        {
            return [];
        }
    }

    private static string ReplaceIgnoreCase(string text, string find, string replacement)
    {
        var sb = new StringBuilder();
        int start = 0, at;
        while ((at = text.IndexOf(find, start, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            sb.Append(text, start, at - start).Append(replacement);
            start = at + find.Length;
        }
        return sb.Append(text, start, text.Length - start).ToString();
    }
}

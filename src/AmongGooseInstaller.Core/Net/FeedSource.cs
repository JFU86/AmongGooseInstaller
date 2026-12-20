namespace AmongGooseInstaller.Core.Net;

/// <summary>
/// Where the launcher gets its two text files: <c>mods.json</c> (list of mods and links) and
/// <c>launcher.json</c> (self-update, on Linux <c>launcher-linux.json</c>) lie in the GitHub repo, folder <c>feed/</c>.
/// Repo name, branch <c>main</c> and folder <c>feed/</c> are never renamed. GitHub holds back a new version for up to
/// 5 minutes (<c>Cache-Control: max-age=300</c>). There is no second address and no credentials.
/// </summary>
public static class FeedSource
{
    /// <summary>Base address of the text files. For tests and the self-test it can be redirected through <see cref="FileDownload"/>.</summary>
    public const string Base = "https://raw.githubusercontent.com/JFU86/AmongGooseInstaller/main/feed";

    public const string ModsJson = "mods.json";
    public const string LauncherJson = "launcher.json";
    public const string LauncherLinuxJson = "launcher-linux.json";

    /// <summary>The self-update file of this system.</summary>
    public static string OwnLauncherJson => OperatingSystem.IsWindows() ? LauncherJson : LauncherLinuxJson;

    /// <summary>Both text files, in the order of the check (<c>--check-sources</c>).</summary>
    public static IReadOnlyList<string> AllFiles() => [ModsJson, OwnLauncherJson];

    /// <summary>Address of a file under <paramref name="baseUrl"/>.</summary>
    public static string Url(string baseUrl, string file) => baseUrl.TrimEnd('/') + "/" + file;
}

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AmongGooseInstaller.Core.Data;
using AmongGooseInstaller.Core.Steam;

namespace AmongGooseInstaller.Core.Profiles;

/// <summary>
/// Detects whether the profile file (settings.amogus) was written by a newer game version
/// than that of the mod being started - then the screen of the older version stays black.
///
/// The profile itself contains no version information. So after every game it started
/// and that changed the profile, the tool remembers its game version (profile.json in the
/// data folder of the launcher, see LauncherData). If the profile was changed from outside since (e.g. the original through Steam) or there is
/// no entry yet, the newest game version on the machine counts as the writer.
/// The game version is in Among Us_Data\globalgamemanagers of every installation.
/// </summary>
public sealed partial class ProfileGuard(LauncherData data, string profilePath, SteamLibrary steam, InstallState state)
{
    private string StatePath => data.PathFor("profile.json");

    // ── Game version ──────────────────────────────────────────────────────

    /// <summary>Game version of an installation (e.g. "2026.9.29") or null if not readable.</summary>
    public static string? ReadGameVersion(string gameExe)
    {
        try
        {
            string path = Path.Combine(Path.GetDirectoryName(gameExe)!, "Among Us_Data", "globalgamemanagers");
            if (!File.Exists(path)) return null;
            Match m = VersionPattern().Match(Encoding.ASCII.GetString(File.ReadAllBytes(path)));
            return m.Success ? m.Value : null;
        }
        catch { return null; }
    }

    private static Version? Parse(string? v) => Version.TryParse(v, out var parsed) ? parsed : null;

    // ── Profile fingerprint ───────────────────────────────────────────────

    /// <summary>Size and modification time of the profile file as text, null if there is no profile file.</summary>
    public string? Fingerprint()
    {
        try
        {
            var fi = new FileInfo(profilePath);
            return fi.Exists
                ? fi.Length.ToString(CultureInfo.InvariantCulture) + "|" + fi.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture)
                : null;
        }
        catch { return null; }
    }

    // ── Check before the start ────────────────────────────────────────────

    public ProfileCheck Check(string modExe, string modName)
    {
        var result = new ProfileCheck { ModName = modName };
        string? current = Fingerprint();
        if (current == null) return result;                       // no profile → nothing to break

        string? modVersion = ReadGameVersion(modExe);
        result.ModVersion = modVersion;
        Version? modV = Parse(modVersion);
        if (modV == null) return result;

        string? writerVersion, writerSource;
        var saved = LoadState();
        if (saved != null && saved.Fingerprint == current)
        {
            writerVersion = saved.Version;                        // profile unchanged since our last game
            writerSource = saved.Source;
        }
        else
        {
            NewestInstalled(out writerVersion, out writerSource); // writer unknown → worst case
        }

        Version? writerV = Parse(writerVersion);
        if (writerV != null && writerV > modV)
        {
            result.Mismatch = true;
            result.ProfileVersion = writerVersion;
            result.ProfileSource = writerSource;
        }
        return result;
    }

    /// <summary>Newest game version among the original Among Us and the mods installed by the tool.</summary>
    private void NewestInstalled(out string? version, out string? source)
    {
        version = null; source = null;
        Version? best = null;

        var candidates = new List<KeyValuePair<string, string>>();
        string? original = steam.TryFindOriginalExe();
        if (original != null) candidates.Add(new("Among Us (Original)", original));
        foreach (string folder in state.Folders())
        {
            string? exe = steam.TryFindModExe(folder);
            if (exe != null) candidates.Add(new(folder, exe));
        }

        foreach (var c in candidates)
        {
            string? v = ReadGameVersion(c.Value);
            Version? parsed = Parse(v);
            if (parsed != null && (best == null || parsed > best))
            {
                best = parsed; version = v; source = c.Key;
            }
        }
    }

    // ── Remember after the game ───────────────────────────────────────────

    /// <summary>
    /// After the game: if the game changed the profile (fingerprint different from before the start),
    /// its game version is the new writer. If the profile stayed unchanged (e.g. black
    /// screen), the old entry stays.
    /// </summary>
    public void RecordAfterSession(string modExe, string modName, string? fingerprintBefore)
    {
        try
        {
            string? now = Fingerprint();
            if (now == null || now == fingerprintBefore) return;
            string? version = ReadGameVersion(modExe);
            if (version == null) return;
            SaveState(new State(version, modName, now));
        }
        catch { /* remembering is optional */ }
    }

    /// <summary>After repairing there is no profile file anymore - the old entry is obsolete.</summary>
    public void ClearState()
    {
        try { if (File.Exists(StatePath)) File.Delete(StatePath); } catch { }
    }

    // ── State file ────────────────────────────────────────────────────────

    internal sealed record State(string? Version, string? Source, string? Fingerprint);

    internal State? LoadState()
    {
        try
        {
            string path = StatePath;
            if (!File.Exists(path)) return null;
            string json = File.ReadAllText(path, Encoding.UTF8);
            var s = new State(Extract(json, "version"), Extract(json, "source"), Extract(json, "fingerprint"));
            return s.Version == null || s.Fingerprint == null ? null : s;
        }
        catch { return null; }
    }

    /// <summary>profile.json with BOM (Encoding.UTF8), CRLF, without a line ending at the end (the format earlier launcher versions wrote).</summary>
    internal void SaveState(State s)
    {
        string json = "{\r\n" +
            $"  \"version\": \"{Escape(s.Version)}\",\r\n" +
            $"  \"source\": \"{Escape(s.Source)}\",\r\n" +
            $"  \"fingerprint\": \"{Escape(s.Fingerprint)}\"\r\n" +
            "}";
        File.WriteAllText(StatePath, json, Encoding.UTF8);
    }

    private static string Escape(string? s) =>
        (s ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");

    private static string? Extract(string json, string key)
    {
        Match m = Regex.Match(json, "\"" + key + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
        return m.Success ? m.Groups[1].Value.Replace("\\\"", "\"").Replace("\\\\", "\\") : null;
    }

    [GeneratedRegex(@"\b20\d\d\.\d{1,2}\.\d{1,2}\b")]
    private static partial Regex VersionPattern();
}

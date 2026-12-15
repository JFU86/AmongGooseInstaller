using System.Globalization;
using System.Text;
using AmongGooseInstaller.Core.Mods;

namespace AmongGooseInstaller.Core.Data;

/// <summary>Installation state of a mod copy (exactly one version per target folder).</summary>
public sealed class InstalledMod
{
    public string? Folder { get; set; }
    public string? Name { get; set; }          // Name of the installed version
    public string? Date { get; set; }          // Date of the version according to mods.json
    public string? InstalledAt { get; set; }   // "yyyy-MM-dd HH:mm:ss" (local)

    /// <summary>
    /// Which mod the copy belongs to (folder name without version number, ModVersion.FolderName).
    /// Missing in older entries; there the folder itself is the name of the mod.
    /// </summary>
    public string? Mod { get; set; }

    public bool Selected { get; set; }         // last selected version of the mod (when there are several copies)

    /// <summary>
    /// Folder that contains the mod folder when the player chose it. Empty means
    /// steamapps\common of the Steam library (so it also follows a move of the library).
    /// </summary>
    public string? Root { get; set; }

    public string? ModKey => string.IsNullOrWhiteSpace(Mod) ? Folder : Mod;
    public string VersionLabel => new ModVersion { Name = Name }.VersionLabel;
}

/// <summary>
/// Stores / reads which version is installed per mod.
/// Lives as installed.json in the launcher's data folder (see LauncherData).
/// Access from several threads (mod list in the background, installing) runs under a lock.
/// </summary>
public sealed class InstallState(LauncherData data)
{
    // The order of the entries in the file follows the order in the dictionary (insertion; free slots after
    // removal are reused); hence deliberately a Dictionary and not a sorted type.
    private readonly Dictionary<string, InstalledMod> _mods = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _gate = new();

    /// <summary>For tests: clock for installedAt (local).</summary>
    internal Func<DateTime> Now { get; set; } = () => DateTime.Now;

    private string StatePath => data.PathFor("installed.json");

    public void Load()
    {
        lock (_gate)
        {
            _mods.Clear();
            try
            {
                string statePath = StatePath;
                if (!File.Exists(statePath)) return;
                string json = File.ReadAllText(statePath, Encoding.UTF8);

                int key = json.IndexOf("\"mods\"", StringComparison.OrdinalIgnoreCase);
                if (key < 0)
                {
                    // Old format (a single version): take over the entry so that the mod is recognized as installed
                    // and stays startable even without internet (without a version list).
                    string? oldName = ExtractString(json, "name");
                    if (!string.IsNullOrWhiteSpace(oldName))
                    {
                        string folder = new ModVersion { Name = oldName }.FolderName;
                        _mods[folder] = new InstalledMod
                        {
                            Folder = folder, Name = oldName,
                            Date = ExtractString(json, "date"), InstalledAt = ExtractString(json, "installedAt"),
                        };
                    }
                    return;
                }
                int i = json.IndexOf('[', key);
                if (i < 0) return;

                while (true)
                {
                    int start = json.IndexOf('{', i);
                    if (start < 0) break;
                    int end = FindClosingBrace(json, start);
                    if (end < 0) break;

                    string block = json.Substring(start, end - start + 1);
                    var mod = new InstalledMod
                    {
                        Folder = ExtractString(block, "folder"),
                        Name = ExtractString(block, "name"),
                        Date = ExtractString(block, "date"),
                        InstalledAt = ExtractString(block, "installedAt"),
                        Mod = ExtractString(block, "mod"),
                        Selected = string.Equals(ExtractString(block, "selected"), "true", StringComparison.OrdinalIgnoreCase),
                        Root = NullIfEmpty(ExtractString(block, "root")),
                    };
                    if (!string.IsNullOrWhiteSpace(mod.Folder))
                        _mods[mod.Folder] = mod;
                    i = end + 1;
                }
            }
            catch
            {
                // ignore - a missing state is not an error
            }
        }
    }

    /// <summary>Folder names of all mods that have a stored installation state.</summary>
    public IReadOnlyList<string> Folders()
    {
        lock (_gate) return [.. _mods.Keys];
    }

    /// <summary>All entries in the order of the file.</summary>
    public IReadOnlyList<InstalledMod> All()
    {
        lock (_gate) return [.. _mods.Values];
    }

    public InstalledMod? Get(string? folder)
    {
        lock (_gate) return folder != null && _mods.TryGetValue(folder, out var mod) ? mod : null;
    }

    public void Save(ModVersion version) => Save(version, version.FolderName);

    /// <summary>
    /// Remembers the version in <paramref name="folder"/> (copy without or with a version number in the name).
    /// <paramref name="root"/> is the location the player chose; null keeps the entry's previous location
    /// (when replacing and reinstalling); for a new entry the Steam folder applies then.
    /// </summary>
    public void Save(ModVersion version, string folder, string? root = null)
    {
        lock (_gate)
        {
            try
            {
                _mods.TryGetValue(folder, out var old);
                _mods[folder] = new InstalledMod
                {
                    Folder = folder,
                    Name = version.Name,
                    Date = version.Date,
                    InstalledAt = Now().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                    Mod = version.FolderName,
                    Selected = old != null && old.Selected,
                    Root = NullIfEmpty(root) ?? old?.Root,
                };
                Write();
            }
            catch
            {
                // ignore write errors silently
            }
        }
    }

    /// <summary>All stored copies of a mod, newest version first.</summary>
    public List<InstalledMod> CopiesOf(string? modKey)
    {
        var list = new List<InstalledMod>();
        lock (_gate)
        {
            foreach (var m in _mods.Values)
                if (string.Equals(m.ModKey, modKey, StringComparison.OrdinalIgnoreCase))
                    list.Add(m);
        }
        list.Sort(CompareNewestFirst);
        return list;
    }

    /// <summary>Newer version first; without a readable number the install time decides.</summary>
    public static int CompareNewestFirst(InstalledMod a, InstalledMod b)
    {
        bool pa = Version.TryParse(a.VersionLabel.TrimStart('v', 'V'), out var va);
        bool pb = Version.TryParse(b.VersionLabel.TrimStart('v', 'V'), out var vb);
        if (pa && pb && va != vb) return vb!.CompareTo(va);
        return string.CompareOrdinal(b.InstalledAt ?? "", a.InstalledAt ?? "");
    }

    /// <summary>Remembers which copy of a mod was selected last.</summary>
    public void Select(string? modKey, string? folder)
    {
        lock (_gate)
        {
            try
            {
                bool changed = false;
                foreach (var m in _mods.Values)
                {
                    if (!string.Equals(m.ModKey, modKey, StringComparison.OrdinalIgnoreCase)) continue;
                    bool sel = string.Equals(m.Folder, folder, StringComparison.OrdinalIgnoreCase);
                    if (m.Selected != sel) { m.Selected = sel; changed = true; }
                }
                if (changed) Write();
            }
            catch
            {
                // ignore write errors silently
            }
        }
    }

    /// <summary>Removes the entry of a mod (after uninstalling).</summary>
    public void Remove(string? folder)
    {
        lock (_gate)
        {
            try
            {
                if (folder != null && _mods.Remove(folder)) Write();
            }
            catch
            {
                // ignore write errors silently
            }
        }
    }

    /// <summary>Writes the file (caller holds the lock). With BOM and CRLF, without a line ending at the end.</summary>
    internal void Write()
    {
        var sb = new StringBuilder();
        sb.Append("{\r\n  \"mods\": [\r\n");
        int n = 0;
        foreach (var m in _mods.Values)
        {
            sb.Append("    {\r\n");
            sb.Append("      \"folder\": \"").Append(Escape(m.Folder)).Append("\",\r\n");
            sb.Append("      \"name\": \"").Append(Escape(m.Name)).Append("\",\r\n");
            sb.Append("      \"date\": \"").Append(Escape(m.Date)).Append("\",\r\n");
            sb.Append("      \"installedAt\": \"").Append(Escape(m.InstalledAt)).Append("\",\r\n");
            sb.Append("      \"mod\": \"").Append(Escape(m.ModKey)).Append("\",\r\n");
            sb.Append("      \"selected\": \"").Append(m.Selected ? "true" : "false").Append("\",\r\n");
            sb.Append("      \"root\": \"").Append(Escape(m.Root)).Append("\"\r\n");
            sb.Append(++n < _mods.Count ? "    },\r\n" : "    }\r\n");
        }
        sb.Append("  ]\r\n}");
        // Encoding.UTF8 writes a BOM; older launchers wrote the file the same way
        File.WriteAllText(StatePath, sb.ToString(), Encoding.UTF8);
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    private static string Escape(string? s) =>
        (s ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");

    internal static int FindClosingBrace(string s, int openPos)
    {
        int depth = 0;
        bool inString = false;
        for (int i = openPos; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '"' && (i == 0 || s[i - 1] != '\\')) inString = !inString;
            if (inString) continue;
            if (c == '{') depth++;
            else if (c == '}') { depth--; if (depth == 0) return i; }
        }
        return -1;
    }

    private static string? ExtractString(string json, string key)
    {
        string search = $"\"{key}\"";
        int ki = json.IndexOf(search, StringComparison.OrdinalIgnoreCase);
        if (ki < 0) return null;
        int colon = json.IndexOf(':', ki + search.Length);
        if (colon < 0) return null;
        int q1 = json.IndexOf('"', colon + 1);
        if (q1 < 0) return null;
        int q2 = q1 + 1;
        while (q2 < json.Length)
        {
            if (json[q2] == '"' && json[q2 - 1] != '\\') break;
            q2++;
        }
        return json.Substring(q1 + 1, q2 - q1 - 1).Replace("\\\"", "\"").Replace("\\\\", "\\");
    }
}

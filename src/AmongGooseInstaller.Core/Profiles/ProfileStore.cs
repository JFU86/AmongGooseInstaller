using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.Core.Profiles;

/// <summary>
/// Manages a separate settings.amogus for each profile format and puts the matching one in before starting a mod.
/// Older game versions cannot cope with the profile of newer versions.
///
/// The format is the first byte in the Base64-encoded lobby settings of the profile.
/// Mods with the same format share a profile.
///
/// Folder "LauncherProfiles" next to settings.amogus:
///   format-8.amogus / format-8.previous.amogus   saved profile and its previous version
///   normal.amogus + pending.json                 running switch: backed-up normal profile
///   unexpected-….amogus                          profile that could not be matched after a switch
///   reset-format-….amogus                        profile reset with "Profil reparieren"
///   state.json                                   learned formats per game version
///   lock                                         holds the file open while a launcher is switching
///
/// Order when switching: back up → check → write pending.json → put in. This way the
/// switch can be completed at the next start after an abort at any point.
/// The .bak files and player.amogus are never changed.
/// </summary>
public sealed class ProfileStore
{
    /// <summary>Known formats per game version. They are never overwritten by learned ones.</summary>
    private static readonly Dictionary<string, int> BuiltInFormats = new()
    {
        { "2024.11.26", 8 },    // The Other Roles 4.8.0
        { "2026.9.29", 12 }     // The Other Roles GMIA 1.4.1 and original
    };

    private static readonly string[] OptionKeys =
    {
        "normalHostOptions", "normalSearchOptions", "hideNSeekHostOptions", "hideNSeekSearchOptions"
    };

    private readonly string _profileDir;
    private readonly Func<bool> _isGameRunning;
    private FileStream? _lock;

    public ProfileStore(string profileDir, Func<bool> isGameRunning)
    {
        _profileDir = profileDir;
        _isGameRunning = isGameRunning;
    }

    /// <summary>For tests: clock in the names unexpected-… and reset-… (local).</summary>
    internal Func<DateTime> Now { get; set; } = () => DateTime.Now;

    public string ActivePath  => Path.Combine(_profileDir, "settings.amogus");
    public string StoreDir    => Path.Combine(_profileDir, "LauncherProfiles");
    private string NormalPath  => Path.Combine(StoreDir, "normal.amogus");
    private string PendingPath => Path.Combine(StoreDir, "pending.json");
    private string StatePath   => Path.Combine(StoreDir, "state.json");
    private string LockPath    => Path.Combine(StoreDir, "lock");

    public string SlotPath(int format)     => Path.Combine(StoreDir, $"format-{format}.amogus");
    public string PreviousPath(int format) => Path.Combine(StoreDir, $"format-{format}.previous.amogus");

    /// <summary>A switch has not been reverted yet.</summary>
    public bool HasPending => File.Exists(PendingPath);

    // ── Read format ───────────────────────────────────────────────────────

    /// <summary>Format number of a profile or null if it is missing, not readable or not unambiguous.</summary>
    public static int? ReadFormat(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            string json = File.ReadAllText(path, Encoding.UTF8);
            int? format = null;
            foreach (string key in OptionKeys)
            {
                Match m = Regex.Match(json, "\"" + key + "\"\\s*:\\s*\"([A-Za-z0-9+/=\\\\]+)\"");
                if (!m.Success) continue;
                byte[] raw = Convert.FromBase64String(m.Groups[1].Value.Replace("\\/", "/"));
                if (raw.Length == 0 || raw[0] == 0) return null;
                if (format != null && format != raw[0]) return null;
                format = raw[0];
            }
            return format;
        }
        catch { return null; }
    }

    /// <summary>Needed format of a game version (fixed or learned), otherwise null.</summary>
    public int? KnownFormat(string? gameVersion)
    {
        if (string.IsNullOrEmpty(gameVersion)) return null;
        if (BuiltInFormats.TryGetValue(gameVersion, out int format)) return format;
        return LoadState().Formats.TryGetValue(gameVersion, out format) ? format : null;
    }

    private int HighestKnownFormat() =>
        BuiltInFormats.Values.Concat(LoadState().Formats.Values).Max();

    // ── Planning ──────────────────────────────────────────────────────────

    public ProfilePlan Plan(string? gameVersion)
    {
        bool exists = File.Exists(ActivePath);
        var plan = new ProfilePlan
        {
            ActiveFormat = exists ? ReadFormat(ActivePath) : null,
            NeededFormat = KnownFormat(gameVersion)
        };

        if (plan.NeededFormat == null || (exists && plan.ActiveFormat == null))
        {
            plan.Kind = ProfilePlanKind.Unknown;
            return plan;
        }
        int needed = plan.NeededFormat.Value;

        if (exists)
        {
            int active = plan.ActiveFormat!.Value;
            if (active == needed)
            {
                plan.Kind = ProfilePlanKind.Fits;
                return plan;
            }
            if (needed > active)
            {
                // Back to the newer format: permanent, otherwise the game converts the older profile
                bool saved = File.Exists(SlotPath(needed));
                plan.Kind = saved ? ProfilePlanKind.Switch : ProfilePlanKind.Upgrade;
                plan.SourcePath = saved ? SlotPath(needed) : null;
                return plan;
            }
        }
        else if (needed >= HighestKnownFormat())
        {
            // No profile, e.g. after "Profil reparieren": the game creates a new one
            plan.Kind = ProfilePlanKind.Fits;
            return plan;
        }

        // Older mod: switch only for this game
        plan.Temporary = true;
        if (File.Exists(SlotPath(needed)))
        {
            plan.Kind = ProfilePlanKind.Switch;
            plan.SourcePath = SlotPath(needed);
            return plan;
        }
        string? backup = FindBackup(needed);
        if (backup != null)
        {
            plan.Kind = ProfilePlanKind.Switch;
            plan.SourcePath = backup;
            plan.FromBackup = true;
            return plan;
        }
        plan.Kind = ProfilePlanKind.NewProfile;
        plan.NeedsConfirmation = exists;
        return plan;
    }

    /// <summary>Newest .bak file with this format. At most one is adopted per format.</summary>
    private string? FindBackup(int format)
    {
        if (LoadState().Adopted.Contains(format) || !Directory.Exists(_profileDir)) return null;
        return new DirectoryInfo(_profileDir).GetFiles("settings.amogus*")
            .Where(f => f.Name.EndsWith(".bak", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .Select(f => f.FullName)
            .FirstOrDefault(f => ReadFormat(f) == format);
    }

    // ── Before the game start ─────────────────────────────────────────────

    /// <summary>
    /// Prepares the profile for the start. Must be called directly before the game start, afterwards
    /// always <see cref="Finish"/>. On an exception the active profile is unchanged.
    /// </summary>
    /// <param name="allowNewProfile">The user agreed to a new profile.</param>
    /// <param name="forceNewProfile">With an unknown format, start with a new profile.</param>
    public ProfileSession Begin(string? gameVersion, bool allowNewProfile, bool forceNewProfile)
    {
        AcquireLock();
        try
        {
            if (_isGameRunning())
                throw new PlainException(Strings.Profile_GameRunningRetry);
            if (HasPending) FinishPending(null);

            // Plan again: the profile may have changed while waiting for Steam
            ProfilePlan plan = Plan(gameVersion);
            if (plan.Kind == ProfilePlanKind.Unknown && forceNewProfile && File.Exists(ActivePath))
            {
                plan.Kind = ProfilePlanKind.NewProfile;
                plan.Temporary = true;
            }
            else if (plan.NeedsConfirmation && !allowNewProfile)
            {
                throw new PlainException(Strings.Profile_ChangedMeanwhile);
            }

            var session = new ProfileSession { Plan = plan, GameVersion = gameVersion };

            // Back up the active profile in any case before a game can change it
            if (plan.ActiveFormat != null) SaveSlot(plan.ActiveFormat.Value, ActivePath);

            if (plan.Temporary)
            {
                SwapIn(plan, gameVersion);
                session.Swapped = true;
            }
            else if (plan.Kind == ProfilePlanKind.Switch)
            {
                ReplaceFile(plan.SourcePath!, ActivePath);
            }

            session.HashBefore   = HashOrNull(ActivePath);
            session.FormatBefore = ReadFormat(ActivePath);
            return session;
        }
        catch
        {
            ReleaseLock();
            throw;
        }
    }

    private void SwapIn(ProfilePlan plan, string? gameVersion)
    {
        bool hadProfile = File.Exists(ActivePath);
        string? source = plan.SourcePath;
        if (plan.FromBackup)
        {
            SaveSlot(plan.NeededFormat!.Value, source!);
            source = SlotPath(plan.NeededFormat.Value);
        }

        if (hadProfile) ReplaceFile(ActivePath, NormalPath);
        WritePending(new Pending
        {
            HadProfile   = hadProfile,
            NormalHash   = hadProfile ? HashOf(NormalPath) : "",
            InsertedHash = source != null ? HashOf(source) : "",
            NeededFormat = plan.NeededFormat ?? 0,
            GameVersion  = gameVersion ?? ""
        });

        try
        {
            if (source != null) ReplaceFile(source, ActivePath);
            else if (hadProfile) File.Delete(ActivePath);
        }
        catch
        {
            // Back to the start. If that fails too, pending.json stays for the next attempt.
            if (hadProfile) ReplaceFile(NormalPath, ActivePath);
            else if (File.Exists(ActivePath)) File.Delete(ActivePath);
            File.Delete(PendingPath);
            throw;
        }
    }

    // ── After the game ────────────────────────────────────────────────────

    /// <summary>
    /// After the game (or a failed start): back up changes and put the normal profile
    /// back. May only be called when no Among Us is running anymore. If it fails,
    /// <see cref="TryRecover"/> catches up the switch back.
    /// </summary>
    public void Finish(ProfileSession session)
    {
        try
        {
            if (_isGameRunning())
                throw new PlainException(Strings.Profile_GameStillRunning);
            if (session.Swapped) FinishPending(session);
            else FinishNormal(session);
        }
        finally
        {
            ReleaseLock();
        }
    }

    /// <summary>
    /// Catches up an interrupted switch back. Returns true if the normal profile is now
    /// back in place, and false if there is nothing to do or a game or another launcher is still running.
    /// </summary>
    public bool TryRecover()
    {
        if (!HasPending || _lock != null || _isGameRunning()) return false;
        try { AcquireLock(); }
        catch (IOException) { return false; }
        try
        {
            if (!HasPending || _isGameRunning()) return false;
            FinishPending(null);
            return true;
        }
        finally
        {
            ReleaseLock();
        }
    }

    private void FinishNormal(ProfileSession session)
    {
        string? hash = HashOrNull(ActivePath);
        if (hash == null || hash == session.HashBefore) return;
        int? format = ReadFormat(ActivePath);
        if (format == null) return;

        int? needed = KnownFormat(session.GameVersion);
        if (needed == null)
        {
            // Only if the format has changed has this game really written the settings itself.
            // With a black screen the foreign format stays and does not count.
            if (format != session.FormatBefore) Learn(session.GameVersion, format.Value);
            SaveSlot(format.Value, ActivePath);
        }
        else if (format == needed)
        {
            SaveSlot(format.Value, ActivePath);
        }
    }

    /// <param name="session">null if the switch back is caught up after an abort.</param>
    private void FinishPending(ProfileSession? session)
    {
        Pending p = ReadPending();
        string? current = HashOrNull(ActivePath);

        // Already switched back or never put in, only pending.json is left
        if (p.HadProfile && current == p.NormalHash)
        {
            File.Delete(PendingPath);
            return;
        }

        // First make sure the normal profile is intact before anything is changed
        if (p.HadProfile && HashOrNull(NormalPath) != p.NormalHash)
            throw new PlainException(
                Strings.Profile_BackupBroken, StoreDir);

        if (current != null && current != p.InsertedHash)
        {
            int? format = ReadFormat(ActivePath);
            int? normalFormat = p.HadProfile ? ReadFormat(NormalPath) : null;
            if (p.NeededFormat != 0 && format == p.NeededFormat)
            {
                SaveSlot(format.Value, ActivePath);
            }
            else if (p.NeededFormat == 0 && session != null && format != null)
            {
                // Newly created profile: the format certainly comes from this game
                Learn(p.GameVersion, format.Value);
                if (format == normalFormat) KeepUnexpected();
                else SaveSlot(format.Value, ActivePath);
            }
            else
            {
                // For example converted by the original while the launcher was closed
                KeepUnexpected();
            }
        }

        if (p.HadProfile) ReplaceFile(NormalPath, ActivePath);
        else if (current != null) File.Delete(ActivePath);
        File.Delete(PendingPath);
    }

    // ── Repair profile ────────────────────────────────────────────────────

    /// <summary>
    /// true if this game version uses the active profile. Otherwise it has its own saved
    /// profile, and the active one stays untouched when repairing.
    /// </summary>
    public bool UsesActiveProfile(string? gameVersion)
    {
        if (!File.Exists(ActivePath)) return false;
        int? needed = KnownFormat(gameVersion);
        int? active = ReadFormat(ActivePath);
        return needed == null || active == null || active == needed;
    }

    /// <summary>
    /// Resets the profile of this game version so that the game creates a new one. Nothing is deleted:
    /// a saved profile stays as reset-….amogus, the active one is renamed with
    /// <paramref name="moveActiveAway"/>. After that no
    /// .bak file is adopted for this format anymore, otherwise the broken profile would come back.
    /// </summary>
    public void Reset(string? gameVersion, Action moveActiveAway)
    {
        AcquireLock();
        try
        {
            if (_isGameRunning())
                throw new PlainException(Strings.Profile_GameStillRunningRetry);
            if (HasPending) FinishPending(null);

            bool active = UsesActiveProfile(gameVersion);
            int? format = active ? ReadFormat(ActivePath) : KnownFormat(gameVersion);
            if (format != null)
            {
                string slot = SlotPath(format.Value);
                if (File.Exists(slot))
                {
                    string name = "reset-format-" + format.Value.ToString(CultureInfo.InvariantCulture) + "-" +
                                  Now().ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture) + ".amogus";
                    ReplaceFile(slot, Path.Combine(StoreDir, name));
                    File.Delete(slot);
                }
                MarkAdopted(format.Value);
            }
            if (active) moveActiveAway();
        }
        finally
        {
            ReleaseLock();
        }
    }

    // ── Files ─────────────────────────────────────────────────────────────

    private void SaveSlot(int format, string source)
    {
        Directory.CreateDirectory(StoreDir);
        string slot = SlotPath(format);
        string hash = HashOf(source);
        if (HashOrNull(slot) != hash)
        {
            if (File.Exists(slot)) ReplaceFile(slot, PreviousPath(format));
            ReplaceFile(source, slot);
        }
        MarkAdopted(format);   // from now on this profile counts, not an old .bak file anymore
    }

    private void KeepUnexpected()
    {
        string name = "unexpected-" + Now().ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture) + ".amogus";
        ReplaceFile(ActivePath, Path.Combine(StoreDir, name));
    }

    /// <summary>
    /// Copies <paramref name="source"/> to <paramref name="target"/>: first into a temporary file,
    /// then compare checksums, then swap in one step.
    /// </summary>
    private static void ReplaceFile(string source, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        string temp = target + ".launcher-tmp";
        try
        {
            string hash = HashOf(source);
            File.Copy(source, temp, true);
            if (HashOf(temp) != hash)
                throw new PlainException(Strings.Profile_CopyFailed, string.Format(Strings.Profile_CopyFailed_Details, source));
            MoveOver(temp, target);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
        }
    }

    private static void WriteText(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + ".launcher-tmp";
        File.WriteAllText(temp, text, new UTF8Encoding(false));
        MoveOver(temp, path);
    }

    private static void MoveOver(string temp, string target)
    {
        if (File.Exists(target)) File.Replace(temp, target, null);
        else File.Move(temp, target);
    }

    private static string HashOf(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexString(SHA256.HashData(fs));
    }

    private static string? HashOrNull(string path) => File.Exists(path) ? HashOf(path) : null;

    // ── Lock: only one launcher switches profiles ─────────────────────────

    private void AcquireLock()
    {
        if (_lock != null) throw new PlainException(Strings.Profile_SwitchInProgress);
        Directory.CreateDirectory(StoreDir);
        try
        {
            // Stays open until Finish. If the launcher crashes, Windows releases the file.
            _lock = new FileStream(LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException ex)
        {
            throw new PlainException(
                Strings.Profile_UsedByOtherWindow,
                LockPath, ex);
        }
    }

    private void ReleaseLock()
    {
        _lock?.Dispose();
        _lock = null;
    }

    // ── pending.json ──────────────────────────────────────────────────────

    internal sealed class Pending
    {
        public bool HadProfile { get; set; }
        public string NormalHash { get; set; } = "";
        public string InsertedHash { get; set; } = "";   // empty: started without a profile
        public int NeededFormat { get; set; }            // 0: unknown
        public string GameVersion { get; set; } = "";
    }

    internal void WritePending(Pending p)
    {
        WriteText(PendingPath, "{\r\n" +
            $"  \"hadProfile\": {(p.HadProfile ? "true" : "false")},\r\n" +
            $"  \"normalHash\": \"{p.NormalHash}\",\r\n" +
            $"  \"insertedHash\": \"{p.InsertedHash}\",\r\n" +
            $"  \"neededFormat\": {p.NeededFormat.ToString(CultureInfo.InvariantCulture)},\r\n" +
            $"  \"gameVersion\": \"{p.GameVersion}\"\r\n" +
            "}\r\n");
    }

    internal Pending ReadPending() => ReadPendingFrom(PendingPath);

    internal Pending ReadPendingFrom(string pendingPath)
    {
        string json = File.ReadAllText(pendingPath, Encoding.UTF8);
        Match had      = Regex.Match(json, "\"hadProfile\"\\s*:\\s*(true|false)");
        Match normal   = Regex.Match(json, "\"normalHash\"\\s*:\\s*\"([0-9A-F]*)\"");
        Match inserted = Regex.Match(json, "\"insertedHash\"\\s*:\\s*\"([0-9A-F]*)\"");
        Match needed   = Regex.Match(json, "\"neededFormat\"\\s*:\\s*(\\d{1,3})");
        Match version  = Regex.Match(json, "\"gameVersion\"\\s*:\\s*\"([0-9.]*)\"");
        if (!had.Success || !normal.Success || !inserted.Success || !needed.Success || !version.Success)
            throw new PlainException(
                Strings.Profile_PendingUnreadable, pendingPath);

        return new Pending
        {
            HadProfile   = had.Groups[1].Value == "true",
            NormalHash   = normal.Groups[1].Value,
            InsertedHash = inserted.Groups[1].Value,
            NeededFormat = int.Parse(needed.Groups[1].Value, CultureInfo.InvariantCulture),
            GameVersion  = version.Groups[1].Value
        };
    }

    // ── state.json ────────────────────────────────────────────────────────

    internal sealed class State
    {
        public readonly Dictionary<string, int> Formats = [];
        public readonly HashSet<int> Adopted = [];   // do not adopt a .bak file anymore
    }

    internal State LoadState()
    {
        var state = new State();
        try
        {
            if (!File.Exists(StatePath)) return state;
            string json = File.ReadAllText(StatePath, Encoding.UTF8);
            foreach (Match m in Regex.Matches(json, "\"(\\d{4}\\.\\d{1,2}\\.\\d{1,2})\"\\s*:\\s*(\\d{1,3})\\b"))
                state.Formats[m.Groups[1].Value] = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            Match adopted = Regex.Match(json, "\"adopted\"\\s*:\\s*\\[([\\d,\\s]*)\\]");
            foreach (Match m in Regex.Matches(adopted.Groups[1].Value, "\\d{1,3}"))
                state.Adopted.Add(int.Parse(m.Value, CultureInfo.InvariantCulture));
        }
        catch { /* learned formats are dispensable, the profiles themselves do not depend on them */ }
        return state;
    }

    /// <summary>
    /// state.json without BOM. Keys sorted by <see cref="StringComparer.Ordinal"/>, independent of the system culture.
    /// For version numbers made of digits and dots the result is the same.
    /// </summary>
    internal void SaveState(State state)
    {
        string formats = string.Join(",\r\n", state.Formats.OrderBy(f => f.Key, StringComparer.Ordinal)
            .Select(f => $"    \"{f.Key}\": {f.Value.ToString(CultureInfo.InvariantCulture)}"));
        WriteText(StatePath, "{\r\n" +
            "  \"formats\": {" + (formats.Length == 0 ? "" : "\r\n" + formats + "\r\n  ") + "},\r\n" +
            "  \"adopted\": [" + string.Join(", ", state.Adopted.Order().Select(f => f.ToString(CultureInfo.InvariantCulture))) + "]\r\n" +
            "}\r\n");
    }

    internal void Learn(string? gameVersion, int format)
    {
        if (string.IsNullOrEmpty(gameVersion) || BuiltInFormats.ContainsKey(gameVersion)) return;
        State state = LoadState();
        if (state.Formats.TryGetValue(gameVersion, out int known) && known == format) return;
        state.Formats[gameVersion] = format;
        SaveState(state);
    }

    internal void MarkAdopted(int format)
    {
        State state = LoadState();
        if (state.Adopted.Add(format)) SaveState(state);
    }
}

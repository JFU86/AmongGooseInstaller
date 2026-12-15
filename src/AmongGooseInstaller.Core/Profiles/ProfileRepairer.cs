using System.Globalization;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.Core.Profiles;

/// <summary>Set the game's profile file aside so that Among Us creates a fresh one.</summary>
public sealed class ProfileRepairer(string profileDirectory)
{
    /// <summary>For tests: clock in the name of the backup (local).</summary>
    internal Func<DateTime> Now { get; set; } = () => DateTime.Now;

    public string ProfilePath { get; } = Path.Combine(profileDirectory, "settings.amogus");

    public string GetProfilePath() => ProfilePath;

    /// <summary>
    /// Renames settings.amogus to settings.amogus.bak (with a timestamp if .bak already exists),
    /// so that Among Us creates a fresh file at the next start.
    /// The old file is kept and can be renamed back manually at any time.
    /// </summary>
    public string RepairProfile()
    {
        if (!File.Exists(ProfilePath))
            return string.Format(Strings.Profile_Repair_NoFile, ProfilePath);

        // If a .bak already exists, append a timestamp so as not to overwrite it
        string backupPath = ProfilePath + ".bak";
        if (File.Exists(backupPath))
        {
            string timestamp = Now().ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            backupPath = ProfilePath + $".{timestamp}.bak";
        }

        File.Move(ProfilePath, backupPath);

        return string.Format(Strings.Profile_Repair_Done, backupPath);
    }
}

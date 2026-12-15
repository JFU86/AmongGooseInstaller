namespace AmongGooseInstaller.Core.Profiles;

/// <summary>Result of the profile check before starting a mod.</summary>
public sealed class ProfileCheck
{
    public bool Mismatch { get; set; }              // profile probably comes from a newer game version
    public string? ProfileVersion { get; set; }     // game version that last wrote the profile
    public string? ProfileSource { get; set; }      // name of the game or mod behind it
    public string? ModVersion { get; set; }         // game version of the mod that is to be started
    public string? ModName { get; set; }
}

public enum ProfilePlanKind
{
    Fits,         // active profile fits (or the game creates a new one)
    Upgrade,      // active profile is older, the newer game converts it itself
    Switch,       // put in the saved profile
    NewProfile,   // no matching profile saved, the game is to create a new one
    Unknown,      // format of the profile or of the game version unknown
}

/// <summary>What should happen with the profile before starting a mod (pure planning, without changes).</summary>
public sealed class ProfilePlan
{
    public ProfilePlanKind Kind { get; set; }
    public int? ActiveFormat { get; set; }          // null: no profile present or not readable
    public int? NeededFormat { get; set; }          // null: not known for this game version
    public bool Temporary { get; set; }             // switch back after the game
    public bool NeedsConfirmation { get; set; }     // ask first (new profile instead of the existing one)
    public string? SourcePath { get; set; }         // profile that is put in
    public bool FromBackup { get; set; }            // source is a .bak file
}

/// <summary>Remembers the state before a game start until the game has ended.</summary>
public sealed class ProfileSession
{
    public required ProfilePlan Plan { get; set; }
    public string? GameVersion { get; set; }
    public string? HashBefore { get; set; }
    public int? FormatBefore { get; set; }
    public bool Swapped { get; set; }               // is switched back after the game
}

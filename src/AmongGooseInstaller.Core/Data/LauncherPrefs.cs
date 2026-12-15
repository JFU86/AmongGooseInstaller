namespace AmongGooseInstaller.Core.Data;

/// <summary>Small remembered preferences of the player (chosen in the welcome dialog or on the Install tab).</summary>
public sealed class LauncherPrefs(LauncherData data)
{
    private string ModShortcutPath => data.PathFor("mod-shortcut.txt");

    /// <summary>Default for "Desktop-Symbol anlegen" when installing a mod (without a choice: on).</summary>
    public bool ModShortcut
    {
        get
        {
            try { return !File.Exists(ModShortcutPath) || File.ReadAllText(ModShortcutPath).Trim() != "0"; }
            catch { return true; }
        }
        set
        {
            try
            {
                if (value) { if (File.Exists(ModShortcutPath)) File.Delete(ModShortcutPath); }
                else File.WriteAllText(ModShortcutPath, "0");
            }
            catch
            {
                // only a preference - ignore write errors silently
            }
        }
    }

    /// <summary>
    /// Language chosen in the settings ("de" or "en", file <c>language.txt</c>); null until chosen. Read without
    /// creating the data folder, because the language is needed before <see cref="LauncherData.Initialize"/>.
    /// </summary>
    public string? Language
    {
        get
        {
            try
            {
                string path = Path.Combine(data.Directory, LanguageFile);
                if (!File.Exists(path)) return null;
                string text = File.ReadAllText(path).Trim();
                return Text.UiLanguage.IsKnown(text) ? text : null;
            }
            catch { return null; }
        }
        set
        {
            try
            {
                if (Text.UiLanguage.IsKnown(value)) File.WriteAllText(data.PathFor(LanguageFile), value);
            }
            catch
            {
                // only a preference - ignore write errors silently
            }
        }
    }

    public const string LanguageFile = "language.txt";
}

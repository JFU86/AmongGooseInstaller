using System.Globalization;
using System.Runtime.InteropServices;

namespace AmongGooseInstaller.Core.Text;

/// <summary>
/// Language of the user interface: German or English. The app runs with <c>InvariantGlobalization</c>, so there is no
/// system culture; the language comes from <c>language.txt</c> (<see cref="Data.LauncherPrefs.Language"/>) and, on the very
/// first start, from the Windows display language. <see cref="Apply"/> sets <see cref="Strings.Culture"/>.
/// </summary>
public static partial class UiLanguage
{
    public const string German = "de";
    public const string English = "en";

    /// <summary>Language code in use: <see cref="German"/> or <see cref="English"/>.</summary>
    public static string Current { get; private set; } = English;

    public static bool IsGerman => Current == German;

    /// <summary>Only "de" and "en" are known; anything else is not a language of the launcher.</summary>
    public static bool IsKnown(string? code) => code is German or English;

    /// <summary>Makes <paramref name="code"/> the language of all texts; an unknown code counts as English.</summary>
    public static void Apply(string? code)
    {
        Current = code == German ? German : English;
        Strings.Culture = Current == German ? new CultureInfo(German) : CultureInfo.InvariantCulture;
    }

    /// <summary>Language of the first start: German if the Windows display language is German, otherwise English.</summary>
    public static string Detect()
    {
        if (!OperatingSystem.IsWindows()) return FromLocale(Environment.GetEnvironmentVariable);
        try
        {
            // LANGID: the low ten bits are the primary language (0x07 = German)
            return (GetUserDefaultUILanguage() & 0x3FF) == 0x07 ? German : English;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return English;
        }
    }

    /// <summary>Language from the locale variables, e.g. LANG=de_DE.UTF-8; the first one set decides.</summary>
    internal static string FromLocale(Func<string, string?> variable)
    {
        string? locale = new[] { "LC_ALL", "LC_MESSAGES", "LANG" }.Select(variable).FirstOrDefault(v => !string.IsNullOrEmpty(v));
        return locale != null && locale.StartsWith("de", StringComparison.OrdinalIgnoreCase) ? German : English;
    }

    /// <summary>The stored language if there is one, otherwise the detected one.</summary>
    public static string Choose(string? stored) => IsKnown(stored) ? stored! : Detect();

    [LibraryImport("kernel32.dll")]
    private static partial ushort GetUserDefaultUILanguage();
}

using System.Globalization;
using System.Text.RegularExpressions;
using AmongGooseInstaller.App.Startup;
using AmongGooseInstaller.Core.Data;
using AmongGooseInstaller.Core.Mods;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.Tests.Core;

/// <summary>Strings table (English and German), language choice, number format and the optional English feed text.</summary>
[Collection(EnvironmentCollection.Name)]
public class LanguageTests
{
    private static readonly CultureInfo English = CultureInfo.InvariantCulture;
    private static readonly CultureInfo German = new("de");

    /// <summary>Keys of the table, read through the resource manager (the neutral file lists all of them).</summary>
    private static List<string> Keys() =>
        [.. typeof(Strings).GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .Where(p => p.PropertyType == typeof(string) && p.Name != nameof(Strings.Culture))
            .Select(p => p.Name)];

    [Fact]
    public void Every_Text_Exists_In_Both_Languages_And_Is_Not_Empty()
    {
        var keys = Keys();
        Assert.True(keys.Count > 500, keys.Count.ToString());
        var problems = new List<string>();
        foreach (string key in keys)
        {
            string? en = Strings.ResourceManager.GetString(key, English);
            string? de = Strings.ResourceManager.GetString(key, German);
            if (string.IsNullOrWhiteSpace(en)) problems.Add($"{key}: English empty");
            if (string.IsNullOrWhiteSpace(de)) problems.Add($"{key}: German empty");
        }
        Assert.Empty(problems);
    }

    [Fact]
    public void German_File_Has_Exactly_The_Keys_Of_The_English_File()
    {
        // Strings.Culture decides which file answers; read the German one through its culture explicitly
        var resources = Strings.ResourceManager;
        var german = resources.GetResourceSet(German, true, false) ?? throw new InvalidOperationException("no German set");
        var english = resources.GetResourceSet(English, true, false) ?? throw new InvalidOperationException("no English set");
        var de = german.Cast<System.Collections.DictionaryEntry>().Select(e => (string)e.Key).Order().ToList();
        var en = english.Cast<System.Collections.DictionaryEntry>().Select(e => (string)e.Key).Order().ToList();
        Assert.Equal(en, de);
    }

    [Fact]
    public void Both_Languages_Use_The_Same_Placeholders_And_Line_Breaks()
    {
        var problems = new List<string>();
        foreach (string key in Keys())
        {
            string en = Strings.ResourceManager.GetString(key, English)!;
            string de = Strings.ResourceManager.GetString(key, German)!;
            var a = Regex.Matches(en, @"\{\d+[^}]*\}").Select(m => m.Value).Order().ToList();
            var b = Regex.Matches(de, @"\{\d+[^}]*\}").Select(m => m.Value).Order().ToList();
            if (!a.SequenceEqual(b)) problems.Add($"{key}: placeholders {string.Join(",", a)} / {string.Join(",", b)}");
            if (en.Count(c => c == '\n') != de.Count(c => c == '\n')) problems.Add($"{key}: line breaks differ");
        }
        Assert.Empty(problems);
    }

    [Fact]
    public void English_Table_Holds_English_And_German_Table_Holds_German()
    {
        Assert.Equal("Cancel", Strings.ResourceManager.GetString(nameof(Strings.Dialog_Cancel), English));
        Assert.Equal("Abbrechen", Strings.ResourceManager.GetString(nameof(Strings.Dialog_Cancel), German));
    }

    [Fact]
    public void Apply_Switches_Strings_And_Number_Format_And_An_Unknown_Code_Counts_As_English()
    {
        try
        {
            UiLanguage.Apply("en");
            Assert.Equal("Cancel", Strings.Dialog_Cancel);
            Assert.Equal("1.4 GB", PlayerFormat.DownloadSize(1503238553));
            Assert.Equal("about 3 minutes left", PlayerFormat.Remaining(180));
            Assert.Equal("about 1 minute left", PlayerFormat.Remaining(70));
            UiLanguage.Apply("fr");
            Assert.Equal("en", UiLanguage.Current);
            UiLanguage.Apply("de");
            Assert.Equal("Abbrechen", Strings.Dialog_Cancel);
            Assert.Equal("1,4 GB", PlayerFormat.DownloadSize(1503238553));
            Assert.Equal("noch etwa 3 Minuten", PlayerFormat.Remaining(180));
        }
        finally
        {
            UiLanguage.Apply(UiLanguage.German);
        }
    }

    [Fact]
    public void Choose_Takes_The_Stored_Language_And_Otherwise_The_Detected_One()
    {
        Assert.Equal("de", UiLanguage.Choose("de"));
        Assert.Equal("en", UiLanguage.Choose("en"));
        Assert.Contains(UiLanguage.Choose(null), new[] { "de", "en" });
        Assert.Contains(UiLanguage.Choose("xx"), new[] { "de", "en" });
        Assert.Contains(UiLanguage.Detect(), new[] { "de", "en" });
    }

    [Fact]
    public void Language_Preference_Is_Remembered_In_language_txt_And_Read_Without_Creating_The_Folder()
    {
        using var temp = new TempFolder();
        string dir = Path.Combine(temp.Path, "Data");
        var prefs = new LauncherPrefs(new LauncherData(dir, temp.Path));

        Assert.Null(prefs.Language);
        Assert.False(Directory.Exists(dir));   // reading at the start must not create the data folder

        prefs.Language = "en";
        Assert.Equal("en", prefs.Language);
        Assert.Equal("en", File.ReadAllText(Path.Combine(dir, "language.txt")));

        prefs.Language = "klingon";   // unknown: not written
        Assert.Equal("en", prefs.Language);

        File.WriteAllText(Path.Combine(dir, "language.txt"), "  de \r\n");
        Assert.Equal("de", prefs.Language);
        File.WriteAllText(Path.Combine(dir, "language.txt"), "??");
        Assert.Null(prefs.Language);
    }

    [Fact]
    public void Restart_Argument_Waits_For_The_Previous_Launcher_Only_In_First_Place()
    {
        var plan = StartPlan.Decide(["--restart", "4242"]);
        Assert.Equal(StartMode.Window, plan.Mode);
        Assert.True(plan.Restart);
        Assert.False(plan.AfterSetup);
        Assert.Equal(StartPlan.AfterSetupMutexWaitMs, plan.MutexWaitMs);
        Assert.Equal(WithoutMutex.ClaimLater, plan.WhenMutexTaken(["--restart", "4242"], () => false));

        Assert.False(StartPlan.Decide(["--Restart", "1"]).Restart);
        Assert.False(StartPlan.Decide(["--launch", "TOR", "--restart", "1"]).Restart);
        Assert.Equal(0, StartPlan.Decide([]).MutexWaitMs);
    }

    [Fact]
    public void Guide_Follows_The_Language_And_Falls_Back_To_The_Other()
    {
        ModVersion both = new() { Name = "A 1", Folder = "A", Drive = "x", GuideDe = "de", GuideEn = "en" };
        ModVersion german = new() { Name = "A 1", Folder = "A", Drive = "x", GuideDe = "de" };
        ModVersion english = new() { Name = "A 1", Folder = "A", Drive = "x", GuideEn = "en" };
        ModVersion none = new() { Name = "A 1", Folder = "A", Drive = "x" };
        ModVersion[] all = [both, german, english, none];
        try
        {
            UiLanguage.Apply("de");
            Assert.Equal(["de", "de", "en", null], all.Select(v => v.LocalizedGuide));
            UiLanguage.Apply("en");
            Assert.Equal(["en", "de", "en", null], all.Select(v => v.LocalizedGuide));
        }
        finally
        {
            UiLanguage.Apply(UiLanguage.German);
        }
    }

    [Fact]
    public void Link_Shows_The_Line_Of_The_Language_And_Falls_Back_To_The_Other()
    {
        const string json = """
            { "entries": [
              { "kind": "link", "name": "Saloon", "text_de": "Deutsch", "text_en": "English", "url": "https://shadowsaloon.net" },
              { "kind": "link", "name": "Only German", "text_de": "Nur Deutsch", "url": "https://example.org" },
              { "kind": "link", "name": "Only English", "text_en": "Only English", "url": "https://example.org/e" },
              { "kind": "link", "name": "Bad English", "text_de": "Text", "text_en": 5, "url": "https://example.org/b" }
            ] }
            """;
        var links = ModCatalog.Parse(json).Links;
        Assert.Equal(4, links.Count);   // a text_en of the wrong kind does not drop the link
        try
        {
            UiLanguage.Apply("de");
            Assert.Equal(["Deutsch", "Nur Deutsch", "Only English", "Text"], links.Select(l => l.LocalizedText));
            UiLanguage.Apply("en");
            Assert.Equal(["English", "Nur Deutsch", "Only English", "Text"], links.Select(l => l.LocalizedText));
        }
        finally
        {
            UiLanguage.Apply(UiLanguage.German);
        }
    }
}

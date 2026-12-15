using AmongGooseInstaller.App.Services;
using AmongGooseInstaller.App.ViewModels;
using AmongGooseInstaller.Core.Text;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace AmongGooseInstaller.Tests.Views;

/// <summary>The English interface: main window, settings, a dialog, and the language switch with its restart.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
[Collection(EnvironmentCollection.Name)]
public class EnglishViewTests
{
    private static void InEnglish(Action test)
    {
        try
        {
            UiLanguage.Apply(UiLanguage.English);
            test();
        }
        finally
        {
            UiLanguage.Apply(UiLanguage.German);
        }
    }

    [AvaloniaFact]
    public void Version_Picker_Tag_Follows_The_Language()
    {
        static string TagIn(string language)
        {
            UiLanguage.Apply(language);
            var item = new ComboBoxItem
            {
                Theme = Styles.StylePreview.Theme("VersionItemContainer"),
                Content = Styles.StylePreview.Version("The Other Roles 4.8.1", "2026-12-01", true),
                ContentTemplate = Styles.StylePreview.Resource<Avalonia.Controls.Templates.IDataTemplate>("VersionItemTemplate"),
            };
            var window = new Window { Content = item };
            window.Show();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            string text = ViewScene.All<TextBlock>(window).Single(t => t.Classes.Contains("TagText")).Text!;
            window.Close();
            return text;
        }

        InEnglish(() => Assert.Equal("INSTALLED", TagIn(UiLanguage.English)));
        Assert.Equal("INSTALLIERT", TagIn(UiLanguage.German));
    }

    [AvaloniaFact]
    public void Main_Window_Speaks_English()
    {
        InEnglish(() =>
        {
            BindingErrors.Start();
            using var s = new ViewScene().WithRows().Show();
            Assert.Equal("Play", ViewScene.NameOf(s.Find<RadioButton>("TabPlay")));
            Assert.Equal("Install", ViewScene.NameOf(s.Find<RadioButton>("TabInstall")));
            var rows = ViewScene.All<AmongGooseInstaller.App.Views.ModRowView>(s.Window).ToList();
            Assert.Equal("UPDATE AVAILABLE", ViewScene.FindIn<TextBlock>(rows[1], "StatusTagText").Text);
            Assert.Equal("NOT INSTALLED", ViewScene.FindIn<TextBlock>(rows[3], "StatusTagText").Text);
            Assert.Equal("Open Shadow Saloon in the browser", ViewScene.NameOf(s.Find<Button>("OpenLinkButton")));
            ViewShots.Save(s.Window, "90-en-play", "English: Play tab");

            s.Click(s.Find<RadioButton>("TabInstall"));
            ViewScene.Pump(3);
            ViewShots.Save(s.Window, "91-en-install", "English: Install tab");
            BindingErrors.AssertNone();
        });
    }

    [AvaloniaFact]
    public void Settings_Speak_English_And_Mark_The_Chosen_Language()
    {
        InEnglish(() =>
        {
            BindingErrors.Start();
            using var s = new ViewScene().WithRows().Show();
            s.Window.Header.SettingsButton.Focus(NavigationMethod.Tab);
            s.Key(Key.Enter);
            Assert.True(Styles.StylePreview.PumpUntil(() => s.Visible("SettingsCard"), 5000), "Settings not open");
            ViewScene.Pump(5);
            Assert.Equal("Done", ViewScene.NameOf(s.Find<Button>("SettingsDone")));
            Assert.Equal("Version 2.0.0 · Changes apply immediately.", s.Find<TextBlock>("SettingsVersion").Text);
            Assert.Equal("English", ViewScene.NameOf(s.Find<Button>("SettingsLanguageEnglish")));
            Assert.Equal("✔ English", (string?)s.Find<Button>("SettingsLanguageEnglish").Content);
            Assert.Equal("Deutsch", (string?)s.Find<Button>("SettingsLanguageGerman").Content);
            ViewShots.Save(s.Window, "92-en-settings", "English: Settings");
            BindingErrors.AssertNone();
        });
    }

    [AvaloniaFact]
    public void A_Dialog_Speaks_English()
    {
        InEnglish(() =>
        {
            BindingErrors.Start();
            using var s = new ViewScene().WithRows().Show();
            _ = s.Main.Dialogs.ShowRepairAsync("The Other Roles", true, @"C:\Temp\store");
            ViewScene.Pump(5);
            var dialog = s.Main.Dialogs.Current!;
            Assert.Equal("Repair the profile for The Other Roles?", dialog.Title);
            Assert.Equal("Cancel", dialog.CancelText);
            Assert.Equal("Repair profile", dialog.PrimaryText);
            ViewShots.Save(s.Window, "93-en-dialog", "English: dialog");
            s.Main.Dialogs.Close(0);
            BindingErrors.AssertNone();
        });
    }

    [AvaloniaFact]
    public void Choosing_A_Language_Remembers_It_And_Restarts_On_Yes()
    {
        using var s = new ViewScene().WithRows().Show();
        var settings = s.Main.Settings;
        ViewScene.Run(settings.OpenAsync());
        Assert.Equal("de", settings.ChosenLanguage);

        // Choosing the language in use does nothing
        settings.ChooseLanguageCommand.Execute("de");
        ViewScene.Pump();
        Assert.False(s.Main.Dialogs.IsOpen);
        Assert.Null(s.Test.Core.Prefs.Language);

        settings.ChooseLanguageCommand.Execute("en");
        Assert.True(Styles.StylePreview.PumpUntil(() => s.Main.Dialogs.IsOpen, 3000));
        Assert.Equal("en", s.Test.Core.Prefs.Language);
        Assert.Equal("✔ English", settings.LanguageEnglishText);
        Assert.False(settings.IsOpen);
        Assert.Equal("Jetzt neu starten?", s.Main.Dialogs.Current!.Title);

        s.Main.Dialogs.Close(2);
        Assert.True(Styles.StylePreview.PumpUntil(() => s.Test.SelfReplace.Started.Count == 1, 3000));
        Assert.EndsWith("--restart 4242|" + Path.GetDirectoryName(s.Test.Paths.ExecutablePath), s.Test.SelfReplace.Started[0].Replace(s.Test.Paths.ExecutablePath + "|", ""));
    }

    [AvaloniaFact]
    public void Choosing_A_Language_And_Saying_Later_Only_Remembers_It()
    {
        using var s = new ViewScene().WithRows().Show();
        ViewScene.Run(s.Main.Settings.OpenAsync());
        s.Main.Settings.ChooseLanguageCommand.Execute("en");
        Assert.True(Styles.StylePreview.PumpUntil(() => s.Main.Dialogs.IsOpen, 3000));
        s.Main.Dialogs.Close(0);
        ViewScene.Pump(5);
        Assert.Empty(s.Test.SelfReplace.Started);
        Assert.Equal("en", s.Test.Core.Prefs.Language);
        Assert.Equal("Die neue Sprache gilt beim nächsten Start des Launchers.", s.Main.Status.Message);
    }
}

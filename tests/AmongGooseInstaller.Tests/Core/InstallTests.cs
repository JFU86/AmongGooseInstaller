using System.IO.Compression;
using System.Text;
using AmongGooseInstaller.Core.Launcher;
using AmongGooseInstaller.Core.Mods;
using AmongGooseInstaller.Core.Net;
using AmongGooseInstaller.Core.Platform;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.Tests.Core;

/// <summary>Install, reinstall, remove and set up in the test folder, download from 127.0.0.1.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public class InstallTests
{
    private const string Folder = "Among Us The Other Roles GMIA";
    private static readonly ModVersion Gmia = new() { Name = Folder + " 1.4.1", Folder = Folder, Drive = "install-gmia-141-zip", Date = "2026-07-11" };

    /// <summary>ZIP like the real mods: one parent folder with Among Us.exe, names without UTF-8 flag.</summary>
    private static byte[] ModZip(string marker)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true, ModFiles.LegacyEntryNameEncoding))
        {
            void Add(string name, string text)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open());
                w.Write(text);
            }
            Add(Folder + "/Among Us.exe", "exe " + marker);
            Add(Folder + "/BepInEx/plugins/Mod.dll", "dll " + marker);
            Add(Folder + "/BepInEx/config/mod.cfg", "neu " + marker);
            Add(Folder + "/Liesmich Ä.txt", "ä");
        }
        return ms.ToArray();
    }

    private static (TestCore Core, LocalHttpServer Server) Setup(Func<ReceivedRequest, Reply> respond)
    {
        var server = new LocalHttpServer(respond);
        var core = new TestCore(driveBase: server.BaseUrl + "/drive", feedBase: server.BaseUrl + "/feed");
        File.WriteAllText(core.Paths.ExecutablePath, "launcher");
        return (core, server);
    }

    [Fact]
    public void Install_Puts_The_Mod_In_The_Chosen_Folder_With_Shortcut_And_State()
    {
        var (core, server) = Setup(_ => Reply.Ok(ModZip("1")));
        using var _ = core;
        using var __ = server;
        string root = Path.Combine(core.Root, "Mods Ä");
        var reports = new List<(int Percent, string Status)>();
        var installer = new ModInstaller(core.Core, Gmia,
                                         new SyncProgress(reports.Add), createShortcut: true, root: root);

        installer.InstallMod();

        string dir = Path.Combine(root, Folder);
        Assert.Equal("exe 1", File.ReadAllText(Path.Combine(dir, "Among Us.exe")));   // parent folder resolved
        Assert.True(File.Exists(Path.Combine(dir, "Liesmich Ä.txt")));
        Assert.Equal([5, 10, 60, 80, 92, 97, 100], reports.Select(r => r.Percent).Where(p => p is 5 or 60 or 80 or 92 or 97 or 100 || p == 10).Distinct());
        Assert.Equal($"✔ {Gmia.Name} ist installiert.{ModInstaller.DetailsMark}{dir}", reports[^1].Status);
        Assert.Contains(reports, r => r.Status.StartsWith($"{Gmia.Name} wird heruntergeladen …\n", StringComparison.Ordinal));

        var state = core.Core.State.Get(Folder)!;
        Assert.Equal(root, state.Root);
        Assert.Equal(Folder, state.Mod);
        Assert.Equal(dir, core.Core.Steam.FindModFolder(Folder));

        var link = core.Platform.Shortcuts.Read(Path.Combine(core.Paths.DesktopDirectory, Folder + ".lnk"));
        Assert.True(link.SameAs(new ShortcutInfo(core.Paths.ExecutablePath, $"--launch \"{Folder}\"",
            Path.GetDirectoryName(core.Paths.ExecutablePath)!, Folder, Path.Combine(dir, "Among Us.exe"), 0), StringComparison.OrdinalIgnoreCase), link.ToString());
        Assert.Empty(Directory.GetDirectories(core.Paths.TempDirectory));   // working folder gone again
    }

    [Fact]
    public void Reinstall_Replaces_Files_But_Keeps_The_Mod_Settings()
    {
        int round = 0;
        var (core, server) = Setup(_ => Reply.Ok(ModZip((++round).ToString(System.Globalization.CultureInfo.InvariantCulture))));
        using var _ = core;
        using var __ = server;
        string root = Path.Combine(core.Root, "Mods");
        new ModInstaller(core.Core, Gmia, null, createShortcut: false, root: root).InstallMod();
        string dir = Path.Combine(root, Folder);
        File.WriteAllText(Path.Combine(dir, "BepInEx", "config", "mod.cfg"), "meine Einstellung");
        File.WriteAllText(Path.Combine(dir, "übrig.txt"), "alt");

        var reports = new List<(int Percent, string Status)>();
        new ModInstaller(core.Core, Gmia, new SyncProgress(reports.Add)).ReinstallMod();

        Assert.Equal("exe 2", File.ReadAllText(Path.Combine(dir, "Among Us.exe")));
        Assert.Equal("meine Einstellung", File.ReadAllText(Path.Combine(dir, "BepInEx", "config", "mod.cfg")));
        Assert.False(File.Exists(Path.Combine(dir, "übrig.txt")));
        Assert.Empty(Directory.GetDirectories(root, "*.alt-*"));
        Assert.Equal($"✔ {Gmia.Name} wurde neu installiert.{ModInstaller.DetailsMark}{dir}", reports[^1].Status);
        Assert.Equal(root, core.Core.State.Get(Folder)!.Root);   // location stays
    }

    [Fact]
    public void Reinstall_Stops_While_The_Game_Runs()
    {
        var (core, server) = Setup(_ => Reply.Ok(ModZip("1")));
        using var _ = core;
        using var __ = server;
        string root = Path.Combine(core.Root, "Mods");
        new ModInstaller(core.Core, Gmia, null, createShortcut: false, root: root).InstallMod();
        core.Game.Running = true;

        var ex = Assert.Throws<PlainException>(() => new ModInstaller(core.Core, Gmia, null).ReinstallMod());
        Assert.Equal("Among Us läuft noch. Schließe das Spiel und versuche es noch einmal. Deine Mod wurde nicht verändert.", ex.Message);
        Assert.Equal("exe 1", File.ReadAllText(Path.Combine(root, Folder, "Among Us.exe")));
    }

    [Fact]
    public void Reinstall_Stops_While_A_File_Is_Open()
    {
        // ModInstaller.cs:172-176: the old folder cannot be moved aside → InUse, nothing changed
        int round = 0;
        var (core, server) = Setup(_ => Reply.Ok(ModZip((++round).ToString(System.Globalization.CultureInfo.InvariantCulture))));
        using var _ = core;
        using var __ = server;
        string root = Path.Combine(core.Root, "Mods");
        new ModInstaller(core.Core, Gmia, null, createShortcut: false, root: root).InstallMod();
        string dir = Path.Combine(root, Folder);
        File.WriteAllText(Path.Combine(dir, "BepInEx", "config", "mod.cfg"), "meine Einstellung");

        PlainException ex;
        using (new FileStream(Path.Combine(dir, "Among Us.exe"), FileMode.Open, FileAccess.Read, FileShare.Read))
            ex = Assert.Throws<PlainException>(() => new ModInstaller(core.Core, Gmia, null).ReinstallMod());

        Assert.Equal("Die Mod ist gerade geöffnet. Schließe Among Us und offene Ordnerfenster und versuche es noch einmal. Deine Mod wurde nicht verändert.", ex.Message);
        Assert.Equal(dir, ex.Details);
        Assert.Equal("exe 1", File.ReadAllText(Path.Combine(dir, "Among Us.exe")));
        Assert.Equal("meine Einstellung", File.ReadAllText(Path.Combine(dir, "BepInEx", "config", "mod.cfg")));
        Assert.Empty(Directory.GetDirectories(root, "*.alt-*"));
        Assert.Empty(Directory.GetDirectories(core.Paths.TempDirectory));   // working folder cleaned up
        Assert.Equal(2, round);   // the new version had already been downloaded
    }

    [Fact]
    public void Archive_Without_Game_Is_Incomplete_And_Changes_Nothing()
    {
        int round = 0;
        var (core, server) = Setup(_ => ++round == 1 ? Reply.Ok(ModZip("1")) : Reply.Ok(EmptyZip()));
        using var _ = core;
        using var __ = server;
        string root = Path.Combine(core.Root, "Mods");
        new ModInstaller(core.Core, Gmia, null, createShortcut: false, root: root).InstallMod();

        var ex = Assert.Throws<PlainException>(() => new ModInstaller(core.Core, Gmia, null).ReinstallMod());
        Assert.Equal("Die heruntergeladene Mod ist unvollständig. " + PlainError.Report + " Deine Mod wurde nicht verändert.", ex.Message);
        Assert.Equal("Im Archiv fehlt Among Us.exe.", ex.Details);
    }

    private static byte[] EmptyZip()
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        using (var w = new StreamWriter(zip.CreateEntry("x.txt").Open())) w.Write("x");
        return ms.ToArray();
    }

    [Fact]
    public void Cancel_Before_The_Point_Of_No_Return_Leaves_No_Folder()
    {
        var (core, server) = Setup(_ => new Reply { Chunks = LocalHttpServer.Split(ModZip("1"), 3), HangAfter = 1 });
        using var _ = core;
        using var __ = server;
        string root = Path.Combine(core.Root, "Mods");
        var work = new WorkCancel();
        var installer = new ModInstaller(core.Core, Gmia,
            new SyncProgress(r => { if (r.Item1 >= 10) work.TryCancel(); }), createShortcut: false, root: root, cancel: work);

        Assert.ThrowsAny<OperationCanceledException>(() => installer.InstallMod());
        Assert.False(Directory.Exists(Path.Combine(root, Folder)));
        Assert.Null(core.Core.State.Get(Folder));
    }

    [Fact]
    public void Replace_Renamed_Moves_Folder_Shortcut_And_State()
    {
        var (core, server) = Setup(_ => Reply.Ok(ModZip("neu")));
        using var _ = core;
        using var __ = server;
        string root = Path.Combine(core.Root, "Mods");
        var old = new ModVersion { Name = Folder + " 1.4.0", Folder = Folder, Drive = "install-gmia-140-zip" };
        new ModInstaller(core.Core, old, null, createShortcut: true, folder: ModInstaller.NumberedFolder(old), root: root).InstallMod();
        core.Core.State.Select(Folder, ModInstaller.NumberedFolder(old));

        new ModInstaller(core.Core, Gmia, null, folder: ModInstaller.NumberedFolder(Gmia)).ReplaceRenamed(ModInstaller.NumberedFolder(old));

        string newDir = Path.Combine(root, Folder + " 1.4.1");
        Assert.True(File.Exists(Path.Combine(newDir, "Among Us.exe")));
        Assert.False(Directory.Exists(Path.Combine(root, Folder + " 1.4.0")));
        Assert.Null(core.Core.State.Get(Folder + " 1.4.0"));
        var moved = core.Core.State.Get(Folder + " 1.4.1")!;
        Assert.True(moved.Selected);
        Assert.Equal(root, moved.Root);
        Assert.False(File.Exists(Path.Combine(core.Paths.DesktopDirectory, Folder + " 1.4.0.lnk")));
        Assert.True(File.Exists(Path.Combine(core.Paths.DesktopDirectory, Folder + " 1.4.1.lnk")));
    }

    /// <summary>At 80 % (right before copying) locks the extracted Mod.dll so that copying fails midway.</summary>
    private sealed class LockSourceAt80(TestCore core, List<(int Percent, string Status)>? reports = null) : IProgress<(int percent, string status)>, IDisposable
    {
        private FileStream? _lock;

        public void Report((int percent, string status) value)
        {
            reports?.Add(value);
            if (value.percent != 80 || _lock != null) return;
            string dll = Directory.GetFiles(core.Paths.TempDirectory, "Mod.dll", SearchOption.AllDirectories).Single();
            _lock = new FileStream(dll, FileMode.Open, FileAccess.Read, FileShare.None);
        }

        public void Dispose() => _lock?.Dispose();
    }

    [Fact]
    public void Reinstall_Rolls_Back_To_The_Old_Folder_When_Copying_Fails()
    {
        int round = 0;
        var (core, server) = Setup(_ => Reply.Ok(ModZip((++round).ToString(System.Globalization.CultureInfo.InvariantCulture))));
        using var _ = core;
        using var __ = server;
        string root = Path.Combine(core.Root, "Mods");
        new ModInstaller(core.Core, Gmia, null, createShortcut: false, root: root).InstallMod();
        string dir = Path.Combine(root, Folder);
        File.WriteAllText(Path.Combine(dir, "BepInEx", "config", "mod.cfg"), "meine Einstellung");

        using var progress = new LockSourceAt80(core);
        var ex = Assert.Throws<PlainException>(() => new ModInstaller(core.Core, Gmia, progress).ReinstallMod());
        progress.Dispose();

        Assert.Equal("Die neuen Dateien ließen sich nicht kopieren. Die alte Version ist wiederhergestellt. " +
                     "Eine Datei ist gerade geöffnet. Schließe Among Us und offene Ordnerfenster und versuche es noch einmal.", ex.Message);
        Assert.Equal(dir, ex.Details);
        Assert.Equal("exe 1", File.ReadAllText(Path.Combine(dir, "Among Us.exe")));   // old version restored
        Assert.Equal("meine Einstellung", File.ReadAllText(Path.Combine(dir, "BepInEx", "config", "mod.cfg")));
        Assert.Empty(Directory.GetDirectories(root, "*.alt-*"));
    }

    [Fact]
    public void Replace_Renamed_Stops_While_A_File_Is_Open()
    {
        var (core, server) = Setup(_ => Reply.Ok(ModZip("neu")));
        using var _ = core;
        using var __ = server;
        string root = Path.Combine(core.Root, "Mods");
        var old = new ModVersion { Name = Folder + " 1.4.0", Folder = Folder, Drive = "install-gmia-140-zip" };
        new ModInstaller(core.Core, old, null, createShortcut: false, folder: ModInstaller.NumberedFolder(old), root: root).InstallMod();
        string oldDir = Path.Combine(root, Folder + " 1.4.0");

        PlainException ex;
        using (new FileStream(Path.Combine(oldDir, "Among Us.exe"), FileMode.Open, FileAccess.Read, FileShare.Read))
            ex = Assert.Throws<PlainException>(() =>
                new ModInstaller(core.Core, Gmia, null, folder: ModInstaller.NumberedFolder(Gmia)).ReplaceRenamed(ModInstaller.NumberedFolder(old)));

        Assert.Equal("Die Mod ist gerade geöffnet. Schließe Among Us und offene Ordnerfenster und versuche es noch einmal. Deine Mod wurde nicht verändert.", ex.Message);
        Assert.Equal(oldDir, ex.Details);
        Assert.True(Directory.Exists(oldDir));
        Assert.False(Directory.Exists(Path.Combine(root, Folder + " 1.4.1")));
        Assert.NotNull(core.Core.State.Get(Folder + " 1.4.0"));
    }

    [Fact]
    public void Replace_Renamed_Renames_Back_When_Copying_Fails()
    {
        var (core, server) = Setup(_ => Reply.Ok(ModZip("neu")));
        using var _ = core;
        using var __ = server;
        string root = Path.Combine(core.Root, "Mods");
        var old = new ModVersion { Name = Folder + " 1.4.0", Folder = Folder, Drive = "install-gmia-140-zip" };
        new ModInstaller(core.Core, old, null, createShortcut: false, folder: ModInstaller.NumberedFolder(old), root: root).InstallMod();
        string oldDir = Path.Combine(root, Folder + " 1.4.0");

        using var progress = new LockSourceAt80(core);
        var ex = Assert.Throws<PlainException>(() =>
            new ModInstaller(core.Core, Gmia, progress, folder: ModInstaller.NumberedFolder(Gmia)).ReplaceRenamed(ModInstaller.NumberedFolder(old)));
        progress.Dispose();

        Assert.Equal("Die neuen Dateien ließen sich nicht vollständig kopieren. Die alte Version ist noch da. " +
                     "Eine Datei ist gerade geöffnet. Schließe Among Us und offene Ordnerfenster und versuche es noch einmal.", ex.Message);
        Assert.Equal("Ordner zurückbenannt: " + oldDir, ex.Details);
        Assert.True(Directory.Exists(oldDir));
        Assert.False(Directory.Exists(Path.Combine(root, Folder + " 1.4.1")));
        Assert.NotNull(core.Core.State.Get(Folder + " 1.4.0"));   // state unchanged
        Assert.Null(core.Core.State.Get(Folder + " 1.4.1"));
    }

    [Fact]
    public void Install_Of_An_Extra_Copy_Takes_Over_The_Mod_Settings()
    {
        var (core, server) = Setup(_ => Reply.Ok(ModZip("neu")));
        using var _ = core;
        using var __ = server;
        string root = Path.Combine(core.Root, "Mods");
        var old = new ModVersion { Name = Folder + " 1.4.0", Folder = Folder, Drive = "install-gmia-140-zip" };
        new ModInstaller(core.Core, old, null, createShortcut: false, root: root).InstallMod();
        File.WriteAllText(Path.Combine(root, Folder, "BepInEx", "config", "mod.cfg"), "meine Einstellung");
        File.WriteAllText(Path.Combine(root, Folder, "BepInEx", "config", "eigene.cfg"), "nur alt");

        var reports = new List<(int Percent, string Status)>();
        new ModInstaller(core.Core, Gmia, new SyncProgress(reports.Add), createShortcut: false,
                         folder: ModInstaller.NumberedFolder(Gmia), root: root).InstallMod(configFrom: Folder);

        string config = Path.Combine(root, Folder + " 1.4.1", "BepInEx", "config");
        Assert.Equal("meine Einstellung", File.ReadAllText(Path.Combine(config, "mod.cfg")));   // old setting wins
        Assert.Equal("nur alt", File.ReadAllText(Path.Combine(config, "eigene.cfg")));
        Assert.Contains((88, "Fast fertig …"), reports);
        Assert.Equal("meine Einstellung", File.ReadAllText(Path.Combine(root, Folder, "BepInEx", "config", "mod.cfg")));   // source stays

        // Without an existing source: nothing taken over, no error
        new ModInstaller(core.Core, Gmia, null, createShortcut: false, folder: "Dritte Kopie", root: root).InstallMod(configFrom: "does not exist");
        Assert.Equal("neu neu", File.ReadAllText(Path.Combine(root, "Dritte Kopie", "BepInEx", "config", "mod.cfg")));
    }

    [Fact]
    public void Cancel_After_The_Point_Of_No_Return_Does_Not_Stop_The_Install()
    {
        var (core, server) = Setup(_ => Reply.Ok(ModZip("1")));
        using var _ = core;
        using var __ = server;
        string root = Path.Combine(core.Root, "Mods");
        var work = new WorkCancel();
        bool? cancelled = null;
        var installer = new ModInstaller(core.Core, Gmia,
            new SyncProgress(r => { if (r.Item1 == 80) cancelled = work.TryCancel(); }), createShortcut: false, root: root, cancel: work);

        installer.InstallMod();

        Assert.False(cancelled);
        Assert.True(work.IsCommitted);
        Assert.False(work.Token.IsCancellationRequested);
        Assert.Equal("exe 1", File.ReadAllText(Path.Combine(root, Folder, "Among Us.exe")));
        Assert.NotNull(core.Core.State.Get(Folder));
    }

    [Fact]
    public void Zip_Entry_Names_With_Characters_Windows_Forbids_Are_Replaced()
    {
        // On Windows .NET replaces invalid characters with "_" instead of aborting the installation
        using var temp = new TempFolder();
        string zip = Path.Combine(temp.Path, "a.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        using (var w = new StreamWriter(archive.CreateEntry("Ordner/a<b>c?.txt").Open())) w.Write("x");

        string target = Path.Combine(temp.Path, "out");
        ModFiles.ExtractZip(zip, target);

        Assert.Equal("x", File.ReadAllText(Path.Combine(target, "Ordner", "a_b_c_.txt")));
    }

    [Fact]
    public void Linux_Extraction_Gives_The_Names_Of_Windows()
    {
        using var temp = new TempFolder();
        string zip = Path.Combine(temp.Path, "a.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            archive.CreateEntry("Leer/");
            foreach (string name in new[] { "Among Us.exe", "BepInEx\\core\\a<b>:c?.dll", "Ordner/b..c.txt" })
            {
                using var w = new StreamWriter(archive.CreateEntry(name).Open());
                w.Write(name);
            }
        }

        string target = Path.Combine(temp.Path, "out");
        ModFiles.ExtractWithWindowsNames(zip, target);

        Assert.True(File.Exists(Path.Combine(target, "Among Us.exe")));
        Assert.True(Directory.Exists(Path.Combine(target, "Leer")));
        Assert.Equal("BepInEx\\core\\a<b>:c?.dll", File.ReadAllText(Path.Combine(target, "BepInEx", "core", "a_b__c_.dll")));
        Assert.True(File.Exists(Path.Combine(target, "Ordner", "b..c.txt")));
    }

    [Theory]
    [InlineData("../evil.txt")]
    [InlineData("a\\..\\..\\evil.txt")]
    public void Linux_Extraction_Refuses_Entries_Outside_The_Target(string name)
    {
        using var temp = new TempFolder();
        string zip = Path.Combine(temp.Path, "a.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        using (var w = new StreamWriter(archive.CreateEntry(name).Open())) w.Write("x");

        Assert.Throws<IOException>(() => ModFiles.ExtractWithWindowsNames(zip, Path.Combine(temp.Path, "out")));
        Assert.False(File.Exists(Path.Combine(temp.Path, "evil.txt")));
    }

    [Fact]
    public void Uninstall_Removes_Folder_Shortcut_And_State()
    {
        var (core, server) = Setup(_ => Reply.Ok(ModZip("1")));
        using var _ = core;
        using var __ = server;
        string root = Path.Combine(core.Root, "Mods");
        new ModInstaller(core.Core, Gmia, null, root: root).InstallMod();
        string dir = Path.Combine(root, Folder);
        File.SetAttributes(Path.Combine(dir, "Among Us.exe"), FileAttributes.ReadOnly);
        Assert.True(ModUninstaller.GetSize(dir) > 0);
        Assert.True(core.Core.CopyInfo.SizeOf(core.Core.State.Get(Folder)!) > 0);
        // a foreign shortcut with the same name stays
        var reports = new List<(int Percent, string Status)>();

        core.Core.Uninstaller.Uninstall(Folder, new SyncProgress(reports.Add));

        Assert.False(Directory.Exists(dir));
        Assert.False(File.Exists(Path.Combine(core.Paths.DesktopDirectory, Folder + ".lnk")));
        Assert.Null(core.Core.State.Get(Folder));
        Assert.Equal((100, "fertig"), reports[^1]);
        Assert.Equal((2, "Wird entfernt …"), reports[0]);
        Assert.Equal("Die Mod wurde nicht gefunden.", Assert.Throws<PlainException>(() => core.Core.Uninstaller.Uninstall(Folder, null)).Message);
    }

    [Fact]
    public void Foreign_Shortcut_With_The_Same_Name_Stays()
    {
        using var core = new TestCore();
        string lnk = core.Core.Uninstaller.ShortcutPath("Fremd");
        string notepad = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "notepad.exe");
        core.Platform.Shortcuts.Create(lnk, new ShortcutInfo(notepad, "", "", "", notepad, 0));
        Assert.False(core.Core.Uninstaller.RemoveShortcut("Fremd"));
        Assert.True(File.Exists(lnk));
        Assert.False(core.Core.Uninstaller.RemoveShortcut("does not exist"));
    }

    [Fact]
    public void Setup_Installs_Links_Entry_And_Repoints_Mod_Shortcuts()
    {
        using var core = new TestCore();
        File.WriteAllText(core.Paths.ExecutablePath, "laufender Launcher");
        var setup = core.Core.Setup;
        setup.Now = () => new DateTime(2026, 12, 13, 10, 0, 0);
        string download = Path.Combine(core.Paths.DownloadsDirectory!, "AmongUsModInstaller.exe");
        File.WriteAllBytes(download, new byte[5000]);
        string game = Path.Combine(core.Root, "Mods", Folder, "Among Us.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(game)!);
        File.WriteAllText(game, "");
        string modLink = Path.Combine(core.Paths.DesktopDirectory, Folder + ".lnk");
        var modShortcut = new ShortcutInfo(download, $"--launch \"{Folder}\"", core.Paths.DownloadsDirectory!, Folder, game, 0);
        core.Platform.Shortcuts.Create(modLink, modShortcut);

        setup.Install(download);

        string installed = Path.Combine(core.Paths.InstallDirectory, "AmongUsModInstaller.exe");
        Assert.True(File.Exists(installed));
        Assert.False(File.Exists(installed + ".part"));
        foreach (string link in new[] { Path.Combine(core.Paths.StartMenuDirectory, "Among Goose Mod Launcher.lnk"),
                                        Path.Combine(core.Paths.DesktopDirectory, "Among Goose Mod Launcher.lnk") })
        {
            Assert.True(core.Platform.Shortcuts.Read(link).SameAs(new ShortcutInfo(installed, "", core.Paths.InstallDirectory,
                "Among Goose Mod Launcher", installed, 0), StringComparison.OrdinalIgnoreCase));
        }
        // Mod shortcut: new target and working folder; arguments, icon and description stay
        Assert.True(core.Platform.Shortcuts.Read(modLink).SameAs(modShortcut with { Target = installed, WorkingDirectory = core.Paths.InstallDirectory },
            StringComparison.OrdinalIgnoreCase), core.Platform.Shortcuts.Read(modLink).ToString());

        var entry = core.Registration.Entry!;
        Assert.Equal(new AppRegistrationEntry("Among Goose Mod Launcher", "2.0.0", "Ayur", installed + ",0", core.Paths.InstallDirectory,
            $"\"{installed}\" --uninstall", "20261213", 4), entry);
        Assert.True(setup.InstalledExists);
        Assert.True(setup.IsRegistered);

        // old file in Downloads: same, process ended → deleted
        Assert.True(setup.TryDeleteOldCopy(download, 1));
        Assert.False(File.Exists(download));

        setup.RemoveLauncher();
        Assert.False(File.Exists(modLink));
        Assert.False(File.Exists(Path.Combine(core.Paths.DesktopDirectory, "Among Goose Mod Launcher.lnk")));
        Assert.Null(core.Registration.Entry);
        string started = Assert.Single(core.SelfReplace.Started);
        Assert.Contains($"--cleanup-install \"{core.Paths.InstallDirectory}\" 4242", started, StringComparison.Ordinal);
        Assert.StartsWith(Path.Combine(core.Paths.TempDirectory, "AmongUsModLauncher-cleanup-"), started, StringComparison.OrdinalIgnoreCase);

        setup.RunCleanup(core.Paths.InstallDirectory, "4242");
        Assert.False(Directory.Exists(core.Paths.InstallDirectory));
        Assert.Equal([core.Paths.ExecutablePath], core.SelfReplace.SelfDeletes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Setup_Replaces_Legacy_Links_And_Remove_Deletes_Both_Names(bool legacyDesktop)
    {
        using var core = new TestCore();
        var setup = core.Core.Setup;
        File.WriteAllText(core.Paths.ExecutablePath, "laufender Launcher");
        string exe = Path.Combine(core.Root, "woanders.exe");
        File.WriteAllBytes(exe, [1, 2, 3]);
        string oldMenu = Path.Combine(core.Paths.StartMenuDirectory, LauncherSetup.LegacyAppName + ".lnk");
        string oldDesktop = Path.Combine(core.Paths.DesktopDirectory, LauncherSetup.LegacyAppName + ".lnk");
        string newDesktop = Path.Combine(core.Paths.DesktopDirectory, LauncherSetup.AppName + ".lnk");
        core.Platform.Shortcuts.Create(oldMenu, new ShortcutInfo(exe, "", "", "", exe, 0));
        if (legacyDesktop) core.Platform.Shortcuts.Create(oldDesktop, new ShortcutInfo(exe, "", "", "", exe, 0));
        Assert.Equal(legacyDesktop, setup.HasDesktopLink);

        setup.Install(exe, desktopLink: false);

        Assert.False(File.Exists(oldMenu));
        Assert.False(File.Exists(oldDesktop));
        Assert.Equal(legacyDesktop, File.Exists(newDesktop));   // an old desktop icon is kept as the new one
        Assert.Equal(legacyDesktop, setup.HasDesktopLink);

        // If it was not replaced (old link created again), turning off and uninstalling both remove both names
        core.Platform.Shortcuts.Create(oldDesktop, new ShortcutInfo(exe, "", "", "", exe, 0));
        core.Platform.Shortcuts.Create(oldMenu, new ShortcutInfo(exe, "", "", "", exe, 0));
        setup.SetDesktopLink(false);
        Assert.False(setup.HasDesktopLink);
        core.Platform.Shortcuts.Create(oldDesktop, new ShortcutInfo(exe, "", "", "", exe, 0));
        setup.RemoveLauncher();
        Assert.False(File.Exists(oldMenu));
        Assert.False(File.Exists(oldDesktop));
        Assert.False(setup.HasDesktopLink);
    }

    [Fact]
    public void Old_Copy_Outside_Downloads_Or_Different_Stays()
    {
        using var core = new TestCore();
        var setup = core.Core.Setup;
        string other = Path.Combine(core.Root, "woanders.exe");
        File.WriteAllBytes(other, [1, 2, 3]);
        setup.Install(other, desktopLink: false);
        Assert.False(File.Exists(Path.Combine(core.Paths.DesktopDirectory, "Among Goose Mod Launcher.lnk")));
        Assert.False(setup.TryDeleteOldCopy(other, 1));   // not in Downloads

        string changed = Path.Combine(core.Paths.DownloadsDirectory!, "AmongUsModInstaller.exe");
        File.WriteAllBytes(changed, [9, 9, 9]);
        Assert.False(setup.TryDeleteOldCopy(changed, 1));  // different checksum
        Assert.True(File.Exists(changed));
    }

    [Fact]
    public async Task Update_Download_Checks_The_Checksum()
    {
        var token = TestContext.Current.CancellationToken;
        byte[] exe = Encoding.ASCII.GetBytes("neuer Launcher");
        using var server = new LocalHttpServer(_ => Reply.Ok(exe));
        using var core = new TestCore(driveBase: server.BaseUrl + "/drive", feedBase: server.BaseUrl + "/feed");
        string dest = core.Core.Update.UpdatePath;
        string sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(exe));
        const string Drive = "install-update-exe";

        await LauncherUpdate.DownloadAsync(core.Core.Download, new LauncherManifest { File = "AmongUsModInstaller.exe", Drive = Drive, Sha256 = " " + sha.ToUpperInvariant() + " " },
            dest, null, token);
        Assert.Equal(exe, File.ReadAllBytes(dest));
        Assert.Equal(sha, LauncherUpdate.Sha256Of(dest));
        Assert.Equal($"/drive?id={Drive}&export=download&confirm=t", Assert.Single(server.Requests).Path);   // from Drive via the ID, not via file

        var ex = await Assert.ThrowsAsync<PlainException>(() => LauncherUpdate.DownloadAsync(core.Core.Download,
            new LauncherManifest { File = "a.exe", Drive = Drive, Sha256 = "00" }, dest + "2", null, token));
        Assert.Equal("Prüfsumme (SHA-256) stimmt nicht.", ex.Details);
        Assert.False(File.Exists(dest + "2.part"));
        Assert.Equal("launcher.json ohne Prüfsumme (sha256).", (await Assert.ThrowsAsync<PlainException>(() => LauncherUpdate.DownloadAsync(core.Core.Download,
            new LauncherManifest { File = "a.exe", Drive = Drive }, dest, null, token))).Details);

        core.Core.Update.CleanupLeftovers();
        Assert.False(File.Exists(dest));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("zu kurz")]
    public async Task Update_Without_A_Usable_Drive_Id_Is_Broken_And_Loads_Nothing(string? drive)
    {
        using var server = new LocalHttpServer(_ => Reply.Ok(Encoding.ASCII.GetBytes("neuer Launcher")));
        using var core = new TestCore(driveBase: server.BaseUrl + "/drive", feedBase: server.BaseUrl + "/feed");
        string dest = core.Core.Update.UpdatePath;

        var ex = await Assert.ThrowsAsync<PlainException>(() => LauncherUpdate.DownloadAsync(core.Core.Download,
            new LauncherManifest { File = "a.exe", Sha256 = new string('a', 64), Drive = drive }, dest, null, TestContext.Current.CancellationToken));

        Assert.Equal("Die heruntergeladene Datei war fehlerhaft. Dein Launcher bleibt, wie er ist; versuche es später noch einmal.", ex.Message);
        Assert.Equal("launcher.json ohne brauchbare Drive-ID (drive).", ex.Details);
        Assert.Empty(server.Requests);
        Assert.False(File.Exists(dest));
    }

    [Fact]
    public void Launcher_Json_Is_Read_With_And_Without_Drive_And_1x_Fields_Stay_Intact()
    {
        string withDrive = "{\r\n  \"version\": \"2.0.0\",\r\n  \"file\": \"AmongUsModInstaller.exe\",\r\n  \"sha256\": \"abc\",\r\n" +
                           "  \"notes\": \"Neu: das Feld \\\"drive\\\": \\\"xyz\\\" im Text\",\r\n  \"drive\": \"1IjOPMzQjM76p0psdFYfu\"\r\n}\r\n";
        var parsed = LauncherUpdate.Parse(withDrive);
        Assert.Equal("1IjOPMzQjM76p0psdFYfu", parsed.Drive);   // not the \"drive\" in the hint text
        Assert.Equal("AmongUsModInstaller.exe", parsed.File);
        Assert.Equal("abc", parsed.Sha256);

        Assert.Null(LauncherUpdate.Parse("{\"version\": \"1.3.0\", \"file\": \"a.exe\", \"sha256\": \"x\", \"notes\": \"n\"}").Drive);
    }

    [Fact]
    public void Apply_Update_Copies_Over_The_Target_And_Keeps_A_Backup()
    {
        using var core = new TestCore();
        File.WriteAllText(core.Paths.ExecutablePath, "neu");
        string target = Path.Combine(core.Root, "Ziel", "AmongUsModInstaller.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllText(target, "alt");

        Assert.Null(core.Core.Update.RunApply(target, "999999"));

        Assert.Equal("neu", File.ReadAllText(target));
        Assert.Equal("alt", File.ReadAllText(target + ".bak"));
        Assert.Equal($"{target}||{Path.GetDirectoryName(target)}", Assert.Single(core.SelfReplace.Started));

        core.Core.Update.StartApply(core.Core.Update.UpdatePath, target);
        Assert.Equal($"{core.Core.Update.UpdatePath}|--apply-update \"{target}\" 4242|{Path.GetDirectoryName(core.Paths.ExecutablePath)}", core.SelfReplace.Started[^1]);
    }

    [Fact]
    public void Problem_Report_Has_All_Parts_Without_User_Folder()
    {
        using var core = new TestCore();
        core.Core.Log.Write(@"Pfad C:\Users\Spieler\AppData\x");
        var report = new ProblemReport(core.Core, new FixedScreen()) { UtcNow = () => new DateTime(2026, 12, 13, 9, 7, 0) };
        string text = report.Build();
        Assert.StartsWith("Among Goose Mod Launcher – Problembericht\r\nErstellt: 2026-12-13 09:07 UTC\r\nLauncher: 2.0.0 · nicht eingerichtet, läuft aus ", text, StringComparison.Ordinal);
        Assert.Contains("Windows: Windows 11 Pro 24H2 (Build 26100), 64 Bit · Bildschirm 2560×1440, Skalierung 150 %\r\n", text, StringComparison.Ordinal);
        Assert.Contains("Steam: nicht gefunden\r\nAmong Us (Original): nicht gefunden\r\nMods:\r\n  keine\r\nFreier Platz: ", text, StringComparison.Ordinal);
        Assert.Contains(@"Pfad %USERPROFILE%\AppData\x", text, StringComparison.Ordinal);
        Assert.Contains("Windows: Windows 11 Pro 24H2 (Build 26100), 64 Bit · nicht lesbar (InvalidOperationException)",
            new ProblemReport(core.Core, null).Build(), StringComparison.Ordinal);
        Assert.Equal("Windows 11 Pro 23H2 (Build 22631), 64 Bit",
            AmongGooseInstaller.Core.Platform.Windows.WindowsSystemInfo.Describe("Windows 10 Pro", "23H2", "22631", true));
    }

    [Fact]
    public void Problem_Report_Without_Screen_Of_The_App_Uses_The_Platform_Like_Version_1()
    {
        // Without a window: screen in device-independent units, scale 1
        var (width, height, scale) = new AmongGooseInstaller.Core.Platform.Windows.WindowsSystemInfo().PrimaryScreen;
        Assert.Equal(1, scale);
        // Without a desktop session (service, CI without logon) GetSystemMetrics returns 0: then only non-negative, no invented value
        Assert.True(width >= 0 && height >= 0, $"{width}×{height}");
        Assert.True((width > 0) == (height > 0), $"Width and height only readable together: {width}×{height}");

        using var core = new TestCore();
        var platform = new PlatformServices
        {
            Paths = core.Platform.Paths, Shortcuts = core.Platform.Shortcuts, Steam = core.Platform.Steam,
            Registration = core.Platform.Registration, Game = core.Platform.Game, SelfReplace = core.Platform.SelfReplace,
            Shell = core.Platform.Shell, WindowEffects = core.Platform.WindowEffects, NativeMessage = core.Platform.NativeMessage,
            SystemInfo = new SystemWithScreen(),
        };
        using var withScreen = new AmongGooseInstaller.Core.LauncherCore(platform, new FileDownload(), new Version(2, 0, 0));
        Assert.Contains("Windows: Testsystem · Bildschirm 1920×1080, Skalierung 100 %\r\n", new ProblemReport(withScreen, null).Build(), StringComparison.Ordinal);
    }

    private sealed class SystemWithScreen : ISystemInfo, IScreenInfo
    {
        public string OperatingSystem => "Testsystem";
        public (double Width, double Height, double Scale) PrimaryScreen => (1920, 1080, 1);
    }

    private sealed class FixedScreen : IScreenInfo
    {
        public (double Width, double Height, double Scale) PrimaryScreen => (1706.6666, 960, 1.5);
    }

    /// <summary>Reports immediately on the calling thread (Progress&lt;T&gt; would go through the thread pool).</summary>
    private sealed class SyncProgress(Action<(int, string)> report) : IProgress<(int percent, string status)>
    {
        public void Report((int percent, string status) value) => report(value);
    }
}

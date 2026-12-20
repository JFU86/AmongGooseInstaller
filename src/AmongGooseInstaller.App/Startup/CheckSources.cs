using System.Text;
using AmongGooseInstaller.Core;
using AmongGooseInstaller.Core.Launcher;
using AmongGooseInstaller.Core.Mods;
using AmongGooseInstaller.Core.Net;
using AmongGooseInstaller.Core.Platform.Windows;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.App.Startup;

/// <summary>
/// Hidden argument <c>--check-sources</c>: checks without a
/// window whether the two text files on GitHub and the EXE on Google Drive are reachable the way the launcher
/// needs them. Output on the console of the caller and in <c>&lt;TEMP&gt;\AmongUsModLauncher-check-sources.log</c>, exit code 0 = all good, 1 = finding, 2 = not checkable.
/// Runs like <c>--apply-update</c> before everything else (without Avalonia, mutex and native libraries) and writes nothing into
/// the data folder.
///
/// Two stages:
/// <list type="bullet">
/// <item><c>--check-sources</c> (before uploading): the two addresses on GitHub
/// (<c>mods.json</c>, <c>launcher.json</c>) and the EXE ID from <c>drive-ids.txt</c> are reachable without login; none
/// returns <c>text/html</c> or 403/404/429.</item>
/// <item><c>--check-sources --after-upload</c> (after uploading, by hand from <c>release\</c>): additionally the
/// <c>launcher.json</c> on GitHub has the own version, <c>file</c>, <c>sha256</c> and a usable <c>drive</c>; the EXE
/// under this ID is downloaded and its checksum matches <c>sha256</c> and the own file; the <c>mods.json</c> on
/// GitHub can be read, names no rejected entries, and every version with <c>sha256</c> is requested (only head and
/// first bytes). This checks exactly the path that self-update and list take, without installing anything. GitHub holds back a
/// new version for up to 5 minutes: wait that long after the push into <c>feed/</c>.</item>
/// </list>
/// </summary>
internal static class CheckSources
{
    public const string Argument = "--check-sources";
    public const string AfterUploadArgument = "--after-upload";

    /// <summary>Real call from <c>Main</c>: real IDs, real addresses, own EXE and version.</summary>
    public static int Run(LauncherCore core, bool afterUpload)
    {
        string logPath = Path.Combine(core.Paths.TempDirectory, "AmongUsModLauncher-check-sources.log");
        TextWriter? console = OperatingSystem.IsWindows() ? WindowsConsole.Open() : Console.Out;
        var text = new StringWriter();
        var output = new TeeWriter(text, console);
        int code;
        try
        {
            using var download = new FileDownload();
            code = RunAsync(afterUpload, download, DriveSource.AllIds(), core.Update.Current,
                            core.Paths.ExecutablePath, core.Paths.TempDirectory, output).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            output.WriteLine(Strings.Check_Error + " " + string.Format(Strings.Check_NotPossible, ex.GetType().Name, ex.Message));
            code = 2;
        }
        try { File.WriteAllText(logPath, text.ToString(), new UTF8Encoding(false)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return code;
    }

    /// <summary>The check itself; tests point <paramref name="download"/> to a local server.</summary>
    /// <returns>0 all good, 1 at least one finding.</returns>
    public static async Task<int> RunAsync(bool afterUpload, FileDownload download, IReadOnlyList<(string Name, string Id)> ids,
                                           Version own, string ownExe, string tempDirectory, TextWriter output,
                                           CancellationToken cancel = default)
    {
        int failed = 0;
        void Ok(string text) => output.WriteLine("OK     " + text);
        void Fail(string text)
        {
            failed++;
            output.WriteLine(Strings.Check_Error + " " + text);
        }

        output.WriteLine(string.Format(afterUpload ? Strings.Check_Header_After : Strings.Check_Header_Before, own.ToString(3)));

        // Stage 1: both text files on GitHub and all IDs from drive-ids.txt reachable, no notice page, no block
        foreach (string file in FeedSource.AllFiles())
        {
            try
            {
                DriveProbe probe = await download.ProbeFeedAsync(file, 16, cancel).ConfigureAwait(false);
                Ok(probe.Length >= 0
                    ? string.Format(Strings.Check_GitHub_Reachable, file, probe.Length.ToString(System.Globalization.CultureInfo.InvariantCulture), probe.ContentType)
                    : string.Format(Strings.Check_GitHub_ReachableNoSize, file, probe.ContentType));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Fail(string.Format(Strings.Check_GitHub_Failed, file, Describe(ex)));
            }
        }
        foreach ((string name, string id) in ids)
        {
            try
            {
                DriveProbe probe = await download.ProbeAsync(id, 16, cancel).ConfigureAwait(false);
                Ok(probe.Length >= 0
                    ? string.Format(Strings.Check_Drive_Reachable, name, probe.Length.ToString(System.Globalization.CultureInfo.InvariantCulture), probe.ContentType)
                    : string.Format(Strings.Check_Drive_ReachableNoSize, name, probe.ContentType));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Fail($"{name}: {Describe(ex)}");
            }
        }

        if (afterUpload) await AfterUploadAsync(download, own, ownExe, tempDirectory, Ok, Fail, cancel).ConfigureAwait(false);

        output.WriteLine(failed == 0 ? Strings.Check_ResultOk : string.Format(failed == 1 ? Strings.Check_Result_One : Strings.Check_Result_Many, failed));
        return failed == 0 ? 0 : 1;
    }

    // ── Stage 2 ───────────────────────────────────────────────────────────

    private static async Task AfterUploadAsync(FileDownload download, Version own, string ownExe, string tempDirectory,
                                               Action<string> ok, Action<string> fail, CancellationToken cancel)
    {
        await CheckLauncherAsync(download, own, ownExe, tempDirectory, ok, fail, cancel).ConfigureAwait(false);
        await CheckModsAsync(download, ok, fail, cancel).ConfigureAwait(false);
    }

    private static async Task CheckLauncherAsync(FileDownload download, Version own, string ownExe, string tempDirectory,
                                                 Action<string> ok, Action<string> fail, CancellationToken cancel)
    {
        LauncherManifest manifest;
        try
        {
            manifest = LauncherUpdate.Parse(await download.DownloadFeedStringAsync(FeedSource.OwnLauncherJson, cancel).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            fail(string.Format(Strings.Check_Launcher_LoadFailed, Describe(ex)));
            return;
        }

        bool complete = true;
        string ownText = own.ToString(3);
        if (manifest.Version?.Trim() != ownText)
        {
            fail(string.Format(Strings.Check_Launcher_VersionMismatch, manifest.Version, ownText));
            complete = false;
        }
        if (string.IsNullOrWhiteSpace(manifest.File)) { fail(Strings.Check_Launcher_NoFile); complete = false; }
        if (string.IsNullOrWhiteSpace(manifest.Sha256)) { fail(Strings.Check_Launcher_NoSha); complete = false; }
        string? exeId = FileDownload.ParseDriveId(manifest.Drive);
        if (exeId == null)
        {
            fail(string.Format(Strings.Check_Launcher_BadDrive, manifest.Drive));
            complete = false;
        }
        if (!complete || exeId == null) return;
        ok(string.Format(Strings.Check_Launcher_Complete, ownText));

        string temp = Path.Combine(tempDirectory, $"AmongUsModLauncher-check-sources-{Environment.ProcessId}.exe");
        try
        {
            await download.DownloadFileAsync(exeId, temp, null, cancel).ConfigureAwait(false);
            string actual = LauncherUpdate.Sha256Of(temp);
            string expected = manifest.Sha256!.Trim();
            string mine = LauncherUpdate.Sha256Of(ownExe);
            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
                fail(string.Format(Strings.Check_Exe_WrongSum, actual, expected));
            else if (!string.Equals(actual, mine, StringComparison.OrdinalIgnoreCase))
                fail(string.Format(Strings.Check_Exe_NotThisFile, actual, mine));
            else
                ok(string.Format(Strings.Check_Exe_Ok, actual));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            fail(string.Format(Strings.Check_Exe_LoadFailed, Describe(ex)));
        }
        finally
        {
            try { File.Delete(temp); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static async Task CheckModsAsync(FileDownload download, Action<string> ok, Action<string> fail,
                                             CancellationToken cancel)
    {
        ModCatalog catalog;
        try
        {
            catalog = await ModCatalog.LoadAsync(download, cancel).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            fail(string.Format(Strings.Check_Mods_ReadFailed, Describe(ex)));
            return;
        }

        foreach (string line in catalog.Rejected) fail(string.Format(Strings.Check_Mods_Rejected, line));
        int mods = catalog.Mods.Count, links = catalog.Links.Count, probed = 0;
        foreach (ModVersion version in catalog.Versions.Where(v => !string.IsNullOrEmpty(v.Sha256)))
        {
            try
            {
                DriveProbe probe = await download.ProbeAsync(version.Drive, 4, cancel).ConfigureAwait(false);
                if (probe.Head.Length < 2 || probe.Head[0] != (byte)'P' || probe.Head[1] != (byte)'K')
                    fail(string.Format(Strings.Check_Mods_NotZip, version.Name, Convert.ToHexString(probe.Head)));
                else
                    probed++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                fail($"{version.Name}: {Describe(ex)}");
            }
        }
        if (catalog.Rejected.Count == 0)
            ok(string.Format(Strings.Check_Mods_Ok,
                string.Format(mods == 1 ? Strings.Check_Count_Mod_One : Strings.Check_Count_Mod_Many, mods),
                string.Format(links == 1 ? Strings.Check_Count_Link_One : Strings.Check_Count_Link_Many, links),
                string.Format(probed == 1 ? Strings.Check_Count_Zip_One : Strings.Check_Count_Zip_Many, probed)));
    }

    /// <summary>Text for an exception: the sentence for players and the technical details.</summary>
    private static string Describe(Exception ex)
    {
        string? details = PlainError.Details(ex);
        string head = ex is PlainException ? ex.Message : PlainError.Advice(ex);
        return string.IsNullOrWhiteSpace(details) || details == head ? head : $"{head} ({details.Replace('\n', ' ')})";
    }

    /// <summary>Writes into the log text and, if there is a console, to it at the same time.</summary>
    private sealed class TeeWriter(StringWriter log, TextWriter? console) : TextWriter
    {
        public override Encoding Encoding => Encoding.UTF8;
        public override void Write(char value)
        {
            log.Write(value);
            try { console?.Write(value); } catch (IOException) { }
        }
        public override void Write(string? value)
        {
            log.Write(value);
            try { console?.Write(value); } catch (IOException) { }
        }
        public override void WriteLine(string? value) => Write((value ?? "") + Environment.NewLine);
    }
}

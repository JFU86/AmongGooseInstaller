using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Text;
using AmongGooseInstaller.Core.Icons;
using AmongGooseInstaller.Core.Mods;
using AmongGooseInstaller.Core.Net;
using AmongGooseInstaller.Core.Platform;
using AmongGooseInstaller.Core.Platform.Windows;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.App.Startup;

/// <summary>Checks of the core for the self-test: what could behave differently under Native AOT than in the test.</summary>
internal static class CoreChecks
{
    /// <summary>ZIP entry without a UTF-8 flag in the ANSI code page is extracted with an umlaut.</summary>
    public static string Zip(string tempDirectory)
    {
        var dir = Path.Combine(tempDirectory, $"AmongUsModLauncher-selftest-zip-{Environment.ProcessId}");
        try
        {
            Directory.CreateDirectory(dir);
            var zip = Path.Combine(dir, "mod.zip");
            var encoding = ModFiles.LegacyEntryNameEncoding;
            using (var stream = File.Create(zip))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, false, encoding))
            {
                using var writer = new StreamWriter(archive.CreateEntry("Mod Ä/Datei ü.txt").Open());
                writer.Write("Content");
            }
            var target = Path.Combine(dir, "out");
            ModFiles.ExtractZip(zip, target);
            var file = Path.Combine(target, "Mod Ä", "Datei ü.txt");
            return File.Exists(file)
                ? string.Format(Strings.CoreCheck_Zip_Result, encoding.CodePage)
                : throw new InvalidOperationException("entpackt: " + string.Join(", ", Directory.GetFiles(target, "*", SearchOption.AllDirectories)));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// The German texts are in the EXE (satellite resources) and are found by culture name; without them every
    /// lookup silently falls back to English.
    /// </summary>
    public static string Language()
    {
        var manager = Strings.ResourceManager;
        string english = manager.GetString(nameof(Strings.Language_Restart_Later), System.Globalization.CultureInfo.InvariantCulture)
                         ?? throw new InvalidOperationException("English text missing");
        string german = manager.GetString(nameof(Strings.Language_Restart_Later), new System.Globalization.CultureInfo(UiLanguage.German))
                        ?? throw new InvalidOperationException("German text missing");
        if (german == english) throw new InvalidOperationException($"German text not found, got \"{german}\"");
        return $"\"{english}\" / \"{german}\"";
    }

    public static string Numbers()
    {
        string text = $"{PlayerFormat.DownloadSize(1503238553)} · {PlayerFormat.Speed(2621440)} · {PlayerFormat.ModSize(1395864371)}";
        string expected = UiLanguage.IsGerman ? "1,4 GB · 2,5 MB/s · 1,3 GB" : "1.4 GB · 2.5 MB/s · 1.3 GB";
        return text == expected ? text : throw new InvalidOperationException(text);
    }

    /// <summary>
    /// Download through a server on 127.0.0.1 that imitates Drive and GitHub: a file arrives and the request carries
    /// no credentials, a notice page (<c>text/html</c>) yields <see cref="DriveRefusedException"/>, a text file
    /// from the feed without a character set is read as UTF-8. No network outside the own computer.
    /// </summary>
    public static string Download(string tempDirectory)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var requests = new List<string>();
        byte[] body = Encoding.ASCII.GetBytes(new string('x', 200_000));
        byte[] page = Encoding.ASCII.GetBytes("<html>Notice page</html>");
        byte[] text = Encoding.UTF8.GetBytes("{\"gruß\": \"äöü\"}");
        var server = Task.Run(async () =>
        {
            for (int i = 0; i < 3; i++)
            {
                using var client = await listener.AcceptTcpClientAsync();
                using var stream = client.GetStream();
                var head = await ReadHeadAsync(stream);
                lock (requests) requests.Add(head);
                (string type, byte[] data) = i switch
                {
                    0 => ("application/octet-stream", body),
                    1 => ("text/html; charset=utf-8", page),
                    _ => ("application/octet-stream", text),
                };
                await stream.WriteAsync(Encoding.ASCII.GetBytes(
                    $"HTTP/1.1 200 OK\r\nContent-Type: {type}\r\nContent-Length: {data.Length}\r\nConnection: close\r\n\r\n"));
                await stream.WriteAsync(data);
            }
        });

        var file = Path.Combine(tempDirectory, $"AmongUsModLauncher-selftest-{Environment.ProcessId}.zip");
        try
        {
            using var download = new FileDownload(driveBase: $"http://127.0.0.1:{port}/drive", feedBase: $"http://127.0.0.1:{port}/feed");
            int reports = 0;
            download.DownloadFile("1AbCdEfGhIjKlMnOp", file, _ => reports++);
            string refused;
            try
            {
                download.DownloadFile("1AbCdEfGhIjKlMnOp", file + ".html", null);
                throw new InvalidOperationException("Notice page was accepted as a file");
            }
            catch (DriveRefusedException ex)
            {
                refused = ex.Reason;
            }
            string read = download.DownloadFeedStringAsync(FeedSource.ModsJson).GetAwaiter().GetResult();
            if (!server.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("Test server does not answer");
            if (read != "{\"gruß\": \"äöü\"}") throw new InvalidOperationException("Text file not read as UTF-8: " + read);
            foreach (string head in requests)
            {
                if (head.Contains("Authorization", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Request with credentials");
                string wanted = head == requests[^1] ? "GET /feed/mods.json " : "id=1AbCdEfGhIjKlMnOp&export=download&confirm=t";
                if (!head.Contains(wanted, StringComparison.Ordinal))
                    throw new InvalidOperationException("Request without the expected address (" + wanted.Trim() + "): " + head.Split('\r')[0]);
            }
            long length = new FileInfo(file).Length;
            return length == body.Length
                ? string.Format(Strings.CoreCheck_Download_Result, length, reports, refused)
                : throw new InvalidOperationException($"{length} instead of {body.Length} bytes");
        }
        finally
        {
            listener.Stop();
            try { File.Delete(file); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            try { File.Delete(file + ".html"); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static async Task<string> ReadHeadAsync(NetworkStream stream)
    {
        var head = new StringBuilder();
        var buffer = new byte[1];
        while (!head.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal) && await stream.ReadAsync(buffer) == 1)
            head.Append((char)buffer[0]);
        return head.ToString();
    }

    [SupportedOSPlatform("windows")]
    public static string Icon()
    {
        var notepad = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "notepad.exe");
        var ico = PeIconReader.ReadMainIcon(notepad) ?? throw new InvalidOperationException("no icon in " + notepad);
        int count = ico[4] | (ico[5] << 8);
        return ico[2] == 1 && count > 0 ? string.Format(Strings.CoreCheck_Icon_Result, count, ico.Length) : throw new InvalidDataException("not an .ico");
    }

    /// <summary>Removes HKCU\Software\AmongUsModLauncherTest if nothing is left in it.</summary>
    [SupportedOSPlatform("windows")]
    public static void DeleteEmptyTestRoot()
    {
        const string parentPath = @"Software\AmongUsModLauncherTest";
        using (var parent = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(parentPath))
            if (parent == null || parent.SubKeyCount > 0 || parent.ValueCount > 0) return;
        Microsoft.Win32.Registry.CurrentUser.DeleteSubKey(parentPath, false);
    }

    /// <summary>Reads the real entry; writes and deletes only with test redirection in the test key.</summary>
    [SupportedOSPlatform("windows")]
    public static string Registration(IPlatformPaths paths)
    {
        var real = new WindowsAppRegistration(WindowsAppRegistration.RealKey).Read();
        string text = real == null ? Strings.CoreCheck_Reg_Missing : string.Format(Strings.CoreCheck_Reg_Found, real.Count);
        if (paths.TestRoot == null) return string.Format(Strings.CoreCheck_Reg_ReadOnly, text);

        var test = new WindowsAppRegistration(WindowsAppRegistration.TestKey);
        try
        {
            test.Write(new AppRegistrationEntry("Self-test", "2.0.0", "Ayur", "x.exe,0", paths.InstallDirectory, "\"x.exe\" --uninstall", "20261213", 1));
            var back = test.Read() ?? throw new InvalidOperationException("Test entry not readable");
            return back.Count == 10 && back["NoModify"] == "1"
                ? string.Format(Strings.CoreCheck_Reg_Tested, text)
                : throw new InvalidOperationException($"{back.Count} values in the test entry");
        }
        finally
        {
            test.Delete();
            DeleteEmptyTestRoot();
        }
    }
}

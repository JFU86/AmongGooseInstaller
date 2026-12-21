using System.Net;
using System.Text;
using AmongGooseInstaller.App.Services;
using AmongGooseInstaller.App.ViewModels;
using AmongGooseInstaller.App.Views;
using AmongGooseInstaller.Core.Mods;
using AmongGooseInstaller.Core.Net;
using AmongGooseInstaller.Tests.Core;
using AmongGooseInstaller.Tests.Flows;
using AmongGooseInstaller.Tests.Styles;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Logging;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AmongGooseInstaller.Tests.Views;

/// <summary>
/// Fake UI for the window tests: the dispatcher is that of Avalonia (headless), clipboard,
/// folder picker and window actions record, waiting times pass immediately – except the Steam tick and feedback of the
/// report button, which wait until cancelled (otherwise the loop would run without a pause or "✔ Kopiert" would be gone immediately).
/// </summary>
internal sealed class ViewUi : IUiDispatcher, IClipboardService, IFolderPicker, IWindowActions, IDelay
{
    public bool CheckAccess() => Dispatcher.UIThread.CheckAccess();
    public void Post(Action action) => Dispatcher.UIThread.Post(action);

    public string? ClipboardText { get; private set; }

    public Task SetTextAsync(string text)
    {
        ClipboardText = text;
        return Task.CompletedTask;
    }

    public Queue<string?> Picks { get; } = new();
    public Task<string?> PickFolderAsync(string title, string? startFolder) => Task.FromResult(Picks.Count > 0 ? Picks.Dequeue() : null);

    public int Minimized { get; private set; }
    public int Closed { get; private set; }
    public void Minimize() => Minimized++;
    public void BringToFront() { }
    public void Close() => Closed++;
    public void Shutdown() { }

    public Task Delay(TimeSpan time, CancellationToken cancel = default) =>
        time == SteamWatcher.Interval || time == ReportButtonViewModel.FeedbackTime
            ? Task.Delay(Timeout.Infinite, cancel)
            : Task.CompletedTask;

    public UiPlatform Platform => new(this, this, this, this, null, this);
}

/// <summary>
/// Main window with real ViewModels in the test folder: Steam with the original, installed mods, a version list
/// without network (server on 127.0.0.1 that refuses every connection). The start flow (<c>InitializeAsync</c>) does
/// not run; the tests set the states themselves.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
internal sealed class ViewScene : IDisposable
{
    private const string Tor = "Among Us The Other Roles", Gmia = "Among Us The Other Roles GMIA", Tou = "Among Us Town Of Us";
    public static readonly ModVersion Tor480 = new() { Name = Tor + " 4.8.0", Folder = Tor, Drive = "scene-tor-480-zip", Date = "2026-10-02" };
    public static readonly ModVersion Tor481 = new() { Name = Tor + " 4.8.1", Folder = Tor, Drive = "scene-tor-481-zip", Date = "2026-12-01", AmongUs = "2026.12.1", GuideDe = "https://example.org/tor-de.html" };
    public static readonly ModVersion Gmia140 = new() { Name = Gmia + " 1.4.0", Folder = Gmia, Drive = "scene-gmia-140-zip", Date = "2026-05-01" };
    public static readonly ModVersion Gmia141 = new() { Name = Gmia + " 1.4.1", Folder = Gmia, Drive = "scene-gmia-141-zip", Date = "2026-07-11", GuideDe = "https://example.org/gmia-de.html", GuideEn = "https://example.org/gmia-en.html" };
    public static readonly ModVersion Tou520 = new() { Name = Tou + " 5.2.0", Folder = Tou, Drive = "scene-tou-520-zip", Date = "2026-11-20" };
    public static IReadOnlyList<ModVersion> Versions => [Tor481, Tor480, Gmia141, Gmia140, Tou520];

    private readonly LocalHttpServer _refusing = LocalHttpServer.Refusing();

    public ViewScene(bool steam = true, bool original = true, bool mods = true)
    {
        Test = new TestCore(timings: Flow.Timings, driveBase: _refusing.BaseUrl + "/drive", feedBase: _refusing.BaseUrl + "/feed");
        File.WriteAllText(Test.Paths.ExecutablePath, "launcher");
        Test.Core.Initialize();
        if (steam) OriginalExe = SteamWith(original);
        else Test.Steam.InstallPath = null;
        if (mods && steam)
        {
            string common = Path.Combine(Test.Root, "Steam", "steamapps", "common");
            Installed(common, Tor480.FolderName, Tor480);
            Installed(common, Gmia141.FolderName, Gmia141);
            Installed(common, Gmia140.FolderName + " (2)", Gmia140);
        }
        Main = AppServices.CreateMain(Test.Core, Ui.Platform, []);
        Main.Header.VersionText = " · v2.0.0 · Windows";
        Main.Steam.Initialize(Main.Steam.Probe());   // as at the start: chip, original, lock of the Install tab
        Main.Install.UpdateInstallLock();
    }

    public TestCore Test { get; }
    public ViewUi Ui { get; } = new();
    public MainViewModel Main { get; }
    public string? OriginalExe { get; }
    public MainWindow Window { get; private set; } = null!;

    /// <summary>Rows as after loading: original, TOR with update, GMIA with two versions, Town Of Us not installed.</summary>
    public ViewScene WithRows(bool loading = false)
    {
        Main.Play.Apply(
        [
            ModEntry.CreateOriginal(Test.Steam.InstallPath != null, OriginalExe),
            ModEntry.Create(Test.Core, Tor481.FolderName, Tor481),
            ModEntry.Create(Test.Core, Gmia141.FolderName, Gmia141),
            ModEntry.Create(Test.Core, Tou520.FolderName, Tou520),
        ], loading);
        return this;
    }

    /// <summary>Version list of the Install tab without network.</summary>
    public ViewScene WithVersions()
    {
        Run(Main.Install.PopulateAsync(Versions));
        Run(Main.Install.UpdateCopyChoiceAsync());   // as after loading (RefreshModsAsync)
        return this;
    }

    public ViewScene Show()
    {
        Window = new MainWindow { DataContext = Main };
        Window.Show();
        Pump();
        return this;
    }

    /// <summary>Waits for a task of the UI thread and lets dispatcher and frame tick run meanwhile.</summary>
    public static void Run(Task task)
    {
        Assert.True(StylePreview.PumpUntil(() => task.IsCompleted, 10000), "Task hangs");
        task.GetAwaiter().GetResult();
    }

    public static void Pump(int rounds = 3)
    {
        for (int i = 0; i < rounds; i++)
        {
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
            Dispatcher.UIThread.RunJobs();
        }
    }

    // ── Search ──────────────────────────────────────────────────────────────

    /// <summary>Visible control with the name, also in the name scopes of the sub-views.</summary>
    public T Find<T>(string name) where T : Control => FindIn<T>(Window, name);

    public static T FindIn<T>(Visual root, string name) where T : Control =>
        All<T>(root, name).FirstOrDefault(c => c.IsEffectivelyVisible) ?? All<T>(root, name).FirstOrDefault()
        ?? throw new InvalidOperationException($"{typeof(T).Name} \"{name}\" not found");

    public static IEnumerable<T> All<T>(Visual root, string? name = null) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Where(c => name == null || c.Name == name);

    public bool Visible(string name) => All<Control>(Window, name).Any(c => c.IsEffectivelyVisible);

    public IInputElement? Focused => Window.FocusManager?.GetFocusedElement();

    public string FocusedName => Focused is Control c ? NameOf(c) : "(nichts)";

    /// <summary>Name as a screen reader gets it (AutomationProperties.Name or content).</summary>
    public static string NameOf(Control c) => ControlAutomationPeer.CreatePeerForElement(c).GetName();

    public void Key(Key key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        Window.KeyPress(key, modifiers, PhysicalKey.None, null);
        Window.KeyRelease(key, modifiers, PhysicalKey.None, null);
        Pump();
    }

    /// <summary>Click with the mouse in the middle of the control.</summary>
    public void Click(Control c)
    {
        Point p = c.TranslatePoint(new Point(c.Bounds.Width / 2, c.Bounds.Height / 2), Window) ?? throw new InvalidOperationException("Nicht im Fenster");
        Window.MouseDown(p, MouseButton.Left);
        Window.MouseUp(p, MouseButton.Left);
        Pump();
    }

    /// <summary>All elements reachable by Tab, from the current focus until it returns (at most 80).</summary>
    public List<Control> TabRing(int max = 80)
    {
        var seen = new List<Control>();
        for (int i = 0; i < max; i++)
        {
            Key(Avalonia.Input.Key.Tab);
            if (Focused is not Control c) break;
            if (seen.Count > 0 && ReferenceEquals(c, seen[0])) break;
            if (seen.Contains(c)) break;
            seen.Add(c);
        }
        return seen;
    }

    /// <summary>Operable elements (visible, enabled, focusable) under <paramref name="root"/>.</summary>
    public static IEnumerable<Control> Operable(Visual root) =>
        root.GetVisualDescendants().OfType<Control>().Where(c =>
            c is Button or ToggleButton or ComboBox or TextBox or ToggleSwitch or HyperlinkButton
            && c.IsEffectivelyVisible && c.IsEffectivelyEnabled && c.Focusable
            && c.FindAncestorOfType<ComboBox>() == null && c.FindAncestorOfType<ScrollBar>() == null);

    private void Installed(string root, string folder, ModVersion version)
    {
        Test.Core.State.Save(version, folder, root);
        Flow.Game(Path.Combine(root, folder), "2026.9.29");
    }

    private string SteamWith(bool original)
    {
        string steam = Path.Combine(Test.Root, "Steam");
        Directory.CreateDirectory(Path.Combine(steam, "steamapps", "common"));
        File.WriteAllText(Path.Combine(steam, "steam.exe"), "");
        Test.Steam.InstallPath = steam;
        Test.Steam.Ready = true;
        Test.Steam.ProcessRunning = true;
        Directory.CreateDirectory(Test.Paths.GameProfileDirectory);
        if (!original) return null!;
        string exe = Flow.Game(Path.Combine(steam, "steamapps", "common", "Among Us"), "2026.9.29");
        File.WriteAllText(Path.Combine(steam, "steamapps", "appmanifest_945360.acf"), "\"AppState\" {}");
        return exe;
    }

    public void Dispose()
    {
        Window?.Close();
        Main.OnClosed();
        Test.Dispose();
        _refusing.Dispose();
    }
}

/// <summary>
/// Errors and warnings of the bindings (area Binding and Property) – an error in the test, because a typo in the path
/// or a wrong type would otherwise silently show nothing.
/// </summary>
internal sealed class BindingErrors : ILogSink
{
    private static readonly BindingErrors Instance = new();
    private readonly List<string> _messages = [];

    public static void Start()
    {
        Logger.Sink = Instance;
        lock (Instance._messages) Instance._messages.Clear();
    }

    public static void AssertNone()
    {
        string[] found;
        lock (Instance._messages) found = [.. Instance._messages];
        Assert.True(found.Length == 0, "Bindungsfehler:\n" + string.Join("\n", found));
    }

    public bool IsEnabled(LogEventLevel level, string area) =>
        level >= LogEventLevel.Warning && (area == LogArea.Binding || area == LogArea.Property);

    public void Log(LogEventLevel level, string area, object? source, string messageTemplate) =>
        Add(level, area, source, messageTemplate, []);

    public void Log(LogEventLevel level, string area, object? source, string messageTemplate, params object?[] propertyValues) =>
        Add(level, area, source, messageTemplate, propertyValues);

    private void Add(LogEventLevel level, string area, object? source, string template, object?[] values)
    {
        if (!IsEnabled(level, area)) return;
        string where = source is Control c ? $"{c.GetType().Name} {c.Name}" : source?.GetType().Name ?? "";
        lock (_messages) _messages.Add($"[{level} {area}] {where}: {template} | {string.Join(" | ", values)}");
    }
}

/// <summary>
/// Images of the states for image comparison, only if LAUNCHER_VIEW_SHOTS points to a folder; plus a
/// contact sheet index.html with the original-design counterpart (../wpf-shots) and the comparison (../compare), if present.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
internal static class ViewShots
{
    public static string? Dir => Environment.GetEnvironmentVariable("LAUNCHER_VIEW_SHOTS") is { Length: > 0 } d ? d : null;

    public static void Save(TopLevel top, string name, string title)
    {
        ViewScene.Pump();
        using WriteableBitmap frame = top.CaptureRenderedFrame() ?? throw new InvalidOperationException("Kein Bild");
        Assert.True(frame.PixelSize.Width > 0 && frame.PixelSize.Height > 0);
        if (Dir is not { } dir) return;
        Directory.CreateDirectory(dir);
        frame.Save(Path.Combine(dir, name + ".png"), PngBitmapEncoderOptions.Default);
        File.WriteAllText(Path.Combine(dir, name + ".txt"), title);
        WriteIndex(dir);
    }

    private static void WriteIndex(string dir)
    {
        string parent = Path.GetDirectoryName(Path.GetFullPath(dir).TrimEnd('\\'))!;
        var html = new StringBuilder();
        html.AppendLine("<!DOCTYPE html><html lang=\"de\"><head><meta charset=\"utf-8\"><title>E5/E6 Hauptfenster – Kontaktbogen</title>");
        html.AppendLine("<style>body{background:#202230;color:#ECEDFA;font:14px 'Segoe UI',sans-serif;margin:24px}"
                        + "h2{font-size:16px;margin:28px 0 4px}.row{display:flex;gap:16px;align-items:flex-start;flex-wrap:wrap}"
                        + "figure{margin:0}figcaption{color:#9497BF;font-size:12px;margin-bottom:4px}img{display:block}</style></head><body>");
        html.AppendLine("<h1>E5/E6: headless images (Avalonia 12) next to the original design (WPF replica)</h1>");
        foreach (string png in Directory.GetFiles(dir, "*.png").OrderBy(p => p, StringComparer.Ordinal))
        {
            string name = Path.GetFileNameWithoutExtension(png);
            string txt = Path.Combine(dir, name + ".txt");
            string title = File.Exists(txt) ? File.ReadAllText(txt) : name;
            html.Append("<h2>").Append(WebUtility.HtmlEncode(name)).Append(" – ").Append(WebUtility.HtmlEncode(title)).AppendLine("</h2><div class=\"row\">");
            html.Append("<figure><figcaption>Avalonia 2.0</figcaption><img src=\"").Append(name).AppendLine(".png\"></figure>");
            if (File.Exists(Path.Combine(parent, "wpf-shots", name + ".png")))
                html.Append("<figure><figcaption>WPF original</figcaption><img src=\"../wpf-shots/").Append(name).AppendLine(".png\"></figure>");
            if (File.Exists(Path.Combine(parent, "compare", name + ".png")))
                html.Append("<figure><figcaption>Comparison</figcaption><img src=\"../compare/").Append(name).AppendLine(".png\"></figure>");
            html.AppendLine("</div>");
        }
        html.AppendLine("</body></html>");
        File.WriteAllText(Path.Combine(dir, "index.html"), html.ToString());
    }
}

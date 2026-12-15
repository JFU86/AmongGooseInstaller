using AmongGooseInstaller.App.Services;
using AmongGooseInstaller.App.ViewModels;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.Tests.Flows;

/// <summary>Status bar, dialogs D1–D10, problem report and error trap – without a window.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public class StatusDialogTests
{
    /// <summary>Waiting time that only ends on demand.</summary>
    private sealed class GateDelay : IDelay
    {
        public TaskCompletionSource Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task Delay(TimeSpan time, CancellationToken cancel = default) => Gate.Task;
    }

    [Fact]
    public Task Status_Splits_Sub_Lines_And_Paths_And_Keeps_Details_Apart() => UiThread.Run(() =>
    {
        using var flow = new Flow();
        var status = flow.Status;

        status.Set(StatusKind.Success, 100, "TOR ist installiert.\n\u0001Du kannst die Mod jetzt starten.\nOrt: D:\\Mods Ä\\TOR", details: "Ort: D:\\Mods");

        Assert.Equal(StatusKind.Success, status.Kind);
        Assert.Equal("100 %", status.PercentText);
        Assert.Equal(
            [new StatusLine("TOR ist installiert.", null, false), new StatusLine("Du kannst die Mod jetzt starten.", null, true),
             new StatusLine("Ort: ", "D:\\Mods Ä\\TOR", false)],
            status.Lines);
        Assert.True(status.HasDetails);
        Assert.Equal("Details anzeigen", status.DetailsLinkText);
        status.ToggleDetailsCommand.Execute(null);
        Assert.Equal("Details ausblenden", status.DetailsLinkText);

        status.Set(StatusKind.Busy, 30, "Lädt …", indeterminate: true, cancellable: true);
        Assert.Equal("", status.PercentText);   // indeterminate: no number
        Assert.True(status.CanCancel);
        Assert.False(status.HasDetails);
    });

    [Fact]
    public Task Status_Error_Puts_Advice_Below_And_The_Cause_Under_Details() => UiThread.Run(() =>
    {
        using var flow = new Flow();
        flow.Status.ShowError("Die Seite ließ sich nicht öffnen.", new PlainException("Prüfe die Verbindung.", "HTTP 503"), "https://example.invalid");

        Assert.Equal(StatusKind.Error, flow.Status.Kind);
        Assert.Equal("Die Seite ließ sich nicht öffnen.", flow.Status.Lines[0].Text);
        Assert.True(flow.Status.Lines[1].Muted);
        Assert.StartsWith("https://example.invalid", flow.Status.Details, StringComparison.Ordinal);

        flow.Status.ShowCancelled("Installation abgebrochen.");
        Assert.Equal("Installation abgebrochen.\nAn deinen Mods hat sich nichts geändert.", flow.StatusText);
        Assert.Equal(StatusKind.Info, flow.Status.Kind);
    });

    [Fact]
    public Task Status_From_A_Background_Thread_Waits_For_The_Ui_Thread() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        flow.Status.Set(StatusKind.Info, 0, "vorher");

        // The UI thread waits here blocking: the message from the background can only arrive afterwards
        Task.Run(() => flow.Status.Set(StatusKind.Busy, 50, "from the background"), TestContext.Current.CancellationToken)
            .Wait(TestContext.Current.CancellationToken);
        Assert.Equal("vorher", flow.Status.Message);

        await Flow.Until(() => flow.Status.Message == "from the background", "Message on the UI thread");
        Assert.Equal(50, flow.Status.Percent);
    });

    [Fact]
    public Task Dialog_Buttons_Return_Their_Index_And_Esc_Returns_Zero() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        var dialogs = flow.Main.Dialogs;
        var request = new DialogRequest { Title = "T", Badge = DialogIcon.Warn, CancelText = "Abbrechen", SecondaryText = "Zweit", PrimaryText = "Los" };

        var a = dialogs.ShowAsync(request);
        Assert.True(dialogs.IsOpen);
        Assert.True(flow.Main.IsOverlayOpen);
        dialogs.Current!.PrimaryCommand.Execute(null);
        Assert.Equal(2, await a);
        Assert.False(dialogs.IsOpen);

        var b = dialogs.ShowAsync(request);
        dialogs.Current!.SecondaryCommand.Execute(null);
        Assert.Equal(1, await b);

        var c = dialogs.ShowAsync(request);
        dialogs.Current!.CancelButtonCommand.Execute(null);
        Assert.Equal(0, await c);

        var d = dialogs.ShowAsync(request);
        Assert.True(flow.Main.HandleEscape());
        Assert.Equal(0, await d);
        Assert.False(flow.Main.HandleEscape());   // nothing open any more
    });

    [Fact]
    public Task Dialog_Is_Pushed_Aside_By_The_Next_And_Old_Buttons_Do_Not_Close_It() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        var dialogs = flow.Main.Dialogs;
        var first = dialogs.ShowAsync(new DialogRequest { Title = "Erst", Badge = DialogIcon.Warn, PrimaryText = "OK" });
        var firstVm = dialogs.Current!;

        var second = dialogs.ShowAsync(new DialogRequest { Title = "Zweit", Badge = DialogIcon.Warn, PrimaryText = "OK" });
        Assert.Equal(DialogService.Interrupted, await first);

        firstVm.PrimaryCommand.Execute(null);   // button of the old dialog
        Assert.True(dialogs.IsOpen);
        Assert.Equal("Zweit", dialogs.Current!.Title);
        Assert.False(second.IsCompleted);

        dialogs.Close(2);
        Assert.Equal(2, await second);
    });

    [Fact]
    public Task Uninstall_Launcher_Dialog_Checkbox_Adds_Mods_And_Changes_The_Button() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        var dialogs = flow.Main.Dialogs;
        var task = dialogs.ShowUninstallLauncherAsync(@"C:\Programme\Launcher",
            [new ModToRemove("TOR", @"D:\Mods\TOR", 300L * 1024 * 1024), new ModToRemove("GMIA", @"D:\Mods\GMIA", 200L * 1024 * 1024)]);
        var vm = dialogs.Current!;

        Assert.True(vm.HasCheck);
        Assert.Equal("Mods auch entfernen", vm.CheckText);
        Assert.Equal("2 Mods, 500 MB", vm.CheckSub);
        Assert.Equal("Launcher entfernen", vm.PrimaryText);
        Assert.Contains(@"Mod-Ordner: D:\Mods\GMIA", vm.Details, StringComparison.Ordinal);

        vm.IsChecked = true;
        Assert.Equal("Alles endgültig löschen", vm.PrimaryText);
        Assert.Equal(["TOR", "GMIA"], vm.LinesAfter.Select(l => l.Text));

        vm.PrimaryCommand.Execute(null);
        Assert.Equal((2, true), await task);
    });

    [Fact]
    public Task Report_Copy_Retries_A_Busy_Clipboard_And_Shows_Feedback_For_Two_Seconds() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        flow.Ui.ClipboardFailures = 2;
        var gate = new GateDelay();
        var report = new ReportService(flow.Test.Core, flow.Ui, flow.Ui, null);
        var button = new ReportButtonViewModel(report, gate, "Bericht kopieren");

        var run = button.CopyCommand.ExecuteAsync(null);
        await Flow.Until(() => button.Text != "Bericht kopieren", "Feedback");
        Assert.Equal("✔ Kopiert", button.Text);
        Assert.Equal("Problembericht kopiert", button.AccessibleName);
        Assert.Equal(3, flow.Ui.ClipboardAttempts);
        Assert.StartsWith("Among Goose Mod Launcher – Problembericht", flow.Ui.ClipboardText, StringComparison.Ordinal);
        Assert.Contains(TimeSpan.FromMilliseconds(80), flow.Ui.Delays);

        gate.Gate.SetResult();
        await run;
        Assert.Equal("Bericht kopieren", button.Text);
        Assert.Null(button.AccessibleName);
    });

    [Fact]
    public Task Report_Copy_Gives_Up_After_Five_Attempts() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        flow.Ui.ClipboardFailures = 99;
        var button = new ReportButtonViewModel(new ReportService(flow.Test.Core, flow.Ui, flow.Ui, null), new GateDelay(), "Bericht kopieren");

        _ = button.CopyCommand.ExecuteAsync(null);
        await Flow.Until(() => button.Text != "Bericht kopieren", "Feedback");
        Assert.Equal("Nicht kopiert", button.Text);
        Assert.Equal(ReportService.Attempts, flow.Ui.ClipboardAttempts);
    });

    [Fact]
    public Task Guard_Turns_An_Unexpected_Error_Into_The_Crash_Dialog_And_Counts_Repeats() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        var crash = flow.Ctx.Crash;
        var now = new DateTime(2026, 12, 13, 10, 0, 0, DateTimeKind.Utc);
        crash.UtcNow = () => now;
        var a = flow.Main.Dialogs.ShowAsync(new DialogRequest { Title = "Offen", Badge = DialogIcon.Warn, PrimaryText = "OK" });

        Func<Task> broken = () => throw new InvalidOperationException("kaputt");
        await crash.Guard(broken);

        Assert.Equal(DialogService.Interrupted, await a);   // an open dialog yields to the error message
        var dialog = flow.Main.Dialogs.Current!;
        Assert.Equal("Da ist etwas schiefgelaufen", dialog.Title);
        Assert.Equal("Problembericht kopieren", dialog.SecondaryText);
        Assert.Equal("OK", dialog.PrimaryText);
        Assert.StartsWith("InvalidOperationException: ", dialog.Details, StringComparison.Ordinal);

        // "Problembericht kopieren" copies and does not close
        dialog.SecondaryCommand.Execute(null);
        Assert.True(flow.Main.Dialogs.IsOpen);

        // The same error right after: no second dialog, only one line in the log
        await crash.Guard(broken);
        Assert.Same(dialog, flow.Main.Dialogs.Current);
        flow.Main.Dialogs.Close(2);
        string log = flow.ReadLog();
        Assert.Contains("Derselbe Fehler noch einmal (2×): InvalidOperationException", log, StringComparison.Ordinal);
    });

    [Fact]
    public Task Fatal_Error_Replaces_A_Normal_Crash_Dialog() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        var crash = flow.Ctx.Crash;
        crash.HandleUiException(new InvalidOperationException("erst"));
        Assert.Equal("Da ist etwas schiefgelaufen", flow.Main.Dialogs.Current!.Title);

        var fatal = crash.HandleFatalAsync(new InvalidOperationException("dann"));
        Assert.Equal("Der Launcher muss beendet werden", flow.Main.Dialogs.Current!.Title);
        Assert.Equal("Beenden", flow.Main.Dialogs.Current.PrimaryText);
        flow.Main.Dialogs.Close(2);
        await fatal;
    });
}

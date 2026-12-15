using AmongGooseInstaller.App.Startup;
using AmongGooseInstaller.Tests.Styles;
using AmongGooseInstaller.Tests.Views;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;

namespace AmongGooseInstaller.Tests.Startup;

/// <summary>Error trap with the Avalonia dispatcher (headless) and the real main window.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public class ErrorTrapTests
{
    private static string ReadLog(ViewScene scene) => File.ReadAllText(scene.Test.Core.Log.FilePath);

    [AvaloniaFact]
    public void Exception_On_The_Ui_Thread_Shows_D10_And_The_Launcher_Keeps_Running()
    {
        using var scene = new ViewScene().WithRows().Show();
        var message = new RecordingMessage();
        int shutdowns = 0;
        using var traps = new ErrorTraps(scene.Test.Core.Log, message) { Shutdown = () => shutdowns++ };
        traps.AttachDispatcher();
        traps.AttachWindow(scene.Main.Context.Crash, () => scene.Window.IsLoaded);

        Dispatcher.UIThread.Post(() => throw new InvalidOperationException("Zustand kaputt"));
        Assert.True(StylePreview.PumpUntil(() => scene.Main.Dialogs.IsOpen, 5000), "Problem report dialog does not appear");

        var d10 = scene.Main.Dialogs.Current!;
        Assert.Equal("Da ist etwas schiefgelaufen", d10.Title);
        Assert.Equal("Problembericht kopieren", d10.SecondaryText);
        Assert.Equal("OK", d10.PrimaryText);
        Assert.Contains("InvalidOperationException: ", d10.Details, StringComparison.Ordinal);
        Assert.Empty(message.Shown);
        Assert.Equal(0, shutdowns);
        Assert.True(scene.Window.IsVisible);
        Assert.Contains("Unerwarteter Fehler", ReadLog(scene), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void Exception_Before_The_Window_Is_Loaded_Shows_The_Native_Message_And_Ends()
    {
        using var scene = new ViewScene();
        var message = new RecordingMessage();
        int shutdowns = 0;
        using var traps = new ErrorTraps(scene.Test.Core.Log, message) { Shutdown = () => shutdowns++ };
        traps.AttachDispatcher();
        traps.AttachWindow(scene.Main.Context.Crash, () => false);

        Dispatcher.UIThread.Post(() => throw new InvalidOperationException("Aufbau kaputt"));
        Assert.True(StylePreview.PumpUntil(() => shutdowns > 0, 5000), "no end");

        var (title, text) = Assert.Single(message.Shown);
        Assert.Equal("Among Goose – Mod Launcher", title);
        Assert.Equal("Der Launcher konnte nicht geöffnet werden. Starte ihn bitte noch einmal.\n\nDetails stehen im Protokoll launcher.log.", text);
        Assert.False(scene.Main.Dialogs.IsOpen);
        Assert.Contains("Unerwarteter Fehler beim Öffnen des Fensters, der Launcher wird beendet", ReadLog(scene), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void Fatal_Error_Shows_D10_In_Its_Own_Message_Loop_Until_It_Is_Closed()
    {
        using var scene = new ViewScene().WithRows().Show();
        var message = new RecordingMessage();
        using var traps = new ErrorTraps(scene.Test.Core.Log, message);
        traps.AttachWindow(scene.Main.Context.Crash, () => scene.Window.IsLoaded);

        // Runs in the message loop of the fatal error: look at D10 and press "Beenden"
        string? title = null, primary = null;
        Dispatcher.UIThread.Post(() =>
        {
            title = scene.Main.Dialogs.Current?.Title;
            primary = scene.Main.Dialogs.Current?.PrimaryText;
            scene.Main.Dialogs.Close(2);
        }, DispatcherPriority.Background);

        traps.HandleFatal(new InvalidOperationException("Hintergrund kaputt"));   // returns only after closing

        Assert.Equal("Der Launcher muss beendet werden", title);
        Assert.Equal("Beenden", primary);
        Assert.False(scene.Main.Dialogs.IsOpen);
        Assert.Empty(message.Shown);
        Assert.Contains("Unerwarteter Fehler, der Launcher wird beendet", ReadLog(scene), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void Fatal_Error_From_Another_Thread_Waits_For_D10_On_The_Ui_Thread()
    {
        using var scene = new ViewScene().WithRows().Show();
        using var traps = new ErrorTraps(scene.Test.Core.Log, new RecordingMessage());
        traps.AttachWindow(scene.Main.Context.Crash, () => scene.Window.IsLoaded);

        // The trap's message loop runs nested in that of the test; therefore a tick inside it checks
        string? title = null;
        bool waitedForD10 = false;
        Task? background = null;
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(10), DispatcherPriority.Background, (s, _) =>
        {
            if (!scene.Main.Dialogs.IsOpen) return;
            ((DispatcherTimer)s!).Stop();
            title = scene.Main.Dialogs.Current!.Title;
            waitedForD10 = background is { IsCompleted: false };   // the foreign thread waits until D10 is closed
            scene.Main.Dialogs.Close(2);
        });
        background = Task.Run(() => traps.HandleFatal(new IOException("Platte weg")), TestContext.Current.CancellationToken);
        Assert.True(StylePreview.PumpUntil(() => background.IsCompleted, 10000), "Handler does not return");
        timer.Stop();

        Assert.Equal("Der Launcher muss beendet werden", title);
        Assert.True(waitedForD10);
    }

    [AvaloniaFact]
    public void Fatal_Error_Without_A_Window_Shows_The_Native_Message_Of_1_3_0()
    {
        using var scene = new ViewScene();
        var message = new RecordingMessage();
        using var traps = new ErrorTraps(scene.Test.Core.Log, message);

        traps.HandleFatal(new InvalidOperationException("early"));

        var (title, text) = Assert.Single(message.Shown);
        Assert.Equal("Among Goose – Mod Launcher", title);
        Assert.Equal("Ein unerwarteter Fehler ist aufgetreten, und der Launcher muss beendet werden. Starte ihn danach einfach neu.", text);
        Assert.Contains("Unerwarteter Fehler, der Launcher wird beendet", ReadLog(scene), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void Unobserved_Task_Error_Is_Only_Logged()
    {
        using var scene = new ViewScene();
        var message = new RecordingMessage();
        using var traps = new ErrorTraps(scene.Test.Core.Log, message);
        var e = new UnobservedTaskExceptionEventArgs(new AggregateException(new IOException("weg")));

        traps.HandleUnobserved(e);

        Assert.True(e.Observed);
        Assert.Empty(message.Shown);
        Assert.False(scene.Main.Dialogs.IsOpen);
        Assert.Contains("Unbeachteter Fehler in einer Hintergrundaufgabe", ReadLog(scene), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void Traps_Detach_On_Dispose()
    {
        using var scene = new ViewScene();
        var message = new RecordingMessage();
        var traps = new ErrorTraps(scene.Test.Core.Log, message) { Shutdown = () => { } };
        traps.AttachProcess();
        traps.AttachDispatcher();
        traps.Dispose();

        // Without a trap Avalonia does not catch the error: it arrives when the jobs are run
        Dispatcher.UIThread.Post(() => throw new InvalidOperationException("without handler"));
        Assert.Throws<InvalidOperationException>(() => Dispatcher.UIThread.RunJobs());
        Assert.Empty(message.Shown);
    }
}

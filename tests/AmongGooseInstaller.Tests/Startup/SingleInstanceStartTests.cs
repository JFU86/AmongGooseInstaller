using AmongGooseInstaller.App.Services;
using AmongGooseInstaller.App.Startup;
using AmongGooseInstaller.Core.Launcher;
using AmongGooseInstaller.Core.Net;
using AmongGooseInstaller.Tests.Core;
using AmongGooseInstaller.Tests.Flows;

namespace AmongGooseInstaller.Tests.Startup;

/// <summary>
/// Single instance as in Main and App: the first start holds the mutex and listens on the pipe, a second
/// does not get it, hands over its command and ends. Own names per test, never those of the real launcher.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public class SingleInstanceStartTests
{
    /// <summary>
    /// Waiting times short instead of immediate: "catching up" checks every 2 s and would otherwise run without a pause. The Steam tick does not run in
    /// this test (no loading).
    /// </summary>
    private sealed class ShortDelay : IDelay
    {
        public Task Delay(TimeSpan time, CancellationToken cancel = default) => Task.Delay(TimeSpan.FromMilliseconds(20), cancel);
    }

    private static (SingleInstance First, SingleInstance Second) Pair(TestCore core)
    {
        string id = Guid.NewGuid().ToString("N");
        var first = new SingleInstance(core.Core.Log, new FakeEffects(), @"Local\AmongUsModLauncher.StartTest." + id, "AmongUsModLauncher-StartTest-" + id);
        return (first, new SingleInstance(core.Core.Log, new FakeEffects(), first.MutexName, first.PipeName));
    }

    /// <summary>
    /// Done as soon as the next command is processed on the UI thread: after the handler of the App (attached earlier,
    /// so it runs earlier) enqueue a job of its own and wait for it.
    /// </summary>
    private static Task AfterCommandOnUi(SingleInstance instance, FakeUi ui)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        instance.SecondStart += _ => ui.Post(() => done.TrySetResult());
        return done.Task;
    }

    /// <summary>Waiting that ends on a thread of the pool without a synchronization context (as ConfigureAwait(false)).</summary>
    private sealed class PoolDelay : IDelay
    {
        public async Task Delay(TimeSpan time, CancellationToken cancel = default) =>
            await Task.Delay(TimeSpan.FromMilliseconds(20), cancel).ConfigureAwait(false);
    }

    /// <summary>Second start as in Main, on a thread of its own (a mutex belongs to the thread that acquires it).</summary>
    private static Task<string> SecondStartAsync(SingleInstance second, string[] args) => Task.Run(() =>
    {
        var plan = StartPlan.Decide(args);
        using Mutex? mutex = second.Claim(plan.MutexWaitMs);
        if (mutex != null) return "got the mutex";
        var what = plan.WhenMutexTaken(args, () => false);
        if (what == WithoutMutex.HandOver) second.HandOver(SingleInstance.CommandFrom(args));
        return what.ToString();
    });

    [Fact]
    public Task Second_Start_Hands_Its_Mod_Over_The_Pipe_And_The_First_Starts_It() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow(args: ["--launch", "Fehlt"]);
        using var refusing = LocalHttpServer.Refusing();
        var (first, second) = Pair(flow.Test);
        using Mutex? mutex = first.Claim(0);
        Assert.NotNull(mutex);

        // As App.Compose and App.ConnectInstance: hand the mutex to the single instance, with the mutex listen on the pipe
        var main = AppServices.CreateMain(flow.Test.Core, flow.Ui.Platform, ["--launch", "Fehlt"], first, mutex);
        Assert.True(main.InstanceService.OwnsInstance);
        using var stop = App.App.ConnectInstance(main, claimLater: false);
        try
        {
            await main.InitializeAsync();
            // Start via icon and loading of the list are done (otherwise "Keine Verbindung" overwrites the message)
            await Flow.Until(() => !main.Context.Busy.LaunchPreparing && !main.Install.IsLoading, "Start via shortcut and loading done");
            int fronted = flow.Ui.Fronted;

            Assert.Equal("HandOver", await SecondStartAsync(second, ["--launch", "Among Us TOR"]));

            await Flow.Until(() => flow.ReadLog().Contains("Zweiter Start über das Symbol von Among Us TOR", StringComparison.Ordinal), "Command arrives");
            Assert.True(flow.Ui.Fronted > fronted);
            // The mod does not exist: the start reports it as on a click on its icon
            await Flow.Until(() => main.Status.Message.StartsWith("Among Us TOR ist nicht installiert.", StringComparison.Ordinal), "Start attempt");

            Assert.Equal("HandOver", await SecondStartAsync(second, ["--UNINSTALL"]));
            await Flow.Until(() => flow.ReadLog().Contains("Zweiter Start: Deinstallieren aus Windows → Apps", StringComparison.Ordinal), "Uninstall arrives");
        }
        finally
        {
            main.InstanceService.Release();
            main.OnClosed();
        }
        Assert.False(main.InstanceService.OwnsInstance);
        Assert.EndsWith("Ende", flow.ReadLog().TrimEnd(), StringComparison.Ordinal);
        // After the end, a new start gets the role
        Assert.Equal("got the mutex", await SecondStartAsync(second, []));
    });

    [Fact]
    public async Task Second_Start_Allows_The_Foreground_Before_It_Sends()
    {
        using var core = new TestCore();
        string id = Guid.NewGuid().ToString("N");
        var firstEffects = new FakeEffects();
        var secondEffects = new FakeEffects();
        var first = new SingleInstance(core.Core.Log, firstEffects, @"Local\AmongUsModLauncher.StartTest." + id, "AmongUsModLauncher-StartTest-" + id);
        var second = new SingleInstance(core.Core.Log, secondEffects, first.MutexName, first.PipeName);
        var allowedWhenReceived = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        first.SecondStart += _ => allowedWhenReceived.TrySetResult(secondEffects.Allowed);
        first.Listen();

        // Windows lets only the process with the last input event give away the foreground; that is the
        // second start (double click), so it allows it before sending. The first never calls it itself.
        second.HandOver(SingleInstance.LaunchPrefix + "TOR");
        Assert.Equal(1, await allowedWhenReceived.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        Assert.Equal(0, firstEffects.Allowed);
    }

    [Fact]
    public Task Command_Before_Loading_Is_Kept_Until_The_Window_Is_Ready() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow(args: ["--launch", "Fehlt"]);
        using var refusing = LocalHttpServer.Refusing();
        var (first, second) = Pair(flow.Test);
        using Mutex? mutex = first.Claim(0);
        var main = AppServices.CreateMain(flow.Test.Core, flow.Ui.Platform, ["--launch", "Fehlt"], first, mutex);
        using var stop = App.App.ConnectInstance(main, claimLater: false);
        var handled = AfterCommandOnUi(first, flow.Ui);
        try
        {
            Assert.Equal("HandOver", await SecondStartAsync(second, []));
            // Wait for arrival on the UI thread; before loading only remembered, not brought to the front
            await handled.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            Assert.Equal(0, flow.Ui.Fronted);

            await main.InitializeAsync();
            Assert.Equal(1, flow.Ui.Fronted);
            Assert.Contains("Zweiter Start: Fenster nach vorn", flow.ReadLog(), StringComparison.Ordinal);
        }
        finally
        {
            main.InstanceService.Release();
            main.OnClosed();
        }
    });

    [Fact]
    public Task After_Setup_Without_Mutex_Runs_Anyway_And_Takes_Over_When_The_Old_Launcher_Ends() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        var (first, second) = Pair(flow.Test);

        // The previous launcher holds the mutex on its own thread until it "ends"
        using var claimed = new ManualResetEventSlim();
        using var end = new ManualResetEventSlim();
        var old = new Thread(() =>
        {
            using Mutex? m = first.Claim(0);
            claimed.Set();
            end.Wait();
            m?.ReleaseMutex();
        });
        old.Start();
        Assert.True(claimed.Wait(5000, TestContext.Current.CancellationToken));

        string[] args = ["--after-setup", @"C:\Downloads\AmongUsModInstaller.exe", "1"];
        var plan = StartPlan.Decide(args);
        Assert.Null(second.Claim(0));   // Main waited up to 20 s (plan.MutexWaitMs); here without waiting
        Assert.Equal(WithoutMutex.ClaimLater, plan.WhenMutexTaken(args, () => true));

        var ui = new UiPlatform(flow.Ui, flow.Ui, flow.Ui, flow.Ui, null, new ShortDelay());
        var main = AppServices.CreateMain(flow.Test.Core, ui, args, second, mutex: null);
        Assert.False(main.InstanceService.OwnsInstance);
        using var stop = App.App.ConnectInstance(main, claimLater: true);
        try
        {
            await Task.Delay(200, TestContext.Current.CancellationToken);
            Assert.False(main.InstanceService.OwnsInstance);   // the previous one is still open

            end.Set();
            old.Join();
            await Flow.Until(() => main.InstanceService.OwnsInstance, "Role taken over");
            Assert.Contains("Der vorige Launcher ist zu, dieser ist jetzt der einzige", flow.ReadLog(), StringComparison.Ordinal);

            // Now it listens on the pipe: a third start hands over to it (remembered before loading, no error)
            var third = new SingleInstance(flow.Test.Core.Log, new FakeEffects(), first.MutexName, first.PipeName);
            Assert.Equal("HandOver", await SecondStartAsync(third, ["--launch", "TOR"]));
        }
        finally
        {
            main.InstanceService.Release();
            main.OnClosed();
        }
    });

    [Fact]
    public Task Claim_Later_Takes_The_Mutex_On_The_Ui_Thread_Even_When_The_Wait_Ends_Elsewhere() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        var (first, second) = Pair(flow.Test);
        using var claimed = new ManualResetEventSlim();
        using var end = new ManualResetEventSlim();
        var old = new Thread(() =>
        {
            using Mutex? m = first.Claim(0);
            claimed.Set();
            end.Wait();
            m?.ReleaseMutex();
        });
        old.Start();
        Assert.True(claimed.Wait(5000, TestContext.Current.CancellationToken));

        var ui = new UiPlatform(flow.Ui, flow.Ui, flow.Ui, flow.Ui, null, new PoolDelay());
        var main = AppServices.CreateMain(flow.Test.Core, ui, [], second, mutex: null);
        using var stop = new CancellationTokenSource();
        try
        {
            // Started without a synchronization context: every wait ends on a thread of the pool
            var claiming = Task.Run(() => main.InstanceService.ClaimLaterAsync(main.HandleCommand, stop.Token), TestContext.Current.CancellationToken);
            end.Set();
            old.Join();
            await claiming.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            Assert.True(main.InstanceService.OwnsInstance);

            // Release like desktop.Exit on the UI thread. ReleaseMutex throws if another thread holds the mutex
            // (Release itself swallows that); afterwards a start on a fresh thread gets the role.
            var held = main.InstanceService.Mutex!;
            var error = Record.Exception(held.ReleaseMutex);
            Assert.True(error == null, "Mutex is not owned by the UI thread: " + error?.Message);
            main.InstanceService.Mutex = null;
            bool taken = false;
            var fresh = new Thread(() =>
            {
                using Mutex? m = new SingleInstance(flow.Test.Core.Log, new FakeEffects(), first.MutexName, first.PipeName).Claim(0);
                taken = m != null;
                m?.ReleaseMutex();
            });
            fresh.Start();
            fresh.Join();
            Assert.True(taken, "a new start did not get the mutex");
        }
        finally
        {
            stop.Cancel();
            main.InstanceService.Release();
            main.OnClosed();
        }
    });

    [Fact]
    public async Task Inbox_Delivers_Waiting_Commands_First_Then_New_Ones_Each_Once_In_Order()
    {
        var inbox = new SecondStartInbox();
        inbox.Receive(SingleInstance.LaunchPrefix + "TOR");
        inbox.Receive(null);
        var got = new List<string?>();

        // Second starts also arrive during the handover: none is lost, none comes twice
        using var go = new ManualResetEventSlim();
        var sender = Task.Run(() =>
        {
            go.Wait();
            for (int i = 0; i < 500; i++) inbox.Receive("n" + i.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }, TestContext.Current.CancellationToken);
        go.Set();
        inbox.Deliver(command => { lock (got) got.Add(command); });
        await sender;
        inbox.Receive(SingleInstance.UninstallCommand);

        Assert.Equal(503, got.Count);
        Assert.Equal(SingleInstance.LaunchPrefix + "TOR", got[0]);
        Assert.Null(got[1]);
        Assert.Equal(Enumerable.Range(0, 500).Select(i => "n" + i.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                     got.Skip(2).Take(500));
        Assert.Equal(SingleInstance.UninstallCommand, got[^1]);
        Assert.Throws<InvalidOperationException>(() => inbox.Deliver(_ => { }));
    }

    [Fact]
    public Task Main_Listens_From_The_Mutex_On_So_A_Start_Before_The_Window_Arrives_Once() => UiThread.RunAsync(async () =>
    {
        using var flow = new Flow();
        using var refusing = LocalHttpServer.Refusing();
        var (first, second) = Pair(flow.Test);
        using Mutex? mutex = first.Claim(0);
        Assert.NotNull(mutex);

        // As Main: listen on the pipe directly after the mutex; the window does not exist yet
        var inbox = SecondStartInbox.Listen(first);
        Assert.Equal("HandOver", await SecondStartAsync(second, ["--launch", "Among Us TOR"]));

        var main = AppServices.CreateMain(flow.Test.Core, flow.Ui.Platform, [], first, mutex);
        var handled = AfterCommandOnUi(first, flow.Ui);
        using var stop = App.App.ConnectInstance(main, claimLater: false, inbox);
        try
        {
            await main.InitializeAsync();
            await Flow.Until(() => flow.ReadLog().Contains("Zweiter Start über das Symbol von Among Us TOR", StringComparison.Ordinal), "collected command arrives");

            // After loading: one more start arrives exactly once (no second listener on the pipe)
            Assert.Equal("HandOver", await SecondStartAsync(second, []));
            await handled.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            await Flow.Until(() => flow.ReadLog().Contains("Zweiter Start: Fenster nach vorn", StringComparison.Ordinal), "new command arrives");
            string log = flow.ReadLog();
            Assert.Equal(1, Count(log, "Zweiter Start über das Symbol von Among Us TOR"));
            Assert.Equal(1, Count(log, "Zweiter Start: Fenster nach vorn"));
        }
        finally
        {
            main.InstanceService.Release();
            main.OnClosed();
        }
    });

    private static int Count(string text, string part)
    {
        int count = 0;
        for (int at = text.IndexOf(part, StringComparison.Ordinal); at >= 0; at = text.IndexOf(part, at + part.Length, StringComparison.Ordinal))
            count++;
        return count;
    }
}

using System.Reflection;
using AmongGooseInstaller.App.Platform;
using Avalonia.Headless.XUnit;

namespace AmongGooseInstaller.Tests.Startup;

/// <summary>
/// Guard for the private API behind <see cref="RenderRate"/> (60 frames/s): breaks if an Avalonia update renames or removes
/// one of the types or members or changes their signature. Then the limit no longer takes effect, and the
/// CPU load during animations rises again.
/// </summary>
public class RenderRateTests
{
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    private static Type Avalonia(string nameWithAssembly)
    {
        var type = Type.GetType(nameWithAssembly, throwOnError: false);
        Assert.True(type != null, "Type missing: " + nameWithAssembly);
        return type!;
    }

    [Fact]
    public void Private_Avalonia_Api_For_The_Render_Rate_Still_Exists()
    {
        var locator = Avalonia(RenderRate.LocatorType);
        var resolver = Avalonia(RenderRate.ResolverType);
        var loopInterface = Avalonia(RenderRate.RenderLoopInterface);
        var timerInterface = Avalonia(RenderRate.RenderTimerInterface);
        var loop = Avalonia(RenderRate.LoopType + ", Avalonia.Base");
        var timer = Avalonia(RenderRate.TimerType + ", Avalonia.Base");

        var current = locator.GetMethod("get_Current", Any);
        Assert.True(current is { IsStatic: true }, "AvaloniaLocator.Current missing");
        Assert.Equal(resolver, current!.ReturnType);
        Assert.True(resolver.IsAssignableFrom(locator));

        var getService = locator.GetMethod("GetService", Any, [typeof(Type)]);
        Assert.True(getService is { IsStatic: false }, "AvaloniaLocator.GetService(Type) missing");
        Assert.Equal(typeof(object), getService!.ReturnType);

        Assert.True(loopInterface.IsAssignableFrom(loop), "DefaultRenderLoop is not an IRenderLoop");
        var getTimer = loop.GetMethod("get_Timer", Any, Type.EmptyTypes);
        Assert.True(getTimer is { IsStatic: false }, "DefaultRenderLoop.Timer missing");
        Assert.Equal(timerInterface, getTimer!.ReturnType);

        Assert.True(timerInterface.IsAssignableFrom(timer), "SleepLoopRenderTimer is not an IRenderTimer");
        var setFps = timer.GetMethod("set_DesiredFps", Any, [typeof(int)]);
        var getFps = timer.GetMethod("get_DesiredFps", Any, Type.EmptyTypes);
        Assert.True(setFps is { IsStatic: false } && setFps.ReturnType == typeof(void), "SleepLoopRenderTimer.DesiredFps (set) missing");
        Assert.True(getFps is { IsStatic: false } && getFps.ReturnType == typeof(int), "SleepLoopRenderTimer.DesiredFps (get) missing");

        // The check by name in TryApply matches the types
        Assert.Equal(RenderRate.LoopType, loop.FullName);
        Assert.Equal(RenderRate.TimerType, timer.FullName);
    }

    [Fact]
    public void Desired_Fps_Of_A_Sleep_Loop_Timer_Can_Be_Set_Through_The_Accessors()
    {
        // Real timer at 144 frames/s as on a 144 Hz screen; then 60 via the same members as in TryApply
        var timerType = Avalonia(RenderRate.TimerType + ", Avalonia.Base");
        var ctor = timerType.GetConstructor(Any, [typeof(int)]);
        Assert.True(ctor != null, "SleepLoopRenderTimer(int) missing");
        object timer = ctor!.Invoke([144]);
        try
        {
            timerType.GetMethod("set_DesiredFps", Any)!.Invoke(timer, [RenderRate.FramesPerSecond]);
            Assert.Equal(RenderRate.FramesPerSecond, timerType.GetMethod("get_DesiredFps", Any)!.Invoke(timer, null));
        }
        finally
        {
            (timer as IDisposable)?.Dispose();
        }
    }

    [AvaloniaFact]
    public void Try_Apply_Never_Throws_With_Another_Render_Loop()
    {
        // Headless has a different tick: default stays, no exception
        Assert.False(RenderRate.TryApply());
        Assert.Null(RenderRate.ReadCurrent());
    }

    // ── Seam RenderRate.Access: errors from Avalonia, wrong types, reset ─────────

    private sealed class FakeLocator;
    private sealed class FakeLoop;
    private sealed class FakeTimer { public int Fps = 144; }
    private sealed class OtherLocator;

    /// <summary>Accesses to invented types; individual accesses can be replaced by throwing ones.</summary>
    private static RenderRate.Access Fake(FakeTimer timer, object? locator = null, List<string>? calls = null) => new(
        () => typeof(IDisposable),
        () => locator ?? new FakeLocator(),
        (_, _) => { calls?.Add("GetService"); return new FakeLoop(); },
        _ => timer,
        (t, fps) => ((FakeTimer)t).Fps = fps,
        t => ((FakeTimer)t).Fps,
        typeof(FakeLocator).FullName!, typeof(FakeLoop).FullName!, typeof(FakeTimer).FullName!);

    [Fact]
    public void Apply_Sets_60_And_Reports_The_Rate_Before()
    {
        var timer = new FakeTimer();
        var outcome = RenderRate.Apply(Fake(timer));
        Assert.Equal(new RenderRate.Outcome(true, 144, null), outcome);
        Assert.Equal(RenderRate.FramesPerSecond, timer.Fps);
        Assert.Equal(RenderRate.FramesPerSecond, RenderRate.Read(Fake(timer)));
    }

    [Fact]
    public void Apply_Returns_False_Instead_Of_Throwing_When_Avalonia_Throws()
    {
        var timer = new FakeTimer();
        Exception[] errors =
        [
            new ArgumentOutOfRangeException("value"), new BadImageFormatException("kaputt"), new MissingMethodException("weg"),
            new InvalidCastException(), new NotSupportedException(),
        ];
        foreach (var error in errors)
        {
            var throwingSetter = Fake(timer) with { SetFps = (_, _) => throw error };
            var setter = RenderRate.Apply(throwingSetter);
            Assert.False(setter.Applied);
            Assert.Contains(error.GetType().Name, setter.Problem, StringComparison.Ordinal);

            var throwingService = Fake(timer) with { GetService = (_, _) => throw error };
            Assert.False(RenderRate.Apply(throwingService).Applied);
            Assert.Null(RenderRate.Read(throwingService));
        }
        Assert.Equal(144, timer.Fps);
    }

    [Fact]
    public void Apply_Never_Hands_A_Foreign_Locator_To_Get_Service()
    {
        var calls = new List<string>();
        var outcome = RenderRate.Apply(Fake(new FakeTimer(), new OtherLocator(), calls));
        Assert.False(outcome.Applied);
        Assert.Contains(typeof(OtherLocator).FullName!, outcome.Problem, StringComparison.Ordinal);
        Assert.Empty(calls);
    }

    [Fact]
    public void Keeper_Logs_The_Start_Then_Only_Real_Resets_And_A_Problem_Once()
    {
        var timer = new FakeTimer();
        var log = new List<string>();
        var keeper = new RenderRate.Keeper(Fake(timer), log.Add);

        Assert.True(keeper.First());
        Assert.Equal(144, keeper.Initial);
        Assert.Equal(["Bildrate 60 gesetzt (Vorgabe von Avalonia 144)"], log);

        // Activating, opening, screens without a change of the rate: nothing in the log
        for (int i = 0; i < 5; i++) keeper.Again();
        Assert.Single(log);

        // Avalonia resets on WM_DISPLAYCHANGE (UpdateTimerFps): 60 again, one line
        timer.Fps = 144;
        keeper.Again();
        Assert.Equal(RenderRate.FramesPerSecond, timer.Fps);
        Assert.Equal("Bildrate war wieder 144, erneut 60 gesetzt", log[^1]);
        Assert.Equal(2, log.Count);

        // A failure is recorded only once
        var failing = new RenderRate.Keeper(Fake(timer) with { SetFps = (_, _) => throw new ArgumentException("nein") }, log.Add);
        timer.Fps = 144;
        Assert.False(failing.First());
        failing.Again();
        failing.Again();
        Assert.Equal(3, log.Count);
        Assert.StartsWith("Bildrate: Vorgabe von Avalonia (ArgumentException", log[^1], StringComparison.Ordinal);
    }
}

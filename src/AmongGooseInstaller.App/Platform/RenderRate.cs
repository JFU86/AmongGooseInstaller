using System.Runtime.CompilerServices;
using AmongGooseInstaller.Core.Text;
using Avalonia.Controls;
using Avalonia.Threading;

namespace AmongGooseInstaller.App.Platform;

/// <summary>
/// Limit the render rate to 60 frames/s (operator decision 2026-12-13). Avalonia 12 draws
/// at the highest refresh rate of all screens (144 Hz here); software rendering copies every frame whole.
/// Pulse and shimmer thus cost about 50 % of one core, with 60 frames/s and region clipping 8 %.
/// Avalonia offers no public setting for this; <c>SleepLoopRenderTimer.DesiredFps</c> is set
/// through private API. If it is missing after an update, Avalonia's default stays;
/// the test <c>RenderRateTests</c> then fails.
/// </summary>
/// <remarks>
/// Where Avalonia.Win32 12.2.1 sets the rate (IL of <c>Win32Platform</c> read): once in <c>Initialize</c> and on
/// <c>WM_DISPLAYCHANGE</c> in <c>WndProc</c> (<c>UpdateTimerFps</c>, highest <c>Frequency</c> of all screens). There
/// Avalonia first calls <c>Screens.OnChanged</c>, which raises <c>Screens.Changed</c> only later with priority <c>Input</c>,
/// then <c>UpdateTimerFps</c> synchronously; so the reset after <c>Changed</c> comes afterwards.
/// Avalonia.Win32 12.2.1 does not handle <c>WM_POWERBROADCAST</c>; <c>WM_SETTINGCHANGE</c> (work area) only raises
/// <c>Changed</c> without changing the rate. For safety it is also checked on every <c>Activated</c>.
/// </remarks>
internal static class RenderRate
{
    public const int FramesPerSecond = 60;

    internal const string LocatorTypeName = "Avalonia.AvaloniaLocator";
    internal const string LocatorType = LocatorTypeName + ", Avalonia.Base";
    internal const string ResolverType = "Avalonia.IAvaloniaDependencyResolver, Avalonia.Base";
    internal const string RenderLoopInterface = "Avalonia.Rendering.IRenderLoop, Avalonia.Base";
    internal const string RenderTimerInterface = "Avalonia.Rendering.IRenderTimer, Avalonia.Base";
    internal const string LoopType = "Avalonia.Rendering.DefaultRenderLoop";
    internal const string TimerType = "Avalonia.Rendering.SleepLoopRenderTimer";

    [UnsafeAccessor(UnsafeAccessorKind.StaticMethod, Name = "get_Current")]
    [return: UnsafeAccessorType(ResolverType)]
    private static extern object GetLocator([UnsafeAccessorType(LocatorType)] object? _);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "GetService")]
    private static extern object? GetService([UnsafeAccessorType(LocatorType)] object locator, Type type);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_Timer")]
    [return: UnsafeAccessorType(RenderTimerInterface)]
    private static extern object GetTimer([UnsafeAccessorType(LoopType + ", Avalonia.Base")] object loop);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_DesiredFps")]
    private static extern void SetDesiredFps([UnsafeAccessorType(TimerType + ", Avalonia.Base")] object timer, int fps);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_DesiredFps")]
    private static extern int GetDesiredFps([UnsafeAccessorType(TimerType + ", Avalonia.Base")] object timer);

    /// <summary>
    /// Accesses to Avalonia, replaceable in tests. <see cref="Apply"/> checks the type names before it passes an object to
    /// the next access: an <c>UnsafeAccessor</c> with an object of the wrong type would be undefined.
    /// </summary>
    internal sealed record Access(
        Func<Type?> LoopInterface,
        Func<object?> Locator,
        Func<object, Type, object?> GetService,
        Func<object, object?> GetTimer,
        Action<object, int> SetFps,
        Func<object, int> GetFps,
        string LocatorName = LocatorTypeName,
        string LoopName = LoopType,
        string TimerName = TimerType);

    /// <summary>
    /// The real accesses. <c>Type.GetType</c> fetches the type <c>IRenderLoop</c> with a fixed string: the
    /// AOT compiler resolves it at build time and keeps the type.
    /// </summary>
    internal static readonly Access Avalonia = new(
        () => Type.GetType(RenderLoopInterface, throwOnError: false),
        () => GetLocator(null),
        GetService,
        GetTimer,
        SetDesiredFps,
        GetDesiredFps);

    /// <summary>Result of an attempt: set, rate before (0 = not read) and otherwise the reason.</summary>
    internal readonly record struct Outcome(bool Applied, int Before, string? Problem);

    /// <summary>
    /// Find the timer (software and ANGLE rendering on Windows: <c>DefaultRenderLoop</c> with
    /// <c>SleepLoopRenderTimer</c>); null with a reason if it does not exist like this.
    /// </summary>
    private static object? FindTimer(Access access, out string? problem)
    {
        var loopInterface = access.LoopInterface();
        if (loopInterface == null) { problem = Strings.Log_FrameRate_NoLoop; return null; }
        var locator = access.Locator();
        if (locator == null || locator.GetType().FullName != access.LocatorName)
        {
            problem = string.Format(Strings.Log_FrameRate_Locator, locator?.GetType().FullName ?? "null");
            return null;
        }
        var loop = access.GetService(locator, loopInterface);
        if (loop == null || loop.GetType().FullName != access.LoopName)
        {
            problem = string.Format(Strings.Log_FrameRate_Loop, loop?.GetType().FullName ?? "null");
            return null;
        }
        var timer = access.GetTimer(loop);
        if (timer == null || timer.GetType().FullName != access.TimerName)
        {
            problem = string.Format(Strings.Log_FrameRate_Timer, timer?.GetType().FullName ?? "null");
            return null;
        }
        problem = null;
        return timer;
    }

    /// <summary>
    /// Sets the frame rate to <see cref="FramesPerSecond"/>. Never throws: every error (also from Avalonia itself, e.g.
    /// <c>BadImageFormatException</c> or <c>ArgumentException</c> from the setter) yields <c>Applied = false</c>, then
    /// Avalonia's default stays. A saving measure must never prevent the start.
    /// </summary>
    internal static Outcome Apply(Access access)
    {
        try
        {
            var timer = FindTimer(access, out var problem);
            if (timer == null) return new Outcome(false, 0, problem);
            int before = access.GetFps(timer);
            if (before != FramesPerSecond) access.SetFps(timer, FramesPerSecond);
            int after = access.GetFps(timer);
            return after == FramesPerSecond
                ? new Outcome(true, before, null)
                : new Outcome(false, before, string.Format(Strings.Log_FrameRate_AfterSet, after));
        }
        catch (Exception ex)
        {
            return new Outcome(false, 0, $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>Like <see cref="Apply"/> with the real accesses; false = Avalonia's default stays.</summary>
    public static bool TryApply() => Apply(Avalonia).Applied;

    /// <summary>Current rate of the timer; null if it does not exist like this. Never throws.</summary>
    internal static int? Read(Access access)
    {
        try
        {
            var timer = FindTimer(access, out _);
            return timer == null ? null : access.GetFps(timer);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Current rate of the real timer (self-test after the window opened).</summary>
    public static int? ReadCurrent() => Read(Avalonia);

    /// <summary>
    /// Sets once and then again on <c>Opened</c>, <c>Activated</c> and after every <c>Screens.Changed</c>
    /// (Avalonia resets the rate on <c>WM_DISPLAYCHANGE</c>, see the remarks of the class).
    /// </summary>
    /// <param name="log">Log; null in the self-test.</param>
    public static Keeper Attach(Window window, Action<string>? log)
    {
        var keeper = new Keeper(Avalonia, log);
        keeper.First();
        window.Opened += (_, _) => keeper.Again();
        window.Activated += (_, _) => keeper.Again();
        window.Screens.Changed += (_, _) => Dispatcher.UIThread.Post(keeper.Again, DispatcherPriority.Background);
        return keeper;
    }

    /// <summary>
    /// Keeps the rate and writes to the log: always the first time, afterwards only if Avalonia had reset the rate,
    /// a failure only once. Otherwise the log would grow with every activation of the window.
    /// </summary>
    internal sealed class Keeper(Access access, Action<string>? log)
    {
        private bool _problemLogged;

        /// <summary>Rate of Avalonia before the first setting (0 = not read).</summary>
        public int Initial { get; private set; }

        public bool First()
        {
            var outcome = Apply(access);
            Initial = outcome.Before;
            if (outcome.Applied)
                log?.Invoke(string.Format(Strings.Log_FrameRate_Set, FramesPerSecond, outcome.Before));
            else
                LogProblem(outcome.Problem);
            return outcome.Applied;
        }

        public void Again()
        {
            var outcome = Apply(access);
            if (!outcome.Applied)
                LogProblem(outcome.Problem);
            else if (outcome.Before != FramesPerSecond)
                log?.Invoke(string.Format(Strings.Log_FrameRate_Again, outcome.Before, FramesPerSecond));
        }

        private void LogProblem(string? problem)
        {
            if (_problemLogged) return;
            _problemLogged = true;
            log?.Invoke(string.Format(Strings.Log_FrameRate_Default, problem));
        }
    }
}

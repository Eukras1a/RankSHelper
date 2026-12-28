using System.Reflection;
using System.Runtime.CompilerServices;
using RankSHelper.Ui;

namespace RankSHelper;

internal static class StartupWarmup
{
    private const BindingFlags Declared = BindingFlags.DeclaredOnly | BindingFlags.Instance |
        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    internal static void Start(CancellationToken token)
    {
        _ = Task.Run(() =>
        {
            try { Prepare(token); }
            catch (Exception ex)
            {
                if (!token.IsCancellationRequested) Services.Log.Debug(ex, "Startup warmup skipped");
            }
        }, token);
    }

    internal static void Prepare(CancellationToken token)
    {
        if (!RuntimeFeature.IsDynamicCodeCompiled || token.IsCancellationRequested) return;

        Compile(typeof(HuntQuery), nameof(HuntQuery.Update), nameof(HuntQuery.Timing), "ReadRows", "FetchOne");
        Compile(typeof(BearIntervals), nameof(BearIntervals.For));
        Compile(typeof(BearTracker), nameof(BearTracker.Status));
        Compile(typeof(BearData), nameof(BearData.Timers), "Read", "Fetch", "SendBatch");
        Compile(typeof(CounterSync), nameof(CounterSync.Update), nameof(CounterSync.RefreshTiming),
            "LoadCharacter", "ResetView", "Disconnect", "RefreshCountWindows", "CheckCountTiming");
        Compile(typeof(CounterMonitor), nameof(CounterMonitor.Update));
        Compile(typeof(MapPopulation), nameof(MapPopulation.Update));
        Compile(typeof(DiscardMenu), nameof(DiscardMenu.Update));

        Compile(typeof(CounterSync), "Receive", "ApplySnapshot");
        Compile(typeof(HuntQuery), "NotifyOnEntry", "PrintEntry");
        Compile(typeof(UiTheme), nameof(UiTheme.PushTheme));
        Compile(typeof(OverlayStyle), nameof(OverlayStyle.Prepare));
        Compile(typeof(CounterWindow), nameof(CounterWindow.Draw), "DrawHudHeader", "DrawHudActions");
        Compile(typeof(CounterWidgets), nameof(CounterWidgets.DrawCurrent), nameof(CounterWidgets.DrawTargetProgressList));
        Compile(typeof(UiWidgets), nameof(UiWidgets.ActionButton), nameof(UiWidgets.DrawWindowHeader),
            nameof(UiWidgets.SidebarNavItem));
        Compile(typeof(MainWindow), nameof(MainWindow.Draw), "DrawSidebar");
        Compile(typeof(CounterPage), nameof(CounterPage.Draw));
        Compile(typeof(ChatColorRow), nameof(ChatColorRow.Pick));

        void Compile(Type owner, params string[] names)
        {
            foreach (var name in names)
            {
                if (token.IsCancellationRequested) return;
                var method = owner.GetMethod(name, Declared) ?? throw new MissingMethodException(owner.FullName, name);
                RuntimeHelpers.PrepareMethod(method.MethodHandle);
                if (method.GetCustomAttribute<AsyncStateMachineAttribute>()?.StateMachineType
                    .GetMethod(nameof(IAsyncStateMachine.MoveNext), Declared) is { } moveNext)
                    RuntimeHelpers.PrepareMethod(moveNext.MethodHandle);
            }
        }
    }
}

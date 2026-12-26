using Dalamud.Bindings.ImGui;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace RankSHelper;

public sealed class Plugin : IDalamudPlugin
{
    private static readonly Uri CounterServiceAddress = new("wss://eukrasia.top/ws");
    private const string CounterServiceToken = "";
    private readonly WindowSystem windows = new("RankSHelper");
    private readonly List<string> commands = [];
    private readonly KillCounter counter;
    private readonly CounterSync sync;
    private readonly ExtraIpc ipc;
    private readonly TriggerLog triggerLog;
    private readonly DiscardMenu discardMenu;
    private readonly MapPopulation population;
    private readonly MapChatCommands mapCommands;
    private readonly HuntQuery query;
    private readonly PullTimer timer;
    private readonly TimerWindow timerWindow;
    private readonly MainWindow main;
    private readonly CounterMonitor monitor;
    private readonly EventWaitHandle? counterOwner;

    public Plugin(IDalamudPluginInterface pi)
    {
        pi.Create<Services>();
        var config = pi.GetPluginConfig() as Configuration ?? new();
        if (config.Version < 2) { config.Version = 2; config.Save(); }
        var catalog = new HuntCatalog();
        var map = new HuntMapWindow(catalog);
        query = new(config, catalog, map);
        counterOwner = CounterOwner.Register();
        counter = new();
        sync = new(config, counter, CounterServiceAddress, CounterServiceToken, query, new(catalog, config, CopyDetail));
        ipc = new(pi, query.Data, sync);
        population = new(catalog);
        var overlay = new CounterWindow(config, sync, catalog);
        monitor = new(catalog, sync, overlay);
        discardMenu = new(monitor, config);
        timer = new(config);
        timerWindow = new(config, timer);
        triggerLog = new(counter, sync, discardMenu, () =>
        {
            timerWindow.ShowOnPresence();
            monitor.OnPresence();
        });
        main = new(config, catalog, counter, sync, population, query, overlay, discardMenu, timerWindow);
        population.OpenRequested += main.OpenPopulation;
        windows.AddWindow(main);
        windows.AddWindow(overlay);
        windows.AddWindow(timerWindow);
        windows.AddWindow(map);
        counter.CountChanged += monitor.OnCount;
        sync.CounterUpdated += monitor.RefreshCounter;
        sync.RoundFinished += monitor.RefreshCounter;
        Register("/shelper", _ => main.ToggleMain(), "打开、还原或关闭「S怪小助手」");
        Register("/寄了", _ => sync.ReportFailure(), "条件达标后，报告当前分线触发失败");
        mapCommands = new(query.CurrentPoints, () => { main.OpenPopulation(); population.Start(); }, timerWindow.ToggleVisibility);
        pi.UiBuilder.Draw += windows.Draw;
        pi.UiBuilder.OpenMainUi += main.ToggleMain;
        pi.UiBuilder.OpenConfigUi += main.ToggleMain;
        Services.Framework.Update += Update;
        Services.Chat.CheckMessageHandled += timer.OnChat;
        Services.Client.Logout += Logout;
    }

    private static void CopyDetail(string text)
    {
        if (!Services.Plugin.UiBuilder.UiPrepared || ImGui.GetCurrentContext().IsNull)
            throw new InvalidOperationException("卫月界面尚未就绪");
        ImGui.SetClipboardText(text);
    }

    private void Register(string name, Action<string> action, string help)
    {
        if (Services.Commands.AddHandler(name, new CommandInfo((_, args) => action(args)) { HelpMessage = help }))
            commands.Add(name);
    }

    private void Update(IFramework framework)
    {
        var zone = Services.CurrentZone;
        if (timer.UpdateAndTakeReminder(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) is { } reminder && zone.World != 0)
        {
            try { reminder.Send(); }
            catch (Exception ex) { Services.Log.Warning(ex, "Failed to send the pull timer reminder"); }
        }
        sync.Update(zone);
        population.Update(zone);
        query.Update();
        monitor.Update(zone);
        discardMenu.Update(zone);
    }

    private void Logout(int type, int code)
    {
        timerWindow.Logout();
        discardMenu.Cancel();
        counter.Sessions.Clear();
        sync.Logout();
        monitor.Logout();
        population.Update(default);
        query.Logout();
    }

    public void Dispose()
    {
        discardMenu.Dispose();
        ipc.Dispose();
        Services.Framework.Update -= Update;
        Services.Chat.CheckMessageHandled -= timer.OnChat;
        Services.Client.Logout -= Logout;
        Services.Plugin.UiBuilder.Draw -= windows.Draw;
        Services.Plugin.UiBuilder.OpenMainUi -= main.ToggleMain;
        Services.Plugin.UiBuilder.OpenConfigUi -= main.ToggleMain;
        mapCommands.Dispose();
        foreach (var name in commands) Services.Commands.RemoveHandler(name);
        counter.CountChanged -= monitor.OnCount;
        sync.CounterUpdated -= monitor.RefreshCounter;
        sync.RoundFinished -= monitor.RefreshCounter;
        triggerLog.Dispose();
        population.OpenRequested -= main.OpenPopulation;
        population.Dispose();
        sync.Dispose();
        counter.Dispose();
        counterOwner?.Dispose();
        query.Dispose();
        windows.RemoveAllWindows();
    }
}

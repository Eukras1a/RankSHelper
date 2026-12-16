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
    private readonly MainWindow main;
    private readonly CounterMonitor monitor;

    public Plugin(IDalamudPluginInterface pi)
    {
        pi.Create<Services>();
        var config = pi.GetPluginConfig() as Configuration ?? new();
        if (config.Version < 2) { config.Version = 2; config.Save(); }
        var catalog = new HuntCatalog();
        var map = new HuntMapWindow(catalog);
        query = new(config, catalog, map);
        counter = new(config);
        sync = new(config, counter, CounterServiceAddress, CounterServiceToken, query, new(catalog));
        ipc = new(pi, query.Data, sync);
        triggerLog = new(config, counter, sync);
        population = new(catalog);
        var overlay = new CounterWindow(config, sync, catalog);
        monitor = new(catalog, sync, overlay);
        discardMenu = new(monitor, config);
        main = new(config, catalog, counter, sync, population, query, overlay, discardMenu);
        population.OpenRequested += main.OpenPopulation;
        windows.AddWindow(main);
        windows.AddWindow(overlay);
        windows.AddWindow(map);
        counter.CountChanged += monitor.OnCount;
        sync.CounterUpdated += monitor.ShowCounter;
        sync.RoundFinished += monitor.OnFinished;
        Register("/shelper", _ => main.ToggleMain(), "打开、还原或关闭「S怪小助手」");
        Register("/寄了", _ => sync.ReportFailure(), "击杀、采集或湖区舍弃次数达标后，报告当前分线触发失败");
        mapCommands = new(query.CurrentPoints, () => { main.OpenPopulation(); population.Start(); });
        pi.UiBuilder.Draw += windows.Draw;
        pi.UiBuilder.OpenMainUi += main.ToggleMain;
        pi.UiBuilder.OpenConfigUi += main.ToggleMain;
        Services.Framework.Update += Update;
        Services.Client.Logout += Logout;
    }

    private void Register(string name, Action<string> action, string help)
    {
        if (Services.Commands.AddHandler(name, new CommandInfo((_, args) => action(args)) { HelpMessage = help }))
            commands.Add(name);
    }

    private void Update(IFramework framework)
    {
        var zone = Services.CurrentZone;
        sync.Update(zone);
        population.Update(zone);
        query.Update();
        monitor.Update(zone);
        discardMenu.Update(zone);
    }

    private void Logout(int type, int code)
    {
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
        Services.Client.Logout -= Logout;
        Services.Plugin.UiBuilder.Draw -= windows.Draw;
        Services.Plugin.UiBuilder.OpenMainUi -= main.ToggleMain;
        Services.Plugin.UiBuilder.OpenConfigUi -= main.ToggleMain;
        mapCommands.Dispose();
        foreach (var name in commands) Services.Commands.RemoveHandler(name);
        counter.CountChanged -= monitor.OnCount;
        sync.CounterUpdated -= monitor.ShowCounter;
        sync.RoundFinished -= monitor.OnFinished;
        triggerLog.Dispose();
        population.OpenRequested -= main.OpenPopulation;
        population.Dispose();
        sync.Dispose();
        counter.Dispose();
        query.Dispose();
        windows.RemoveAllWindows();
    }
}

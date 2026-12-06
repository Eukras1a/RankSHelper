using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace RankSSpawnHelperLocal;

public sealed class Plugin : IDalamudPlugin
{
    private readonly WindowSystem windows = new("RankSSpawnHelperLocal");
    private readonly List<string> commands = [];
    private readonly Configuration config;
    private readonly HuntCatalog catalog;
    private readonly KillCounter counter;
    private readonly TriggerDiscard discard;
    private readonly HuntQuery query;
    private readonly MainWindow main;
    private readonly CounterWindow overlay;
    private DateTime nextCheck;
    private Zone sightingZone;
    private bool sawHunt;

    public Plugin(IDalamudPluginInterface pi)
    {
        pi.Create<Services>();
        config = pi.GetPluginConfig() as Configuration ?? new();
        catalog = new();
        var map = new HuntMapWindow(catalog);
        query = new(config, catalog, map);
        discard = new(config);
        counter = new(config);
        overlay = new(counter, catalog);
        main = new(config, catalog, counter, discard, query, overlay);
        windows.AddWindow(main);
        windows.AddWindow(overlay);
        windows.AddWindow(map);
        counter.CountChanged += ShowCounter;
        Register("/huntlocal", _ => main.Toggle(), "打开本地 S 怪触发助手");
        Register("/shelper", _ => main.Toggle(), "打开本地 S 怪触发助手");
        Register("/获取点位", _ => query.CurrentPoints(), "向熊站查询当前区服、地图和分线的候选点位");
        Register("/自动拆分", a => discard.Command(DiscardMode.Split, a), "按触发条件拆分物品，可附加 1 到 50 的次数");
        Register("/自动舍弃", a => discard.Command(DiscardMode.Discard, a), "舍弃已拆好的触发物品，可附加 1 到 50 的次数");
        pi.UiBuilder.Draw += windows.Draw;
        pi.UiBuilder.OpenMainUi += main.Toggle;
        pi.UiBuilder.OpenConfigUi += main.Toggle;
        Services.Framework.Update += Update;
        Services.Client.Logout += Logout;
    }

    private void Register(string name, Action<string> action, string help)
    {
        if (Services.Commands.AddHandler(name, new CommandInfo((_, args) => action(args)) { HelpMessage = help }))
            commands.Add(name);
    }

    private void ShowCounter() => overlay.IsOpen = true;

    private void Update(IFramework framework)
    {
        discard.Update();
        query.Update();
        var now = DateTime.UtcNow;
        if (now < nextCheck || !Services.Client.IsLoggedIn) return;
        nextCheck = now.AddSeconds(1);
        counter.Expire(now);
        var zone = Services.CurrentZone;
        if (sightingZone != zone) { sawHunt = false; sightingZone = zone; }
        if (HuntRules.KillTargets(zone.Territory).IsEmpty || catalog.ForTerritory(zone.Territory) is not { } hunt) return;
        var seen = Services.Objects.OfType<IBattleNpc>().Any(npc => npc.NameId == hunt.NpcId && !npc.IsDead);
        if (seen && !sawHunt && counter.Sessions.Remove(zone, out var run))
        {
            Services.Print($"发现{hunt.Name}，本轮本机计数 {run.Counts.Values.Sum()}。");
        }
        sawHunt = seen;
    }

    private void Logout(int type, int code)
    {
        counter.Sessions.Clear();
        sawHunt = false;
        overlay.IsOpen = false;
        discard.Cancel();
        query.Logout();
    }

    public void Dispose()
    {
        Services.Framework.Update -= Update;
        Services.Client.Logout -= Logout;
        Services.Plugin.UiBuilder.Draw -= windows.Draw;
        Services.Plugin.UiBuilder.OpenMainUi -= main.Toggle;
        Services.Plugin.UiBuilder.OpenConfigUi -= main.Toggle;
        foreach (var name in commands) Services.Commands.RemoveHandler(name);
        counter.CountChanged -= ShowCounter;
        counter.Dispose();
        discard.Dispose();
        query.Dispose();
        windows.RemoveAllWindows();
    }
}

internal sealed class MainWindow(Configuration config, HuntCatalog catalog, KillCounter counter,
    TriggerDiscard discard, HuntQuery query, CounterWindow overlay) : Window("S怪触发小助手（本地版）###RankSSpawnHelperLocal")
{
    public override void OnOpen()
    {
        Size = new Vector2(640, 475);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw()
    {
        if (!ImGui.BeginTabBar("hunt-tabs")) return;
        if (ImGui.BeginTabItem("本机击杀"))
        {
            var enabled = config.CountKills;
            if (ImGui.Checkbox("记录自己和召唤物的击杀", ref enabled)) { config.CountKills = enabled; config.Save(); }
            if (!counter.Available) ImGui.TextWrapped("当前游戏版本的击杀事件不可用。");
            var minutes = config.ExpireMinutes;
            if (ImGui.InputInt("无新击杀后清除（分钟）", ref minutes)) { config.ExpireMinutes = Math.Clamp(minutes, 1, 1440); config.Save(); }
            if (ImGui.Button("打开当前分线计数窗")) overlay.IsOpen = true;
            foreach (var (zone, session) in counter.Sessions.ToArray())
            {
                ImGui.Separator();
                CounterWindow.DrawSession(catalog, zone, session);
                if (ImGui.SmallButton($"清除本轮##{zone}")) counter.Sessions.Remove(zone);
            }
            if (counter.Sessions.Count == 0) ImGui.TextUnformatted("暂无本机击杀记录。");
            ImGui.EndTabItem();
        }
        if (ImGui.BeginTabItem("触发物品")) { discard.Draw(); ImGui.EndTabItem(); }
        if (ImGui.BeginTabItem("熊站查询")) { query.Draw(); ImGui.EndTabItem(); }
        ImGui.EndTabBar();
    }
}

internal sealed class CounterWindow(KillCounter counter, HuntCatalog catalog) : Window("本机击杀计数###RankSSpawnHelperLocalCounter", ImGuiWindowFlags.AlwaysAutoResize)
{
    public override void Draw()
    {
        if (!Services.Client.IsLoggedIn) { ImGui.TextUnformatted("等待角色登录"); return; }
        var zone = Services.CurrentZone;
        if (counter.Sessions.TryGetValue(zone, out var current)) DrawSession(catalog, zone, current);
        else ImGui.TextUnformatted("当前分线暂无击杀记录");
    }

    internal static void DrawSession(HuntCatalog catalog, Zone zone, KillCounter.Session run)
    {
        ImGui.TextUnformatted($"{catalog.WorldName(zone.World)} · {catalog.ZoneName(zone.Territory)} · {HuntQuery.LineName(zone.Instance)}");
        foreach (var npc in HuntRules.KillTargets(zone.Territory))
            ImGui.TextUnformatted($"{catalog.NpcName(npc)}  {run.Counts.GetValueOrDefault(npc)}");
    }
}

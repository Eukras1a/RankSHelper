using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.Command;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using RankSHelper.Ui;

namespace RankSHelper;

public sealed class Plugin : IDalamudPlugin
{
    private static readonly Uri CounterServiceAddress = new("wss://eukrasia.top/ws");
    private const string CounterServiceToken = "";
    private readonly WindowSystem windows = new("RankSHelper");
    private readonly List<string> commands = [];
    private readonly Configuration config;
    private readonly HuntCatalog catalog;
    private readonly KillCounter counter;
    private readonly CounterSync sync;
    private readonly ICallGateProvider<uint, uint, uint, (string, long, int, Dictionary<uint, long>)> killProgress;
    private readonly TriggerLog triggerLog;
    private readonly MapPopulation population;
    private readonly MapChatCommands mapCommands;
    private readonly HuntQuery query;
    private readonly MainWindow main;
    private readonly CounterWindow overlay;
    private DateTime nextCheck;
    private Zone sightingZone;
    private uint visibleSpawn;

    public Plugin(IDalamudPluginInterface pi)
    {
        pi.Create<Services>();
        config = pi.GetPluginConfig() as Configuration ?? new();
        if (config.Version < 2) { config.Version = 2; config.Save(); }
        catalog = new();
        var map = new HuntMapWindow(catalog);
        query = new(config, catalog, map);
        counter = new(config);
        sync = new(config, counter, CounterServiceAddress, CounterServiceToken, query, new(catalog));
        killProgress = pi.GetIpcProvider<uint, uint, uint, (string, long, int, Dictionary<uint, long>)>("RankSHelper.GetKillProgress.V1");
        killProgress.RegisterFunc((world, territory, instance) => sync.KillProgress(new(world, territory, instance)));
        triggerLog = new(config, counter, sync);
        population = new(catalog);
        overlay = new(config, sync, catalog);
        main = new(config, catalog, counter, sync, population, query, overlay);
        population.OpenRequested += main.OpenPopulation;
        windows.AddWindow(main);
        windows.AddWindow(overlay);
        windows.AddWindow(map);
        counter.CountChanged += OnCount;
        sync.CounterUpdated += ShowCounter;
        sync.RoundFinished += OnFinished;
        Register("/shelper", _ => main.ToggleMain(), "打开、还原或关闭「S怪小助手」");
        Register("/寄了", _ => sync.ReportFailure(), "在击杀或采集次数达标后报告当前分线触发失败");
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

    private void OnCount(Zone zone, KillCounter.Session run)
    {
        sync.Publish(zone, run);
        ShowCounter(zone);
    }

    private void ShowCounter(Zone zone)
    {
        if (zone == Services.CurrentZone) overlay.IsOpen = overlay.DrawConditions();
    }

    private void OnFinished(Zone zone)
    {
        if (zone == Services.CurrentZone && (!NeedsCounter(zone) || !overlay.DrawConditions())) overlay.IsOpen = false;
    }

    private bool NeedsCounter(Zone zone) => sync.HasRun(zone) || HuntRules.DiscardFor(zone.Territory) != null;

    private void Update(IFramework framework)
    {
        var zone = Services.CurrentZone;
        sync.Update(zone);
        population.Update(zone);
        query.Update();
        var now = DateTime.UtcNow;
        var moved = sightingZone != zone;
        if (!Services.Client.IsLoggedIn || (!moved && now < nextCheck)) return;
        nextCheck = now.AddSeconds(1);
        if (moved)
        {
            visibleSpawn = 0;
            sightingZone = zone;
        }
        if (zone.World == 0 || HuntRules.Targets(zone.Territory).IsEmpty)
        {
            overlay.UpdateAvailability(zone, default, false);
            return;
        }
        overlay.UpdateAvailability(zone, sync.RefreshTiming(zone), NeedsCounter(zone));
        if (catalog.ForTerritory(zone.Territory) is not { } hunt) return;
        foreach (var obj in Services.Objects)
        {
            if (obj is not IBattleNpc npc || npc.NameId != hunt.NpcId || npc.IsDead) continue;
            if (visibleSpawn != npc.EntityId && (sync.Ready || sync.HasRun(zone)) && sync.ReportSpawn(zone, npc.EntityId))
                visibleSpawn = npc.EntityId;
            return;
        }
        visibleSpawn = 0;
    }

    private void Logout(int type, int code)
    {
        counter.Sessions.Clear();
        sync.Logout();
        sightingZone = default;
        visibleSpawn = 0;
        overlay.UpdateAvailability(default, default, false);
        population.Update(default);
        query.Logout();
    }

    public void Dispose()
    {
        killProgress.UnregisterFunc();
        Services.Framework.Update -= Update;
        Services.Client.Logout -= Logout;
        Services.Plugin.UiBuilder.Draw -= windows.Draw;
        Services.Plugin.UiBuilder.OpenMainUi -= main.ToggleMain;
        Services.Plugin.UiBuilder.OpenConfigUi -= main.ToggleMain;
        mapCommands.Dispose();
        foreach (var name in commands) Services.Commands.RemoveHandler(name);
        counter.CountChanged -= OnCount;
        sync.CounterUpdated -= ShowCounter;
        sync.RoundFinished -= OnFinished;
        triggerLog.Dispose();
        population.OpenRequested -= main.OpenPopulation;
        population.Dispose();
        sync.Dispose();
        counter.Dispose();
        query.Dispose();
        windows.RemoveAllWindows();
    }
}

internal sealed class MainWindow(Configuration config, HuntCatalog catalog, KillCounter counter, CounterSync sync,
    MapPopulation population, HuntQuery query, CounterWindow overlay) : Window("S怪小助手###RankSHelper")
{
    private enum NavTab { Counter, Cycles, Population, Query }

    private NavTab activeTab = NavTab.Counter;
    private readonly HashSet<long> expandedCycles = [];
    private readonly HashSet<long> seenCycles = [];
    private IDisposable? themeScope;
    private bool minimized;
    private Vector2? expandedSize;

    internal void ToggleMain()
    {
        if (IsOpen && minimized)
        {
            minimized = false;
            BringToFront();
        }
        else Toggle();
    }

    internal void OpenPopulation()
    {
        minimized = false;
        IsOpen = true;
        activeTab = NavTab.Population;
        BringToFront();
    }

    public override void OnOpen()
    {
        minimized = false;
        Size = new Vector2(780, 540);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void PreDraw()
    {
        Flags = ImGuiWindowFlags.NoTitleBar;
        var minimum = new Vector2(680f, 440f);
        var maximum = new Vector2(float.MaxValue);
        if (minimized)
        {
            Flags |= ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoSavedSettings;
            minimum = maximum = new Vector2(256f, 50f);
        }
        else if (expandedSize is { } size)
        {
            minimum = maximum = size;
            expandedSize = null;
        }
        SizeConstraints = new WindowSizeConstraints { MinimumSize = minimum, MaximumSize = maximum };
        themeScope = UiTheme.PushTheme(windowPadding: 0f);
    }

    public override void PostDraw()
    {
        themeScope?.Dispose();
        themeScope = null;
    }

    public override void Draw()
    {
        var compact = minimized;
        var version = typeof(Plugin).Assembly.GetName().Version?.ToString(3) ?? "1.2.2";
        UiWidgets.DrawWindowHeader(
            "main_win",
            "S怪小助手",
            compact ? null : $"v{version}",
            () => IsOpen = false,
            compact ? null : sync.ConnectionState,
            rightActions: !compact && overlay.DrawConditions() ? DrawHudHeaderToggle : null,
            onToggleMinimized: ToggleMinimized, minimized: compact);
        if (compact) return;

        var avail = ImGui.GetContentRegionAvail();
        var sidebarW = UiTheme.Px(176f);
        DrawSidebar(sidebarW, avail.Y);
        ImGui.SameLine(0f, 0f);
        DrawContent(avail.Y);
    }

    private void ToggleMinimized()
    {
        if (!minimized) expandedSize = ImGui.GetWindowSize() / ImGuiHelpers.GlobalScale;
        minimized = !minimized;
    }

    private void DrawHudHeaderToggle()
    {
        if (UiWidgets.IconButton(
                "##hdr_hud_toggle",
                overlay.IsOpen ? FontAwesomeIcon.Eye : FontAwesomeIcon.EyeSlash,
                overlay.IsOpen ? "隐藏计数悬浮窗" : "显示计数悬浮窗",
                active: overlay.IsOpen,
                activeColor: UiTheme.Aether,
                size: UiTheme.Px(28f)))
        {
            overlay.Toggle();
        }
    }

    private void DrawSidebar(float width, float height)
    {
        var pos = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(pos, pos + new Vector2(width, height), UiTheme.U32(UiTheme.BgSidebar), UiTheme.Px(10f), ImDrawFlags.RoundCornersBottomLeft);
        draw.AddLine(pos + new Vector2(width - 1f, 0f), pos + new Vector2(width - 1f, height), UiTheme.U32(UiTheme.BorderSubtle), 1f);

        using var pad = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(UiTheme.Px(12f), UiTheme.Px(14f)));
        if (ImGui.BeginChild("##main_sidebar", new Vector2(width, height), false, ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            var activeCount = sync.Ready && sync.Active.Count > 0 ? sync.Active.Count.ToString() : null;

            if (UiWidgets.SidebarNavItem("##nav_counter", FontAwesomeIcon.Bullseye, "实时计数", activeTab == NavTab.Counter))
                activeTab = NavTab.Counter;
            if (UiWidgets.SidebarNavItem("##nav_cycles", FontAwesomeIcon.Bolt, "触发周期", activeTab == NavTab.Cycles, activeCount, UiTheme.Aether))
                activeTab = NavTab.Cycles;
            if (UiWidgets.SidebarNavItem("##nav_pop", FontAwesomeIcon.Users, "地图人数", activeTab == NavTab.Population))
                activeTab = NavTab.Population;
            if (UiWidgets.SidebarNavItem("##nav_query", FontAwesomeIcon.SearchLocation, "熊站查询", activeTab == NavTab.Query))
                activeTab = NavTab.Query;

            var character = Services.Character;
            var lineHeight = ImGui.GetTextLineHeight();
            var cardHeight = character.Length > 0
                ? Math.Max(UiTheme.Px(34f), lineHeight + UiTheme.Px(14f))
                : Math.Max(UiTheme.Px(44f), lineHeight * 2f + UiTheme.Px(16f));
            var spacing = ImGui.GetStyle().ItemSpacing.Y;
            var bottomH = cardHeight + spacing;
            var showOverlayButton = overlay.DrawConditions();
            if (showOverlayButton) bottomH += UiTheme.Px(30f) + 2f * spacing;
            var remaining = ImGui.GetContentRegionAvail().Y - bottomH;
            if (remaining > 0f) ImGui.Dummy(new Vector2(0f, remaining));

            if (showOverlayButton)
            {
                if (UiWidgets.ActionButton(
                        "##side_hud_btn",
                        overlay.IsOpen ? "隐藏悬浮窗" : "显示悬浮窗",
                        overlay.IsOpen ? FontAwesomeIcon.EyeSlash : FontAwesomeIcon.Eye,
                        ButtonVariant.Secondary,
                        new Vector2(ImGui.GetContentRegionAvail().X, UiTheme.Px(30f))))
                {
                    overlay.Toggle();
                }
                ImGui.Spacing();
            }

            DrawSidebarIdentityCard(character, cardHeight);
        }
        ImGui.EndChild();
    }

    private static void DrawSidebarIdentityCard(string character, float height)
    {
        var loggedIn = character.Length > 0;
        var pos = ImGui.GetCursorScreenPos();
        var w = ImGui.GetContentRegionAvail().X;
        var draw = ImGui.GetWindowDrawList();

        draw.AddRectFilled(pos, pos + new Vector2(w, height), UiTheme.U32(UiTheme.BgCard), UiTheme.Px(8f));
        draw.AddRect(pos, pos + new Vector2(w, height), UiTheme.U32(UiTheme.BorderSubtle), UiTheme.Px(8f));

        var label = loggedIn ? character : "未登录角色";
        var padX = UiTheme.Px(10f);
        draw.PushClipRect(pos, pos + new Vector2(w - padX * 0.5f, height), true);
        if (loggedIn)
        {
            var textY = pos.Y + (height - ImGui.GetFontSize()) * 0.5f;
            draw.AddText(new Vector2(pos.X + padX, textY), UiTheme.U32(UiTheme.TextPrimary), label);
        }
        else
        {
            draw.AddText(pos + new Vector2(padX, UiTheme.Px(7f)), UiTheme.U32(UiTheme.TextMuted), label);
            draw.AddText(pos + new Vector2(padX, UiTheme.Px(7f) + ImGui.GetFontSize() + UiTheme.Px(2f)), UiTheme.U32(UiTheme.TextMuted), "登录后自动连接");
        }
        draw.PopClipRect();

        ImGui.Dummy(new Vector2(w, height));
    }

    private void DrawContent(float height)
    {
        using var pad = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(UiTheme.Px(20f), UiTheme.Px(16f)));
        if (ImGui.BeginChild("##main_content", new Vector2(0f, height), false, ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            switch (activeTab)
            {
                case NavTab.Counter: DrawCounterTab(); break;
                case NavTab.Cycles: DrawCyclesTab(); break;
                case NavTab.Population: population.Draw(); break;
                case NavTab.Query: query.Draw(); break;
            }
        }
        ImGui.EndChild();
    }

    private void DrawCounterTab()
    {
        UiWidgets.SectionHeader("实时触发计数", "自动追踪击杀、采集与手动舍弃进度，支持跨线实时同步", FontAwesomeIcon.Bullseye);

        var zone = Services.CurrentZone;
        if (!HuntRules.Targets(zone.Territory).IsEmpty)
        {
            var huntName = catalog.ForTerritory(zone.Territory)?.Name;
            var header = string.IsNullOrEmpty(huntName) ? overlay.Location(zone) : $"{overlay.Location(zone)} · {huntName}";
            UiWidgets.BeginCard("cnt_current_zone", accentLeft: UiTheme.Gold);
            ImGui.TextColored(UiTheme.GoldBright, $"当前地图：{header}");
            ImGui.Spacing();

            var own = sync.DisplayedLocal(zone);
            if (sync.Ready && sync.Active.TryGetValue(zone, out var shared))
                overlay.DrawTargetProgressList(zone, shared.Counts, shared);
            else if (own != null && (own.Counts.Count > 0 || own.Failures > 0))
                overlay.DrawTargetProgressList(zone, own.Counts);
            else
                ImGui.TextColored(UiTheme.TextMuted, "当前分线暂无进行中的触发计数。");

            if (HuntRules.CanReportFailure(zone.Territory))
            {
                ImGui.Spacing();
                var reason = sync.FailureUnavailable(zone);
                if (UiWidgets.ActionButton("##tab_fail", "寄了点我", FontAwesomeIcon.SkullCrossbones, reason == null ? ButtonVariant.Danger : ButtonVariant.Secondary, disabled: reason != null))
                    sync.ReportFailure();
                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    ImGui.SetTooltip(reason ?? "报告本线本轮失败，本周期继续累计");
            }
            UiWidgets.EndCard();
            ImGui.Spacing();
        }

        UiWidgets.BeginCard("cnt_settings", accentLeft: UiTheme.Aether);
        var enabled = config.CountKills;
        if (UiWidgets.ToggleSwitch("##cfg_count_kills", "记录触发计数", ref enabled, "自动统计本人及召唤物击杀、本人采集与手动舍弃"))
        {
            config.CountKills = enabled;
            config.Save();
        }
        if (!counter.Available)
        {
            ImGui.Spacing();
            UiWidgets.Badge("当前游戏版本的击杀事件不可用", UiTheme.Warning, UiTheme.WarningSoft, FontAwesomeIcon.ExclamationTriangle);
        }
        ImGui.Spacing();
        overlay.DrawOverlaySettings();
        UiWidgets.EndCard();
        ImGui.Spacing();

        ImGui.TextColored(UiTheme.TextSecondary, "本机计数记录");
        ImGui.Spacing();

        var any = false;
        foreach (var (sZone, session) in counter.Sessions)
        {
            if (session.Counts.Count == 0 && session.Failures == 0) continue;
            any = true;
            UiWidgets.BeginCard($"cnt_local_{sZone}", accentLeft: UiTheme.BorderAccent);
            var rowPos = ImGui.GetCursorScreenPos();
            var availW = UiWidgets.AvailWidth;
            ImGui.TextColored(UiTheme.TextPrimary, $"{overlay.Location(sZone)}");
            ImGui.TextColored(UiTheme.TextMuted, $"开始于 {UiWidgets.FormatTime(session.Started)}");
            var nextY = ImGui.GetCursorScreenPos().Y;

            if (HuntRules.DiscardFor(sZone.Territory) == null)
            {
                var btnW = UiTheme.Px(76f);
                var btnH = UiTheme.Px(24f);
                ImGui.SetCursorScreenPos(new Vector2(rowPos.X + availW - btnW, rowPos.Y));
                if (UiWidgets.ActionButton($"##clr_{sZone}", "清除", FontAwesomeIcon.TrashAlt, ButtonVariant.Ghost, new Vector2(btnW, btnH)))
                    sync.ClearLocal(sZone);
                ImGui.SetCursorScreenPos(new Vector2(rowPos.X, Math.Max(nextY, rowPos.Y + btnH + UiTheme.Px(6f))));
            }
            ImGui.Spacing();

            overlay.DrawTargetProgressList(sZone, session.Counts);
            UiWidgets.EndCard();
            ImGui.Dummy(new Vector2(0f, UiTheme.Px(4f)));
        }

        if (!any)
        {
            UiWidgets.BeginCard("cnt_local_empty", accentLeft: UiTheme.TextMuted);
            ImGui.TextColored(UiTheme.TextMuted, "暂无本机计数记录。");
            UiWidgets.EndCard();
        }
    }

    private void DrawCyclesTab()
    {
        UiWidgets.SectionHeader("当前触发周期", "查看本服所有正在进行的 S 怪触发周期与参与者排名", FontAwesomeIcon.Bolt);

        var world = Services.CurrentZone.World;
        if (world == 0)
        {
            UiWidgets.BeginCard("cyc_offline", accentLeft: UiTheme.TextMuted);
            ImGui.TextColored(UiTheme.TextSecondary, "登录后可查看当前所在服务器的触发周期。");
            UiWidgets.EndCard();
            return;
        }

        UiWidgets.Badge(catalog.WorldName(world), UiTheme.GoldBright, UiTheme.GoldSoft, FontAwesomeIcon.Globe);
        ImGui.SameLine();
        UiWidgets.Badge(sync.Ready ? "全服实时同步" : "离线 · 仅显示本机", sync.Ready ? UiTheme.Success : UiTheme.Warning, sync.Ready ? UiTheme.SuccessSoft : UiTheme.WarningSoft);
        ImGui.Spacing();

        if (sync.Ready)
        {
            var rows = sync.SortedActive;
            if (rows.Length == 0)
            {
                UiWidgets.BeginCard("cyc_empty", accentLeft: UiTheme.TextMuted);
                ImGui.TextColored(UiTheme.TextMuted, "当前服务器暂无进行中的触发周期。");
                UiWidgets.EndCard();
                return;
            }

            foreach (var row in rows)
            {
                if (seenCycles.Add(row.Id) && (row.Zone == Services.CurrentZone || rows.Length <= 2))
                    expandedCycles.Add(row.Id);

                var expanded = expandedCycles.Contains(row.Id);
                overlay.DrawCycleCard(row, expanded, () =>
                {
                    if (!expandedCycles.Remove(row.Id)) expandedCycles.Add(row.Id);
                });
                ImGui.Dummy(new Vector2(0f, UiTheme.Px(4f)));
            }
            return;
        }

        var any = false;
        foreach (var (zone, run) in counter.Sessions)
        {
            if (zone.World != world || (run.Counts.Count == 0 && run.Failures == 0)) continue;
            any = true;
            UiWidgets.BeginCard($"cyc_local_{zone}", accentLeft: UiTheme.Aether);
            ImGui.TextColored(UiTheme.TextPrimary, overlay.Location(zone));
            ImGui.TextColored(UiTheme.TextMuted, $"开始于 {UiWidgets.FormatTime(run.CycleStarted == 0 ? run.Started : run.CycleStarted)}");
            ImGui.Spacing();
            overlay.DrawTargetProgressList(zone, run.CycleCounts());
            UiWidgets.EndCard();
            ImGui.Dummy(new Vector2(0f, UiTheme.Px(4f)));
        }
        if (!any)
        {
            UiWidgets.BeginCard("cyc_local_empty", accentLeft: UiTheme.TextMuted);
            ImGui.TextColored(UiTheme.TextMuted, "暂无进行中的触发周期。");
            UiWidgets.EndCard();
        }
    }
}

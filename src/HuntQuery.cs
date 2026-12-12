using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using RankSHelper.Ui;

namespace RankSHelper;

internal sealed record QueryResult(string World, HuntStatus? Status, string? Error);
internal sealed record QueryKey(Hunt Hunt, uint Instance);
internal readonly record struct HuntTiming(bool Ready, TriggerWindow? Window);

internal sealed class HuntQuery : IDisposable
{
    private readonly Configuration config;
    private readonly HuntCatalog catalog;
    private readonly HuntMapWindow map;
    private readonly HttpClient http = new() { BaseAddress = BearTracker.BaseAddress, Timeout = TimeSpan.FromSeconds(8) };
    private readonly BearTracker bear;
    private sealed class StatusRequest(Task<HuntStatus> task)
    {
        internal Task<HuntStatus> Task { get; } = task;
        internal DateTime Refresh { get; } = DateTime.UtcNow.AddMinutes(1);
        internal DateTime? RetryAfter { get; set; }
    }
    private readonly Dictionary<(string World, string Hunt, uint Line), StatusRequest> statusCache = [];
    private CancellationTokenSource lifetime = new();
    private CancellationTokenSource visit = new();
    private Zone previousZone;
    private QueryKey? pendingEntryStatus;
    private (QueryKey Key, string World, string Phase)? pendingEntryMap;
    private uint worldsFor;
    private GameWorld[] worlds = [];
    private int selectedHunt;
    private int selectedInstance;
    private uint selectedWorld;
    private bool allWorlds;
    private Task<QueryResult[]>? statusTask;
    private QueryKey? requested;
    private CancellationToken? automaticStatus;
    private QueryResult[] results = [];
    private Task<(SpawnPoint[] Points, string? Error)>? pointsTask;
    private (QueryKey Key, string World, CancellationToken? Automatic)? requestedPoints;
    private string message = "";

    internal HuntQuery(Configuration config, HuntCatalog catalog, HuntMapWindow map)
    {
        this.config = config;
        this.catalog = catalog;
        this.map = map;
        http.DefaultRequestHeaders.UserAgent.Add(new("RankSHelper", typeof(HuntQuery).Assembly.GetName().Version!.ToString(3)));
        bear = new(http);
    }

    internal void Draw()
    {
        UiWidgets.SectionHeader("熊站刷新查询", "查询各服务器 S 怪刷新窗口与候选点位，支持进图自动检测", FontAwesomeIcon.SearchLocation);

        UiWidgets.BeginCard("query_auto", accentLeft: UiTheme.Aether);
        var auto = config.QueryOnZoneChange;
        if (UiWidgets.ToggleSwitch("##qry_auto", "进图时自动查询并在聊天栏提示", ref auto, "进入 S 怪所在地图时自动获取当前分线触发窗口"))
        {
            config.QueryOnZoneChange = auto;
            config.Save();
        }
        if (auto)
        {
            ImGui.Spacing();
            var autoPoints = config.ShowPointsOnZoneChange;
            if (UiWidgets.ToggleSwitch("##qry_autopoints", "可触发时自动弹出候选点位地图", ref autoPoints, "到达最早可触发时间且记录有效时弹出点位窗口"))
            {
                config.ShowPointsOnZoneChange = autoPoints;
                config.Save();
            }
        }
        UiWidgets.EndCard();
        ImGui.Spacing();

        if (!Services.Client.IsLoggedIn || catalog.Hunts.Length == 0)
        {
            UiWidgets.BeginCard("query_login_hint", accentLeft: UiTheme.TextMuted);
            ImGui.TextColored(UiTheme.TextSecondary, "登录角色后可查询支持的 S 怪刷新状态与点位。");
            UiWidgets.EndCard();
            return;
        }
        var zone = Services.CurrentZone;
        if (worldsFor != zone.World)
        {
            worldsFor = zone.World;
            worlds = catalog.RelatedWorlds(worldsFor);
            if (!worlds.Any(w => w.Id == selectedWorld)) selectedWorld = zone.World;
        }
        if (worlds.Length == 0)
        {
            UiWidgets.BeginCard("query_worlds_wait", accentLeft: UiTheme.Warning);
            ImGui.TextColored(UiTheme.TextSecondary, "当前区服信息尚未加载，请稍候。");
            UiWidgets.EndCard();
            return;
        }

        UiWidgets.BeginCard("query_controls", accentLeft: UiTheme.Gold);
        var availW = UiWidgets.AvailWidth;
        var labelW = UiTheme.Px(74f);
        var comboW = Math.Max(120f, availW - labelW);

        DrawLabeledCombo("目标 S 怪", labelW, comboW, catalog.Hunts[selectedHunt].Name, () =>
        {
            for (var i = 0; i < catalog.Hunts.Length; i++)
            {
                var hunt = catalog.Hunts[i];
                if (ImGui.Selectable($"{hunt.Name} · {catalog.ZoneName(hunt.Territory)}##{hunt.NpcId}", i == selectedHunt))
                    selectedHunt = i;
            }
        });

        DrawLabeledCombo("目标服务器", labelW, comboW, allWorlds ? "当前大区全部服务器" : catalog.WorldName(selectedWorld), () =>
        {
            if (ImGui.Selectable("当前大区全部服务器", allWorlds)) allWorlds = true;
            foreach (var world in worlds)
                if (ImGui.Selectable(world.Name, !allWorlds && selectedWorld == world.Id))
                { selectedWorld = world.Id; allWorlds = false; }
        });

        DrawLabeledCombo("分线范围", labelW, comboW, selectedInstance == 0 ? "默认" : $"{selectedInstance} 线", () =>
        {
            if (ImGui.Selectable("默认", selectedInstance == 0)) selectedInstance = 0;
            for (var line = 1; line <= 9; line++)
                if (ImGui.Selectable($"{line} 线", selectedInstance == line)) selectedInstance = line;
        });

        ImGui.Spacing();
        if (UiWidgets.ActionButton(
                "##qry_status_btn",
                "查询刷新窗口",
                FontAwesomeIcon.Clock,
                ButtonVariant.Primary,
                disabled: statusTask != null))
        {
            StartStatus(new(catalog.Hunts[selectedHunt], (uint)selectedInstance),
                allWorlds ? worlds.Select(w => w.Name).ToArray() : [catalog.WorldName(selectedWorld)]);
        }
        ImGui.SameLine();
        if (UiWidgets.ActionButton(
                "##qry_points_btn",
                "查询候选点位",
                FontAwesomeIcon.MapMarkedAlt,
                ButtonVariant.Secondary,
                disabled: pointsTask != null || allWorlds))
        {
            StartPoints(new(catalog.Hunts[selectedHunt], (uint)selectedInstance), catalog.WorldName(selectedWorld));
        }

        if (statusTask != null || pointsTask != null)
        {
            ImGui.SameLine();
            UiWidgets.Badge("查询熊站中…", UiTheme.Aether, UiTheme.AetherSoft, FontAwesomeIcon.Sync);
        }
        if (message.Length > 0)
        {
            ImGui.Spacing();
            UiWidgets.Badge(message, UiTheme.Danger, UiTheme.DangerSoft, FontAwesomeIcon.ExclamationCircle);
        }
        UiWidgets.EndCard();

        if (requested == null || results.Length == 0) return;

        ImGui.Spacing();
        var headerTitle = Zone.WithInstance(requested.Hunt.Name, requested.Instance);
        ImGui.TextColored(UiTheme.GoldBright, headerTitle);
        ImGui.SameLine();
        UiWidgets.Badge($"{results.Length} 个服务器", UiTheme.TextSecondary, UiTheme.BgCardHover);
        ImGui.Spacing();

        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        foreach (var row in results)
        {
            var accent = row.Status is not { } st
                ? UiTheme.Danger
                : st.Missing != 0
                    ? UiTheme.Warning
                    : nowMs >= st.ExpectMaxTime
                        ? UiTheme.Danger
                        : st.CanTrigger(nowMs)
                            ? UiTheme.Aether
                            : UiTheme.TextMuted;

            UiWidgets.BeginCard($"qry_res_{row.World}", accentLeft: accent, padding: 12f);
            var rowPos = ImGui.GetCursorScreenPos();
            var rowW = UiWidgets.AvailWidth;

            ImGui.TextColored(UiTheme.TextPrimary, row.World);
            if (row.Status is { } status)
            {
                var btnW = UiTheme.Px(92f);
                var btnH = UiTheme.Px(24f);
                ImGui.SetCursorScreenPos(new Vector2(rowPos.X + rowW - btnW, rowPos.Y - UiTheme.Px(2f)));
                if (UiWidgets.ActionButton($"##pts_{row.World}", "查看点位", FontAwesomeIcon.MapPin, ButtonVariant.Secondary, new Vector2(btnW, btnH), disabled: pointsTask != null))
                    StartPoints(requested, row.World);

                ImGui.SetCursorScreenPos(new Vector2(rowPos.X, rowPos.Y + Math.Max(ImGui.GetFontSize() + UiTheme.Px(8f), btnH + UiTheme.Px(6f))));
                UiWidgets.WindowTimeline(nowMs, status);
            }
            else
            {
                ImGui.TextColored(UiTheme.Danger, row.Error ?? "查询失败");
            }
            UiWidgets.EndCard();
            ImGui.Dummy(new Vector2(0f, UiTheme.Px(4f)));
        }
    }

    private static void DrawLabeledCombo(string label, float labelW, float comboW, string preview, Action items)
    {
        var rowPos = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        var textY = rowPos.Y + (ImGui.GetFrameHeight() - ImGui.GetFontSize()) * 0.5f;
        draw.AddText(new Vector2(rowPos.X, textY), UiTheme.U32(UiTheme.TextSecondary), label);
        ImGui.SetCursorScreenPos(new Vector2(rowPos.X + labelW, rowPos.Y));
        ImGui.SetNextItemWidth(comboW);
        if (ImGui.BeginCombo($"##combo_{label}", preview))
        {
            items();
            ImGui.EndCombo();
        }
    }

    internal void CurrentPoints()
    {
        if (!Services.Client.IsLoggedIn) { Services.Print("请先登录角色。"); return; }
        var zone = Services.CurrentZone;
        if (catalog.ForTerritory(zone.Territory) is not { } hunt) { Services.Print("当前地图没有可查询的 S 怪。"); return; }
        if (pointsTask == null) StartPoints(new(hunt, zone.Instance), catalog.WorldName(zone.World));
    }

    internal void Update()
    {
        if (Services.Condition[ConditionFlag.BetweenAreas] || Services.Condition[ConditionFlag.BetweenAreas51]) return;
        var zone = Services.Client.IsLoggedIn ? Services.CurrentZone : default;
        if (zone != previousZone) EnterZone(zone);
        var autoMapEnabled = config.QueryOnZoneChange && config.ShowPointsOnZoneChange;
        if (!autoMapEnabled) map.CloseAutomatic();

        if (pointsTask is { IsCompleted: true } finishedPoints && requestedPoints is { } pointKey)
        {
            pointsTask = null;
            var (points, error) = finishedPoints.GetAwaiter().GetResult();
            if (zone.World != 0 && (pointKey.Automatic == null || (autoMapEnabled && !pointKey.Automatic.Value.IsCancellationRequested)))
            {
                if (error != null)
                {
                    message = error;
                    Services.Print(error);
                }
                if (pointKey.Automatic != null || error == null)
                {
                    if (pointKey.Automatic == null) map.OpenMap(pointKey.Key, pointKey.World);
                    map.SetPoints(points, error);
                }
            }
        }
        if (statusTask is { IsCompleted: true } finishedStatus && requested != null)
        {
            statusTask = null;
            var rows = finishedStatus.GetAwaiter().GetResult();
            if (automaticStatus == null || (config.QueryOnZoneChange && !automaticStatus.Value.IsCancellationRequested))
            {
                results = rows;
                if (automaticStatus != null && rows.FirstOrDefault() is { } row) NotifyOnEntry(requested, row);
            }
        }

        if (statusTask == null && pendingEntryStatus is { } key)
        {
            pendingEntryStatus = null;
            if (config.QueryOnZoneChange) StartStatus(key, [catalog.WorldName(zone.World)], visit.Token);
        }
        if (pointsTask == null && pendingEntryMap is { } popup)
        {
            pendingEntryMap = null;
            if (autoMapEnabled)
            {
                map.OpenMap(popup.Key, popup.World, popup.Phase);
                StartPoints(popup.Key, popup.World, visit.Token);
            }
        }
    }

    private void EnterZone(Zone zone)
    {
        visit.Cancel();
        visit.Dispose();
        visit = new();
        previousZone = zone;
        pendingEntryStatus = null;
        pendingEntryMap = null;
        map.CloseAutomatic();
        if (zone.World == 0) { results = []; map.IsOpen = false; return; }
        var here = catalog.ForTerritory(zone.Territory);
        if (here == null) return;
        var idx = Array.FindIndex(catalog.Hunts, h => h.NpcId == here.NpcId);
        if (idx >= 0) selectedHunt = idx;
        selectedInstance = (int)zone.Instance;
        selectedWorld = zone.World;
        if (config.QueryOnZoneChange) pendingEntryStatus = new(here, zone.Instance);
    }

    private void NotifyOnEntry(QueryKey key, QueryResult row)
    {
        var location = Zone.WithInstance($"{row.World} · {catalog.ZoneName(key.Hunt.Territory)}", key.Instance);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var phase = row.Status?.Phase(now) ?? row.Error ?? "熊站查询失败";
        Services.Print($"{location} · {key.Hunt.Name} · {phase}");
        if (row.Status?.CanTrigger(now) == true && config.ShowPointsOnZoneChange)
            pendingEntryMap = (key, row.World, phase);
    }

    private void StartStatus(QueryKey query, string[] worlds, CancellationToken? automatic = null)
    {
        requested = query;
        results = [];
        message = "";
        automaticStatus = automatic;
        statusTask = Task.WhenAll(worlds.Select(world => FetchOne(query, world, automatic ?? lifetime.Token)));
    }

    private async Task<QueryResult> FetchOne(QueryKey query, string world, CancellationToken token)
    {
        try { return new(world, await CachedStatus(world, query.Hunt.BearKey, query.Instance).WaitAsync(token).ConfigureAwait(false), null); }
        catch (Exception ex) { return new(world, null, ErrorText(ex)); }
    }

    private Task<HuntStatus> CachedStatus(string world, string hunt, uint line)
    {
        var key = (world, hunt, line);
        var now = DateTime.UtcNow;
        if (statusCache.TryGetValue(key, out var cached))
        {
            if (!cached.Task.IsCompleted || (cached.Task.IsCompletedSuccessfully && now < cached.Refresh)) return cached.Task;
            _ = cached.Task.Exception;
        }
        var task = bear.Status(world, hunt, line, lifetime.Token);
        statusCache[key] = new(task);
        return task;
    }

    internal HuntTiming Timing(Zone zone)
    {
        if (catalog.ForTerritory(zone.Territory) is not { } hunt) return new(true, null);
        var world = catalog.WorldName(zone.World);
        if (statusCache.TryGetValue((world, hunt.BearKey, zone.Instance), out var last) && (last.Task.IsFaulted || last.Task.IsCanceled))
        {
            _ = last.Task.Exception;
            var now = DateTime.UtcNow;
            last.RetryAfter ??= now.AddSeconds(5);
            if (now < last.RetryAfter) return new(true, null);
        }
        var task = CachedStatus(world, hunt.BearKey, zone.Instance);
        return task.IsCompletedSuccessfully ? new(true, task.Result.Window) : new(task.IsFaulted || task.IsCanceled, null);
    }

    private void StartPoints(QueryKey key, string world, CancellationToken? automatic = null)
    {
        message = "";
        requestedPoints = (key, world, automatic);
        pointsTask = FetchPoints(key, world, automatic ?? lifetime.Token);
    }

    private async Task<(SpawnPoint[] Points, string? Error)> FetchPoints(QueryKey key, string world, CancellationToken token)
    {
        try { return (await bear.Points(world, key.Hunt.BearKey, key.Instance, token).ConfigureAwait(false), null); }
        catch (Exception ex) { return ([], ErrorText(ex)); }
    }

    private static string ErrorText(Exception ex) => ex is OperationCanceledException ? "熊站查询超时，可重新查询。" : $"熊站查询失败，{ex.Message}";

    internal void Logout()
    {
        lifetime.Cancel();
        lifetime.Dispose();
        lifetime = new();
        statusCache.Clear();
        statusTask = null;
        pointsTask = null;
        requested = null;
        requestedPoints = null;
        automaticStatus = null;
        message = "";
        EnterZone(default);
    }

    public void Dispose()
    {
        lifetime.Cancel();
        lifetime.Dispose();
        visit.Cancel();
        visit.Dispose();
        http.Dispose();
    }
}

internal sealed class HuntMapWindow(HuntCatalog catalog) : Window("候选点位###RankSHelperMap")
{
    private uint territory;
    private GameMap? info;
    private string title = "";
    private string? triggerPhase;
    private string pointsMessage = "";
    private SpawnPoint[] points = [];
    private string[] pointNames = [];
    private int selected = -1;
    private IDisposable? themeScope;

    internal void OpenMap(QueryKey key, string worldName, string? phase = null)
    {
        territory = key.Hunt.Territory;
        info = catalog.Map(territory);
        title = Zone.WithInstance($"{worldName} · {key.Hunt.Name}", key.Instance);
        triggerPhase = phase;
        pointsMessage = "正在查询熊站候选点位…";
        points = [];
        pointNames = [];
        selected = -1;
        SizeCondition = ImGuiCond.FirstUseEver;
        Size = new Vector2(740, 540);
        IsOpen = true;
    }

    internal void SetPoints(SpawnPoint[] data, string? error = null)
    {
        points = data;
        pointNames = data.Select(p => p.Key.Replace("SpawnPoint", "点位 ")).ToArray();
        pointsMessage = error ?? "熊站当前没有候选点位。";
    }

    internal void CloseAutomatic()
    {
        if (triggerPhase != null) IsOpen = false;
    }

    public override void PreDraw()
    {
        Flags = ImGuiWindowFlags.NoTitleBar;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(540f, 400f),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
        themeScope = UiTheme.PushTheme(windowPadding: 0f);
    }

    public override void PostDraw()
    {
        themeScope?.Dispose();
        themeScope = null;
    }

    public override void Draw()
    {
        UiWidgets.DrawWindowHeader("map_win", "候选点位", title, () => IsOpen = false, showPluginIcon: false);

        using var bodyPadding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(UiTheme.Px(16f), UiTheme.Px(14f)));
        if (!ImGui.BeginChild("##map_body", Vector2.Zero, false, ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            ImGui.EndChild();
            return;
        }

        if (triggerPhase != null)
        {
            var isForced = triggerPhase.Contains("强制");
            var fg = isForced ? UiTheme.Danger : UiTheme.Aether;
            var bg = isForced ? UiTheme.DangerSoft : UiTheme.AetherSoft;
            UiWidgets.Badge(triggerPhase, fg, bg, isForced ? FontAwesomeIcon.ExclamationCircle : FontAwesomeIcon.Bullseye);
            ImGui.Spacing();
        }

        if (points.Length == 0)
        {
            UiWidgets.BeginCard("map_empty", accentLeft: UiTheme.TextMuted);
            ImGui.TextColored(UiTheme.TextSecondary, pointsMessage);
            UiWidgets.EndCard();
            ImGui.EndChild();
            return;
        }

        var available = ImGui.GetContentRegionAvail();
        var listWidth = UiTheme.Px(220f);
        var gap = UiTheme.Px(14f);

        if (info != null && Services.Textures.GetFromGame(info.Texture).GetWrapOrDefault() is { } texture)
        {
            var side = Math.Clamp(Math.Min(available.X - listWidth - gap - UiTheme.Px(8f), available.Y - UiTheme.Px(8f)), UiTheme.Px(180f), UiTheme.Px(520f));
            var size = new Vector2(side);
            var framePad = UiTheme.Px(4f);
            var framePos = ImGui.GetCursorScreenPos();
            var origin = framePos + new Vector2(framePad);
            var draw = ImGui.GetWindowDrawList();

            draw.AddRectFilled(framePos, framePos + size + new Vector2(framePad * 2f), UiTheme.U32(UiTheme.BgCard), UiTheme.Px(10f));
            draw.AddRect(framePos, framePos + size + new Vector2(framePad * 2f), UiTheme.U32(UiTheme.BorderSubtle), UiTheme.Px(10f));
            draw.AddImageRounded(texture.Handle, origin, origin + size, Vector2.Zero, Vector2.One, 0xFFFFFFFF, UiTheme.Px(7f));

            var mouse = ImGui.GetIO().MousePos;
            var hoveredIdx = -1;
            var hitR = UiTheme.Px(12f);

            for (var i = 0; i < points.Length; i++)
            {
                var pos = origin + info.ToTexture(new(points[i].X, points[i].Y), size);
                var isHovered = Vector2.DistanceSquared(mouse, pos) <= hitR * hitR && ImGui.IsWindowHovered();
                if (isHovered) hoveredIdx = i;
                var isSelected = i == selected;

                var pinR = UiTheme.Px(isSelected || isHovered ? 8.5f : 6.5f);
                var pinCol = isSelected ? UiTheme.GoldBright : isHovered ? UiTheme.AetherBright : UiTheme.Aether;
                if (isSelected || isHovered)
                    draw.AddCircleFilled(pos, pinR + UiTheme.Px(4f), UiTheme.U32(pinCol, 0.30f));

                draw.AddCircleFilled(pos, pinR, UiTheme.U32(UiTheme.BgHeader));
                draw.AddCircleFilled(pos, pinR - UiTheme.Px(1.8f), UiTheme.U32(pinCol));

                var num = (i + 1).ToString();
                var numSize = ImGui.CalcTextSize(num);
                draw.AddText(pos - numSize * 0.5f, UiTheme.U32(UiTheme.BgHeader), num);
            }

            ImGui.SetCursorScreenPos(framePos);
            ImGui.InvisibleButton("##map_canvas", size + new Vector2(framePad * 2f));
            if (hoveredIdx >= 0)
            {
                var hp = points[hoveredIdx];
                ImGui.SetTooltip($"{pointNames[hoveredIdx]} ({hp.X:F1}, {hp.Y:F1})\n点击在游戏地图中标记");
                if (ImGui.IsItemClicked())
                {
                    selected = hoveredIdx;
                    Services.GameGui.OpenMapWithMapLink(new(territory, info.Id, hp.X, hp.Y));
                }
            }

            ImGui.SameLine(0f, gap);
        }

        if (ImGui.BeginChild("##point_list", Vector2.Zero))
        {
            ImGui.TextColored(UiTheme.TextSecondary, $"候选坐标 ({points.Length}) · 点击标记地图");
            ImGui.Spacing();

            for (var i = 0; i < points.Length; i++)
            {
                var pt = points[i];
                var isSelected = i == selected;
                var cardW = Math.Max(80f, ImGui.GetContentRegionAvail().X);
                var cardH = UiTheme.Px(44f);
                var pos = ImGui.GetCursorScreenPos();
                var draw = ImGui.GetWindowDrawList();

                var clicked = ImGui.InvisibleButton($"##pt_card_{i}", new Vector2(cardW, cardH));
                var hovered = ImGui.IsItemHovered();

                var bg = isSelected ? UiTheme.GoldSoft : hovered ? UiTheme.BgCardHover : UiTheme.BgCard;
                var border = isSelected ? UiTheme.BorderAccent : hovered ? UiTheme.BorderAccent with { W = 0.25f } : UiTheme.BorderSubtle;
                draw.AddRectFilled(pos, pos + new Vector2(cardW, cardH), UiTheme.U32(bg), UiTheme.Px(8f));
                draw.AddRect(pos, pos + new Vector2(cardW, cardH), UiTheme.U32(border), UiTheme.Px(8f));

                var badgeSize = UiTheme.Px(24f);
                var badgePos = pos + new Vector2(UiTheme.Px(10f), (cardH - badgeSize) * 0.5f);
                draw.AddRectFilled(badgePos, badgePos + new Vector2(badgeSize), UiTheme.U32(isSelected ? UiTheme.Gold : UiTheme.AetherSoft), UiTheme.Px(6f));
                var idxStr = (i + 1).ToString("D2");
                var idxSize = ImGui.CalcTextSize(idxStr);
                draw.AddText(badgePos + (new Vector2(badgeSize) - idxSize) * 0.5f, UiTheme.U32(isSelected ? UiTheme.BgHeader : UiTheme.AetherBright), idxStr);

                var textX = badgePos.X + badgeSize + UiTheme.Px(10f);
                var nameStr = pointNames[i];
                var coordStr = $"X: {pt.X:F1}   Y: {pt.Y:F1}";
                var nameSize = ImGui.CalcTextSize(nameStr);
                var coordSize = ImGui.CalcTextSize(coordStr);
                var blockH = nameSize.Y + UiTheme.Px(2f) + coordSize.Y;
                var textY = pos.Y + (cardH - blockH) * 0.5f;

                draw.AddText(new Vector2(textX, textY), UiTheme.U32(isSelected ? UiTheme.GoldBright : UiTheme.TextPrimary), nameStr);
                draw.AddText(new Vector2(textX, textY + nameSize.Y + UiTheme.Px(2f)), UiTheme.U32(UiTheme.TextMuted), coordStr);

                var iconBox = new Vector2(UiTheme.Px(24f), cardH);
                UiWidgets.DrawCenteredIcon(draw, new Vector2(pos.X + cardW - UiTheme.Px(30f), pos.Y), iconBox, FontAwesomeIcon.MapMarkerAlt, isSelected ? UiTheme.GoldBright : UiTheme.TextMuted);

                if (clicked && info != null)
                {
                    selected = i;
                    Services.GameGui.OpenMapWithMapLink(new(territory, info.Id, pt.X, pt.Y));
                }
                ImGui.Dummy(new Vector2(0f, UiTheme.Px(4f)));
            }
        }
        ImGui.EndChild();
        ImGui.EndChild();
    }
}

using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface.Windowing;

namespace RankSHelper;

internal sealed record QueryResult(string World, HuntStatus? Status, string? Error);
internal sealed record QueryKey(Hunt Hunt, uint Instance);

internal sealed class HuntQuery : IDisposable
{
    private readonly Configuration config;
    private readonly HuntCatalog catalog;
    private readonly HuntMapWindow map;
    private readonly HttpClient http = new() { BaseAddress = BearTracker.BaseAddress, Timeout = TimeSpan.FromSeconds(8) };
    private readonly BearTracker bear;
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
        bear = new(http);
    }

    internal void Draw()
    {
        var auto = config.QueryOnZoneChange;
        if (ImGui.Checkbox("进图时查询触发状态并在聊天栏提示", ref auto)) { config.QueryOnZoneChange = auto; config.Save(); }
        if (auto)
        {
            var autoPoints = config.ShowPointsOnZoneChange;
            if (ImGui.Checkbox("可触发时弹出候选点位", ref autoPoints)) { config.ShowPointsOnZoneChange = autoPoints; config.Save(); }
        }
        if (!Services.Client.IsLoggedIn || catalog.Hunts.Length == 0)
        { ImGui.TextUnformatted("登录角色后可查询支持的 S 怪。"); return; }
        var zone = Services.CurrentZone;
        if (worldsFor != zone.World)
        {
            worldsFor = zone.World;
            worlds = catalog.RelatedWorlds(worldsFor);
        }
        if (worlds.Length == 0) { ImGui.TextUnformatted("当前区服尚未加载。"); return; }
        if (!worlds.Any(w => w.Id == selectedWorld)) selectedWorld = zone.World;
        if (ImGui.BeginCombo("S怪", catalog.Hunts[selectedHunt].Name))
        {
            for (int i = 0; i < catalog.Hunts.Length; i++)
            {
                var hunt = catalog.Hunts[i];
                if (ImGui.Selectable($"{hunt.Name} · {catalog.ZoneName(hunt.Territory)}##{hunt.NpcId}", i == selectedHunt)) selectedHunt = i;
            }
            ImGui.EndCombo();
        }
        if (ImGui.BeginCombo("服务器", allWorlds ? "当前大区全部服务器" : catalog.WorldName(selectedWorld)))
        {
            if (ImGui.Selectable("当前大区全部服务器", allWorlds)) allWorlds = true;
            foreach (var world in worlds)
                if (ImGui.Selectable(world.Name, !allWorlds && selectedWorld == world.Id))
                { selectedWorld = world.Id; allWorlds = false; }
            ImGui.EndCombo();
        }
        if (ImGui.BeginCombo("查询范围", selectedInstance == 0 ? "默认" : $"{selectedInstance} 线"))
        {
            if (ImGui.Selectable("默认", selectedInstance == 0)) selectedInstance = 0;
            for (var line = 1; line <= 9; line++)
                if (ImGui.Selectable($"{line} 线", selectedInstance == line)) selectedInstance = line;
            ImGui.EndCombo();
        }
        ImGui.BeginDisabled(statusTask != null);
        if (ImGui.Button("查询刷新窗口"))
            StartStatus(new(catalog.Hunts[selectedHunt], (uint)selectedInstance),
                allWorlds ? worlds.Select(w => w.Name).ToArray() : [catalog.WorldName(selectedWorld)]);
        ImGui.EndDisabled();
        ImGui.SameLine();
        ImGui.BeginDisabled(pointsTask != null || allWorlds);
        if (ImGui.Button("查询候选点位"))
            StartPoints(new(catalog.Hunts[selectedHunt], (uint)selectedInstance), catalog.WorldName(selectedWorld));
        ImGui.EndDisabled();
        if (statusTask != null || pointsTask != null) ImGui.TextUnformatted("正在查询熊站…");
        if (message.Length > 0) ImGui.TextWrapped(message);
        if (requested == null || results.Length == 0) return;
        ImGui.Separator();
        ImGui.TextUnformatted(Zone.WithInstance(requested.Hunt.Name, requested.Instance));
        foreach (var row in results)
        {
            ImGui.TextUnformatted(row.World);
            if (row.Status is not { } status) { ImGui.TextWrapped(row.Error ?? "查询失败"); continue; }
            var earliest = DateTimeOffset.FromUnixTimeMilliseconds((long)status.ExpectMinTime).ToLocalTime();
            var latest = DateTimeOffset.FromUnixTimeMilliseconds((long)status.ExpectMaxTime).ToLocalTime();
            ImGui.TextUnformatted($"{earliest:MM-dd HH:mm} 至 {latest:MM-dd HH:mm} · {status.Phase(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())}");
            if (ImGui.SmallButton($"查看点位##{row.World}") && pointsTask == null) StartPoints(requested, row.World);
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
        try { return new(world, await bear.Status(world, query.Hunt.BearKey, query.Instance, token).ConfigureAwait(false), null); }
        catch (Exception ex) { return new(world, null, ErrorText(ex)); }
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
    private QueryKey? query;
    private string world = "";
    private string? triggerPhase;
    private string pointsMessage = "";
    private SpawnPoint[] points = [];
    private int selected = -1;

    internal void OpenMap(QueryKey key, string worldName, string? phase = null)
    {
        query = key;
        world = worldName;
        triggerPhase = phase;
        pointsMessage = "正在查询熊站候选点位…";
        points = [];
        selected = -1;
        SizeCondition = ImGuiCond.FirstUseEver;
        Size = new Vector2(700, 510);
        IsOpen = true;
    }

    internal void SetPoints(SpawnPoint[] data, string? error = null)
    {
        points = data;
        pointsMessage = error ?? "熊站当前没有候选点位。";
    }

    internal void CloseAutomatic()
    {
        if (triggerPhase != null) IsOpen = false;
    }

    public override void Draw()
    {
        if (query == null) return;
        ImGui.TextUnformatted(Zone.WithInstance($"{world} · {query.Hunt.Name}", query.Instance));
        if (triggerPhase != null) ImGui.TextUnformatted(triggerPhase);
        if (points.Length == 0) { ImGui.TextWrapped(pointsMessage); return; }
        var territory = query.Hunt.Territory;
        var info = catalog.Map(territory);
        if (info != null && Services.Textures.GetFromGame(info.Texture).GetWrapOrDefault() is { } texture)
        {
            var origin = ImGui.GetCursorScreenPos();
            var side = Math.Clamp(ImGui.GetContentRegionAvail().X - 180, 80, 480);
            var size = new Vector2(side);
            ImGui.Image(texture.Handle, size);
            for (int i = 0; i < points.Length; i++)
            {
                var pos = origin + info.ToTexture(new(points[i].X, points[i].Y), size);
                ImGui.GetWindowDrawList().AddCircleFilled(pos, 5, i == selected ? 0xff00d7ff : 0xff00ff00);
            }
            ImGui.SameLine();
        }
        ImGui.BeginGroup();
        for (int i = 0; i < points.Length; i++)
        {
            var p = points[i];
            if (ImGui.Button($"{p.Key.Replace("SpawnPoint", "点位 ")} ({p.X:F1}, {p.Y:F1})##{i}") && info != null)
            {
                selected = i;
                Services.GameGui.OpenMapWithMapLink(new(territory, info.Id, p.X, p.Y));
            }
        }
        ImGui.EndGroup();
    }
}

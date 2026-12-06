using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface.Windowing;

namespace RankSSpawnHelperLocal;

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
    private Zone previousZone;
    private uint worldsFor;
    private GameWorld[] worlds = [];
    private int selectedHunt;
    private int selectedInstance;
    private uint selectedWorld;
    private bool allWorlds;
    private Task<QueryResult[]>? statusTask;
    private QueryKey? requested;
    private Zone? automaticZone;
    private QueryResult[] results = [];
    private Task<SpawnPoint[]>? pointsTask;
    private (QueryKey Key, string World, Zone? Automatic)? requestedPoints;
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
        if (ImGui.Checkbox("换图时查询本图刷新窗口", ref auto)) { config.QueryOnZoneChange = auto; config.Save(); }
        if (auto)
        {
            var autoPoints = config.ShowPointsOnZoneChange;
            if (ImGui.Checkbox("同时打开候选点位", ref autoPoints)) { config.ShowPointsOnZoneChange = autoPoints; config.Save(); }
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
        if (ImGui.InputInt("分线（0 为无线）", ref selectedInstance)) selectedInstance = Math.Clamp(selectedInstance, 0, 9);
        ImGui.BeginDisabled(statusTask != null);
        if (ImGui.Button("查询刷新窗口"))
            StartStatus(new(catalog.Hunts[selectedHunt], (uint)selectedInstance),
                allWorlds ? worlds.Select(w => w.Name).ToArray() : [catalog.WorldName(selectedWorld)], null);
        ImGui.EndDisabled();
        ImGui.SameLine();
        ImGui.BeginDisabled(pointsTask != null || allWorlds);
        if (ImGui.Button("查询候选点位"))
            StartPoints(new(catalog.Hunts[selectedHunt], (uint)selectedInstance), catalog.WorldName(selectedWorld), null);
        ImGui.EndDisabled();
        if (statusTask != null || pointsTask != null) ImGui.TextUnformatted("正在查询熊站…");
        if (message.Length > 0) ImGui.TextWrapped(message);
        if (requested == null || results.Length == 0) return;
        ImGui.Separator();
        ImGui.TextUnformatted($"{requested.Hunt.Name} · {LineName(requested.Instance)}");
        foreach (var row in results)
        {
            ImGui.TextUnformatted(row.World);
            if (row.Status is not { } status) { ImGui.TextWrapped(row.Error ?? "查询失败"); continue; }
            var earliest = DateTimeOffset.FromUnixTimeMilliseconds((long)status.ExpectMinTime).ToLocalTime();
            var latest = DateTimeOffset.FromUnixTimeMilliseconds((long)status.ExpectMaxTime).ToLocalTime();
            ImGui.TextUnformatted($"{earliest:MM-dd HH:mm} 至 {latest:MM-dd HH:mm} · {Phase(status)}");
            if (status.Missing != 0) ImGui.TextUnformatted("熊站标记为丢失");
            if (ImGui.SmallButton($"查看点位##{row.World}") && pointsTask == null) StartPoints(requested, row.World, null);
        }
    }

    internal void CurrentPoints()
    {
        if (!Services.Client.IsLoggedIn) { Services.Print("请先登录角色。"); return; }
        var zone = Services.CurrentZone;
        if (catalog.ForTerritory(zone.Territory) is not { } hunt) { Services.Print("当前地图没有可查询的 S 怪。"); return; }
        if (pointsTask == null) StartPoints(new(hunt, zone.Instance), catalog.WorldName(zone.World), null);
    }

    internal void Update()
    {
        var zone = Services.Client.IsLoggedIn ? Services.CurrentZone : default;
        if (pointsTask is { IsCompleted: true } finishedPoints && requestedPoints is { } pointKey)
        {
            pointsTask = null;
            try
            {
                var points = finishedPoints.GetAwaiter().GetResult();
                if (zone.World != 0 && (!pointKey.Automatic.HasValue || pointKey.Automatic == zone))
                    map.ShowPoints(pointKey.Key, pointKey.World, points);
            }
            catch (Exception ex) { ReportError(ex); }
        }
        if (statusTask is { IsCompleted: true } finishedStatus && requested != null)
        {
            statusTask = null;
            var rows = finishedStatus.GetAwaiter().GetResult();
            if (automaticZone == null || automaticZone == zone)
            {
                results = rows;
                if (automaticZone != null && rows.FirstOrDefault() is { } row)
                {
                    if (row.Status is { } status)
                    {
                        Services.Print($"{row.World} {LineName(requested.Instance)} · {requested.Hunt.Name} · {Phase(status)}");
                        if (config.ShowPointsOnZoneChange && pointsTask == null) StartPoints(requested, row.World, zone);
                    }
                    else Services.Print(row.Error ?? "熊站查询失败");
                }
            }
        }
        if (zone == previousZone || Services.Condition[ConditionFlag.BetweenAreas] || Services.Condition[ConditionFlag.BetweenAreas51]) return;
        if (zone.World != 0 && config.QueryOnZoneChange && statusTask != null) return;
        previousZone = zone;
        if (zone.World == 0) { results = []; map.IsOpen = false; return; }
        var here = catalog.ForTerritory(zone.Territory);
        if (here == null) return;
        var idx = Array.FindIndex(catalog.Hunts, h => h.NpcId == here.NpcId);
        if (idx >= 0) selectedHunt = idx;
        selectedInstance = (int)zone.Instance;
        selectedWorld = zone.World;
        if (config.QueryOnZoneChange) StartStatus(new(here, zone.Instance), [catalog.WorldName(zone.World)], zone);
    }

    private void StartStatus(QueryKey query, string[] worlds, Zone? fromZone)
    {
        requested = query;
        results = [];
        message = "";
        automaticZone = fromZone;
        statusTask = Task.WhenAll(worlds.Select(world => FetchOne(query, world, lifetime.Token)));
    }

    private async Task<QueryResult> FetchOne(QueryKey query, string world, CancellationToken token)
    {
        try { return new(world, await bear.Status(world, query.Hunt.BearKey, query.Instance, token).ConfigureAwait(false), null); }
        catch (Exception ex) { return new(world, null, ErrorText(ex)); }
    }

    private void StartPoints(QueryKey key, string world, Zone? fromZone)
    {
        message = "";
        requestedPoints = (key, world, fromZone);
        pointsTask = bear.Points(world, key.Hunt.BearKey, key.Instance, lifetime.Token);
    }

    private void ReportError(Exception ex)
    {
        message = ErrorText(ex);
        Services.Print(message);
    }

    private static string ErrorText(Exception ex) => ex is OperationCanceledException ? "熊站查询超时，可重新查询。" : $"熊站查询失败，{ex.Message}";
    internal static string LineName(uint line) => line == 0 ? "无线" : $"{line} 线";
    private static string Phase(HuntStatus status)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (now < status.ExpectMinTime) return "冷却中";
        if (now >= status.ExpectMaxTime) return "已进入强制期";
        return $"刷新窗口进度 {(now - status.ExpectMinTime) / (status.ExpectMaxTime - status.ExpectMinTime):P0}";
    }

    internal void Logout()
    {
        lifetime.Cancel();
        lifetime.Dispose();
        lifetime = new();
        statusTask = null;
        pointsTask = null;
        requested = null;
        requestedPoints = null;
        automaticZone = null;
        results = [];
        previousZone = default;
        message = "";
        map.IsOpen = false;
    }

    public void Dispose()
    {
        lifetime.Cancel();
        lifetime.Dispose();
        http.Dispose();
    }
}

internal sealed class HuntMapWindow(HuntCatalog catalog) : Window("候选点位###RankSSpawnHelperLocalMap")
{
    private QueryKey? query;
    private string world = "";
    private SpawnPoint[] points = [];
    private int selected = -1;

    internal void ShowPoints(QueryKey key, string worldName, SpawnPoint[] data)
    {
        query = key;
        world = worldName;
        points = data;
        selected = -1;
        SizeCondition = ImGuiCond.FirstUseEver;
        Size = new Vector2(700, 510);
        IsOpen = true;
    }

    public override void Draw()
    {
        if (query == null) return;
        ImGui.TextUnformatted($"{world} · {HuntQuery.LineName(query.Instance)} · {query.Hunt.Name}");
        if (points.Length == 0) { ImGui.TextUnformatted("熊站当前没有候选点位。"); return; }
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

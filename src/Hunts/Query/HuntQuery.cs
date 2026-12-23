using Dalamud.Game.ClientState.Conditions;

namespace RankSHelper;

internal sealed record QueryResult(string World, HuntStatus? Status, string? Error);
internal sealed record QueryKey(Hunt Hunt, uint Instance);
internal readonly record struct HuntTiming(bool Ready, TriggerWindow? Window, long SeenAt = 0, long DeathAt = 0);

internal sealed partial class HuntQuery : IDisposable
{
    private readonly Configuration config;
    private readonly HuntCatalog catalog;
    private readonly HuntMapWindow map;
    private readonly HuntConditions conditions;
    private readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(8) };
    internal BearData Data { get; }
    private readonly BearTracker bear;
    private CancellationTokenSource lifetime = new();
    private CancellationTokenSource visit = new();
    private Zone previousZone;
    private QueryKey? pendingEntryStatus;
    private (QueryKey Key, string World, HuntStatus Status)? pendingEntryMap;
    private int selectedHunt;
    private int selectedInstance;
    private uint selectedWorld;
    private Task<QueryResult[]>? statusTask;
    private QueryKey? requested;
    private CancellationToken? automaticStatus;
    private QueryResult[] results = [];
    private long nextResultRead, nextMapRead;
    private Task<(SpawnPoint[] Points, string? Error)>? pointsTask;
    private (QueryKey Key, string World, CancellationToken? Automatic, bool Refresh)? requestedPoints;
    private string message = "";

    internal HuntQuery(Configuration config, HuntCatalog catalog, HuntMapWindow map)
    {
        this.config = config;
        this.catalog = catalog;
        this.map = map;
        conditions = new(WeatherRates.Read, () => config.QueryFishEyes, WeatherRates.Current);
        http.DefaultRequestHeaders.UserAgent.Add(new("RankSHelper", typeof(HuntQuery).Assembly.GetName().Version!.ToString(3)));
        Data = new(http);
        bear = new(Data);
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
                if (pointKey.Refresh)
                {
                    if (map.IsOpen) map.SetPoints(points, error);
                }
                else if (error != null)
                {
                    message = error;
                    Services.Print(error);
                }
                if (!pointKey.Refresh && (pointKey.Automatic != null || error == null))
                {
                    if (pointKey.Automatic == null) map.OpenMap(pointKey.Key, pointKey.World);
                    map.SetPoints(points, error);
                }
                nextMapRead = Environment.TickCount64 + BearData.MapIntervalMs;
            }
        }
        if (statusTask is { IsCompleted: true } finishedStatus && requested != null)
        {
            statusTask = null;
            var rows = finishedStatus.GetAwaiter().GetResult();
            if (automaticStatus == null || (config.QueryOnZoneChange && !automaticStatus.Value.IsCancellationRequested))
            {
                results = rows;
                nextResultRead = Environment.TickCount64 + BearData.TimerIntervalMs;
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
            // A previous map request may have kept this popup waiting across an ET boundary.
            if (autoMapEnabled && Evaluate(popup.Key, popup.Status) is { CanAttempt: true } outlook)
            {
                map.OpenMap(popup.Key, popup.World, $"进图时 · {outlook.Phase}");
                StartPoints(popup.Key, popup.World, visit.Token);
            }
        }
        if (pointsTask == null && map.IsOpen && map.Target is { } target && Environment.TickCount64 >= nextMapRead)
        {
            requestedPoints = (target.Key, target.World, null, true);
            pointsTask = FetchPoints(target.Key, target.World, lifetime.Token);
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

    private HuntOutlook Evaluate(QueryKey key, HuntStatus status) =>
        status.Outlook(key.Hunt.NpcId, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), conditions);

    private void NotifyOnEntry(QueryKey key, QueryResult row)
    {
        var location = Zone.WithInstance($"{row.World} · {catalog.ZoneName(key.Hunt.Territory)}", key.Instance);
        if (row.Status is not { } status)
        {
            Services.Print($"{location} · {key.Hunt.Name} · {row.Error ?? "熊站查询失败"}");
            return;
        }
        var outlook = Evaluate(key, status);
        if (outlook.Triggerable is { } triggerable)
        {
            // 只有首段表示当前状态，后续的「预计可触发」属于预报。
            var text = outlook.Message;
            var split = text.IndexOf(" · ", StringComparison.Ordinal);
            var notice = Services.ChatPrefix()
                .AddText($"{location} · ").AddUiForeground(key.Hunt.Name, 31).AddText(" · ")
                .AddUiForeground(split < 0 ? text : text[..split], triggerable ? config.TriggerableColor : config.UntriggerableColor);
            if (split >= 0) notice.AddText(text[split..]);
            Services.Chat.Print(notice.Build());
        }
        else Services.Print($"{location} · {key.Hunt.Name} · {outlook.Message}");
        if (config.ShowPointsOnZoneChange && HuntRules.RequiresSpawnPoints(key.Hunt.Territory) && outlook.CanAttempt)
            pendingEntryMap = (key, row.World, status);
    }

    private void RefreshVisibleResults()
    {
        // Refresh only the displayed query. Hidden tabs and closed maps have no
        // subscriptions, and only the original zone entry can print or pop up.
        if (statusTask == null && requested is { } visible && results.Length > 0 && Environment.TickCount64 >= nextResultRead)
        {
            automaticStatus = null;
            statusTask = ReadRows(visible, results.Select(row => row.World).ToArray(), lifetime.Token);
        }
    }

    private void StartStatus(QueryKey query, string[] worlds, CancellationToken? automatic = null)
    {
        requested = query;
        results = [];
        message = "";
        automaticStatus = automatic;
        statusTask = ReadRows(query, worlds, automatic ?? lifetime.Token);
    }

    private Task<QueryResult[]> ReadRows(QueryKey query, string[] worlds, CancellationToken token) =>
        Task.WhenAll(worlds.Select(world => FetchOne(world, query.Hunt.BearKey, query.Instance, worlds.Length == 1, token)));

    private async Task<QueryResult> FetchOne(string world, string hunt, uint line, bool allowSingle, CancellationToken token,
        bool forCounter = false)
    {
        try { return new(world, await bear.Status(world, hunt, line, allowSingle, token, forCounter).ConfigureAwait(false), null); }
        catch (Exception ex) { return new(world, null, ErrorText(ex)); }
    }

    internal HuntTiming Timing(Zone zone, bool forCounter = true, bool allowSingle = true)
    {
        if (catalog.ForTerritory(zone.Territory) is not { } hunt) return new(true, null);
        // BearData returns completed tasks on cache hits, including failures during backoff.
        // A finished but unavailable window must not block the counter's sighting/finish queue.
        var task = FetchOne(catalog.WorldName(zone.World), hunt.BearKey, zone.Instance, allowSingle, lifetime.Token, forCounter);
        if (!task.IsCompletedSuccessfully) return default;
        var status = task.Result.Status;
        return new(true, status?.Window, status?.Seen ?? 0, status?.DeathAt ?? 0);
    }

    private void StartPoints(QueryKey key, string world, CancellationToken? automatic = null)
    {
        message = "";
        requestedPoints = (key, world, automatic, false);
        pointsTask = FetchPoints(key, world, automatic ?? lifetime.Token);
    }

    private async Task<(SpawnPoint[] Points, string? Error)> FetchPoints(QueryKey key, string world, CancellationToken token)
    {
        var opens = key == requested ? results.FirstOrDefault(r => r.World == world)?.Status?.Window?.Open ?? 0 : 0;
        try { return (await bear.Points(world, key.Hunt.BearKey, key.Instance, opens, token).ConfigureAwait(false), null); }
        catch (Exception ex) { return ([], ErrorText(ex)); }
    }

    private static string ErrorText(Exception ex) => ex switch
    {
        OperationCanceledException => "熊站查询超时，请稍后重试。",
        HttpRequestException { StatusCode: System.Net.HttpStatusCode.TooManyRequests } => ex.Message,
        _ => $"熊站查询失败，{ex.Message}",
    };

    internal void Logout()
    {
        lifetime.Cancel();
        lifetime.Dispose();
        lifetime = new();
        Data.Clear();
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
        Data.Dispose();
        http.Dispose();
    }
}

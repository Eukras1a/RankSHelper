namespace RankSHelper;

internal enum CounterConnectionState { WaitingForLogin, Connecting, Connected, Disconnected, Outdated }

internal sealed class CounterSync(Configuration config, KillCounter local, Uri endpoint, string token, HuntQuery query, CounterMessages messages) : IDisposable
{
    private sealed record PendingFinish(long Epoch, KillCounter.Session? Submitted, long At);
    private readonly Dictionary<Zone, RoundBoundary> boundaries = [];
    private readonly Dictionary<Zone, long> localAttemptEnds = [];
    private readonly Dictionary<Zone, (uint Id, long At)> recentSpawns = [];
    private readonly Dictionary<Zone, KillCounter.Session> queuedCounts = [];
    private readonly Dictionary<Zone, PendingFinish> pending = [];
    private readonly Dictionary<Zone, Queue<PendingFinish>> offlineFailures = [];
    private readonly HashSet<Zone> sentFinishes = [];
    private readonly HashSet<string> sentDiscards = [], locallyCounted = [];
    private readonly HashSet<string> stagedDiscards = [];
    private readonly HashSet<string> sentSightings = [];
    private string character = "";
    internal string ConnectedCharacter => character;
    private ulong contentId;
    private bool outboxChanged = true, hasDiscards, hasSightings;
    private bool supportsPendingWindow;
    private DateTime nextIdentityCheck, nextCleanup, nextOutbox, publishAt;
    private (Zone Zone, TriggerWindow? Window) announcedWindow;
    internal Dictionary<Zone, CounterRound> Active { get; } = [];
    private CounterRound[]? sortedActive;
    internal CounterRound[] SortedActive => sortedActive ??= Active.Values.OrderBy(r => r.Zone.Territory).ThenBy(r => r.Zone.Instance).ToArray();
    private CounterSocket? socket;
    private uint world;
    private DateTime retryAt;
    private int retrySeconds = 5;
    private DateTime nextFailureReport;
    internal CounterConnectionState ConnectionState { get; private set; } = CounterConnectionState.WaitingForLogin;
    internal bool Ready => ConnectionState == CounterConnectionState.Connected;
    internal event Action<Zone>? CounterUpdated;
    internal event Action<Zone>? RoundFinished;

    internal void Update(Zone zone)
    {
        var now = DateTime.UtcNow;
        if (now >= nextCleanup)
        {
            PruneDiscards(new DateTimeOffset(now.AddDays(-7)).ToUnixTimeMilliseconds());
            nextCleanup = now.AddHours(1);
        }
        config.FlushChanges();
        if (zone.World == 0 || !LoadCharacter(zone.World, now)) return;
        if (world != zone.World)
        {
            ResetView();
            world = zone.World;
        }
        if (socket != null)
            while (socket.Incoming.TryDequeue(out var reply)) Receive(reply);
        if (outboxChanged)
        {
            hasDiscards = config.PendingDiscards.Exists(e => e.Player == character);
            hasSightings = config.PendingSightings.Exists(e => e.Player == character);
            outboxChanged = false;
        }
        if (socket == null && now >= retryAt)
        {
            socket = new(endpoint, token, world, character);
            ConnectionState = CounterConnectionState.Connecting;
        }
        if (Ready && queuedCounts.Count != 0 && now >= publishAt) FlushCounts();
        if (now >= nextOutbox)
        {
            nextOutbox = now.AddMilliseconds(500);
            if (hasDiscards) FlushDiscards();
            if (Ready)
            {
                if (offlineFailures.Count != 0)
                    foreach (var location in offlineFailures.Keys.Where(z => z.World == world).ToArray()) ResumeOfflineFailures(location);
                foreach (var (location, finish) in pending)
                    if (location.World == world && !sentFinishes.Contains(location)) SendFinish(location, finish);
                if (hasSightings) FlushSightings();
            }
        }
        if (socket == null || !socket.Completion.IsCompleted) return;
        Services.Log.Debug("计数服务连接中断 {Reason}", socket.Completion.GetAwaiter().GetResult());
        Disconnect(CounterConnectionState.Disconnected);
        retryAt = now.AddSeconds(retrySeconds * (0.8 + 0.2 * Random.Shared.NextDouble()));
        retrySeconds = Math.Min(60, retrySeconds * 2);
    }

    private bool LoadCharacter(uint currentWorld, DateTime now)
    {
        var playerId = Services.Player.ContentId;
        if (playerId != 0 && playerId == contentId && world == currentWorld && now < nextIdentityCheck) return true;
        var player = playerId == 0 ? "" : Services.Character;
        if (player.Length == 0)
        {
            if (socket != null) Disconnect(CounterConnectionState.WaitingForLogin, drain: true);
            nextIdentityCheck = DateTime.MinValue;
            return false;
        }
        if (character.Length != 0 && (character != player || contentId != playerId))
        {
            Logout();
            local.Sessions.Clear();
        }
        if (character != player) outboxChanged = true;
        character = player;
        contentId = playerId;
        nextIdentityCheck = now.AddSeconds(1);
        return true;
    }

    private void OutboxChanged()
    {
        outboxChanged = true;
        config.MarkDirty();
    }

    private void PruneDiscards(long oldest)
    {
        if (config.PendingDiscards.RemoveAll(ev =>
        {
            if (ev == null) return true;
            if (ev.At >= oldest && HuntRules.DiscardFor(ev.Zone.Territory) != null) return false;
            sentDiscards.Remove(ev.Id);
            stagedDiscards.Remove(ev.Id);
            locallyCounted.Remove(ev.Id);
            return true;
        }) > 0) OutboxChanged();
    }

    internal void RecordDiscard(Zone zone)
    {
        var player = Services.Character;
        if (player.Length == 0 || !config.CountKills || HuntRules.DiscardFor(zone.Territory) == null) return;
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var window = KnownWindow(zone, query.Timing(zone).Window);
        if (window != null && now < window.Open) return;
        config.PendingDiscards.Add(new(Guid.NewGuid().ToString("N"), player, zone, now, window));
        OutboxChanged();
    }

    private long LastSpawned(Zone zone) => boundaries.GetValueOrDefault(zone) is { } b
        ? Math.Max(b.Spawned, b.Outcome == "spawned" ? b.Ended : 0) : 0;

    internal TriggerWindow? KnownWindow(Zone zone, TriggerWindow? bear)
    {
        var shared = Active.GetValueOrDefault(zone)?.Window;
        var latest = shared != null && (bear == null || shared.Open > bear.Open) ? shared : bear;
        return latest != null && latest.Open > LastSpawned(zone) ? latest : null;
    }

    private DiscardSighting? FirstPendingSighting(Zone zone)
    {
        if (!hasSightings) return null;
        DiscardSighting? first = null;
        foreach (var sighting in config.PendingSightings)
            if (sighting.Zone == zone && sighting.Player == character && (first == null || sighting.At < first.At))
                first = sighting;
        return first;
    }

    private void FlushDiscards()
    {
        for (var i = 0; i < config.PendingDiscards.Count; i++)
        {
            var ev = config.PendingDiscards[i];
            if (ev.Player != character || sentDiscards.Contains(ev.Id)) continue;
            var sighting = FirstPendingSighting(ev.Zone);
            if (sighting != null && (sighting.At < ev.At || sentSightings.Contains(sighting.Id))) continue;
            var known = ev.Window ?? KnownWindow(ev.Zone, query.Timing(ev.Zone).Window);
            if (sighting != null && known != null && known.Open > sighting.At) known = null;
            if (ev.Window != known)
            {
                config.PendingDiscards[i] = ev with { Window = known };
                config.MarkDirty();
            }
            if (known == null)
            {
                // On legacy servers, only stage an unknown discard when a sighting will close its cycle.
                if (!Ready || stagedDiscards.Contains(ev.Id) || (!supportsPendingWindow && sighting == null)) continue;
            }
            else CountDiscard(ev, known);
            if (!Ready) continue;
            socket!.Send(new { type = "Discard", eventId = ev.Id, ev.Zone, ev.At, window = known });
            sentDiscards.Add(ev.Id);
        }
    }

    private void CountDiscard(DiscardObservation ev, TriggerWindow known)
    {
        if (ev.Zone.World == world && config.CountKills && ev.At >= known.Open &&
            (!boundaries.TryGetValue(ev.Zone, out var boundary) || (ev.At > boundary.Ended && known.Open > LastSpawned(ev.Zone))) &&
            locallyCounted.Add(ev.Id))
            local.RecordDiscard(ev.Zone, ev.At, known);
    }

    internal HuntTiming RefreshTiming(Zone zone)
    {
        var timing = query.Timing(zone);
        if (HuntRules.DiscardFor(zone.Territory) is not { } rule || KnownWindow(zone, timing.Window) is not { } window) return timing;
        if (FirstPendingSighting(zone) is { } sighting && window.Open > sighting.At) return timing;
        if (local.Sessions.TryGetValue(zone, out var own) && own.Window != window) own.Classify(rule.Item, window);
        if (Ready && announcedWindow != (zone, window))
        {
            socket!.Send(new { type = "Window", zone, window });
            announcedWindow = (zone, window);
        }
        return timing;
    }

    private void FlushSightings()
    {
        for (var i = 0; i < config.PendingSightings.Count; i++)
        {
            var ev = config.PendingSightings[i];
            if (ev.Player != character || sentSightings.Contains(ev.Id)) continue;
            var timing = ev.Window != null ? new HuntTiming(true, ev.Window) : query.Timing(ev.Zone);
            if (!timing.Ready) continue;
            if (IsKnownSpawn(ev.Zone, ev.SpawnId, ev.At, timing.Window))
            {
                config.PendingSightings.RemoveAt(i--);
                OutboxChanged();
                continue;
            }
            // Confirmed-window frames precede this sighting on the same socket. Unknown-window frames need a staging ACK.
            if (hasDiscards && config.PendingDiscards.Exists(d => d.Zone == ev.Zone && d.Player == character && d.At <= ev.At &&
                !(d.Window != null && sentDiscards.Contains(d.Id)) && !stagedDiscards.Contains(d.Id))) continue;
            if (pending.TryGetValue(ev.Zone, out var prior) && prior.At <= ev.At && !sentFinishes.Contains(ev.Zone)) continue;
            FlushCount(ev.Zone);
            socket!.Send(new { type = "Sighting", eventId = ev.Id, ev.Zone, ev.At, ev.SpawnId,
                window = timing.Window is { } w && w.Open <= ev.At ? w : null });
            sentSightings.Add(ev.Id);
        }
    }

    private void Receive(CounterReply reply)
    {
        if (ConnectionState == CounterConnectionState.Outdated && reply.Type != "Snapshot") return;
        switch (reply.Type)
        {
            case "Snapshot":
                ApplySnapshot(reply);
                break;
            case "Counter" when reply.Round is { } row && row.Zone.World == world:
                if (reply.Boundary != null) ApplyBoundary(reply.Boundary);
                Active[row.Zone] = row;
                sortedActive = null;
                if (row.Window != null && HuntRules.DiscardFor(row.Zone.Territory) is { } discard && local.Sessions.TryGetValue(row.Zone, out var own) && own.Window != row.Window)
                    own.Classify(discard.Item, row.Window);
                CounterUpdated?.Invoke(row.Zone);
                break;
            case "Reset" when reply.Boundary is { } boundary:
                ApplyBoundary(boundary);
                if (reply.Next is { } next && next.Zone.World == world)
                {
                    Active[next.Zone] = next;
                    sortedActive = null;
                }
                if (local.Sessions.TryGetValue(boundary.Zone, out var ongoing)) Publish(boundary.Zone, ongoing);
                RoundFinished?.Invoke(boundary.Zone);
                break;
            case "Notice" when reply.Notice is { } notice:
                messages.Brief(notice);
                break;
            case "Detail" when reply.Round is { } detail:
                messages.Detail(detail);
                break;
            case "DiscardAck" when reply.EventId is { } id:
                if (!sentDiscards.Remove(id)) break;
                var confirmed = config.PendingDiscards.Find(ev => ev.Id == id && ev.Player == character);
                if (confirmed == null) break;
                if (reply.PendingWindow || (!supportsPendingWindow && confirmed.Window == null))
                {
                    stagedDiscards.Add(id);
                    break;
                }
                if (reply.Window != null) CountDiscard(confirmed, reply.Window);
                stagedDiscards.Remove(id);
                locallyCounted.Remove(id);
                config.PendingDiscards.Remove(confirmed);
                OutboxChanged();
                break;
            case "SightingAck" when reply.EventId is { } sighting:
                sentSightings.Remove(sighting);
                if (config.PendingSightings.Find(e => e.Id == sighting && e.Player == character) is { } seen)
                {
                    RememberSpawn(seen.Zone, seen.SpawnId, seen.At);
                    config.PendingSightings.Remove(seen);
                    OutboxChanged();
                }
                break;
            case "Error":
                if (reply.Zone is { } rejected)
                {
                    if (rejected.World == world && pending.ContainsKey(rejected))
                    {
                        CancelFinish(rejected);
                        if (local.Sessions.TryGetValue(rejected, out var resumed)) Publish(rejected, resumed);
                    }
                }
                else
                {
                    foreach (var zone in pending.Keys.Where(zone => zone.World == world).ToArray()) CancelFinish(zone);
                }
                Services.Print(reply.Message ?? "计数服务拒绝了请求。");
                break;
        }
    }

    private void ApplyBoundary(RoundBoundary boundary)
    {
        var zone = boundary.Zone;
        if (boundaries.TryGetValue(zone, out var seen) && seen.Id >= boundary.Id) return;
        boundaries[zone] = boundary;
        if (boundary.SpawnId is > 0 && boundary.Spawned > 0) RememberSpawn(zone, boundary.SpawnId.Value, boundary.Spawned);
        queuedCounts.Remove(zone);
        Active.Remove(zone);
        sortedActive = null;
        if (offlineFailures.TryGetValue(zone, out var queue))
        {
            while (queue.TryPeek(out var prior) && prior.At <= boundary.Ended) queue.Dequeue();
            if (queue.Count == 0) offlineFailures.Remove(zone);
        }
        if (pending.TryGetValue(zone, out var finish) && finish.Epoch != boundary.Id)
        {
            sentFinishes.Remove(zone);
            pending.Remove(zone);
        }
        if (local.Sessions.TryGetValue(zone, out var run))
        {
            if (run.Started < boundary.Ended || (run.Started == boundary.Ended && run.Epoch != null) ||
                (run.Window != null && run.Window.Open <= boundary.Ended && HuntRules.DiscardFor(zone.Territory) != null))
                local.Sessions.Remove(zone);
            else run.Epoch = boundary.Id;
        }
        if (boundary.Outcome == "failed") return;
        var removed = config.PendingDiscards.RemoveAll(ev =>
        {
            if (ev.Zone != zone || (ev.At > boundary.Ended && (ev.Window == null || ev.Window.Open > boundary.Ended))) return false;
            locallyCounted.Remove(ev.Id);
            sentDiscards.Remove(ev.Id);
            stagedDiscards.Remove(ev.Id);
            return true;
        });
        removed += config.PendingSightings.RemoveAll(ev =>
        {
            if (ev.Zone != zone || ev.At > boundary.Ended) return false;
            if (boundary.SpawnId == null && boundary.Outcome == "spawned" && ev.At == boundary.Ended)
                RememberSpawn(zone, ev.SpawnId, ev.At);
            sentSightings.Remove(ev.Id);
            return true;
        });
        if (removed > 0) OutboxChanged();
    }

    private void ApplySnapshot(CounterReply reply)
    {
        if (reply.Protocol < 2)
        {
            ConnectionState = CounterConnectionState.Outdated;
            return;
        }
        // Drain obsolete local observations before sending any queued counts on a new socket.
        foreach (var boundary in reply.Boundaries)
            if (boundary.Zone.World == world) ApplyBoundary(boundary);
        Active.Clear();
        sortedActive = null;
        queuedCounts.Clear();
        foreach (var row in reply.Active)
            if (row.Zone.World == world) Active[row.Zone] = row;
        ConnectionState = CounterConnectionState.Connected;
        supportsPendingWindow = reply.SupportsPendingWindow;
        retrySeconds = 5;
        nextOutbox = DateTime.MinValue;
        foreach (var (zone, finish) in pending.Where(entry => entry.Key.World == world).ToArray())
        {
            sentFinishes.Remove(zone);
            if (finish.Epoch != Epoch(zone) || (finish.Submitted == null && !Active.ContainsKey(zone))) pending.Remove(zone);
        }
        foreach (var (zone, run) in local.Sessions.Where(entry => entry.Key.World == world).ToArray())
        {
            if (pending.ContainsKey(zone)) continue;
            if (BelongsToRound(zone, run)) Publish(zone, run);
            else local.Sessions.Remove(zone);
        }
        if (Active.ContainsKey(Services.CurrentZone)) CounterUpdated?.Invoke(Services.CurrentZone);
    }

    private long Epoch(Zone zone) => boundaries.GetValueOrDefault(zone)?.Id ?? 0;

    private bool BelongsToRound(Zone zone, KillCounter.Session run)
    {
        if (!boundaries.TryGetValue(zone, out var last)) return run.Epoch is null or 0;
        if (HuntRules.DiscardFor(zone.Territory) != null && run.Window != null) return run.Window.Open > last.Ended;
        return run.Epoch is { } epoch ? epoch == last.Id : run.Started > last.Ended;
    }

    internal void Publish(Zone zone, KillCounter.Session run)
    {
        if (!Ready || zone.World != world || pending.ContainsKey(zone) || offlineFailures.ContainsKey(zone) ||
            run.Counts.Count == 0 || HuntRules.DiscardFor(zone.Territory) != null) return;
        run.Epoch = Epoch(zone);
        if (queuedCounts.Count == 0) publishAt = DateTime.UtcNow.AddMilliseconds(400);
        queuedCounts[zone] = run;
    }

    private void FlushCounts()
    {
        foreach (var (zone, run) in queuedCounts) SendCounts(zone, run, Epoch(zone));
        queuedCounts.Clear();
    }

    private void FlushCount(Zone zone)
    {
        if (queuedCounts.Remove(zone, out var run)) SendCounts(zone, run, Epoch(zone));
    }

    internal void ClearLocal(Zone zone)
    {
        FlushCount(zone);
        if (local.Sessions.Remove(zone) && !Ready && HuntRules.IsKillTerritory(zone.Territory))
            localAttemptEnds[zone] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    }

    private void SendCounts(Zone zone, KillCounter.Session run, long epoch) =>
        socket!.Send(new { type = "Count", zone, epoch, source = run.Source, started = run.Started, counts = run.Counts, window = query.Timing(zone).Window });

    internal KillCounter.Session? DisplayedLocal(Zone zone) => pending.TryGetValue(zone, out var finish)
        ? finish.Submitted : local.Sessions.GetValueOrDefault(zone);

    internal bool HasRun(Zone zone) => local.Sessions.ContainsKey(zone) || pending.ContainsKey(zone) || (Ready && Active.ContainsKey(zone));
    internal bool IsFinishing(Zone zone) => pending.ContainsKey(zone);

    // Read on the framework thread. The IPC returns a copy of this attempt's counts, keyed by BNpcName.
    internal (string Error, long LastEnd, int Required, Dictionary<uint, long> Counts) KillProgress(Zone zone)
    {
        if (!Services.Framework.IsInFrameworkUpdateThread) return ("请在框架线程读取击杀进度", 0, 0, []);
        if (zone.World == 0 || zone != Services.CurrentZone || world != zone.World) return ("正在等待当前服务器和分线", 0, 0, []);
        if (!config.CountKills) return ("请在主插件勾选「记录触发计数」", 0, 0, []);
        if (!local.Available) return ("主插件的击杀事件在当前游戏版本不可用", 0, 0, []);
        if (IsFinishing(zone) || Ready && offlineFailures.ContainsKey(zone)) return ("主插件正在结算本轮计数", 0, 0, []);
        var required = HuntRules.KillsPerTarget(zone.Territory);
        if (required == 0) return ("当前地图没有击杀规则", 0, 0, []);
        var boundary = Math.Max(localAttemptEnds.GetValueOrDefault(zone), boundaries.GetValueOrDefault(zone)?.Ended ?? 0);
        var shared = Ready ? Active.GetValueOrDefault(zone)?.Counts : null;
        var own = local.Sessions.GetValueOrDefault(zone);
        var confirmedLocal = own != null && BelongsToRound(zone, own) ? own.Counts : null;
        var result = new Dictionary<uint, long>();
        // Shared totals already include our kills. Our confirmed events are also a lower bound before the next reply.
        foreach (var id in HuntRules.KillTargets(zone.Territory))
            result[id] = Math.Max(shared?.GetValueOrDefault(id) ?? 0, confirmedLocal?.GetValueOrDefault(id) ?? 0);
        return ("", boundary, required, result);
    }

    private void ResumeOfflineFailures(Zone zone)
    {
        if (pending.ContainsKey(zone)) return;
        var queue = offlineFailures[zone];
        var finish = queue.Dequeue();
        pending[zone] = finish with { Epoch = Epoch(zone) };
        if (queue.Count == 0) offlineFailures.Remove(zone);
    }

    internal string? FailureUnavailable(Zone zone)
    {
        if (zone.World == 0) return "请先登录角色。";
        var required = HuntRules.KillsPerTarget(zone.Territory);
        var gathers = HuntRules.GathersRequired(zone.Territory);
        if (required == 0 && gathers == 0) return "「寄了」仅可在击杀或采集计数地图使用。";
        if (IsFinishing(zone)) return "本轮正在等待结算。";
        if (!HasRun(zone)) return "当前分线暂无进行中的计数。";
        var counts = Ready ? Active.GetValueOrDefault(zone)?.Counts : local.Sessions.GetValueOrDefault(zone)?.Counts;
        if (counts == null) return "等待计数服务确认本轮数量。";
        foreach (var target in HuntRules.KillTargets(zone.Territory))
            if (counts.GetValueOrDefault(target) < required) return $"击杀数量未达标，本图每种指定目标均需 {required} 只。";
        if (gathers > 0 && counts.Values.Sum() < gathers) return $"采集次数未达标，本轮需要成功采集指定物品 {gathers} 次。";
        var seconds = (nextFailureReport - DateTime.UtcNow).TotalSeconds;
        return seconds > 0 ? $"请在 {Math.Ceiling(seconds)} 秒后再报告触发失败。" : null;
    }

    internal void ReportFailure()
    {
        var zone = Services.CurrentZone;
        if (FailureUnavailable(zone) is { } reason) { Services.Print(reason); return; }
        nextFailureReport = DateTime.UtcNow.AddSeconds(15);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        local.Sessions.Remove(zone, out var submitted);
        queuedCounts.Remove(zone);
        if (Ready)
        {
            // Counts received while this report is in flight belong to the next attempt.
            var finish = new PendingFinish(Epoch(zone), submitted, now);
            pending[zone] = finish;
            SendFinish(zone, finish);
        }
        else if (submitted != null)
        {
            localAttemptEnds[zone] = now;
            PrintLocal(zone, "failed", submitted, now);
            if (!offlineFailures.TryGetValue(zone, out var queue)) offlineFailures[zone] = queue = new();
            queue.Enqueue(new(Epoch(zone), submitted, now));
            local.Sessions[zone] = submitted.NextAttempt();
            RoundFinished?.Invoke(zone);
        }
    }

    private void RememberSpawn(Zone zone, uint id, long at)
    {
        if (!recentSpawns.TryGetValue(zone, out var previous) || at > previous.At)
            recentSpawns[zone] = (id, at);
    }

    // Match the store's 24-hour actor guard and allow reuse in a newly opened window.
    private static bool SameSpawn(long last, long at, TriggerWindow? window) =>
        at - last < TimeSpan.FromDays(1).TotalMilliseconds && (window == null || window.Open <= last || window.Open > at);

    private bool IsKnownSpawn(Zone zone, uint id, long at, TriggerWindow? window) =>
        recentSpawns.TryGetValue(zone, out var last) && last.Id == id && SameSpawn(last.At, at, window);

    internal bool ReportSpawn(Zone zone, uint spawnId)
    {
        if (spawnId == 0 || character.Length == 0 || contentId != Services.Player.ContentId || character != Services.Character) return false;
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var window = query.Timing(zone).Window;
        if (IsKnownSpawn(zone, spawnId, now, window)) return false;
        if (config.PendingSightings.Exists(s => s.Player == character && s.Zone == zone && s.SpawnId == spawnId &&
            SameSpawn(s.At, now, window))) return window != null;
        config.PendingSightings.Add(new(Guid.NewGuid().ToString("N"), character, zone, now, spawnId, window));
        localAttemptEnds[zone] = now;
        OutboxChanged();
        if (Ready) return true;
        if (local.Sessions.Remove(zone, out var run) && HuntRules.CanReportFailure(zone.Territory)) PrintLocal(zone, "spawned", run, now);
        offlineFailures.Remove(zone);
        RoundFinished?.Invoke(zone);
        return true;
    }

    private void PrintLocal(Zone zone, string outcome, KillCounter.Session run, long now)
    {
        var window = query.Timing(zone).Window;
        var totals = run.CycleCounts();
        messages.Detail(new(0, zone, run.Started, run.LastUpdate, now, outcome, character, new(run.Counts),
            totals.Count == 0 ? [] : new() { [character] = run.CycleTotal }, window, window?.Probability(now),
            totals, run.CycleStarted == 0 ? run.Started : run.CycleStarted, run.Failures + (outcome == "failed" ? 1 : 0)));
    }

    private void SendFinish(Zone zone, PendingFinish finish)
    {
        var timing = query.Timing(zone);
        if (!timing.Ready || sentFinishes.Contains(zone)) return;
        if (finish.Submitted is { Counts.Count: > 0 } submitted) SendCounts(zone, submitted, finish.Epoch);
        socket!.Send(new { type = "Finish", zone, epoch = finish.Epoch, outcome = "failed", finish.At, window = timing.Window });
        sentFinishes.Add(zone);
    }

    private void CancelFinish(Zone zone)
    {
        sentFinishes.Remove(zone);
        if (!pending.Remove(zone, out var finish) || finish.Submitted is not { } submitted) return;
        if (local.Sessions.TryGetValue(zone, out var next))
        {
            foreach (var (target, count) in next.Counts) submitted.AddCount(target, count);
            submitted.LastUpdate = next.LastUpdate;
        }
        local.Sessions[zone] = submitted;
    }

    internal static string OutcomeName(string? outcome) => outcome switch
    {
        "spawned" => "触发成功", "failed" => "触发失败", _ => "进行中",
    };

    private void Disconnect(CounterConnectionState state, bool drain = false)
    {
        if (drain && Ready && socket != null)
        {
            FlushCounts();
            socket.CloseAfterSending();
        }
        else socket?.Dispose();
        socket = null;
        queuedCounts.Clear();
        sentFinishes.Clear();
        sentDiscards.Clear();
        stagedDiscards.Clear();
        supportsPendingWindow = false;
        sentSightings.Clear();
        announcedWindow = default;
        ConnectionState = state;
    }

    private void ResetView()
    {
        Disconnect(CounterConnectionState.WaitingForLogin, drain: true);
        boundaries.Clear();
        Active.Clear();
        sortedActive = null;
        retrySeconds = 5;
        retryAt = DateTime.MinValue;
    }

    internal void Logout()
    {
        ResetView();
        localAttemptEnds.Clear();
        pending.Clear();
        offlineFailures.Clear();
        locallyCounted.Clear();
        recentSpawns.Clear();
        outboxChanged = true;
        character = "";
        contentId = 0;
        nextFailureReport = DateTime.MinValue;
        world = 0;
        config.FlushChanges(force: true);
    }

    public void Dispose()
    {
        Disconnect(CounterConnectionState.Disconnected, drain: true);
        config.FlushChanges(force: true);
    }
}

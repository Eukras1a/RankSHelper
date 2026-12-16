namespace RankSHelper;

internal sealed partial class CounterSync
{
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

    internal string? DiscardUnavailable(Zone zone)
    {
        // 只有目击、没有击杀时间的记录也足以停止舍弃，保留计数流程自己的补查逻辑。
        var timing = query.Timing(zone, forCounter: false);
        if (!timing.Ready) return "正在确认当前分线的触发状态，请稍后再试。";
        if (timing.Seen) return "熊站已记录当前分线的 S 怪目击，已取消舍弃。";
        if (KnownWindow(zone, timing.Window) is not { } window) return "暂时无法确认最早可触发时间，已取消舍弃。";
        if (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() < window.Open) return "当前分线不可触发，已取消舍弃。";
        if (recentSpawns.GetValueOrDefault(zone).At >= window.Open ||
            config.PendingSightings.Exists(s => s.Zone == zone && s.At >= window.Open && s.Player == character))
            return "当前分线已目击 S 怪，已取消舍弃。";
        return null;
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
        // 舍弃按服务端确认的时间范围结算，本机可能只有本轮的一部分记录。
        if (local.Sessions.Remove(zone, out var run) && HuntRules.DiscardFor(zone.Territory) == null)
            PrintLocal(zone, "spawned", run, now);
        offlineFailures.Remove(zone);
        RoundFinished?.Invoke(zone);
        return true;
    }
}

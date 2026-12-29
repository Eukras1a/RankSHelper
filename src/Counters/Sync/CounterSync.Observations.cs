namespace RankSHelper;

internal sealed partial class CounterSync
{
    private readonly Dictionary<Zone, long> nextLocalEarlyNotice = [];

    private void OutboxChanged()
    {
        outboxChanged = true;
        config.MarkDirty();
    }

    private void PruneDiscards(long oldest)
    {
        if (config.LochsDiscards.RemoveAll(e => e == null || e.At < oldest) > 0) InvalidateDiscardItems();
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
        if (timing.SeenAt > 0) return "已记录当前分线的 S 怪触发，已取消舍弃。";
        var window = KnownWindow(zone, timing.Window);
        // 允许提前舍弃，成功回执由 RecordDiscard 分流。拆分期间仍须检查本次死亡后的新目击。
        if (DiscardSeen(zone, timing, window))
            return "当前分线已触发 S 怪，已取消舍弃。";
        return null;
    }

    private bool DiscardSeen(Zone zone, HuntTiming timing, TriggerWindow? window)
    {
        if (window != null)
            return SeenSince(zone, timing.DeathAt > 0 && timing.Window == window ? timing.DeathAt : window.Open);
        // 缺少周期起点时，沿用未知计时的一天目击保护。
        var since = DateTimeOffset.UtcNow.AddDays(-1).ToUnixTimeMilliseconds() + 1;
        return LastSpawned(zone) >= since || SeenSince(zone, since) || (Field.Zone == zone && Field.LastSeenAt >= since);
    }

    // 只用熊站确认的死亡计时。推算的最早可触发时间仍用于正常计数保护。
    private void SendEarlyAction(Zone zone, long at, string kind, uint target, int quantity, HuntTiming timing)
    {
        if (!supportsEarlyActions || !CanSync(zone) || !timing.Ready || sentLocation != zone ||
            CounterMonitor.Location(Services.CurrentZone) != zone || Services.Player.ContentId != contentId ||
            (Field.Zone == zone && Field.LastSeenAt >= timing.DeathAt) ||
            timing.Window != KnownWindow(zone, timing.Window) || SeenSince(zone, timing.DeathAt)) return;
        if (EarlyAction.Create(zone, at, kind, target, quantity, timing.DeathAt, timing.Window, timing.SeenAt) is { } action)
            socket!.Send(action);
    }

    internal void RecordCraft(Zone zone, uint item)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var timing = query.Timing(zone);
        if (KnownWindow(zone, timing.Window) is { } window && now < window.Open)
        {
            // 一次成功制作产出三份，完整与简略日志已在 AcceptCraft 中合并。
            SendEarlyAction(zone, now, "craft", item, 3, timing);
            return;
        }
        local.Record(zone, item);
    }

    internal void RecordDiscard(Zone zone, uint item, int quantity, bool fromMenu)
    {
        if (HuntRules.DiscardFor(zone.Territory) is not { } rule || !rule.Matches(item, quantity)) return;
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var timing = query.Timing(zone, forCounter: !fromMenu);
        var window = KnownWindow(zone, timing.Window);
        if (fromMenu && (timing.SeenAt > 0 || DiscardSeen(zone, timing, window))) return;
        if (fromMenu && (window == null || !timing.Ready && now < window.Open))
        {
            if (quantity != rule.StackSize || CounterMonitor.Location(Services.CurrentZone) != zone) return;
            if (supportsUntimedDiscards && CanSync(zone) && sentLocation == zone && Services.Player.ContentId == contentId)
                socket!.Send(new { type = "EarlyAction", timingUnknown = true, eventId = Guid.NewGuid().ToString("N"),
                    zone, at = now, kind = "discard", target = rule.Item, quantity });
            else if (now >= nextLocalEarlyNotice.GetValueOrDefault(zone) && (config.BriefFilter & BriefKind.Early) != 0 &&
                     CounterNotice.Early(zone) is { } notice)
            {
                messages.Brief(notice);
                nextLocalEarlyNotice[zone] = now + 60_000;
            }
            return;
        }
        if (window != null && now < window.Open)
        {
            SendEarlyAction(zone, now, "discard", rule.Item, quantity, timing);
            return;
        }
        var player = Services.Character;
        if (player.Length == 0 || ClosedCycle(CountCutoff(zone), now, window ?? timing.Window)) return;
        QueueDiscard(new(Guid.NewGuid().ToString("N"), player, zone, now, window), item);
    }

    private long LastSpawned(Zone zone) => boundaries.GetValueOrDefault(zone) is { } b
        ? Math.Max(b.Spawned, b.Outcome is "spawned" or "death" ? b.Ended : 0) : 0;

    // 离线时本机先收尾，仍须保留目击前的舍弃事件供重连结算。
    private long CountCutoff(Zone zone)
    {
        var spawned = LastSpawned(zone);
        if (!CanSync(zone))
            foreach (var ev in config.PendingSightings)
                if (ev.Zone == zone && ev.Player == character) spawned = Math.Max(spawned, ev.At);
        return spawned;
    }

    // 成功后各客户端的时钟可能略有偏差。新周期已确认时按实际时间，否则沿用一天的去重期限。
    private static bool ClosedCycle(long spawned, long at, TriggerWindow? window) =>
        spawned > 0 && (at <= spawned || (window != null
            ? window.Open <= spawned || window.Open > at
            : at - spawned < TimeSpan.FromDays(1).TotalMilliseconds));

    internal TriggerWindow? KnownWindow(Zone zone, TriggerWindow? bear)
    {
        var shared = checkingCounts.GetValueOrDefault(zone)?.Window ?? Active.GetValueOrDefault(zone)?.Window;
        var boundary = boundaries.GetValueOrDefault(zone);
        var latest = PreferTimer(boundary, countWindows.GetValueOrDefault(zone), shared);
        latest = PreferTimer(boundary, latest, bear);
        return latest != null && latest.Open > LastSpawned(zone) ? latest : boundary?.DeathWindow;
    }

    // 维护后的等待时间和可触发时长都缩短至 60%。比较计时依据的时间，
    // 防止较早返回的普通计时覆盖随后确认的维护计时。
    private static TriggerWindow? PreferTimer(RoundBoundary? boundary, TriggerWindow? known, TriggerWindow? hint)
    {
        if (hint == null) return known;
        var (early, late) = known == null || hint.Open >= known.Open ? (known, hint) : (hint, known);
        if (boundary?.DeathWindow is { } normal)
        {
            var delay = normal.Open - boundary.Ended;
            var span = normal.Force - normal.Open;
            if (hint.Open < boundary.Ended + delay * 3 / 5 - 60_000) return known;
            if (early != null && Math.Abs(early.Force - early.Open - span * 3 / 5) <= 1000 &&
                Math.Abs(late.Force - late.Open - span) <= 1000 &&
                early.Open - delay * 3 / 5 >= Math.Max(boundary.Ended, late.Open - delay) - 60_000) return early;
        }
        return late;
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
        if (ev.Zone.World == world && ev.At >= known.Open &&
            (!boundaries.TryGetValue(ev.Zone, out var boundary) || (ev.At > boundary.Ended && known.Open > LastSpawned(ev.Zone))) &&
            locallyCounted.Add(ev.Id))
            local.RecordDiscard(ev.Zone, ev.At, known);
    }

    internal HuntTiming RefreshTiming(Zone zone)
    {
        if (HuntRules.MinionsRequired(zone.Territory) > 0) return query.Timing(zone, forCounter: false);
        var timing = query.Timing(zone);
        if (HuntRules.UsesCountWindow(zone.Territory)) CheckCountTiming(zone, timing);
        if (HuntRules.DiscardFor(zone.Territory) is not { } rule || KnownWindow(zone, timing.Window) is not { } window) return timing;
        if (FirstPendingSighting(zone) is { } sighting && window.Open > sighting.At) return timing;
        if (local.Sessions.TryGetValue(zone, out var own) && own.Window != window) own.Classify(rule.Item, window);
        if (Ready && announcedWindow != (zone, window) && (timing.Window == window || window != boundaries.GetValueOrDefault(zone)?.DeathWindow))
        {
            socket!.Send(new { type = "Window", zone, window });
            announcedWindow = (zone, window);
        }
        return timing;
    }

    private void FlushSightings()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        for (var i = 0; i < config.PendingSightings.Count; i++)
        {
            var ev = config.PendingSightings[i];
            if (ev.Player != character || sentSightings.Contains(ev.Id)) continue;
            if (!SupportsCraftCounts && HuntRules.IsCraftTerritory(ev.Zone.Territory) ||
                !supportsMinionFailure && HuntRules.MinionsRequired(ev.Zone.Territory) > 0) continue;
            var timing = ev.Window != null ? new HuntTiming(true, ev.Window) : query.Timing(ev.Zone);
            if (!timing.Ready) continue;
            var window = SightingWindow(timing.Window, ev.At);
            var presenceAt = LivePresence(ev.PresenceAt, ev.At, now, timing.SeenAt);
            // 旧服务会无条件播报。暂存普通目击等待升级，但不能阻塞下一周期的舍弃。
            var unsupported = presenceAt == null && !supportsSilentSightings;
            if (IsKnownSpawn(ev.Zone, ev.SpawnId, ev.At, window) ||
                (unsupported && (now - ev.At >= TimeSpan.FromDays(1).TotalMilliseconds || timing.Window?.Open > ev.At)))
            {
                config.PendingSightings.RemoveAt(i--);
                OutboxChanged();
                continue;
            }
            if (unsupported) continue;
            // Confirmed-window frames precede this sighting on the same socket. Unknown-window frames need a staging ACK.
            if (hasDiscards && config.PendingDiscards.Exists(d => d.Zone == ev.Zone && d.Player == character && d.At <= ev.At &&
                !(d.Window != null && sentDiscards.Contains(d.Id)) && !stagedDiscards.Contains(d.Id))) continue;
            if (pending.TryGetValue(ev.Zone, out var prior) && prior.At <= ev.At && !sentFinishes.Contains(ev.Zone)) continue;
            FlushCount(ev.Zone);
            socket!.Send(new { type = "Sighting", eventId = ev.Id, ev.Zone, ev.At, ev.SpawnId, presenceAt, window });
            sentSightings.Add(ev.Id);
        }
    }

    private void RememberSpawn(Zone zone, uint id, long at)
    {
        if (!recentSpawns.TryGetValue(zone, out var previous) || at > previous.At)
            recentSpawns[zone] = (id, at);
    }

    private static long? LivePresence(long? presenceAt, long sighted, long now, long bearSeen) =>
        presenceAt is > 0 and var signal && signal <= sighted && now - signal is >= 0 and <= SpawnPresence.MaxAge &&
        (bearSeen <= 0 || now - bearSeen <= SpawnPresence.MaxAge) ? signal : null;

    // 补报时熊站可能已显示下一周期，只能使用目击当时已生效的时间。
    private static TriggerWindow? SightingWindow(TriggerWindow? window, long at) => window?.Open <= at ? window : null;

    private bool IsKnownSpawn(Zone zone, uint id, long at, TriggerWindow? window) =>
        ClosedCycle(LastSpawned(zone), at, window ?? KnownWindow(zone, null)) ||
        recentSpawns.TryGetValue(zone, out var last) && last.Id == id && ClosedCycle(last.At, at, window);

    internal bool ReportSpawn(Zone zone, uint spawnId, long? presenceAt)
    {
        if (!supportsMinionFailure && HuntRules.MinionsRequired(zone.Territory) > 0) return false;
        if (spawnId == 0 || character.Length == 0 || contentId != Services.Player.ContentId || character != Services.Character) return false;
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var timing = query.Timing(zone);
        var window = SightingWindow(timing.Window, now);
        if (IsKnownSpawn(zone, spawnId, now, window)) return timing.Ready;
        if (config.PendingSightings.Exists(s => s.Player == character && s.Zone == zone && s.SpawnId == spawnId &&
            ClosedCycle(s.At, now, window))) return true;
        presenceAt = HuntRules.IsCraftTerritory(zone.Territory) ? null : LivePresence(presenceAt, now, now, timing.SeenAt);
        config.PendingSightings.Add(new(Guid.NewGuid().ToString("N"), character, zone, now, spawnId, window)
            { PresenceAt = presenceAt });
        localAttemptEnds[zone] = now;
        OutboxChanged();
        if (CanSync(zone)) return true;
        // 舍弃按服务端确认的时间范围结算，本机可能只有本轮的一部分记录。
        if (local.Sessions.Remove(zone, out var run) && presenceAt != null && HuntRules.DiscardFor(zone.Territory) == null)
            PrintLocal(zone, "spawned", run, now);
        offlineFailures.Remove(zone);
        RoundFinished?.Invoke(zone);
        return true;
    }
}

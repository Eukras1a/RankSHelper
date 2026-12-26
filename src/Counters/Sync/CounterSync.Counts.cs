namespace RankSHelper;

internal sealed partial class CounterSync
{
    private long Epoch(Zone zone) => boundaries.GetValueOrDefault(zone)?.Id ?? 0;

    private bool BelongsToRound(Zone zone, KillCounter.Session run)
    {
        if (!boundaries.TryGetValue(zone, out var last)) return run.Epoch is null or 0;
        if (HuntRules.DiscardFor(zone.Territory) != null && run.Window != null)
            return last.Outcome == "failed" ? run.LastUpdate > last.Ended && run.Window.Open > LastSpawned(zone) : run.Window.Open > last.Ended;
        return run.Epoch is { } epoch ? epoch == last.Id : run.Started > last.Ended;
    }

    internal void Publish(Zone zone, KillCounter.Session run)
    {
        if (HuntRules.UsesCountWindow(zone.Territory))
        {
            CheckCountTiming(zone, query.Timing(zone));
            if (local.Sessions.GetValueOrDefault(zone) != run) return;
        }
        // 成功重置后仍可能收到延迟的日志。先清掉本机记录，避免重连时以新轮次重新发布。
        var spawned = CountCutoff(zone);
        if (spawned > 0 && ClosedCycle(spawned, run.Started,
            run.Window ?? KnownWindow(zone, null) ?? query.Timing(zone).Window))
        {
            queuedCounts.Remove(zone);
            local.Sessions.Remove(zone);
            return;
        }
        QueueCount(zone, run);
    }

    private void QueueCount(Zone zone, KillCounter.Session run)
    {
        if (!CanSync(zone) || pending.ContainsKey(zone) || offlineFailures.ContainsKey(zone) ||
            run.Counts.Count == 0 || HuntRules.DiscardFor(zone.Territory) != null) return;
        run.Epoch = Epoch(zone);
        if (queuedCounts.Count == 0) publishAt = DateTime.UtcNow.AddMilliseconds(400);
        queuedCounts[zone] = run;
    }

    private void FlushCounts()
    {
        foreach (var zone in queuedCounts.Keys.ToArray()) FlushCount(zone);
        if (queuedCounts.Count > 0) publishAt = DateTime.UtcNow.AddMilliseconds(400);
    }

    private void FlushCount(Zone zone)
    {
        if (!queuedCounts.ContainsKey(zone) || !RefreshTiming(zone).Ready) return;
        if (queuedCounts.Remove(zone, out var run)) SendCounts(zone, run, Epoch(zone));
    }

    internal void ClearLocal(Zone zone)
    {
        FlushCount(zone);
        queuedCounts.Remove(zone);
        if (local.Sessions.Remove(zone) && !Ready && HuntRules.IsKillTerritory(zone.Territory))
            localAttemptEnds[zone] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    }

    private void SendCounts(Zone zone, KillCounter.Session run, long epoch)
    {
        if (run.Started < CountStart(zone)) return;
        var window = KnownWindow(zone, null);
        socket!.Send(new { type = "Count", zone, epoch, source = run.Source, started = run.Started, counts = run.Counts, window });
        run.MarkSent();
    }

    internal KillCounter.Session? DisplayedLocal(Zone zone) => pending.TryGetValue(zone, out var finish)
        ? finish.Submitted : local.Sessions.GetValueOrDefault(zone);

    internal CounterRound? DisplayedShared(Zone zone) => CanSync(zone) ? Active.GetValueOrDefault(zone) : null;

    internal bool HasProgress(Zone zone)
    {
        // 和界面使用同一份本轮数据。前几轮的累计值不影响悬浮窗。
        if (DisplayedShared(zone) is { } shared) return shared.AttemptTotal > 0;
        if (DisplayedLocal(zone) is not { } localRun) return false;
        foreach (var count in localRun.Counts.Values)
            if (count > 0) return true;
        return false;
    }

    internal bool HasRun(Zone zone) => local.Sessions.ContainsKey(zone) || pending.ContainsKey(zone) || (Ready && Active.ContainsKey(zone));
    internal bool IsFinishing(Zone zone) => pending.ContainsKey(zone);

    // Read on the framework thread. The IPC returns a copy of this attempt's counts, keyed by BNpcName.
    internal (string Error, long LastEnd, int Required, Dictionary<uint, long> Counts) KillProgress(Zone zone)
    {
        if (!Services.Framework.IsInFrameworkUpdateThread) return ("请在框架线程读取击杀进度", 0, 0, []);
        if (zone.World == 0 || zone != Services.CurrentZone || world != zone.World) return ("正在等待当前服务器和分线", 0, 0, []);
        if (!local.Available) return ("当前游戏版本不可用", 0, 0, []);
        return ReadKillProgress(zone);
    }

    private (string Error, long LastEnd, int Required, Dictionary<uint, long> Counts) ReadKillProgress(Zone zone)
    {
        if (IsFinishing(zone) || Ready && offlineFailures.ContainsKey(zone)) return ("正在结算本轮计数", 0, 0, []);
        var required = HuntRules.KillsPerTarget(zone.Territory);
        if (required == 0) return ("当前地图没有击杀规则", 0, 0, []);
        if (checkingCounts.ContainsKey(zone) && !Active.ContainsKey(zone)) return ("正在确认当前分线的击杀周期", 0, 0, []);
        if (CountStart(zone) > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) return ("当前分线不可触发", 0, 0, []);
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
}

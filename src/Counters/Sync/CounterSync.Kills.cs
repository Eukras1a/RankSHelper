namespace RankSHelper;

internal sealed partial class CounterSync
{
    private bool supportsKillWindows;
    private DateTime nextKillCheck;
    private readonly Dictionary<Zone, TriggerWindow> killWindows = [], sentKillWindows = [];
    private readonly Dictionary<Zone, CounterRound> checkingKills = [];

    // 其他地图只读本服共用的计时列表，缺线不逐个补查。当前地图仍由 CounterMonitor 补查。
    private void RefreshKillWindows(DateTime now)
    {
        if (now < nextKillCheck) return;
        nextKillCheck = now.AddSeconds(1);
        foreach (var zone in Active.Keys.Concat(checkingKills.Keys).Concat(local.Sessions.Keys)
            .Concat(pending.Keys).Concat(offlineFailures.Keys)
            .Where(z => z.World == world && HuntRules.IsKillTerritory(z.Territory)).Distinct().ToArray())
            CheckKillTiming(zone, query.Timing(zone, allowSingle: false));
    }

    private void SetActive(CounterRound row)
    {
        var zone = row.Zone;
        if (!HuntRules.IsKillTerritory(zone.Territory))
        {
            Active[zone] = row;
            sortedActive = null;
            return;
        }
        // 首份快照在熊站计时返回前不进入界面和 IPC。回包期间只保留最新一份。
        checkingKills[zone] = row;
        CheckKillTiming(zone, query.Timing(zone, allowSingle: false));
    }

    private long KillStart(Zone zone) => Math.Max(killWindows.GetValueOrDefault(zone)?.Open ?? 0,
        boundaries.GetValueOrDefault(zone) is { Outcome: "window_changed" } b ? b.Ended + 1 : 0);

    private void CheckKillTiming(Zone zone, HuntTiming timing)
    {
        var row = checkingKills.GetValueOrDefault(zone) ?? Active.GetValueOrDefault(zone);
        var previous = killWindows.GetValueOrDefault(zone);
        var window = KnownWindow(zone, timing.Window);
        if (row?.Window is { } shared && shared.Open > LastSpawned(zone) && shared.Open > (window?.Open ?? 0))
            window = shared;
        if (window != null) killWindows[zone] = window;
        var open = KillStart(zone);
        var retainedFrom = supportsKillWindows && row?.Window?.Open == open ? row.KillFloor ?? 0 : 0;
        if (retainedFrom == 0 && previous != null && previous.Open < open &&
            (timing.DeathAt > 0 ? timing.DeathAt < previous.Open : open < previous.Force))
            retainedFrom = previous.Open;
        if (open > 0) TrimKills(zone, open, retainedFrom);

        if (Ready && supportsKillWindows && zone.World == world && window?.Open == open && timing.Window == window &&
            timing.DeathAt > 0 && timing.DeathAt < open && timing.DeathAt <= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 1000 &&
            sentKillWindows.GetValueOrDefault(zone) != window)
        {
            socket!.Send(new { type = "Window", zone, window, deathAt = timing.DeathAt });
            sentKillWindows[zone] = window;
        }

        if (row == null || !timing.Ready) return;
        // 新服务会校正同周期的计时偏差并按来源过滤。未校正的旧轮次不能覆盖本机新进度。
        var corrected = supportsKillWindows && row.Window?.Open == open && row.KillFloor is > 0 and var floor &&
            floor <= row.Started && floor > timing.DeathAt;
        if (!corrected && (row.Started < open || row.Window?.Open < open || row.CycleStarted > 0 && row.CycleStarted < open))
        {
            checkingKills.Remove(zone);
            if (Active.Remove(zone)) sortedActive = null;
            return;
        }
        if (!checkingKills.Remove(zone)) return;
        Active[zone] = row;
        sortedActive = null;
        CounterUpdated?.Invoke(zone);
    }

    private void TrimKills(Zone zone, long open, long retainedFrom = 0)
    {
        if (offlineFailures.TryGetValue(zone, out var failures))
        {
            while (failures.TryPeek(out var item) && (item.Submitted?.Started ?? item.At) < open) failures.Dequeue();
            if (failures.Count == 0) offlineFailures.Remove(zone);
        }
        if (pending.TryGetValue(zone, out var finish) && (finish.Submitted?.Started ?? finish.At) < open)
        {
            pending.Remove(zone);
            sentFinishes.Remove(zone);
        }
        if (!local.Sessions.TryGetValue(zone, out var run)) return;
        var current = run.KillsSince(open, retainedFrom);
        if (current == run) return;
        queuedCounts.Remove(zone);
        if (current == null) local.Sessions.Remove(zone);
        else
        {
            local.Sessions[zone] = current;
            QueueCount(zone, current);
        }
    }
}
